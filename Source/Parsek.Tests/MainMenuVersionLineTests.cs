using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The main menu's "&lt;version&gt; Parsek" line (owner request 2026-12-14): its DLC-entry
    /// shape, and that it lands as the last line of stock's readout with no DLC, one or both.
    /// The stock texts below follow <c>VersionReadout.Start</c> (decompiled, KSP 1.12.5); its
    /// expansion string can put the separator before the first DLC too, so the DLC cells start
    /// with "\n\n" after the KSP line and the other-mod cell with one; the line goes last either way.
    /// </summary>
    public class MainMenuVersionLineTests
    {
        private const string KspLine = "1.12.5.3190 (WindowsPlayer x64) en-us";

        [Fact]
        public void FormatLine_IsVersionThenName_InTheDlcEntryShape()
        {
            Assert.Equal("1.0.5 Parsek ", MainMenuVersionLine.FormatLine(new Version(1, 0, 5, 0)));
            Assert.Equal("1.2.13 Parsek ", MainMenuVersionLine.FormatLine(new Version(1, 2, 13)));
            Assert.Null(MainMenuVersionLine.FormatLine(null));
        }

        [Fact]
        public void FormatLine_OfTheBuiltAssembly_MatchesItsVersion()
        {
            Version v = typeof(MainMenuVersionLine).Assembly.GetName().Version;
            Assert.Equal(v.Major + "." + v.Minor + "." + v.Build + " Parsek ", MainMenuVersionLine.FormatLine(v));
        }

        [Fact]
        public void AppendLine_BothDlcs_GoesUnderBreakingGround()
        {
            string stock = KspLine + "\n\n1.12.1 Making History \n1.7.1 Breaking Ground ";
            Assert.Equal(stock + "\n1.0.5 Parsek ", MainMenuVersionLine.AppendLine(stock, "1.0.5 Parsek "));
        }

        [Fact]
        public void AppendLine_OneDlc_GoesUnderThatDlc()
        {
            string stock = KspLine + "\n\n1.12.1 Making History ";
            Assert.Equal(stock + "\n1.0.5 Parsek ", MainMenuVersionLine.AppendLine(stock, "1.0.5 Parsek "));
        }

        [Fact]
        public void AppendLine_NoDlc_GoesUnderTheKspLine_WithNoBlankLineBetween()
        {
            // No DLC: stock appends "\n" + an empty expansion string, a trailing line break.
            string stock = KspLine + "\n";
            Assert.Equal(KspLine + "\n1.0.5 Parsek ", MainMenuVersionLine.AppendLine(stock, "1.0.5 Parsek "));
            Assert.Equal(KspLine + "\n1.0.5 Parsek ", MainMenuVersionLine.AppendLine(KspLine + "\r\n\n", "1.0.5 Parsek "));
        }

        [Fact]
        public void AppendLine_AfterAnotherModsLine_GoesLast()
        {
            string stock = KspLine + "\n1.7.1 Breaking Ground \nSomeMod 2.0";
            Assert.Equal(stock + "\n1.0.5 Parsek ", MainMenuVersionLine.AppendLine(stock, "1.0.5 Parsek "));
        }

        [Fact]
        public void AppendLine_SecondPass_ChangesNothing()
        {
            string once = MainMenuVersionLine.AppendLine(KspLine + "\n1.7.1 Breaking Ground ", "1.0.5 Parsek ");
            Assert.Null(MainMenuVersionLine.AppendLine(once, "1.0.5 Parsek "));
            Assert.Null(MainMenuVersionLine.AppendLine(once + "\n", "1.0.5 Parsek"));
        }

        [Fact]
        public void AppendLine_EmptyInputs()
        {
            Assert.Null(MainMenuVersionLine.AppendLine(KspLine, null));
            Assert.Null(MainMenuVersionLine.AppendLine(KspLine, ""));
            Assert.Equal("1.0.5 Parsek ", MainMenuVersionLine.AppendLine("", "1.0.5 Parsek "));
            Assert.Equal("1.0.5 Parsek ", MainMenuVersionLine.AppendLine(null, "1.0.5 Parsek "));
        }

        [Fact]
        public void ContainsLine_MatchesWholeLinesOnly()
        {
            Assert.True(MainMenuVersionLine.ContainsLine("a\n1.0.5 Parsek \nb", "1.0.5 Parsek "));
            Assert.False(MainMenuVersionLine.ContainsLine("a\n11.0.5 Parsek X", "1.0.5 Parsek "));
            Assert.False(MainMenuVersionLine.ContainsLine("a\n1.0.4 Parsek ", "1.0.5 Parsek "));
        }
    }
}
