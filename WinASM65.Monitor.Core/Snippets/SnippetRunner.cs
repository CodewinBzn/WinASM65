using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using WinASM65.Core;
using WinASM65.Cpu;

namespace WinASM65.Monitor.Snippets
{
    /// <summary>What a console command did: lines to show, and whether it worked.</summary>
    public sealed class SnippetResult
    {
        public SnippetResult(bool success, IReadOnlyList<string> lines)
        {
            Success = success;
            Lines = lines;
        }

        public bool Success { get; }
        public IReadOnlyList<string> Lines { get; }

        public override string ToString()
        {
            return string.Join("\n", Lines);
        }
    }

    /// <summary>
    /// The console's engine: assembles a snippet with the project's labels and runs
    /// it as a subroutine, calls a routine of the program, or patches code in place.
    ///
    /// A snippet is assembled at <c>scratch + 6</c> and ends with an RTS; at
    /// <c>scratch</c> a trampoline <c>JSR scratch+6 / JMP scratch+3</c> calls it and
    /// then loops on itself, where an execution breakpoint stops the machine. The
    /// registers are then shown, the stores the snippet makes are compared, and
    /// the registers of before are put back: the program goes on where it was.
    /// </summary>
    public sealed class SnippetRunner
    {
        private const byte Jsr = 0x20, Jmp = 0x4C, Nop = 0xEA;

        private readonly IMemoryBackend _backend;
        private readonly ICpuInstructionSet _cpu;
        private readonly Disassembler _disassembler;
        private readonly Dictionary<int, byte[]> _patches = new Dictionary<int, byte[]>();

        public SnippetRunner(IMemoryBackend backend, ICpuInstructionSet cpu, int? scratch)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _cpu = cpu ?? new Cpu6502();
            _disassembler = new Disassembler(_cpu);
            Scratch = scratch;
            Timeout = TimeSpan.FromSeconds(2);
        }

        /// <summary>Where snippets go; null until the machine names one or the user types .at.</summary>
        public int? Scratch { get; set; }

        /// <summary>How long a snippet may run before it is stopped.</summary>
        public TimeSpan Timeout { get; set; }

