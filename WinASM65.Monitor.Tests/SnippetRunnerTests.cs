using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Cpu;
using WinASM65.Monitor.Abstractions;
using WinASM65.Monitor.Snippets;

namespace WinASM65.Monitor.Tests
{
    /// <summary>The console: snippets run as subroutines, calls, and patches, on the simulator.</summary>
    [TestClass]
    public class SnippetRunnerTests
    {
        //  $8000: LDX #0      (Start)
        //  $8002: INX         (Loop)
        //  $8003: STX $10
        //  $8005: JMP $8002
        //  $8008: LDA #$42    (Answer)
        //  $800A: RTS
        private static readonly byte[] Program = { 0xA2, 0x00, 0xE8, 0x86, 0x10, 0x4C, 0x02, 0x80, 0xA9, 0x42, 0x60 };

        private static SimulatorBackend Machine()
        {
            SimulatorBackend machine = new SimulatorBackend();
            machine.Load(0x8000, Program);
            machine.Load(0xFFFC, new byte[] { 0x00, 0x80 });
            return machine;
        }

        private static SnippetRunner Runner(SimulatorBackend machine)
        {
            return new SnippetRunner(machine, new Cpu6502(), 0x0300)
            {
                Symbols = new Dictionary<string, long> { ["Start"] = 0x8000, ["Loop"] = 0x8002, ["Answer"] = 0x8008, ["counter"] = 0x10 }
            };
        }

        private static void StopAt(SimulatorBackend machine, int address)
        {
            using (ManualResetEventSlim stopped = new ManualResetEventSlim())
            {
                System.Action<StopInfo> handler = s => stopped.Set();
                machine.Stopped += handler;
                machine.AddBreakpoint(address, BreakpointKind.Exec);
                machine.Reset();
                Assert.IsTrue(stopped.Wait(5000));
                machine.Stopped -= handler;
                machine.RemoveBreakpoint(address, BreakpointKind.Exec);
            }
        }

        [TestMethod]
        public void ASnippetRunsAndTheProgramGoesOnWhereItWas()
        {
            using (SimulatorBackend machine = Machine())
            {
                StopAt(machine, 0x8005);
                CpuSnapshot before = machine.ReadCpuState();
                SnippetResult result = Runner(machine).Run("lda #5\nsta $20\nldy #7");
                Assert.IsTrue(result.Success, result.ToString());
                StringAssert.Contains(result.ToString(), "A=05");
                StringAssert.Contains(result.ToString(), "Y=07");
                StringAssert.Contains(result.ToString(), "$0020: 00 → 05");
                Assert.AreEqual(5, machine.Read(0x20, 1)[0]);
                CpuSnapshot after = machine.ReadCpuState();
                Assert.AreEqual(before.Pc, after.Pc, "back where the program was");
                Assert.AreEqual(before.Sp, after.Sp);
                Assert.AreEqual(before.A, after.A);
                Assert.IsTrue(machine.IsStopped, "stopped before, stopped after");
            }
        }

        [TestMethod]
        public void ASnippetNamesTheProgramsLabels()
        {
            using (SimulatorBackend machine = Machine())
            {
                StopAt(machine, 0x8005);
                SnippetResult result = Runner(machine).Run("jsr Answer\nsta counter");
                Assert.IsTrue(result.Success, result.ToString());
                StringAssert.Contains(result.ToString(), "A=42");
                StringAssert.Contains(result.ToString(), "(counter)");
            }
        }

        [TestMethod]
        public void ARunningProgramIsPausedForTheSnippetAndRunsOn()
        {
            using (SimulatorBackend machine = Machine())
            {
                StopAt(machine, 0x8005);
                machine.Resume();
                SnippetResult result = Runner(machine).Run("lda #1");
                Assert.IsTrue(result.Success, result.ToString());
                Thread.Sleep(50);
                Assert.IsFalse(machine.IsStopped, "running before, running after");
            }
        }

