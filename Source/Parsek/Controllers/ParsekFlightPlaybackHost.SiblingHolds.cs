using System;
using System.Collections.Generic;

namespace Parsek
{
    // Two launches of one craft share the vessel number of the craft file, and everything else that holds a ship back
    // in flight keeps one ship per number (VesselGhoster, the ghost chains, reFlyInvokeHolds). A ship that waits while
    // another launch has its number in this scene, as a waiting ship or as the real one the player launched again, is
    // drawn here from its rewind hold (flight recorder design 14.1): model, map vessel and relay, until its first use.
    // So is a ship whose first use is over and was a hidden flight, when this scene began after it: nothing else holds it.
    internal sealed partial class ParsekFlightPlaybackHost
    {
        /// <summary>The stand-in ghosts of those ships, by number and launch (<see cref="SiblingKey"/>).</summary>
        internal readonly Dictionary<string, ParsekFlight.ClaimedVesselHoldGhostState> siblingHoldGhosts =
            new Dictionary<string, ParsekFlight.ClaimedVesselHoldGhostState>(StringComparer.Ordinal);

        private readonly Dictionary<string, RewindVesselHold.Hold> siblingHoldWanted =
            new Dictionary<string, RewindVesselHold.Hold>(StringComparer.Ordinal);
        private readonly List<string> siblingHoldReleaseScratch = new List<string>();

        internal static string SiblingKey(ReFlyHoldEntry entry)
        {
            return entry.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + (entry.LaunchGuid ?? "");
        }

        /// <summary>
        /// Does another launch have the vessel number of <paramref name="entry"/>: the ship the scene holds back under
        /// it (<paramref name="heldGuid"/>), or else the real one (<paramref name="liveGuid"/>, or a fresh rollout, whose
        /// launch is always new)? An unknown launch counts as the same ship. Pure.
        /// </summary>
        internal static bool AnotherLaunchHasTheNumber(
            ReFlyHoldEntry entry, bool held, string heldGuid, bool live, string liveGuid, bool liveIsFreshRollout)
        {
            if (entry == null || entry.Pid == 0u)
                return false;
            if (held)
                return VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(heldGuid, entry.LaunchGuid);
            return live && (liveIsFreshRollout
                || VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(liveGuid, entry.LaunchGuid));
        }

        private bool AnotherLaunchHasTheNumber(ReFlyHoldEntry entry)
        {
            bool held = host.vesselGhoster != null && host.vesselGhoster.IsGhosted(entry.Pid);
            Vessel live = held ? null : FlightRecorder.FindVesselByPid(entry.Pid);
            return AnotherLaunchHasTheNumber(entry, held, held ? host.vesselGhoster.GhostedLaunchGuidOrNull(entry.Pid) : null,
                live != null, live != null && live.id != Guid.Empty ? live.id.ToString("N") : null,
                IsFreshRolloutVessel(live, entry.Pid));
        }

        /// <summary>Is the copy kept under this claim's number another launch's, so it says nothing about this ship?</summary>
        private bool HeldCopyIsOfAnotherLaunch(ChainClaimedVessel claim)
        {
            return host.vesselGhoster != null && VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                host.vesselGhoster.GhostedLaunchGuidOrNull(claim.Pid), claim.LaunchGuid);
        }

        /// <summary>
        /// The rewind holds this scene draws beside another launch of the same craft now, or past a hidden flight, into
        /// <paramref name="wanted"/>. The Tracking Station's rule (<see cref="GhostMapPresence.DecideHeldShipHideReason"/>)
        /// ends them. One that is drawn stays when the other launch goes: nothing else takes it up in this scene.
        /// </summary>
        internal void CollectSiblingHolds(double currentUT, Dictionary<string, RewindVesselHold.Hold> wanted)
        {
            wanted.Clear();
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            IReadOnlyList<Recording> ers = null;
            bool Drawn(uint pid, string guid)
            {
                if (ers == null) ers = EffectiveState.ComputeERS();
                return IsHeldShipDrawn(new ChainClaimedVessel { Pid = pid, LaunchGuid = guid }, ers, currentUT);
            }
            for (int i = 0; i < holds.Count; i++)
            {
                ReFlyHoldEntry entry = holds[i]?.Entry;
                if (entry == null || entry.Pid == 0u || holds[i].Snapshot == null)
                    continue;
                string key = SiblingKey(entry);
                if ((siblingHoldGhosts.ContainsKey(key) || AnotherLaunchHasTheNumber(entry)
                        || WaitsPastItsFirstUseUnheld(entry, currentUT))
                    && GhostMapPresence.DecideHeldShipHideReason(
                        holds[i], currentUT, GhostPlaybackLogic.RealVesselOfLaunchExists, Drawn) == null)
                    wanted[key] = holds[i];
            }
        }

