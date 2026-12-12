using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using WinASM65.Execution;

namespace WinASM65.Monitor
{
    /// <summary>
    /// A machine with nothing attached: the built-in 6502 and 64 KB of memory,
    /// for running and stepping code without an emulator. What it does not have
    /// is said plainly: no picture, no sound, no mapper. For the NES it answers
    /// the two things nearly every program waits on, so a program does not hang
    /// on them: $2002 reports the vertical blank, and an NMI is raised every frame
    /// while bit 7 of $2000 asks for one.
    /// </summary>
    public sealed class SimulatorBackend : IMemoryBackend, IExecutionEvents, ICpuStateSource, IBreakpointRemoval
    {
        private const int Slice = 256;

        private readonly object _gate = new object();
        private readonly SimulatorBus _bus;
        private readonly Cpu6502Core _cpu;
        private readonly Thread _worker;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly double _cyclesPerFrame;
        private readonly double _clockHz;
        private volatile bool _running;
        private volatile bool _disposed;
        private StopInfo _lastStop;
        private long _nextFrame;
        private byte[] _saved;

        /// <param name="nes">Whether to answer $2002 and raise the NMI as a NES does.</param>
        /// <param name="clockHz">The processor clock, to run at the machine's own speed.</param>
        /// <param name="cyclesPerFrame">Cycles in one video frame.</param>
        public SimulatorBackend(bool nes, double clockHz = 1789773, double cyclesPerFrame = 29780.5)
        {
            _bus = new SimulatorBus(nes);
            _cpu = new Cpu6502Core(_bus);
            _clockHz = clockHz;
            _cyclesPerFrame = cyclesPerFrame;
            _nextFrame = (long)cyclesPerFrame;
            _lastStop = new StopInfo(StopReason.Pause, 0, null);
            _worker = new Thread(Work) { IsBackground = true, Name = "simulator" };
            _worker.Start();
        }

        /// <summary>Where a reset starts when set: a label rather than the reset vector.</summary>
        public ushort? Entry { get; set; }

        /// <summary>Loads bytes as the processor would find them, without side effects.</summary>
        public void Load(int address, byte[] bytes)
        {
            lock (_gate)
                _bus.Poke(address, bytes);
        }

        // ------------------------------------------------------------------ IMemoryBackend

        public string EmulatorName { get { return "Simulator"; } }
        public string EmulatorVersion { get { return "6502"; } }
        public bool IsRunning { get { return _running; } }
        public bool IsConnected { get { return !_disposed; } }
        public string RamRefreshMode { get { return null; } }

        public event Action<IReadOnlyList<(int Address, byte Value)>> RamChanged { add { } remove { } }

        public byte[] Read(int address, int length)
        {
            if (address < 0 || length < 0 || address + length > 0x10000)
                throw new AddressRangeException(address, length);
            lock (_gate)
                return _bus.Peek(address, length);
        }

        public void Write(int address, byte[] bytes)
        {
            if (bytes == null)
                return;
            if (address < 0 || address + bytes.Length > 0x10000)
                throw new AddressRangeException(address, bytes.Length);
            lock (_gate)
                _bus.Poke(address, bytes);
        }

        public void Pause()
        {
            bool was = _running;
            _running = false;
            if (!was)
            {
                // Already stopped: say so anyway, as a bridge does.
                StopInfo stop;
                lock (_gate)
                    stop = _lastStop = new StopInfo(StopReason.Pause, _cpu.PC, null);
                Raise(() => Fire(stop));
            }
            // When running, the worker sees the flag and reports the pause itself.
        }

        public void Resume()
        {
            if (_running)
                return;
            _running = true;
            Raise(() => FireResumed());
            _wake.Set();
        }

        public void Step()
        {
            if (_running)
                return;
            StopInfo stop;
            lock (_gate)
            {
                Execute(1, false);
                stop = _lastStop = new StopInfo(StopReason.Step, _cpu.PC, null);
            }
            Raise(() =>
            {
                FireResumed();
                Fire(stop);
            });
        }

