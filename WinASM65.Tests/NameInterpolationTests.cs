using Microsoft.VisualStudio.TestTools.UnitTesting;
using static WinASM65.Tests.SyntaxTestKit;

namespace WinASM65.Tests
{
    /// <summary>Names built from values: tmp{i} is tmp3 when i is 3.</summary>
    [TestClass]
    public class NameInterpolationTests
    {
        [TestMethod]
        public void ARepeatBlockDefinesOneNamePerPass()
        {
            AreBytes("A5 10 A5 13", Bytes(".org $8000\ni = 0\n.rep 4\n  tmp{i} = $10 + i\n  i = i + 1\n.endrep\n lda tmp0\n lda tmp3"));
        }

        [TestMethod]
        public void AMacroParameterGivesItsValueNotItsText()
        {
            AreBytes("A5 12", Bytes(".org $8000\n.macro Var @n, @v\n  tmp{@n} = @v\n.endmacro\nk = 2\n Var k, $12\n lda tmp2"));
        }

        [TestMethod]
        public void TheValueMayBeAnExpressionAndStandInsideAName()
        {
            AreBytes("A9 07", Bytes(".org $8000\nn = 3\nv{n*2}_x = 7\n lda #v6_x"));
        }

        [TestMethod]
        public void ScopeBracesAndStringsAreLeftAlone()
        {
            AreBytes("7B 69 7D 60", Bytes(".org $8000\n{\n .byte \"{i}\"\n rts\n}"));
        }

        [TestMethod]
        public void AnUndefinedValueIsReported()
        {
            StringAssert.Contains(Errors(".org $8000\ntmp{nope} = 1"), "Cannot build the name");
        }
    }
}
