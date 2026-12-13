using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace WinASM65.Monitor.Emulators
{
    /// <summary>
    /// AppleWin offers no remote debugger, but runs the commands of
    /// <c>DebuggerAutoRun.txt</c> (next to AppleWin.exe) when it starts. This writes
    /// the program's symbols (<c>symasm NAME = ADDR</c>) and breakpoints
    /// (<c>bpx ADDR</c>) there, between two marker lines: what the user wrote
    /// around them is kept. A breakpoint opens AppleWin's own debugger.
    /// </summary>
    public static class AppleWinScript
    {
        public const string FileName = "DebuggerAutoRun.txt";
        public const string Begin = "// WinASM65 begin: written at each launch, edits here are lost";
        public const string End = "// WinASM65 end";

        /// <summary>Writes the block into the file of the AppleWin folder; returns the file's path.</summary>
        public static string Write(string appleWinFolder, IEnumerable<KeyValuePair<string, long>> symbols, IEnumerable<int> breakpoints)
        {
            string path = Path.Combine(appleWinFolder, FileName);
            string existing = File.Exists(path) ? File.ReadAllText(path) : "";
            File.WriteAllText(path, Merge(existing, Commands(symbols, breakpoints)));
            return path;
        }

        /// <summary>The commands: symbols first, so that the breakpoints show by name.</summary>
        public static IReadOnlyList<string> Commands(IEnumerable<KeyValuePair<string, long>> symbols, IEnumerable<int> breakpoints)
        {
            List<string> lines = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, long> symbol in (symbols ?? Enumerable.Empty<KeyValuePair<string, long>>())
                .OrderBy(s => s.Value).ThenBy(s => s.Key, StringComparer.OrdinalIgnoreCase))
            {
                // Labels only: constants above $FFFF and names AppleWin would not read are left out.
                if (symbol.Value < 0 || symbol.Value > 0xFFFF || !Readable(symbol.Key) || !seen.Add(symbol.Key))
                    continue;
                lines.Add("symasm " + symbol.Key + " = " + ((int)symbol.Value).ToString("X4", CultureInfo.InvariantCulture));
            }
            foreach (int address in (breakpoints ?? Enumerable.Empty<int>()).Distinct().OrderBy(a => a))
                lines.Add("bpx " + address.ToString("X4", CultureInfo.InvariantCulture));
            return lines;
        }

        /// <summary>The text with its WinASM65 block replaced (or added at the end).</summary>
        public static string Merge(string existing, IReadOnlyList<string> commands)
        {
            List<string> kept = new List<string>();
            bool inside = false;
            foreach (string line in (existing ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                if (line.TrimEnd() == Begin) { inside = true; continue; }
                if (inside) { if (line.TrimEnd() == End) inside = false; continue; }
                kept.Add(line);
            }
            while (kept.Count > 0 && kept[kept.Count - 1].Trim().Length == 0)
                kept.RemoveAt(kept.Count - 1);

            StringBuilder text = new StringBuilder();
            foreach (string line in kept)
                text.Append(line).Append("\r\n");
            text.Append(Begin).Append("\r\n");
            foreach (string command in commands)
                text.Append(command).Append("\r\n");
            text.Append(End).Append("\r\n");
            return text.ToString();
        }

        private static bool Readable(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 51 || char.IsDigit(name[0]))
                return false;
            foreach (char c in name)
            {
                if (!(c == '_' || c == '.' || (c < 128 && char.IsLetterOrDigit(c))))
                    return false;
            }
            return true;
        }
    }
}