        /// <summary>The program's labels, which a snippet may name.</summary>
        public IDictionary<string, long> Symbols { get; set; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whether a console line is code: its first word is an instruction, a label
        /// (<c>name:</c>) or a directive (<c>.byte</c>).
        /// </summary>
        public bool LooksLikeCode(string text)
        {
            string first = (text ?? "").TrimStart().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (string.IsNullOrEmpty(first))
                return false;
            if (first.StartsWith(".", StringComparison.Ordinal) && first.Length > 1 && char.IsLetter(first[1]))
                return true;
            if (first.EndsWith(":", StringComparison.Ordinal) && first.Length > 1)
                return true;
            return _cpu.IsInstruction(first.ToUpperInvariant()) || _cpu.IsInstruction(first.ToLowerInvariant());
        }

        // ------------------------------------------------------------ run

        /// <summary>Assembles <paramref name="code"/> and runs it as a subroutine.</summary>
        public SnippetResult Run(string code)
        {
            if (!Scratch.HasValue)
                return Fail("no free memory is known for snippets on this machine: name some with .at $address");
            int scratch = Scratch.Value;
            int start = scratch + 6;
            AssemblyResult assembled = Assemble(code + "\n rts\n", start, out string error);
            if (assembled == null)
                return Fail(error);
            byte[] bytes = assembled.OutputBytes;
            if (start + bytes.Length > 0x10000)
                return Fail("the snippet does not fit after $" + Hex4(start));

            List<string> lines = new List<string>
            {
                bytes.Length - 1 + " byte(s) at $" + Hex4(start)
            };
            return Execute(scratch, start, bytes, Stores(start, bytes), lines);
        }

        /// <summary>Calls a routine of the program at <paramref name="address"/> and stops when it returns.</summary>
        public SnippetResult Call(int address)
        {
            if (!Scratch.HasValue)
                return Fail("no free memory is known for the call's trampoline: name some with .at $address");
            return Execute(Scratch.Value, address, null, new List<int>(), new List<string> { "call $" + Hex4(address) + Name(address) });
        }

        private SnippetResult Execute(int scratch, int target, byte[] code, List<int> stores, List<string> lines)
        {
            ICpuStateTarget registers = _backend as ICpuStateTarget;
            ICpuStateSource state = _backend as ICpuStateSource;
            IExecutionEvents events = _backend as IExecutionEvents;
            IBreakpointRemoval removal = _backend as IBreakpointRemoval;
            if (registers == null || state == null || events == null || removal == null)
                return Fail(_backend.EmulatorName + " cannot run code from the console: it cannot write the registers or report a stop");

            int trap = scratch + 3;
            using (ManualResetEventSlim stopped = new ManualResetEventSlim(false))
            {
                StopInfo stop = null;
                Action<StopInfo> onStop = s => { stop = s; stopped.Set(); };
                events.Stopped += onStop;
                bool wasRunning = !events.IsStopped;
                try
                {
                    if (wasRunning)
                    {
                        _backend.Pause();
                        if (!stopped.Wait(Timeout) && !events.IsStopped)
                            return Fail("the machine did not pause");
                    }

                    Settle(stopped);
                    CpuSnapshot before = state.ReadCpuState();
                    Dictionary<int, byte> old = stores.Distinct().ToDictionary(a => a, a => _backend.Read(a, 1)[0]);

                    _backend.Write(scratch, new byte[] { Jsr, (byte)target, (byte)(target >> 8), Jmp, (byte)trap, (byte)(trap >> 8) });
                    if (code != null)
                        _backend.Write(target, code);
                    _backend.AddBreakpoint(trap, BreakpointKind.Exec);
                    try
                    {
                        registers.WriteCpuState(new CpuSnapshot(scratch, before.A, before.X, before.Y, before.Sp, before.Ps, 0));
                        stopped.Reset();
                        stop = null;
                        _backend.Resume();
                        bool done = stopped.Wait(Timeout);
                        if (!done)
                        {
                            stopped.Reset();
                            _backend.Pause();
                            stopped.Wait(Timeout);
                        }

                        CpuSnapshot after = state.ReadCpuState();
                        if (!done)
                            lines.Add("still running after " + Timeout.TotalSeconds.ToString(CultureInfo.InvariantCulture) + " s: stopped at $" + Hex4(after.Pc) + Name(after.Pc));
                        else if (!AtTrap(after.Pc, trap))
                            lines.Add("stopped at $" + Hex4(after.Pc) + Name(after.Pc) + " before returning");
                        lines.Add(Registers(after));
                        foreach (KeyValuePair<int, byte> store in old.OrderBy(o => o.Key))
                        {
                            byte now = _backend.Read(store.Key, 1)[0];
                            lines.Add("$" + Hex4(store.Key) + Name(store.Key) + ": " + store.Value.ToString("X2") + (now == store.Value ? " (unchanged)" : " → " + now.ToString("X2")));
                        }
                        return new SnippetResult(done && AtTrap(after.Pc, trap), lines);
                    }
                    finally
                    {
                        removal.RemoveBreakpoint(trap, BreakpointKind.Exec);
                        Settle(stopped);
                        registers.WriteCpuState(before);
                        if (wasRunning)
                            _backend.Resume();
                    }
                }
                catch (MonitorException e)
                {
                    lines.Add(e.Message);
                    return new SnippetResult(false, lines);
                }
                finally
                {
                    events.Stopped -= onStop;
                }
            }
        }

        // ------------------------------------------------------------ patch

        /// <summary>
        /// Assembles <paramref name="code"/> at <paramref name="address"/> and writes it
        /// over the program; an instruction it cuts is filled with NOPs. The bytes
        /// replaced are kept for <see cref="Unpatch"/>.
        /// </summary>
        public SnippetResult Patch(int address, string code)
        {
            AssemblyResult assembled = Assemble(code, address, out string error);
            if (assembled == null)
                return Fail(error);
            byte[] bytes = assembled.OutputBytes;
            if (bytes.Length == 0)
                return Fail("nothing to patch");

            byte[] window = _backend.Read(address, Math.Min(bytes.Length + 3, 0x10000 - address));
            int covered = 0;
            List<string> before = new List<string>();
            while (covered < bytes.Length)
            {
                DisassembledInstruction instruction = _disassembler.Disassemble((ushort)(address + covered), window, covered);
                before.Add(Line(instruction));
                covered += Math.Max(1, instruction.Length);
            }
            byte[] written = new byte[covered];
            bytes.CopyTo(written, 0);
            for (int i = bytes.Length; i < covered; i++)
                written[i] = Nop;
            byte[] original = new byte[covered];
            Array.Copy(window, original, covered);

            bool running = PauseIfRunning();
            try
            {
                _backend.Write(address, written);
            }
            finally
            {
                if (running)
                    _backend.Resume();
            }
            if (!_patches.ContainsKey(address))
                _patches[address] = original;

            List<string> lines = new List<string> { "patched $" + Hex4(address) + Name(address) + ", " + covered + " byte(s)" + (covered > bytes.Length ? " (" + (covered - bytes.Length) + " NOP)" : "") };
            lines.Add("before:");
            lines.AddRange(before.Select(l => "  " + l));
            lines.Add("after:");
            int at = 0;
            while (at < written.Length)
            {
                DisassembledInstruction instruction = _disassembler.Disassemble((ushort)(address + at), written, at);
                lines.Add("  " + Line(instruction));
                at += Math.Max(1, instruction.Length);
            }
            return new SnippetResult(true, lines);
        }

        /// <summary>Puts back the bytes of one patch, or of all of them.</summary>
        public SnippetResult Unpatch(int? address)
        {
            List<int> which = address.HasValue ? _patches.Keys.Where(k => k == address.Value).ToList() : _patches.Keys.ToList();
            if (which.Count == 0)
                return Fail(address.HasValue ? "no patch at $" + Hex4(address.Value) : "no patch to undo");
            bool running = PauseIfRunning();
            try
            {
                foreach (int at in which)
                {
                    _backend.Write(at, _patches[at]);
                    _patches.Remove(at);
                }
            }
            finally
            {
                if (running)
                    _backend.Resume();
            }
            return new SnippetResult(true, which.Select(a => "restored $" + Hex4(a) + Name(a)).ToList());
        }

        public IReadOnlyCollection<int> Patches { get { return _patches.Keys; } }

        /// <summary>Writes blocks of code into the machine, paused for the time of the writes (hot reload).</summary>
        public void WriteCode(IEnumerable<(int Address, byte[] Bytes)> blocks)
        {
            List<(int Address, byte[] Bytes)> list = blocks.ToList();
            if (list.Count == 0)
                return;
            bool running = PauseIfRunning();
            try
            {
                foreach ((int address, byte[] bytes) in list)
                    _backend.Write(address, bytes);
            }
            finally
            {
                if (running)
                    _backend.Resume();
            }
        }

        private bool Fetches
        {
            get { IStopsAfterFetch f = _backend as IStopsAfterFetch; return f != null && f.StopsAfterFetch; }
        }

        /// <summary>A machine that stops after the fetch reports the trap one byte on.</summary>
        private bool AtTrap(int pc, int trap)
        {
            return pc == trap || (Fetches && pc == trap + 1);
        }

        /// <summary>
        /// A machine that stops after fetching the next opcode (Mesen2) runs that
        /// opcode on resume with its operands read at whatever PC was written. One
        /// full step first brings it to an instruction boundary, where a written PC
        /// is taken cleanly. Measured on Mesen2 2.1.1.
        /// </summary>
        private void Settle(ManualResetEventSlim stopped)
        {
            if (!Fetches)
                return;
            stopped.Reset();
            _backend.Step();
            stopped.Wait(Timeout);
        }

        private bool PauseIfRunning()
        {
            IExecutionEvents events = _backend as IExecutionEvents;
            if (events == null || events.IsStopped)
                return false;
            using (ManualResetEventSlim stopped = new ManualResetEventSlim(false))
            {
                Action<StopInfo> onStop = s => stopped.Set();
                events.Stopped += onStop;
                try
                {
                    _backend.Pause();
                    stopped.Wait(Timeout);
                }
                finally
                {
                    events.Stopped -= onStop;
                }
            }
            return true;
        }

        // ------------------------------------------------------------ helpers

        private AssemblyResult Assemble(string code, int origin, out string error)
        {
            error = null;
            AssemblerOptions options = new AssemblerOptions
            {
                Cpu = _cpu,
                PredefinedSymbols = new Dictionary<string, long>(Symbols, StringComparer.OrdinalIgnoreCase),
            };
            AssemblyResult result;
            try
            {
                IAssembler assembler = new AssemblerFactory().Create(options);
                result = assembler.AssembleSource(".org $" + Hex4(origin) + "\n" + code, null, "console");
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                error = e.Message;
                return null;
            }
            if (!result.Success || result.OutputBytes == null)
            {
                IEnumerable<string> messages = result.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => (d.Location.LineNumber > 1 ? "line " + (d.Location.LineNumber - 1) + ": " : "") + d.Message);
                error = string.Join("\n", messages.DefaultIfEmpty("the snippet did not assemble"));
                return null;
            }
            return result;
        }

