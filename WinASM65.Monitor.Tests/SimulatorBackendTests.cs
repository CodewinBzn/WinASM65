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

        private static SimulatorBackend Machine(bool nes = false)
        {
            SimulatorBackend machine = new SimulatorBackend(nes, 1e9, 1e9); // as fast as it goes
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
        public void OnTheNesTheNmiFiresEveryFrameOnceEnabled()
        {
            //  $8000: LDA #$80 ; STA $2000 ; wait: JMP wait
            //  $9000: NMI: INC $20 ; RTI
            using (SimulatorBackend machine = new SimulatorBackend(true, 1e9, 1000))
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
        public void OnTheNesTheVerticalBlankFlagIsReadOnce()
        {
            //  wait: BIT $2002 ; BPL wait ; then $8005: JMP $8005
            using (SimulatorBackend machine = new SimulatorBackend(true, 1e9, 1000))
            {
                machine.Load(0x8000, new byte[] { 0x2C, 0x02, 0x20, 0x10, 0xFB, 0x4C, 0x05, 0x80 });
                machine.Load(0xFFFC, new byte[] { 0x00, 0x80 });
                machine.AddBreakpoint(0x8005, BreakpointKind.Exec);
                StopInfo stop = WaitStop(machine, machine.Reset);
                Assert.AreEqual(0x8005, stop.Pc, "the wait for the vertical blank ended");
            }
        }
    }
}
