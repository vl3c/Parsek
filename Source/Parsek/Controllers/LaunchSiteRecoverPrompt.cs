using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Asks, at the Space Center, about every real ship or kerbal that stands on a launch pad or a runway of
    /// the home world, one at a time: Recover or Fly (owner ruling 2027-01-02: "force the player to
    /// acknowledge and recover that vessel to clean up the pads and runway"). Rules and cases:
    /// docs/parsek-flight-recorder-design.md 13.1.
    ///
    /// <para>It asks on an ordinary arrival (<see cref="AsksOnArrival"/>). On a quiet one, a rewind's for one,
    /// it leaves the ships it finds alone until the next arrival and asks only about one that comes later in
    /// the same visit. Recover and Fly are stock's own, through the Space Center marker's two handlers
    /// (<c>KSCVesselMarkers.RecoverVessel</c> / <c>FlyVessel</c>, decompiled KSP 1.12.5), so the gates and the
    /// recovery scope Parsek puts on those hold here too.</para>
    ///
    /// <para>One instance per visit, ticked by <c>ParsekKSC.Update</c>; the running game is <see cref="LaunchSiteRecoverStage"/>.</para>
    /// </summary>
    internal sealed class LaunchSiteRecoverPrompt
    {
        internal const string Tag = "LaunchSiteAsk";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Stock recovers the ship of an in-flight Recover some 8 frames after the scene opens and
        /// builds the markers at 15; neither may still be to come.</summary>
        internal const int SettleFrames = 30;
        private const int ScanEveryFrames = 30;
        /// <summary>An answer that has changed nothing by now was refused.</summary>
        private const int AnswerFrames = 300;
        /// <summary>Stock's marker handlers are waited for no longer than this.</summary>
        internal const int MarkerHostFrames = 600;

        private const string WaitsForReFly = "re-fly", WaitsForRewatch = "rewatch";

        /// <summary>A ship to ask about.</summary>
        internal struct Ship
        {
            public uint Pid;
            public string Name;
            public LaunchSiteZoneHit Site;
        }

        /// <summary>What keeps the question back this frame.</summary>
        internal struct InTheWay
        {
            public bool ReFlyOrMergeJournal;
            public bool Rewatch;
            public bool OtherDialog;
            public bool RecoverySummary;
            public bool BuildingScreen;
            public bool NoMarkers;
        }

        // ----- the arrival: what OnLoad learned about the load that opened the scene -----

        private static LoadKind arrivalKind = LoadKind.Cold;
        private static string arrivalColdReason;
        private static GameScenes lastLoadScene = GameScenes.LOADING;
        private static bool arrivalFromEditor;

        /// <summary>Automation leaves ships on the runway and goes on: set once by the command seam when it is
        /// armed, and then the question comes only to a lane that asks for it. In every other visit the log names each ship
        /// it would have asked about (<see cref="TickHeld"/>).</summary>
        internal static bool HeldForAutomation;

        /// <summary>The seam's ExitToSpaceCenter asks for the question at the arrival it starts.</summary>
        internal static bool LaneWantsNextArrival;

        /// <summary>The visit under way, null outside the Space Center.</summary>
        internal static LaunchSiteRecoverPrompt Current { get; private set; }

        /// <summary>Every classified load passes here (<c>ParsekScenario.LogLoadClassification</c>).</summary>
        internal static void NoteLoad(GameScenes scene, LoadKind kind, string coldReason)
        {
            arrivalFromEditor = kind == LoadKind.InSessionOther && lastLoadScene == GameScenes.EDITOR;
            lastLoadScene = scene;
            arrivalKind = kind;
            arrivalColdReason = coldReason;
        }

        /// <summary>
        /// Does this arrival ask about the ships it finds? From a flight, from the Tracking Station and on
        /// loading a save, yes. Not where a rewind, a Re-Fly, its discard or a mission rewatch coming back
        /// opened the scene (a rewind never stops on a dialog), and not from the editors. Pure.
        /// </summary>
        internal static bool AsksOnArrival(LoadKind kind, string coldReason, bool fromEditor)
        {
            switch (kind)
            {
                case LoadKind.PlainRewind:
                case LoadKind.ReFlyStart:
                case LoadKind.DiscardReFly:
                    return false;
                case LoadKind.Cold:
                    return coldReason != LoadReconcilePolicy.ColdReasonRewatchReturn
                        && coldReason != LoadReconcilePolicy.ColdReasonOffTimelineReturn
                        && coldReason != LoadReconcilePolicy.ColdReasonBatch;
                default:
                    return !fromEditor;
            }
        }

        /// <summary>Why the question waits this frame, or null. Pure.</summary>
        internal static string WhyItWaits(InTheWay h)
        {
            if (h.ReFlyOrMergeJournal) return WaitsForReFly;
            if (h.Rewatch) return WaitsForRewatch;
            if (h.OtherDialog) return "other-dialog";
            if (h.RecoverySummary) return "recovery-summary";
            if (h.BuildingScreen) return "building-screen";
            return h.NoMarkers ? "no-markers" : null;
        }

        /// <summary>The live game as the question uses it (<see cref="LaunchSiteRecoverStage"/>; tests pass their own).</summary>
        internal interface IStage
        {
            /// <summary>The ships on the launch sites now, those a later flight still needs left out.</summary>
            List<Ship> ReadShips();
            InTheWay ReadInTheWay(bool buildingScreenOpen, int frames);
            bool DialogOpen { get; }
            /// <summary>Puts the question on the screen and returns its text.</summary>
            string Show(Ship ship, Action onRecover, Action onFly);
            void ForgetDialog();
            void CloseDialog();
            /// <summary>Runs one of the marker's two handlers on the ship; null, or why it could not.</summary>
            string PressMarker(uint pid, string handler);
            bool StandsInTheWorld(uint pid);
            void DropWarpRequest();
        }

        private readonly IStage stage;
        private readonly bool asksAboutFound;
        private bool on;
        private bool heldForAutomation;
        private readonly HashSet<uint> leftAlone = new HashSet<uint>();
        private bool baselineTaken;
        private int frames, sinceScan;
        private bool foundClear;
        private int waitFrames;
        private bool nothingToAsk;
        private Ship asked;
        private bool standing, answering;
        private string answer;
        private int answerFrames;
        private string lastWait;

        internal LaunchSiteRecoverPrompt(bool on, bool asksAboutFound, IStage stage)
        {
            this.on = on;
            this.asksAboutFound = asksAboutFound;
            this.stage = stage;
        }

        /// <summary>The Space Center opens.</summary>
        internal static LaunchSiteRecoverPrompt Begin(IStage stage)
        {
            bool lane = LaneWantsNextArrival;
            LaneWantsNextArrival = false;
            bool asks = AsksOnArrival(arrivalKind, arrivalColdReason, arrivalFromEditor);
            bool held = HeldForAutomation && !lane;
            Current = new LaunchSiteRecoverPrompt(!held, asks, stage) { heldForAutomation = held };
            ParsekLog.Info(Tag, string.Format(IC,
                "Space Center arrival: kind={0} coldReason={1} fromEditor={2} asksAboutShipsFound={3} automation={4} lane={5}",
                arrivalKind, arrivalColdReason ?? "-", arrivalFromEditor, asks, HeldForAutomation, lane));
            return Current;
        }

        /// <summary>The Space Center closes: nothing of the question stays behind.</summary>
        internal void End()
        {
            if (standing)
                stage.CloseDialog();
            standing = false;
            if (Current != this)
                return;
            Current = null;
            // A warp still waiting here was meant for this visit: it must not run in the next scene.
            stage.DropWarpRequest();
        }

        /// <summary>A Warp to time that flight handed on waits while a question stands or is still to come
        /// (owner ruling 2027-01-02). Never for a question that this visit does not ask.</summary>
        internal static bool HoldsWarp()
        {
            LaunchSiteRecoverPrompt visit = Current;
            return visit != null && visit.on && visit.asksAboutFound && !visit.foundClear && !visit.nothingToAsk
                && visit.lastWait != WaitsForReFly && visit.lastWait != WaitsForRewatch;
        }

        /// <summary>The ship the standing dialog asks about, 0 when none stands.</summary>
        internal uint StandingPid => standing ? asked.Pid : 0u;

        /// <summary>The visit has looked and there is nothing to ask about.</summary>
        internal bool FoundClear => foundClear;

        /// <summary>Once per Space Center frame. <paramref name="buildingScreenOpen"/>: a stock building screen
        /// is open (<see cref="KscMarkerRefresh"/>).</summary>
        internal void Tick(bool buildingScreenOpen)
        {
            if (!on && !heldForAutomation)
                return;
            try
            {
                if (on) TickCore(buildingScreenOpen);
                else TickHeld();
            }
            catch (Exception ex)
            {
                // A question that cannot be asked must not hold the Space Center.
                on = heldForAutomation = false;
                if (standing) stage.CloseDialog();
                standing = answering = false;
                ParsekLog.Warn(Tag, "Launch site question failed, not asked in this visit: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void TickCore(bool buildingScreenOpen)
        {
            if (frames < int.MaxValue) frames++;
            if (!baselineTaken)
                TakeBaseline();
            if (standing)
            {
                // Esc took the popup down and no button was pressed.
                if (!stage.DialogOpen)
                    ShowQuestion(again: true);
                return;
            }
            if (answering)
            {
                TickAnswer();
                return;
            }
            if (frames < SettleFrames || ++sinceScan < ScanEveryFrames)
                return;
            string waits = WhyItWaits(stage.ReadInTheWay(buildingScreenOpen, frames));
            if (waits != lastWait)
            {
                lastWait = waits;
                if (waits != null) ParsekLog.Verbose(Tag, "Launch site question waits: " + waits);
            }
            if (waits != null)
            {
                // A building screen for one may stay open for long: it holds a warp only for a ship to ask about.
                if (waitFrames++ % ScanEveryFrames == 0)
                    nothingToAsk = !NextToAsk(out _);
                return;
            }
            waitFrames = 0;
            nothingToAsk = false;
            sinceScan = 0;
            AskNext();
        }

        /// <summary>A test lane that did not ask for the question: nothing is shown, each ship it is about is
        /// named once.</summary>
        private void TickHeld()
        {
            if (!baselineTaken)
                TakeBaseline();
            if (frames < int.MaxValue) frames++;
            if (frames < SettleFrames || ++sinceScan < ScanEveryFrames)
                return;
            sinceScan = 0;
            foreach (Ship s in stage.ReadShips())
                if (leftAlone.Add(s.Pid))
                    ParsekLog.Info(Tag, string.Format(IC,
                        "Launch site question held back for automation: ship='{0}' pid={1} site={2} kind={3}",
                        s.Name, s.Pid, s.Site.SiteName, s.Site.Kind));
        }

        private void TakeBaseline()
        {
            baselineTaken = true;
            if (asksAboutFound)
                return;
            var pids = new List<string>();
            foreach (Ship s in stage.ReadShips())
                if (leftAlone.Add(s.Pid))
                    pids.Add(s.Pid.ToString(IC));
            if (pids.Count > 0)
                ParsekLog.Info(Tag, string.Format(IC,
                    "Ships on a launch site not asked about on this arrival: {0} pids=[{1}]",
                    pids.Count, string.Join(",", pids.ToArray())));
        }

        /// <summary>Asks now about the first ship on a launch site, whatever the arrival was (the command
        /// seam's op=raise). False when there is none.</summary>
        internal bool AskNow()
        {
            on = baselineTaken = true;
            heldForAutomation = false;
            // An answer under way is seen through first, or its ship would be asked about again.
            while (answering)
                TickAnswer();
            leftAlone.Clear();
            return AskNext();
        }

        private bool AskNext()
        {
            if (standing)
                return true;
            if (NextToAsk(out Ship next))
            {
                asked = next;
                standing = true;
                foundClear = false;
                ShowQuestion(again: false);
                return true;
            }
            if (!foundClear)
                ParsekLog.Info(Tag, "No ship on a launch site to ask about");
            foundClear = true;
            return false;
        }

        private bool NextToAsk(out Ship next)
        {
            foreach (Ship s in stage.ReadShips())
                if (!leftAlone.Contains(s.Pid))
                {
                    next = s;
                    return true;
                }
            next = default;
            return false;
        }

        private void ShowQuestion(bool again)
        {
            string text = stage.Show(asked, () => Answer("Recover"), () => Answer("Fly"));
            ParsekLog.Info(Tag, string.Format(IC,
                "Launch site question {0}: ship='{1}' pid={2} site={3} kind={4} text='{5}'",
                again ? "shown again" : "shown", asked.Name, asked.Pid, asked.Site.SiteName, asked.Site.Kind, text));
        }

        // The marker's handler runs in the next frame, when the dialog is off the screen: the gates on it
        // refuse while a Parsek dialog stands.
        private void Answer(string button)
        {
            if (!standing)
                return;
            standing = false;
            answering = true;
            answer = button;
            answerFrames = 0;
            stage.ForgetDialog();
            ParsekLog.Info(Tag, string.Format(IC, "Launch site question answered: {0} ship='{1}' pid={2}",
                button, asked.Name, asked.Pid));
            if (button == "Fly")
                stage.DropWarpRequest();
        }

        private void TickAnswer()
        {
            if (answerFrames++ == 0)
            {
                string failed;
                try
                {
                    failed = stage.PressMarker(asked.Pid, answer == "Fly" ? "FlyVessel" : "RecoverVessel");
                }
                catch (Exception ex)
                {
                    Exception cause = ex.InnerException ?? ex;
                    failed = cause.GetType().Name + ": " + cause.Message;
                }
                if (failed != null)
                    GiveUp(failed);
                return;
            }
            if (answer == "Recover" && !stage.StandsInTheWorld(asked.Pid))
            {
                answering = false;
                sinceScan = 0;
                ParsekLog.Info(Tag, string.Format(IC, "Launch site cleared: ship='{0}' pid={1} recovered",
                    asked.Name, asked.Pid));
                return;
            }
            if (answerFrames > AnswerFrames)
                GiveUp("nothing happened");
        }

        // The player is never kept at a dialog that cannot do what it says.
        private void GiveUp(string why)
        {
            answering = false;
            sinceScan = 0;
            leftAlone.Add(asked.Pid);
            ParsekLog.Warn(Tag, string.Format(IC,
                "Launch site answer {0} had no effect: ship='{1}' pid={2} ({3}) - not asked again in this visit",
                answer, asked.Name, asked.Pid, why));
        }

        internal static void ResetForTesting()
        {
            Current = null;
            HeldForAutomation = false;
            LaneWantsNextArrival = false;
            arrivalKind = LoadKind.Cold;
            arrivalColdReason = null;
            arrivalFromEditor = false;
            lastLoadScene = GameScenes.LOADING;
        }
    }
}
