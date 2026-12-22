using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// GHOST-DIE-WARN-HIDES-EXCEPTION-TYPE: a catch site that logged only <c>ex.Message</c>
    /// printed an empty cause for a Unity exception with no message. The shared formatter
    /// names the type, the message and the first stack frame.
    /// </summary>
    public class ParsekLogDescribeExceptionTests
    {
        [Fact]
        public void DescribeException_ThrownWithEmptyMessage_NamesTypeAndFirstFrame()
        {
            Exception caught = null;
            try { ThrowEmpty(); }
            catch (Exception ex) { caught = ex; }

            string text = ParsekLog.DescribeException(caught);

            Assert.StartsWith("EmptyMessageException: (no message) at ", text);
            Assert.Contains("ThrowEmpty", text);
            Assert.DoesNotContain("\n", text);
        }

        [Fact]
        public void DescribeException_NeverThrown_SaysNoStack()
        {
            string text = ParsekLog.DescribeException(new InvalidOperationException("boom"));

            Assert.Equal("InvalidOperationException: boom at (no stack)", text);
        }

        [Fact]
        public void DescribeException_Null_IsNamed()
        {
            Assert.Equal("(null exception)", ParsekLog.DescribeException(null));
        }

        [Theory]
        [InlineData(null, "(no stack)")]
        [InlineData("", "(no stack)")]
        [InlineData("\n  \n", "(no stack)")]
        [InlineData("  at A.B()\n  at C.D()", "at A.B()")]
        [InlineData("\r\n  at A.B()\r\n", "at A.B()")]
        public void FirstStackFrame_FirstNonEmptyLineTrimmed(string trace, string expected)
        {
            Assert.Equal(expected, ParsekLog.FirstStackFrame(trace));
            Assert.Equal(expected, FarWatchTransitions.FirstStackFrame(trace));
        }

        [Fact]
        public void GhostMapPresence_DieCatchSites_LogTheDescribedException()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string ghostDir = Path.Combine(root, "Source", "Parsek", "Ghost");
            Assert.True(Directory.Exists(ghostDir), "Ghost module folder not found at " + ghostDir);

            int dieSites = 0;
            foreach (string path in Directory.GetFiles(ghostDir, "GhostMapPresence*.cs"))
            {
                string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
                foreach (Match m in Regex.Matches(text, @"Die\(\) threw[^;]*;"))
                {
                    dieSites++;
                    Assert.DoesNotContain("ex.Message", m.Value);
                    Assert.Contains("ParsekLog.DescribeException(ex)", m.Value);
                }
            }
            Assert.True(dieSites >= 5, "expected the five Die() catch sites, found " + dieSites);
        }

        private sealed class EmptyMessageException : Exception
        {
            public override string Message => string.Empty;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ThrowEmpty()
        {
            throw new EmptyMessageException();
        }
    }
}
