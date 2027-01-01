using System;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The live flight as LeaveFlightSettle sees it: saved or dropped before the player goes to another time.
    public partial class ParsekFlight : IFlightBeingLeft
    {
        /// <summary>The flight being flown, or null outside the flight scene.</summary>
        internal static IFlightBeingLeft FlightBeingLeft() => Instance != null ? Instance : null;

        bool IFlightBeingLeft.IsFlown =>
            restoringActiveTree
            || (activeTree != null && (recorder == null || !recorder.StoppedByCommand));

        /// <summary>Set by the CommitTree and DiscardTree test commands, so that their lanes go on
        /// from where they stand, as after StopRecording.</summary>
        internal bool FlightEndedByCommand { get; set; }

        bool IFlightBeingLeft.IsFlownUnrecorded =>
            activeTree == null && !restoringActiveTree && !FlightEndedByCommand && IsAShipFlown();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsAShipFlown()
        {
            Vessel ship = BorrowedFocus.FlownVessel();
            return ship != null && ship.state != Vessel.State.DEAD;
        }

        bool IFlightBeingLeft.IsBusy =>
            restoringActiveTree || ParsekScenario.IsReFlyOrMergeJournalLive();

        [MethodImpl(MethodImplOptions.NoInlining)]
        string IFlightBeingLeft.ReadStockRefusal(string stockVerb, out string status)
        {
            status = null;
            try
            {
                // A far watch holds the player's ship landed or on a clear orbit; the focus is the
                // camera drone then, which stock would judge instead.
                if (CameraDroneIdentity.Exists || FlightGlobals.ActiveVessel == null)
                    return null;
                ClearToSaveStatus stock = FlightGlobals.ClearToSave(false);
                status = stock.ToString();
                // Decompiled FlightGlobals.setActiveVessel refuses a switch on these six; the sentence
                // is the one stock's own "cannot save" message takes, with the player's action in it.
                return FarWatchShipSafety.MapClearToSave(stock) != FarWatchRefusal.None
                    ? FlightGlobals.GetNotClearToSaveStatusReason(stock, stockVerb)
                    : null;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("LeaveFlight",
                    $"stock's clear-to-save could not be read: {ex.GetType().Name}: {ex.Message} - not refused");
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        string IFlightBeingLeft.ReadImpactBody()
        {
            try
            {
                Vessel ship = BorrowedFocus.FlownVessel();
                if (CameraDroneIdentity.Exists || ship == null || ship.LandedOrSplashed || ship.situation == Vessel.Situations.PRELAUNCH)
                    return null;
                Orbit orbit = ship.orbit;
                return orbit != null && IsImpactCourse(orbit.PeA, orbit.eccentricity, orbit.timeToPe,
                    orbit.patchEndTransition) ? orbit.referenceBody.bodyName : null;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("LeaveFlight",
                    $"the ship's course could not be read: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>The course ends below the body's sea level, with no other body's pull before it.</summary>
        internal static bool IsImpactCourse(
            double periapsisAltitude, double eccentricity, double timeToPeriapsis, Orbit.PatchTransitionType end)
        {
            return periapsisAltitude < 0
                && (eccentricity < 1 || timeToPeriapsis > 0)
                && end != Orbit.PatchTransitionType.ENCOUNTER && end != Orbit.PatchTransitionType.ESCAPE;
        }

        bool IFlightBeingLeft.DiscardIfEmpty(string trigger)
        {
            return SceneExitInterceptor.TryAutoDiscardNoOpSwitchSegment(GameScenes.FLIGHT, this)
                || SceneExitInterceptor.TryAutoDiscardNoOpNoSessionCommittedResume(GameScenes.FLIGHT, this)
                || SceneExitInterceptor.TryAutoDiscardIdleActiveTree(GameScenes.FLIGHT, this);
        }

        string IFlightBeingLeft.Describe() => $"tree='{activeTree?.TreeName}' id={activeTree?.Id ?? "<none>"}";

        /// <summary>The live tree with the recorder's buffers flushed into it, or null.</summary>
        internal static RecordingTree FlushedLiveTree()
        {
            ParsekFlight flight = Instance;
            if (flight?.activeTree == null)
                return null;
            flight.FlushRecorderIntoActiveTreeForSerialization();
            return flight.activeTree;
        }

        void IFlightBeingLeft.Save(string trigger)
        {
            RecordingTree tree = activeTree;
            string reason = "LeaveFlight:" + trigger;
            IMergeFlowHost host = this;
            host.CompleteDeferredSplitBeforeSceneExit(reason);
            host.FlushPendingSplits(reason);
            host.CompletePendingRewindPointWrites(reason);
            MergeFlow.CommitTreeFlight(abandonActiveVessel: true, leavesFlightScene: true);
            try
            {
                MergeDialog.OnTreeCommitted?.Invoke(tree);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("LeaveFlight",
                    $"OnTreeCommitted threw {ex.GetType().Name}: {ex.Message} - the flight is saved");
            }
            ParsekScenario scenario = ParsekScenario.Instance;
            if (!ReferenceEquals(null, scenario) && scenario.ActiveSwitchSegmentSession != null)
                scenario.ClearSwitchSegmentSession("leave-flight-saved");
        }

        bool IFlightBeingLeft.WriteGame() => SceneExitInterceptor.TryWritePersistentToLeaveFlight();

        /// <summary>Stock's sentence when it refuses to let a Warp to time leave the flight, or null.</summary>
        internal static string WarpRefusedNow()
        {
            return LeaveFlightSettle.IsRefusedByStock(FlightBeingLeft(), LeaveFlightTrip.WarpToTime, out string message)
                ? message : null;
        }

        /// <summary>What the Warp to time question says about the flight it leaves, or null.</summary>
        internal static string WarpSavedFirstText() => LeaveFlightSettle.DescribeSavedFirst(FlightBeingLeft());

        /// <summary>
        /// The trip a flight was saved for did not start, so the player flies on: the ship may now
        /// continue its own saved mission, also when it is this scene's fresh launch. The 1 Hz
        /// committed-tree restore binds it.
        /// </summary>
        internal static void SavedFlightGoesOn()
        {
            ParsekFlight flight = Instance;
            if (flight != null)
                flight.NoteSwitchBackToFreshRollout(BorrowedFocus.FlownVessel());
        }
    }
}
