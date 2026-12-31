using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // Whole-life ghost map vessels (map icons step 8): the Placed source, the one life rule, the
    // carrier-orbit create, and the per-pid carrier set the placement pass reads. A ghost inside
    // its life keeps its map vessel when no conic is its path; the placement pass then writes the
    // stock icon's pose every frame (Placed), so the lifecycle switches modes where it used to
    // remove and re-create the vessel.
    internal static partial class GhostMapPresence
    {
        /// <summary>The verdict of <see cref="DecidePlacedPresence"/>.</summary>
        internal enum PlacedPresenceVerdict
        {
            /// <summary>The ghost keeps (or gets) a map vessel placed on its recorded pose.</summary>
            Placed = 0,

            /// <summary>The UT is outside the ghost's life (before its activation start, or past
            /// its points and orbit tail).</summary>
            OutsideLife = 1,

            /// <summary>The reason no conic resolved is one that also refuses presence (the
            /// ghost has not started, or a later recording has taken the vessel over).</summary>
            KeptRefusal = 2,

            /// <summary>No recorded point to seed a carrier orbit from.</summary>
            NoPoint = 3,
        }

        /// <summary>
        /// Map icons step 8: the map vessels whose orbit is a carrier (built from a recorded pose,
        /// never the ghost's path). The placement pass never shows such a conic: its line rule is
        /// <see cref="GhostStockLineRule.Carrier"/>. A pid leaves the set when a conic source is
        /// applied in place or the vessel is removed.
        /// </summary>
        internal static readonly HashSet<uint> placedCarrierGhostPids = new HashSet<uint>();

        /// <summary>
        /// Map icons step 9: the Placed map vessels whose life ended but whose real vessel is still
        /// to spawn (a landed or splashed ending, <c>ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn</c>).
        /// The placement pass holds such a ghost's stock icon at its final recorded pose instead of
        /// resolving past its end, until the spawn removes the vessel.
        /// </summary>
        internal static readonly HashSet<uint> placedFinalPoseHoldPids = new HashSet<uint>();

        internal static bool IsPlacedFinalPoseHoldPid(uint pid)
        {
            return placedFinalPoseHoldPids.Contains(pid);
        }

        /// <summary>Flight: per-index whole-life map vessels in Placed mode, with the pending
        /// flags their per-frame re-resolve reads (the SOI-gap expectation of a gap switch).</summary>
        internal static readonly Dictionary<int, PendingMapVessel> flightPlacedMapVessels =
            new Dictionary<int, PendingMapVessel>();

        /// <summary>Tracking Station: per-index whole-life map vessels in Placed mode.</summary>
        internal static readonly Dictionary<int, IPlaybackTrajectory> trackingStationPlacedTrajectories =
            new Dictionary<int, IPlaybackTrajectory>();

        internal static bool IsPlacedCarrierGhostPid(uint pid)
        {
            return placedCarrierGhostPids.Contains(pid);
        }

        // ---- pure ----

        /// <summary>
        /// PURE: the one life rule (map icons plan, "Its life is the plain icon's life"): from the
        /// ghost's activation start, inside its recorded points or on its orbit tail past them.
        /// </summary>
        internal static bool IsInsideGhostLife(double ut, double activationStartUT, bool insidePointsOrTail)
        {
            if (double.IsNaN(ut) || double.IsInfinity(ut))
                return false;
            return ut >= activationStartUT && insidePointsOrTail;
        }

        /// <summary>
        /// The life rule over a trajectory: <see cref="PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT"/>
        /// and <see cref="GhostPlaybackLogic.IsInsidePointsOrTail"/>, the plain marker's own time gate,
        /// plus the surface hold of a Landed or Splashed ending (map icons step 9): from its last
        /// sample to its end the ghost sits where it touched down, and the placement resolver
        /// holds the last sample there (<c>GhostMapPlacementResolver.TryGetSurfaceHoldUT</c>).
        /// </summary>
        internal static bool IsInsideGhostLife(IPlaybackTrajectory traj, double ut)
        {
            if (traj == null)
                return false;
            double activationStartUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(traj);
            if (ut < activationStartUT)
                return false;
            bool inside = GhostPlaybackLogic.IsInsidePointsOrTail(traj, ut)
                || IsInsideSurfaceHold(traj.TerminalStateValue, LastPointUT(traj), traj.EndUT, ut);
            return IsInsideGhostLife(ut, activationStartUT, inside);
        }

        /// <summary>
        /// PURE: is <paramref name="ut"/> in the surface hold of a Landed or Splashed ending, past
        /// its last sample and not past its end? The same window, with the same end slack, as the
        /// placement resolver's surface hold.
        /// </summary>
        internal static bool IsInsideSurfaceHold(
            TerminalState? terminal, double lastPointUT, double endUT, double ut)
        {
            if (terminal != TerminalState.Landed && terminal != TerminalState.Splashed)
                return false;
            if (double.IsNaN(lastPointUT) || double.IsNaN(ut))
                return false;
            const double slack = 1e-6;
            return ut > lastPointUT + slack && ut <= endUT + slack;
        }

        private static double LastPointUT(IPlaybackTrajectory traj)
        {
            List<TrajectoryPoint> points = traj?.Points;
            return points == null || points.Count == 0 ? double.NaN : points[points.Count - 1].ut;
        }

        /// <summary>
        /// PURE: a "no conic here" refusal reason that also refuses presence inside the life:
        /// the ghost has not started, a later recording has taken the vessel over, the player
        /// removed the vessel, debris
        /// geometry is unavailable, or an active Re-Fly session holds the ghost. Every other
        /// reason (no covering segment, the state-vector thresholds, no terminal orbit yet, an
        /// unseedable terminal orbit, a Relative section's segment gap or unresolved anchor)
        /// only says the stock conic is not the path here.
        /// </summary>
        internal static bool IsPresenceRefusalReason(string conicSkipReason)
        {
            switch (conicSkipReason)
            {
                case "before-activation":
                case TrackingStationGhostSkipChainContinued:
                case TrackingStationGhostSkipTerminalSpawnSuperseded:
                case TrackingStationGhostSkipBranchContinued:
                case TrackingStationGhostSkipVesselRemoved:
                case TrackingStationGhostSkipBodyFixedPrimaryUnavailable:
                case TrackingStationGhostSkipActiveReFlyRelativeLookahead:
                case TrackingStationGhostSkipActiveReFlyRelativeUpdate:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// PURE: does a ghost whose resolver found no conic keep a Placed map vessel? Only inside
        /// its life, only for a reason that is not a presence refusal, and only with a recorded
        /// point to seed the carrier orbit from.
        /// </summary>
        internal static PlacedPresenceVerdict DecidePlacedPresence(
            string conicSkipReason, bool insideLife, bool hasPoint)
        {
            if (!insideLife)
                return PlacedPresenceVerdict.OutsideLife;
            if (IsPresenceRefusalReason(conicSkipReason))
                return PlacedPresenceVerdict.KeptRefusal;
            if (!hasPoint)
                return PlacedPresenceVerdict.NoPoint;
            return PlacedPresenceVerdict.Placed;
        }

        /// <summary>
        /// PURE: a removal reason the lifecycle used to remove a live ghost's map vessel for, only
        /// because no conic was its path (audit A F4 R1, R2, R4 to R7). The lifecycle re-resolves
        /// such a ghost with the Placed source allowed and switches it to Placed instead of
        /// removing it when the resolver keeps it.
        /// </summary>
        internal static bool IsWithinLifeChurnRemovalReason(string reason)
        {
            switch (reason)
            {
                case "gap-between-orbit-segments":
                case "left-orbit-segments":
                case "below-state-vector-threshold":
                case "tracking-station-expired":
                case "tracking-station-state-vector-expired":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// PURE apart from the interpolation: the recorded point a Placed carrier orbit is seeded
        /// from: the sample bracketing <paramref name="ut"/>, or, past the last sample (on the
        /// orbit tail), the last one. The placement pass writes the true pose every frame; this
        /// point only gives the carrier a body and a finite first pose.
        /// </summary>
        internal static bool TrySelectPlacedCreatePoint(
            IPlaybackTrajectory traj, double ut, ref int cachedIndex, out TrajectoryPoint point)
        {
            point = default(TrajectoryPoint);
            List<TrajectoryPoint> points = traj?.Points;
            if (points == null || points.Count == 0)
                return false;
            if (ut < points[0].ut)
                return false;
            TrajectoryPoint? bracket = TrajectoryMath.BracketPointAtUT(points, ut, ref cachedIndex);
            if (bracket.HasValue)
            {
                point = bracket.Value;
                return !string.IsNullOrEmpty(point.bodyName);
            }
            TrajectoryPoint last = points[points.Count - 1];
            if (ut < last.ut || string.IsNullOrEmpty(last.bodyName))
                return false;
            point = last;
            return true;
        }

        /// <summary>
        /// The Placed phase of <see cref="ResolveMapPresenceGhostSource"/>, after every conic
        /// source declined with <paramref name="conicSkipReason"/>: true with the carrier seed
        /// point when <see cref="DecidePlacedPresence"/> keeps the ghost. A ship that waits where it landed
        /// (<paramref name="waitsPastItsEnd"/>, <see cref="WaitsWhereItLanded"/>) lives on past its end.
        /// </summary>
        internal static bool TryResolvePlacedPresenceSource(
            IPlaybackTrajectory traj,
            double currentUT,
            string conicSkipReason,
            ref int cachedIndex,
            out TrajectoryPoint point,
            out string detail,
            bool waitsPastItsEnd = false)
        {
            point = default(TrajectoryPoint);
            detail = null;
            bool insideLife = waitsPastItsEnd || IsInsideGhostLife(traj, currentUT);
            bool hasPoint = insideLife
                && !IsPresenceRefusalReason(conicSkipReason)
                && TrySelectPlacedCreatePoint(traj, currentUT, ref cachedIndex, out point);
            PlacedPresenceVerdict verdict = DecidePlacedPresence(conicSkipReason, insideLife, hasPoint);
            if (verdict != PlacedPresenceVerdict.Placed)
            {
                point = default(TrajectoryPoint);
                return false;
            }
            detail = string.Format(ic,
                "placed=True life={3} conicReason={0} carrierBody={1} carrierPointUT={2:F1}",
                conicSkipReason ?? "(none)", point.bodyName ?? "(null)", point.ut, waitsPastItsEnd ? "waits" : "inside");
            return true;
        }

        /// <summary>
        /// Does the ship of <paramref name="rec"/> stand where it landed, past the end of the recording, until a
        /// later flight takes it over or the day it leaves the world (flight recorder design 14.1)? Its end spawn
        /// is refused all that time, so the Tracking Station keeps its map vessel at the final pose. A ship left in
        /// orbit needs no such answer (its terminal orbit is its path), and waiting debris is on no map and in no list.
        /// <paramref name="overReason"/>: what ended the wait of a ship that did wait here (the takeover or
        /// removal reason of <see cref="TryDecideVesselGonePastEnd"/>), else null.
        /// </summary>
        internal static bool WaitsWhereItLanded(Recording rec, double ut, out string overReason)
        {
            overReason = null;
            if (rec == null || rec.IsDebris || rec.LoopPlayback || !(ut > rec.EndUT)
                || !ParsekFlight.IsSurfaceTerminalState(rec.TerminalStateValue))
                return false;
            // A chain whose ship is lost later leaves the real ship to come back at the end.
            return (GhostPlaybackLogic.WaitsPastItsEnd(rec, ut) || GhostChainWalker.LiveChainHoldingTheEndOf(rec)?.IsTerminated == false)
                && !TryDecideVesselGonePastEnd(rec, ut, out overReason, out _);
        }

        /// <summary>
        /// Tracking Station: a Placed vessel past its end is held at the final recorded pose
        /// (<see cref="IsPlacedFinalPoseHoldPid"/>), which the placement pass draws its icon at.
        /// </summary>
        internal static void HoldPlacedWhereItLanded(int idx, Recording rec, double effUT)
        {
            if (rec == null || !(effUT > rec.EndUT)
                || !vesselsByRecordingIndex.TryGetValue(idx, out Vessel vessel) || vessel == null
                || !placedFinalPoseHoldPids.Add(vessel.persistentId))
                return;
            ParsekLog.Info(Tag, string.Format(ic,
                "Waiting ship kept in the Tracking Station where it landed: #{0} \"{1}\" pid={2} terminal={3} ut={4:F1} endUT={5:F1}",
                idx, rec.VesselName ?? "(null)", vessel.persistentId, rec.TerminalStateValue, effUT, rec.EndUT));
        }

        // ---- live ----

        /// <summary>
        /// Builds a whole-life map vessel on a carrier orbit seeded from <paramref name="point"/>
        /// (map icons step 8). The same suppression gates as the state-vector create (an active
        /// session, an active Re-Fly session's deferral and create-time suppression), the same
        /// world-position resolution (Absolute, Relative through the recorded anchor), but the seed
        /// velocity takes the carrier nudge instead of being refused when it is degenerate, so a
        /// ghost on the pad or hovering still gets a finite orbit. The orbit is never drawn: the
        /// pid joins <see cref="placedCarrierGhostPids"/> and the placement pass writes the pose.
        /// </summary>
        internal static Vessel CreateGhostVesselFromPlacedPoint(
            int recordingIndex,
            IPlaybackTrajectory traj,
            TrajectoryPoint point,
            double ut,
            out bool retryLater)
        {
            retryLater = false;
            if (traj == null) return null;

            if (IsSuppressedByActiveSession(recordingIndex))
            {
                RemoveGhostVesselForRecording(recordingIndex, "session-suppressed subtree");
                return null;
            }
            if (IsStateVectorGhostDeferredForActiveReFlySession(recordingIndex, out string deferredSessionKey))
            {
                retryLater = true;
                LogPlacedCreateDecision("create-placed-deferred", recordingIndex, traj, point, ut,
                    string.Format(ic, "active-refly-deferred-session session={0} retryLater=true",
                        deferredSessionKey), info: false);
                return null;
            }
            if (vesselsByRecordingIndex.TryGetValue(recordingIndex, out Vessel existing))
                return existing;

            CelestialBody body = FindBodyByName(point.bodyName);
            if (body == null)
            {
                LogPlacedCreateDecision("create-placed-miss", recordingIndex, traj, point, ut,
                    "body-not-found", info: false);
                return null;
            }

            // A ship that waits is placed as it stood at its end: its recorded anchor has no pose past that.
            StateVectorWorldFrame resolution = ResolveStateVectorWorldPosition(
                traj, point, body, Math.Min(ut, traj.EndUT), allowOrbitalCheckpointStateVector: true);
            if (!resolution.Resolved)
            {
                retryLater = ShouldRetryStateVectorCreationAfterResolutionMiss(resolution);
                LogPlacedCreateDecision("create-placed-skip", recordingIndex, traj, point, ut,
                    string.Format(ic, "{0} branch={1} retryLater={2}",
                        resolution.FailureReason ?? "(null)", resolution.Branch ?? "(null)",
                        retryLater),
                    info: false);
                return null;
            }

            IReadOnlyList<RecordingTree> searchTrees = ComposeSearchTreesForReFlySuppression(
                RecordingStore.CommittedTrees,
                PendingTreeSlot.HasPendingTree ? PendingTreeSlot.PendingTree : null);
            if (ShouldSuppressStateVectorProtoVesselForActiveReFlyAtCreateTime(
                    SessionSuppressionState.ActiveMarker,
                    resolution.Branch,
                    resolution.AnchorPid,
                    traj,
                    ut,
                    ShipRowId.Recorded(traj.RecordingId),
                    RecordingStore.CommittedRecordings,
                    searchTrees,
                    out string activeReFlySuppressReason))
            {
                MarkStateVectorGhostDeferredForActiveReFly(recordingIndex);
                retryLater = true;
                LogPlacedCreateDecision("create-placed-suppressed", recordingIndex, traj, point, ut,
                    string.Format(ic, "{0} retryLater=true", activeReFlySuppressReason), info: true);
                return null;
            }

            Vector3d worldPos = resolution.WorldPos;
            Vector3d recordedVel = ResolveStateVectorSeedVelocity(
                traj, point, body, resolution, "create-placed", recordingIndex);
            Vector3d seed = GhostIconPlacement.ComputeCarrierSeedVelocity(
                worldPos - body.position, recordedVel, body.angularVelocity, out bool nudged);

            Orbit orbit = new Orbit();
            OrbitReseed.FromWorldPosAndRecordedVelocity(orbit, body, worldPos, seed, ut);
            if (OrbitReseed.HasNonFiniteOrbitElement(orbit, out string nonFinite))
            {
                retryLater = true;
                LogPlacedCreateDecision("create-placed-refused", recordingIndex, traj, point, ut,
                    string.Format(ic, "carrier-not-finite elements={0} nudged={1} retryLater=true",
                        nonFinite, nudged),
                    info: false);
                return null;
            }

            string logContext = string.Format(ic,
                "recording #{0} (placed carrier alt={1:F0} spd={2:F1} frame={3})",
                recordingIndex, point.altitude, point.velocity.magnitude, resolution.Branch);
            Vessel vessel = BuildAndLoadGhostProtoVesselCore(
                traj,
                orbit,
                body,
                logContext,
                "placed-carrier",
                string.Format(ic,
                    "stateBody={0} stateUT={1:F1} stateAlt={2:F0} stateSpeed={3:F1} frame={4} nudged={5}",
                    point.bodyName ?? "(null)", ut, point.altitude, point.velocity.magnitude,
                    resolution.Branch, nudged));
            if (vessel == null)
                return null;

            TrackRecordingGhostVessel(recordingIndex, traj, vessel);
            lifecycleCreatedThisTick++;
            placedCarrierGhostPids.Add(vessel.persistentId);
            LogPlacedCreateDecision("create-placed-done", recordingIndex, traj, point, ut,
                string.Format(ic, "pid={0} branch={1} nudged={2} formatV={3}",
                    vessel.persistentId, MapResolutionBranch(resolution.Branch), nudged,
                    traj.RecordingFormatVersion),
                info: true);
            StashLastKnownFrame(recordingIndex, new LastKnownGhostFrame
            {
                RecordingId = traj.RecordingId,
                VesselName = traj.VesselName,
                GhostPid = vessel.persistentId,
                Source = "Placed",
                Branch = MapResolutionBranch(resolution.Branch),
                Body = body.name,
                WorldPos = worldPos,
                AnchorPid = resolution.AnchorPid,
                LastUT = ut
            });
            return vessel;
        }

        private static void LogPlacedCreateDecision(
            string kind, int recordingIndex, IPlaybackTrajectory traj, TrajectoryPoint point,
            double ut, string reason, bool info)
        {
            var fields = NewDecisionFields(kind);
            fields.RecordingId = traj?.RecordingId;
            fields.RecordingIndex = recordingIndex;
            fields.VesselName = traj?.VesselName;
            fields.Source = "Placed";
            fields.Body = point.bodyName;
            fields.StateVecAlt = point.altitude;
            fields.StateVecSpeed = point.velocity.magnitude;
            fields.UT = ut;
            fields.Reason = reason;
            string line = BuildGhostMapDecisionLine(fields);
            if (info)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.VerboseRateLimited(Tag,
                    "placed-create-" + kind + "-" + (traj?.RecordingId ?? recordingIndex.ToString(ic)),
                    line, 5.0);
        }

        /// <summary>
        /// The mode switch of a live map vessel from its conic to Placed (map icons step 8): the
        /// vessel stays, its pid joins the carrier set, and its stored conic bounds are dropped so
        /// no branch reads the stale conic as a window. The vessel's name, type and pid are
        /// unchanged, so nothing that keys on them needs a refresh.
        /// </summary>
        internal static void MarkGhostVesselPlaced(int recordingIndex, string fromReason, double ut)
        {
            if (!vesselsByRecordingIndex.TryGetValue(recordingIndex, out Vessel vessel) || vessel == null)
                return;
            uint pid = vessel.persistentId;
            bool added = placedCarrierGhostPids.Add(pid);
            ghostOrbitBounds.Remove(pid);
            ghostBodyFrameOrbitBounds.Remove(pid);
            ghostOrbitLoopShiftedPids.Remove(pid);
            ghostOrbitEpochShift.Remove(pid);
            ghostOrbitLiveClockEpoch.Remove(pid);
            if (added)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "Map ghost mode switch: idx={0} pid={1} conic -> placed (was {2}) ut={3:F1}",
                    recordingIndex, pid, fromReason ?? "(none)", ut));
            }
        }

        /// <summary>
        /// The mode switch back from Placed (map icons step 8): a conic source was applied to the
        /// live vessel in place, so its orbit is a path again.
        /// </summary>
        internal static void ClearGhostVesselPlaced(int recordingIndex, TrackingStationGhostSource source, double ut)
        {
            if (!vesselsByRecordingIndex.TryGetValue(recordingIndex, out Vessel vessel) || vessel == null)
                return;
            if (placedCarrierGhostPids.Remove(vessel.persistentId))
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "Map ghost mode switch: idx={0} pid={1} placed -> conic source={2} ut={3:F1}",
                    recordingIndex, vessel.persistentId, source, ut));
            }
        }
    }
}