        /// <summary>Resets the processor and runs, as a machine does when its reset line is pulled.</summary>
        public void Reset()
        {
            lock (_gate)
            {
                _cpu.Reset();
                if (Entry.HasValue)
                    _cpu.PC = Entry.Value;
                _cpu.SP = 0xFD;
                _nextFrame = _cpu.Cycles + (long)_cyclesPerFrame;
            }
            Resume();
        }

        public void AddBreakpoint(int address, string kind)
        {
            lock (_gate)
            {
                ushort at = (ushort)address;
                if (kind == BreakpointKind.Read)
                    _cpu.AddWatchpoint(WatchpointKind.Read, at, at);
                else if (kind == BreakpointKind.Write)
                    _cpu.AddWatchpoint(WatchpointKind.Write, at, at);
                else
                    _cpu.AddBreakpoint(at);
            }
        }

        public void RemoveBreakpoint(int address, string kind)
        {
            lock (_gate)
            {
                ushort at = (ushort)address;
                if (kind == BreakpointKind.Read)
                    _cpu.RemoveWatchpoint(WatchpointKind.Read, at, at);
                else if (kind == BreakpointKind.Write)
                    _cpu.RemoveWatchpoint(WatchpointKind.Write, at, at);
                else
                    _cpu.RemoveBreakpoint(at);
            }
        }

        public void ClearBreakpoints()
        {
            lock (_gate)
            {
                _cpu.ClearBreakpoints();
                _cpu.ClearWatchpoints();
            }
        }

        public byte[] SaveState()
        {
            lock (_gate)
            {
                byte[] state = new byte[0x10000 + 7];
                Array.Copy(_bus.Peek(0, 0x10000), state, 0x10000);
                state[0x10000] = _cpu.A;
                state[0x10001] = _cpu.X;
                state[0x10002] = _cpu.Y;
                state[0x10003] = _cpu.SP;
                state[0x10004] = _cpu.Status;
                state[0x10005] = (byte)(_cpu.PC & 0xFF);
                state[0x10006] = (byte)(_cpu.PC >> 8);
                _saved = state;
                return (byte[])state.Clone();
            }
        }

        public void LoadState(byte[] state)
        {
            state = state ?? _saved;
            if (state == null || state.Length < 0x10000 + 7)
                throw new MonitorException("not a simulator state");
            lock (_gate)
            {
                byte[] memory = new byte[0x10000];
                Array.Copy(state, memory, 0x10000);
                _bus.Poke(0, memory);
                _cpu.A = state[0x10000];
                _cpu.X = state[0x10001];
                _cpu.Y = state[0x10002];
                _cpu.SP = state[0x10003];
                _cpu.Status = state[0x10004];
                _cpu.PC = (ushort)(state[0x10005] | (state[0x10006] << 8));
            }
        }

        // ------------------------------------------------------------------ events and state

        public bool ReportsExecutionState { get { return true; } }
        public bool IsStopped { get { return !_running; } }

        public StopInfo LastStop
        {
            get
            {
                lock (_gate)
                    return _running ? null : _lastStop;
            }
        }

        public event Action<StopInfo> Stopped;
        public event Action Resumed;

        public CpuSnapshot ReadCpuState()
        {
            lock (_gate)
                return new CpuSnapshot(_cpu.PC, _cpu.A, _cpu.X, _cpu.Y, _cpu.SP, _cpu.Status, _cpu.Cycles);
        }

        /// <summary>Cycles run since power on: what the debugger shows as time spent.</summary>
        public long Cycles
        {
            get
            {
                lock (_gate)
                    return _cpu.Cycles;
            }
        }

        public void Dispose()
        {
            _disposed = true;
            _running = false;
            _wake.Set();
        }

        // ------------------------------------------------------------------ running

