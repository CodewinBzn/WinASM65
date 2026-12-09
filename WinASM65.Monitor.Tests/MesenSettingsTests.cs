using System.IO;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Monitor.Emulators;

namespace WinASM65.Monitor.Tests
{
    /// <summary>The settings.json the Mesen2 launcher writes beside the emulator.</summary>
    [TestClass]
    public class MesenSettingsTests
    {
        private string _folder;

        [TestInitialize]
        public void CreateFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "winasm65-mesen-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup]
        public void DeleteFolder()
        {
            Directory.Delete(_folder, true);
        }

        private string Emulator => Path.Combine(_folder, "Mesen.exe");
        private string Settings => Path.Combine(_folder, "settings.json");

        private JsonNode Window()
        {
            return JsonNode.Parse(File.ReadAllText(Settings))["Debug"]["ScriptWindow"];
        }

        [TestMethod]
        public void AMissingFileIsCreated()
        {
            StringWriter log = new StringWriter();
            Assert.IsTrue(MesenSettings.Ensure(Emulator, log));
            Assert.AreEqual(MesenSettings.RequiredScriptTimeoutSeconds, (int)Window()["ScriptTimeout"]);
            Assert.IsTrue((bool)Window()["AllowNetworkAccess"]);
            Assert.IsTrue((bool)Window()["AllowIoOsAccess"]);
        }

        [TestMethod]
        public void AShortTimeoutIsRaisedAndTheRestOfTheFileIsKept()
        {
            // 60 seconds ended a debug session in the middle of a pause.
            File.WriteAllText(Settings,
                "{\"Video\":{\"Scale\":3},\"Debug\":{\"ScriptWindow\":{\"AllowIoOsAccess\":true,\"AllowNetworkAccess\":true,\"ScriptTimeout\":60,\"Font\":\"x\"}}}");
            StringWriter log = new StringWriter();

            Assert.IsTrue(MesenSettings.Ensure(Emulator, log));

            Assert.AreEqual(MesenSettings.RequiredScriptTimeoutSeconds, (int)Window()["ScriptTimeout"]);
            Assert.AreEqual("x", (string)Window()["Font"]);
            Assert.AreEqual(3, (int)JsonNode.Parse(File.ReadAllText(Settings))["Video"]["Scale"]);
            StringAssert.Contains(log.ToString(), "ScriptTimeout 60 -> 3600");
        }

        [TestMethod]
        public void AFileThatIsAlreadyRightIsNotRewritten()
        {
            string json = "{\"Debug\":{\"ScriptWindow\":{\"AllowIoOsAccess\":true,\"AllowNetworkAccess\":true,\"ScriptTimeout\":7200}}}";
            File.WriteAllText(Settings, json);
            StringWriter log = new StringWriter();

            Assert.IsTrue(MesenSettings.Ensure(Emulator, log));

            Assert.AreEqual(json, File.ReadAllText(Settings));
            Assert.AreEqual(string.Empty, log.ToString());
        }

        [TestMethod]
        public void InvalidJsonIsLeftAloneAndReported()
        {
            File.WriteAllText(Settings, "{ not json");
            StringWriter log = new StringWriter();

            Assert.IsFalse(MesenSettings.Ensure(Emulator, log));

            Assert.AreEqual("{ not json", File.ReadAllText(Settings));
            StringAssert.Contains(log.ToString(), "left unchanged");
        }
    }
}
