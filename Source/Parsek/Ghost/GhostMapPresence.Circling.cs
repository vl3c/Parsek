using System;
using System.Collections.Generic;

namespace Parsek
{
    // [ERS-exempt] reason: the map vessels are keyed on the raw committed index, and the ship that
    // circles is told by its recorded samples, read at that index and nowhere else.
    //
    // The map half of a route ship circling between the two parts of its departure burn
    // (GhostPlaybackLogic.Circling.cs). The ship is on recorded points at the held instant, so its map
    // vessel is Placed there, with no line. While it circles it runs on the circling orbit instead,
    // like on any recorded segment, and it is Placed again when the clock runs on.
    internal static partial class GhostMapPresence
    {
        // How far before the held instant the circling segment starts: the head stands at that
        // instant, which must be inside the segment and not its edge.
        internal const double CirclingSegmentMarginSeconds = 0.01;
        // Below this difference a turned node longitude is the same orbit (millimetres).
        private const double CirclingSameTurnDegrees = 1e-7;

        /// <summary>What the map keeps of the ghosts that circle now.</summary>
        internal sealed class CirclingMapState
        {
            /// <summary>The map vessels on a circling orbit, by committed index.</summary>
            internal readonly Dictionary<int, CirclingMapVessel> Vessels = new Dictionary<int, CirclingMapVessel>();
            /// <summary>The segment list each circling recording is drawn from, by recording id.</summary>
            internal readonly Dictionary<string, CirclingSegmentList> Lists =
                new Dictionary<string, CirclingSegmentList>(StringComparer.Ordinal);
            internal readonly LoopTurnBackBodiesCache Bodies = new LoopTurnBackBodiesCache();
            internal readonly List<int> Scratch = new List<int>();
            internal LoopCirclingLog Log = new LoopCirclingLog("map");

            internal void Clear()
            {
                Vessels.Clear();
                Lists.Clear();
                Log = new LoopCirclingLog("map");
            }
        }

        /// <summary>A map vessel on its circling orbit and what was last applied to it.</summary>
        internal struct CirclingMapVessel
        {
            internal IPlaybackTrajectory Trajectory;
            internal uint Pid;
            internal List<OrbitSegment> Segments;
            internal double EpochShift;
        }

        /// <summary>One recording's list while it circles, kept so its reference is one for the whole wait.</summary>
        internal struct CirclingSegmentList
        {
            internal List<OrbitSegment> Recorded;
            internal List<OrbitSegment> Segments;
        }

        internal static readonly CirclingMapState circlingMap = new CirclingMapState();

        /// <summary>
        /// The segments the map draws a recording by while it circles: what it flew up to the held
        /// instant, then <paramref name="circlingSegment"/>. Its later segments are laps ahead and are
        /// left out. Pure.
        /// </summary>
        internal static List<OrbitSegment> BuildCirclingSegments(
            List<OrbitSegment> recorded, in OrbitSegment circlingSegment)
        {
            var list = new List<OrbitSegment>();
            for (int i = 0; recorded != null && i < recorded.Count; i++)
            {
                OrbitSegment flown = recorded[i];
                if (flown.startUT >= circlingSegment.startUT)
                    break;
                flown.endUT = Math.Min(flown.endUT, circlingSegment.startUT);
                list.Add(flown);
            }
            list.Add(circlingSegment);
            return list;
        }

        /// <summary>
        /// The circling orbit as a map segment: from just before the held instant to the end of the
        /// wait, so an icon that runs on by itself stays inside it, with the node moved by
        /// <paramref name="turnSeconds"/> of the body's turn (<see cref="LoopTurnBack.CirclingOrbitTurn"/>). Pure.
        /// </summary>
        internal static OrbitSegment CirclingMapSegment(LoopCircling circling, double turnSeconds, CelestialBody body)
        {
            OrbitSegment segment = GhostPlaybackLogic.TurnOrbitSegmentWithPlanet(circling.Orbit, turnSeconds, body);
            segment.startUT = circling.HoldUT - CirclingSegmentMarginSeconds;
            return segment;
        }

