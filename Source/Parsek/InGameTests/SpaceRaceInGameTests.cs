using System.Collections;
using System.Collections.Generic;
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
        /// from: a misspelt one would score nothing and say nothing. Needs no race save.
        /// </summary>
        [InGameTest(Category = "SpaceRace", Scene = GameScenes.SPACECENTER,
            Description = "R4-02: every milestone id of the ladder standard-1 is one stock's progress tree gives a body of this game, under the id the ledger records it by")]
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

            var wrong = new List<string>();
            var absent = new SortedSet<string>(System.StringComparer.Ordinal);
            int found = 0;
            foreach (LadderMilestone row in LadderStandard1.Rows)
            {
                foreach (string id in row.StockIds)
                {
                    int slash = id.IndexOf('/');
                    if (stock.Contains(id))
                        found++;
                    else if (slash > 0 && !bodies.Contains(id.Substring(0, slash)))
                        absent.Add(id.Substring(0, slash));
                    else
                        wrong.Add(id);
                }
            }
            ParsekLog.Info(Tag, "LadderMembersExistInStock: rows=" + LadderStandard1.Rows.Count
                + " found=" + found + " wrong=" + wrong.Count + " absentBodies=" + absent.Count);
            InGameAssert.AreEqual(0, wrong.Count, "ids stock does not have: " + string.Join(", ", wrong));
            // A planet pack may leave a body out; stock's own system has all of them.
            if (absent.Count > 0)
                InGameAssert.Skip("requires every body of the ladder; not in this game: " + string.Join(", ", absent));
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
            int boards = 0, dates = 0;
            try
            {
                if (!wasOpen)
                    ui.ToggleSpaceRaceWindow();
                yield return Drawn(id, true, "the running race");
                yield return RaceSetupMenuTests.Frames(5);
                InGameAssert.IsTrue(window.DatesDrawnForTesting >= 0, "the running race is drawn to its end");
                foreach (GuiMockState state in GuiMockCatalogue.ForWindow(GuiMockSession.SpaceRaceWindow))
                {
                    GuiMockSpaceRace mock = state.Build().SpaceRace;
                    window.WindowRectForTesting = new Rect(20f, 20f, state.RectW, state.RectH);
                    window.SelectedTabForTesting = (int)(state.Tab == "dates" ? SpaceRaceTab.Dates : SpaceRaceTab.Milestones);
                    window.ShowGalleryView(mock.Title, mock.View);
                    yield return RaceSetupMenuTests.Frames(5);
                    InGameAssert.IsTrue(window.IsOpen, state.Id + " stays open");
                    int drawn = window.DatesDrawnForTesting;
                    InGameAssert.IsTrue(mock.View.Dates.Count == 0 ? drawn == 0 : drawn > 0,
                        state.Id + " drew " + drawn + " of " + mock.View.Dates.Count + " dates");
                    InGameAssert.IsTrue(Mathf.Abs(window.ColumnsOffForTesting) <= 0.5f,
                        state.Id + " has its columns " + window.ColumnsOffForTesting.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " px off their headers");
                    InGameAssert.AreEqual(0, window.CutForTesting.Count, state.Id + " cuts: " + string.Join(" | ", window.CutForTesting));
                    foreach (RacePlayerBlock player in mock.View.Players)
                    {
                        string name = SpaceRaceText.HeaderName(player), shown = window.NameDrawnForTesting(player) ?? "";
                        InGameAssert.IsTrue(shown == name || (shown.EndsWith("...") && shown.Length > 7 && name.StartsWith(shown.Substring(0, shown.Length - 3))),
                            state.Id + " shows '" + name + "' as '" + shown + "'");
                    }
                    boards++;
                    dates += drawn;
                }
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
            ParsekLog.Info(Tag, "WindowDraws: scene=" + scene + " boards=" + boards + " dates=" + dates + " closed=true");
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
