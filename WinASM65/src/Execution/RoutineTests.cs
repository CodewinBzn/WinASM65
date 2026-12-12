using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using WinASM65.Core;
using WinASM65.Cpu;
using WinASM65.Expressions;
using WinASM65.Symbols;

namespace WinASM65.Execution
{
    /// <summary>What a test run is measured against, and how far it may go.</summary>
    public sealed class RoutineTestOptions
    {
        public RoutineTestOptions()
        {
            Cpu = "6502";
            MaxSteps = 2000000;
        }

        public string Cpu { get; set; }

        /// <summary>Instructions one test may run before it counts as never ending.</summary>
        public long MaxSteps { get; set; }

        /// <summary>The processor clock, to turn cycles into time; null reports cycles only.</summary>
        public double? ClockHz { get; set; }

        /// <summary>Cycles in one frame, to say what share of it a routine costs; null leaves that out.</summary>
        public double? CyclesPerFrame { get; set; }

        /// <summary>Counts what each routine costs while the tests run.</summary>
        public bool Profile { get; set; }

        /// <summary>Only the tests with this name (null: all).</summary>
        public string Only { get; set; }

        internal RoutineTestOptions Copy()
        {
            return (RoutineTestOptions)MemberwiseClone();
        }
    }

    /// <summary>One .test or .bench block, and what came of it.</summary>
    public sealed class RoutineTestResult
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public string File { get; set; }
        public int Line { get; set; }
        public bool Passed { get; set; }
        public string Message { get; set; }

        /// <summary>What the test's .log lines wrote, in order, the last run's for a bench.</summary>
        public List<string> Log { get; set; } = new List<string>();

        /// <summary>The line the failure is about (an .expect), or the test's own line.</summary>
        public int FailLine { get; set; }