        /// <summary>
        /// The segment list of committed member <paramref name="committedIndex"/> while it circles at
        /// <paramref name="liveUT"/>: one list object from the first burn to the second, so every
        /// reader that compares the reference sees a change at both. False for every other member and
        /// moment.
        /// </summary>
        internal static bool TryResolveCirclingSegments(
            int committedIndex, double liveUT, GhostPlaybackLogic.LoopUnitSet units,
            out List<OrbitSegment> segments, out LoopCircling circling, out double sampleUT)
        {
            segments = null;
            circling = null;
            sampleUT = liveUT;
            if (!GhostPlaybackLogic.MayCircleNow(committedIndex, liveUT, units))
                return false;
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            Recording rec = committed != null && committedIndex >= 0 && committedIndex < committed.Count
                ? committed[committedIndex] : null;
            if (rec == null)
                return false;
            sampleUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                committedIndex, rec.StartUT, rec.EndUT, liveUT, units, out bool hidden);
            if (hidden || !GhostPlaybackLogic.TryGetCirclingOrbit(
                    committedIndex, rec, liveUT, sampleUT, units, out circling))
                return false;
            LoopTurnBack turnBack = ResolveCommittedSampleLoopTurnBack(
                committedIndex, liveUT, sampleUT, units, circlingMap.Bodies);
            // A path that turns as a whole has every conic of its list turned by the reader, this one too.
            double turnSeconds = turnBack.TurnsWithGround ? 0.0 : turnBack.CirclingOrbitTurn(circling).Seconds;
            segments = GetCirclingSegments(
                rec.RecordingId, FlownOrbits(committedIndex, rec, liveUT, units), CirclingMapSegment(circling, turnSeconds,
                    turnSeconds != 0.0 ? FindBodyByName(circling.Orbit.bodyName) : null));
            return true;
        }

        // What the ship flew before the wait, on a launch of a tour turned with its part of the flight.
        private static List<OrbitSegment> FlownOrbits(int index, Recording rec, double liveUT, GhostPlaybackLogic.LoopUnitSet units)
            => units.TryGetUnitForMember(index, out GhostPlaybackLogic.LoopUnit unit) && unit.DrawsEachLaunch
                ? unit.PathOf(GhostPlaybackLogic.ResolveReaimWindow(unit, liveUT))?.OrbitsOf(index, rec.OrbitSegments) ?? rec.OrbitSegments
                : rec.OrbitSegments;

        private static List<OrbitSegment> GetCirclingSegments(
            string recordingId, List<OrbitSegment> recorded, in OrbitSegment segment)
        {
            if (circlingMap.Lists.TryGetValue(recordingId, out CirclingSegmentList kept)
                && ReferenceEquals(kept.Recorded, recorded)
                && IsSameCirclingSegment(kept.Segments[kept.Segments.Count - 1], segment))
                return kept.Segments;
            kept = new CirclingSegmentList
            {
                Recorded = recorded,
                Segments = BuildCirclingSegments(recorded, segment),
            };
            circlingMap.Lists[recordingId] = kept;
            return kept.Segments;
        }