        [TestMethod]
        public void AnErrorIsReportedWithItsLine()
        {
            using (SimulatorBackend machine = Machine())
            {
                StopAt(machine, 0x8005);
                SnippetResult result = Runner(machine).Run("lda #1\nnot_an_instruction");
                Assert.IsFalse(result.Success);
                StringAssert.Contains(result.ToString(), "line 2");
            }
        }

        [TestMethod]
        public void AnEndlessSnippetIsStoppedAfterTheTimeout()
        {
            using (SimulatorBackend machine = Machine())
            {
                StopAt(machine, 0x8005);
                SnippetRunner runner = Runner(machine);
                runner.Timeout = System.TimeSpan.FromMilliseconds(200);
                CpuSnapshot before = machine.ReadCpuState();
                SnippetResult result = runner.Run("forever: jmp forever");
                Assert.IsFalse(result.Success);
                StringAssert.Contains(result.ToString(), "still running");
                Assert.AreEqual(before.Pc, machine.ReadCpuState().Pc, "the registers are put back anyway");
            }
        }

        [TestMethod]
        public void CallRunsARoutineOfTheProgram()
        {
            using (SimulatorBackend machine = Machine())
            {
                StopAt(machine, 0x8005);
                SnippetResult result = Runner(machine).Call(0x8008);
                Assert.IsTrue(result.Success, result.ToString());
                StringAssert.Contains(result.ToString(), "(Answer)");
                StringAssert.Contains(result.ToString(), "A=42");
            }
        }

        [TestMethod]
        public void APatchChangesTheProgramAndUnpatchPutsItBack()
        {
            using (SimulatorBackend machine = Machine())
            {
                StopAt(machine, 0x8005);
                SnippetRunner runner = Runner(machine);
                SnippetResult patched = runner.Patch(0x8002, "inx\ninx\nnop");   // over INX / STX $10: 3 bytes
                Assert.IsTrue(patched.Success, patched.ToString());
                CollectionAssert.AreEqual(new byte[] { 0xE8, 0xE8, 0xEA }, machine.Read(0x8002, 3));
                SnippetResult cut = runner.Patch(0x8008, "lda #7\nnop");          // 3 bytes over LDA #$42 / RTS
                StringAssert.Contains(cut.ToString(), "patched $8008");
                SnippetResult cutShort = runner.Patch(0x8000, "nop");             // 1 byte into LDX #0: one NOP more
                StringAssert.Contains(cutShort.ToString(), "1 NOP");
                CollectionAssert.AreEqual(new byte[] { 0xEA, 0xEA }, machine.Read(0x8000, 2));

                Assert.IsTrue(runner.Unpatch(null).Success);
                CollectionAssert.AreEqual(Program, machine.Read(0x8000, Program.Length));
            }
        }

        [TestMethod]
        public void ABridgeOffersRegisterWritesWithSetcpu()
        {
            Assert.IsTrue(WinASM65.Monitor.Protocol.BridgeHello.CapabilitiesOf("memory,cpu,setcpu").HasFlag(ExecutionCapability.CpuWrite));
            Assert.IsFalse(WinASM65.Monitor.Protocol.BridgeHello.CapabilitiesOf("memory,cpu").HasFlag(ExecutionCapability.CpuWrite));
        }

        [TestMethod]
        public void CodeIsToldFromOtherConsoleInput()
        {
            SnippetRunner runner = new SnippetRunner(new SimulatorBackend(), new Cpu6502(), null);
            Assert.IsTrue(runner.LooksLikeCode("lda #5"));
            Assert.IsTrue(runner.LooksLikeCode("LDA #5\nsta $d020"));
            Assert.IsTrue(runner.LooksLikeCode("loop: jmp loop"));
            Assert.IsTrue(runner.LooksLikeCode(".byte 1"));
            Assert.IsFalse(runner.LooksLikeCode("$d020"));
            Assert.IsFalse(runner.LooksLikeCode("PC"));
            Assert.IsFalse(runner.Run("lda #1").Success, "no scratch memory known");
        }
    }
}
