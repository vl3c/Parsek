using System.Collections.Generic;
using Parsek.MapRender;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The live half of the crossing census (<see cref="SeamCrossingTracker"/>): reads each map
    /// ghost's drawn orbit once per frame, resolves positions through stock <c>Orbit</c> and writes
    /// the census lines. Runs only with <c>mapRenderTracing</c> on.
    /// </summary>
    internal sealed partial class MapRenderProbe : SeamCrossingTracker.IGeometry
    {
        private SeamCrossingTracker seamCrossings;
        private SeamCrossingTracker SeamCrossings =>
            seamCrossings ?? (seamCrossings = new SeamCrossingTracker(this));
        private readonly SeamCycleTokens seamCycles = new SeamCycleTokens();
        // The loop unit each ghost was last seen under: a unit is known only while the ghost has a
        // fresh orbit seed.
        private readonly Dictionary<uint, GhostPlaybackLogic.LoopUnit> seamUnitByPid =
            new Dictionary<uint, GhostPlaybackLogic.LoopUnit>();
        private readonly SeamLoopShifts seamShifts = new SeamLoopShifts();
        private readonly List<SeamCrossingTracker.Crossing> seamCrossingScratch =
            new List<SeamCrossingTracker.Crossing>();
        private readonly Dictionary<string, Recording> nextRecordingById =
            new Dictionary<string, Recording>(System.StringComparer.Ordinal);
        private int nextRecordingStateVersion = -1;

        private void ClearSeamCrossingState()
        {
            SeamCrossings.Clear();
            seamCycles.Clear();
            seamUnitByPid.Clear();
            seamShifts.Clear();
            seamCrossingScratch.Clear();
            nextRecordingById.Clear();
            seedBehindFrames.Clear();
        }

        // Frames in a row each ghost's orbit has not been the one its fresh seed asks for.
        private readonly Dictionary<uint, int> seedBehindFrames = new Dictionary<uint, int>();

        /// <summary>
        /// Pure: does the endpoint census wait, because the drawn orbit is not yet the one the
        /// Director's seed asks for? The seed is this frame's and the icon drive puts it on the orbit on
        /// the next physics tick, so on the first frame of a transfer's second arc the orbit is still the
        /// first one, which ends at the bend and never reaches the destination. A recorded leg waits too:
        /// a clock jump leaves the orbit of before it for a frame, and a new map orbit carries its stored
        /// piece's epoch where the leg is joined. Told by the epoch, as the crossing census tells it.
        /// A wait is short: an orbit that is still another one after
        /// <see cref="SeamCrossingTracker.LateBodyChangeFrames"/> frames is what the map shows, and is
        /// measured.
        /// </summary>
        internal static bool WaitsForSeedOrbit(
            double renderedEpoch, OrbitSegment? seed, double loopShift, ref int framesBehind)
        {
            if (!seed.HasValue
                || SeamEndpointOracle.IsEpochOnLiveClock(renderedEpoch, seed.Value.epoch, loopShift, out bool raw)
                || raw)
            {
                framesBehind = 0;
                return false;
            }
            return ++framesBehind <= SeamCrossingTracker.LateBodyChangeFrames;
        }

        private bool WaitsForSeedOrbit(uint pid, double renderedEpoch, OrbitSegment? seed, double loopShift)
        {
            seedBehindFrames.TryGetValue(pid, out int frames);
            bool waits = WaitsForSeedOrbit(renderedEpoch, seed, loopShift, ref frames);
            if (frames == 0)
                seedBehindFrames.Remove(pid);
            else
                seedBehindFrames[pid] = frames;
            return waits;
        }

        private void CountSeamEndpointNotOffered(string reason)
        {
            seamEndpointNotOfferedCount++;
            CountSeamEndpointSkip(reason);
        }

        private static int SumSkips(Dictionary<string, int> counts)
        {
            int total = 0;
            foreach (KeyValuePair<string, int> kv in counts)
                total += kv.Value;
            return total;
        }

        /// <summary>The once-per-onset key of one seam raise.</summary>
        internal static string FormatSeamSignature(
            string fromBody, string toBody, double recordedSeamUT, string cycle)
        {
            return string.Format(ic, "{0}>{1}@{2}#{3}", fromBody ?? "?", toBody ?? "?",
                MapRenderTrace.FormatDouble(recordedSeamUT, "F0"), cycle ?? "?");
        }

        // Which launch the ghost replays (SeamCycleTokens); freshUnit is the loop unit of its fresh
        // seed. Idempotent within a frame.
        private string ResolveSeamCycle(uint pid, double currentUT, GhostPlaybackLogic.LoopUnit? freshUnit)
        {
            long? copy = GhostMapPresence.TryGetOverlapCycleForPid(pid, out int _, out long copyCycle)
                ? copyCycle
                : (long?)null;
            double headUT = ResolveFaithfulLookupUT(currentUT, ResolveSeamShift(pid, out bool _));
            return ResolveSeamCycleToken(
                seamCycles, seamUnitByPid, pid, currentUT, headUT, copy, freshUnit);
        }

        /// <summary>The launch token of this frame. <paramref name="freshUnit"/>, null when the ghost
        /// has no fresh seed, counts from this call on.</summary>
        internal static string ResolveSeamCycleToken(
            SeamCycleTokens tokens, Dictionary<uint, GhostPlaybackLogic.LoopUnit> unitByPid,
            uint pid, double currentUT, double headUT, long? copyCycle,
            GhostPlaybackLogic.LoopUnit? freshUnit)
        {
            if (freshUnit.HasValue)
                unitByPid[pid] = freshUnit.Value;
            long? unitCycle = null;
            if (!copyCycle.HasValue && unitByPid.TryGetValue(pid, out GhostPlaybackLogic.LoopUnit unit)
                && GhostPlaybackLogic.TryComputeUnitLoopUT(unit, currentUT, out double _, out long cycle))
                unitCycle = cycle;
            return tokens.Resolve(pid, headUT, copyCycle, unitCycle);
        }

        private double ResolveSeamShift(uint pid, out bool standIn)
        {
            return seamShifts.Resolve(pid,
                GhostMapPresence.ghostOrbitEpochShift.TryGetValue(pid, out double registered)
                    ? registered
                    : (double?)null,
                out standIn);
        }

        /// <summary>
        /// PURE: is the ghost on its map conic this frame, as the seam measure reads it? Its icon or
        /// its stock line shows there, or the only thing that took it off is the zoom fade of a conic
        /// that dips under the ground (<see cref="GhostStockLineRule.HeldFadedOut"/>): a map looking
        /// at another planet fades every orbit there, and one above the ground is measured through
        /// that fade too.
        /// </summary>
        internal static bool IsOnConic(
            bool placed, bool standIn, bool iconSuppressed, bool lineActive, bool heldFadedOut)
        {
            return !placed && !standIn && (!iconSuppressed || lineActive || heldFadedOut);
        }

        private static bool DrawsOwnOrbits(in GhostPlaybackLogic.LoopUnit unit, string recId, double currentUT)
            => GhostPlaybackLogic.DrawsOwnOrbits(unit)
                || (GhostMapPresence.TryGetCommittedRecordingById(recId, out int member, out _)
                    && GhostMapPresence.PathChangeOnTheMap(member, currentUT) != null);

        private void ObserveSeamCrossing(Vessel v, uint pid, int frame, double currentUT)
        {
            OrbitDriver driver = v.orbitDriver;
            Orbit orbit = driver != null ? driver.orbit : null;
            CelestialBody body = orbit != null ? orbit.referenceBody : null;
            string recId = GhostMapPresence.FindRecordingIdByVesselPid(pid);
            if (body == null || string.IsNullOrEmpty(recId)
                || !GhostMapPresence.TryGetCommittedRecordingById(recId, out int member, out Recording rec))
                return;

            string cycle = ResolveSeamCycle(pid, currentUT,
                ShadowRenderDriver.TryGetFreshStockConicSeedLoopUnit(
                    pid, frame, out GhostPlaybackLogic.LoopUnit fresh)
                    ? fresh
                    : (GhostPlaybackLogic.LoopUnit?)null);
            double shift = ResolveSeamShift(pid, out bool standIn);
            bool hasPlacement = GhostIconPlacement.TryGetThisFrame(pid, frame, out GhostIconPlacement placement);
            bool placed = hasPlacement && placement.Mode == GhostIconMode.Placed;
            bool fadedOut = hasPlacement && placement.LineRule == GhostStockLineRule.HeldFadedOut;

            seamCrossingScratch.Clear();
            bool inUnit = seamUnitByPid.TryGetValue(pid, out GhostPlaybackLogic.LoopUnit unit);
            ILaunchPath path = inUnit ? unit.PathOf(GhostPlaybackLogic.ResolveReaimWindow(unit, currentUT)) : null;
            List<OrbitSegment> flown = path?.OrbitsOf(member, rec.OrbitSegments)
                ?? (inUnit ? GhostPlaybackLogic.AimedOrRecordedSegments(unit, rec, currentUT) : rec.OrbitSegments);
            var sample = new SeamCrossingTracker.Sample
            {
                Pid = pid,
                RecId = recId,
                Cycle = cycle,
                HeadUT = ResolveFaithfulLookupUT(currentUT, shift),
                Shift = shift,
                Conic = new OrbitSegment
                {
                    inclination = orbit.inclination,
                    eccentricity = orbit.eccentricity,
                    semiMajorAxis = orbit.semiMajorAxis,
                    longitudeOfAscendingNode = orbit.LAN,
                    argumentOfPeriapsis = orbit.argumentOfPeriapsis,
                    meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch,
                    epoch = orbit.epoch,
                    bodyName = body.bodyName,
                },
                Seed = ShadowRenderDriver.TryGetFreshStockConicSeed(
                    pid, frame, out OrbitSegment seed, out string _)
                    ? seed
                    : (OrbitSegment?)null,
                OnConic = IsOnConic(placed, standIn, GhostMapPresence.IsIconSuppressed(pid),
                    ReadLineActive(v.orbitRenderer) == "True", fadedOut),
                Reaimed = inUnit && unit.IsReaim,
                Segments = GhostMapPresence.PathChangeOnTheMap(member, currentUT)?.OrbitsOf(flown) ?? flown,
                LaunchLegs = path != null,
            };
            SeamCrossings.Observe(inUnit && !GhostMapPresence.TryGetOverlapCycleForPid(pid, out int _, out long _)
                ? SeamCrossingTracker.OnStandingClock(sample, unit, currentUT) : sample, seamCrossingScratch);
            EmitSeamCrossings();
            if (SeamCrossings.TryGetJoin(out SeamCrossingTracker.Join arcs))
                ParsekLog.Verbose(MapRenderTrace.Tag, SeamCrossingTracker.FormatJoin(arcs));
        }

        private void BeginSeamCrossingFrame(HashSet<uint> livePids)
        {
            seamCrossingScratch.Clear();
            SeamCrossings.BeginFrame(livePids, seamCrossingScratch);
            EmitSeamCrossings();
        }

        private void EmitSeamCrossings()
        {
            if (seamCrossingScratch.Count == 0)
                return;
            for (int i = 0; i < seamCrossingScratch.Count; i++)
                ParsekLog.Verbose(MapRenderTrace.Tag,
                    SeamCrossingTracker.FormatCrossing(seamCrossingScratch[i]));
            ParsekLog.Verbose(MapRenderTrace.Tag, SeamCrossings.FormatCensus());
        }

        // The next recording of the vessel, or null; asked several times per ghost per frame, resolved
        // once per committed-list state.
        private Recording NextRecordingOf(string recId)
        {
            if (nextRecordingStateVersion != RecordingStore.StateVersion)
            {
                nextRecordingById.Clear();
                nextRecordingStateVersion = RecordingStore.StateVersion;
            }
            if (string.IsNullOrEmpty(recId))
                return null;
            if (!nextRecordingById.TryGetValue(recId, out Recording next))
            {
                if (GhostMapPresence.TryGetCommittedRecordingById(recId, out int _, out Recording rec))
                    GhostMapPresence.TryResolveNextRecordingOfVessel(rec, out next);
                nextRecordingById[recId] = next;
            }
            return next;
        }

        // --- SeamCrossingTracker.IGeometry: stock orbits and bodies ---

        bool SeamCrossingTracker.IGeometry.TryGapMeters(OrbitSegment oldConic, double oldReadUT,
            OrbitSegment newConic, double newReadUT, double liveUT, out double meters)
        {
            meters = double.NaN;
            CelestialBody oldBody = ResolveBodyByName(oldConic.bodyName);
            CelestialBody newBody = ResolveBodyByName(newConic.bodyName);
            if (oldBody == null || newBody == null)
                return false;
            Orbit from = BuildPhaseMatchedReferenceOrbit(oldConic, oldBody, 0.0);
            Orbit to = BuildPhaseMatchedReferenceOrbit(newConic, newBody, 0.0);
            if (from == null || to == null)
                return false;
            try
            {
                // Orbit positions are Zup and body-relative; true body positions are world.
                Vector3d a = from.getRelativePositionAtUT(oldReadUT).xzy
                    + oldBody.getTruePositionAtUT(liveUT);
                Vector3d b = to.getRelativePositionAtUT(newReadUT).xzy
                    + newBody.getTruePositionAtUT(liveUT);
                meters = (a - b).magnitude;
                return true;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        double SeamCrossingTracker.IGeometry.SoiRadius(string bodyName)
        {
            CelestialBody body = ResolveBodyByName(bodyName);
            return body != null ? body.sphereOfInfluence : double.NaN;
        }

        double SeamCrossingTracker.IGeometry.PhaseLockAllowance(string bodyName, double shift)
        {
            SeamEndpointOracle.RatioToleranceDecision d = ResolveSeamRatioTolerance(
                faithfulSeed: true, shiftedClock: true, loopShiftSeconds: shift,
                destinationBodyName: bodyName, bodyInfo: FlightGlobalsBodyInfo.Instance);
            return d.Source == SeamEndpointOracle.ToleranceSourcePhaseLock
                ? d.Tolerance - SeamEndpointOracle.DefaultRatioTolerance
                : 0.0;
        }

        bool SeamCrossingTracker.IGeometry.TryNextRecording(
            string recId, out string nextRecId, out IReadOnlyList<OrbitSegment> legs)
        {
            Recording next = NextRecordingOf(recId);
            nextRecId = next?.RecordingId;
            legs = next?.OrbitSegments;
            return !string.IsNullOrEmpty(nextRecId);
        }
    }
}
