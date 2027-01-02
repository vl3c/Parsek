using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.UI.Gallery
{
    /// <summary>The Space Race window's whole mocked model: the game's name and the board as the window reads it.</summary>
    internal sealed class GuiMockSpaceRace
    {
        internal string Title;
        internal SpaceRaceView View;
        /// <summary>The window is narrower than it opens, so its texts can be short of room.</summary>
        internal bool IsNarrow;
        /// <summary>Every heading of a table stands open, as after clicks; else the window opens as it does by itself.</summary>
        internal bool IsAllOpen;
    }

    /// <summary>
    /// Catalogue states for the Space Race window (multiplayer R4-12). The players' standings are written
    /// by hand; who holds what, the points, the marks and the texts come from the real
    /// <c>RaceBoard.Compute</c> and <c>RaceBoardPresentation.Build</c>.
    ///
    /// <para>Only rows in view are drawn, so in the table every date is at Kerbin, the Mun or Minmus: those
    /// rows are in view at this size. The narrowest window is lower and shows little more than Kerbin's.</para>
    ///
    /// <para>The numbers of the Statistics and Records tabs are made for every entry of <c>StatTable</c> by its unit, so a new entry is
    /// in the pictures by itself.</para>
    /// </summary>
    internal static class GuiMockSpaceRaceStates
    {
        private const int RectW = (int)SpaceRaceWindowUI.DefaultWindowWidth, RectH = 800;
        private const double DaySeconds = 21600;
        private const string Ranking = "ranking", Timeline = "timeline", Milestones = "milestones", Statistics = "statistics", Records = "records";
        private const string Own = "p2";

        internal static void Append(List<GuiMockState> into)
        {
            into.Add(New("spacerace.board.empty", Milestones, "A game nobody has shared anything of yet, two players.",
                new string[0], () => new RaceInputs().Player("p1", "Val", 0, 0).Player(Own, "Bill", 1, 1)));
            into.Add(New("spacerace.board.opening-tie", Milestones,
                "Three of four players reach space in the same second and share the first.",
                new string[0], OpeningDay));
            into.Add(New("spacerace.board.mid-race", Milestones,
                "A race under way: held, late and further dates, two on one day, and every reason for 0 points.",
                new[] { "ClaimStatus.Unverified", "ClaimStatus.BadDate", "ClaimStatus.NotCheckedHere", "ClaimStatus.CannotWatchHere",
                    "ClaimStatus.ToolMarked", "ClaimStatus.UncountedParts", "ClaimStatus.AfterSaveMark", "ClaimStatus.NotInOrbit" },
                MidRace));
            into.Add(New("spacerace.board.season", Milestones, "The race of the pictures of the two other tabs.",
                new string[0], Season));
            into.Add(New("spacerace.board.after-the-end", Milestones,
                "A race with no retakes after its end: a retake, one that cannot be checked, dates that came late, and one first shared after the end.",
                new[] { "ClaimStatus.SeenFirst", "ClaimStatus.HistoryIncomplete", "ClaimStatus.AfterTheEnd", "ClaimStatus.ArrivedLate" }, AfterTheEnd));
            into.Add(New("spacerace.board.words", Milestones,
                "After the end: dates with 0 points and after the end, and a player each with other settings, changed files and not scoring.",
                new[] { "ClaimStatus.ToolMarked", "ClaimStatus.AfterTheEnd" }, Words));
            into.Add(New("spacerace.board.narrow", Milestones, "The same in the narrowest window: the time of day goes, the words stay.",
                new[] { "ClaimStatus.ToolMarked", "ClaimStatus.AfterTheEnd" }, Words, SpaceRaceWindowUI.MinWindowWidth, 520));
            into.Add(New("spacerace.board.numbers", Milestones, "The milestones that bring no points stand with the others of their world.",
                new string[0], () => Numbers().Ends()));
            into.Add(New("spacerace.board.joint-lead", Milestones, "Two players with the same points.",
                new string[0], JointLead));
            into.Add(New("spacerace.ranking.alone", Ranking, "One player who has nothing yet, and three free places.",
                new string[0], Alone));
            into.Add(New("spacerace.ranking.joined", Ranking, "Three players, one of whom has joined and synced nothing yet.",
                new string[0], Joined));
            into.Add(New("spacerace.ranking.mid-race", Ranking,
                "A race under way by points: every place, a date without points, one after the own day, and what to do next.",
                new string[0], Season));
            into.Add(New("spacerace.ranking.narrow", Ranking, "The same race and wide names in the narrowest window, as a UI Scale of 2 leaves it.",
                new string[0], () => Season().Named("p3", "WWWWWWWW").Named("p4", "MMMMMMMM"), SpaceRaceWindowUI.MinWindowWidth, 520));
            into.Add(New("spacerace.ranking.final", Ranking, "The final score of a race with two winners, by points.",
                new string[0], FinalScore));
            into.Add(New("spacerace.ranking.second-stage", Ranking, "The second stage runs: ranked by the points gained in it, with the stage before it on top.",
                new string[0], SecondStage));
            into.Add(New("spacerace.ranking.fifth-stage", Ranking, "The fifth stage runs in the narrowest window: the stages before it.",
                new string[0], FifthStage, SpaceRaceWindowUI.MinWindowWidth, 520));
            into.Add(New("spacerace.ranking.second-stage-over", Ranking, "The score at the end of the second stage, which another player won than the first.",
                new string[0], () => SecondStage().Ends(true)));
            into.Add(New("spacerace.ranking.test-game", Ranking, "A test game, in which a cheated flight counts.",
                new string[0], () => JointLead().Cheated("p3").TestGame()));
            into.Add(New("spacerace.ranking.words", Ranking, "The words of dates and players in the columns, after the end.",
                new[] { "ClaimStatus.ToolMarked", "ClaimStatus.AfterTheEnd" }, Words));
            into.Add(New("spacerace.timeline.words", Timeline, "The same by game day.",
                new[] { "ClaimStatus.ToolMarked", "ClaimStatus.AfterTheEnd" }, Words));
            into.Add(New("spacerace.timeline.alone", Timeline, "One player who has flown nothing yet.",
                new string[0], Alone));
            into.Add(New("spacerace.timeline.mid-race", Timeline, "The race under way by game day, with its launches and what the others flew after the own day.",
                new string[0], Season));
            into.Add(New("spacerace.timeline.narrow", Timeline, "The same in the narrowest window.",
                new string[0], () => Season().At(Own, 62), SpaceRaceWindowUI.MinWindowWidth, 520));
            into.Add(New("spacerace.timeline.late", Timeline, "A late race: the days are folded by hundreds, and only the own ones are open.",
                new string[0], Late));
            AppendTable(into, Statistics);
            AppendTable(into, Records);
        }

        private static void AppendTable(List<GuiMockState> into, string tab)
        {
            string id = "spacerace." + tab + ".";
            into.Add(New(id + "empty", tab, "Two players, and nothing is counted yet.",
                new string[0], () => new RaceInputs().Player("p1", "Val", 0, 0).Player(Own, "Bill", 1, 1)));
            into.Add(New(id + "two", tab, "Two players, one of them with an older Parsek that shares no numbers, and two free places.",
                new string[0], () => new RaceInputs().Player("p1", "Val", 0, 0).Player(Own, "Bill", 1, 1).At("p1", 20).At(Own, 24)
                    .Launched("p1", "Flea", 1, 100, 9).On("p1", "ReachedSpace", 1, 420).Launched(Own, "Sparrow", 2, 100, 20).Numbers(Own, "Kerbin", "Mun"),
                isAllOpen: true));
            into.Add(New(id + "mid-race", tab, "Four players in a race under way, as the tab opens.",
                new string[0], Numbers));
            // Everything of the Statistics tab is open already.
            if (tab == Records)
                into.Add(New(id + "open", tab, "The same with every heading open.",
                    new string[0], Numbers, height: 1000, isAllOpen: true));
            into.Add(New(id + "after-the-end", tab, "The same after the end, with a flight flown since: this tab always shows how it stands now.",
                new string[0], () => Numbers(true).Ends(), isAllOpen: true));
            into.Add(New(id + "not-counting", tab, "A player whose Parsek counts by older rules, and one whose flight was flown with a cheat.",
                new string[0], () => NumbersOf(new RaceInputs().Player("p1", "Bob", 1, 0).Player(Own, "Ana", 0, 1).Player("p3", "Carol", 2, 2).EndsIn(new TimeSpan(12, 4, 30, 0)), "p1").Cheated("p3"),
                isAllOpen: true));
            into.Add(New(id + "narrow", tab, "Four players in the narrowest window, every heading open.",
                new string[0], Numbers, SpaceRaceWindowUI.MinWindowWidth, 520, true));
        }

        private static RaceInputs Numbers()
        {
            return Numbers(false);
        }

        private static RaceInputs Numbers(bool isFlownOn)
        {
            return NumbersOf(new RaceInputs().Player("p1", "Bob", 1, 0).Player(Own, "Ana", 0, 1).Player("p3", "Carol", 2, 2).Player("p4", "Jebediah", 3, 3)
                .EndsIn(new TimeSpan(12, 4, 30, 0)), null, isFlownOn);
        }

        /// <param name="older">The player whose numbers are of older rules; null for none.</param>
        private static RaceInputs NumbersOf(RaceInputs race, string older, bool isFlownOn = false)
        {
            race.At("p1", 640).At(Own, 612).At("p3", 455)
                .Launched("p1", "Mountaineer", 1, 100, 90).On("p1", "ReachedSpace", 1, 220).On("p1", "Kerbin/Orbit", 1, 1200).On("p1", "Mun/Flyby", 5, 300)
                .Launched("p1", "Tanker 2", 300, 100, 600)
                .Launched(Own, "Mule", 1, 200, 200).On(Own, "ReachedSpace", 1, 760).On(Own, "Kerbin/Spacewalk", 2, 11050).On(Own, "Mun/Flyby", 6, 300)
                .Launched(Own, "The Ship with the Longest Name of Them All", 210, 100, 610)
                .Launched("p3", "Nautilus", 4, 100, 400).On("p3", "ReachedSpace", 4, 400);
            if (isFlownOn)
                race.Launched("p1", "Encore", 625, 100, 638);
            race.Numbers("p1", older == "p1", "Kerbin", "Mun", "Duna").Numbers(Own, "Kerbin", "Mun", "Minmus").Numbers("p3", "Kerbin", "Mun");
            return race.Has("p4") ? race.At("p4", 590).Launched("p4", "Peak Two", 2, 100, 580).On("p4", "ReachedSpace", 2, 900).Numbers("p4", "Kerbin", "Duna") : race;
        }

        private static GuiMockState New(string id, string tab, string note, string[] covers, Func<RaceInputs> build,
            float width = RectW, float height = RectH, bool isAllOpen = false)
        {
            return new GuiMockState
            {
                Id = id,
                Window = GuiMockSession.SpaceRaceWindow,
                Tab = tab,
                RectW = (int)width,
                RectH = (int)height,
                Covers = covers,
                Note = note,
                Build = () =>
                {
                    RaceInputs race = build();
                    return new GuiMockPayload
                    {
                        Window = GuiMockSession.SpaceRaceWindow,
                        SpaceRace = new GuiMockSpaceRace { Title = race.Title, View = race.View(), IsNarrow = width < SpaceRaceWindowUI.DefaultWindowWidth, IsAllOpen = isAllOpen },
                    };
                },
            };
        }

        private static RaceInputs FourPlayers()
        {
            return new RaceInputs().Player("p1", "Val", 0, 0).Player(Own, "Bill", 1, 1)
                .Player("p3", "Jebediah", 2, 2).Player("p4", "Bob", 3, 3);
        }

        private static RaceInputs Alone()
        {
            return new RaceInputs().Player(Own, "Bill", 1, 1).At(Own, 1.5);
        }

        private static RaceInputs Joined()
        {
            return new RaceInputs().Player("p1", "Val", 0, 0).Player(Own, "Bill", 1, 1).Player("p3", "Jebediah", 2, 2, false)
                .At("p1", 4.5).At(Own, 3.2)
                .Launched("p1", "Flea", 1, 100, 4).On("p1", "ReachedSpace", 1, 420)
                .Launched(Own, "Sparrow", 2, 100, 3).On(Own, "ReachedSpace", 2, 520).On(Own, "Kerbin/Orbit", 2, 900);
        }

        /// <summary>The race of the sketch the window was built from (owner, 2026-12-26).</summary>
        private static RaceInputs Season()
        {
            return new RaceInputs().Player("p1", "Bob", 1, 0).Player(Own, "Ana", 0, 1).Player("p3", "Carol", 2, 2).Player("p4", "Jebediah", 3, 3)
                .EndsIn(new TimeSpan(12, 4, 30, 0)).At("p1", 64).At(Own, 61).At("p3", 45).At("p4", 301)
                .Launched("p1", "Flea 1", 1, 100, 1).On("p1", "ReachedSpace", 1, 420)
                .Launched(Own, "Sparrow", 3, 100, 3).On(Own, "ReachedSpace", 3, 400).On(Own, "Kerbin/Orbit", 3, 900).On(Own, "Kerbin/ReturnFromOrbit", 3, 9000)
                .Launched("p4", "Dart", 4, 100, 4).On("p4", "ReachedSpace", 4, 400).On("p4", "Kerbin/Orbit", 4, 900).On("p4", "Kerbin/ReturnFromOrbit", 4, 9000)
                .Launched(Own, "Sparrow 2", 5, 100, 5).On(Own, "Kerbin/Spacewalk", 5, 2000)
                .Launched("p1", "Flea 2", 6, 100, 6).On("p1", "Kerbin/Orbit", 6, 900).On("p1", "Kerbin/ReturnFromOrbit", 6, 9000)
                .Launched("p3", "Minty", 9, 100, 9).On("p3", "ReachedSpace", 9, 400).On("p3", "Kerbin/Orbit", 9, 900)
                .Launched(Own, "Magpie", 12, 100, 14).On(Own, "Mun/Flyby", 14, 2000).On(Own, "Mun/Orbit", 14, 4000)
                .Launched("p1", "Grasshopper", 17, 100, 20).On("p1", "Mun/Flyby", 18, 2000).On("p1", "Mun/Orbit", 18, 4000)
                .On("p1", "Mun/Landing", 19, 3000).On("p1", "Mun/SurfaceEVA", 19, 3600)
                .On("p1", "Mun/ReturnFromOrbit", 20, 9000).On("p1", "Mun/ReturnFromSurface", 20, 9000)
                .Launched("p1", "Tug", 21, 100, 21).On("p1", "Kerbin/Rendezvous", 21, 4000).On("p1", "Kerbin/Docking", 21, 5000, true)
                .Launched("p3", "Old Goat", 22, 100, 22).On("p3", "Kerbin/Spacewalk", 22, 900).Cheated("p3")
                .Launched(Own, "Heron", 31, 100, 33).On(Own, "Mun/Landing", 33, 3000)
                .Launched(Own, "Wren", 35, 100, 38).On(Own, "Minmus/Flyby", 38, 3000)
                .Launched("p3", "Minty 2", 36, 100, 42).On("p3", "Minmus/Flyby", 41, 3000).On("p3", "Minmus/Orbit", 41, 5000)
                .On("p3", "Minmus/Landing", 42, 3000).On("p3", "Minmus/SurfaceEVA", 42, 3600)
                .Launched("p1", "Ladder 1", 64, 100, 64)
                .Launched("p4", "Long Shot", 180, 100, 296).On("p4", "Duna/Flyby", 296, 3000);
        }

        private static RaceInputs Late()
        {
            RaceInputs race = Season().At("p1", 548).At(Own, 412).At("p3", 506).At("p4", 1311)
                .Launched("p1", "Red Dot", 231, 100, 296).On("p1", "Duna/Orbit", 293, 3000).On("p1", "Duna/Landing", 296, 3000)
                .Launched(Own, "Crane", 150, 100, 248).On(Own, "Eve/Flyby", 245, 3000).On(Own, "Eve/Orbit", 245, 9000)
                .Launched("p4", "Deep One", 330, 100, 450).On("p4", "Moho/Flyby", 450, 3000)
                .Launched("p3", "Sage", 200, 100, 500).On("p3", "Dres/ReturnFromOrbit", 500, 3000).On("p3", "Dres/ReturnFromSurface", 500, 3000)
                .Launched("p4", "Tall Tale", 420, 100, 1296).On("p4", "Vall/Flyby", 1290, 3000).On("p4", "Vall/Landing", 1296, 3000);
            // Flights that brought nothing, enough of them to fold the days.
            for (int i = 0; i < 26; i++)
            {
                race.Launched("p1", "Hopper " + (i + 1), 70 + i * 18, 200, 70 + i * 18).Launched(Own, "Finch " + (i + 1), 66 + i * 13, 300, 66 + i * 13)
                    .Launched("p3", "Clove " + (i + 1), 47 + i * 17, 400, 47 + i * 17).Launched("p4", "Probe " + (i + 1), 303 + i * 19, 500, 303 + i * 19);
            }
            return race;
        }

        private static RaceInputs OpeningDay()
        {
            return FourPlayers().At("p1", 1.2).At(Own, 1.1).At("p3", 1.1).At("p4", 1.3)
                .Reached("p1", "ReachedSpace", 1, 420.1).Reached(Own, "ReachedSpace", 1, 420.4)
                .Reached("p3", "ReachedSpace", 1, 420.9).Reached("p4", "ReachedSpace", 1, 433)
                .Reached("p1", "Kerbin/Orbit", 1, 900);
        }

        private static RaceInputs MidRace()
        {
            return FourPlayers().EndsIn(new TimeSpan(12, 4, 30, 0)).At("p1", 61.4).At(Own, 34.2).At("p3", 48).At("p4", 20.5)
                .Reached("p1", "ReachedSpace", 1, 420).Reached(Own, "ReachedSpace", 1, 401).Reached("p3", "ReachedSpace", 2, 380)
                .Reached("p1", "Kerbin/Orbit", 2, 900).Reached(Own, "Kerbin/Orbit", 4, 880)
                .Reached("p1", "Kerbin/Spacewalk", 3, 2000).Docked("p1", 9, 3000).Docked("p3", 6, 1500, onGround: true)
                .Reached("p1", "Mun/Flyby", 11, 6000).Reached("p3", "Mun/Flyby", 11, 5000).Reached("p4", "Mun/Flyby", 15, 100)
                .Reached("p1", "Mun/Orbit", 11, 9000).Reached("p1", "Mun/Orbit", 30, 9000).Reached("p1", "Mun/Orbit", 44, 9000)
                .Reached("p3", "Mun/Landing", 31, 8045).Claimed("p1", "Mun/Landing", 28, 100)
                .Reached("p3", "Mun/FlagPlant", 31, 9100).Claimed("p4", "Kerbin/Orbit", double.PositiveInfinity, 0)
                .Newer("p4").HereWithout("Minmus").Reached("p1", "Minmus/Flyby", 52, 1200).Reached("p1", "Minmus/Orbit", 53, 1200)
                .Reached("p3", "Kerbin/Orbit", 1, 7000).Cheated("p3").WithMod("p3", "MechJeb2")
                .Reached(Own, "Mun/Flyby", 20, 500).WithPart(Own, "mod.engine")
                .Reached(Own, "Mun/Orbit", 33, 700).SaveMarked(Own, 32).Differs("p1", RaceDisclosure.DiffersInTree)
                .Lists("LV-X2 Engine", "Mk5 Pod", "Big Tank");
        }

        private static RaceInputs AfterTheEnd()
        {
            return FourPlayers().At("p1", 61.4).At(Own, 34.2).At("p3", 48).At("p4", 20.5)
                .Reached("p1", "Mun/Landing", 40, 9000).Reached("p3", "Mun/Orbit", 12, 700)
                .NextShare().OwnKnows("p1").Reached(Own, "Mun/Landing", 31, 8000).Reached("p4", "Mun/Flyby", 14, 2000)
                .Reached("p3", "Mun/Flyby", 13, 600).Ends().CameLate("p3")
                .NextShare().Reached("p1", "Kerbin/Orbit", 2, 900);
        }

        private static RaceInputs Words()
        {
            return new RaceInputs().Player("p1", "Val", 0, 0).Player(Own, "Bill", 1, 1).Player("p3", "Bob", 2, 2).Player("p4", "Jeb", 3, 3)
                .At("p1", 14).At(Own, 13).At("p3", 12).At("p4", 11)
                .Launched("p1", "Flea", 1, 100, 1).On("p1", "ReachedSpace", 1, 420)
                .Launched(Own, "Sparrow", 1, 90, 1).On(Own, "ReachedSpace", 1, 400)
                .Launched("p3", "Minty", 3, 100, 3).On("p3", "ReachedSpace", 3, 400).On("p3", "Kerbin/Orbit", 3, 900).Cheated("p3")
                .Launched("p4", "Dart", 5, 100, 5).On("p4", "Kerbin/Orbit", 5, 900)
                .WithSetting("p1", "ReentryHeatScale").FilesChanged("p3").Differs("p4", RaceDisclosure.DiffersInTree)
                .Ends().NextShare()
                .Launched("p1", "Grasshopper", 9, 100, 11).On("p1", "Kerbin/Spacewalk", 9, 2000).On("p1", "Mun/Flyby", 10, 2000).On("p1", "Mun/Orbit", 10, 4000)
                .Launched(Own, "Magpie", 12, 100, 13).On(Own, "Mun/Flyby", 13, 2000);
        }

        private static RaceInputs FinalScore()
        {
            return JointLead().Ends(true).NextShare().Reached("p4", "Mun/Flyby", 14, 2000);
        }

        private static RaceInputs SecondStage()
        {
            return JointLead().StageOver(40).NextShare().EndsIn(new TimeSpan(12, 4, 30, 0)).At("p4", 120)
                .Reached("p4", "Mun/Flyby", 14, 2000).Reached("p4", "Mun/Orbit", 14, 9000).Reached(Own, "Mun/Orbit", 31, 100);
        }

        private static RaceInputs FifthStage()
        {
            return JointLead().StageOver(100).NextShare().Reached("p4", "Mun/Flyby", 14, 2000).StageOver(80).NextShare().StageOver(60).NextShare()
                .Reached("p1", "Mun/Landing", 60, 100).StageOver(40).NextShare().Reached("p3", "Minmus/Flyby", 80, 100).StageOver(20).NextShare()
                .Reached(Own, "Minmus/Orbit", 90, 100).EndsIn(new TimeSpan(12, 4, 30, 0));
        }

        private static RaceInputs JointLead()
        {
            return FourPlayers().At("p1", 100).At(Own, 100).At("p3", 90).At("p4", 85)
                .Reached("p1", "Mun/Orbit", 20, 100).Reached("p1", "ReachedSpace", 1, 500)
                .Reached(Own, "Kerbin/Rendezvous", 30, 100).Docked(Own, 30, 900).Reached(Own, "Kerbin/Spacewalk", 30, 1500)
                .Reached("p3", "Kerbin/Orbit", 3, 100);
        }

        /// <summary>The standings of a race under construction, and the one call that turns them into what the window draws.</summary>
        internal sealed class RaceInputs
        {
            private readonly List<Standing> standings = new List<Standing>();
            private readonly Dictionary<string, Standing> beforeEnd = new Dictionary<string, Standing>();
            private readonly List<KeyValuePair<DateTime, List<Standing>>> stages = new List<KeyValuePair<DateTime, List<Standing>>>();
            private readonly HashSet<string> unsynced = new HashSet<string>();
            private readonly HashSet<string> changed = new HashSet<string>();
            private Standing ownOlder;
            private const string Proof = "proof";
            private DateTime? end;
            private bool showFinal;
            private string late;
            private readonly ConfigNode difficulty = new ConfigNode();
            private string[] bodies;
            private string[] uncountedInstalled = new string[0];
            private bool testGame;
            private int flights;

            internal string Title => testGame ? "Mock race - Test game" : "Mock race";

            /// <param name="synced">The player has shared something.</param>
            internal RaceInputs Player(string id, string name, int look, int site, bool synced = true)
            {
                if (!synced)
                    unsynced.Add(id);
                standings.Add(new Standing
                {
                    PlayerId = id, Seq = 1, FormatClass = RaceFormatClass.Current,
                    ExportedRealTime = DateTime.UtcNow.AddHours(-1 - standings.Count * 30),
                    Look = new StandingLook { DisplayName = name, Look = look, SiteSlot = site },
                });
                return this;
            }

            internal RaceInputs Named(string player, string name)
            {
                StandingLook look = Of(player).Look;
                look.DisplayName = name;
                Of(player).Look = look;
                return this;
            }

            /// <summary>How far the player's own game is, in days.</summary>
            internal RaceInputs At(string player, double day)
            {
                Of(player).FrontierUT = day * DaySeconds;
                return this;
            }

            /// <summary>A date with a shared flight that shows it.</summary>
            internal RaceInputs Reached(string player, string milestone, int day, double secondOfDay)
            {
                double ut = (day - 1) * DaySeconds + secondOfDay;
                string id = "flight" + ++flights;
                Of(player).Recordings.Add(new StandingRecording { Id = id, TreeId = id, StartUT = ut - 300, EndUT = ut + 3000 });
                return Add(player, milestone, ut, id);
            }

            /// <summary>A flight from a launch to the end of a day.</summary>
            internal RaceInputs Launched(string player, string ship, int day, double secondOfDay, int lastDay)
            {
                string id = "flight" + ++flights;
                Of(player).Recordings.Add(new StandingRecording
                {
                    Id = id, TreeId = id, StartUT = (day - 1) * DaySeconds + secondOfDay, EndUT = lastDay * DaySeconds - 1, LaunchSite = "Launch Pad",
                });
                Of(player).VesselNames[id] = ship;
                return this;
            }

            internal bool Has(string player)
            {
                return standings.Exists(s => s.PlayerId == player);
            }

            internal RaceInputs Numbers(string player, params string[] worlds)
            {
                return Numbers(player, false, worlds);
            }

            /// <summary>
            /// A number of the player for the entries of the table, each on one of the flights so far: for an entry of a world on these
            /// worlds, for one with names of two resources and of stored parts. Now and then there is none.
            /// </summary>
            internal RaceInputs Numbers(string player, bool byOlderRules, params string[] worlds)
            {
                foreach (StatEntry entry in StatTable.Entries)
                {
                    IEnumerable<string> names = entry.Names != null ? new[] { "LiquidFuel", "Oxidizer", FlightHandover.StoredParts }
                        : entry.ForWorld == null ? new string[] { null }
                        : StatWorld.AllOf((RaceContentTable)null).Where(w => Array.IndexOf(worlds, w.Name) >= 0 && entry.ForWorld(w)).Select(w => w.Name);
                    foreach (string name in names)
                        AddNumber(Of(player), entry, name, byOlderRules);
                }
                return this;
            }

            private static void AddNumber(Standing standing, StatEntry entry, string name, bool byOlderRules)
            {
                string row = entry.RowId(name);
                // The same picture each time.
                uint chance = 2166136261;
                foreach (char c in row + standing.PlayerId + standing.Recordings.Count.ToString(CultureInfo.InvariantCulture) + byOlderRules)
                    chance = (chance ^ c) * 16777619;
                chance ^= chance >> 13;
                if (chance % 4 == 0 && !entry.IsTotal)
                    return;
                StandingRecording flight = standing.Recordings[(int)(chance / 4 % (uint)standing.Recordings.Count)];
                double share = chance / 64 % 1000 / 1000.0, ut = Math.Floor(flight.StartUT + 200 + share * (flight.EndUT - flight.StartUT - 400));
                double value = entry.Unit == StatUnit.Date ? ut : entry.IsTotal && chance % 4 == 0 ? 0 : LowOf(entry.Unit) * Math.Pow(HighOf(entry.Unit) / LowOf(entry.Unit), share);
                standing.Stats.Add(new StandingStat
                {
                    Id = row, RuleNumber = entry.RuleNumber - (byOlderRules ? 1 : 0), Value = StatUnits.Round(entry.Unit, value, GameCalendar.StockKerbin),
                    UT = entry.IsTotal ? double.NaN : ut, RecordingId = entry.IsTotal ? null : flight.Id,
                });
            }

            private static double LowOf(StatUnit unit)
            {
                return unit == StatUnit.Mass ? 0.5 : unit == StatUnit.Funds ? 8000 : unit == StatUnit.Duration ? 300 : unit == StatUnit.Distance ? 20 : 2;
            }

            private static double HighOf(StatUnit unit)
            {
                return unit == StatUnit.Count ? 14 : unit == StatUnit.Percent ? 100 : unit == StatUnit.GForce ? 30 : unit == StatUnit.Gravity ? 20
                    : unit == StatUnit.Distance ? 900000 : unit == StatUnit.Duration ? 2000000 : unit == StatUnit.Funds ? 2500000 : 3000;
            }

            /// <summary>A date of the player's flight launched last.</summary>
            internal RaceInputs On(string player, string milestone, int day, double secondOfDay, bool inOrbit = false)
            {
                List<StandingRecording> flown = Of(player).Recordings;
                Add(player, milestone, (day - 1) * DaySeconds + secondOfDay, flown[flown.Count - 1].Id);
                return inOrbit ? InOrbit(player) : this;
            }

            /// <summary>The player's last date is a docking in orbit.</summary>
            private RaceInputs InOrbit(string player)
            {
                List<StandingMilestone> dates = Of(player).Milestones;
                StandingMilestone date = dates[dates.Count - 1];
                date.InOrbit = true;
                dates[dates.Count - 1] = date;
                return this;
            }

            /// <summary>Cheats and the debug menu are part of the game.</summary>
            internal RaceInputs TestGame()
            {
                testGame = true;
                return this;
            }

            internal RaceInputs Docked(string player, int day, double secondOfDay, bool onGround = false)
            {
                Reached(player, "Kerbin/Docking", day, secondOfDay);
                return onGround ? this : InOrbit(player);
            }

            /// <summary>The player's last flight was flown with a cheat.</summary>
            internal RaceInputs Cheated(string player)
            {
                StandingRecording last = Of(player).Recordings[Of(player).Recordings.Count - 1];
                last.Tools.Add(new StandingMark { MarkKind = "CheatOption", UT = last.StartUT });
                return this;
            }

            /// <summary>The player's game has a mod that the race was not made with.</summary>
            internal RaceInputs WithMod(string player, string mod)
            {
                var mods = new ConfigNode("MOD_LIST");
                mods.AddNode("MOD").AddValue("id", mod);
                Of(player).Game.Mods = mods;
                return this;
            }

            /// <summary>The player's last flight had a part that does not count.</summary>
            internal RaceInputs WithPart(string player, string part)
            {
                StandingRecording last = Of(player).Recordings[Of(player).Recordings.Count - 1];
                last.Uncounted.Add(new StandingMark { MarkKind = UncountedPathWalk.WhyOutside, Detail = part, UT = last.StartUT });
                return this;
            }

            /// <summary>Nothing from this day on scores.</summary>
            internal RaceInputs SaveMarked(string player, int day)
            {
                Of(player).SaveMarks.Add(new StandingMark
                    { MarkKind = SpaceRaceText.ResearchMark, Detail = "node", UT = (day - 1) * DaySeconds });
                return this;
            }

            /// <summary>The player's install is not the race's.</summary>
            internal RaceInputs Differs(string player, string what)
            {
                Of(player).Game.ContentDiffers = what;
                return this;
            }

            /// <summary>The player has another value than the race for one of <see cref="RaceDifficulty.Keys"/>.</summary>
            internal RaceInputs WithSetting(string player, string key)
            {
                var own = new ConfigNode();
                own.AddValue(key, "other");
                difficulty.SetValue(key, "the race's", true);
                Of(player).Game.Difficulty = own;
                return this;
            }

            /// <summary>Files in the player's folder are not what this PC had seen there.</summary>
            internal RaceInputs FilesChanged(string player)
            {
                changed.Add(player);
                return this;
            }

            /// <summary>The installed parts that do not count.</summary>
            internal RaceInputs Lists(params string[] titles)
            {
                uncountedInstalled = titles;
                return this;
            }

            /// <summary>A date without a flight.</summary>
            internal RaceInputs Claimed(string player, string milestone, double day, double secondOfDay)
            {
                return Add(player, milestone, (day - 1) * DaySeconds + secondOfDay, "");
            }

            /// <summary>The player shared with a newer Parsek.</summary>
            internal RaceInputs Newer(string player)
            {
                Of(player).FormatClass = RaceFormatClass.Newer;
                return this;
            }

            /// <summary>What follows is first shared in everybody's next standing.</summary>
            internal RaceInputs NextShare()
            {
                foreach (Standing s in standings)
                    s.Seq++;
                return this;
            }

            /// <summary>A race with no retakes, in which the own standing of now was written with the rival's one before it known.</summary>
            internal RaceInputs OwnKnows(string rival)
            {
                ownOlder = new Standing { PlayerId = Own, Seq = Of(Own).Seq };
                ownOlder.Seen[rival] = Of(Own).Seen[rival] = Of(rival).Seq - 1;
                return this;
            }

            /// <summary>The race goes on for so much real time.</summary>
            internal RaceInputs EndsIn(TimeSpan left)
            {
                end = DateTime.UtcNow + left;
                return this;
            }

            /// <summary>A stage ended so many days ago with the standings of now, and somebody went on from it.</summary>
            internal RaceInputs StageOver(int daysAgo)
            {
                stages.Add(new KeyValuePair<DateTime, List<Standing>>(DateTime.UtcNow.AddDays(-daysAgo), standings.ConvertAll(Copy)));
                return this;
            }

            private List<StageRow> Extensions()
            {
                var rows = new List<StageRow>();
                for (int i = 0; i < stages.Count; i++)
                {
                    var row = new StageRow { From = stages[i].Key, To = i + 1 < stages.Count ? stages[i + 1].Key : end.Value, MadeAt = stages[i].Key, By = Own };
                    foreach (Standing counted in stages[i].Value)
                        row.Counted[counted.PlayerId] = new CountingShare { Seq = counted.Seq, Proof = Proof };
                    rows.Add(row);
                }
                return rows;
            }

            /// <summary>What counted at the end of a stage.</summary>
            private Standing KeptOf(string player, int seq)
            {
                foreach (KeyValuePair<DateTime, List<Standing>> stage in stages)
                {
                    Standing kept = stage.Value.Find(s => s.PlayerId == player && s.Seq == seq);
                    if (kept != null)
                        return kept;
                }
                return null;
            }

            private static Standing Copy(Standing s)
            {
                var then = new Standing
                {
                    PlayerId = s.PlayerId, Seq = s.Seq, FormatClass = s.FormatClass, ExportedRealTime = s.ExportedRealTime,
                    Look = s.Look, FrontierUT = s.FrontierUT,
                };
                then.Recordings.AddRange(s.Recordings);
                foreach (string flight in s.VesselNames.Keys)
                    then.VesselNames[flight] = s.VesselNames[flight];
                then.Milestones.AddRange(s.Milestones);
                then.Stats.AddRange(s.Stats);
                foreach (string rival in s.Seen.Keys)
                    then.Seen[rival] = s.Seen[rival];
                return then;
            }

            /// <summary>The race is over, and the standings of now are the ones that count.</summary>
            /// <param name="show">The window shows them, not what comes after.</param>
            internal RaceInputs Ends(bool show = false)
            {
                showFinal = show;
                end = DateTime.UtcNow.AddHours(-3);
                foreach (Standing s in standings)
                {
                    beforeEnd[s.PlayerId] = Copy(s);
                    s.Counts = new StandingCounts { At = end.Value, Share = new CountingShare { Seq = s.Seq, Proof = Proof } };
                }
                return this;
            }

            /// <summary>The rival's standing that counts got here only after the end.</summary>
            internal RaceInputs CameLate(string player)
            {
                late = player;
                return this;
            }

            /// <summary>The local game lacks a body.</summary>
            internal RaceInputs HereWithout(string body)
            {
                bodies = Array.FindAll(new[] { "Kerbin", "Mun", "Minmus" }, b => b != body);
                return this;
            }

            internal SpaceRaceView View()
            {
                var rivals = new List<RivalStandingVerdict>();
                foreach (Standing s in standings)
                {
                    if (s.PlayerId != Own)
                        rivals.Add(new RivalStandingVerdict
                        {
                            PlayerId = s.PlayerId, Shared = unsynced.Contains(s.PlayerId) ? null : s, Manifest = AtJoin(s), BeforeEnd = AtTheEnd(s.PlayerId), Kept = seq => KeptOf(s.PlayerId, seq), ProofOf = _ => Proof,
                            Marks = changed.Contains(s.PlayerId) ? new List<string> { "changed" } : null,
                            SeenFrom = seq => s.PlayerId == late && seq == AtTheEnd(late).Seq ? end + new TimeSpan(2, 0, 0) : null,
                        });
                }
                Standing own = Of(Own);
                var race = new RaceManifest
                {
                    LadderId = RaceFormat.LadderStandard1,
                    ModList = new ConfigNode(),
                    Difficulty = difficulty,
                    Calendar = RaceCalendar.Write(GameCalendar.StockKerbin),
                    SiteTableId = RaceFormat.SiteTableKerbinEquator1,
                    NoRetakes = ownOlder != null,
                    TestGame = testGame,
                    EndRealTime = end,
                };
                List<RacePlayerRecord> players = RacePlayerRecords.Build(rivals, Own, own.Look, own, AtTheEnd(Own),
                    seq => ownOlder != null && ownOlder.Seq == seq ? ownOlder : KeptOf(Own, seq), _ => Proof);
                RaceBoard board = RaceBoard.Compute(race, players, bodies);
                if (stages.Count > 0)
                    race.EndRealTime = stages[0].Key;
                var said = new Standing { PlayerId = Own };
                said.Stages.AddRange(Extensions());
                RaceStages ends = RaceStages.Of(race.EndRealTime, new[] { said });
                List<RaceFinal> finals = RaceFinal.ComputeAll(race, ends, players, bodies, DateTime.UtcNow);
                bool isOver = finals.Count == ends.CurrentStage;
                if (isOver)
                    RaceFinal.NoteShares(board, end);
                SpaceRaceView view = RaceBoardPresentation.Build(board, race, Own, player => player != "p4", finals, ends.CurrentEnd,
                    isOver && !showFinal ? 0 : (int?)null, StatBoard.Compute(race, players));
                view.UncountedInstalled = uncountedInstalled;
                return view;
            }

            private static PlayerManifest AtJoin(Standing s)
            {
                return new PlayerManifest(s.PlayerId, s.Look.DisplayName, s.Look.Look, s.Look.SiteSlot, DateTime.UtcNow);
            }

            private Standing AtTheEnd(string player)
            {
                Standing standing;
                beforeEnd.TryGetValue(player, out standing);
                return standing;
            }

            private RaceInputs Add(string player, string milestone, double ut, string flight)
            {
                Of(player).Milestones.Add(new StandingMilestone { MilestoneId = milestone, UT = ut, RecordingId = flight, Since = Of(player).Seq });
                return this;
            }

            private Standing Of(string player)
            {
                return standings.Find(s => s.PlayerId == player);
            }
        }
    }
}
