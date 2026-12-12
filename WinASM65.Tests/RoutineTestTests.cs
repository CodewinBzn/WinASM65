using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WinASM65.Execution;
using static WinASM65.Tests.SyntaxTestKit;

namespace WinASM65.Tests
{
    /// <summary>Routine tests (.test, .expect, .bench, .setup) run on the built-in 6502.</summary>
    [TestClass]
    public class RoutineTestTests
    {
        // Mult4: A = A * 4. 2 ASL (2 cycles each) + RTS (6); JSR costs 6.
        private const string Program =
            ".org $8000\n" +
            "Mult4:\n" +
            "  asl a\n" +
            "  asl a\n" +
            "  rts\n" +
            "Store:\n" +
            "  sta $10\n" +
            "  rts\n";

        private static RoutineTestReport Run(string source, RoutineTestOptions options = null)
        {
            return RoutineTests.Run(source, "routines.test.asm", options);
        }

        private static RoutineTestResult Single(RoutineTestReport report)
        {
            Assert.AreEqual(0, report.Errors.Count, string.Join(" | ", report.Errors.Select(e => e.ToString())));
            Assert.AreEqual(1, report.Results.Count);
            return report.Results[0];
        }

        [TestMethod]
        public void APassingTestReportsItsCycles()
        {
            RoutineTestResult r = Single(Run(Program +
                ".test \"Mult4 multiplies by four\"\n" +
                "  lda #5\n" +
                "  jsr Mult4\n" +
                "  .expect A == 20\n" +
                "  .expect C == 0, \"no carry\"\n" +
                ".endtest\n"));
            Assert.IsTrue(r.Passed, r.Message);
            // LDA #5 (2) + JSR (6) + ASL (2) + ASL (2) + RTS (6)
            Assert.AreEqual(18, r.Cycles);
            Assert.AreEqual(5, r.Instructions);
            Assert.IsNull(r.Microseconds, "no clock: cycles only");
            Assert.IsNull(r.FramePercent);
            StringAssert.StartsWith(RoutineTests.Describe(r), "PASS Mult4 multiplies by four - 18 cycles");
            Assert.IsFalse(RoutineTests.Describe(r).Contains("µs"));
        }

        [TestMethod]
        public void TestClockTurnsCyclesIntoTime()
        {
            RoutineTestResult r = Single(Run(".testclock 1000000, 1000\n" + Program +
                ".test \"timed\"\n" +
                "  lda #5\n" +
                "  jsr Mult4\n" +
                ".endtest\n"));
            Assert.IsTrue(r.Passed, r.Message);
            Assert.AreEqual(18.0, r.Microseconds.Value, 0.001);
            Assert.AreEqual(1.8, r.FramePercent.Value, 0.001);
        }

        [TestMethod]
        public void AFailingExpectNamesItsLineAndTheActualValues()
        {
            RoutineTestResult r = Single(Run(Program +
                ".test \"wrong\"\n" +
                "  lda #5\n" +
                "  jsr Mult4\n" +
                "  .expect A == 21\n" +
                ".endtest\n"));
            Assert.IsFalse(r.Passed);
            Assert.AreEqual(12, r.FailLine);
            StringAssert.Contains(r.Message, "expected A == 21");
            StringAssert.Contains(r.Message, "A=$14 (20)");
        }

        [TestMethod]
        public void MemoryIsReadWithBrackets()
        {
            RoutineTestResult r = Single(Run(Program +
                "ptr = $20\n" +
                ".test \"memory\"\n" +
                "  lda #$34\n" +
                "  jsr Store\n" +
                "  lda #$12\n" +
                "  sta ptr+1\n" +
                "  lda #$cd\n" +
                "  sta ptr\n" +
                "  .expect [$10] == $34 && [[ptr]] == $12CD\n" +
                ".endtest\n"));
            Assert.IsTrue(r.Passed, r.Message);
        }

        [TestMethod]
        public void ACycleBudgetIsAnExpectation()
        {
            RoutineTestResult r = Single(Run(Program +
                ".test \"budget\"\n" +
                "  lda #5\n" +
                "  jsr Mult4\n" +
                "  .expect cycles <= 10\n" +
                ".endtest\n"));
            Assert.IsFalse(r.Passed);
            StringAssert.Contains(r.Message, "cycles=18");
        }

        [TestMethod]
        public void AnEndlessLoopStopsAtTheBudget()
        {
            RoutineTestResult r = Single(Run(Program +
                ".test \"loop\"\n" +
                "- jmp -\n" +
                ".endtest\n", new RoutineTestOptions { MaxSteps = 1000 }));
            Assert.IsFalse(r.Passed);
            StringAssert.Contains(r.Message, "did not finish within 1000 instructions");
        }

        [TestMethod]
        public void SetupRunsBeforeEachTest()
        {
            RoutineTestReport report = Run(Program +
                ".setup\n" +
                "  lda #7\n" +
                "  sta $10\n" +
                ".endsetup\n" +
                ".test \"one\"\n" +
                "  .expect [$10] == 7\n" +
                "  lda #1\n" +
                "  sta $10\n" +
                ".endtest\n" +
                ".test \"two\"\n" +
                "  .expect [$10] == 7\n" +
                ".endtest\n");
            Assert.AreEqual(0, report.Errors.Count);
            Assert.IsTrue(report.Passed, string.Join(" | ", report.Results.Select(RoutineTests.Describe)));
        }

