using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The ghost build's per-part diagnostics are rate limited by key, so two kinds of line on one
    /// key hide each other: the FX placement line came right after the parent-align line of the same
    /// part and was dropped every time (todo GHOST-REMOVAL-LEAKS, B6).
    /// </summary>
    public class GhostBuildDiagnosticKeyTests
    {
        [Fact]
        public void EachPerPartBuildDiagnosticHasItsOwnRateLimitKey()
        {
            string ghostDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost");
            string source = string.Concat(Directory.GetFiles(ghostDir, "GhostVisualBuilder*.cs")
                .Select(p => SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(p))));
            string[] markers =
            {
                "[DIAG] FX parent align '", "[DIAG] FX placement '", "[DIAG] {heatSource} '",
                "[DIAG] {moduleLabel} '", "EnsureFullHierarchy '",
            };
            string[] keys = markers.Select(marker => KeyOf(source, marker)).ToArray();
            Assert.Equal(keys.Length, keys.Distinct().Count());
        }

        private static string KeyOf(string source, string marker)
        {
            Match m = Regex.Match(source, "VerboseRateLimited\\(\"GhostVisual\", (\\$?\"[^\"]*\"),\\s*\\$\"\\s*"
                + Regex.Escape(marker));
            Assert.True(m.Success, "no rate-limited line starting " + marker);
            return m.Groups[1].Value;
        }
    }
}