        private static bool IsSameCirclingSegment(in OrbitSegment a, in OrbitSegment b)
            => a.startUT == b.startUT && a.endUT == b.endUT && a.epoch == b.epoch
                && a.semiMajorAxis == b.semiMajorAxis && a.eccentricity == b.eccentricity
                && a.inclination == b.inclination && a.meanAnomalyAtEpoch == b.meanAnomalyAtEpoch
                && a.argumentOfPeriapsis == b.argumentOfPeriapsis
                && Math.Abs(a.longitudeOfAscendingNode - b.longitudeOfAscendingNode) <= CirclingSameTurnDegrees
                && string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal);

        /// <summary>
        /// What joins the Director's chain key while <paramref name="effective"/> is a circling list:
        /// never 0, and another value for another orbit. A chain key otherwise reads only the recorded
        /// counts, which a wait does not change. Pure.
        /// </summary>
        internal static ulong CirclingDigest(List<OrbitSegment> effective) => OrbitListDigest(effective, lastOnly: true);

        /// <summary>Names a list of orbits by its values: 0 only for an empty one. Pure.</summary>
        internal static ulong OrbitListDigest(List<OrbitSegment> effective, bool lastOnly = false)
        {
            if (effective == null || effective.Count == 0)
                return 0UL;
            ulong hash = 14695981039346656037UL;
            for (int i = lastOnly ? effective.Count - 1 : 0; i < effective.Count; i++)
            {
                OrbitSegment s = effective[i];
                hash = Mix(Mix(Mix(Mix(hash, s.startUT), s.endUT), s.semiMajorAxis), s.longitudeOfAscendingNode);
                hash = Mix(Mix(Mix(Mix(Mix(hash, s.inclination), s.eccentricity), s.argumentOfPeriapsis),
                    s.meanAnomalyAtEpoch), s.epoch);
            }
            return hash | 1UL;
        }

        private static ulong Mix(ulong hash, double value)
            => (hash ^ (ulong)BitConverter.DoubleToInt64Bits(value)) * 1099511628211UL;

        /// <summary>
        /// The seconds a circling member's map vessel runs ahead of its held sample: 0 for every
        /// other member, moment and source.
        /// </summary>
        private static double CirclingMapLeadSeconds(
            int index, IPlaybackTrajectory traj, double currentUT, double effUT, GhostPlaybackLogic.LoopUnitSet units)
            => GhostPlaybackLogic.TryGetCirclingOrbit(index, traj, currentUT, effUT, units, out LoopCircling circling)
                ? circling.LeadSeconds : 0.0;

        /// <summary>True while committed index <paramref name="index"/>'s map vessel is on its circling
        /// orbit, driven by <see cref="RunCirclingMapPass"/> and by no other map pass.</summary>
        internal static bool IsCirclingMapVessel(int index) => circlingMap.Vessels.ContainsKey(index);

        /// <summary>
        /// Every frame, before the other map passes: puts the map vessel of each member that circles
        /// on its orbit and takes it out of their stores, and hands it back to the Placed mode when
        /// the clock runs on. Per frame because both burns can fall between two lifecycle ticks.
        /// </summary>
        internal static void RunCirclingMapPass(
            double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits, bool trackingStation)
        {
            if (circlingMap.Vessels.Count == 0 && (loopUnits == null || loopUnits.Count == 0))
                return;
            List<int> indices = circlingMap.Scratch;
            indices.Clear();
            foreach (int index in vesselsByRecordingIndex.Keys)
                if (GhostPlaybackLogic.MayCircleNow(index, currentUT, loopUnits)
                    && !circlingMap.Vessels.ContainsKey(index))
                    indices.Add(index);
            indices.AddRange(circlingMap.Vessels.Keys);
            for (int i = 0; i < indices.Count; i++)
                RefreshCirclingMapVessel(indices[i], currentUT, loopUnits, trackingStation);
            indices.Clear();
        }

        private static void RefreshCirclingMapVessel(
            int index, double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits, bool trackingStation)
        {
            bool was = circlingMap.Vessels.TryGetValue(index, out CirclingMapVessel on);
            if (!vesselsByRecordingIndex.TryGetValue(index, out Vessel vessel) || vessel == null)
            {
                circlingMap.Vessels.Remove(index);
                circlingMap.Log.Note(on.Trajectory?.RecordingId, null);
                return;
            }
            if (!TryResolveCirclingSegments(index, currentUT, loopUnits,
                    out List<OrbitSegment> segments, out LoopCircling circling, out double effUT)
                || FindBodyByName(circling.Orbit.bodyName) == null)
            {
                if (!was)
                    return;
                circlingMap.Vessels.Remove(index);
                circlingMap.Log.Note(on.Trajectory?.RecordingId, null);
                if (trackingStation)
                    trackingStationPlacedTrajectories[index] = on.Trajectory;
                else
                    flightPlacedMapVessels[index] = new PendingMapVessel(
                        on.Trajectory, allowSoiGapStateVectorFallback: false, expectedSoiGapBody: null);
                MarkGhostVesselPlaced(index, "circling-ends", currentUT);
                return;
            }

            IPlaybackTrajectory traj = RecordingStore.CommittedRecordings[index];
            DropFromOtherMapPasses(index);
            uint pid = vessel.persistentId;
            double shift = ResolveMapLoopEpochShift(
                index, traj, TrackingStationGhostSource.Segment, currentUT, effUT, loopUnits);
            if (!was || on.Pid != pid || !ReferenceEquals(on.Segments, segments)
                || Math.Abs(on.EpochShift - shift) > 1e-6
                || !ghostOrbitBounds.ContainsKey(pid) || placedCarrierGhostPids.Contains(pid))
            {
                DriveGhostOrbitForLoopSample(
                    index, traj, segments[segments.Count - 1], TrackingStationGhostSource.Segment,
                    currentUT, effUT, loopUnits, effectiveOrbitSegments: segments);
                ClearGhostVesselPlaced(index, TrackingStationGhostSource.Segment, currentUT);
                circlingMap.Vessels[index] = new CirclingMapVessel
                {
                    Trajectory = traj, Pid = pid, Segments = segments, EpochShift = shift,
                };
            }
            circlingMap.Log.Note(traj.RecordingId, circling);
            if (ParsekLog.WritesVerbose)
                ParsekLog.VerboseRateLimited(Tag, "map-circling|" + traj.RecordingId,
                    () => LoopCircling.FormatDrawn("map", traj.RecordingId, circling,
                        vessel.orbit != null ? vessel.orbit.radius : double.NaN), 5.0);
        }

        // The other passes would put the vessel on what the recording holds at the held instant.
        private static void DropFromOtherMapPasses(int index)
        {
            flightPlacedMapVessels.Remove(index);
            flightLastMapOrbitByIndex.Remove(index);
            flightStateVectorOrbitTrajectories.Remove(index);
            flightSoiGapStateVectorExpectedBodies.Remove(index);
            trackingStationPlacedTrajectories.Remove(index);
            trackingStationStateVectorOrbitTrajectories.Remove(index);
        }
    }
}