        [TestMethod]
        public void ABenchRunsSeveralTimesAndKeepsMinMaxAndAverage()
        {
            // Counts down from [$30]: each run starts where the last one left off,
            // so the first run is the longest.
            RoutineTestResult r = Single(Run(Program +
                ".setup\n" +
                "  lda #3\n" +
                "  sta $30\n" +
                ".endsetup\n" +
                ".bench \"countdown\", 3\n" +
                "  ldx $30\n" +
                "- beq +\n" +
                "  dex\n" +
                "  jmp -\n" +
                "+ dec $30\n" +
                ".endbench\n"));
            Assert.IsTrue(r.Passed, r.Message);
            Assert.AreEqual(3, r.Runs);
            Assert.IsTrue(r.MaxCycles > r.MinCycles);
            Assert.IsTrue(r.AverageCycles > r.MinCycles && r.AverageCycles < r.MaxCycles);
        }

        [TestMethod]
        public void TheProfileCountsCallsAndCyclesPerRoutine()
        {
            RoutineTestReport report = Run(Program +
                ".test \"twice\"\n" +
                "  lda #1\n" +
                "  jsr Mult4\n" +
                "  jsr Mult4\n" +
                ".endtest\n", new RoutineTestOptions { Profile = true });
            Assert.IsTrue(report.Passed);
            RoutineProfileEntry mult4 = report.Profile.Single(p => p.Name == "Mult4");
            Assert.AreEqual(2, mult4.Calls);
            Assert.AreEqual(2 * (2 + 2 + 6), mult4.ExclusiveCycles);
            Assert.AreEqual(2 * (6 + 2 + 2 + 6), mult4.InclusiveCycles);
        }

        [TestMethod]
        public void ABuildSkipsTheTestsWhole()
        {
            byte[] plain = Bytes(Program);
            byte[] withTests = Bytes(Program +
                ".setup\n lda #1\n.endsetup\n" +
                ".test \"t\"\n  lda #5\n  .expect A == 5\n.endtest\n" +
                ".bench \"b\", 2\n  nop\n.endbench\n");
            AreBytes(Hex(plain), withTests);
        }

        [TestMethod]
        public void AnErrorInATestNamesTheLineInTheFile()
        {
            RoutineTestReport report = Run(Program +
                ".test \"bad\"\n" +
                "  lda #5\n" +
                "  jsr Nowhere\n" +
                ".endtest\n");
            Assert.IsTrue(report.Errors.Count > 0);
            Assert.IsTrue(report.Errors.Any(e => e.Location.LineNumber == 11), string.Join(" | ", report.Errors.Select(e => e.ToString())));
        }

        [TestMethod]
        public void TheStackLivesInPageOne()
        {
            // A JSR must not overwrite zero page: the return address goes to $01FF/$01FE.
            RoutineTestResult r = Single(Run(Program +
                ".test \"stack\"\n" +
                "  lda #$aa\n" +
                "  sta $ff\n" +
                "  sta $fe\n" +
                "  jsr Mult4\n" +
                "  .expect [$ff] == $aa && [$fe] == $aa && SP == $ff\n" +
                ".endtest\n"));
            Assert.IsTrue(r.Passed, r.Message);
        }

        [TestMethod]
        public void DiscoverFindsTestsAndBenchesWithTheirLines()
        {
            var found = RoutineTests.Discover(Program + ".test \"a\"\n.endtest\n.bench \"b\", 4\n.endbench\n", "x.test.asm");
            Assert.AreEqual(2, found.Count);
            Assert.AreEqual("a", found[0].Name);
            Assert.AreEqual(9, found[0].Line);
            Assert.AreEqual("bench", found[1].Kind);
            Assert.AreEqual(4, found[1].Runs);
        }
        [TestMethod]
        public void LogWritesValuesWhereverTheTestPasses()
        {
            RoutineTestResult r = Single(Run(Program +
                ".setup\n" +
                "  .log \"setup\"\n" +
                ".endsetup\n" +
                ".test \"log\"\n" +
                "  lda #5\n" +
                "  .log \"before: A={A} ${A:X2}\"\n" +
                "  jsr Mult4\n" +
                "  sta $10\n" +
                "  .log \"after: [$10]=${[$10]:X2} {cycles} cycles C={C} bits {A:b8}\"\n" +
                "  .log \"bad {nope}\"\n" +
                ".endtest\n"));
            Assert.IsTrue(r.Passed, r.Message);
            Assert.AreEqual(4, r.Log.Count, string.Join(" | ", r.Log));
            StringAssert.EndsWith(r.Log[0], "setup");
            StringAssert.EndsWith(r.Log[1], "before: A=5 $05");
            StringAssert.EndsWith(r.Log[2], "after: [$10]=$14 21 cycles C=0 bits 00010100");
            StringAssert.Contains(r.Log[3], "{nope: undefined");
            StringAssert.StartsWith(r.Log[1], "line 14: ");
        }

        [TestMethod]
        public void LogInALoopStopsAtItsLimit()
        {
            RoutineTestResult r = Single(Run(Program +
                ".test \"many\"\n" +
                "  ldx #0\n" +
                "- .log \"x={X}\"\n" +
                "  dex\n" +
                "  bne -\n" +
                "  ldy #0\n" +
                "- .log \"y={Y}\"\n" +
                "  dey\n" +
                "  bne -\n" +
                "  ldx #0\n" +
                "- .log \"x={X}\"\n" +
                "  dex\n" +
                "  bne -\n" +
                "  ldx #0\n" +
                "- .log \"x={X}\"\n" +
                "  dex\n" +
                "  bne -\n" +
                ".endtest\n"));
            Assert.IsTrue(r.Passed, r.Message);
            Assert.AreEqual(1001, r.Log.Count);
            StringAssert.Contains(r.Log[1000], "stops after 1000 lines");
        }
    }
}
