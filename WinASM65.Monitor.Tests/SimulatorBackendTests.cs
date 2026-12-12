using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Monitor;

namespace WinASM65.Monitor.Tests
{
    /// <summary>The built-in simulator the debugger runs on when there is no emulator.</summary>
    [TestClass]
    public class SimulatorBackendTests
    {
        //  $8000: LDX #0
        //  $8002: INX
        //  $8003: STX $10
        //  $8005: JMP $8002
        private static readonly byte[] Counter = { 0xA2, 0x00, 0xE8, 0x86, 0x10, 0x4C, 0x02, 0x80 };

        private static SimulatorBackend Machine()
        {
            SimulatorBackend machine = new SimulatorBackend(); // no clock: as fast as it goes
            machine.Load(0x8000, Counter);
            machine.Load(0xFFFC, new byte[] { 0x00, 0x80 });
            return machine;
        }

        private static StopInfo WaitStop(SimulatorBackend machine, System.Action start)
        {
            StopInfo seen = null;
            using (ManualResetEventSlim stopped = new ManualResetEventSlim())
            {
                System.Action<StopInfo> handler = s => { seen = s; stopped.Set(); };
                machine.Stopped += handler;
                start();
                Assert.IsTrue(stopped.Wait(5000), "the simulator never stopped");
                machine.Stopped -= handler;
            }
            return seen;
        }

        [TestMethod]
        public void ABreakpointStopsTheRunningProgram()
        {
            using (SimulatorBackend machine = Machine())
            {
                machine.AddBreakpoint(0x8005, BreakpointKind.Exec);
                StopInfo stop = WaitStop(machine, machine.Reset);
                Assert.AreEqual(StopReason.Breakpoint, stop.Reason);
                Assert.AreEqual(0x8005, stop.Pc);
                Assert.AreEqual(1, machine.Read(0x10, 1)[0]);

                // Resuming from a breakpoint runs past it, round the loop, and back.
                stop = WaitStop(machine, machine.Resume);
                Assert.AreEqual(0x8005, stop.Pc);
                Assert.AreEqual(2, machine.Read(0x10, 1)[0]);
            }
        }

        [TestMethod]
        public void AStepRunsOneInstruction()
        {
            using (SimulatorBackend machine = Machine())
            {
                machine.AddBreakpoint(0x8002, BreakpointKind.Exec);
                WaitStop(machine, machine.Reset);
                StopInfo stop = WaitStop(machine, machine.Step);
                Assert.AreEqual(StopReason.Step, stop.Reason);
                Assert.AreEqual(0x8003, stop.Pc);
                Assert.AreEqual(1, machine.ReadCpuState().X);
            }
        }

        [TestMethod]
        public void AWriteWatchpointStops()
        {
            using (SimulatorBackend machine = Machine())
            {
                machine.AddBreakpoint(0x10, BreakpointKind.Write);
                StopInfo stop = WaitStop(machine, machine.Reset);
                Assert.AreEqual(StopReason.Breakpoint, stop.Reason);
                Assert.AreEqual(0x8005, stop.Pc, "stopped after the STX that wrote $10");
            }
        }

        [TestMethod]
        public void PauseStopsWhereverTheProgramIs()
        {
            using (SimulatorBackend machine = Machine())
            {
                machine.Reset();
                Thread.Sleep(50);
                StopInfo stop = WaitStop(machine, machine.Pause);
                Assert.AreEqual(StopReason.Pause, stop.Reason);
                Assert.IsTrue(machine.IsStopped);
                Assert.IsTrue(machine.ReadCpuState().CycleCount > 0);
            }
        }

        [TestMethod]
        public void TheEntryReplacesTheResetVector()
        {
            using (SimulatorBackend machine = Machine())
            {
                machine.Entry = 0x8002;           // skip LDX #0
                machine.AddBreakpoint(0x8005, BreakpointKind.Exec);
                StopInfo stop = WaitStop(machine, machine.Reset);
                Assert.AreEqual(0x8005, stop.Pc);
            }
        }

        [TestMethod]
        public void APeriodicNmiRunsItsHandler()
        {
            //  $8000: LDA #$80 ; STA $2000 ; wait: JMP wait
            //  $9000: NMI: INC $20 ; RTI
            using (SimulatorBackend machine = new SimulatorBackend(new SimulatorOptions { NmiEveryCycles = 1000 }))
            {
                machine.Load(0x8000, new byte[] { 0xA9, 0x80, 0x8D, 0x00, 0x20, 0x4C, 0x05, 0x80 });
                machine.Load(0x9000, new byte[] { 0xE6, 0x20, 0x40 });
                machine.Load(0xFFFA, new byte[] { 0x00, 0x90, 0x00, 0x80 });
                machine.AddBreakpoint(0x9000, BreakpointKind.Exec);
                StopInfo stop = WaitStop(machine, machine.Reset);
                Assert.AreEqual(0x9000, stop.Pc, "the NMI handler ran");
            }
        }

        [TestMethod]
        public void AFixedReadEndsAWaitLoop()
        {
            //  wait: BIT $2002 ; BPL wait ; then $8005: JMP $8005
            SimulatorOptions options = new SimulatorOptions();
            options.ReadValues[0x2002] = 0x80;
            using (SimulatorBackend machine = new SimulatorBackend(options))
            {
                machine.Load(0x8000, new byte[] { 0x2C, 0x02, 0x20, 0x10, 0xFB, 0x4C, 0x05, 0x80 });
                machine.Load(0xFFFC, new byte[] { 0x00, 0x80 });
                machine.AddBreakpoint(0x8005, BreakpointKind.Exec);
                StopInfo stop = WaitStop(machine, machine.Reset);
                Assert.AreEqual(0x8005, stop.Pc, "the wait ended on the fixed value");
            }
        }

        [TestMethod]
        public void WithoutOptionsNoInterruptFires()
        {
            using (SimulatorBackend machine = Machine())
            {
                machine.Load(0xFFFA, new byte[] { 0x00, 0x90 });
                machine.AddBreakpoint(0x9000, BreakpointKind.Exec);
                machine.AddBreakpoint(0x8005, BreakpointKind.Exec);
                for (int i = 0; i < 3; i++)
                    Assert.AreEqual(0x8005, WaitStop(machine, i == 0 ? (System.Action)machine.Reset : machine.Resume).Pc);
            }
        }

        [TestMethod]
        public void WritesToTheReadOnlyRangeAreIgnored()
        {
            //  $8000: LDA #$55 ; STA $8100 ; STA $10 ; $8007: JMP $8007
            using (SimulatorBackend machine = new SimulatorBackend(new SimulatorOptions { ReadOnlyFrom = 0x8000 }))
            {
                machine.Load(0x8000, new byte[] { 0xA9, 0x55, 0x8D, 0x00, 0x81, 0x85, 0x10, 0x4C, 0x07, 0x80 });
                machine.Load(0xFFFC, new byte[] { 0x00, 0x80 });
                machine.AddBreakpoint(0x8007, BreakpointKind.Exec);
                WaitStop(machine, machine.Reset);
                Assert.AreEqual(0x00, machine.Read(0x8100, 1)[0], "ROM kept its byte");
                Assert.AreEqual(0x55, machine.Read(0x10, 1)[0], "RAM took the write");
            }
        }
    }
}
