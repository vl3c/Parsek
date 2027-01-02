using System.Collections;
using System.Collections.Generic;
using FinePrint;
using FinePrint.Utilities;
using KSPAchievements;
using Parsek.UI.Gallery;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Categories <c>SpaceRace</c> (Space Center) and <c>SpaceRaceFlight</c>: the race's board against
    /// the live game, and the Space Race window drawn in it.
    /// </summary>
    public class SpaceRaceInGameTests
    {
        private const string Tag = "SpaceRaceInGame", LockId = "Parsek_SpaceRaceWindow";
        private const int MaxWaitFrames = 120;

        /// <summary>
        /// The ladder names stock's milestones by text, and only a running game holds the tree they come
        /// from: a misspelt one would score nothing and say nothing. The same game says what stock pays for
        /// each (design 7.9), with its own configs and bodies. Needs no race save.
        /// </summary>
        [InGameTest(Category = "SpaceRace", Scene = GameScenes.SPACECENTER,
            Description = "R4-02, R7-04: every milestone id of the ladder standard-1 is one stock's progress tree gives a body of this game, under the id the ledger records it by, and its points are what stock pays for it; the steps of planets a mod adds too")]
        public void LadderMembersExistInStock()
        {
            InGameAssert.IsTrue(RaceLadder.IsKnown(RaceFormat.LadderStandard1), "the ladder new races get is not known");
            if (ProgressTracking.Instance == null)
            {
                InGameAssert.Skip("requires a save with stock's progress tracking");
                return;
            }

            var bodies = new HashSet<string>();
            var stock = new HashSet<string>();
            foreach (ProgressNode node in ProgressTracking.Instance.achievementTree)
            {
                stock.Add(GameStateRecorder.QualifyMilestoneId(node));
                var body = node as CelestialBodySubtree;
                if (body == null)
                    continue;
                bodies.Add(body.Body.name);
                foreach (ProgressNode step in body.Subtree)
                    stock.Add(GameStateRecorder.QualifyMilestoneId(step));
            }

            // What a game created here would have: the ladder, and the steps of the planets a mod adds.
            var here = new RaceContentTable();
            RaceWorldReading world = WorldValuesProbe.Read();
            foreach (KeyValuePair<string, string> body in ContentProbe.ReadBodies())
            {
                here.Bodies.Add(body.Key, body.Value);
                here.World.Planets.Add(body.Key, world.Planets[body.Key]);
                here.World.Places.Add(body.Key, world.Places[body.Key]);
            }
            List<LadderMilestone> added = LadderWorlds.Rows(here);
            var rows = new List<LadderMilestone>(LadderStandard1.Rows);
            rows.AddRange(added);
            // The ladder's points for one of KSP's own planets stay when a mod gives it another recovery value.
            RaceContentTable shipped;
            RaceContentTables.TryGet(RaceContentTables.CurrentId, out shipped);
            var changed = new SortedSet<string>(System.StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> body in shipped.Bodies)
            {
                string value;
                if (here.Bodies.TryGetValue(body.Key, out value) && value != body.Value)
                    changed.Add(body.Key);
            }

            var wrong = new List<string>();
            var absent = new SortedSet<string>(System.StringComparer.Ordinal);
            int found = 0;
            foreach (LadderMilestone row in rows)
            {
                foreach (string id in row.StockIds)
                {
                    string body = RaceLadder.BodyOf(row.Id);
                    if (stock.Contains(id))
                        found++;
                    else if (body != null && !bodies.Contains(body))
                        absent.Add(body);
                    else
                        wrong.Add(id);
                }
            }
            var otherPay = new List<string>();
            int paid = 0;
            foreach (LadderMilestone row in rows)
            {
                foreach (string id in row.StockIds)
                {
                    // Of the row: a point of interest's own id has no body in front.
                    CelestialBody body = BodyOf(row.Id);
                    if (!stock.Contains(id) || (row.Id.IndexOf('/') > 0 && (body == null || changed.Contains(body.name))))
                        continue;
                    paid++;
                    int points = PointsStockPays(id, body);
                    if (points != row.Points)
                        otherPay.Add(id + "=" + row.Points + " (stock " + points + ")");
                }
            }
            bool stockPay = StockPaysAsShipped();
            ParsekLog.Info(Tag, "LadderMembersExistInStock: rows=" + rows.Count
                + " found=" + found + " wrong=" + wrong.Count + " absentBodies=" + absent.Count
                + " paid=" + paid + " otherPay=" + otherPay.Count + " stockPay=" + (stockPay ? "true" : "false")
                + " added=" + added.Count + " changedBodies=" + changed.Count);
            foreach (LadderMilestone row in added)
                ParsekLog.Verbose(Tag, "LadderMembersExistInStock: added " + row.Id + "=" + row.Points);
            InGameAssert.AreEqual(0, wrong.Count, "ids stock does not have: " + string.Join(", ", wrong));
            // The ladder does not follow a mod that changes the payments, so there is nothing to compare with.
            if (!stockPay)
                InGameAssert.Skip("requires stock's own milestone payments; another mod changed them here");
            InGameAssert.AreEqual(0, otherPay.Count, "points that are not what stock pays: " + string.Join(", ", otherPay));
            // A planet pack may leave a body out; stock's own system has all of them.
            if (absent.Count > 0)
                InGameAssert.Skip("requires every body of the ladder; not in this game: " + string.Join(", ", absent));
        }

        private static CelestialBody BodyOf(string id)
        {
            string name = RaceLadder.BodyOf(id);
            return name == null ? null : FlightGlobals.Bodies.Find(b => b.name == name);
        }

        /// <summary>One for each 1,000 funds of a Career game on Normal, whose multiplier of what one earns is 1.</summary>
        private static int PointsStockPays(string id, CelestialBody body)
        {
            float funds = ProgressUtilities.WorldFirstStandardReward(ProgressRewardType.PROGRESS, Currency.Funds, TypeOf(id), body);
            return Mathf.RoundToInt(funds / HighLogic.CurrentGame.Parameters.Career.FundsGainMultiplier / 1000f);
        }

        /// <summary>The numbers of stock's Contracts.cfg that the payments are made of.</summary>
        private static bool StockPaysAsShipped()
        {
            return Mathf.Approximately(ContractDefs.Progression.Funds.BaseReward, 80000f)
                && Mathf.Approximately(ContractDefs.Progression.PassiveBaseRatio, 0.2f)
                && Mathf.Approximately(ContractDefs.Progression.PassiveBodyRatio, 0.3f)
                && Mathf.Approximately(ContractDefs.Progression.OutlierMilestoneMultiplier, 1.5f);
        }

        /// <summary>The type each stock node awards itself under (decompiled <c>KSPAchievements</c>).</summary>
        private static ProgressType TypeOf(string id)
        {
            switch (id.StartsWith("POI", System.StringComparison.Ordinal) ? "POI" : id.Substring(id.IndexOf('/') + 1))
            {
                case "POI": return ProgressType.POINTOFINTEREST;
                case "KSCLanding":
                case "RunwayLanding":
                case "LaunchPadLanding": return ProgressType.STUNT;
                case "ReachedSpace": return ProgressType.REACHSPACE;
                case "Flyby": return ProgressType.FLYBY;
                case "Orbit": return ProgressType.ORBIT;
                case "Landing": return ProgressType.LANDING;
                case "Splashdown": return ProgressType.SPLASHDOWN;
                case "SurfaceEVA": return ProgressType.SURFACEEVA;
                case "FlagPlant": return ProgressType.FLAGPLANT;
                case "Spacewalk": return ProgressType.SPACEWALK;
                case "Rendezvous": return ProgressType.RENDEZVOUS;
                case "Docking": return ProgressType.DOCKING;
                case "ReturnFromOrbit": return ProgressType.ORBITRETURN;
                case "ReturnFromSurface": return ProgressType.LANDINGRETURN;
                default: throw new System.ArgumentException("no stock type for " + id, nameof(id));
            }
        }

        [InGameTest(Category = "SpaceRace", Scene = GameScenes.SPACECENTER,
            Description = "R4-13: in a race save at the Space Center the Space Race window opens, draws the running race and every sample board, and closes without leaving a lock")]
        public IEnumerator WindowDrawsAtTheSpaceCenter()
        {
            RaceTestContext.RequireSession();
            ParsekKSC host = Object.FindObjectOfType<ParsekKSC>();
            InGameAssert.IsTrue(host != null, "the Space Center has a Parsek host");
            bool shown = host.ShowUIForTesting;
            host.ShowUIForTesting = true;
            try
            {
                yield return OpenDrawClose("SPACECENTER");
            }
            finally
            {
                host.ShowUIForTesting = shown;
            }
        }

        [InGameTest(Category = "SpaceRaceFlight", Scene = GameScenes.FLIGHT,
            Description = "R4-13: in a race save in flight the Space Race window opens, draws the running race and every sample board, and closes without leaving a lock")]
        public IEnumerator WindowDrawsInFlight()
        {
            RaceSession session = RaceTestContext.RequireSession();
            // A flight works out no board of its own: this one came with it from the Space Center.
            InGameAssert.IsTrue(session.Runtime.Board != null, "the running race has a board in flight");
            ParsekFlight host = ParsekFlight.Instance;
            InGameAssert.IsTrue(host != null, "the flight has a Parsek host");
            bool shown = host.ShowUIForTesting;
            host.ShowUIForTesting = true;
            try
            {
                yield return OpenDrawClose("FLIGHT");
            }
            finally
            {
                host.ShowUIForTesting = shown;
            }
        }

        private static IEnumerator OpenDrawClose(string scene)
        {
            ParsekUI ui = ParsekUI.ActiveInstance;
            InGameAssert.IsTrue(ui != null, "the scene has the Parsek windows");
            SpaceRaceWindowUI window = ParsekWindowSet.Of(ui).GetSpaceRaceUI();
            int id = SpaceRaceWindowUI.WindowIdKey.GetHashCode();
            bool wasOpen = window.IsOpen;
            int wasTab = window.SelectedTabForTesting;
            Rect wasRect = window.WindowRectForTesting;
            int tabs = 0, boards = 0, dates = 0;
            var cuts = new List<string>();
            try
            {
                if (!wasOpen)
                    ui.ToggleSpaceRaceWindow();
                yield return Drawn(id, true, "the running race");
                foreach (SpaceRaceTab tab in System.Enum.GetValues(typeof(SpaceRaceTab)))
                {
                    window.SelectedTabForTesting = (int)tab;
                    yield return RaceSetupMenuTests.Frames(5);
                    InGameAssert.IsTrue(window.DatesDrawnForTesting >= 0, "the running race is drawn to its end on the tab " + tab);
                    tabs++;
                }
                foreach (GuiMockState state in GuiMockCatalogue.ForWindow(GuiMockSession.SpaceRaceWindow))
                {
                    GuiMockSpaceRace mock = state.Build().SpaceRace;
                    window.WindowRectForTesting = new Rect(20f, 20f, state.RectW, state.RectH);
                    window.SelectedTabForTesting = (int)System.Enum.Parse(typeof(SpaceRaceTab), state.Tab, true);
                    window.ShowGalleryView(mock.Title, mock.View, mock.IsAllOpen);
                    yield return RaceSetupMenuTests.Frames(5);
                    InGameAssert.IsTrue(window.IsOpen, state.Id + " stays open");
                    int drawn = window.DatesDrawnForTesting;
                    bool isNumbers = window.SelectedTabForTesting == (int)SpaceRaceTab.Statistics || window.SelectedTabForTesting == (int)SpaceRaceTab.Records;
                    int toDraw = isNumbers ? mock.View.Players.FindAll(p => p.HasFlown).Count : mock.View.Dates.Count;
                    InGameAssert.IsTrue(toDraw == 0 ? drawn == 0 : drawn > 0, state.Id + " drew " + drawn + " of " + toDraw + " dates or players");
                    InGameAssert.IsTrue(Mathf.Abs(window.ColumnsOffForTesting) <= 0.5f,
                        state.Id + " has its columns " + window.ColumnsOffForTesting.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " px off their headers");
                    if (window.CutForTesting.Count > 0)
                        cuts.Add(state.Id + " cuts: " + string.Join(" | ", window.CutForTesting));
                    foreach (string word in GuiMockWitness.DateWordsOf(mock.View, state.Covers))
                        InGameAssert.IsTrue(window.DateWordsForTesting.Contains(word), state.Id + " shows the words '" + word + "' at no date");
                    foreach (RaceColumn column in RaceColumn.Of(mock.View))
                    {
                        RacePlayerBlock player = mock.View.Players[column.Player];
                        string name = window.SelectedTabForTesting == (int)SpaceRaceTab.Ranking ? SpaceRaceText.ColumnName(player, column.Rank)
                            : SpaceRaceText.Name(player), shown = window.NameDrawnForTesting(player) ?? "";
                        InGameAssert.IsTrue(shown == name || (shown.EndsWith("...") && shown.Length > 7 && name.StartsWith(shown.Substring(0, shown.Length - 3))),
                            state.Id + " shows '" + name + "' as '" + shown + "'");
                    }
                    boards++;
                    dates += drawn;
                }
                // After the last board, so that one flight names them all.
                InGameAssert.AreEqual(0, cuts.Count, string.Join("; ", cuts));
                window.ShowGalleryView(null, null);
                yield return Drawn(id, true, "the running race again");
                ui.ToggleSpaceRaceWindow();
                yield return Drawn(id, false, "the closed window");
                InGameAssert.IsTrue(InputLockManager.GetControlLock(LockId) == ControlTypes.None, "no lock is left");
            }
            finally
            {
                window.ShowGalleryView(null, null);
                window.SelectedTabForTesting = wasTab;
                window.WindowRectForTesting = wasRect;
                window.IsOpen = wasOpen;
            }
            ParsekLog.Info(Tag, "WindowDraws: scene=" + scene + " tabs=" + tabs + " boards=" + boards + " dates=" + dates + " closed=true");
        }

        private static IEnumerator Drawn(int id, bool wanted, string what)
        {
            for (int i = 0; i < MaxWaitFrames; i++)
            {
                yield return null;
                if (ParsekWindowFocus.WasDrawnRecently(id, Time.frameCount) == wanted)
                    yield break;
            }
            InGameAssert.Fail(what + (wanted ? " never drew" : " still draws"));
        }
    }
}
