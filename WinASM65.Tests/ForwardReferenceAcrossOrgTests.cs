using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Core;
using WinASM65.Cpu;

namespace WinASM65.Tests
{
    /// <summary>
    /// A forward reference is patched where its field is, whatever .org came
    /// after it. Pending fields used to be keyed by an address made relative to
    /// the origin in force, so a later .org moved every patch of the earlier
    /// block onto other bytes, and two blocks could share a key.
    /// </summary>
    [TestClass]
    public class ForwardReferenceAcrossOrgTests
    {
        private static byte[] Assemble(string text)
        {
            string dir = Path.Combine(Path.GetTempPath(), "WinASM65Org_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string source = Path.Combine(dir, "t.asm");
                File.WriteAllText(source, text);
                AssemblyResult result = new AssemblerFactory()
                    .Create(new AssemblerOptions { Cpu = CpuFactory.Create("6502") })
                    .Assemble(source, Path.Combine(dir, "t.o"));
                Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics));
                return result.OutputBytes;
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [TestMethod]
        public void FieldsBeforeASecondOrgArePatchedInPlace()
        {
            // The boot of a C64 program: it refers to a length and a label that are
            // only known once the body, at another origin, has been assembled.
            byte[] bytes = Assemble(
                "  .org $0801\n" +
                "boot:\n" +
                "  lda #<size\n" +        // 0801: A9 03
                "  jmp body\n" +          // 0803: 4C 00 A0
                "  .word body\n" +        // 0806: 00 A0
                "  .org $A000\n" +
                "body:\n" +
                "  nop\n  nop\n  nop\n" + // A000..A002
                "end:\n" +
                "size = end - body\n");
            CollectionAssert.AreEqual(
                new byte[] { 0xA9, 0x03, 0x4C, 0x00, 0xA0, 0x00, 0xA0, 0xEA, 0xEA, 0xEA }, bytes);
        }

        [TestMethod]
        public void ABranchBeforeASecondOrgCountsFromItsOwnAddress()
        {
            byte[] bytes = Assemble(
                "  .org $0801\n" +
                "  beq skip\n" +          // 0801: F0 01
                "  nop\n" +               // 0803
                "skip:\n" +
                "  .org $9000\n" +
                "  bne later\n" +         // 9000: D0 01
                "  nop\n" +               // 9002
                "later:\n" +
                "  rts\n");
            CollectionAssert.AreEqual(new byte[] { 0xF0, 0x01, 0xEA, 0xD0, 0x01, 0xEA, 0x60 }, bytes);
        }

        [TestMethod]
        public void TwoBlocksWithTheSameRelativePositionDoNotShareAPatch()
        {
            // Both blocks have a forward reference at offset 1 from their origin;
            // keyed by that offset, the second used to overwrite the first.
            byte[] bytes = Assemble(
                "  .org $1000\n" +
                "  lda first\n" +         // AD 34 12
                "  .org $2000\n" +
                "  lda second\n" +        // AD 78 56
                "first = $1234\n" +
                "second = $5678\n");
            CollectionAssert.AreEqual(new byte[] { 0xAD, 0x34, 0x12, 0xAD, 0x78, 0x56 }, bytes);
        }
    }
}