        public int Runs { get; set; }
        public long Cycles { get; set; }
        public long MinCycles { get; set; }
        public long MaxCycles { get; set; }
        public double AverageCycles { get; set; }
        public long Instructions { get; set; }
        public double? Microseconds { get; set; }
        public double? FramePercent { get; set; }
        public ushort Entry { get; set; }
    }

    /// <summary>What a routine cost over a run: its own instructions, and everything it called.</summary>
    public sealed class RoutineProfileEntry
    {
        public string Name { get; set; }
        public ushort Address { get; set; }
        public long Calls { get; set; }
        public long Instructions { get; set; }
        public long ExclusiveCycles { get; set; }
        public long InclusiveCycles { get; set; }
    }

    public sealed class RoutineTestReport
    {
        public RoutineTestReport()
        {
            Results = new List<RoutineTestResult>();
            Errors = new List<Diagnostic>();
            Profile = new List<RoutineProfileEntry>();
        }

        public string File { get; set; }
        public List<RoutineTestResult> Results { get; private set; }

        /// <summary>The assembler's errors: when there are any, no test ran.</summary>
        public List<Diagnostic> Errors { get; private set; }

        public List<RoutineProfileEntry> Profile { get; private set; }
        public double? ClockHz { get; set; }
        public double? CyclesPerFrame { get; set; }

        public bool Passed
        {
            get { return Errors.Count == 0 && Results.All(r => r.Passed); }
        }
    }

    /// <summary>
    /// Routine tests: <c>.test "name"</c> ... <c>.endtest</c> blocks in a source,
    /// each with <c>.expect expr</c> lines, run on the built-in 6502 with nothing
    /// else attached. <c>.bench "name"[, runs]</c> ... <c>.endbench</c> measures
    /// without checking, and <c>.setup</c> ... <c>.endsetup</c> runs before each.
    /// <para>
    /// The blocks are cut out of the source and assembled after the program at
    /// <c>.testorg</c> ($6000 unless the file says otherwise), every
    /// <c>.expect</c> as a label marking where it is checked. A plain build skips
    /// these blocks, so a file holds its tests and stays the same program.
    /// </para>
    /// </summary>
    public static class RoutineTests
    {
        public const ushort DefaultTestOrigin = 0x6000;

        private const string Prefix = "__wt_";

        private static readonly Regex BlockStart = new Regex(@"^\.(?<kind>test|bench|setup)\b\s*(?<args>.*)$", RegexOptions.IgnoreCase);
        private static readonly Regex BlockEnd = new Regex(@"^\.end(?<kind>test|bench|setup)\b", RegexOptions.IgnoreCase);
        private static readonly Regex ExpectLine = new Regex(@"^\.expect\b\s*(?<args>.*)$", RegexOptions.IgnoreCase);
        private static readonly Regex LabelledCheck = new Regex(@"^(?<label>[-+]+|[A-Za-z_@][\w@]*:)\s*(?<rest>\.(?:log|expect)\b.*)$", RegexOptions.IgnoreCase);
        private static readonly Regex LogLine = new Regex(@"^\.log\b\s*(?<args>.*)$", RegexOptions.IgnoreCase);
        private static readonly Regex LogField = new Regex(@"\{(?<e>[^{}]+?)(?::(?<f>[xXdDbB]\d*))?\}");
        private const int MaxLogLines = 1000;
        private static readonly Regex TestClockLine = new Regex(@"^\.testclock\b\s*(?<args>.*)$", RegexOptions.IgnoreCase);
        private static readonly Regex TestOrgLine = new Regex(@"^\.testorg\b\s*(?<args>.*)$", RegexOptions.IgnoreCase);
        private static readonly Regex WordRef = new Regex(@"\[\[(?<e>[^\[\]]+)\]\]");
        private static readonly Regex ByteRef = new Regex(@"\[(?<e>[^\[\]]+)\]");

        private sealed class Expect
        {
            public string Expression;
            public string Message;
            public int Line;
            public string Label;

            /// <summary>A .log line: Expression is its text, with {expr} fields.</summary>
            public bool IsLog;
        }

        private sealed class Block
        {
            public string Kind;
            public string Name;
            public int Runs = 1;
            public int Line;
            public List<KeyValuePair<int, string>> Body = new List<KeyValuePair<int, string>>();
            public List<Expect> Expects = new List<Expect>();
            public string EntryLabel;
            public string EndLabel;
        }

        /// <summary>The names and lines of the tests in a source, without assembling it.</summary>
        public static IList<RoutineTestResult> Discover(string sourceText, string path)
        {
            List<RoutineTestResult> found = new List<RoutineTestResult>();
            string[] lines = Lines(sourceText);
            for (int i = 0; i < lines.Length; i++)
            {
                Match m = BlockStart.Match(Code(lines[i]));
                if (!m.Success || m.Groups["kind"].Value.Equals("setup", StringComparison.OrdinalIgnoreCase))
                    continue;
                int runs;
                found.Add(new RoutineTestResult
                {
                    Name = NameOf(m.Groups["args"].Value, out runs) ?? ("test " + (found.Count + 1)),
                    Kind = m.Groups["kind"].Value.ToLowerInvariant(),
                    File = path,
                    Line = i + 1,
                    Runs = runs
                });
            }
            return found;
        }

        public static RoutineTestReport RunFile(string path, RoutineTestOptions options)
        {
            string full = Path.GetFullPath(path);
            return Run(File.ReadAllText(full), full, options);
        }

        public static RoutineTestReport Run(string sourceText, string path, RoutineTestOptions options)
        {
            options = (options ?? new RoutineTestOptions()).Copy();
            RoutineTestReport report = new RoutineTestReport
            {
                File = path,
                ClockHz = options.ClockHz,
                CyclesPerFrame = options.CyclesPerFrame
            };

            // Cut the blocks out, line for line, so the program keeps its line numbers.
            string[] lines = Lines(sourceText);
            string[] program = new string[lines.Length];
            List<Block> blocks = new List<Block>();
            Block setup = null;
            Block open = null;
            string testOrg = null;
            for (int i = 0; i < lines.Length; i++)
            {
                string code = Code(lines[i]);
                program[i] = string.Empty;
                if (open != null)
                {
                    Match end = BlockEnd.Match(code);
                    if (end.Success)
                    {
                        if (!end.Groups["kind"].Value.Equals(open.Kind, StringComparison.OrdinalIgnoreCase))
                            report.Errors.Add(Error(path, i + 1, "." + end.Groups[0].Value.TrimStart('.') + " closes ." + open.Kind));
                        open = null;
                        continue;
                    }
                    if (BlockStart.IsMatch(code))
                    {
                        report.Errors.Add(Error(path, i + 1, "a ." + open.Kind + " block cannot hold another block"));
                        continue;
                    }
                    // A label before .log or .expect on the same line: the label stays code.
                    Match labelled = LabelledCheck.Match(code);
                    if (labelled.Success)
                    {
                        open.Body.Add(new KeyValuePair<int, string>(i + 1, labelled.Groups["label"].Value));
                        code = labelled.Groups["rest"].Value;
                    }
                    Match log = LogLine.Match(code);
                    if (log.Success)
                    {
                        string text = log.Groups["args"].Value.Trim();
                        if (text.Length < 2 || text[0] != '"' || text[text.Length - 1] != '"')
                        {
                            report.Errors.Add(Error(path, i + 1, ".log needs a quoted text, with {expression} fields"));
                            continue;
                        }
                        Expect l = new Expect
                        {
                            Expression = text.Substring(1, text.Length - 2),
                            Line = i + 1,
                            IsLog = true,
                            Label = Prefix + "l" + (open == setup ? "s" : blocks.Count.ToString(CultureInfo.InvariantCulture)) + "_" + open.Expects.Count
                        };
                        open.Expects.Add(l);
                        open.Body.Add(new KeyValuePair<int, string>(i + 1, l.Label + ":"));
                        continue;
                    }
                    Match expect = ExpectLine.Match(code);
                    if (expect.Success)
                    {
                        if (open.Kind == "setup")
                        {
                            report.Errors.Add(Error(path, i + 1, ".expect belongs in a .test or a .bench"));
                            continue;
                        }
                        List<string> args = SourceText.SplitArguments(expect.Groups["args"].Value);
                        if (args.Count == 0 || args.Count > 2 || string.IsNullOrWhiteSpace(args[0]))
                        {
                            report.Errors.Add(Error(path, i + 1, ".expect needs an expression and an optional message"));
                            continue;
                        }
                        Expect e = new Expect
                        {
                            Expression = args[0],
                            Message = args.Count == 2 ? Unquote(args[1]) : null,
                            Line = i + 1,
                            Label = Prefix + "e" + blocks.Count + "_" + open.Expects.Count
                        };
                        open.Expects.Add(e);
                        open.Body.Add(new KeyValuePair<int, string>(i + 1, e.Label + ":"));
                        continue;
                    }
                    open.Body.Add(new KeyValuePair<int, string>(i + 1, lines[i]));
                    continue;
                }

                Match start = BlockStart.Match(code);
                if (start.Success)
                {
                    string kind = start.Groups["kind"].Value.ToLowerInvariant();
                    open = new Block { Kind = kind, Line = i + 1 };
                    if (kind == "setup")
                    {
                        if (setup != null)
                            report.Errors.Add(Error(path, i + 1, "only one .setup per file"));
                        setup = open;
                    }
                    else
                    {
                        int runs;
                        open.Name = NameOf(start.Groups["args"].Value, out runs) ?? (kind + " " + (blocks.Count + 1));
                        open.Runs = kind == "bench" ? Math.Max(1, runs) : 1;
                        blocks.Add(open);
                    }
                    continue;
                }
                if (ExpectLine.IsMatch(code) || LogLine.IsMatch(code))
                {
                    report.Errors.Add(Error(path, i + 1, ".expect belongs in a .test or a .bench"));
                    continue;
                }
                Match clock = TestClockLine.Match(code);
                if (clock.Success)
                {
                    // .testclock hz[, cyclesPerFrame]: the file's own machine, for time and frame share.
                    List<string> parts = SourceText.SplitArguments(clock.Groups["args"].Value);
                    double hz, frame = 0;
                    if (parts.Count < 1 || parts.Count > 2
                        || !double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hz) || hz <= 0
                        || (parts.Count == 2 && (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out frame) || frame <= 0)))
                    {
                        report.Errors.Add(Error(path, i + 1, ".testclock needs a clock in Hz and, optionally, the cycles in one frame"));
                        continue;
                    }
                    options.ClockHz = report.ClockHz = hz;
                    if (parts.Count == 2)
                        options.CyclesPerFrame = report.CyclesPerFrame = frame;
                    continue;
                }
                Match org = TestOrgLine.Match(code);
                if (org.Success)
                {
                    testOrg = org.Groups["args"].Value.Trim();
                    continue;
                }
                program[i] = lines[i];
            }
            if (open != null)
                report.Errors.Add(Error(path, open.Line, "." + open.Kind + " is never closed (.end" + open.Kind + ")"));
            if (report.Errors.Count > 0)
                return report;

            // The tests after the program, each line remembered so an error names it.
            StringBuilder source = new StringBuilder();
            foreach (string line in program)
                source.Append(line).Append('\n');
            List<int> origin = new List<int>();
            int generatedStart = program.Length;
            Action<string, int> add = (text, line) =>
            {
                source.Append(text).Append('\n');
                origin.Add(line);
            };
            add(".org " + (string.IsNullOrEmpty(testOrg) ? "$" + DefaultTestOrigin.ToString("X4") : testOrg), 0);
            if (setup != null)
            {
                add(Prefix + "setup:", setup.Line);
                foreach (KeyValuePair<int, string> line in setup.Body)
                    add(line.Value, line.Key);
                add(Prefix + "setup_end: nop", setup.Line);
            }
            for (int b = 0; b < blocks.Count; b++)
            {
                Block block = blocks[b];
                block.EntryLabel = Prefix + "t" + b;
                block.EndLabel = Prefix + "t" + b + "_end";
                add(block.EntryLabel + ":", block.Line);
                foreach (KeyValuePair<int, string> line in block.Body)
                    add(line.Value, line.Key);
                add(block.EndLabel + ": nop", block.Line);
            }

            AssemblerEngine engine = new AssemblerEngine(CpuFactory.Create(options.Cpu));
            AssemblyResult assembled;
            string previous = Directory.GetCurrentDirectory();
            string folder = Path.GetDirectoryName(path);
            try
            {
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                    Directory.SetCurrentDirectory(folder);
                assembled = engine.AssembleSource(source.ToString(), null, path);
            }
            finally
            {
                Directory.SetCurrentDirectory(previous);
            }
            foreach (Diagnostic d in assembled.Diagnostics)
            {
                if (d.Severity != DiagnosticSeverity.Error)
                    continue;
                report.Errors.Add(MapBack(d, path, generatedStart, origin));
            }
            if (report.Errors.Count > 0 || !assembled.Success)
            {
                if (report.Errors.Count == 0)
                    report.Errors.Add(Error(path, 0, "the source does not assemble"));
                return report;
            }

            ISymbolResolver symbols = engine.ScopeManager;
            Func<string, ushort> address = name =>
            {
                Value v;
                return symbols.TryResolveSymbol(name, out v) ? (ushort)v.AsInteger : (ushort)0;
            };
            List<KeyValuePair<ushort, byte[]>> image = Segments(engine, assembled);
            Profiler profiler = options.Profile ? new Profiler(CodeLabels(engine, image)) : null;

            foreach (Block block in blocks)
            {
                if (options.Only != null && !string.Equals(options.Only, block.Name, StringComparison.Ordinal))
                    continue;
                RoutineTestResult result = new RoutineTestResult
                {
                    Name = block.Name,
                    Kind = block.Kind,
                    File = path,
                    Line = block.Line,
                    FailLine = block.Line,
                    Entry = address(block.EntryLabel),
                    Passed = true,
                    MinCycles = long.MaxValue
                };
                Dictionary<ushort, List<Expect>> checks = new Dictionary<ushort, List<Expect>>();
                foreach (Expect e in block.Expects.Concat(setup != null ? setup.Expects : new List<Expect>()))
                {
                    ushort at = address(e.Label);
                    List<Expect> list;
                    if (!checks.TryGetValue(at, out list))
                        checks[at] = list = new List<Expect>();
                    list.Add(e);
                }

                Cpu6502Core cpu = new Cpu6502Core(new RamBus());
                foreach (KeyValuePair<ushort, byte[]> segment in image)
                    cpu.Load(segment.Key, segment.Value);
                Begin(cpu);
                if (setup != null)
                {
                    cpu.PC = address(Prefix + "setup");
                    string failure = RunTo(cpu, address(Prefix + "setup_end"), checks, symbols, options, profiler, cpu.Cycles, null, result.Log);
                    if (failure != null)
                    {
                        Fail(result, "setup: " + failure, setup.Line);
                        report.Results.Add(result);
                        continue;
                    }
                }

                long total = 0;
                List<string> setupLog = new List<string>(result.Log);
                for (int run = 0; run < block.Runs && result.Passed; run++)
                {
                    result.Log = new List<string>(setupLog);
                    cpu.PC = result.Entry;
                    cpu.SP = 0xFF;
                    long startCycles = cpu.Cycles;
                    long startInstructions = cpu.Instructions;
                    int failLine = block.Line;
                    string failure = RunTo(cpu, address(block.EndLabel), checks, symbols, options, profiler, startCycles, line => failLine = line, result.Log);
                    long cycles = cpu.Cycles - startCycles;
                    if (failure != null)
                    {
                        Fail(result, failure, failLine);
                        break;
                    }
                    total += cycles;
                    result.Runs = run + 1;
                    result.Instructions = cpu.Instructions - startInstructions;
                    result.MinCycles = Math.Min(result.MinCycles, cycles);
                    result.MaxCycles = Math.Max(result.MaxCycles, cycles);
                }
                if (result.Runs > 0)
                {
                    result.AverageCycles = (double)total / result.Runs;
                    result.Cycles = result.Runs == 1 ? total : (long)Math.Round(result.AverageCycles);
                    if (options.ClockHz > 0)
                        result.Microseconds = result.AverageCycles / options.ClockHz.Value * 1e6;
                    if (options.CyclesPerFrame > 0)
                        result.FramePercent = result.AverageCycles / options.CyclesPerFrame.Value * 100;
                }
                else
                {
                    result.MinCycles = 0;
                }
                report.Results.Add(result);
            }
            if (profiler != null)
                report.Profile.AddRange(profiler.Report());
            return report;
        }

        /// <summary>A line of the report, for a console.</summary>
        public static string Describe(RoutineTestResult r)
        {
            List<string> extra = new List<string>();
            if (r.Microseconds.HasValue)
                extra.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0} µs", r.Microseconds.Value));
            if (r.FramePercent.HasValue)
                extra.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.00} % of a frame", r.FramePercent.Value));
            string time = r.Cycles.ToString(CultureInfo.InvariantCulture) + " cycles" + (extra.Count > 0 ? ", " + string.Join(", ", extra) : "");
            if (r.Kind == "bench" && r.Runs > 1)
            {
                time = string.Format(CultureInfo.InvariantCulture, "{0} runs: min {1}, max {2}, avg {3:0.0} cycles", r.Runs, r.MinCycles, r.MaxCycles, r.AverageCycles)
                    + (extra.Count > 0 ? " (" + string.Join(", ", extra) + ")" : "");
            }
            return (r.Passed ? "PASS " : "FAIL ") + r.Name + " - " + (r.Passed ? time : r.Message);
        }

        // ------------------------------------------------------------------ running

        private static void Begin(Cpu6502Core cpu)
        {
            cpu.SP = 0xFF;
            cpu.A = 0;
            cpu.X = 0;
            cpu.Y = 0;
            cpu.Carry = false;
            cpu.Zero = false;
            cpu.Negative = false;
            cpu.Overflow = false;
            cpu.Decimal = false;
            cpu.InterruptDisable = true;
        }

        /// <summary>Runs until <paramref name="end"/>; the failure, or null.</summary>
        private static string RunTo(Cpu6502Core cpu, ushort end, Dictionary<ushort, List<Expect>> checks, ISymbolResolver symbols,
            RoutineTestOptions options, Profiler profiler, long startCycles = 0, Action<int> failedAt = null, List<string> log = null)
        {
            for (long step = 0; step < options.MaxSteps; step++)
            {
                ushort pc = cpu.PC;
                List<Expect> here;
                if (checks != null && checks.TryGetValue(pc, out here))
                {
                    foreach (Expect e in here)
                    {
                        if (e.IsLog)
                        {
                            if (log != null && log.Count < MaxLogLines)
                                log.Add(Format(cpu, e, symbols, startCycles));
                            else if (log != null && log.Count == MaxLogLines)
                                log.Add("... (.log stops after " + MaxLogLines + " lines)");
                            continue;
                        }
                        string failure = Check(cpu, e, symbols, startCycles);
                        if (failure != null)
                        {
                            if (failedAt != null)
                                failedAt(e.Line);
                            return failure;
                        }
                    }
                }
                if (pc == end)
                    return null;
                byte opcode = cpu[pc];
                if (opcode == 0x00)
                    return "BRK at $" + pc.ToString("X4") + " (code ran into empty memory, or a routine fell through)";
                long before = cpu.Cycles;
                try
                {
                    cpu.Step();
                }
                catch (NotSupportedException ex)
                {
                    return ex.Message.Split('.')[0];
                }
                if (profiler != null)
                    profiler.Record(cpu, pc, opcode, cpu.Cycles - before, before);
            }
            return "did not finish within " + options.MaxSteps.ToString(CultureInfo.InvariantCulture)
                + " instructions (an endless loop?); it was at $" + cpu.PC.ToString("X4");
        }

        private static readonly IExpressionEvaluator engineEvaluator = new ExpressionEvaluator(new Tokenizer());

        /// <summary>A .log line with its {expr[:x2]} fields filled in.</summary>
        private static string Format(Cpu6502Core cpu, Expect e, ISymbolResolver symbols, long startCycles)
        {
            MachineResolver machine = new MachineResolver(cpu, symbols, cpu.Cycles - startCycles);
            string text = LogField.Replace(e.Expression, m =>
            {
                string error;
                long? value = Evaluate(cpu, machine, m.Groups["e"].Value, out error);
                if (!value.HasValue)
                    return "{" + m.Groups["e"].Value + ": " + error + "}";
                string format = m.Groups["f"].Success ? m.Groups["f"].Value : null;
                if (format == null)
                    return value.Value.ToString(CultureInfo.InvariantCulture);
                char kind = char.ToLowerInvariant(format[0]);
                int width = format.Length > 1 ? int.Parse(format.Substring(1), CultureInfo.InvariantCulture) : 0;
                if (kind == 'x')
                    return value.Value.ToString((format[0] == 'X' ? "X" : "x") + width, CultureInfo.InvariantCulture);
                if (kind == 'b')
                    return Convert.ToString(value.Value, 2).PadLeft(width, '0');
                return value.Value.ToString("D" + width, CultureInfo.InvariantCulture);
            });
            return "line " + e.Line.ToString(CultureInfo.InvariantCulture) + ": " + text;
        }

        /// <summary>An expression with registers, flags, cycles and [addr]; null with the reason when it cannot be read.</summary>
        private static long? Evaluate(Cpu6502Core cpu, MachineResolver machine, string expression, out string error)
        {
            string failure = null;
            Func<Match, bool, string> memory = (m, word) =>
            {
                ExpressionResult at = engineEvaluator.Evaluate(m.Groups["e"].Value, machine);
                if (at.HasError || !at.IsResolved)
                {
                    failure = failure ?? (at.HasError ? at.Error : "undefined");
                    return "0";
                }
                ushort address = (ushort)at.Value.AsInteger;
                return (word ? cpu.Peek16(address) : cpu[address]).ToString(CultureInfo.InvariantCulture);
            };
            string text = WordRef.Replace(expression, m => memory(m, true));
            text = ByteRef.Replace(text, m => memory(m, false));
            if (failure == null)
            {
                ExpressionResult result = engineEvaluator.Evaluate(text, machine);
                if (result.HasError)
                    failure = result.Error;
                else if (!result.IsResolved)
                    failure = "undefined " + string.Join(", ", result.UndefinedSymbols);
                else
                {
                    error = null;
                    return result.Value.AsInteger;
                }
            }
            error = failure;
            return null;
        }

        private static string Check(Cpu6502Core cpu, Expect e, ISymbolResolver symbols, long startCycles)
        {
            MachineResolver machine = new MachineResolver(cpu, symbols, cpu.Cycles - startCycles);
            List<string> reads = new List<string>();
            string text = e.Expression;
            string error = null;
            Func<Match, bool, string> memory = (m, word) =>
            {
                ExpressionResult at = engineEvaluator.Evaluate(m.Groups["e"].Value, machine);
                if (at.HasError || !at.IsResolved)
                {
                    error = error ?? ("cannot read [" + m.Groups["e"].Value + "]: " + (at.HasError ? at.Error : "undefined"));
                    return "0";
                }
                ushort address = (ushort)at.Value.AsInteger;
                int value = word ? cpu.Peek16(address) : cpu[address];
                reads.Add((word ? "[[" : "[") + m.Groups["e"].Value.Trim() + (word ? "]]" : "]") + "=$" + value.ToString(word ? "X4" : "X2"));
                return value.ToString(CultureInfo.InvariantCulture);
            };
            text = WordRef.Replace(text, m => memory(m, true));
            text = ByteRef.Replace(text, m => memory(m, false));
            if (error != null)
                return error;

            ExpressionResult result = engineEvaluator.Evaluate(text, machine);
            if (result.HasError)
                return ".expect " + e.Expression + ": " + result.Error;
            if (!result.IsResolved)
                return ".expect " + e.Expression + ": undefined " + string.Join(", ", result.UndefinedSymbols);
            if (result.Value.ToBoolean())
                return null;

            StringBuilder why = new StringBuilder();
            why.Append(e.Message ?? ("expected " + e.Expression.Trim()));
            why.Append(" — ");
            why.AppendFormat(CultureInfo.InvariantCulture, "A=${0:X2} ({0}) X=${1:X2} Y=${2:X2} SP=${3:X2} C={4} Z={5} N={6} V={7}",
                cpu.A, cpu.X, cpu.Y, cpu.SP, cpu.Carry ? 1 : 0, cpu.Zero ? 1 : 0, cpu.Negative ? 1 : 0, cpu.Overflow ? 1 : 0);
            if (reads.Count > 0)
                why.Append(' ').Append(string.Join(" ", reads));
            if (Regex.IsMatch(e.Expression, @"\bcycles\b", RegexOptions.IgnoreCase))
                why.Append(" cycles=").Append(machine.Cycles.ToString(CultureInfo.InvariantCulture));
            return why.ToString();
        }

        /// <summary>The registers and flags by name, then the program's symbols.</summary>
        private sealed class MachineResolver : ISymbolResolver
        {
            private readonly Cpu6502Core _cpu;
            private readonly ISymbolResolver _symbols;

            public MachineResolver(Cpu6502Core cpu, ISymbolResolver symbols, long cycles)
            {
                _cpu = cpu;
                _symbols = symbols;
                Cycles = cycles;
            }

            public long Cycles { get; private set; }

            public bool TryResolveSymbol(string name, out Value value)
            {
                long? register = Register(name);
                if (register.HasValue)
                {
                    value = Value.FromInteger(register.Value);
                    return true;
                }
                if (_symbols != null)
                    return _symbols.TryResolveSymbol(name, out value);
                value = default(Value);
                return false;
            }

            private long? Register(string name)
            {
                switch (name.ToUpperInvariant())
                {
                    case "A": return _cpu.A;
                    case "X": return _cpu.X;
                    case "Y": return _cpu.Y;
                    case "SP": return _cpu.SP;
                    case "PC": return _cpu.PC;
                    case "P": return _cpu.Status;
                    case "C": return _cpu.Carry ? 1 : 0;
                    case "Z": return _cpu.Zero ? 1 : 0;
                    case "N": return _cpu.Negative ? 1 : 0;
                    case "V": return _cpu.Overflow ? 1 : 0;
                    case "D": return _cpu.Decimal ? 1 : 0;
                    case "I": return _cpu.InterruptDisable ? 1 : 0;
                    case "CYCLES": return Cycles;
                    default: return null;
                }
            }
        }

        // ------------------------------------------------------------------ image

        /// <summary>The assembled bytes cut at each .org, with the address each part loads at.</summary>
        private static List<KeyValuePair<ushort, byte[]>> Segments(AssemblerEngine engine, AssemblyResult assembled)
        {
            byte[] bytes = assembled.OutputBytes;
            List<KeyValuePair<ushort, byte[]>> parts = new List<KeyValuePair<ushort, byte[]>>();
            List<Output.EmitterOrigin> origins = engine.Emitter.Origins.OrderBy(o => o.BufferOffset).ToList();
            if (origins.Count == 0 || origins[0].BufferOffset > 0)
                origins.Insert(0, new Output.EmitterOrigin(0, assembled.OriginAddress));
            for (int i = 0; i < origins.Count; i++)
            {
                int start = origins[i].BufferOffset;
                int end = i + 1 < origins.Count ? origins[i + 1].BufferOffset : bytes.Length;
                if (end <= start)
                    continue;
                byte[] part = new byte[end - start];
                Array.Copy(bytes, start, part, 0, part.Length);
                parts.Add(new KeyValuePair<ushort, byte[]>(origins[i].Address, part));
            }
            return parts;
        }

        /// <summary>The program's labels that point into its code, lowest first.</summary>
        private static List<KeyValuePair<ushort, string>> CodeLabels(AssemblerEngine engine, List<KeyValuePair<ushort, byte[]>> image)
        {
            ScopeManager scopes = engine.ScopeManager as ScopeManager;
            List<KeyValuePair<ushort, string>> labels = new List<KeyValuePair<ushort, string>>();
            if (scopes == null)
                return labels;
            foreach (KeyValuePair<string, long> pair in scopes.GlobalScope.SymbolTable)
            {
                if (pair.Key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("__", StringComparison.Ordinal) || pair.Key.IndexOf('@') >= 0)
                    continue;
                if (pair.Value < 0 || pair.Value > 0xFFFF)
                    continue;
                ushort at = (ushort)pair.Value;
                if (image.Any(s => at >= s.Key && at < s.Key + s.Value.Length))
                    labels.Add(new KeyValuePair<ushort, string>(at, pair.Key));
            }
            // One name per address: the first in alphabetical order, so a report does not change from run to run.
            return labels.GroupBy(l => l.Key).Select(g => g.OrderBy(l => l.Value, StringComparer.OrdinalIgnoreCase).First())
                .OrderBy(l => l.Key).ToList();
        }

        // ------------------------------------------------------------------ helpers

        private static string[] Lines(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }

        private static string Code(string line)
        {
            return SourceText.StripComment(line ?? string.Empty).Trim();
        }

        private static string NameOf(string args, out int runs)
        {
            runs = 1;
            List<string> parts = SourceText.SplitArguments(args ?? string.Empty);
            if (parts.Count > 1)
            {
                int n;
                if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    runs = n;
            }
            return parts.Count > 0 && parts[0].Length > 0 ? Unquote(parts[0]) : null;
        }

        private static string Unquote(string text)
        {
            text = text.Trim();
            return text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"' ? text.Substring(1, text.Length - 2) : text;
        }

        private static void Fail(RoutineTestResult result, string message, int line)
        {
            result.Passed = false;
            result.Message = message;
            result.FailLine = line;
        }

        private static Diagnostic Error(string path, int line, string message)
        {
            return new Diagnostic(new SourceLocation(path, line), message);
        }

        private static Diagnostic MapBack(Diagnostic d, string path, int generatedStart, List<int> origin)
        {
            int line = d.Location.LineNumber;
            if (string.Equals(d.Location.FilePath, path, StringComparison.OrdinalIgnoreCase) && line > generatedStart)
            {
                int index = line - generatedStart - 1;
                line = index >= 0 && index < origin.Count ? origin[index] : 0;
                return new Diagnostic(new SourceLocation(path, line), d.Message, d.Severity);
            }
            return d;
        }
    }
}
