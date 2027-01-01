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

        bool IFlightBeingLeft.IsBusy =>
            restoringActiveTree || ParsekScenario.IsReFlyOrMergeJournalLive();

        [MethodImpl(MethodImplOptions.NoInlining)]
        string IFlightBeingLeft.ReadStockRefusal(out string status)
        {
            status = null;
            try
            {
                if (FlightGlobals.ActiveVessel == null)
                    return null;
                ClearToSaveStatus stock = FlightGlobals.ClearToSave(false);
                status = stock.ToString();
                // Decompiled FlightGlobals.setActiveVessel: the six refusals and the message of each.
                string key = FarWatchShipSafety.StockReasonKey(FarWatchShipSafety.MapClearToSave(stock));
                return key != null ? KSP.Localization.Localizer.Format(key) : null;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("LeaveFlight",
                    $"stock's clear-to-save could not be read: {ex.GetType().Name}: {ex.Message} - not refused");
                return null;
            }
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
