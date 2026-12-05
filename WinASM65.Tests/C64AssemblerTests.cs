using System;
using System.Diagnostics;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using WinASM65.Core;
using WinASM65.Cpu;
using WinASM65.Projects;

namespace WinASM65.Tests
{
    /// <summary>
    /// WinASM65 C64, the assembler that runs on the Commodore 64
    /// (example_c64_asm). The PC builds its image; the samples assemble on the
    /// PC; and, when VICE is at hand, the same samples assembled by the IDE in
    /// VICE give the same bytes, which is the whole point of it.
    /// </summary>
    [TestClass]
    public class C64AssemblerTests
    {
        private static readonly string[] Samples = { "demo.s", "modes.s", "macros.s", "apple2.s", "nes_rom.s" };

        private static string RepositoryRoot()
        {
            DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "WinASM65.sln")))
                dir = dir.Parent;
            Assert.IsNotNull(dir, "the repository root was not found");
            return dir.FullName;
        }

        private static string Example()
        {
            return Path.Combine(RepositoryRoot(), "example_c64_asm");
        }

        private static void CopyTree(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (string file in Directory.GetFiles(source))
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            foreach (string dir in Directory.GetDirectories(source))
            {
                if (Path.GetFileName(dir) != "build")
                    CopyTree(dir, Path.Combine(target, Path.GetFileName(dir)));
            }
        }

        [TestMethod]
        public void TheIdeImageBuildsAndFitsItsRoom()
        {
            string temp = Path.Combine(Path.GetTempPath(), "winasm65-c64-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyTree(Example(), temp);
                ProjectBuildResult build = ProjectSession.Open(Path.Combine(temp, "config.json")).Build();
                Assert.IsTrue(build.Success, string.Join("\n", build.Diagnostics));
                // the image is the raw object: the BASIC line's link comes first,
                // the PRG header is added when the file is published
                Assert.AreEqual(0x0B, build.Image[0]);
                Assert.AreEqual(0x08, build.Image[1], "the BASIC line at $0801 links to $080B");
                Assert.AreEqual(0x9E, build.Image[4], "a SYS token");
                // the boot at $0801 then the body that moves to $9000: the file
                // must stay below the text buffer ($4000) once loaded
                Assert.IsTrue(build.Image.Length < 0x4000 - 0x0801, "the IDE image is " + build.Image.Length + " bytes");
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch (IOException) { }
            }
        }

        [TestMethod]
        public void TheSamplesAssembleOnThePc()
        {
            foreach (string sample in Samples)
            {
                string source = Path.Combine(Example(), "samples", sample);
                string temp = Path.Combine(Path.GetTempPath(), "winasm65-c64-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                try
                {
                    AssemblyResult result = new AssemblerFactory()
                        .Create(new AssemblerOptions { Cpu = CpuFactory.Create("6502") })
                        .Assemble(source, Path.Combine(temp, "s.o"));
                    Assert.IsTrue(result.Success, sample + ": " + string.Join("\n", result.Diagnostics));
                    Assert.IsTrue(result.OutputBytes.Length > 0, sample + " assembles to nothing");
                    foreach (string line in File.ReadAllLines(source))
                        Assert.IsTrue(line.Length <= 40, sample + " has a line over 40 columns: " + line);
                }
                finally
                {
                    try { Directory.Delete(temp, true); } catch (IOException) { }
                }
            }
        }

        [TestMethod]
        public void TheIdeAssemblesTheSamplesToTheSameBytesInVice()
        {
            string vice = FindVice();
            if (vice == null)
                Assert.Inconclusive("VICE (x64sc) was not found: set WINASM65_VICE to x64sc.exe");
            string exe = Path.Combine(AppContext.BaseDirectory, "WinASM65.exe");
            if (!File.Exists(exe))
                Assert.Inconclusive("WinASM65.exe is not beside the tests");

            string temp = Path.Combine(Path.GetTempPath(), "winasm65-c64-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyTree(Example(), temp);
                // the copy's config points at the VICE found
                string config = Path.Combine(temp, "config.json");
                JObject json = JObject.Parse(File.ReadAllText(config));
                json["Emulator"]["Path"] = vice;
                File.WriteAllText(config, json.ToString());

                string build = RunScript(temp, "build.ps1", "", exe);
                Assert.IsTrue(File.Exists(Path.Combine(temp, "build", "c64asm.d64")), "build.ps1 made no disk:\n" + build);
                foreach (string sample in Samples)
                {
                    string report = RunScript(temp, Path.Combine("tools", "golden.ps1"), sample, exe);
                    StringAssert.Contains(report, "golden OK", sample + ":\n" + report);
                }
            }
            finally
            {
                try { Directory.Delete(temp, true); } catch (IOException) { }
            }
        }

        private static string FindVice()
        {
            string fromEnvironment = Environment.GetEnvironmentVariable("WINASM65_VICE");
            if (!string.IsNullOrEmpty(fromEnvironment) && File.Exists(fromEnvironment))
                return fromEnvironment;
            try
            {
                JObject json = JObject.Parse(File.ReadAllText(Path.Combine(Example(), "config.json")));
                string path = (string)json["Emulator"]["Path"];
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    return path;
            }
            catch (Exception)
            {
            }
            return null;
        }

        private static string RunScript(string directory, string script, string argument, string exe)
        {
            ProcessStartInfo start = new ProcessStartInfo("powershell.exe");
            start.Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(directory, script) + "\" " + argument;
            start.WorkingDirectory = directory;
            start.UseShellExecute = false;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.Environment["WINASM65_EXE"] = exe;
            using (Process process = Process.Start(start))
            {
                string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                if (!process.WaitForExit(600000))
                {
                    process.Kill();
                    Assert.Fail(script + " did not finish");
                }
                return output;
            }
        }
    }
}
