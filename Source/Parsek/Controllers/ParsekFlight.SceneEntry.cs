using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The timeline setup of a flight scene: the ghost chains, the vessel holds and the
    /// scene-entry vessel identity. OnFlightReady has three ways out that leave a flight running,
    /// and each of them runs these steps (todo TS-FLY-SKIPS-SCENE-SETUP: a Tracking Station Fly
    /// starts its segment before the flight-ready reset and used to skip them, so a ship a later
    /// mission needs could turn real too early).
    /// </summary>
    public partial class ParsekFlight
    {
        // Per scene: the ParsekFlight instance lives as long as its flight scene.
        private bool sceneEntryTimelineStepsRun;

        /// <summary>
        /// The early flight-ready exits (a recorder already runs, or its stopped tree is kept):
        /// run the timeline steps unless an earlier flight-ready event of this scene did.
        /// The reserved-crew swap is not among them: on these paths the player can be flying a
        /// committed ship whose row carries no spawn pid, which
        /// <see cref="CrewReservationManager.ActiveVesselIsParsekSpawned"/> cannot recognise, so
        /// the swap would put stand-ins in the seats of the ship's own crew.
        /// </summary>
        private void RunSceneEntryTimelineStepsIfNotYetRun(string exit)
        {
            if (sceneEntryTimelineStepsRun)
            {
                ParsekLog.Verbose("Flight",
                    $"Scene entry timeline steps already run in this scene (exit={exit})");
                return;
            }
            RunSceneEntryTimelineSteps(exit);
        }

        /// <summary>
        /// Seeds the landed time, evaluates the ghost chains (ghosting the vessels committed
        /// future flights claim), restores the Re-Fly and rewind vessel holds, and captures the
        /// scene-entry vessel. The full flight-ready path always runs it: its reset cleared the
        /// chains first. The player's own vessel needs no exception: a stock Fly of a claimed
        /// vessel is refused before the load (todo FLY-GATE-CLAIMED-VESSEL), and one that gets
        /// here anyway is ghosted and left as design 12.5 rules.
        /// </summary>
        private void RunSceneEntryTimelineSteps(string exit)
        {
            sceneEntryTimelineStepsRun = true;
            ParsekLog.Info("Flight", $"Scene entry timeline steps: exit={exit}");

            // Seed lastLandedUT if vessel is already on the surface (save-loaded pad, Mun lander, etc.)
            var activeVessel = FlightGlobals.ActiveVessel;
            if (activeVessel != null &&
                (activeVessel.situation == Vessel.Situations.LANDED ||
                 activeVessel.situation == Vessel.Situations.SPLASHED))
            {
                lastLandedUT = Planetarium.GetUniversalTime();
                ParsekLog.Verbose("Flight", $"Seeded lastLandedUT={lastLandedUT:F1} (vessel already {activeVessel.situation})");
            }

            // Phase 6b: Evaluate ghost chains and ghost claimed vessels
            uint flightReadyPlayerPid = activeVessel != null ? activeVessel.persistentId : 0u;
            bool playerGhostedBeforeChainFeed = flightReadyPlayerPid != 0
                && vesselGhoster != null && vesselGhoster.IsGhosted(flightReadyPlayerPid);
            SpawnHost.EvaluateAndApplyGhostChains();
            bool playerGhostedByChainFeed = !playerGhostedBeforeChainFeed && flightReadyPlayerPid != 0
                && vesselGhoster != null && vesselGhoster.IsGhosted(flightReadyPlayerPid);
            PlaybackHost.RestoreReFlyInvokeHoldsFromMarker(Planetarium.GetUniversalTime());
            PlaybackHost.RestoreRewindVesselHolds(Planetarium.GetUniversalTime());
            // A flight load outside Re-Fly onto a vessel a committed flight claims: the chain
            // feed ghosted it, so the player leaves for the Space Center (design 12.5).
            OnFlightReadyClaimedPlayerVesselLeave(flightReadyPlayerPid, playerGhostedByChainFeed);

            // Capture active vessel PID at scene entry for stateless spawn dedup bypass.
            // After revert, the pad vessel shares the same PID as recorded vessels — at
            // spawn time, SpawnVesselOrChainTip checks this static PID instead of relying
            // on per-recording transient flags that could be lost on Recording recreation.
            SceneEntryVesselScope.SceneEntryActiveVesselPid =
                (activeVessel != null) ? activeVessel.persistentId : 0;
            SceneEntryVesselScope.SceneEntryActiveVesselGuid =
                (activeVessel != null && activeVessel.id != Guid.Empty)
                    ? activeVessel.id.ToString("N")
                    : null;
            if (SceneEntryVesselScope.SceneEntryActiveVesselPid != 0)
                ParsekLog.Verbose("Flight",
                    $"Scene entry active vessel pid={SceneEntryVesselScope.SceneEntryActiveVesselPid} " +
                    $"guid={SceneEntryVesselScope.SceneEntryActiveVesselGuid ?? "(none)"}");
        }
    }
}
