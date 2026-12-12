using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinASM65.Core;
using WinASM65.Execution;

namespace WinASM65.Tooling
{
    /// <summary>
    /// <c>--test file.asm</c>: runs a source's routine tests and benches on the
    /// built-in 6502. Text for a console; with --json, one document for the editor.
    /// The exit code is 0 when everything passed, 1 otherwise, 2 for bad arguments.
    /// </summary>
    public static class TestCommand
    {
        public static int Run(string[] args)
        {
            string file = null;
            bool json = false;
            RoutineTestOptions options = new RoutineTestOptions();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--json": json = true; break;
                    case "--profile": options.Profile = true; break;
                    case "--only":
                        if (++i >= args.Length) return Usage();
                        options.Only = args[i];
                        break;
                    case "--clock":
                    case "--frame":
                        double number;
                        string name = args[i];
                        if (++i >= args.Length || !double.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out number) || number <= 0) return Usage();
                        if (name == "--clock") options.ClockHz = number; else options.CyclesPerFrame = number;
                        break;
                    case "--max-steps":
                        long steps;
                        if (++i >= args.Length || !long.TryParse(args[i], out steps)) return Usage();
                        options.MaxSteps = steps;
                        break;
                    default:
                        if (file != null || args[i].StartsWith("--", StringComparison.Ordinal)) return Usage();
                        file = args[i];
                        break;
                }
            }
            if (file == null)
                return Usage();
            if (!File.Exists(file))
            {
                Console.Error.WriteLine(file + ": no such file");
                return 2;
            }

            Console.OutputEncoding = System.Text.Encoding.UTF8;
            RoutineTestReport report = RoutineTests.RunFile(file, options);
            if (json)
                Console.WriteLine(ToJson(report).ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
            else
                WriteText(report);
            return report.Passed ? 0 : 1;
        }

        private static int Usage()
        {
            Console.Error.WriteLine("usage: --test <file.asm> [--json] [--profile] [--only name] [--clock hz] [--frame cycles] [--max-steps n]");
            return 2;
        }

        private static void WriteText(RoutineTestReport report)
        {
            foreach (Diagnostic d in report.Errors)
                Console.WriteLine(d.Location.FilePath + ":" + d.Location.LineNumber + ": error: " + d.Message);
            foreach (RoutineTestResult r in report.Results)
            {
                Console.WriteLine(RoutineTests.Describe(r));
                foreach (string line in r.Log)
                    Console.WriteLine("  | " + line);
                if (!r.Passed)
                    Console.WriteLine("  at " + r.File + ":" + r.FailLine);
            }
            if (report.Profile.Count > 0)
            {
                Console.WriteLine();
                bool frame = report.CyclesPerFrame > 0;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-28} {1,6} {2,10} {3,10}", "routine", "calls", "inclusive", "exclusive")
                    + (frame ? string.Format(CultureInfo.InvariantCulture, " {0,8}", "% frame") : ""));
                foreach (RoutineProfileEntry p in report.Profile)
                {
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-28} {1,6} {2,10} {3,10}", p.Name, p.Calls, p.InclusiveCycles, p.ExclusiveCycles)
                        + (frame ? string.Format(CultureInfo.InvariantCulture, " {0,8:0.00}", p.InclusiveCycles / report.CyclesPerFrame.Value * 100) : ""));
                }
            }
            int passed = report.Results.Count(r => r.Passed);
            Console.WriteLine();
            Console.WriteLine(report.Errors.Count > 0
                ? "the source does not assemble: no test ran"
                : passed + " of " + report.Results.Count + " passed");
        }

        public static JsonObject ToJson(RoutineTestReport report)
        {
            JsonArray errors = new JsonArray();
            foreach (Diagnostic d in report.Errors)
                errors.Add(new JsonObject { ["file"] = d.Location.FilePath, ["line"] = d.Location.LineNumber, ["message"] = d.Message });
            JsonArray results = new JsonArray();
            foreach (RoutineTestResult r in report.Results)
            {
                results.Add(new JsonObject
                {
                    ["name"] = r.Name,
                    ["kind"] = r.Kind,
                    ["file"] = r.File,
                    ["line"] = r.Line,
                    ["passed"] = r.Passed,
                    ["message"] = r.Message,
                    ["failLine"] = r.FailLine,
                    ["entry"] = r.Entry,
                    ["runs"] = r.Runs,
                    ["cycles"] = r.Cycles,
                    ["minCycles"] = r.MinCycles,
                    ["maxCycles"] = r.MaxCycles,
                    ["averageCycles"] = r.AverageCycles,
                    ["instructions"] = r.Instructions,
                    ["microseconds"] = r.Microseconds,
                    ["framePercent"] = r.FramePercent,
                    ["summary"] = RoutineTests.Describe(r),
                    ["log"] = new JsonArray(r.Log.Select(l => (JsonNode)JsonValue.Create(l)).ToArray())
                });
            }
            JsonArray profile = new JsonArray();
            foreach (RoutineProfileEntry p in report.Profile)
            {
                profile.Add(new JsonObject
                {
                    ["name"] = p.Name,
                    ["address"] = p.Address,
                    ["calls"] = p.Calls,
                    ["instructions"] = p.Instructions,
                    ["inclusiveCycles"] = p.InclusiveCycles,
                    ["exclusiveCycles"] = p.ExclusiveCycles
                });
            }
            return new JsonObject
            {
                ["file"] = report.File,
                ["passed"] = report.Passed,
                ["clockHz"] = report.ClockHz,
                ["cyclesPerFrame"] = report.CyclesPerFrame,
                ["errors"] = errors,
                ["results"] = results,
                ["profile"] = profile
            };
        }
    }
}
