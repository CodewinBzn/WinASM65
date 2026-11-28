using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Core;
using WinASM65.Cpu;

namespace WinASM65.Tests
{
    /// <summary>.cpu names the processor from inside the source.</summary>
    [TestClass]
    public class CpuDirectiveTests
    {
        private static AssemblyResult Assemble(string text)
        {
            string dir = Path.Combine(Path.GetTempPath(), "WinASM65Cpu_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string source = Path.Combine(dir, "t.asm");
                File.WriteAllText(source, text);
                return new AssemblerFactory()
                    .Create(new AssemblerOptions { Cpu = CpuFactory.Create("6502") })
                    .Assemble(source, Path.Combine(dir, "t.o"));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [TestMethod]
        public void TheSourceCanAskForThe65C02()
        {
            AssemblyResult result = Assemble("  .cpu 65c02\n  stz $10\n  bra +\n+ phx\n  lda ($20)\n");
            Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
            CollectionAssert.AreEqual(new byte[] { 0x64, 0x10, 0x80, 0x00, 0xDA, 0xB2, 0x20 }, result.OutputBytes);
        }

        [TestMethod]
        public void Without65C02TheNewInstructionsAreErrors()
        {
            AssemblyResult result = Assemble("  stz $10\n");
            Assert.IsFalse(result.Success);
        }

        [TestMethod]
        public void AnUnknownProcessorIsReported()
        {
            AssemblyResult result = Assemble("  .cpu z80\n  nop\n");
            Assert.IsFalse(result.Success);
        }
    }
}