        /// <summary>The fixed addresses the snippet writes to, for a before/after comparison.</summary>
        private List<int> Stores(int start, byte[] bytes)
        {
            HashSet<string> writes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "STA", "STX", "STY", "STZ", "INC", "DEC", "ASL", "LSR", "ROL", "ROR" };
            List<int> stores = new List<int>();
            int at = 0;
            while (at < bytes.Length)
            {
                DisassembledInstruction instruction = _disassembler.Disassemble((ushort)(start + at), bytes, at);
                if (instruction.IsKnown && writes.Contains(instruction.Mnemonic)
                    && (instruction.Mode == AddressingMode.Absolute || instruction.Mode == AddressingMode.ZeroPage))
                {
                    int operand = instruction.Mode == AddressingMode.ZeroPage ? bytes[at + 1] : bytes[at + 1] | bytes[at + 2] << 8;
                    stores.Add(operand);
                }
                at += Math.Max(1, instruction.Length);
            }
            return stores;
        }

        private static string Registers(CpuSnapshot s)
        {
            const string names = "NV-BDIZC";
            char[] flags = new char[8];
            for (int i = 0; i < 8; i++)
                flags[i] = (s.Ps & (0x80 >> i)) != 0 ? names[i] : char.ToLowerInvariant(names[i]);
            return string.Format(CultureInfo.InvariantCulture, "A={0:X2} X={1:X2} Y={2:X2} SP={3:X2} P={4}", s.A, s.X, s.Y, s.Sp, new string(flags));
        }

        private string Line(DisassembledInstruction instruction)
        {
            return "$" + Hex4(instruction.Address) + "  " + BitConverter.ToString(instruction.Bytes ?? new byte[0]).Replace("-", " ").PadRight(9) + " " + instruction.Text;
        }

        private string Name(int address)
        {
            foreach (KeyValuePair<string, long> symbol in Symbols)
                if (symbol.Value == address)
                    return " (" + symbol.Key + ")";
            return "";
        }

        private static string Hex4(int value)
        {
            return value.ToString("X4", CultureInfo.InvariantCulture);
        }

        private static SnippetResult Fail(string message)
        {
            return new SnippetResult(false, (message ?? "failed").Split('\n'));
        }
    }
}
