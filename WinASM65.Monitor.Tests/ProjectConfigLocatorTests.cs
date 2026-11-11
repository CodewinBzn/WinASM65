using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Monitor.Shell;

namespace WinASM65.Monitor.Tests
{
    /// <summary>
    /// Which configuration governs a source. A project is not obliged to call
    /// its configuration config.json: Iron_Shot calls it game.json and names it
    /// in launch.json, and the editor must find it all the same.
    /// </summary>
    [TestClass]
    public class ProjectConfigLocatorTests
    {
        private string _root;

        [TestInitialize]
        public void Setup()
        {
            _root = Path.Combine(Path.GetTempPath(), "WinASM65Locator_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_root, "src", "lib"));
            Directory.CreateDirectory(Path.Combine(_root, ".vscode"));
            File.WriteAllText(Path.Combine(_root, "src", "main.asm"), "  .org $C000\n  .include \"lib/inc.asm\"\n");
            File.WriteAllText(Path.Combine(_root, "src", "lib", "inc.asm"), "  nop\n");
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { Directory.Delete(_root, true); } catch (IOException) { }
        }

        private void Config(string name)
        {
            File.WriteAllText(Path.Combine(_root, name),
                "{ \"Input\": [ { \"FileName\": \"src/main.asm\", \"Dependencies\": [] } ],"
                + " \"Output\": { \"ObjectFile\": \"out.bin\", \"Files\": [ { \"FileName\": \"src/main.o\" } ] } }");
        }

        private string Main { get { return Path.Combine(_root, "src", "main.asm"); } }
        private string Include { get { return Path.Combine(_root, "src", "lib", "inc.asm"); } }

        [TestMethod]
        public void AConfigurationNamedByLaunchJsonGovernsItsInputs()
        {
            Config("game.json");
            File.WriteAllText(Path.Combine(_root, ".vscode", "launch.json"),
                "{ // vscode\n \"configurations\": [ { \"type\": \"winasm65\", \"config\": \"${workspaceFolder}/game.json\" } ] }");

            ProjectGovernance verdict = ProjectConfigLocator.Locate(Main, _root);
            Assert.IsTrue(verdict.Governed);
            Assert.AreEqual("game.json", verdict.Configuration);
            Assert.AreEqual(Path.Combine(_root, "game.json"), ProjectConfigLocator.Nearest(Include, _root));
        }

        [TestMethod]
        public void AnyJsonWithAnInputSectionIsAConfiguration()
        {
            Config("autre.json");
            File.WriteAllText(Path.Combine(_root, "package.json"), "{ \"name\": \"not a project\" }");
            File.WriteAllText(Path.Combine(_root, "broken.json"), "{ not json");

            ProjectGovernance verdict = ProjectConfigLocator.Locate(Main, _root);
            Assert.IsTrue(verdict.Governed);
            Assert.AreEqual("autre.json", verdict.Configuration);
            Assert.AreEqual(Path.Combine(_root, "autre.json"), ProjectConfigLocator.Nearest(Include, _root));
        }

        [TestMethod]
        public void AJsonThatIsNotAProjectGovernsNothing()
        {
            File.WriteAllText(Path.Combine(_root, "package.json"), "{ \"name\": \"not a project\" }");
            File.WriteAllText(Path.Combine(_root, "broken.json"), "{ not json");

            Assert.IsFalse(ProjectConfigLocator.Locate(Main, _root).Governed);
            Assert.IsNull(ProjectConfigLocator.Nearest(Include, _root));
        }

        [TestMethod]
        public void ConfigJsonComesFirstAndGovernsEvenWhenUnreadable()
        {
            Config("game.json");
            File.WriteAllText(Path.Combine(_root, "config.json"), "{ not json");

            ProjectGovernance verdict = ProjectConfigLocator.Locate(Main, _root);
            Assert.IsTrue(verdict.Governed);
            Assert.AreEqual("config.json", verdict.Configuration);
        }
    }
}
