using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>Where the players' columns of the Ranking and Timeline tabs stand: one for each seat, taken or not. Pure.</summary>
    internal struct SpaceRaceSeats
    {
        internal const float Gap = 6f, PlaceWidth = 36f, BoxWidth = 34f, DayWidth = 68f;

        /// <summary>Of the first column.</summary>
        internal float Left;
        /// <summary>Of each column.</summary>
        internal float Width;

        internal static SpaceRaceSeats For(float left, float right)
        {
            return new SpaceRaceSeats
            {
                Left = left,
                Width = Mathf.Max(0f, right - left - (RaceSlots.SeatCount - 1) * Gap) / RaceSlots.SeatCount,
            };
        }

        internal float X(int seat)
        {
            return Left + seat * (Width + Gap);
        }

        /// <summary>The column of the Ranking has room for the day; else the hover says it.</summary>
        internal bool HasDay => Width >= 210f;

        /// <summary>There is room for the word behind the points.</summary>
        internal bool HasWord => Width >= 185f;
    }

    /// <summary>Where the parts of a milestone's line stand, from its left end. Pure.</summary>
    internal struct SpaceRaceLinePlaces
    {
        /// <summary>What the name keeps beside the words of a date that scores; in a narrower line the hover alone says them.</summary>
        internal const float LeastNameWidth = 80f;

        internal float NameWidth;
        /// <summary>0 for no day.</summary>
        internal float DayX;
        /// <summary>0 for no words.</summary>
        internal float WordX;
        internal float WordEnd;
        /// <summary>The place and the points; without points the words stand there.</summary>
        internal bool HasPlace, HasBox;

        /// <param name="dayWidth">Of the day's text, which stands right in its place, so a name can use what is left of it; 0 for no day.</param>
        /// <param name="placeWidth">Of the place's text, the same way.</param>
        /// <param name="wordWidth">0 for a date without words.</param>
        internal static SpaceRaceLinePlaces For(float width, float dayWidth, bool scores, float placeWidth, float wordWidth)
        {
            const float tail = SpaceRaceSeats.PlaceWidth + SpaceRaceSeats.BoxWidth;
            float beside = width - SpaceRaceSeats.BoxWidth - wordWidth;
            if (scores && wordWidth > 0f && beside >= LeastNameWidth)
                return new SpaceRaceLinePlaces { NameWidth = beside, WordX = beside, WordEnd = width - SpaceRaceSeats.BoxWidth, HasBox = true };
            float end = width - (scores ? tail : Mathf.Max(wordWidth, tail)), dayX = dayWidth > 0f ? end - SpaceRaceSeats.DayWidth : 0f;
            return new SpaceRaceLinePlaces
            {
                NameWidth = dayWidth > 0f ? end - Mathf.Min(dayWidth, SpaceRaceSeats.DayWidth)
                    : scores ? width - SpaceRaceSeats.BoxWidth - Mathf.Min(placeWidth, SpaceRaceSeats.PlaceWidth) : end,
                DayX = dayX, WordX = scores ? 0f : end, WordEnd = width, HasPlace = scores, HasBox = scores,
            };
        }
    }

    // The tabs, and the Ranking and the Timeline. They are drawn at fixed places inside one rect of the layout.
    internal sealed partial class SpaceRaceWindowUI
    {
        private const float TopLineHeight = 24f, LaunchesWidth = 95f, TextGap = 8f;
        private const float HeadHeight = 26f, BarHeight = 5f, HeadGap = 4f, WorldGap = 5f, DayPad = 2f;
        private const float DayColumnWidth = 98f, StripPad = 6f, StripBoxWidth = 38f;
        private const int StripRows = 3;
        /// <summary>More stages than these scroll.</summary>
        private const int StageRows = 4;
        /// <summary>A window lower than this shows the list alone.</summary>
        private const float LeastHeightWithStrip = 330f;
        /// <summary>The rows of milestones that the line of the space center must leave.</summary>
        private const float LeastRowsWithSite = 5f;
        /// <summary>A half of the strip narrower than this names no other player; the hover does.</summary>
        private const float LeastWidthWithWho = 330f;
        private const float FreeSeatAlpha = 0.25f, OutlineAlpha = 0.9f;
        /// <summary>Where the line of the own day stands when the tab opens, from the top.</summary>
        private const float YourDayAt = 0.62f;

        private static readonly Color LitColor = new Color(1f, 1f, 1f, 0.2f);
        private static readonly Color AheadColor = new Color(0.33f, 0.27f, 0.42f);
        private static readonly Color DayColor = new Color(0f, 0f, 0f, 0f), DayStripe = new Color(0.17f, 0.18f, 0.2f);
        private static readonly Color LaneColor = new Color(0.22f, 0.23f, 0.27f), LaneStripe = new Color(0.29f, 0.31f, 0.35f);
        private static readonly Color AheadDay = new Color(0.23f, 0.18f, 0.3f), AheadDayStripe = new Color(0.29f, 0.24f, 0.38f);
        private static readonly Color AheadLane = new Color(0.32f, 0.27f, 0.42f), AheadLaneStripe = new Color(0.4f, 0.34f, 0.5f);
        private static readonly Color SpanColor = new Color(0.26f, 0.27f, 0.31f), AheadSpan = new Color(0.4f, 0.33f, 0.5f);

        /// <summary>What one line shows, cut to its place.</summary>
        private sealed class LineTexts
        {
            internal GUIContent Name, Site;
            internal string Day, PlaceWord, Points;
            internal string DateWord;
            internal SpaceRaceLinePlaces Places;
            /// <summary>A click offers a warp to the day.</summary>
            internal bool CanWarp;
        }

        private readonly Dictionary<object, LineTexts> lineTexts = new Dictionary<object, LineTexts>();
        private Vector2 stageScroll;
        private readonly HashSet<string> shutWorlds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<long> turnedSpans = new HashSet<long>();
        private bool showLaunches = true;
        private bool showYourDay = true;
        /// <summary>A click changes the controls, which must stay the same until the next layout pass.</summary>
        private SpaceRaceTab? nextTab;

        private RaceRanking ranking;
        private RaceTimeline timeline;
        /// <summary>The top of each row of <see cref="timeline"/>, and behind them the end of the last.</summary>
        private float[] rowTops;
        /// <summary>The own day both were made for.</summary>
        private long builtOn;
        /// <summary>The own time <see cref="ranking"/> was made at.</summary>
        private double rankedAt;

        /// <summary>The milestone under the pointer, which every column lights.</summary>
        private BoardRow litRow, nextLitRow;

        private void ForgetTabs()
        {
            ranking = null;
            timeline = null;
            turnedSpans.Clear();
            showYourDay = true;
        }

        private void TakeLitRow()
        {
            litRow = nextLitRow;
            nextLitRow = null;
        }

        /// <summary>The date of the own game; a synthetic board brings its own.</summary>
        private double NowUT()
        {
            if (galleryView == null)
                return Planetarium.GetUniversalTime();
            RacePlayerBlock own = galleryView.Players.Find(p => p.IsLocal);
            return own == null ? 0 : own.FrontierUT;
        }

        private void MakeTabs()
        {
            double now = NowUT();
            long today = RaceDate.Of(now, view.Calendar).Day;
            // What can still be gained changes at the second a date is over.
            if (ranking != null && ranking.IsOver(rankedAt, now))
                ranking = null;
            if (today != builtOn)
            {
                // The own span stands open by itself: one opened by hand before the own day came there would shut.
                if (RaceTimeline.SpanOf(Math.Max(1, today)) != RaceTimeline.SpanOf(Math.Max(1, builtOn)))
                    turnedSpans.Remove(RaceTimeline.SpanOf(Math.Max(1, today)));
                ranking = null;
                timeline = null;
                builtOn = today;
            }
            if (tab == SpaceRaceTab.Ranking && ranking == null)
            {
                ranking = RaceRanking.Build(view, now, shutWorlds);
                rankedAt = now;
                lineTexts.Clear();
            }
            if (tab != SpaceRaceTab.Timeline || timeline != null)
                return;
            timeline = RaceTimeline.Build(view, now, showLaunches, turnedSpans);
            rowTops = new float[timeline.Rows.Count + 1];
            for (int i = 0; i < timeline.Rows.Count; i++)
                rowTops[i + 1] = rowTops[i] + timeline.Rows[i].Lines * RowHeight + DayPad;
        }

        // ------------------------------------------------------------------ the top line

        private void DrawTopLine()
        {
            if (Event.current.type == EventType.Layout && nextTab != null)
            {
                SelectTab(nextTab.Value);
                nextTab = null;
            }
            Rect line = GUILayoutUtility.GetRect(0f, TopLineHeight, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Layout)
                return;
            float left = line.x;
            DrawTabButton(ref left, line, SpaceRaceTab.Ranking, SpaceRaceText.Ranking, SpaceRaceText.RankingHover);
            DrawTabButton(ref left, line, SpaceRaceTab.Timeline, SpaceRaceText.Timeline, SpaceRaceText.TimelineHover);
            DrawTabButton(ref left, line, SpaceRaceTab.Milestones, SpaceRaceText.Milestones, SpaceRaceText.MilestonesHover);
            DrawTabButton(ref left, line, SpaceRaceTab.Statistics, SpaceRaceText.Statistics, SpaceRaceText.StatisticsHover);
            DrawTabButton(ref left, line, SpaceRaceTab.Records, SpaceRaceText.Records, SpaceRaceText.RecordsHover);
            GUIContent time = timeLeft ?? GUIContent.none;
            float timeWidth = time.text.Length == 0 ? 0f : cell.CalcSize(time).x;
            Text(new Rect(line.xMax - timeWidth, line.y, timeWidth, line.height), time, cell);
            float right = line.xMax - timeWidth;
            if (string.IsNullOrEmpty(gameName))
                return;
            float width = Mathf.Min(right - left - TextGap, title.CalcSize(new GUIContent(gameName)).x);
            Text(new Rect(right - width, line.y, width, line.height), Shortened(gameName, width + 0.5f, title), title);
        }

        private GUIContent tabSays;
        private float tabSaysWidth;

        /// <summary>One sentence of what the tab shows, and on the Timeline the switch of its launches.</summary>
        private void DrawTabSays()
        {
            Rect line = GUILayoutUtility.GetRect(0f, RowHeight, GUILayout.ExpandWidth(true));
            if (HasNoWidths)
                return;
            bool hasSwitch = tab == SpaceRaceTab.Timeline;
            float width = line.width - (hasSwitch ? LaunchesWidth : 0f);
            if (tabSays == null || tabSaysWidth != width)
                tabSays = new GUIContent(Shortened(SpaceRaceText.TabSays(tab, Fits(width, cell)), width, cell), SpaceRaceText.TabSaysHover(tab, view));
            tabSaysWidth = width;
            Text(new Rect(line.x, line.y, width, line.height), tabSays, cell);
            if (hasSwitch)
                DrawLaunchSwitch(new Rect(line.xMax - LaunchesWidth, line.y, LaunchesWidth, SwitchHeight));
        }

        private void DrawTabButton(ref float left, Rect line, SpaceRaceTab which, string text, string hover)
        {
            var at = new Rect(left, line.y, TabButtonWidth, line.height);
            left += TabButtonWidth;
            NoteIfCut(at, new GUIContent(text), GUI.skin.button);
            if (GUI.Toggle(at, tab == which, new GUIContent(text, hover), GUI.skin.button) && tab != which)
                nextTab = which;
        }

        private void DrawLaunchSwitch(Rect at)
        {
            var text = new GUIContent(SpaceRaceText.Launches, SpaceRaceText.LaunchesHover);
            NoteIfCut(at, text, nameSwitch);
            bool show = GUI.Toggle(at, showLaunches, text, nameSwitch);
            if (show == showLaunches)
                return;
            showLaunches = show;
            timeline = null;
            showYourDay = true;
            ParsekLog.Verbose("UI", "Space Race launches: " + (show ? "shown" : "hidden"));
        }

        // ------------------------------------------------------------------ what the Ranking and the Timeline have

        private void DrawColumns()
        {
            Rect body = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            // The layout pass has no real places yet, and a used event none at all.
            if (Event.current.type == EventType.Layout || body.width < 2f)
                return;
            MakeTabs();
            ColumnsOffForTesting = 0f;
            if (tab == SpaceRaceTab.Ranking)
                DrawRanking(body);
            else
                DrawTimeline(body);
        }

        /// <summary>Name, points and the bar under them; of a free seat its word.</summary>
        /// <returns>The words beside the name had room there.</returns>
        private bool DrawHead(Rect at, List<RaceColumn> columns, int seat, bool hasWord)
        {
            var line = new Rect(at.x, at.y, at.width, HeadHeight);
            var bar = new Rect(at.x + CellInset, line.yMax, at.width - 2f * CellInset, BarHeight);
            Fill(bar, LaneColor);
            if (seat >= columns.Count)
            {
                Text(line, SpaceRaceText.FreePlace, muted);
                return true;
            }
            RacePlayerBlock player = view.Players[columns[seat].Player];
            Color color = ColorOf(player.Look, 1f);
            bar.width *= columns[seat].Share;
            Fill(bar, color);
            Color before = GUI.contentColor;
            GUI.contentColor = color;
            float right = line.xMax;
            if (hasWord)
            {
                float word = WidthOf(SpaceRaceText.PointsWord, cell);
                right -= word;
                Word(new Rect(right, line.y, word, line.height), SpaceRaceText.PointsWord, cell);
            }
            string points = columns[seat].Points.ToShort();
            float width = WidthOf(points, big);
            right -= width;
            Word(new Rect(right, line.y, width, line.height), points, bigRight);
            GUIContent name = ColumnName(player, columns[seat].Rank, right - line.x);
            float nameWidth = Mathf.Min(right - line.x, WidthOf(name.text, big));
            Text(new Rect(line.x, line.y, nameWidth, line.height), name, big);
            GUI.contentColor = before;
            string beside = SpaceRaceText.BesideName(player);
            float room = right - line.x - nameWidth;
            bool fits = WidthOf(beside, muted) <= room;
            if (!fits)
                beside = player.IsLocal && WidthOf(SpaceRaceText.You, muted) <= room ? SpaceRaceText.You : "";
            Word(new Rect(line.x + nameWidth, line.y, room, line.height), beside, muted);
            return fits;
        }

        private GUIContent ColumnName(RacePlayerBlock player, int rank, float width)
        {
            GUIContent text;
            if (!texts.TryGetValue(player, out text))
                texts[player] = text = new GUIContent(Shortened(SpaceRaceText.ColumnName(player, rank), width, big),
                    SpaceRaceText.NameHover(player, DateTime.UtcNow, false));
            return text;
        }

        /// <summary>A milestone's line: its name, the day where there is room, the place and the points, or the words in their stead.</summary>
        private void DrawReached(Rect at, RaceDateView date, string name, bool isAhead, bool hasDay)
        {
            bool isUnder = IsUnderPointer(at);
            if (isUnder)
                nextLitRow = date.Row;
            if (litRow == date.Row)
                Fill(at, LitColor);
            Color color = ColorOf(view.Players[date.Player].Look, 1f);
            var box = new Rect(at.xMax - SpaceRaceSeats.BoxWidth, at.y + 1f, SpaceRaceSeats.BoxWidth, at.height - 3f);
            LineTexts line = TextsOf(date, name, at.width, isAhead, hasDay && date.When.IsKnown);
            SpaceRaceLinePlaces places = line.Places;
            Text(at, line.Name, cell);
            if (places.DayX > 0f)
                Word(new Rect(at.x + places.DayX, at.y, SpaceRaceSeats.DayWidth, at.height), line.Day, mutedRight);
            if (places.WordX > 0f)
            {
                Word(new Rect(at.x + places.WordX, at.y, places.WordEnd - places.WordX, at.height), line.DateWord, mutedRight);
                NoteDateWord(line.DateWord, line.DateWord);
            }
            if (places.HasPlace)
                Word(new Rect(box.x - SpaceRaceSeats.PlaceWidth, at.y, SpaceRaceSeats.PlaceWidth, at.height), line.PlaceWord, date.PlaceTaken == 1 ? boldRight : mutedRight);
            if (places.HasBox)
                DrawBox(box, line.Points, date.PlaceTaken > 0 ? color : MutedText, date.PlaceTaken == 1);
            datesDrawn++;
            if (line.CanWarp && GUI.Button(at, GUIContent.none, GUIStyle.none))
                // The start of the day in the race's calendar, which need not be this KSP's.
                warps.AskForWarp((date.When.Day - 1) * (double)view.Calendar.Day);
        }

        private static float WidthOf(string text, GUIStyle style)
        {
            return text.Length == 0 ? 0f : style.CalcSize(new GUIContent(text)).x;
        }

        private LineTexts TextsOf(RaceDateView date, string name, float width, bool isAhead, bool hasDay)
        {
            LineTexts line;
            if (lineTexts.TryGetValue(date, out line))
                return line;
            bool canWarp = isAhead && galleryView == null && warps.CanAskForWarp;
            string word = SpaceRaceText.DateWord(date.Entry);
            string day = RaceText.Day(date.When), place = date.PlaceTaken > 0 ? RaceText.PlaceName(date.PlaceTaken) : "";
            SpaceRaceLinePlaces places = SpaceRaceLinePlaces.For(width, hasDay ? WidthOf(day, mutedRight) : 0f, date.Entry.Scores,
                WidthOf(place, date.PlaceTaken == 1 ? boldRight : mutedRight), WidthOf(word, mutedRight));
            return lineTexts[date] = new LineTexts
            {
                Name = new GUIContent(Shortened(name, places.NameWidth, cell), SpaceRaceText.DateHover(view, date, SightOf(date), canWarp)),
                DateWord = word, Places = places,
                Day = day, PlaceWord = place, Points = date.Points.ToBox(), CanWarp = canWarp,
            };
        }

        /// <summary>The points in the player's color: of the 1st place on a full box, else in a drawn one.</summary>
        private void DrawBox(Rect at, string points, Color color, bool isFull)
        {
            Color before = GUI.contentColor;
            if (isFull)
                Fill(at, color);
            else
                Outline(at, color);
            GUI.contentColor = isFull ? Color.black : color;
            Word(at, points, center);
            GUI.contentColor = before;
        }

        private bool IsUnderPointer(Rect at)
        {
            if (Event.current.type != EventType.Repaint || !at.Contains(Event.current.mousePosition))
                return false;
            float y = Event.current.mousePosition.y - scroll.y;
            return y >= 0f && y <= scrollViewHeight;
        }

        /// <summary>The line opens or shuts what is under it.</summary>
        private static bool FoldClicked(Rect at, string hover)
        {
            return GUI.Button(at, new GUIContent("", hover), GUIStyle.none);
        }

        internal static string Arrow(bool isOpen)
        {
            return isOpen ? "\u25BC " : "\u25B6 ";
        }

        /// <summary>A text without a hover, which makes nothing new in a frame.</summary>
        private void Word(Rect at, string text, GUIStyle style)
        {
            if (string.IsNullOrEmpty(text))
                return;
            if (galleryView != null)
                NoteIfCut(at, new GUIContent(text), style);
            GUI.Label(at, text, style);
        }

        private static void Outline(Rect at, Color color)
        {
            color.a = OutlineAlpha;
            Fill(new Rect(at.x, at.y, at.width, 1f), color);
            Fill(new Rect(at.x, at.yMax - 1f, at.width, 1f), color);
            Fill(new Rect(at.x, at.y + 1f, 1f, at.height - 2f), color);
            Fill(new Rect(at.xMax - 1f, at.y + 1f, 1f, at.height - 2f), color);
        }

        // ------------------------------------------------------------------ Ranking

        /// <summary>The leader of the whole game, and a line for every stage that is over: a click shows the board as it stood then.</summary>
        private void DrawStages()
        {
            int shown = Math.Min(StageRows, view.Stages.Count);
            Rect all = GUILayoutUtility.GetRect(0f, (1 + shown) * RowHeight + StripPad, GUILayout.ExpandWidth(true));
            all.height -= StripPad;
            if (Event.current.type == EventType.Layout)
                return;
            Fill(all, new Color(0f, 0f, 0f, PanelAlpha));
            Text(new Rect(all.x, all.y, all.width, RowHeight), new GUIContent(SpaceRaceText.WholeGame(view), SpaceRaceText.WholeGameHover), bold);
            var list = new Rect(all.x, all.y + RowHeight, all.width, shown * RowHeight);
            bool scrolls = shown < view.Stages.Count;
            float width = scrolls ? list.width - ScrollbarWidth() : list.width;
            // The newest is the first.
            stageScroll = GUI.BeginScrollView(list, stageScroll, new Rect(0f, 0f, width, view.Stages.Count * RowHeight), false, scrolls);
            for (int i = 0; i < view.Stages.Count; i++)
            {
                RaceStageView ended = view.Stages[view.Stages.Count - 1 - i];
                bool isShown = view.ShownStage == ended.Stage;
                var at = new Rect(0f, i * RowHeight, width, RowHeight);
                if (isShown)
                    Fill(at, LitColor);
                Text(at, StageText(ended, isShown, width), cell);
                if (GUI.Button(at, GUIContent.none, GUIStyle.none))
                    ShowScore(isShown ? 0 : ended.Stage);
            }
            GUI.EndScrollView();
        }

        private GUIContent StageText(RaceStageView ended, bool isShown, float width)
        {
            // As in TextOf of a player.
            if (HasNoWidths)
                return GUIContent.none;
            GUIContent text;
            if (!texts.TryGetValue(ended, out text))
                texts[ended] = text = new GUIContent(Shortened(SpaceRaceText.StageLine(ended), width - CellInset, cell), SpaceRaceText.StageLineHover(ended, isShown));
            return text;
        }

        private void DrawRanking(Rect body)
        {
            bool hasStrip = body.height >= LeastHeightWithStrip && ranking.FlyOn.Count + ranking.GoBack.Count > 0;
            if (hasStrip)
            {
                float height = (StripRows + 1) * RowHeight + 2f * StripPad;
                DrawStrip(new Rect(body.x, body.yMax - height, body.width, height));
                body.height -= height + SpaceRaceSeats.Gap;
            }
            float head = HeadHeight + BarHeight + HeadGap + (view.RanksByGained ? 4f : 3f) * RowHeight;
            bool hasSite = body.height - head >= LeastRowsWithSite * RowHeight;
            if (!hasSite)
                head -= RowHeight;
            var list = new Rect(body.x, body.y + head, body.width, Mathf.Max(0f, body.height - head - 2f));
            scrollViewHeight = list.height;
            float high = RowHeight;
            foreach (List<RankingLine> lines in ranking.Lines)
                high = Mathf.Max(high, HeightOf(lines));
            float width = high > list.height ? list.width - ScrollbarWidth() : list.width;
            SpaceRaceSeats seats = SpaceRaceSeats.For(0f, width);
            for (int seat = 0; seat < RaceSlots.SeatCount; seat++)
            {
                var at = new Rect(body.x + seats.X(seat), body.y, seats.Width, body.height);
                Fill(at, new Color(0f, 0f, 0f, seat < ranking.Columns.Count ? PanelAlpha : FreeSeatAlpha));
                if (seat < ranking.Columns.Count && view.Players[ranking.Columns[seat].Player].IsLocal)
                    Outline(at, ColorOf(view.Players[ranking.Columns[seat].Player].Look, 1f));
                bool hasBeside = DrawHead(at, ranking.Columns, seat, seats.HasWord);
                DrawUnderHead(new Rect(at.x, at.y + HeadHeight + BarHeight + HeadGap, at.width, RowHeight), seat, hasBeside, hasSite);
            }
            scroll = GUI.BeginScrollView(list, scroll, new Rect(0f, 0f, width, high), false, false);
            for (int seat = 0; seat < ranking.Columns.Count; seat++)
                DrawRankingColumn(seats, seat);
            GUI.EndScrollView();
        }

        /// <param name="hasBeside">What <see cref="DrawHead"/> said: the word of a player who does not score stands beside the name.</param>
        /// <param name="hasSite">A low window leaves the space center out.</param>
        private void DrawUnderHead(Rect line, int seat, bool hasBeside, bool hasSite)
        {
            if (seat >= ranking.Columns.Count)
            {
                if (view.Winners == null && !view.IsFinal)
                    Word(line, Shortened(SpaceRaceText.FreePlaceHint, line.width, muted), muted);
                return;
            }
            RacePlayerBlock player = view.Players[ranking.Columns[seat].Player];
            LineTexts text;
            if (!lineTexts.TryGetValue(player, out text))
                lineTexts[player] = text = new LineTexts
                {
                    Name = new GUIContent(Shortened(SpaceRaceText.FlownTo(player, builtOn, Fits(line.width, muted), !hasBeside), line.width, muted), SpaceRaceText.FlownToHover(player)),
                    Site = new GUIContent(Shortened(SpaceRaceText.Site(player), line.width, muted), SpaceRaceText.SiteHover),
                    Day = Shortened(SpaceRaceText.Synced(player, DateTime.Now), line.width, muted),
                    Points = view.RanksByGained ? SpaceRaceText.InWholeGame(player, Fits(line.width, muted)) : null,
                };
            if (hasSite)
            {
                Text(line, text.Site, muted);
                line.y += RowHeight;
            }
            if (text.Points != null)
            {
                Word(line, text.Points, muted);
                line.y += RowHeight;
            }
            Text(line, text.Name, muted);
            line.y += RowHeight;
            Word(line, text.Day, muted);
        }

        private static float HeightOf(List<RankingLine> lines)
        {
            float high = 0f;
            foreach (RankingLine line in lines)
                high += HeightOf(line);
            return high;
        }

        private static float HeightOf(RankingLine line)
        {
            return line.Date == null ? RowHeight + WorldGap : RowHeight;
        }

        private void DrawRankingColumn(SpaceRaceSeats seats, int seat)
        {
            float x = seats.X(seat), y = 0f;
            if (ranking.Lines[seat].Count == 0)
                Word(new Rect(x, y, seats.Width, RowHeight), SpaceRaceText.NoMilestoneYet, muted);
            foreach (RankingLine line in ranking.Lines[seat])
            {
                float top = y;
                y += HeightOf(line);
                if (y < scroll.y)
                    continue;
                if (top > scroll.y + scrollViewHeight)
                    return;
                var at = new Rect(x + 1f, y - RowHeight, seats.Width - 2f, RowHeight);
                if (line.Date != null)
                {
                    if (line.IsAhead)
                        Fill(at, AheadColor);
                    at.x += StepIndent / 2f;
                    at.width -= StepIndent / 2f;
                    DrawReached(at, line.Date, MilestoneWords.Step(line.Date.Row.LadderRow.Id), line.IsAhead, seats.HasDay);
                    continue;
                }
                Word(at, Arrow(line.IsOpen) + line.World, bold);
                Word(new Rect(at.xMax - SpaceRaceSeats.BoxWidth, at.y, SpaceRaceSeats.BoxWidth, at.height), line.Points.ToBox(), center);
                if (!FoldClicked(at, SpaceRaceText.WorldHover))
                    continue;
                if (!shutWorlds.Remove(line.World))
                    shutWorlds.Add(line.World);
                ranking = null;
                lineTexts.Clear();
                MakeTabs();
                return;
            }
        }

        /// <summary>What the player can do next: both lists side by side, or the only one over the whole width.</summary>
        private void DrawStrip(Rect at)
        {
            Color own = ColorOf(view.Players.Find(p => p.IsLocal).Look, 1f);
            Fill(at, new Color(0f, 0f, 0f, PanelAlpha));
            Outline(at, own);
            const float between = 30f;
            float half = (at.width - 2f * StripPad - between) / 2f;
            var left = new Rect(at.x + StripPad, at.y + StripPad, half, RowHeight);
            var right = new Rect(left.xMax + between, left.y, half, RowHeight);
            bool both = ranking.FlyOn.Count > 0 && ranking.GoBack.Count > 0;
            if (both)
            {
                DrawGains(left, left.width, ranking.FlyOn, false, own, 0, StripRows);
                DrawGains(right, right.width, ranking.GoBack, true, own, 0, StripRows);
                return;
            }
            bool isBack = ranking.GoBack.Count > 0;
            List<RaceGain> only = isBack ? ranking.GoBack : ranking.FlyOn;
            DrawGains(left, right.xMax - left.x, only, isBack, own, 0, 2 * StripRows);
            DrawGainRows(right, only, isBack, own, StripRows);
        }

        private void DrawGains(Rect line, float width, List<RaceGain> gains, bool isBack, Color own, int from, int shown)
        {
            Color before = GUI.contentColor;
            GUI.contentColor = own;
            Text(new Rect(line.x, line.y, width, line.height),
                new GUIContent(isBack ? SpaceRaceText.GoBack : SpaceRaceText.FlyOn, isBack ? SpaceRaceText.GoBackHover : SpaceRaceText.FlyOnHover), bold);
            GUI.contentColor = before;
            if (width >= LeastWidthWithWho)
                Word(new Rect(line.x + width / 2f, line.y, width / 2f, line.height), SpaceRaceText.MoreInMilestones(gains.Count - shown), mutedRight);
            DrawGainRows(line, gains, isBack, own, from);
        }

        private void DrawGainRows(Rect line, List<RaceGain> gains, bool isBack, Color own, int from)
        {
            bool hasWho = line.width >= LeastWidthWithWho;
            float nameWidth = hasWho ? (line.width - StripBoxWidth) * 0.48f : line.width - StripBoxWidth;
            for (int i = from; i < Math.Min(from + StripRows, gains.Count); i++)
            {
                line.y += RowHeight;
                RaceGain gain = gains[i];
                LineTexts text = TextsOf(gain, nameWidth, isBack);
                if (Event.current.type == EventType.Repaint && line.Contains(Event.current.mousePosition))
                    nextLitRow = gain.Row;
                if (litRow == gain.Row)
                    Fill(line, LitColor);
                Text(line, text.Name, cell);
                if (hasWho)
                    DrawWho(new Rect(line.x + nameWidth, line.y, line.width - StripBoxWidth - nameWidth, line.height), gain, text);
                DrawBox(new Rect(line.xMax - StripBoxWidth, line.y + 1f, StripBoxWidth, line.height - 3f), text.Points, own, false);
            }
        }

        private LineTexts TextsOf(RaceGain gain, float room, bool isBack)
        {
            LineTexts line;
            if (lineTexts.TryGetValue(gain, out line))
                return line;
            string before, after;
            SpaceRaceText.GainPlace(gain, out before, out after);
            return lineTexts[gain] = new LineTexts
            {
                Name = new GUIContent(Shortened(MilestoneWords.WithWorld(gain.Row.LadderRow.Id), room, cell), SpaceRaceText.GainHover(view, gain, isBack)),
                PlaceWord = before, Day = after, Points = SpaceRaceText.GainPoints(gain),
            };
        }

        /// <summary><c>1st before Dan, day 296</c>, the name in its player's color.</summary>
        private void DrawWho(Rect at, RaceGain gain, LineTexts text)
        {
            float width = muted.CalcSize(new GUIContent(text.PlaceWord)).x;
            Word(new Rect(at.x, at.y, Mathf.Min(width, at.width), at.height), text.PlaceWord, muted);
            if (gain.Other == null)
                return;
            RacePlayerBlock other = view.Players[gain.Other.Player];
            string name = SpaceRaceText.Name(other);
            // The style's own insets would stand between the words.
            float x = at.x + width - 2f * CellInset, nameWidth = cell.CalcSize(new GUIContent(name)).x;
            Color before = GUI.contentColor;
            GUI.contentColor = ColorOf(other.Look, 1f);
            Word(new Rect(x, at.y, Mathf.Min(nameWidth, at.xMax - x), at.height), name, cell);
            GUI.contentColor = before;
            x += nameWidth - 2f * CellInset;
            Word(new Rect(x, at.y, at.xMax - x, at.height), text.Day, muted);
        }

        // ------------------------------------------------------------------ Timeline

        private void DrawTimeline(Rect body)
        {
            float width = body.width - ScrollbarWidth();
            SpaceRaceSeats seats = SpaceRaceSeats.For(DayColumnWidth + SpaceRaceSeats.Gap, width);
            FillPanel(new Rect(body.x, body.y, DayColumnWidth, body.height), true);
            for (int seat = 0; seat < RaceSlots.SeatCount; seat++)
                FillPanel(new Rect(body.x + seats.X(seat), body.y, seats.Width, body.height), seat < timeline.Columns.Count);
            float head = DrawNames(body, seats.X, seats.Width, timeline.Columns, false, null), high = rowTops[timeline.Rows.Count];
            Text(new Rect(body.x, body.y, DayColumnWidth, HeadHeight), new GUIContent(SpaceRaceText.DayHeader, SpaceRaceText.DayHeaderHover), bold);
            var list = new Rect(body.x, body.y + head, body.width, Mathf.Max(0f, body.height - head));
            scrollViewHeight = list.height;
            if (showYourDay)
            {
                scroll.y = ScrollToYourDay(rowTops, timeline.Rows.FindIndex(r => r.RowKind == TimelineRowKind.You), list.height);
                showYourDay = false;
            }
            scroll = GUI.BeginScrollView(list, scroll, new Rect(0f, 0f, width, high), false, true);
            for (int i = 0; i < timeline.Rows.Count; i++)
            {
                if (rowTops[i + 1] < scroll.y)
                    continue;
                if (rowTops[i] > scroll.y + list.height)
                    break;
                if (DrawTimelineRow(new Rect(0f, rowTops[i], width, rowTops[i + 1] - rowTops[i]), timeline.Rows[i], seats))
                    break;
            }
            // Whatever the others fly next comes here.
            if (timeline != null && high < list.height)
                FillDay(new Rect(0f, high, width, list.height - high), seats, AheadDay);
            GUI.EndScrollView();
        }

        /// <summary>
        /// The scroll position with the line of the own day at <see cref="YourDayAt"/> of the height and a whole row
        /// at the top, as far as the rows go. Pure.
        /// </summary>
        internal static float ScrollToYourDay(float[] tops, int yourRow, float viewHeight)
        {
            float most = Mathf.Max(0f, tops[tops.Length - 1] - viewHeight), wanted = tops[yourRow] - viewHeight * YourDayAt;
            foreach (float top in tops)
            {
                if (top >= wanted)
                    return Mathf.Min(top, most);
            }
            return most;
        }

        /// <summary>True when a click changed the rows, which are gone then.</summary>
        private bool DrawTimelineRow(Rect at, TimelineRow row, SpaceRaceSeats seats)
        {
            switch (row.RowKind)
            {
                case TimelineRowKind.You:
                    Fill(at, ColorOf(OwnLook(), 1f));
                    Word(at, SpaceRaceText.YourDay(timeline), dayLine);
                    return false;
                case TimelineRowKind.Span:
                    return DrawSpan(at, row, seats);
            }
            FillDay(at, seats, row.IsAhead ? (row.IsStriped ? AheadDayStripe : AheadDay) : row.IsStriped ? DayStripe : DayColor);
            if (row.RowKind == TimelineRowKind.Day)
                Word(new Rect(at.x, at.y, DayColumnWidth, RowHeight), SpaceRaceText.DayName(row.Day), muted);
            for (int seat = 0; seat < row.Cells.Length; seat++)
            {
                TimelineCell mine = row.Cells[seat];
                var lane = new Rect(seats.X(seat), at.y, seats.Width, at.height);
                if (mine.IsFlown)
                    Fill(lane, row.IsAhead ? (row.IsStriped ? AheadLaneStripe : AheadLane) : row.IsStriped ? LaneStripe : LaneColor);
                var line = new Rect(lane.x, lane.y + DayPad / 2f, lane.width, RowHeight);
                int player = timeline.Columns[seat].Player;
                if (mine.EndsHere)
                {
                    Color color = ColorOf(view.Players[player].Look, 1f);
                    WordIn(color, line, SpaceRaceText.EndsHere(row.Day), cell);
                    Fill(new Rect(lane.x, lane.yMax - 2f, lane.width, 2f), color);
                }
                foreach (TimelineItem item in mine.Items)
                {
                    if (item.Date != null)
                        DrawReached(line, item.Date, MilestoneWords.WithWorld(item.Date.Row.LadderRow.Id), row.IsAhead, false);
                    else
                        DrawLaunch(line, item, player);
                    line.y += RowHeight;
                }
            }
            return false;
        }

        /// <summary>The columns stand apart in the window's own grey, here as on every tab.</summary>
        private static void FillDay(Rect at, SpaceRaceSeats seats, Color color)
        {
            Fill(new Rect(at.x, at.y, DayColumnWidth, at.height), color);
            for (int seat = 0; seat < RaceSlots.SeatCount; seat++)
                Fill(new Rect(at.x + seats.X(seat), at.y, seats.Width, at.height), color);
        }

        private int OwnLook()
        {
            RacePlayerBlock own = view.Players.Find(p => p.IsLocal);
            return own == null ? -1 : own.Look;
        }

        private void DrawLaunch(Rect at, TimelineItem item, int player)
        {
            LineTexts text;
            string word = SpaceRaceText.LaunchWord(item);
            float wordWidth = word.Length == 0 ? 0f : muted.CalcSize(new GUIContent(word)).x;
            if (!lineTexts.TryGetValue(item, out text))
                lineTexts[item] = text = new LineTexts
                {
                    Name = new GUIContent(Shortened(SpaceRaceText.ShipLine(item), at.width - wordWidth, bold), SpaceRaceText.LaunchHover(view, item, player)),
                };
            Color before = GUI.contentColor;
            GUI.contentColor = ColorOf(view.Players[player].Look, 1f);
            Text(at, text.Name, bold);
            GUI.contentColor = before;
            Word(new Rect(at.xMax - wordWidth, at.y, wordWidth, at.height), word, mutedRight);
        }

        private bool DrawSpan(Rect at, TimelineRow row, SpaceRaceSeats seats)
        {
            FillDay(at, seats, row.IsAhead ? AheadSpan : SpanColor);
            FillDay(new Rect(at.x, at.y, at.width, 1f), seats, new Color(1f, 1f, 1f, RuleAlpha));
            Word(new Rect(at.x, at.y, DayColumnWidth, at.height), Arrow(row.IsOpen) + SpaceRaceText.Span(row.Day), bold);
            for (int seat = 0; seat < row.Cells.Length; seat++)
            {
                TimelineCell sum = row.Cells[seat];
                var lane = new Rect(seats.X(seat), at.y, seats.Width, at.height);
                if (!row.IsOpen)
                    Word(lane, SpaceRaceText.LaunchCount(sum.Launches), muted);
                if (!sum.Points.IsNone)
                    Word(new Rect(lane.xMax - SpaceRaceSeats.BoxWidth, lane.y, SpaceRaceSeats.BoxWidth, lane.height), sum.Points.ToBox(), center);
            }
            if (!FoldClicked(at, SpaceRaceText.SpanHover))
                return false;
            if (!turnedSpans.Remove(row.Day))
                turnedSpans.Add(row.Day);
            timeline = null;
            lineTexts.Clear();
            return true;
        }

        private void WordIn(Color color, Rect at, string text, GUIStyle style)
        {
            Color before = GUI.contentColor;
            GUI.contentColor = color;
            Word(at, text, style);
            GUI.contentColor = before;
        }
    }
}
