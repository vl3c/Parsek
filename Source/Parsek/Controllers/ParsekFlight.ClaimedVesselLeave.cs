using System;
using System.Collections;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The live half of <see cref="ClaimedPlayerVesselLeave"/> (todo
    /// CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY, F9 half; flight-recorder design 12.5): after a
    /// flight load outside Re-Fly whose chain feed ghosted the player's vessel, leave FLIGHT for
    /// the Space Center with one queued screen message. Every decision goes through the pure
    /// <see cref="ClaimedPlayerVesselLeave.Decide"/> and logs on its tag.
    /// </summary>
    public partial class ParsekFlight
    {
        /// <summary>
        /// OnFlightReady's entry, after the chain feed and the hold restores: decides on the
        /// flight-ready state and starts the deferred leave when the decision is not a stay.
        /// </summary>
        internal void OnFlightReadyClaimedPlayerVesselLeave(uint playerPid, bool ghostedByChainFeed)
        {
            var ic = CultureInfo.InvariantCulture;
            ClaimedPlayerVesselLeave.LeaveDecision decision = ClaimedPlayerVesselLeave.Decide(
                playerPid, ghostedByChainFeed,
                reFlySessionLive: SessionSuppressionState.ActiveMarker != null,
                rewindLoadInProgress: RewindContext.IsRewinding || RewindInvokeContext.Pending,
                rewatchActive: RewatchSession.IsActive,
                otherPlayerVesselActive: false,
                seamStepPending: false,
                sceneBusy: false);
            if (decision.Action == ClaimedPlayerVesselLeave.LeaveAction.Stay)
            {
                ParsekLog.Verbose(ClaimedPlayerVesselLeave.Tag, string.Format(ic,
                    "Flight ready: staying pid={0} reason={1}", playerPid, decision.Reason));
                return;
            }
            ParsekLog.Info(ClaimedPlayerVesselLeave.Tag, string.Format(ic,
                "Flight ready: the player's vessel pid={0} was ghosted by the chain feed - leave for the Space Center scheduled",
                playerPid));
            StartCoroutine(ClaimedPlayerVesselLeaveCoroutine(playerPid));
        }

        private IEnumerator ClaimedPlayerVesselLeaveCoroutine(uint playerPid)
        {
            var ic = CultureInfo.InvariantCulture;
            string tag = ClaimedPlayerVesselLeave.Tag;
            for (int i = 0; i < ClaimedPlayerVesselLeave.SettleFrames; i++)
                yield return null;
            float deadline = Time.realtimeSinceStartup + ClaimedPlayerVesselLeave.MaxDeferSeconds;
            string lastDeferReason = null;
            while (true)
            {
                if (this == null || HighLogic.LoadedScene != GameScenes.FLIGHT || Instance != this)
                {
                    ParsekLog.Info(tag, string.Format(ic,
                        "Leave dropped pid={0}: the flight scene is gone", playerPid));
                    yield break;
                }
                // The player ship (the active vessel outside a far watch): a vessel other than the
                // ghosted one became active, so the player has a ship to fly and stays.
                Vessel player = FarWatchPlayerVessel.Resolve();
                bool otherActive = player != null && player.persistentId != playerPid;
                ClaimedPlayerVesselLeave.LeaveDecision decision = ClaimedPlayerVesselLeave.Decide(
                    playerPid,
                    ghostedByChainFeed: vesselGhoster != null && vesselGhoster.IsGhosted(playerPid),
                    reFlySessionLive: SessionSuppressionState.ActiveMarker != null,
                    rewindLoadInProgress: RewindContext.IsRewinding || RewindInvokeContext.Pending,
                    rewatchActive: RewatchSession.IsActive,
                    otherPlayerVesselActive: otherActive,
                    seamStepPending: ClaimedPlayerVesselLeave.ReadSeamStepPending(),
                    sceneBusy: restoringActiveTree || ParsekDialogGate.IsParsekDialogOpen());
                if (decision.Action == ClaimedPlayerVesselLeave.LeaveAction.Stay)
                {
                    ParsekLog.Info(tag, string.Format(ic,
                        "Leave cancelled pid={0} reason={1}", playerPid, decision.Reason));
                    yield break;
                }
                if (decision.Action == ClaimedPlayerVesselLeave.LeaveAction.Defer)
                {
                    if (Time.realtimeSinceStartup >= deadline)
                    {
                        ParsekLog.Warn(tag, string.Format(ic,
                            "Leave given up pid={0} reason={1} after {2:F0}s: staying in flight with the vessel held",
                            playerPid, decision.Reason, ClaimedPlayerVesselLeave.MaxDeferSeconds));
                        yield break;
                    }
                    if (!string.Equals(lastDeferReason, decision.Reason, StringComparison.Ordinal))
                    {
                        ParsekLog.Info(tag, string.Format(ic,
                            "Leave waiting pid={0} reason={1}", playerPid, decision.Reason));
                        lastDeferReason = decision.Reason;
                    }
                    yield return null;
                    continue;
                }
                LeaveFlightForClaimedPlayerVessel(playerPid);
                yield break;
            }
        }

        private void LeaveFlightForClaimedPlayerVessel(uint playerPid)
        {
            var ic = CultureInfo.InvariantCulture;
            double spawnUT;
            bool held = ClaimedPlayerVesselLeave.TryFindHoldingChainSpawnUT(activeGhostChains, playerPid, out spawnUT);
            VesselGhoster.GhostedVesselInfo info = vesselGhoster != null ? vesselGhoster.GetGhostedInfo(playerPid) : null;
            string name = info != null ? info.vesselName : null;
            string date = held ? SpawnControlUI.FormatRowDate(spawnUT) : null;
            string message = ClaimedPlayerVesselLeave.BuildMessage(name, held ? spawnUT : double.NaN, date);
            ParsekLog.Info(ClaimedPlayerVesselLeave.Tag, string.Format(ic,
                "Leaving FLIGHT for the Space Center: the player's vessel pid={0} name={1} is claimed by a committed flight, flyable at spawnUT={2}",
                playerPid, name ?? "(unknown)", held ? spawnUT.ToString("F1", ic) : "(no holding chain)"));
            ClaimedPlayerVesselLeave.QueueNotice(message);
            SaveAndLoadSpaceCenter(ClaimedPlayerVesselLeave.Tag, string.Format(ic, "pid={0}", playerPid));
        }

        /// <summary>
        /// Saves the flight and loads the Space Center, for a flight Parsek closes because the
        /// player has no ship in it. A save that fails is logged and does not keep them there.
        /// </summary>
        internal static void SaveAndLoadSpaceCenter(string tag, string context)
        {
            if (!SceneExitInterceptor.SafeWritePersistent(GameScenes.SPACECENTER))
                ParsekLog.Warn(tag,
                    "persistent.sfs write failed before the leave " + context + "; loading the Space Center anyway");
            HighLogic.LoadScene(GameScenes.SPACECENTER);
        }
    }
}
