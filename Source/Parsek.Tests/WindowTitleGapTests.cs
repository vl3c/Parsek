using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Parsek;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Every window leaves the same gap under its title bar. A source scan (comments
    /// blanked, literals masked), because no headless seam can run an IMGUI draw path.
    /// </summary>
    public class WindowTitleGapTests
    {
        // Every window opens its body with a GUILayout.Space: the FIRST one in each window
        // function must equal ParsekUI.WindowContentTopGapPx.
        [Theory]
        [InlineData("RecordingsTableUI.Window.cs", "DrawRecordingsWindow")]
        [InlineData("LogisticsWindowUI.cs", "DrawWindow")]
        [InlineData("KerbalsWindowUI.cs", "DrawKerbalsWindow")]
        [InlineData("SettingsWindowUI.cs", "DrawSettingsWindow")]
        [InlineData("StructureListWindowUI.cs", "DrawWindowBody")]
        [InlineData("MissionProfileWindowUI.cs", "DrawWindow")]
        public void EveryWindowOpensWithTheSameTitleGap(string file, string method)
        {
            string body = MethodBody(Prepared("UI", file), method);
            Match first = Regex.Match(body, @"GUILayout\.Space\(\s*([^)]*?)\s*\)");
            Assert.True(first.Success, file + "." + method + ": no GUILayout.Space, this gate is vacuous.");
            string arg = first.Groups[1].Value;
            float value = arg == "ParsekUI.WindowContentTopGapPx" || arg == "WindowContentTopGapPx"
                ? ParsekUI.WindowContentTopGapPx
                : float.Parse(arg.TrimEnd('f', 'F'), CultureInfo.InvariantCulture);
            Assert.Equal(ParsekUI.WindowContentTopGapPx, value);
        }

        // ----- helpers -----

        private static string Prepared(string dir, string file)
        {
            string path = Path.Combine(RepoRoot(), "Source", "Parsek", dir, file);
            Assert.True(File.Exists(path), "source file moved, this gate is vacuous: " + path);
            return SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(path));
        }

        private static string MethodBody(string prepared, string method)
        {
            var sig = new Regex(@"\b" + Regex.Escape(method) + @"\s*\([^;{}]*\)\s*\{",
                RegexOptions.Singleline);
            Match m = sig.Match(prepared);
            Assert.True(m.Success, "method " + method + " not found, this gate is vacuous.");
            return SourceScanText.BraceMatchedBlock(prepared, prepared.IndexOf('{', m.Index));
        }

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts"))
                    && Directory.Exists(Path.Combine(dir, "Source")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("Could not locate repo root from " + AppContext.BaseDirectory);
        }
    }
}