        private void Work()
        {
            Stopwatch clock = new Stopwatch();
            long startCycles = 0;
            while (!_disposed)
            {
                if (!_running)
                {
                    _wake.WaitOne(200);
                    clock.Reset();
                    continue;
                }
                if (!clock.IsRunning)
                {
                    clock.Start();
                    lock (_gate)
                        startCycles = _cpu.Cycles;
                }

                StopInfo stop = null;
                lock (_gate)
                {
                    // The first instruction after a resume is run whatever stops on it:
                    // the user has just resumed from there.
                    stop = Execute(Slice, true);
                    if (stop == null && !_running)
                        stop = new StopInfo(StopReason.Pause, _cpu.PC, null);
                    if (stop != null)
                    {
                        _running = false;
                        _lastStop = stop;
                    }
                }
                if (stop != null)
                {
                    Fire(stop);
                    continue;
                }

                // At the machine's own speed: a frame of cycles takes a frame of time.
                long ran;
                lock (_gate)
                    ran = _cpu.Cycles - startCycles;
                double ahead = ran / _clockHz * 1000 - clock.Elapsed.TotalMilliseconds;
                if (ahead > 2)
                    Thread.Sleep((int)Math.Min(ahead, 50));
            }
        }

        /// <summary>Runs up to <paramref name="count"/> instructions; the stop, or null. Called under the lock.</summary>
        private StopInfo Execute(int count, bool checkStops)
        {
            for (int i = 0; i < count; i++)
            {
                if (checkStops && i > 0 && _cpu.HasBreakpoint(_cpu.PC))
                    return new StopInfo(StopReason.Breakpoint, _cpu.PC, null);
                ExecutionStop result;
                try
                {
                    result = _cpu.Step();
                }
                catch (NotSupportedException)
                {
                    _cpu.PC--;
                    return new StopInfo(StopReason.Pause, _cpu.PC, null);
                }
                if (checkStops && (result.Reason == ExecutionStopReason.ReadWatchpoint || result.Reason == ExecutionStopReason.WriteWatchpoint))
                    return new StopInfo(StopReason.Breakpoint, _cpu.PC, null);

                if (_cpu.Cycles >= _nextFrame)
                {
                    _nextFrame += (long)_cyclesPerFrame;
                    _bus.StartVerticalBlank();
                    if (_bus.NmiEnabled)
                        _cpu.NonMaskableInterrupt();
                }
            }
            return null;
        }

        private void Fire(StopInfo stop)
        {
            Action<StopInfo> handler = Stopped;
            if (handler != null)
                handler(stop);
        }

        private void FireResumed()
        {
            Action handler = Resumed;
            if (handler != null)
                handler();
        }

        /// <summary>Events leave the caller's thread: a handler may call back in.</summary>
        private static void Raise(Action action)
        {
            ThreadPool.QueueUserWorkItem(_ => action());
        }

        /// <summary>64 KB of memory, and for the NES the vertical blank flag and the NMI enable.</summary>
        private sealed class SimulatorBus : ICpuBus
        {
            private readonly byte[] _memory = new byte[0x10000];
            private readonly bool _nes;
            private bool _vblank;

            public SimulatorBus(bool nes)
            {
                _nes = nes;
            }

            public bool NmiEnabled { get; private set; }

            public void StartVerticalBlank()
            {
                _vblank = true;
            }

            public byte Read(ushort address)
            {
                if (_nes && address >= 0x2000 && address < 0x4000 && (address & 7) == 2)
                {
                    // PPUSTATUS: bit 7 is the vertical blank, cleared by reading it.
                    byte status = (byte)(_vblank ? 0x80 : 0x00);
                    _vblank = false;
                    return status;
                }
                return _memory[address];
            }

            public void Write(ushort address, byte value)
            {
                if (_nes && address >= 0x2000 && address < 0x4000 && (address & 7) == 0)
                    NmiEnabled = (value & 0x80) != 0;
                if (_nes && address >= 0x8000)
                    return; // ROM: a write there goes to the mapper, not to memory
                _memory[address] = value;
            }

            public byte[] Peek(int address, int length)
            {
                byte[] bytes = new byte[length];
                Array.Copy(_memory, address, bytes, 0, length);
                return bytes;
            }

            public void Poke(int address, byte[] bytes)
            {
                Array.Copy(bytes, 0, _memory, address, Math.Min(bytes.Length, 0x10000 - address));
            }
        }
    }
}
