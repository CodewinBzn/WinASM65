using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Monitor.Emulators;

namespace WinASM65.Monitor.Tests
{
    [TestClass]
    public class AppleWinScriptTests
    {
        [TestMethod]
        public void SymbolsThenBreakpointsInAppleWinsSyntax()
        {
            IReadOnlyList<string> commands = AppleWinScript.Commands(
                new Dictionary<string, long> { ["Main"] = 0x0803, ["Init"] = 0x0800, ["BIG"] = 0x12345, ["bad name"] = 0x0900 },
                new[] { 0x0810, 0x0803, 0x0810 });
            CollectionAssert.AreEqual(new[] { "symasm Init = 0800", "symasm Main = 0803", "bpx 0803", "bpx 0810" }, (System.Collections.ICollection)commands);
        }

        [TestMethod]
        public void TheUsersOwnLinesAreKeptAndTheBlockReplaced()
        {
            string first = AppleWinScript.Merge("echo hello\r\n", new[] { "bpx 0300" });
            string second = AppleWinScript.Merge(first, new[] { "bpx 0400" });
            Assert.AreEqual("echo hello\r\n" + AppleWinScript.Begin + "\r\nbpx 0400\r\n" + AppleWinScript.End + "\r\n", second);
        }
    }
}
