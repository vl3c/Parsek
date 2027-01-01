using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="VisibleRowWindow"/> over a model of IMGUI's vertical group (decompiled
    /// <c>UnityEngine.GUILayoutGroup.SetVertical</c>, KSP 1.12.5): between two rows stands the
    /// larger of the upper one's bottom margin and the lower one's top margin, the first row's
    /// top margin is dropped, and a <c>GUILayout.Space</c> takes its height and no part in
    /// margins.
    /// </summary>
    public class VisibleRowWindowTests
    {
        private sealed class FakeRow
        {
            internal VisibleRowKey Key;
            internal float Height;
            internal int Margin;
        }

        private sealed class FakeList
        {
            internal readonly List<FakeRow> Rows = new List<FakeRow>();
            internal readonly VisibleRowWindow Window = new VisibleRowWindow();
            internal VisibleRowPass Pass = new VisibleRowPass { ViewportHeight = 400f, ViewportWidth = 900f };
            internal readonly HashSet<VisibleRowKey> MustDraw = new HashSet<VisibleRowKey>();
            internal Dictionary<int, float> Tops = new Dictionary<int, float>();
            internal float ContentHeight;
            // What the list draws above its first row: its box's padding, a header.
            internal float Above;
            internal int FirstInView = -1;

            internal void Layout()
            {
                Window.BeginPass(true, Pass);
                var draws = new List<bool>();
                var spaces = new List<float>();
                for (int i = 0; i < Rows.Count; i++)
                {
                    draws.Add(Window.Row(Rows[i].Key, MustDraw.Contains(Rows[i].Key), out bool has, out float s));
                    spaces.Add(has ? s : -1f);
                }
                bool tail = Window.EndPass(out float tailSpace);

                Tops = new Dictionary<int, float>();
                float y = Above;
                int margin = 0;
                bool first = true;
                for (int i = 0; i < Rows.Count; i++)
                {
                    if (spaces[i] >= 0f) y += spaces[i];
                    if (!draws[i]) continue;
                    y += first ? 0 : Math.Max(margin, Rows[i].Margin);
                    first = false;
                    margin = Rows[i].Margin;
                    Tops[i] = y;
                    y += Rows[i].Height;
                }
                ContentHeight = y + (tail ? tailSpace : 0f);
            }

            /// <summary>A pass that repeats the Layout; measures when it is the Repaint.</summary>
            internal List<int> Repeat(bool repaint)
            {
                var drawn = new List<int>();
                FirstInView = -1;
                Window.BeginPass(false, default);
                for (int i = 0; i < Rows.Count; i++)
                {
                    bool draw = Window.Row(Rows[i].Key, false, out _, out _);
                    if (Window.AtFirstRowInView) FirstInView = i;
                    if (!draw) continue;
                    drawn.Add(i);
                    if (repaint && Tops.TryGetValue(i, out float top))
                        Window.Measured(top, Rows[i].Height);
                }
                Window.EndPass(out _);
                return drawn;
            }

            internal List<int> Frame()
            {
                Layout();
                return Repeat(repaint: true);
            }

            /// <summary>Frames until every row's height is known: each takes two measurements that agree,
            /// for at least ReadPerPass rows a frame.</summary>
            internal void Settle()
            {
                for (int i = 0; i < 2 * Rows.Count / VisibleRowWindow.ReadPerPass + 8; i++) Frame();
            }

            /// <summary>What a player sees: the rows that reach into the view, each at its place there.</summary>
            internal List<KeyValuePair<int, float>> Seen(IEnumerable<int> drawn)
                => drawn.Where(i => Tops[i] + Rows[i].Height > Pass.ScrollY && Tops[i] < Pass.ScrollY + Pass.ViewportHeight)
                    .Select(i => new KeyValuePair<int, float>(i, Tops[i] - Pass.ScrollY)).ToList();

            internal float FullTop(int index)
            {
                float y = 0f;
                for (int i = 1; i <= index; i++)
                    y += Rows[i - 1].Height + Math.Max(Rows[i - 1].Margin, Rows[i].Margin);
                return y;
            }
        }

        // Missions as the tab draws them: a bar with no margin, then rows that have a margin of 4
        // when they hold a button and none otherwise, some wrapped to more lines; every fifth
        // mission is folded to its bar.
        private static FakeList Career(int missions = 56, int rowsEach = 11)
        {
            var list = new FakeList();
            var rng = new Random(7);
            for (int m = 0; m < missions; m++)
            {
                list.Rows.Add(new FakeRow { Key = new VisibleRowKey("m" + m, null, 0), Height = 52f + 15f * rng.Next(2), Margin = 0 });
                if (m % 5 == 4) continue;
                for (int r = 0; r < rowsEach; r++)
                    list.Rows.Add(new FakeRow { Key = new VisibleRowKey("m" + m, "v" + r, 1), Height = 22f + 15f * rng.Next(3), Margin = 4 * rng.Next(2) });
            }
            return list;
        }

        // catches: a list that draws all its rows on one frame when it opens, which stops the game for as
        // long as all of them take, and one whose view has a hole meanwhile.
        [Fact]
        public void AnOpeningListDrawsItsViewAndAFewRowsMore_UntilEveryHeightIsKnown()
        {
            FakeList list = Career();
            list.Pass.ViewportHeight = 700f;   // the window's: no Repaint has measured the list area yet
            int mostInView = (int)Math.Ceiling((700f + VisibleRowWindow.Overscan) / VisibleRowWindow.LowestHeight) + 1;
            Assert.InRange(list.Frame().Count, 20, mostInView + VisibleRowWindow.ReadPerPass);
            Assert.False(list.Window.DrewEveryRow);
            list.Pass.ViewportHeight = 400f;
            var measured = new HashSet<int>();
            int frames = 0, last = 0;
            for (; frames < 2 * list.Rows.Count / VisibleRowWindow.ReadPerPass + 8; frames++)
            {
                List<int> drawn = list.Frame();
                AssertViewIsWhole(list, drawn);
                Assert.True(drawn.Count <= 27 + VisibleRowWindow.ReadPerPass, "drew " + drawn.Count);
                if (drawn.Except(measured).Any()) last = frames;
                measured.UnionWith(drawn);
            }
            Assert.True(list.Rows.Count > 500);
            Assert.Equal(list.Rows.Count, measured.Count);
            Assert.True(last > 30, "read in " + last);
            Assert.True(list.Window.DrawnRows < 25);
            Assert.Equal(list.Rows.Count, list.Window.TotalRows);
            float known = list.ContentHeight;
            list.Pass.DrawAll = true;
            list.Layout();
            Assert.Equal(list.ContentHeight, known, 0.01f);
        }

        // No row's height above the view is guessed, so nothing on the screen moves.
        [Fact]
        public void RowsNeverMoveInTheView_WhileOthersAreRead()
        {
            FakeList list = Career();
            list.Frame();
            foreach (float scroll in new[] { 0f, 90f, 260f, 700f, 5000f, 5100f, 12000f, 300f })
            {
                list.Pass.ScrollY = scroll;
                list.Frame();
                List<int> drawn = list.Frame();
                AssertViewIsWhole(list, drawn);
                foreach (int i in drawn.Where(i => list.Tops[i] < scroll + 400f))
                    Assert.Equal(list.FullTop(i), list.Tops[i], 0.01f);
            }
        }

        // catches: a hole in the view of a list that grew and was scrolled past its old end in one go.
        [Fact]
        public void AListThatGrewAndIsScrolledPastItsOldEnd_ShowsItsRows()
        {
            FakeList list = Career();
            List<FakeRow> all = list.Rows.ToList();
            list.Rows.RemoveRange(20, all.Count - 20);
            list.Settle();
            list.Rows.AddRange(all.Skip(20));
            list.Pass.ScrollY = 9000f;
            AssertViewIsWhole(list, list.Frame());
        }

        [Fact]
        public void WhileAFieldIsOpenOrAButtonHeld_NoRowIsReadBelowTheView()
        {
            foreach (int why in new[] { 0, 1, 2 })
            {
                FakeList list = Career();
                list.Frame();
                List<int> before = list.Frame();
                list.Pass.Hold = why == 0;
                list.Pass.KeepDrawn = why == 1;
                list.Pass.PressHeld = why == 2;
                for (int i = 0; i < 4; i++)
                    Assert.Equal(before, list.Frame());
                list.Pass.Hold = list.Pass.KeepDrawn = list.Pass.PressHeld = false;
                list.Settle();
                Assert.True(list.Window.DrawnRows < 25);
            }
        }

        // catches: a scroll bar dragged through a list that is held as it was when the button went down.
        [Fact]
        public void AHeldScrollBar_StillShowsTheRowsItComesTo()
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.PressHeld = true;
            list.Frame();
            for (float scroll = 0f; scroll < 9000f; scroll += 371f)
            {
                list.Pass.ScrollY = scroll;
                List<int> drawn = list.Frame();
                AssertViewIsWhole(list, drawn);
                Assert.True(drawn.Count < 25, "drew " + drawn.Count);
                Assert.Equal(drawn, list.Frame());
            }
        }

        // catches: a click on a button below the list that is lost, because the list draws other
        // rows, and so other control numbers, between the press and the release.
        [Fact]
        public void APressAtAnyMoment_KeepsTheRowsUntilItIsLetGo()
        {
            for (int at = 0; at < 80; at++)
            {
                FakeList list = Career();
                List<int> before = null;
                for (int i = 0; i <= at; i++) before = list.Frame();
                list.Pass.PressHeld = true;
                for (int i = 0; i < 5; i++)
                    Assert.Equal(before, list.Frame());
            }
        }

        // catches: a Timeline that goes partly blank while its From slider is dragged.
        [Theory]
        [InlineData(5)]
        [InlineData(40)]
        [InlineData(150)]
        public void RowsFilteredOutByAHeldSlider_LeaveNoHole(int gone)
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.PressHeld = true;
            list.Frame();
            List<FakeRow> all = list.Rows.ToList();
            list.Rows.RemoveRange(0, gone);
            for (int i = 0; i < 3; i++)
                AssertViewIsWhole(list, list.Frame());
            list.Rows.Clear();
            list.Rows.AddRange(all);
            AssertViewIsWhole(list, list.Frame());
        }

        // catches: a slider dragged out and back that ends with nearly every row drawn until it is let go.
        [Theory]
        [InlineData(0f, false)]
        [InlineData(1000f, false)]
        [InlineData(0f, true)]
        [InlineData(1000f, true)]
        public void AHeldSliderMovedOutAndBack_GathersNoRows(float scroll, bool inTheMiddle)
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.ScrollY = scroll;
            list.Settle();
            list.Pass.PressHeld = true;
            List<FakeRow> all = list.Rows.ToList();
            int most = 0;
            for (int gone = 0; gone <= 2 * 120; gone += 4)
            {
                list.Rows.Clear();
                list.Rows.AddRange(all);
                list.Rows.RemoveRange(inTheMiddle ? 1 : 0, gone <= 120 ? gone : 240 - gone);
                AssertViewIsWhole(list, list.Frame());
                most = Math.Max(most, list.Window.DrawnRows);
            }
            Assert.InRange(most, 1, 80);
        }

        // catches: a gap between two rows that were never drawn next to each other, which is then
        // guessed: the list's length stays wrong and rows jump by it when it is scrolled.
        [Fact]
        public void EveryGapIsLearned_WhateverTheHeightOfTheListArea()
        {
            for (float window = 500f; window < 900f; window += 9f)
            {
                FakeList list = Career(missions: 12);
                list.Pass.ViewportHeight = window;
                list.Frame();
                list.Pass.ViewportHeight = window - 110f;
                list.Settle();
                list.Layout();
                int last = list.Rows.Count - 1;
                Assert.Equal(list.FullTop(last) + list.Rows[last].Height, list.ContentHeight, 0.01f);
            }
        }

        [Fact]
        public void AListAreaOfNoKnownHeight_DrawsEveryRow()
        {
            FakeList list = Career();
            list.Pass.ViewportHeight = 0f;
            Assert.Equal(list.Rows.Count, list.Frame().Count);
        }

        // The rows reach from the top of the view to its bottom with no gap wider than a margin.
        private static void AssertViewIsWhole(FakeList list, List<int> drawn)
        {
            float reached = list.Pass.ScrollY + (list.Pass.ScrollY > 0f ? 0f : 4f);
            foreach (KeyValuePair<int, float> row in list.Seen(drawn))
            {
                float top = row.Value + list.Pass.ScrollY;
                Assert.True(top <= reached + 4.01f, "a hole above row " + row.Key + " from " + reached + " to " + top);
                reached = top + list.Rows[row.Key].Height;
            }
            Assert.True(reached >= Math.Min(list.Pass.ScrollY + list.Pass.ViewportHeight, list.FullTop(list.Rows.Count - 1)) - 4.01f,
                "the view ends at " + reached + " of " + (list.Pass.ScrollY + list.Pass.ViewportHeight));
        }

        [Fact]
        public void WhereverItIsScrolled_EveryRowInViewIsDrawn_AtItsOwnPlace()
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.DrawAll = true;
            list.Layout();
            float full = list.ContentHeight;
            list.Pass.DrawAll = false;

            for (float scroll = 0f; scroll <= full - 400f; scroll += 137f)
            {
                list.Pass.ScrollY = scroll;
                List<int> drawn = list.Frame();
                // The first time a row stands right under the space its own margin may still be
                // taken 4 px too large; the frame after has it exact.
                foreach (int i in drawn)
                    Assert.InRange(list.Tops[i] - list.FullTop(i), -4.01f, 0.01f);
                drawn = list.Frame();
                Assert.InRange(list.ContentHeight, full - 4f, full + 0.01f);
                foreach (int i in drawn)
                    Assert.Equal(list.FullTop(i), list.Tops[i], 0.01f);
                for (int i = 0; i < list.Rows.Count; i++)
                {
                    float top = list.FullTop(i);
                    if (top + list.Rows[i].Height > scroll && top < scroll + 400f)
                        Assert.Contains(i, drawn);
                }
                Assert.True(drawn.Count < 30, "drew " + drawn.Count + " rows at " + scroll);
            }
        }

        // A row with a button (margin 4) between rows without one, right under the space.
        [Fact]
        public void ALoneRowWithAButton_StandsAtItsPlace_FromTheFirstFrameUnderTheSpace()
        {
            var list = new FakeList();
            for (int i = 0; i < 200; i++)
                list.Rows.Add(new FakeRow { Key = new VisibleRowKey("m", "r" + i, i % 7 == 3 ? 4 : 1), Height = 22f, Margin = i % 7 == 3 ? 4 : 0 });
            list.Settle();
            for (float scroll = 0f; scroll < 3000f; scroll += 11f)
            {
                list.Pass.ScrollY = scroll;
                foreach (int i in list.Frame())
                    Assert.Equal(list.FullTop(i), list.Tops[i], 0.01f);
            }
        }

        [Fact]
        public void EveryPassAfterALayoutRepeatsItsRows()
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.ScrollY = 5000f;
            list.Layout();
            List<int> input = list.Repeat(repaint: false);
            Assert.Equal(input, list.Repeat(repaint: true));
            Assert.Equal(input.OrderBy(i => i), list.Tops.Keys.OrderBy(i => i));
        }

        [Fact]
        public void AScrollPositionPastTheEnd_ShowsTheLastRows()
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.ScrollY = 1e6f;
            Assert.Contains(list.Rows.Count - 1, list.Frame());
        }

        [Fact]
        public void ANewRowIsDrawnUntilItsHeightIsKnown()
        {
            FakeList list = Career();
            list.Settle();
            int at = list.Rows.Count - 3;
            list.Rows.Insert(at, new FakeRow { Key = new VisibleRowKey("new", "x", 1), Height = 22f, Margin = 4 });
            list.Frame();                    // the row above it is drawn from the next frame on
            Assert.Contains(at, list.Frame());
            list.Rows[at].Height = 37f;      // the wrapped height, once its cell knows its width
            Assert.Contains(at, list.Frame());
            Assert.Contains(at, list.Frame());
            Assert.DoesNotContain(at, list.Frame());
            list.Pass.ScrollY = 1e6f;
            list.Frame();
            Assert.Equal(list.FullTop(at), list.Tops[at], 0.01f);
        }

        [Fact]
        public void WhileAButtonIsHeld_TheDrawnRowsStayTheSame()
        {
            FakeList list = Career();
            list.Settle();
            List<int> before = list.Frame();
            list.Pass.Hold = true;
            list.Pass.ScrollY = 3000f;
            Assert.Equal(before, list.Frame());
            list.Pass.Hold = false;
            Assert.NotEqual(before, list.Frame());
        }

        [Fact]
        public void WhileAFieldIsOpen_NoDrawnRowIsDropped_AndOnlyNewOnesAboveItMoveIt()
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.ScrollY = 6000f;
            List<int> before = list.Frame();
            int edited = before[before.Count / 2];
            list.MustDraw.Add(list.Rows[edited].Key);
            list.Pass.KeepDrawn = true;

            Assert.False(MovedBefore(list, edited, out bool below));
            Assert.False(below);

            list.Pass.ScrollY = 2000f;       // new rows above the field
            Assert.True(MovedBefore(list, edited, out below));
            Assert.False(below);
            Assert.Empty(before.Except(list.Frame()));
            Assert.False(MovedBefore(list, edited, out _));

            list.Pass.ScrollY = 9000f;       // new rows below it
            Assert.False(MovedBefore(list, edited, out below));
            Assert.False(below);
            Assert.True(list.Window.DrawnRows > before.Count);
        }

        // One Layout: whether the row that must be drawn was told that it moves before its turn,
        // and whether any row after it still was.
        private static bool MovedBefore(FakeList list, int edited, out bool after)
        {
            bool before = false;
            after = false;
            list.Window.BeginPass(true, list.Pass);
            for (int i = 0; i < list.Rows.Count; i++)
            {
                list.Window.Row(list.Rows[i].Key, i == edited, out _, out _);
                if (i < edited) before |= list.Window.MustDrawRowMoves;
                else after |= list.Window.MustDrawRowMoves;
            }
            list.Window.EndPass(out _);
            return before;
        }

        [Fact]
        public void ARowThatMustDrawIsDrawnOutOfView_AtItsPlace()
        {
            FakeList list = Career();
            list.Settle();
            int far = list.Rows.Count - 20;
            list.MustDraw.Add(list.Rows[far].Key);
            Assert.Contains(far, list.Frame());
            Assert.Equal(list.FullTop(far), list.Tops[far], 0.01f);
        }

        [Fact]
        public void AnotherWidth_ReadsTheHeightsAgain_OnceItStandsStill()
        {
            FakeList list = Career();
            list.Settle();
            int full = list.Rows.Count;
            for (int i = 0; i < 5; i++)      // the resize handle is being dragged
            {
                list.Pass.Now += 0.1f;
                list.Pass.ViewportWidth -= 20f;
                Assert.True(list.Frame().Count < full);
            }
            list.Pass.Now += 0.3f;
            foreach (FakeRow row in list.Rows)     // wider: nothing wraps any more
                row.Height = row.Key.Kind == 0 ? 52f : 22f;
            Assert.InRange(ReadsAgain(list), full - 60, full);
        }

        // Rows drawn, each once, over the frames it takes; the view has no hole meanwhile.
        private static int ReadsAgain(FakeList list)
        {
            var read = new HashSet<int>();
            for (int i = 0; i < 2 * list.Rows.Count / VisibleRowWindow.ReadPerPass + 5; i++)
            {
                List<int> drawn = list.Frame();
                AssertViewIsWhole(list, drawn);
                read.UnionWith(drawn);
            }
            Assert.True(list.Window.DrawnRows < 40);
            return read.Count;
        }

        // Scrolled down, every row above has another height, and where the view then stands is known only with all of them.
        [Fact]
        public void AnotherWidth_ReadsEveryHeightAtOnce_WhereTheListIsScrolled()
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.ScrollY = 6000f;
            list.Settle();
            list.Pass.ViewportWidth -= 100f;
            list.Frame();
            list.Pass.Now += 0.3f;
            foreach (FakeRow row in list.Rows)
                row.Height += 15f;
            for (int i = 0; i < 2; i++)
            {
                List<int> drawn = list.Frame();
                AssertViewIsWhole(list, drawn);
                Assert.True(drawn.Count > list.Rows.Count - 60);
            }
            Assert.True(list.Frame().Count < 40);
        }

        [Fact]
        public void AnotherUiMode_ReadsTheHeightsAgain()
        {
            FakeList list = Career();
            list.Settle();
            list.Pass.HeightSignature = 1;
            Assert.Equal(list.Rows.Count, ReadsAgain(list));
        }

        [Fact]
        public void RowsWithOneKeyAreToldApartByTheirOrder()
        {
            var list = new FakeList();
            for (int i = 0; i < 60; i++)
                list.Rows.Add(new FakeRow { Key = new VisibleRowKey("m", "same", 2), Height = 22f + i, Margin = 4 });
            list.Settle();
            list.Pass.ScrollY = 1200f;
            foreach (int i in list.Frame())
                Assert.Equal(list.FullTop(i), list.Tops[i], 0.01f);
        }

        [Fact]
        public void ARowAClickOpenedMidPassIsDrawn_AndTheRestStillMatches()
        {
            FakeList list = Career();
            list.Settle();
            list.Layout();
            List<int> laidOut = list.Tops.Keys.OrderBy(i => i).ToList();
            list.Rows.Insert(2, new FakeRow { Key = new VisibleRowKey("m0", "opened", 2), Height = 22f, Margin = 4 });
            List<int> drawn = list.Repeat(repaint: false);
            Assert.Contains(2, drawn);
            Assert.Equal(laidOut.Count + 1, drawn.Count);
        }

        [Fact]
        public void AWindowDrawnBeforeItsFirstLayout_LearnsNothing()
        {
            FakeList list = Career();
            list.Window.BeginPass(false, default);
            Assert.True(list.Window.Row(list.Rows[0].Key, false, out _, out _));
            list.Window.Measured(0f, 0f);
            Assert.False(list.Window.EndPass(out _));
            Assert.Equal(Career().Frame(), list.Frame());
        }

        [Fact]
        public void FoldedMissionsRowsAreForgotten()
        {
            FakeList list = Career();
            list.Settle();
            var kept = list.Rows.Take(10).ToList();
            list.Rows.Clear();
            list.Rows.AddRange(kept);
            list.Settle();
            list.Rows.Add(new FakeRow { Key = new VisibleRowKey("m55", null, 0), Height = 60f, Margin = 0 });
            for (int i = 0; i < 40; i++)
                list.Rows.Insert(10, new FakeRow { Key = new VisibleRowKey("z", "z" + i, 1), Height = 22f, Margin = 4 });
            bool read = false;   // unknown again, so drawn once more though it is out of view
            for (int i = 0; i < 10; i++)
                read |= list.Frame().Contains(list.Rows.Count - 1);
            Assert.True(read);
            Assert.DoesNotContain(list.Rows.Count - 1, list.Frame());
        }

        // catches: a list with something above its first row (padding, a header) that places its
        // view as if the first row stood at the top: the rows in view shift by that much, and the
        // Timeline prints its Funds and Science on the wrong row.
        [Theory]
        [InlineData(0f)]
        [InlineData(150f)]
        public void TheFirstRowInViewIsTheOneAtTheTop_WhateverStandsAboveTheList(float above)
        {
            var list = new FakeList { Above = above };
            for (int i = 0; i < 200; i++)
                list.Rows.Add(new FakeRow { Key = new VisibleRowKey("t", "r" + i, 0), Height = 20f + i % 3 * 15f });
            list.Settle();
            var tops = new List<float>();
            float y = above;
            foreach (FakeRow row in list.Rows)
            {
                tops.Add(y);
                y += row.Height;
            }
            for (float scroll = 0f; scroll < y - 400f; scroll += 137f)
            {
                list.Pass.ScrollY = scroll;
                List<int> drawn = list.Frame();
                int first = Enumerable.Range(0, 200).First(i => tops[i] >= scroll - VisibleRowWindow.ReadableCut);
                Assert.Equal(first, list.FirstInView);
                Assert.Contains(first, drawn);
                Assert.True(drawn.Count < 40, "scroll " + scroll + " drew " + drawn.Count);
                for (int i = 0; i < 200; i++)
                    if (tops[i] + list.Rows[i].Height > scroll && tops[i] < scroll + 400f)
                        Assert.Contains(i, drawn);
            }
        }

        // catches: the Timeline printing the first row's Funds and Science on a row of which only
        // the lower part shows, where nobody can read them.
        [Theory]
        [InlineData(100f, 5)]    // the row starts at the top edge
        [InlineData(104f, 5)]    // cut by no more than the empty top of its text
        [InlineData(105f, 6)]
        [InlineData(110f, 6)]
        [InlineData(119f, 6)]
        public void ARowCutThroughItsText_IsNotTheFirstOne(float scroll, int first)
        {
            var list = new FakeList();
            for (int i = 0; i < 100; i++)
                list.Rows.Add(new FakeRow { Key = new VisibleRowKey("t", "r" + i, 0), Height = 20f });
            list.Settle();
            list.Pass.ScrollY = scroll;
            Assert.Contains(5, list.Frame());
            Assert.Equal(first, list.FirstInView);
        }

        // catches: at the very end of a list the padding below its last row, which the summed
        // heights leave out, pulls the view up: a row that has just left it counts as the first
        // one in view, and the Timeline prints its Funds and Science there, unseen.
        [Fact]
        public void AtTheEndOfAList_TheFirstRowInViewIsNotTheHiddenOneAboveIt()
        {
            var list = new FakeList { Above = 4f };
            for (int i = 0; i < 200; i++)
                list.Rows.Add(new FakeRow { Key = new VisibleRowKey("t", "r" + i, 0), Height = 20f + i % 3 * 15f });
            list.Settle();
            float rowsEnd = list.ContentHeight;
            // Every way the top of the view can cut the rows there.
            for (float viewport = 400f; viewport < 500f; viewport++)
            {
                float scroll = rowsEnd + 8f - viewport;
                list.Pass.ViewportHeight = viewport;
                list.Pass.ScrollY = scroll;
                List<int> drawn = list.Frame();
                float top = 4f;
                int first = 0;
                for (; top < scroll - VisibleRowWindow.ReadableCut; first++) top += list.Rows[first].Height;
                Assert.Equal(first, list.FirstInView);
                Assert.Equal(Enumerable.Range(first, 200 - first), drawn.Where(i => i >= first));
                Assert.True(drawn.Count < 40, "viewport " + viewport + " drew " + drawn.Count);
            }
        }

        // Every table row of the tab must ask the window before it draws and report after: a row
        // drawn on its own is drawn on every pass, wherever the list is scrolled, and the rows
        // below it are placed as if it were not there.
        [Fact]
        public void EveryMissionsTabRowAsksTheWindow()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "UI"));
            string src = SourceScanText.StripCommentsAndMaskLiterals(MissionsWindowUISourceFiles.ReadAll(dir));
            int begins = Count(src, "BeginRow(RowKind");
            Assert.Equal(6, begins);
            // One more: the tab's own EndRow hands on to the list's.
            Assert.Equal(begins + 1, Count(src, "EndRow();"));
            // The rows themselves: the bar's two lines are one row.
            int openers = Count(src, "GUILayout.BeginHorizontal(KeptGUILayout.MinHeight(CompositionRowMinHeight))");
            Assert.Equal(begins + 1, openers);
        }

        // The same for the other long lists: one row of theirs drawn unasked stands in every pass
        // and moves the rows below it.
        [Fact]
        public void EveryRowOfTheOtherLongListsAsksItsList()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "UI"));
            string recordings = SourceScanText.StripCommentsAndMaskLiterals(RecordingsTableUISourceFiles.ReadAll(dir));
            int openers = Count(recordings, "GUILayout.BeginHorizontal(parentUI.GetTableRowStyle())");
            Assert.Equal(5, openers);
            Assert.Equal(openers, Count(recordings, "rowList.BeginRow("));
            Assert.Equal(openers, Count(recordings, "rowList.EndRow();"));

            string timeline = SourceScanText.StripCommentsAndMaskLiterals(
                System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "TimelineWindowUI.cs")));
            // The entries and the "now" line.
            Assert.Equal(2, Count(timeline, "entryRows.BeginRow("));
            Assert.Equal(2, Count(timeline, "entryRows.EndRow();"));
            // Its Warp to boxes come after the list: they keep the focus when its rows change.
            Assert.Equal(1, Count(timeline, "warpFieldFocus.Take();"));
            Assert.Equal(1, Count(timeline, "warpFieldFocus.GiveBack(controlName);"));
            Assert.Equal(1, Count(timeline, "holdRows: warpBoxOpen && mouseHeld"));

            string kerbals = SourceScanText.StripCommentsAndMaskLiterals(
                System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "KerbalsWindowUI.cs")));
            // A kerbal's header and its flights.
            Assert.Equal(2, Count(kerbals, "flightRows.BeginRow("));
            Assert.Equal(2, Count(kerbals, "flightRows.EndRow();"));
        }

        private static int Count(string text, string token)
        {
            int n = 0;
            for (int i = text.IndexOf(token, StringComparison.Ordinal); i >= 0;
                 i = text.IndexOf(token, i + token.Length, StringComparison.Ordinal))
                n++;
            return n;
        }
    }
}
