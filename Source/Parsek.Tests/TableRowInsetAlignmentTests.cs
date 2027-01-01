using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// GUI-TABLE-HEADERS-OFFSET-FROM-CELLS gate: a table's column-header row and its
    /// body rows must share ONE horizontal inset and ONE width per column.
    ///
    /// <para><b>What went wrong.</b> The 2026-09-11 GUI census measured every table
    /// window's rects out of the IMGUI tree dumps. Real Spawn Control drew its header
    /// directly in the window and its rows inside a scroll view plus a
    /// <c>GUI.skin.box</c> group, so every cell sat 8px left of its header and the
    /// expanding Craft column was 16px narrower than its header cell. The Structure
    /// window (header pinned outside the scroll view) was off by 4px the same way. Logistics was the only aligned
    /// table, because its header row and its body rows are siblings inside one box.</para>
    ///
    /// <para><b>The fix these cells pin.</b> Both rows open with an EXPLICIT shared
    /// container style built from <see cref="ParsekUI.TableRowHorizontalInsetPx"/>, and
    /// the body box contributes no horizontal inset of its own. A regression here is
    /// invisible in the product until someone reads a dump, and no headless seam can
    /// call an IMGUI draw path, so the witness is a source scan - comments blanked
    /// first through <see cref="SourceScanText"/>, because the draw sites' own comments
    /// discuss the very call shapes the scan looks for.</para>
    /// </summary>
    public class TableRowInsetAlignmentTests
    {
        /// <summary>One table: the file it lives in, its column-header method, one of
        /// its body-row methods, and whether its header is pinned OUTSIDE the body
        /// scroll view (which is what makes it reserve the scrollbar gutter).</summary>
        private sealed class TableSite
        {
            public string File;
            public string HeaderMethod;
            public string RowMethod;
            public bool HeaderPinnedOutsideScrollView;
            /// <summary>For a table whose pinned header and body scroll view share ONE
            /// body box: the method that opens that box around both. Null otherwise.</summary>
            public string BoxedTableMethod;
            /// <summary>For a table whose body cells are tinted: the style FIELDS its row
            /// method may draw with, each of which must be built from the shared table cell
            /// style. Null for the boxed tables, whose own cell covers them.</summary>
            public string[] CellStyles;
            /// <summary>Methods that pick one of <see cref="CellStyles"/> for a row (their
            /// every <c>return</c> must name one).</summary>
            public string[] CellStyleSelectors;
            /// <summary>For a table whose rows draw a column through a HELPER method rather
            /// than a <c>GUILayout.Width(ColW_...)</c> call in the row method itself: the
            /// helper call's text mapped to the width constant that helper draws, so the
            /// scan counts the column where the row calls it. Null for every other table.</summary>
            public Dictionary<string, string> CallWidths;
            /// <summary>True for the Recordings tab, whose class is split over
            /// <c>RecordingsTableUI.cs</c> and its <c>RecordingsTableUI.&lt;Area&gt;.cs</c>
            /// partial files: <see cref="File"/> names the file holding its header and row
            /// methods, and a whole-class scan reads every file of the class
            /// (<see cref="RecordingsTableUISourceFiles"/>).</summary>
            public bool RecordingsTablePartialClass;
        }

        /// <summary>The Recordings tab's column helpers: each draws exactly one fixed
        /// column of the width named here (the Missions tab reuses the first two, which is
        /// why they are helpers).</summary>
        private static readonly Dictionary<string, string> RecordingsCallWidths =
            new Dictionary<string, string>
            {
                { "DrawLegacyRewindForwardCell(", "ColW_Rewind" },
                { "DrawReFlyColumnCell(", "ColW_ReFly" },
                { "DrawRewindColumnButton(", "ColW_Rewind" },
            };

        private static readonly string[] KerbalsCellStyles =
        {
            "cellPlainStyle", "cellGrayStyle", "cellDeadStyle", "cellRecoveredStyle",
            "cellAboardStyle", "cellStandInStyle",
        };
        private static readonly string[] KerbalsCellSelectors = { "StyleForRosterStatus", "StyleForEndState" };

        private static readonly TableSite[] Tables =
        {
            new TableSite
            {
                File = Path.Combine("UI", "SpawnControlUI.cs"),
                HeaderMethod = "DrawSpawnColumnHeader",
                RowMethod = "DrawSpawnCandidateRows",
                HeaderPinnedOutsideScrollView = true,
                BoxedTableMethod = "DrawSpawnCandidateTable",
            },
            new TableSite
            {
                File = Path.Combine("UI", "StructureListWindowUI.cs"),
                HeaderMethod = "DrawColumnHeader",
                RowMethod = "DrawStepRows",
                HeaderPinnedOutsideScrollView = true,
                BoxedTableMethod = "DrawStepTable",
            },
            // The Mission Profile: the Log's table shape with seven columns and a tree in
            // the expanding Element cell.
            new TableSite
            {
                File = Path.Combine("UI", "MissionProfileWindowUI.cs"),
                HeaderMethod = "DrawColumnHeader",
                RowMethod = "DrawProfileRows",
                HeaderPinnedOutsideScrollView = true,
                BoxedTableMethod = "DrawProfileTable",
            },
            // The Kerbals window's two tabs, rebuilt as column tables 2026-09-15. Both
            // headers are drawn INSIDE the window scroll view that holds their rows, so
            // they take the body row container rather than the gutter-reserving header
            // variant.
            new TableSite
            {
                File = Path.Combine("UI", "KerbalsWindowUI.cs"),
                HeaderMethod = "DrawRosterColumnHeader",
                RowMethod = "DrawRosterRow",
                HeaderPinnedOutsideScrollView = false,
                CellStyles = KerbalsCellStyles,
                CellStyleSelectors = KerbalsCellSelectors,
            },
            new TableSite
            {
                File = Path.Combine("UI", "KerbalsWindowUI.cs"),
                HeaderMethod = "DrawFlightsColumnHeader",
                RowMethod = "DrawFlightRow",
                HeaderPinnedOutsideScrollView = false,
                CellStyles = KerbalsCellStyles,
                CellStyleSelectors = KerbalsCellSelectors,
            },
            // The Recordings tab (the Missions window's raw table), moved onto the house
            // table styles 2026-09-26. Its header is pinned ABOVE the body scroll view, so it
            // takes the gutter-reserving header row style. The Missions tab stays OFF this
            // list (GUI-MISSIONS-WINDOW-MERGED-FIRST-HEADER-CELL). This row pins the header
            // against the LEAF row; RecordingsTabEveryRowKindDrawsTheHeaderColumnSequence pins
            // it against all four row kinds, with the Info / flight-only columns' guards.
            new TableSite
            {
                File = Path.Combine("UI", RecordingsTableUISourceFiles.TableRows),
                HeaderMethod = "DrawRecordingsTableHeader",
                RowMethod = "DrawRecordingRow",
                HeaderPinnedOutsideScrollView = true,
                CallWidths = RecordingsCallWidths,
                RecordingsTablePartialClass = true,
            },
        };

        // A column-width constant: ColW_Foo / SpawnColW_Foo. The ORDERED sequence of
        // these inside a method body is that table's fixed-column layout.
        private static readonly Regex WidthConstant =
            new Regex(@"\b(?:[A-Za-z]*)ColW_[A-Za-z0-9_]+\b", RegexOptions.Compiled);

        // An expanding column, written two ways in the product: the GUILayout option,
        // and SpawnControlUI's own sortable-header helper whose trailing bool IS the
        // expand flag (it passes GUILayout.ExpandWidth(true) on for you).
        private static readonly Regex ExpandMarker =
            new Regex(@"GUILayout\.ExpandWidth\(\s*true\s*\)"
                      + @"|DrawSpawnSortableHeader\([^;]*?,\s*true\s*\)",
                      RegexOptions.Compiled);

        [Fact]
        public void EveryTableHeaderAndBodyRowDeclareTheSameColumnWidths()
        {
            foreach (TableSite t in Tables)
            {
                string prepared = ReadPreparedSource(t.File);
                string header = MethodBody(prepared, t.HeaderMethod, t.File);
                string row = MethodBody(prepared, t.RowMethod, t.File);

                List<string> headerWidths = OrderedWidthConstants(header, t.CallWidths);
                List<string> rowWidths = OrderedWidthConstants(row, t.CallWidths);

                Assert.True(headerWidths.Count > 0,
                    t.File + " / " + t.HeaderMethod
                    + ": no column-width constants found, this cell is vacuous.");
                Assert.Equal(headerWidths, rowWidths);

                int headerExpands = ExpandMarker.Matches(header).Count;
                int rowExpands = ExpandMarker.Matches(row).Count;
                Assert.True(headerExpands == rowExpands,
                    t.File + " / " + t.HeaderMethod + " vs " + t.RowMethod
                    + ": expanding-column count differs (header=" + headerExpands
                    + ", rows=" + rowExpands + "); an expanding column on one side only "
                    + "moves every column right of it.");
            }
        }

        [Fact]
        public void EveryTableHeaderAndBodyRowOpenWithTheSharedRowContainer()
        {
            foreach (TableSite t in Tables)
            {
                string prepared = ReadPreparedSource(t.File);
                string header = MethodBody(prepared, t.HeaderMethod, t.File);
                string row = MethodBody(prepared, t.RowMethod, t.File);

                string expectedHeaderStyle = t.HeaderPinnedOutsideScrollView
                    ? "GetTableHeaderRowStyle()"
                    : "GetTableRowStyle()";

                Assert.DoesNotContain("GUILayout.BeginHorizontal();", header);
                Assert.DoesNotContain("GUILayout.BeginHorizontal();", row);
                Assert.Contains(
                    "GUILayout.BeginHorizontal(parentUI." + expectedHeaderStyle + ")",
                    header);
                Assert.Contains("GUILayout.BeginHorizontal(parentUI.GetTableRowStyle())", row);
            }
        }

        /// <summary>
        /// The body list-area box must not reintroduce the inset the row containers
        /// removed: a bare <c>GUI.skin.box</c> carries L4/R4 margin AND L4/R4 padding
        /// (logged at runtime by RecordingsTableUI as "Rec table skin margins"), which
        /// is exactly the 8px Real Spawn Control was off by.
        /// </summary>
        [Fact]
        public void TableBodyBoxesUseTheZeroInsetBoxStyle()
        {
            foreach (string file in new[]
                     {
                         Path.Combine("UI", "SpawnControlUI.cs"),
                         Path.Combine("UI", "StructureListWindowUI.cs"),
                         Path.Combine("UI", "MissionProfileWindowUI.cs"),
                         Path.Combine("UI", "KerbalsWindowUI.cs"),
                         Path.Combine("UI", "RecordingsTableUI.cs"),
                     })
            {
                // RecordingsTableUI is a partial class: the scan reads the whole class.
                string prepared = file == Path.Combine("UI", "RecordingsTableUI.cs")
                    ? ReadPreparedRecordingsTableClass()
                    : ReadPreparedSource(file);
                Assert.DoesNotContain("GUILayout.BeginVertical(GUI.skin.box)", prepared);
                // Prefix match: a box that also takes layout options is still this box.
                Assert.Contains("GUILayout.BeginVertical(parentUI.GetTableBodyBoxStyle()", prepared);
            }
        }

        /// <summary>
        /// Real Spawn Control and the Structure window keep their column header PINNED
        /// (outside the body scroll view) but inside the SAME dark body box as the rows.
        /// With the box around the rows only, the box's edge started 4px left of the
        /// header cells above it (the 2026-09-24 census, run
        /// 2026-09-24_2043_GUI-6-census-flight-playback: header cells from x=284, body
        /// box from x=280), so the table read as two misaligned blocks. The order the
        /// boxed-table method must keep: open the box, draw the header, open the scroll
        /// view (on the zero-horizontal-margin table scroll style, so it starts where the
        /// header row does), draw the rows, close the scroll view, close the box.
        /// </summary>
        [Fact]
        public void BoxedPinnedTablesDrawHeaderAndScrollViewInsideOneBodyBox()
        {
            int boxed = 0;
            foreach (TableSite t in Tables.Where(x => x.BoxedTableMethod != null))
            {
                boxed++;
                string prepared = ReadPreparedSource(t.File);
                string body = MethodBody(prepared, t.BoxedTableMethod, t.File);
                string where = t.File + " / " + t.BoxedTableMethod;

                int box = body.IndexOf("GUILayout.BeginVertical(parentUI.GetTableBodyBoxStyle()",
                    StringComparison.Ordinal);
                int head = body.IndexOf(t.HeaderMethod + "(", StringComparison.Ordinal);
                int scroll = body.IndexOf("BeginScrollView(", StringComparison.Ordinal);
                int rows = body.IndexOf(t.RowMethod + "(", StringComparison.Ordinal);
                int endScroll = body.IndexOf("GUILayout.EndScrollView()", StringComparison.Ordinal);
                int endBox = body.IndexOf("GUILayout.EndVertical()", StringComparison.Ordinal);

                Assert.True(box >= 0, where + ": does not open the shared body box.");
                Assert.True(head > box, where + ": the header is not drawn inside the body box.");
                Assert.True(scroll > head, where + ": the scroll view does not follow the header.");
                Assert.True(rows > scroll, where + ": the rows are not drawn inside the scroll view.");
                Assert.True(endScroll > rows && endBox > endScroll,
                    where + ": the scroll view and the box do not close after the rows, in that order.");

                string scrollCall = body.Substring(scroll,
                    body.IndexOf(';', scroll) - scroll);
                Assert.Contains("parentUI.GetTableScrollViewStyle()", scrollCall);
            }
            Assert.Equal(3, boxed);
        }

        /// <summary>
        /// Body cell TEXT, not just the cell rect, must start where its header's text does.
        /// The header cells are box-styled (box padding L4), so a body cell drawn with a
        /// bare <c>GUI.skin.label</c> (padding L0) put its text 4px left of the header text
        /// even with both rects at x=284 - which is what the 2026-09-24 census measured in
        /// Real Spawn Control on every column. Every label in these tables' row methods
        /// must pass the cell style derived from <c>ParsekUI.GetTableCellStyle()</c>.
        /// </summary>
        [Fact]
        public void BoxedPinnedTableRowsDrawEveryLabelWithTheSharedCellStyle()
        {
            var label = new Regex(@"GUILayout\.Label\((?<args>[^;]*)\)\s*;",
                RegexOptions.Compiled | RegexOptions.Singleline);
            foreach (TableSite t in Tables.Where(x => x.BoxedTableMethod != null))
            {
                string prepared = ReadPreparedSource(t.File);
                string row = MethodBody(prepared, t.RowMethod, t.File);
                MatchCollection labels = label.Matches(row);
                Assert.True(labels.Count > 0, t.File + " / " + t.RowMethod
                    + ": no labels found, this cell is vacuous.");
                foreach (Match m in labels)
                {
                    Assert.True(Regex.IsMatch(m.Groups["args"].Value, @"\bcellStyle\b"),
                        t.File + " / " + t.RowMethod + ": a body label does not pass the "
                        + "shared cell style, so its text sits one box padding left of its "
                        + "header: GUILayout.Label(" + m.Groups["args"].Value + ")");
                }
                // ... and that local really is the shared cell style (or a copy of it).
                Assert.Contains("GetTableCellStyle()", prepared);
            }
        }

        /// <summary>
        /// The same rule for the Kerbals tables, whose body cells are TINTED (a lost
        /// kerbal) and include label-styled BUTTONS (the Last-flight and Flights
        /// cells): every
        /// <c>GUILayout.Label</c> / <c>Button</c> / <c>Toggle</c> in the row method draws
        /// with one of the window's cell style fields (directly, or through a local picked
        /// by a selector method whose every return names one), never a bare skin style,
        /// and each of those fields is built from <c>ParsekUI.GetTableCellStyle()</c>. The
        /// 2026-09-25 census measured the Kerbals roster at header text x=289, body text
        /// x=285 before this.
        /// </summary>
        [Fact]
        public void TintedTableRowsDrawEveryCellWithACellStyleBuiltOnTheSharedOne()
        {
            var call = new Regex(@"GUILayout\.(?:Label|Button|Toggle)\(", RegexOptions.Compiled);
            var styleIdent = new Regex(@"\b(?!GUIStyle\b)[A-Za-z_][A-Za-z0-9_]*Style\b",
                RegexOptions.Compiled);
            int checkedSites = 0;
            foreach (TableSite t in Tables.Where(x => x.CellStyles != null))
            {
                checkedSites++;
                string prepared = ReadPreparedSource(t.File);
                string where = t.File + " / " + t.RowMethod;
                var allowed = new HashSet<string>(t.CellStyles, StringComparer.Ordinal);

                // Each allowed field is built on the shared cell style, through the one
                // local EnsureStyles reads it into.
                Assert.Contains("tableCell = parentUI.GetTableCellStyle()", prepared);
                foreach (string field in t.CellStyles)
                {
                    Assert.True(Regex.IsMatch(prepared,
                            @"\b" + Regex.Escape(field) + @"\s*=\s*(?:new GUIStyle\(\s*)?tableCell\b"),
                        t.File + ": cell style field " + field
                        + " is not built from the shared table cell style (tableCell).");
                }

                string row = MethodBody(prepared, t.RowMethod, t.File);
                var usedStyles = new HashSet<string>(StringComparer.Ordinal);
                int calls = 0;
                foreach (Match m in call.Matches(row))
                {
                    calls++;
                    string args = BalancedArgs(row, m.Index + m.Length - 1);
                    Assert.DoesNotContain("GUI.skin", args);
                    var names = styleIdent.Matches(args).Cast<Match>().Select(x => x.Value).ToList();
                    Assert.True(names.Count > 0, where + ": a body cell names no style: " + args);
                    foreach (string n in names) usedStyles.Add(n);
                }
                Assert.True(calls > 0, where + ": no cells found, this gate is vacuous.");

                foreach (string used in usedStyles)
                {
                    if (allowed.Contains(used)) continue;
                    // A row-local: its initializer may name only allowed fields and
                    // selector methods, and each selector returns only allowed fields.
                    Match local = Regex.Match(row,
                        @"GUIStyle\s+" + Regex.Escape(used) + @"\s*=(?<expr>[^;]*);");
                    Assert.True(local.Success, where + ": body cell style " + used
                        + " is neither a cell style field nor a row-local picked from one.");
                    string expr = local.Groups["expr"].Value;
                    foreach (Match n in styleIdent.Matches(expr))
                        Assert.True(allowed.Contains(n.Value),
                            where + ": " + used + " can be " + n.Value + ", which is not a cell style.");
                    Assert.NotNull(t.CellStyleSelectors);
                    foreach (string selector in t.CellStyleSelectors)
                    {
                        if (!expr.Contains(selector + "(")) continue;
                        string body = MethodBody(prepared, selector, t.File);
                        var returns = Regex.Matches(body, @"return\s+(?<v>[A-Za-z_][A-Za-z0-9_.]*)\s*;");
                        Assert.True(returns.Count > 0, t.File + " / " + selector + ": no returns.");
                        foreach (Match r in returns)
                            Assert.True(allowed.Contains(r.Groups["v"].Value),
                                t.File + " / " + selector + " returns " + r.Groups["v"].Value
                                + ", which is not a cell style.");
                    }
                }
            }
            Assert.Equal(2, checkedSites);
        }

        /// <summary>
        /// The other text drawn INSIDE the Kerbals table bodies - the fold rows
        /// (plain-kerbals fold, each Flights group) - sits under the first column too, so
        /// it is built on the shared cell style as well.
        /// </summary>
        [Fact]
        public void TintedTableBodyFoldAndEmptyLinesUseTheSharedCellStyle()
        {
            string kerbals = ReadPreparedSource(Path.Combine("UI", "KerbalsWindowUI.cs"));
            Assert.Matches(@"\bgroupHeaderStyle\s*=\s*new GUIStyle\(\s*tableCell\b", kerbals);
        }

        /// <summary>
        /// The shared cell style takes the column header style's HORIZONTAL padding
        /// through the pure rule, so the text inset cannot drift from the header's.
        /// </summary>
        [Fact]
        public void TheSharedCellStyleTakesTheColumnHeaderHorizontalPadding()
        {
            string prepared = ReadPreparedSource("UI/ParsekUI.cs");
            string ensure = Regex.Replace(
                MethodBody(prepared, "EnsureSharedHeaderStyles", "UI/ParsekUI.cs"), @"\s+", " ");
            Assert.Contains("RectOffset hdrPad = sharedColumnHeaderStyle.padding;", ensure);
            Assert.Contains(
                "ComposeTableCellPadding( hdrPad.left, hdrPad.right, lblPad.top, lblPad.bottom)",
                ensure);
            string cell = AssignmentBlock(prepared, "sharedTableCellStyle");
            Assert.Contains("new GUIStyle(GUI.skin.label)", cell);
            Assert.Contains("cellPad[0]", cell);
        }

        /// <summary>The padding rule itself: horizontal from the header, vertical from
        /// the label, in {left, right, top, bottom} order.</summary>
        [Fact]
        public void ComposeTableCellPadding_TakesHeaderHorizontalAndLabelVertical()
        {
            Assert.Equal(new[] { 4, 4, 3, 3 }, ParsekUI.ComposeTableCellPadding(4, 4, 3, 3));
            Assert.Equal(new[] { 6, 2, 0, 1 }, ParsekUI.ComposeTableCellPadding(6, 2, 0, 1));
        }

        /// <summary>
        /// A header pinned OUTSIDE its body scroll view reserves the vertical-scrollbar
        /// gutter as its own right padding. That reservation is only correct if the bar
        /// is always actually there, so those scroll views must FORCE it
        /// (<c>alwaysShowVertical: true</c>); with auto bars a short list shows none and
        /// the body runs a scrollbar-width wider than the header reserved for.
        /// </summary>
        [Fact]
        public void PinnedHeaderTablesForceTheVerticalScrollbar()
        {
            foreach (TableSite t in Tables.Where(x => x.HeaderPinnedOutsideScrollView))
            {
                string prepared = t.RecordingsTablePartialClass
                    ? ReadPreparedRecordingsTableClass()
                    : ReadPreparedSource(t.File);
                var forced = new Regex(
                    @"BeginScrollView\(\s*[A-Za-z0-9_.]+\s*,\s*false\s*,\s*true\s*,",
                    RegexOptions.Compiled);
                Assert.True(forced.IsMatch(prepared),
                    t.File + ": a table whose header reserves the scrollbar gutter must "
                    + "open its body scroll view with alwaysShowVertical: true.");
            }
        }

        /// <summary>
        /// The two shared row containers must carry the SAME left inset constant - that
        /// is the whole point of the pair - and the header variant must differ from the
        /// body variant only by adding the scrollbar gutter on the RIGHT.
        /// </summary>
        [Fact]
        public void TheSharedRowContainersCarryOneLeftInsetConstant()
        {
            Assert.Equal(0, ParsekUI.TableRowHorizontalInsetPx);

            string prepared = ReadPreparedSource("UI/ParsekUI.cs");

            string rowStyle = AssignmentBlock(prepared, "sharedTableRowStyle");
            string headerStyle = AssignmentBlock(prepared, "sharedTableHeaderRowStyle");
            string boxStyle = AssignmentBlock(prepared, "sharedTableBodyBoxStyle");

            // Every horizontal edge in all three comes from the one constant; nothing
            // spells a literal inset of its own.
            foreach (var pair in new[]
                     {
                         Tuple.Create("sharedTableRowStyle", rowStyle),
                         Tuple.Create("sharedTableHeaderRowStyle", headerStyle),
                         Tuple.Create("sharedTableBodyBoxStyle", boxStyle),
                     })
            {
                Assert.Contains("TableRowHorizontalInsetPx", pair.Item2);
            }

            // The header variant is built FROM the body variant, so the left inset
            // cannot drift between them.
            Assert.Contains("new GUIStyle(sharedTableRowStyle)", headerStyle);
            // ... and its only horizontal difference is the gutter on the right.
            Assert.Contains("VerticalScrollbarGutterWidth()", headerStyle);
            Assert.DoesNotContain("VerticalScrollbarGutterWidth()", rowStyle);
            Assert.DoesNotContain("VerticalScrollbarGutterWidth()", boxStyle);
        }

        /// <summary>
        /// The reserved gutter is DERIVED from the skin, never a literal: a pinned
        /// header owes its body the scroll view's real scrollbar footprint
        /// (<c>fixedWidth + margin.left</c>, per decompiled
        /// <c>GUIScrollGroup.SetHorizontal</c>) PLUS one cell margin, because
        /// <c>GUILayoutGroup.SetHorizontal</c> takes
        /// <c>max(style.padding.right, lastChild.margin.right)</c> - so that padding
        /// REPLACES the body's own trailing cell margin instead of adding to it.
        /// Reserving <c>fixedWidth</c> alone is what PR #1679 shipped and what the
        /// 2026-09-11 re-flight measured 5px short.
        /// </summary>
        [Fact]
        public void TheReservedGutterIsDerivedFromTheSkinScrollbarAndOneCellMargin()
        {
            string prepared = ReadPreparedSource("UI/ParsekUI.cs");

            string footprint = MethodBody(prepared, "VerticalScrollbarFootprintWidth",
                "UI/ParsekUI.cs");
            // The footprint is BOTH scrollbar terms, read off the live skin.
            Assert.Contains("verticalScrollbar.fixedWidth", footprint);
            Assert.Contains("verticalScrollbar.margin.left", footprint);

            string gutter = MethodBody(prepared, "VerticalScrollbarGutterWidth",
                "UI/ParsekUI.cs");
            Assert.Contains("VerticalScrollbarFootprintWidth()", gutter);
            Assert.Contains("TableCellHorizontalMarginPx()", gutter);
            // No digits in that body: any number there would be a hard-coded
            // reservation, which is the defect this cell exists for.
            Assert.False(Regex.IsMatch(gutter, @"\d"),
                "ParsekUI.VerticalScrollbarGutterWidth must derive the gutter from the "
                + "skin, not spell a literal: " + gutter);

            string cellMargin = MethodBody(prepared, "TableCellHorizontalMarginPx",
                "UI/ParsekUI.cs");
            Assert.Contains("label.margin.right", cellMargin);

            // Fallbacks only, for a skin that has no scrollbar style at all. Pinned to
            // what the 2026-09-11 census measured (run
            // 2026-09-11_1706_GUI-6-census-flight-playback): a 15px bar plus its 1px
            // left margin stepped every scroll view's content in by 16 (Real Spawn
            // Control 730 -> 714, Structure 980 -> 964), and every cell style the
            // tables use reports margin R4.
            Assert.Equal(16f, ParsekUI.DefaultVerticalScrollbarFootprintWidth);
            Assert.Equal(4, ParsekUI.DefaultTableCellHorizontalMarginPx);
        }

        /// <summary>
        /// The Recordings tab owes its pinned header the SAME derived gutter as the other
        /// pinned-header tables, and since 2026-09-26 takes it the same way: through the
        /// header row style (<c>GetTableHeaderRowStyle</c>, whose right padding is
        /// <c>VerticalScrollbarGutterWidth()</c>, pinned above), not a trailing
        /// <c>GUILayout.Space</c> - which would now reserve it twice. Its header's last cell
        /// (the Archive container) has margin R0, so the padding form ends the header at the
        /// x the old Space form did.
        ///
        /// <para>The Missions tab is deliberately NOT here. The same census measured its
        /// rows at x=10 width 1319 - its body box spends NO padding - so its header owes
        /// the bare scrollbar footprint, not the gutter, and pointing it at this helper
        /// would walk its data columns from 1px off to 4px off the other way. It keeps
        /// its own reservation under GUI-MISSIONS-WINDOW-MERGED-FIRST-HEADER-CELL, whose
        /// fix is structural (the merged leading header cell).</para>
        /// </summary>
        [Fact]
        public void TheRecordingsTabGutterRoutesThroughTheSharedDerivation()
        {
            string recordings = ReadPreparedRecordingsTableClass();
            string header = MethodBody(
                ReadPreparedSource(Path.Combine("UI", RecordingsTableUISourceFiles.TableRows)),
                "DrawRecordingsTableHeader", RecordingsTableUISourceFiles.TableRows);
            Assert.Contains("GUILayout.BeginHorizontal(parentUI.GetTableHeaderRowStyle())", header);
            // ... and reserves it exactly once: no trailing Space on top of the padding, and
            // no Space sized from a locally read fixedWidth.
            Assert.DoesNotContain(
                "GUILayout.Space(ParsekUI.VerticalScrollbarGutterWidth())", recordings);
            Assert.DoesNotContain("GUILayout.Space(scrollbarWidth)", recordings);

            string missions = ReadPreparedSource(Path.Combine("UI", "MissionsWindowUI.cs"));
            Assert.DoesNotContain(
                "GUILayout.Space(ParsekUI.VerticalScrollbarGutterWidth())", missions);
        }

        /// <summary>
        /// The Missions tab's header reserves the bare scrollbar FOOTPRINT
        /// (<c>fixedWidth + margin.left</c>, 16 in KSP's skin), not <c>fixedWidth</c> (15):
        /// the census measured its data columns 1 px right of their cells with 15
        /// (GUI-MISSIONS-WINDOW-MERGED-FIRST-HEADER-CELL), and its body box spends no right
        /// padding, so the shared gutter (20) would walk them 4 px the other way.
        /// </summary>
        [Fact]
        public void TheMissionsTabHeaderReservesTheBareScrollbarFootprint()
        {
            string header = MethodBody(
                ReadPreparedSource(Path.Combine("UI", "MissionsWindowUI.cs")),
                "DrawColumnHeader", "MissionsWindowUI.cs");
            Assert.Contains("GUILayout.Space(ParsekUI.VerticalScrollbarFootprintWidth())", header);
            Assert.DoesNotContain("verticalScrollbar.fixedWidth", header);
            Assert.DoesNotContain("VerticalScrollbarGutterWidth", header);
        }

        /// <summary>
        /// The arithmetic the fix rests on, run against the numbers the 2026-09-11
        /// census actually measured, with the header's right padding built the way
        /// <c>EnsureSharedHeaderStyles</c> builds it
        /// (<c>TableRowHorizontalInsetPx + (int)VerticalScrollbarGutterWidth()</c>) through
        /// the SHIPPED gutter rule <c>ParsekUI.ComposeScrollbarGutterWidth</c>, fed the
        /// measured skin terms (the live wrapper reads <c>GUI.skin</c>, which cannot run
        /// headless; <see cref="TheReservedGutterIsDerivedFromTheSkinScrollbarAndOneCellMargin"/>
        /// pins that the wrapper routes through the footprint and cell-margin readers).
        /// A gutter rule that takes the max of the two terms instead of their sum reds
        /// here. Unity reduces a styled group's content width by
        /// <c>max(padding.left, firstChild.margin.left)</c> on the left and
        /// <c>max(padding.right, lastChild.margin.right)</c> on the right (decompiled
        /// <c>GUILayoutGroup.SetHorizontal</c>, UnityEngine.IMGUIModule, KSP 1.12.5).
        /// </summary>
        [Fact]
        public void HeaderAndBodyContentWidthsMatchOnlyWithFootprintPlusCellMargin()
        {
            // Census-measured layout facts (run 2026-09-11_1706_GUI-6-census-flight-playback),
            // kept literal because Unity produced them, not Parsek: every cell style
            // reports margin R4, the bar is 15 wide, and each scroll view's content is one
            // 16px footprint narrower than the header row above it.
            const int cellMargin = 4;
            const int barFixedWidth = 15;   // what PR #1679 reserved
            var measuredHeaderAndBodyRectWidths = new[]
            {
                Tuple.Create(730, 714),     // Real Spawn Control
                Tuple.Create(980, 964),     // Structure window
            };

            foreach (var widths in measuredHeaderAndBodyRectWidths)
            {
                int headerRectWidth = widths.Item1;
                int footprint = widths.Item1 - widths.Item2;
                int shippedHeaderPaddingRight = ParsekUI.TableRowHorizontalInsetPx
                    + (int)ParsekUI.ComposeScrollbarGutterWidth(footprint, cellMargin);
                // Body row: the shared row style, zero horizontal padding, 4px cells.
                int bodyContent = ContentWidth(widths.Item2, 0, 0, cellMargin, cellMargin);

                Assert.Equal(
                    bodyContent,
                    ContentWidth(headerRectWidth, ParsekUI.TableRowHorizontalInsetPx,
                        shippedHeaderPaddingRight, cellMargin, cellMargin));

                // The two reservations that do NOT work, and by exactly how much: the
                // 5px measured after #1679 splits into 1px of scrollbar margin and the
                // 4px cell margin the max() replaces.
                Assert.Equal(
                    cellMargin + (footprint - barFixedWidth),
                    ContentWidth(headerRectWidth, 0, barFixedWidth, cellMargin, cellMargin)
                        - bodyContent);
                Assert.Equal(
                    cellMargin,
                    ContentWidth(headerRectWidth, 0, footprint, cellMargin, cellMargin)
                        - bodyContent);
            }
        }

        /// <summary>Content width Unity gives the children of a styled horizontal layout
        /// group.</summary>
        private static int ContentWidth(int rectWidth, int paddingLeft, int paddingRight,
            int firstChildMarginLeft, int lastChildMarginRight)
        {
            return rectWidth
                   - Math.Max(paddingLeft, firstChildMarginLeft)
                   - Math.Max(paddingRight, lastChildMarginRight);
        }

        /// <summary>
        /// Logistics is the table the census measured at zero offset, and the reason is
        /// structural: its column-header row and its body rows are siblings inside ONE
        /// <c>BeginVertical(GUI.skin.box)</c>, so they cannot diverge. Pinned here so a
        /// future refactor that lifts either header out of its bubble has to face this
        /// cell rather than silently earning the 4px offset every other table had.
        /// </summary>
        [Fact]
        public void LogisticsKeepsItsHeaderInsideTheSameBubbleAsItsRows()
        {
            string prepared = ReadPreparedSource(Path.Combine("UI", "LogisticsWindowUI.cs"));

            foreach (var pair in new[]
                     {
                         Tuple.Create("DrawRouteSectionBubble", "DrawRouteSortableHeader"),
                         Tuple.Create("DrawCandidateSectionBubble", "DrawCandidateColumnHeader"),
                     })
            {
                string body = MethodBody(prepared, pair.Item1,
                    Path.Combine("UI", "LogisticsWindowUI.cs"));
                int box = body.IndexOf("GUILayout.BeginVertical(GUI.skin.box)", StringComparison.Ordinal);
                int head = body.IndexOf(pair.Item2 + "(", StringComparison.Ordinal);
                int end = body.IndexOf("GUILayout.EndVertical()", StringComparison.Ordinal);
                Assert.True(box >= 0 && head > box && end > head,
                    "LogisticsWindowUI." + pair.Item1 + ": " + pair.Item2
                    + " must be called INSIDE the section bubble's box group (box=" + box
                    + ", header=" + head + ", end=" + end + ").");
            }
        }

        /// <summary>
        /// Logistics Model 1: the header and every row add or drop the Advanced-only Runs
        /// column from ONE bool, latched once per pass in DrawWindow before the first
        /// section draws, so a Layout pass and its Repaint pass always draw the same
        /// columns. Neither the header nor the row may read the mode itself (a mode change
        /// between the two would misalign every column under the header).
        /// </summary>
        [Fact]
        public void LogisticsHeaderAndRowsReadOneLatchedTuningBool()
        {
            string file = Path.Combine("UI", "LogisticsWindowUI.cs");
            string prepared = ReadPreparedSource(file);
            foreach (string method in new[] { "DrawRouteSortableHeader", "DrawRouteRow" })
            {
                string body = MethodBody(prepared, method, file);
                Assert.Contains("if (drawTuning)", body);
                Assert.DoesNotContain("AppliedUiComplexityMode", body);
                Assert.DoesNotContain("ShowsRouteTuning", body);
            }
            string draw = MethodBody(prepared, "DrawWindow", file);
            int latch = draw.IndexOf("drawTuning = ", StringComparison.Ordinal);
            int firstSection = draw.IndexOf("DrawRouteSectionBubble(", StringComparison.Ordinal);
            Assert.True(latch >= 0 && firstSection > latch,
                "LogisticsWindowUI.DrawWindow must latch drawTuning before the first section draws.");
        }

        /// <summary>
        /// The Runs every and Priority steppers in the expanded detail block are one fixed grid:
        /// the same label column, the same "-" / "+" button width and the same value cell
        /// (measured once from the widest value either can show), so both "-" buttons sit in one
        /// column and both "+" buttons in another whatever the values. Every button draws with the
        /// same explicit button style. Both draw in Basic too (owner, 2027-01-01).
        /// </summary>
        [Fact]
        public void LogisticsDetailSteppersShareOneGrid()
        {
            string file = Path.Combine("UI", "LogisticsWindowUI.cs");
            string prepared = ReadPreparedSource(file);
            const string button =
                @"GUI\.skin\.button,\s*GUILayout\.Width\(LogisticsRoutePresentation\.StepperButtonWidth\)";
            foreach (string method in new[] { "DrawCadenceStepper", "DrawPriorityStepper" })
            {
                string body = MethodBody(prepared, method, file);
                Assert.Equal(1, Regex.Matches(body,
                    @"GUILayout\.Width\(LogisticsRoutePresentation\.StepperLabelWidth\)").Count);
                // The value is centred, and drawn with the style that measured its cell.
                Assert.Equal(1, Regex.Matches(body, @"stepperValueStyle,\s*GUILayout\.Width\(stepperValueWidth\)").Count);
                Assert.DoesNotMatch(@"GUILayout\.Width\(\s*\d", body);
                Assert.Contains("GUILayout.BeginHorizontal(GUILayout.Height(stepperRowHeight))", body);
            }
            string priority = MethodBody(prepared, "DrawPriorityStepper", file);
            Assert.Equal(2, Regex.Matches(priority, button).Count);
            // A "+" stepper draws through the rewatch edit lock's Button wrapper.
            Assert.Equal(4, Regex.Matches(priority, @"\b(GUILayout|RewatchEditLock)\.(Label|Button)\(").Count);

            // Runs every: label, "-", one value control (a text field or the window words), "+", note.
            string cadence = MethodBody(prepared, "DrawCadenceStepper", file);
            Assert.Equal(2, Regex.Matches(cadence, @"DrawCadenceStep\(route, n, ""[-+]"", [-+]1,").Count);
            Assert.Equal(3, Regex.Matches(cadence, @"\bGUILayout\.Label\(").Count);
            Assert.Equal(1, Regex.Matches(MethodBody(prepared, "DrawCadenceStep", file), button).Count);
            string field = MethodBody(prepared, "DrawIntervalField", file);
            int fields = Regex.Matches(field, @"GUILayout\.TextField\(").Count;
            Assert.Equal(3, fields);
            Assert.Equal(fields, Regex.Matches(field, @"GUILayout\.Width\(stepperValueWidth\)").Count);

            string detail = MethodBody(prepared, "DrawRouteDetail", file);
            Assert.Matches(@"DrawCadenceStepper\(route, leg\);\s*DrawPriorityStepper\(route\);\s*if \(drawTuning\)", detail);
            Assert.Contains("stepperRowHeight = LogisticsRoutePresentation.StepperRowHeight(", prepared);
            Assert.Contains("stepperValueWidth = LogisticsRoutePresentation.StepperValueCellWidth(", prepared);
            Assert.Contains("stepperValueStyle.CalcSize(", prepared);
        }

        /// <summary>
        /// Decision 1a, as laid out 2026-10-03: Delete lives in the expanded detail block,
        /// out of the scan line, in the block's own Interact column (owner layout 2026-12-12:
        /// Rename | Delete side by side on the first line, Log on the second, Update parts on
        /// the third) - never on a button row
        /// of its own.
        /// Every route-detail line ends in that slot cell, so the buttons take the block's
        /// first lines. The row and its Interact cell never arm Delete.
        /// </summary>
        [Fact]
        public void LogisticsDeleteLivesInTheDetailBlock()
        {
            string file = Path.Combine("UI", "LogisticsWindowUI.cs");
            string prepared = ReadPreparedSource(file);
            foreach (string method in new[] { "DrawRouteRow", "DrawRouteInteractCell", "DrawRouteDetail" })
                Assert.DoesNotContain("pendingConfirmDeleteRoute =", MethodBody(prepared, method, file));
            string slotButton = MethodBody(prepared, "DrawDetailSlotButton", file);
            Assert.Contains("pendingConfirmDeleteRoute = route", slotButton);
            Assert.Contains("InteractSingleWidth", slotButton);
            // Update parts (owner ruling 2026-10-07): its own slot case draws the button in
            // BOTH modes (no drawTuning gate), greys it with its reason through the window's
            // disabled-hover pattern while a run is under way, and the click queues the confirm
            // that lists what it would change (owner request 2026-12-12); the adoption and the
            // hover refresh run in that dialog's Update (LogisticsWindowUI.Actions.cs).
            int updateCase = slotButton.IndexOf("case RouteDetailSlot.UpdateParts:", StringComparison.Ordinal);
            int afterUpdate = updateCase < 0 ? -1 : slotButton.IndexOf("case ", updateCase + 1, StringComparison.Ordinal);
            Assert.True(updateCase >= 0 && afterUpdate > updateCase,
                "LogisticsWindowUI.DrawDetailSlotButton: Update parts needs its own slot case.");
            string update = slotButton.Substring(updateCase, afterUpdate - updateCase);
            Assert.DoesNotContain("drawTuning", update);
            // The eligibility read flows into BOTH the greyed state and the click: the reason
            // decides live, live greys the button and carries the reason, and the action runs
            // only on a live click (PR #2043 review: `bool live = true;` survived the old
            // presence-only checks). Whitespace-tolerant so CRLF / LF checkouts agree.
            Match reasonDecl = Regex.Match(update,
                @"string\s+reason\s*=\s*LogisticsRoutePresentation\.UpdatePartsDisabledReason\(\s*route\s*\)\s*;");
            Match liveDecl = Regex.Match(update,
                @"bool\s+live\s*=\s*string\.IsNullOrEmpty\(\s*reason\s*\)\s*;");
            // A running Mission Rewatch greys it too, its reason first, and the click refuses
            // through the edit lock (design-mission-rewatch.md 12 item 11).
            Match greys = Regex.Match(update, @"GUI\.enabled\s*=\s*live\s*&&\s*!rewatchLocked\s*;");
            Match carries = Regex.Match(update,
                @"DisabledHoverEcho\.CarryLastControl\(\s*live\s*&&\s*!rewatchLocked\s*,\s*RewatchEditLock\.ReasonFirst\(\s*rewatchLocked\s*,\s*reason\s*\)\s*\)");
            Match guard = Regex.Match(update,
                @"if\s*\(\s*clicked\s*&&\s*live\s*&&\s*!RewatchEditLock\.RefuseEdit\([^)]*\)\s*\)\s*\{");
            Assert.True(reasonDecl.Success && liveDecl.Success && greys.Success && carries.Success && guard.Success,
                "LogisticsWindowUI.DrawDetailSlotButton (Update parts): live must be string.IsNullOrEmpty(reason) of "
                + "UpdatePartsDisabledReason(route), grey the button, carry the reason, and guard the click.");
            Assert.True(reasonDecl.Index < liveDecl.Index && liveDecl.Index < greys.Index
                    && greys.Index < guard.Index,
                "LogisticsWindowUI.DrawDetailSlotButton (Update parts): read the reason, derive live, grey, then guard.");
            // Neither flag is reassigned after its one declaration (a `live = true;` after the
            // declaration would pass the order checks above).
            Assert.Single(Regex.Matches(update, @"\blive\s*=(?!=)").Cast<Match>());
            Assert.Single(Regex.Matches(update, @"\breason\s*=(?!=)").Cast<Match>());
            // The confirm is queued INSIDE the guarded block (brace-balanced over the
            // comment-stripped, literal-masked text), not merely somewhere after its `if`.
            int guardOpen = guard.Index + guard.Length - 1;
            int guardClose = -1;
            for (int i = guardOpen, depth = 0; i < update.Length && guardClose < 0; i++)
            {
                if (update[i] == '{') depth++;
                else if (update[i] == '}' && --depth == 0) guardClose = i;
            }
            Assert.True(guardClose > guardOpen,
                "LogisticsWindowUI.DrawDetailSlotButton (Update parts): unbalanced live-click guard block.");
            string guarded = update.Substring(guardOpen, guardClose - guardOpen + 1);
            Assert.True(guarded.Contains("pendingConfirmUpdatePartsRoute = route"),
                "LogisticsWindowUI.DrawDetailSlotButton (Update parts): the confirm must be queued "
                + "inside the live-click guard block.");
            // The click never adopts: only the confirm's Update does.
            Assert.Empty(Regex.Matches(update, @"\bAdoptCurrentParts\(").Cast<Match>());
            Assert.DoesNotContain("DrawRouteDetailButtonRow", prepared);
            // Every route-detail line shape ends in the slot cell; a shape that skipped it
            // would shift the slots and leave its label wider than the rest.
            foreach (string method in new[]
                     {
                         "DrawEndpointRescan", "DrawMultiStopEndpointRescan",
                         "DrawCadenceStepper", "DrawPriorityStepper", "DrawFlightsUsedLine",
                     })
                Assert.Contains("DrawDetailSlotCell()", MethodBody(prepared, method, file));
            // The two DetailLine overloads that draw (the third forwards to one of them).
            foreach (string overload in new[] { @"string text,\s*GUIStyle style", @"GUIContent content" })
                Assert.True(Regex.IsMatch(prepared,
                        @"void\s+DetailLine\(\s*" + overload + @"\s*\)\s*\{[^}]*DrawDetailSlotCell\(\)"),
                    "LogisticsWindowUI.DetailLine(" + overload + ") must end in DrawDetailSlotCell().");
            // The Interact grid: line 1 is the state button then Send, line 2 Go to then Watch
            // (owner layout 2026-12-12); every cell the same measured pair width, the column
            // the measured column width in the header and every row, Go to through the
            // Missions cross-link. Log opens the Route History from the detail block's slot.
            string grid = MethodBody(prepared, "DrawRouteInteractCell", file);
            int send = grid.IndexOf("SendButtonLabel", StringComparison.Ordinal);
            int goTo = grid.IndexOf("DrawRouteGoToButton(", StringComparison.Ordinal);
            int watch = grid.IndexOf("DrawRouteWatchButton(route, pair)", StringComparison.Ordinal);
            int line2 = grid.IndexOf("GUILayout.BeginHorizontal()", send < 0 ? 0 : send, StringComparison.Ordinal);
            Assert.True(send > 0 && line2 > send && goTo > line2 && watch > goTo,
                "LogisticsWindowUI.DrawRouteInteractCell: line 1 must end in Send, line 2 be Go to then Watch.");
            Assert.Contains("GUILayout.Width(interactColumnWidth)", grid);
            Assert.DoesNotContain("InteractButtonWidth", grid);
            Assert.Contains("DrawInteractHeaderCell()",
                MethodBody(prepared, "DrawRouteSortableHeader", file));
            Assert.Contains("PressRouteGoTo(", MethodBody(prepared, "DrawRouteGoToButton", file));
            Assert.Contains("ShowMissionForRecording(", MethodBody(prepared, "PressRouteGoTo", file));
            Assert.DoesNotContain("OpenRouteHistoryWindow(", grid);
            int logCase = slotButton.IndexOf("case RouteDetailSlot.Log:", StringComparison.Ordinal);
            int afterLog = logCase < 0 ? -1 : slotButton.IndexOf("case ", logCase + 1, StringComparison.Ordinal);
            Assert.True(logCase >= 0 && afterLog > logCase
                        && slotButton.Substring(logCase, afterLog - logCase).Contains("OpenRouteHistoryWindow("),
                "LogisticsWindowUI.DrawDetailSlotButton: the Log slot must open the Route History.");
            // Trim... sits directly under Log (owner ruling 2026-12-12): its own slot case
            // opens the Route Trim window's trim form, greys with the cached gate reason and
            // refuses through the edit lock during a rewatch.
            int trimCase = slotButton.IndexOf("case RouteDetailSlot.Trim:", StringComparison.Ordinal);
            int afterTrim = trimCase < 0 ? -1 : slotButton.IndexOf("case ", trimCase + 1, StringComparison.Ordinal);
            Assert.True(logCase >= 0 && trimCase > logCase && afterTrim > trimCase,
                "LogisticsWindowUI.DrawDetailSlotButton: Trim needs its own slot case after Log.");
            string trim = slotButton.Substring(trimCase, afterTrim - trimCase);
            Assert.Contains("GetRouteTrimUI()", trim);
            Assert.Contains("OpenForRoute(route.Id)", trim);
            Assert.Contains("leg.TrimDisabledReason", trim);
            Assert.True(Regex.IsMatch(trim, @"GUI\.enabled\s*=\s*live\s*&&\s*!rewatchLocked\s*;")
                && Regex.IsMatch(trim, @"if\s*\(\s*clicked\s*&&\s*live\s*&&\s*!RewatchEditLock\.RefuseEdit\("),
                "LogisticsWindowUI.DrawDetailSlotButton (Trim): grey on the reason and guard the click.");
            // The Watch greys through the window's disabled-hover pattern with the decided
            // reason, and the click acts only on a live button.
            string watchButton = MethodBody(prepared, "DrawRouteWatchButton", file);
            Assert.Contains("GUI.enabled = view.Enabled;", watchButton);
            Assert.Contains("DisabledHoverEcho.CarryLastControl(view.Enabled", watchButton);
            Assert.Contains("if (clicked && view.Enabled)", watchButton);

            // Decision 3b: the live Cancel of a Send-armed route before launch goes through
            // the dedicated cancel path (TryCancelSendOnce, no ledger row), never TryPause.
            string interact = MethodBody(prepared, "DrawRouteInteractCell", file);
            int cancel = interact.IndexOf("ArmedLine1.Cancel:", StringComparison.Ordinal);
            int nextCase = interact.IndexOf("case ", cancel + 1, StringComparison.Ordinal);
            Assert.True(cancel >= 0 && nextCase > cancel
                        && interact.Substring(cancel, nextCase - cancel).Contains("pendingCancelSend = route")
                        && !interact.Substring(cancel, nextCase - cancel).Contains("pendingPause = route"),
                "LogisticsWindowUI.DrawRouteInteractCell: the Cancel branch must set pendingCancelSend, not pendingPause.");
        }

        /// <summary>
        /// The candidates table on the route tables' grid: # | Route (name over the grey
        /// from/to line, in the route rows' two styles) | Would deliver | Transit | Interact (the measured column, the shared centred header cell).
        /// Its Interact cell is exactly two singles - Create route, then Dismiss - at the
        /// detail block's single width, with no condition around either, so the control
        /// count never depends on state. The Origin / Destination / Actions columns are gone.
        /// </summary>
        [Fact]
        public void LogisticsCandidatesUseTheRouteGrid()
        {
            string file = Path.Combine("UI", "LogisticsWindowUI.cs");
            string prepared = ReadPreparedSource(file);
            foreach (string gone in new[] { "ColW_Origin", "ColW_Destination", "ColW_CandidateActions", "ColW_CandidateTransit" })
                Assert.DoesNotContain(gone, prepared);

            string header = MethodBody(prepared, "DrawCandidateColumnHeader", file);
            int num = header.IndexOf("GUILayout.Width(ColW_Num)", StringComparison.Ordinal);
            int route = header.IndexOf("GUILayout.ExpandWidth(true)", StringComparison.Ordinal);
            int deliver = header.IndexOf("GUILayout.Width(ColW_WouldDeliver)", StringComparison.Ordinal);
            int transit = header.IndexOf("GUILayout.Width(ColW_Transit)", StringComparison.Ordinal);
            int interact = header.IndexOf("DrawInteractHeaderCell()", StringComparison.Ordinal);
            Assert.True(num > 0 && route > num && deliver > route && transit > deliver && interact > transit,
                "LogisticsWindowUI.DrawCandidateColumnHeader: columns must read # | Route | Would deliver | Transit | Interact.");
            Assert.Contains("DrawInteractHeaderCell()", MethodBody(prepared, "DrawRouteSortableHeader", file));
            Assert.Contains("GUILayout.Width(interactColumnWidth)", MethodBody(prepared, "DrawInteractHeaderCell", file));

            string row = MethodBody(prepared, "DrawCandidateRow", file);
            Assert.Contains("routeNameStyle", row);
            Assert.Contains("routeFromToStyle", row);
            Assert.Contains("GUILayout.Width(ColW_WouldDeliver)", row);
            Assert.True(
                row.IndexOf("GUILayout.Width(ColW_WouldDeliver)", StringComparison.Ordinal)
                < row.IndexOf("GUILayout.Width(ColW_Transit)", StringComparison.Ordinal)
                && row.IndexOf("GUILayout.Width(ColW_Transit)", StringComparison.Ordinal)
                < row.IndexOf("DrawCandidateInteractCell(", StringComparison.Ordinal),
                "LogisticsWindowUI.DrawCandidateRow: cells must follow the header's order.");
            // The row reads its cached display (from/to, cargo); nothing resolves a vessel here.
            Assert.DoesNotContain("TryResolveEndpoint", row);

            string cell = MethodBody(prepared, "DrawCandidateInteractCell", file);
            // Both draw through the rewatch edit lock's Button wrapper (greyed in a rewatch).
            Assert.Equal(2, Regex.Matches(cell, @"\b(GUILayout|RewatchEditLock)\.Button\(").Count);
            Assert.Equal(2, Regex.Matches(cell, @"GUILayout\.Width\(single\)").Count);
            Assert.Contains("float single = InteractSingleWidth", cell);
            Assert.Contains("GUILayout.BeginVertical(GUILayout.Width(interactColumnWidth))", cell);
            Assert.DoesNotMatch(@"\bif\s*\((?!GUILayout\.Button|RewatchEditLock\.Button)", cell);
            int create = cell.IndexOf("CreateRouteButtonLabel", StringComparison.Ordinal);
            int dismiss = cell.IndexOf("DismissButtonLabel", StringComparison.Ordinal);
            Assert.True(create > 0 && dismiss > create,
                "LogisticsWindowUI.DrawCandidateInteractCell: line 1 Create route, line 2 Dismiss.");
            Assert.Contains("pendingCreate = candidate", cell);
            Assert.Contains("pendingDismissTreeId = candidate.Tree?.Id", cell);
        }

        /// <summary>
        /// The candidate list, the near-miss list and its groups are rebuilt only on a
        /// Layout pass, so a refresh can never land between a frame's Layout and Repaint
        /// and change the control count; every near-miss draw reads the cached groups,
        /// and each grouped mission row dismisses exactly its own tree.
        /// </summary>
        [Fact]
        public void LogisticsCandidateAndNearMissCachesRefreshOnLayoutOnly()
        {
            string file = Path.Combine("UI", "LogisticsWindowUI.cs");
            string prepared = ReadPreparedSource(file);
            string refresh = MethodBody(prepared, "GetCandidates", file);
            Assert.Contains("Event.current.type == EventType.Layout", refresh);
            Assert.Matches(@"if\s*\(\s*layoutPass\s*&&", refresh);
            Assert.Matches(@"DeriveCandidatesAndNearMisses\(\s*out cachedCandidates, out cachedNearMisses, trimOffers\.Offer\)", refresh);
            Assert.Contains("cachedNearMissGroups = BuildNearMissGroups(", refresh);
            Assert.Contains("RebuildCandidateDisplayCache(", refresh);
            // The one derivation call of the window: a second would analyse every mission twice.
            Assert.DoesNotContain("DeriveNearMisses(", prepared);
            string sub = MethodBody(prepared, "DrawNearMissSubsection", file);
            Assert.Contains("cachedNearMissGroups", sub);
            Assert.DoesNotContain("DescribeNearMiss", sub);
            string group = MethodBody(prepared, "DrawNearMissGroup", file);
            Assert.Contains("pendingDismissTreeId = m.TreeId", group);
            Assert.DoesNotContain("for (int", group.Substring(0, group.IndexOf("if (!expanded)", StringComparison.Ordinal)));
            Assert.Contains("NearMissGroupRowKey(groups[i])", MethodBody(prepared, "EnumerateRowKeysForTesting", file));
        }

        /// <summary>
        /// On a screen narrower than the Missions window's natural width (1355 px), its two
        /// tabs scroll horizontally, and the pinned column header must scroll WITH the body
        /// or every column is misaligned by the scroll offset. The shared
        /// <c>WideWindowScroll</c> wrapper does that by holding the header AND the body
        /// scroll view inside one horizontal scroll view, so both tabs must open it before
        /// the header, draw the body scroll view inside it, and close it after the body.
        /// Logistics already keeps its headers inside its one scroll view, so it takes the
        /// content floor INSIDE that scroll view instead.
        /// </summary>
        [Fact]
        public void WideWindowScrollWrapsTheHeaderAndTheBodyTogether()
        {
            foreach (var site in new[]
                     {
                         Tuple.Create(Path.Combine("UI", RecordingsTableUISourceFiles.Window),
                             "DrawRecordingsWindow", "DrawRecordingsTableHeader("),
                         Tuple.Create(Path.Combine("UI", "MissionsWindowUI.cs"),
                             "DrawMissionsTabContent", "DrawColumnHeader("),
                     })
            {
                string body = MethodBody(ReadPreparedSource(site.Item1), site.Item2, site.Item1);
                string where = site.Item1 + " / " + site.Item2;
                int begin = body.IndexOf("BeginPinnedHeaderArea(", StringComparison.Ordinal);
                int head = body.IndexOf(site.Item3, StringComparison.Ordinal);
                int scroll = body.IndexOf("BeginScrollView(", head < 0 ? 0 : head, StringComparison.Ordinal);
                int endScroll = body.IndexOf("GUILayout.EndScrollView()", scroll < 0 ? 0 : scroll,
                    StringComparison.Ordinal);
                int end = body.IndexOf("EndPinnedHeaderArea()", StringComparison.Ordinal);
                Assert.True(begin >= 0, where + ": does not open the horizontal-scroll wrapper.");
                Assert.True(head > begin, where + ": the header is not inside the wrapper.");
                Assert.True(scroll > head, where + ": the body scroll view does not follow the header.");
                Assert.True(endScroll > scroll && end > endScroll,
                    where + ": the wrapper does not close after the body scroll view.");
            }

            string logistics = Path.Combine("UI", "LogisticsWindowUI.cs");
            string draw = MethodBody(ReadPreparedSource(logistics), "DrawWindow", logistics);
            int lScroll = draw.IndexOf("GUILayout.BeginScrollView(", StringComparison.Ordinal);
            int floor = draw.IndexOf("BeginContentFloor(", StringComparison.Ordinal);
            int section = draw.IndexOf("DrawRouteSectionBubble(", StringComparison.Ordinal);
            int endFloor = draw.IndexOf("EndContentFloor()", StringComparison.Ordinal);
            int lEnd = draw.IndexOf("GUILayout.EndScrollView()", StringComparison.Ordinal);
            Assert.True(lScroll >= 0 && floor > lScroll && section > floor
                        && endFloor > section && lEnd > endFloor,
                "LogisticsWindowUI.DrawWindow: the content floor must open inside the scroll "
                + "view before the first section and close before the scroll view does.");
        }

        /// <summary>
        /// The Recordings tab draws FOUR kinds of row under one header - the recording leaf
        /// (<c>DrawRecordingRow</c>), the folder (<c>DrawGroupHeaderRow</c>), the chain / grouped
        /// block (<c>DrawRecordingBlockHeaderRow</c>) and the STASH virtual group
        /// (<c>DrawVirtualUnfinishedFlightsHeaderRow</c>) - and one column is CONDITIONAL: the
        /// Watch column draws only while <c>parentUI.InFlightMode</c>. Every row kind must
        /// draw the header's exact column sequence - name column included - with the Watch
        /// column behind the SAME guard, or in flight every column right of the gap shifts.
        /// (Until 2026-09-26 an Info toggle guarded a second band the same way; it is gone,
        /// and a stray <c>showExpandedStats</c> guard would now read as an untagged column
        /// only if the field came back.)
        /// The row is the span from its <c>BeginHorizontal(parentUI.GetTableRowStyle())</c>
        /// to the matching <c>EndHorizontal</c>; columns a row draws through a helper count
        /// where the helper is called (<see cref="RecordingsCallWidths"/>).
        /// </summary>
        [Fact]
        public void RecordingsTabEveryRowKindDrawsTheHeaderColumnSequence()
        {
            // RecordingsTableUI is a partial class: each method is read from the file that
            // holds it.
            string file = Path.Combine("UI", RecordingsTableUISourceFiles.TableRows);
            string prepared = ReadPreparedSource(file);

            string header = RowSpan(MethodBody(prepared, "DrawRecordingsTableHeader", file),
                "GUILayout.BeginHorizontal(parentUI.GetTableHeaderRowStyle())", file);
            List<string> expected = TaggedColumnSequence(header);

            // Non-vacuous: the sequence carries the name column and both guarded groups.
            Assert.Contains(NameColumnToken, expected);
            Assert.Contains("ColW_Phase", expected);
            Assert.Contains("ColW_Site", expected);
            Assert.Contains("flight:ColW_Watch", expected);
            Assert.DoesNotContain(expected, t => t.Contains("MaxAlt") || t.Contains("MaxSpd"));
            Assert.Contains("ColW_Rewind", expected);
            // 14 since the Group column went with the manual folders (2026-12-09).
            Assert.DoesNotContain("ColW_Group", expected);
            Assert.True(expected.Count >= 14,
                "header column sequence is implausibly short: " + string.Join(", ", expected));

            foreach (var site in new[]
                     {
                         Tuple.Create("DrawRecordingRow", RecordingsTableUISourceFiles.TableRows),
                         Tuple.Create("DrawGroupHeaderRow", RecordingsTableUISourceFiles.GroupTree),
                         Tuple.Create("DrawRecordingBlockHeaderRow", RecordingsTableUISourceFiles.TableRows),
                         Tuple.Create("DrawVirtualUnfinishedFlightsHeaderRow",
                             RecordingsTableUISourceFiles.UnfinishedFlights),
                     })
            {
                string method = site.Item1;
                file = Path.Combine("UI", site.Item2);
                prepared = ReadPreparedSource(file);
                // From the method's signature rather than MethodBody: DrawGroupHeaderRow's Watch
                // log lines nest quotes inside interpolation holes, which the literal masker
                // does not model, so its brace walk ends that body early. The row span only
                // counts Begin/EndHorizontal calls, which no literal carries.
                string row = RowSpan(TextFromMethod(prepared, method, file),
                    "GUILayout.BeginHorizontal(parentUI.GetTableRowStyle())", file + " / " + method);
                List<string> actual = TaggedColumnSequence(row);
                Assert.True(expected.SequenceEqual(actual),
                    "RecordingsTableUI." + method + " draws a different column sequence than the header."
                    + " header=[" + string.Join(", ", expected) + "] row=["
                    + string.Join(", ", actual) + "]");
            }
        }

        private const string NameColumnToken = "<name>";

        // What marks the expanding name column: the header's sortable Name cell (its
        // expand flag is the `true` after the zero width), the leaf's name helper, and a
        // folder / block / STASH row's own ExpandWidth label.
        private static readonly Regex NameColumnMarker = new Regex(
            @"DrawSortableHeader\([^;]*?SortColumn\.Name\s*,\s*0\s*,\s*true"
            + @"|DrawRecordingNameCell\("
            + @"|KeptGUILayout\.Fill\b"
            + @"|GUILayout\.ExpandWidth\(\s*true\s*\)",
            RegexOptions.Compiled);

        /// <summary>
        /// The column sequence of one row span: width constants, helper-drawn columns and the
        /// name column in source order, each tagged <c>flight:</c> when it sits under an
        /// <c>if (parentUI.InFlightMode)</c> guard,
        /// with runs of one column collapsed (a cell drawn by one of several exclusive
        /// branches names its width once per branch).
        /// </summary>
        private static List<string> TaggedColumnSequence(string span)
        {
            var guards = new List<Tuple<int, int, string>>();
            AddGuardSpans(span, "if (parentUI.InFlightMode)", "flight:", guards);

            var hits = WidthConstant.Matches(span).Cast<Match>()
                .Select(m => Tuple.Create(m.Index, m.Value)).ToList();
            foreach (Match m in NameColumnMarker.Matches(span))
                hits.Add(Tuple.Create(m.Index, NameColumnToken));
            foreach (var kv in RecordingsCallWidths)
            {
                int at = 0;
                while ((at = span.IndexOf(kv.Key, at, StringComparison.Ordinal)) >= 0)
                {
                    hits.Add(Tuple.Create(at, kv.Value));
                    at += kv.Key.Length;
                }
            }

            var collapsed = new List<string>();
            foreach (var hit in hits.OrderBy(h => h.Item1))
            {
                string tag = "";
                foreach (var g in guards)
                    if (hit.Item1 > g.Item1 && hit.Item1 < g.Item2) tag = g.Item3;
                string token = tag + hit.Item2;
                if (collapsed.Count == 0 || collapsed[collapsed.Count - 1] != token)
                    collapsed.Add(token);
            }
            return collapsed;
        }

        /// <summary>Every <paramref name="guard"/> in the span, as the range its body covers:
        /// a braced block, or the single statement up to its semicolon.</summary>
        private static void AddGuardSpans(string span, string guard, string tag,
            List<Tuple<int, int, string>> into)
        {
            int at = 0;
            while ((at = span.IndexOf(guard, at, StringComparison.Ordinal)) >= 0)
            {
                int bodyStart = at + guard.Length;
                while (bodyStart < span.Length && char.IsWhiteSpace(span[bodyStart])) bodyStart++;
                int bodyEnd;
                if (bodyStart < span.Length && span[bodyStart] == '{')
                {
                    // The closing brace is the first later line that is a lone "}" at the
                    // guard's own indent. By LINE rather than by brace count: the literal
                    // masker does not model quotes nested in interpolation holes (the folder
                    // row's Watch log lines have them), so a brace walk can end early.
                    int lineStart = span.LastIndexOf('\n', at) + 1;
                    int indent = 0;
                    while (lineStart + indent < at && span[lineStart + indent] == ' ') indent++;
                    var closer = new Regex(@"\n {" + indent + @"}\}[ \t]*\r?(\n|$)");
                    Match close = closer.Match(span, bodyStart + 1);
                    bodyEnd = close.Success ? close.Index + 1 + indent : span.Length;
                }
                else
                {
                    bodyEnd = span.IndexOf(';', bodyStart);
                    if (bodyEnd < 0) bodyEnd = span.Length;
                }
                into.Add(Tuple.Create(at, bodyEnd, tag));
                at = bodyEnd;
            }
        }

        /// <summary>The prepared text from a method's signature to the end of the file.</summary>
        private static string TextFromMethod(string prepared, string method, string file)
        {
            var sig = new Regex(@"\b" + Regex.Escape(method) + @"\s*\([^;{}]*\)\s*\{",
                RegexOptions.Singleline);
            Match m = sig.Match(prepared);
            Assert.True(m.Success, file + ": method " + method + " not found, this gate is vacuous.");
            return prepared.Substring(m.Index);
        }

        /// <summary>The text of one table row: from <paramref name="opener"/> to the
        /// <c>EndHorizontal</c> that closes it (nested horizontal groups balanced).</summary>
        private static string RowSpan(string body, string opener, string file)
        {
            int start = body.IndexOf(opener, StringComparison.Ordinal);
            Assert.True(start >= 0, file + ": row opener " + opener + " not found, this gate is vacuous.");
            var marks = new Regex(@"GUILayout\.(Begin|End)Horizontal\(");
            int depth = 0;
            foreach (Match m in marks.Matches(body, start))
            {
                depth += m.Groups[1].Value == "Begin" ? 1 : -1;
                if (depth == 0)
                    return body.Substring(start, m.Index - start);
            }
            throw new InvalidOperationException(file + ": unbalanced horizontal groups after " + opener);
        }

        // ───────────────────────────── helpers ─────────────────────────────

        /// <summary>
        /// The ordered fixed-column layout a method declares. Runs of the SAME constant
        /// collapse to one entry: a cell drawn in either of two mutually exclusive
        /// branches (Real Spawn Control's State column, tinted or not) spells its width
        /// twice for one column. The cost is that two genuinely adjacent columns sharing
        /// one width constant read as a single column here - which still catches a width
        /// changing on one side, just not a duplicated column.
        /// </summary>
        private static List<string> OrderedWidthConstants(string span,
            Dictionary<string, string> callWidths = null)
        {
            // Width constants and (for a table that has them) column-helper calls, merged
            // in source order.
            var hits = WidthConstant.Matches(span).Cast<Match>()
                .Select(m => Tuple.Create(m.Index, m.Value)).ToList();
            if (callWidths != null)
            {
                foreach (var kv in callWidths)
                {
                    int at = 0;
                    while ((at = span.IndexOf(kv.Key, at, StringComparison.Ordinal)) >= 0)
                    {
                        hits.Add(Tuple.Create(at, kv.Value));
                        at += kv.Key.Length;
                    }
                }
            }
            var all = hits.OrderBy(h => h.Item1).Select(h => h.Item2);
            var collapsed = new List<string>();
            foreach (string w in all)
            {
                if (collapsed.Count == 0 || !string.Equals(collapsed[collapsed.Count - 1], w,
                        StringComparison.Ordinal))
                {
                    collapsed.Add(w);
                }
            }
            return collapsed;
        }

        /// <summary>
        /// Body of the first method whose signature line names <paramref name="method"/>,
        /// from its opening brace to the matching close. Brace-balanced, which is safe
        /// because the text has already had comments blanked and literals masked.
        /// </summary>
        private static string MethodBody(string prepared, string method, string file)
        {
            var sig = new Regex(@"\b" + Regex.Escape(method) + @"\s*\([^;{}]*\)\s*\{",
                RegexOptions.Compiled | RegexOptions.Singleline);
            Match m = sig.Match(prepared);
            Assert.True(m.Success,
                file + ": method " + method + " not found, this gate is vacuous.");

            int open = prepared.IndexOf('{', m.Index);
            int depth = 0;
            for (int i = open; i < prepared.Length; i++)
            {
                if (prepared[i] == '{') depth++;
                else if (prepared[i] == '}')
                {
                    depth--;
                    if (depth == 0) return prepared.Substring(open, i - open + 1);
                }
            }
            throw new InvalidOperationException(
                file + ": unbalanced braces walking " + method);
        }

        /// <summary>The argument text of the call whose opening parenthesis is at
        /// <paramref name="openParen"/>, parentheses balanced (literals are masked).</summary>
        private static string BalancedArgs(string prepared, int openParen)
        {
            int depth = 0;
            for (int i = openParen; i < prepared.Length; i++)
            {
                if (prepared[i] == '(') depth++;
                else if (prepared[i] == ')')
                {
                    depth--;
                    if (depth == 0) return prepared.Substring(openParen + 1, i - openParen - 1);
                }
            }
            throw new InvalidOperationException("unbalanced parentheses at " + openParen);
        }

        /// <summary>Text of the <c>&lt;field&gt; = ...;</c> assignment for one shared
        /// style, so a cell can assert what that style is built out of.</summary>
        private static string AssignmentBlock(string prepared, string field)
        {
            int at = prepared.IndexOf(field + " = ", StringComparison.Ordinal);
            Assert.True(at > 0, "ParsekUI: no assignment for " + field);
            int end = prepared.IndexOf("};", at, StringComparison.Ordinal);
            Assert.True(end > at, "ParsekUI: unterminated assignment for " + field);
            return prepared.Substring(at, end - at);
        }

        private static string ReadPreparedSource(string relativePath)
        {
            string path = Path.Combine(ResolveRepoRoot(), "Source", "Parsek", relativePath);
            Assert.True(File.Exists(path),
                "source file moved, this gate is vacuous: " + path);
            // MissionsWindowUI and LogisticsWindowUI are partial classes: a read of the main
            // file reads every file of the class (MissionsWindowUISourceFiles /
            // LogisticsWindowUISourceFiles), so a method that moved to an area file is found.
            string name = Path.GetFileName(path);
            if (name == MissionsWindowUISourceFiles.MainFileName)
                return SourceScanText.StripCommentsAndMaskLiterals(
                    MissionsWindowUISourceFiles.ReadAll(Path.GetDirectoryName(path)));
            if (name == LogisticsWindowUISourceFiles.MainFileName)
                return SourceScanText.StripCommentsAndMaskLiterals(
                    LogisticsWindowUISourceFiles.ReadAll(Path.GetDirectoryName(path)));
            return SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(path));
        }

        /// <summary>The whole RecordingsTableUI partial class, prepared: the main file and its
        /// <c>RecordingsTableUI.&lt;Area&gt;.cs</c> files (<see cref="RecordingsTableUISourceFiles"/>).</summary>
        private static string ReadPreparedRecordingsTableClass()
        {
            string uiDir = Path.Combine(ResolveRepoRoot(), "Source", "Parsek", "UI");
            return SourceScanText.StripCommentsAndMaskLiterals(RecordingsTableUISourceFiles.ReadAll(uiDir));
        }

        private static string ResolveRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts"))
                    && Directory.Exists(Path.Combine(dir, "Source")))
                {
                    return dir;
                }
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException(
                "Could not locate repo root from " + AppContext.BaseDirectory);
        }
    }
}