        /// <summary>
        /// Is the first use of this ship over and does the scene keep no copy of it, as in one that began after it
        /// (<see cref="ReFlyInvokeHold.DecideReloadAction"/>, claim-passed)? Whether it still waits is the caller's question.
        /// </summary>
        private bool WaitsPastItsFirstUseUnheld(ReFlyHoldEntry entry, double currentUT)
        {
            return currentUT >= entry.FirstClaimUT
                && (host.vesselGhoster == null || !host.vesselGhoster.IsGhosted(entry.Pid));
        }

        private void UpdateSiblingHoldGhosts(double currentUT)
        {
            if (siblingHoldGhosts.Count == 0 && RewindVesselHold.Holds.Count == 0)
                return;
            CollectSiblingHolds(currentUT, siblingHoldWanted);
            siblingHoldReleaseScratch.Clear();
            foreach (var kv in siblingHoldGhosts)
                if (!siblingHoldWanted.ContainsKey(kv.Key))
                    siblingHoldReleaseScratch.Add(kv.Key);
            for (int i = 0; i < siblingHoldReleaseScratch.Count; i++)
            {
                DestroyClaimedVesselHoldGhost(siblingHoldGhosts[siblingHoldReleaseScratch[i]], "wait-over", currentUT);
                siblingHoldGhosts.Remove(siblingHoldReleaseScratch[i]);
            }
            foreach (var kv in siblingHoldWanted)
            {
                if (!siblingHoldGhosts.TryGetValue(kv.Key, out ParsekFlight.ClaimedVesselHoldGhostState s))
                {
                    RewindVesselHold.Hold hold = kv.Value;
                    ParsekLog.Info(ClaimedVesselHoldGhost.Tag, string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        currentUT >= hold.Entry.FirstClaimUT
                            ? "Waiting ship drawn past its hidden flight: pid={0} launch={1} name='{2}' firstClaimUT={3:F1}"
                            : "Waiting ship drawn beside another launch of its craft: pid={0} launch={1} name='{2}' firstClaimUT={3:F1}",
                        hold.Entry.Pid, hold.Entry.LaunchGuid ?? "(none)", hold.VesselName ?? "(unnamed)", hold.Entry.FirstClaimUT));
                    s = CaptureClaimedVesselHoldGhost(null, hold.Entry.ToClaim(),
                        hold.VesselName ?? hold.Snapshot.GetValue("name"), hold.Snapshot, currentUT);
                    siblingHoldGhosts[kv.Key] = s;
                }
                s.mapHold.Entry.FirstClaimUT = HiddenFlightLookPast.HeldShipStandsUntil(
                    kv.Value.Entry, currentUT, out string useRecordingId);
                s.mapHold.Entry.RecordingId = useRecordingId;
                PositionClaimedVesselHoldGhost(s, currentUT);
            }
            siblingHoldWanted.Clear();
        }

        /// <summary>Is the ship of this number and launch drawn as such a sibling?</summary>
        private bool SiblingHoldDraws(uint pid, string launchGuid)
        {
            foreach (var kv in siblingHoldGhosts)
                if (kv.Value.pid == pid && !kv.Value.buildFailed
                    && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(launchGuid, kv.Value.mapHold?.Entry?.LaunchGuid))
                    return true;
            return false;
        }

        /// <summary>Is the ship of this recording drawn as such a sibling, itself or as Parsek put it back?</summary>
        private bool SiblingHoldDraws(Recording rec)
        {
            foreach (var kv in siblingHoldGhosts)
                if (!kv.Value.buildFailed && VesselLaunchIdentity.HeldShipIsRecordedShip(
                        rec.VesselPersistentId, rec.RecordedVesselGuid, kv.Value.pid, kv.Value.mapHold?.Entry?.LaunchGuid))
                    return true;
            return false;
        }

        private void OfferSiblingHoldsToCommNet(List<GhostCommNetCandidate> candidates, double currentUT)
        {
            foreach (var kv in siblingHoldGhosts)
            {
                if (kv.Value.mapHold?.Entry == null || currentUT >= kv.Value.relaysUntilUT)
                    continue;
                ChainClaimedVessel claim = kv.Value.mapHold.Entry.ToClaim();
                claim.FirstClaimUT = kv.Value.relaysUntilUT;
                GhostCommNetDerivation.AddHeldShip(candidates, claim, kv.Value.visual, kv.Value.vesselName, currentUT);
            }
        }

        private void ClearSiblingHoldGhosts(string reason, double currentUT)
        {
            foreach (var kv in siblingHoldGhosts)
                DestroyClaimedVesselHoldGhost(kv.Value, reason, currentUT);
            siblingHoldGhosts.Clear();
        }
    }
}
