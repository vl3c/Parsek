using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Recordings tab's rows drawn like the Mission Profile window's (owner, 2026-12-04):
    /// one text line high, indented by the Profile's step, folder names bold, no tree
    /// connector glyphs.
    /// </summary>
    public class RecordingsTableRowLineBoxTests
    {
        private static string UiDir()
        {
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "UI"));
        }

        private static string Code()
        {
            return SourceScanText.StripCommentsAndMaskLiterals(RecordingsTableUISourceFiles.ReadAll(UiDir()));
        }

        // catches: the tree indent drifting from the Profile window's step, or a negative depth
        // indenting left of the column.
        [Fact]
        public void RowIndent_IsTheProfileWindowsStepPerLevel()
        {
            Assert.Equal(MissionProfileWindowUI.IndentPerDepth, RecordingsTableUI.RowIndentPerDepth);
            Assert.Equal(0f, RecordingsTableUI.RowIndent(0));
            Assert.Equal(0f, RecordingsTableUI.RowIndent(-1));
            Assert.Equal(3f * MissionProfileWindowUI.IndentPerDepth, RecordingsTableUI.RowIndent(3));
        }

        // catches: a row checkbox stuck to the top of its row (or a row grown past one button
        // high) instead of centred by its margins.
        [Theory]
        [InlineData(18f, 21f, 2, 1)]
        [InlineData(15f, 21f, 3, 3)]
        [InlineData(21f, 21f, 0, 0)]
        [InlineData(24f, 21f, 0, 0)]
        public void CenteringMargins_CentreTheControlInTheLine(float control, float line, int top, int bottom)
        {
            Assert.Equal(top, RecordingsTableUI.CenteringMarginTop(control, line));
            Assert.Equal(bottom, RecordingsTableUI.CenteringMarginBottom(control, line));
            if (control <= line)
                Assert.Equal(line, control + top + bottom);
        }

        // catches: the cross-link scroll stepping a fixed 22 px per row while the row height
        // follows the skin and its margins, drifting off its target down a long table.
        [Theory]
        [InlineData(15f, 4, 4, 19f)]
        [InlineData(15f, 2, 6, 21f)]
        [InlineData(22f, 0, 0, 22f)]
        public void BodyRowPitch_IsTheLineBoxPlusTheLargerFacingMargin(float line, int top, int bottom, float expected)
        {
            Assert.Equal(expected, RecordingsTableUI.BodyRowPitch(line, top, bottom));
        }

        // catches: a tree connector glyph (or its helper) coming back into a Recordings tab row.
        [Fact]
        public void RecordingsTab_DrawsNoTreeConnector()
        {
            string code = Code();
            // The helpers stay for the Missions tab; the Recordings tab's own files never call them.
            Assert.DoesNotMatch(@"\bTreeConnector\(", Regex.Replace(code,
                @"internal static string TreeConnector\(bool isLast\)", ""));
            Assert.DoesNotContain("SelfConnectorIndent(", Regex.Replace(code,
                @"internal static float SelfConnectorIndent\(int depth\)", ""));
            Assert.DoesNotContain("treeConnector", code);
        }

        // catches: a folder name drawn in the regular weight, or a row text cell in the skin
        // label (its vertical padding makes the row taller than the Profile window's).
        [Fact]
        public void RowText_UsesTheLineBoxStyles_FoldersAndSectionsBold()
        {
            string code = Code();
            Assert.Matches(@"rowFolderHeaderLabel\s*=\s*NewRowTextStyle\(bold:\s*true", code);
            Assert.Matches(@"rowSectionHeaderLabel\s*=\s*NewRowTextStyle\(bold:\s*true", code);
            Assert.Matches(@"rowNameLabel\s*=\s*NewRowTextStyle\(bold:\s*false", code);
            Assert.Matches(@"rowBlockHeaderLabel\s*=\s*NewRowTextStyle\(bold:\s*false", code);
            Assert.DoesNotContain("GUI.skin.label, GUILayout.ExpandWidth(true)", code);
            Assert.DoesNotContain("GUI.skin.label, KeptGUILayout.Fill", code);
            Assert.DoesNotMatch(@"GUILayout\.Label\(""""\s*,\s*GUILayout\.Width\(ColW_Index\)\)", code);

            string groupTree = File.ReadAllText(Path.Combine(UiDir(), RecordingsTableUISourceFiles.GroupTree));
            Assert.Contains("rowFolderHeaderLabel, KeptGUILayout.Fill)", groupTree);
            string stash = File.ReadAllText(Path.Combine(UiDir(), RecordingsTableUISourceFiles.UnfinishedFlights));
            Assert.Contains("rowFolderHeaderLabel,", stash);
            // The rename arrow in its 15 px box draws with no cell inset.
            Assert.Contains("GUILayout.Label(arrow, rowRenameArrowLabel, KeptGUILayout.Width(15))", groupTree);
        }

        // catches: a body row control left with the skin's own vertical margins, which add a gap
        // to the whole row: the toggle is centred by its margins, buttons and text fields keep
        // the skin's size (owner, 2026-12-04) with the cell's zero vertical margins.
        [Fact]
        public void RowControls_UseTheLineBoxStyles()
        {
            string code = Code();
            Assert.Matches(@"rowToggle\s*=\s*new GUIStyle\(GUI\.skin\.toggle\)", code);
            Assert.Contains("CenteringMarginTop(skinToggleHeight, rowLineHeight)", code);
            // The body cell has no vertical margins, so a row is one button high.
            Assert.Contains("margin = new RectOffset(tableCell.margin.left, tableCell.margin.right, 0, 0)", code);
            Assert.Matches(@"rowButtonFlush\s*=\s*InCellMargins\(bodyCellButtonFlush,\s*bodyCellLabel\)", code);
            Assert.Matches(@"rowButtonCompact\s*=\s*InCellMargins\(bodyCellButtonCompact,\s*bodyCellLabel\)", code);
            Assert.Matches(@"rowTextFieldFlush\s*=\s*InCellMargins\(bodyCellTextFieldFlush,\s*bodyCellLabel\)", code);

            // Body-row toggles: every GUILayout.Toggle outside the header row names rowToggle.
            string rows = SourceScanText.StripCommentsAndMaskLiterals(
                File.ReadAllText(Path.Combine(UiDir(), RecordingsTableUISourceFiles.TableRows)));
            int headerEnd = rows.IndexOf("private bool DrawRecordingRow(", StringComparison.Ordinal);
            Assert.True(headerEnd > 0);
            foreach (string file in new[]
                     {
                         RecordingsTableUISourceFiles.GroupTree, RecordingsTableUISourceFiles.UnfinishedFlights,
                     })
                AssertEveryToggleIsARowToggle(SourceScanText.StripCommentsAndMaskLiterals(
                    File.ReadAllText(Path.Combine(UiDir(), file))), file);
            AssertEveryToggleIsARowToggle(rows.Substring(headerEnd), "TableRows body");

            // The body buttons go through the row picks, never the skin-margin styles.
            Assert.DoesNotMatch(@"GUILayout\.Button\([^;]*bodyCellButton(Flush|Compact)", code);
            Assert.DoesNotMatch(@"GUILayout\.TextField\([^;]*bodyCellTextFieldFlush", code);
        }

        private static void AssertEveryToggleIsARowToggle(string code, string where)
        {
            foreach (Match m in Regex.Matches(code, @"GUILayout\.Toggle\((?<args>[^;]*)\);"))
                Assert.True(m.Groups["args"].Value.Contains("rowToggle"),
                    where + ": a body toggle draws at the skin's height: " + m.Value);
        }

        // catches: the Missions tab's Interact column losing its default-height Re-Fly buttons
        // (owner, 2026-12-02: default button height for consistency) when the Recordings tab's
        // buttons shrank.
        [Fact]
        public void MissionsTabReFlyCell_KeepsTheSkinButtonHeight()
        {
            string code = Code();
            Assert.Contains("RowButtonFlush => rowButtonsKeepSkinHeight ? bodyCellButtonFlush : rowButtonFlush", code);
            Assert.Contains("RowButtonCompact => rowButtonsKeepSkinHeight ? bodyCellButtonCompact : rowButtonCompact", code);
            string rewind = File.ReadAllText(Path.Combine(UiDir(), RecordingsTableUISourceFiles.RewindColumns));
            Assert.Matches(@"rowButtonsKeepSkinHeight = true;\s*try\s*\{\s*DrawReFlyColumnCell\(rec, ri, now\);", rewind);
            Assert.Contains("rowButtonsKeepSkinHeight = prevKeepSkinHeight;", rewind);
        }
    }
}
