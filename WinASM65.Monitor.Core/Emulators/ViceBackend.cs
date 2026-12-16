using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace WinASM65.Monitor.Emulators
{
    /// <summary>
    /// The debugger's view of VICE through its binary monitor (VICE 3.5 and later,
    /// started with <c>-binarymonitor</c>): no script in the emulator, the
    /// protocol is VICE's own.
    ///
    /// A request is STX, API version 2, body length (32 bits), request id (32 bits),
    /// command, body. A response is STX, API version, body length, type, error,
    /// request id, body; events carry the id $FFFFFFFF. Any command stops the
    /// emulation (VICE enters its monitor) until <c>exit</c>: a read while the
    /// program runs is followed by an exit, and the stop it causes is not reported.
    /// </summary>
    public sealed class ViceBackend : IMemoryBackend, IExecutionEvents, ICpuStateSource, ICpuStateTarget, IBreakpointRemoval
    {
        public const string Protocol = "vice";

        private const byte Stx = 0x02;
        private const byte ApiVersion = 0x02;
        private const uint EventId = 0xFFFFFFFF;

        internal const byte MemoryGet = 0x01;
        internal const byte MemorySet = 0x02;
        internal const byte CheckpointInfo = 0x11;
        internal const byte CheckpointSet = 0x12;
        internal const byte CheckpointDelete = 0x13;
        internal const byte RegistersGet = 0x31;
        internal const byte RegistersSet = 0x32;
        internal const byte Dump = 0x41;
        internal const byte Undump = 0x42;
        internal const byte Jam = 0x61;
        internal const byte StoppedEvent = 0x62;
        internal const byte ResumedEvent = 0x63;
        internal const byte AdvanceInstructions = 0x71;
        internal const byte RegistersAvailable = 0x83;
        internal const byte ViceInfo = 0x85;
        internal const byte Ping = 0x81;
        internal const byte Exit = 0xAA;
        internal const byte ResetCommand = 0xCC;

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly Thread _reader;
        private readonly object _send = new object();
        private readonly object _gate = new object();
        private readonly Dictionary<uint, Response> _responses = new Dictionary<uint, Response>();
        private readonly Dictionary<string, uint> _checkpoints = new Dictionary<string, uint>();
        private readonly Dictionary<string, int> _registerIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private uint _nextId = 1;
        private volatile bool _stopped;
        private volatile bool _quiet;
        private bool _hitSeen;
        private bool _stepping;
        private bool _pausing;
        private volatile bool _closed;
        private StopInfo _lastStop;
        private readonly int _timeoutMs;

        private sealed class Response
        {
            public byte Type;
            public byte Error;
            public byte[] Body;
        }

        private ViceBackend(TcpClient client, int timeoutMs)
        {
            _client = client;
            _stream = client.GetStream();
            _timeoutMs = timeoutMs;
            _reader = new Thread(ReadLoop) { IsBackground = true, Name = "VICE binary monitor" };
            _reader.Start();
            _quiet = true;
            try
            {
                Response info = Request(ViceInfo, new byte[0]);
                if (info.Body.Length >= 5)
                    EmulatorVersion = string.Join(".", info.Body[1], info.Body[2], info.Body[3]);
                Response available = Request(RegistersAvailable, new byte[] { 0 });
                ReadRegisterNames(available.Body);
            }
            finally
            {
                // The commands above entered the monitor: let the program run on.
                try { Continue(); } finally { _stopped = false; _quiet = false; }
            }
        }

        /// <summary>Connects to VICE's binary monitor on 127.0.0.1, retrying until it answers.</summary>
        public static ViceBackend Connect(int port, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                try
                {
                    TcpClient client = new TcpClient();
                    client.NoDelay = true;
                    client.Connect("127.0.0.1", port);
                    return new ViceBackend(client, Math.Max(2000, Math.Min(timeoutMs, 10000)));
                }
                catch (SocketException)
                {
                    if (DateTime.UtcNow >= deadline)
                        throw new MonitorException("VICE's binary monitor did not answer on 127.0.0.1:" + port
                            + " within " + (timeoutMs / 1000) + "s (VICE starts it with -binarymonitor).");
                }
                Thread.Sleep(250);
            }
        }

        public string EmulatorName { get { return "VICE"; } }
        public string EmulatorVersion { get; private set; } = "";
        public bool IsRunning { get { return !_stopped; } }
        public bool IsConnected { get { return !_closed; } }
        public string RamRefreshMode { get { return "on-demand"; } }
        public bool ReportsExecutionState { get { return true; } }
        public bool IsStopped { get { return _stopped; } }
        public StopInfo LastStop { get { return _lastStop; } }

        public event Action<IReadOnlyList<(int Address, byte Value)>> RamChanged { add { } remove { } }
        public event Action<StopInfo> Stopped;
        public event Action Resumed;

        // ------------------------------------------------------------ memory

        public byte[] Read(int address, int length)
        {
            if (length <= 0)
                return new byte[0];
            if (address < 0 || address + length > 0x10000)
                throw new AddressRangeException(address, length);
            return Quietly(() =>
            {
                Response response = Request(MemoryGet, MemoryRange(address, address + length - 1));
                int count = response.Body[0] | response.Body[1] << 8;
                byte[] bytes = new byte[length];
                Array.Copy(response.Body, 2, bytes, 0, Math.Min(length, count));
                return bytes;
            });
        }

        public void Write(int address, byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
                return;
            if (address < 0 || address + bytes.Length > 0x10000)
                throw new AddressRangeException(address, bytes.Length);
            Quietly(() =>
            {
                byte[] range = MemoryRange(address, address + bytes.Length - 1);
                byte[] body = new byte[range.Length + bytes.Length];
                range.CopyTo(body, 0);
                bytes.CopyTo(body, range.Length);
                Request(MemorySet, body);
                return true;
            });
        }

        /// <summary>Side effects off, start, end (inclusive), main memory, bank 0.</summary>
        private static byte[] MemoryRange(int start, int end)
        {
            return new byte[] { 0, (byte)start, (byte)(start >> 8), (byte)end, (byte)(end >> 8), 0, 0, 0 };
        }

        // ------------------------------------------------------------ execution

        public void Pause()
        {
            if (_stopped)
                return;
            lock (_gate) _pausing = true;
            Request(Ping, new byte[0]);
        }

        public void Resume()
        {
            Continue();
        }

        public void Step()
        {
            lock (_gate) _stepping = true;
            // Step into subroutines, one instruction.
            Request(AdvanceInstructions, new byte[] { 0, 1, 0 });
        }

        public void Reset()
        {
            Quietly(() => Request(ResetCommand, new byte[] { 0 }));
        }

        public void AddBreakpoint(int address, string kind)
        {
            string key = Key(address, kind);
            lock (_gate)
            {
                if (_checkpoints.ContainsKey(key))
                    return;
            }
            byte operation = kind == BreakpointKind.Read ? (byte)1 : kind == BreakpointKind.Write ? (byte)2 : (byte)4;
            uint id = Quietly(() =>
            {
                Response response = Request(CheckpointSet, new byte[]
                {
                    (byte)address, (byte)(address >> 8), (byte)address, (byte)(address >> 8),
                    1, // stop when hit
                    1, // enabled
                    operation,
                    0  // not temporary
                });
                return BitConverter.ToUInt32(response.Body, 0);
            });
            lock (_gate) _checkpoints[key] = id;
        }

        public void RemoveBreakpoint(int address, string kind)
        {
            uint id;
            lock (_gate)
            {
                if (!_checkpoints.TryGetValue(Key(address, kind), out id))
                    return;
                _checkpoints.Remove(Key(address, kind));
            }
            Quietly(() => Request(CheckpointDelete, BitConverter.GetBytes(id)));
        }

        public void ClearBreakpoints()
        {
            List<uint> ids;
            lock (_gate)
            {
                ids = new List<uint>(_checkpoints.Values);
                _checkpoints.Clear();
            }
            if (ids.Count == 0)
                return;
            Quietly(() =>
            {
                foreach (uint id in ids)
                    Request(CheckpointDelete, BitConverter.GetBytes(id));
                return true;
            });
        }

        private static string Key(int address, string kind)
        {
            return (kind ?? BreakpointKind.Exec) + ":" + address;
        }

        public CpuSnapshot ReadCpuState()
        {
            return Quietly(() =>
            {
                Response response = Request(RegistersGet, new byte[] { 0 });
                Dictionary<int, int> values = new Dictionary<int, int>();
                int count = response.Body[0] | response.Body[1] << 8;
                int at = 2;
                for (int i = 0; i < count && at < response.Body.Length; i++)
                {
                    int size = response.Body[at];
                    if (size >= 3)
                        values[response.Body[at + 1]] = response.Body[at + 2] | response.Body[at + 3] << 8;
                    at += size + 1;
                }
                return new CpuSnapshot(Register(values, "PC", 3), Register(values, "A", 0), Register(values, "X", 1),
                    Register(values, "Y", 2), Register(values, "SP", 4), Register(values, "FL", 5), int.MaxValue);
            });
        }

        public void WriteCpuState(CpuSnapshot state)
        {
            (string Name, int Fallback, int Value)[] registers =
            {
                ("PC", 3, state.Pc), ("A", 0, state.A), ("X", 1, state.X), ("Y", 2, state.Y), ("SP", 4, state.Sp), ("FL", 5, state.Ps)
            };
            byte[] body = new byte[3 + registers.Length * 4];
            body[0] = 0; // main memory space
            body[1] = (byte)registers.Length;
            body[2] = 0;
            for (int i = 0; i < registers.Length; i++)
            {
                int id;
                if (!_registerIds.TryGetValue(registers[i].Name, out id))
                    id = registers[i].Fallback;
                int at = 3 + i * 4;
                body[at] = 3; // item size: id, value
                body[at + 1] = (byte)id;
                body[at + 2] = (byte)registers[i].Value;
                body[at + 3] = (byte)(registers[i].Value >> 8);
            }
            Quietly(() => Request(RegistersSet, body));
        }

        private int Register(Dictionary<int, int> values, string name, int fallbackId)
        {
            int id;
            if (!_registerIds.TryGetValue(name, out id))
                id = fallbackId;
            int value;
            return values.TryGetValue(id, out value) ? value : 0;
        }

        private void ReadRegisterNames(byte[] body)
        {
            if (body.Length < 2)
                return;
            int count = body[0] | body[1] << 8;
            int at = 2;
            for (int i = 0; i < count && at < body.Length; i++)
            {
                int size = body[at];
                if (at + 4 <= body.Length)
                {
                    int id = body[at + 1];
                    int nameLength = body[at + 3];
                    if (at + 4 + nameLength <= body.Length)
                        _registerIds[Encoding.ASCII.GetString(body, at + 4, nameLength)] = id;
                }
                at += size + 1;
            }
        }

        // ------------------------------------------------------------ state

        public byte[] SaveState()
        {
            string file = Path.Combine(Path.GetTempPath(), "winasm65-vice-" + Guid.NewGuid().ToString("N") + ".vsf");
            try
            {
                Quietly(() => Request(Dump, FileBody(new byte[] { 0, 0 }, file)));
                return File.ReadAllBytes(file);
            }
            finally
            {
                TryDelete(file);
            }
        }

        public void LoadState(byte[] state)
        {
            string file = Path.Combine(Path.GetTempPath(), "winasm65-vice-" + Guid.NewGuid().ToString("N") + ".vsf");
            try
            {
                File.WriteAllBytes(file, state);
                Quietly(() => Request(Undump, FileBody(new byte[0], file)));
            }
            finally
            {
                TryDelete(file);
            }
        }

        private static byte[] FileBody(byte[] head, string file)
        {
            byte[] name = Encoding.ASCII.GetBytes(file);
            byte[] body = new byte[head.Length + 1 + name.Length];
            head.CopyTo(body, 0);
            body[head.Length] = (byte)name.Length;
            name.CopyTo(body, head.Length + 1);
            return body;
        }

        private static void TryDelete(string file)
        {
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // ------------------------------------------------------------ protocol

        /// <summary>
        /// Runs commands without telling the debugger about the stop they cause
        /// when the program runs, and lets the program run on afterwards.
        /// </summary>
        private T Quietly<T>(Func<T> commands)
        {
            if (_stopped)
                return commands();
            _quiet = true;
            try
            {
                return commands();
            }
            finally
            {
                try
                {
                    Request(Exit, new byte[0]);
                }
                finally
                {
                    // Running again; a late resumed event then changes nothing.
                    _stopped = false;
                    _quiet = false;
                }
            }
        }

        private void Continue()
        {
            Request(Exit, new byte[0]);
        }

        private Response Request(byte command, byte[] body)
        {
            uint id;
            lock (_gate) id = _nextId++;
            byte[] packet = new byte[11 + body.Length];
            packet[0] = Stx;
            packet[1] = ApiVersion;
            BitConverter.GetBytes((uint)body.Length).CopyTo(packet, 2);
            BitConverter.GetBytes(id).CopyTo(packet, 6);
            packet[10] = command;
            body.CopyTo(packet, 11);
            lock (_send)
            {
                try
                {
                    _stream.Write(packet, 0, packet.Length);
                }
                catch (IOException e)
                {
                    throw new MonitorException("VICE closed the connection", e);
                }
            }

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(_timeoutMs);
            lock (_gate)
            {
                Response response;
                while (!_responses.TryGetValue(id, out response))
                {
                    if (_closed)
                        throw new MonitorException("VICE closed the connection");
                    int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0)
                        throw new MonitorException("VICE did not answer command $" + command.ToString("X2"));
                    System.Threading.Monitor.Wait(_gate, left);
                }
                _responses.Remove(id);
                if (response.Error != 0)
                    throw new MonitorException("VICE refused command $" + command.ToString("X2") + " (error $" + response.Error.ToString("X2") + ")");
                return response;
            }
        }

        private void ReadLoop()
        {
            byte[] header = new byte[12];
            try
            {
                while (true)
                {
                    ReadExactly(header, 12);
                    int length = (int)BitConverter.ToUInt32(header, 2);
                    byte type = header[6];
                    byte error = header[7];
                    uint id = BitConverter.ToUInt32(header, 8);
                    byte[] body = new byte[length];
                    ReadExactly(body, length);
                    if (id == EventId)
                        OnEvent(type, body);
                    else
                    {
                        lock (_gate)
                        {
                            _responses[id] = new Response { Type = type, Error = error, Body = body };
                            System.Threading.Monitor.PulseAll(_gate);
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally
            {
                lock (_gate)
                {
                    _closed = true;
                    System.Threading.Monitor.PulseAll(_gate);
                }
            }
        }

        private void OnEvent(byte type, byte[] body)
        {
            if (type == CheckpointInfo)
            {
                // A checkpoint stopped the program: the stopped event follows.
                if (body.Length > 4 && body[4] != 0)
                    lock (_gate) _hitSeen = true;
                return;
            }
            if (type == StoppedEvent || type == Jam)
            {
                bool wasStopped = _stopped;
                _stopped = true;
                if (_quiet || wasStopped && type == StoppedEvent && !_stepping)
                    return;
                StopReason reason;
                lock (_gate)
                {
                    reason = _hitSeen ? StopReason.Breakpoint : _stepping ? StopReason.Step : _pausing ? StopReason.Pause : StopReason.Unknown;
                    _hitSeen = _stepping = _pausing = false;
                }
                int pc = body.Length >= 2 ? body[0] | body[1] << 8 : 0;
                _lastStop = new StopInfo(reason, pc, null);
                Action<StopInfo> stopped = Stopped;
                if (stopped != null)
                    stopped(_lastStop);
                return;
            }
            if (type == ResumedEvent)
            {
                bool wasStopped = _stopped;
                _stopped = false;
                if (_quiet || !wasStopped)
                    return;
                Action resumed = Resumed;
                if (resumed != null)
                    resumed();
            }
        }

        private void ReadExactly(byte[] buffer, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = _stream.Read(buffer, read, count - read);
                if (n <= 0)
                    throw new IOException("closed");
                read += n;
            }
        }

        public void Dispose()
        {
            if (_closed)
                return;
            try
            {
                if (_stopped)
                    Continue();
            }
            catch (MonitorException) { }
            _closed = true;
            _client.Close();
        }
    }
}
