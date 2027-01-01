using System;
using System.Collections.Generic;
using Parsek.Rendering;
using UnityEngine;

namespace Parsek
{
    internal struct RecordingStats
    {
        public double maxAltitude;
        public double maxSpeed;
        public double distanceTravelled;
        public int pointCount;
        public int orbitSegmentCount;
        public int partEventCount;
        public string primaryBody;
        public double maxRange;
    }

    /// <summary>
    /// Pure static math functions for trajectory recording and playback.
    /// </summary>
    public static partial class TrajectoryMath
    {
        /// <summary>Pure: unit vectors of an orbit's normal and of its periapsis, in the frame its
        /// elements are in.</summary>
        internal static void OrbitDirections(
            double inclinationDeg, double lanDeg, double argPeDeg, out Vector3d normal, out Vector3d periapsis)
        {
            double inc = inclinationDeg * Math.PI / 180.0;
            double lan = lanDeg * Math.PI / 180.0;
            double arg = argPeDeg * Math.PI / 180.0;
            double sinInc = Math.Sin(inc), cosInc = Math.Cos(inc);
            double sinLan = Math.Sin(lan), cosLan = Math.Cos(lan);
            double sinArg = Math.Sin(arg), cosArg = Math.Cos(arg);
            normal = new Vector3d(sinInc * sinLan, -sinInc * cosLan, cosInc);
            periapsis = new Vector3d(
                cosLan * cosArg - sinLan * sinArg * cosInc,
                sinLan * cosArg + cosLan * sinArg * cosInc,
                sinArg * sinInc);
        }

        internal const double MinUsableOrbitSemiMajorAxisMeters = 1.0;

        /// <summary>
        /// The longitude (degrees) at fraction <paramref name="t"/> between two body-fixed
        /// samples, along the shorter way round, so a step from 179.7 to -179.7 crosses 180 and
        /// not 0. A step of at most 180 degrees is the plain linear one, bit for bit. Degrees
        /// only: the "longitude" of a Relative section's point is metres, never pass one here.
        /// </summary>
        internal static double LerpLongitudeDegrees(double from, double to, double t)
        {
            double delta = to - from;
            if (!(Math.Abs(delta) > 180.0))
                return from + delta * t;
            delta %= 360.0;
            if (delta > 180.0) delta -= 360.0;
            else if (delta < -180.0) delta += 360.0;
            double lon = (from + delta * t) % 360.0;
            if (lon > 180.0) lon -= 360.0;
            else if (lon < -180.0) lon += 360.0;
            return lon;
        }

        /// <summary>
        /// Decides whether to record a trajectory point based on velocity changes,
        /// a min-interval floor, and a max-interval backstop. Pure function for testability.
        ///
        /// Gate order:
        ///   1. First point (lastRecordedUT &lt; 0) — always record
        ///   2. Max-interval backstop — always record after this long (overrides floor for
        ///      degenerate configs where minInterval &gt; maxInterval)
        ///   3. Min-interval floor — never record inside this window, regardless of velocity gates
        ///   4. Velocity direction / speed gates — opportunistic
        ///
        /// The min-interval floor caps worst-case sample rate during slow/jittery motion
        /// (EVA on surface, slow rovers, hovering aircraft) where the velocity gates can
        /// otherwise fire on every physics frame. Set minInterval = 0 to disable the floor.
        /// </summary>
        internal static bool ShouldRecordPoint(
            Vector3 currentVelocity, Vector3 lastVelocity,
            double currentUT, double lastRecordedUT,
            float minInterval, float maxInterval,
            float velDirThreshold, float speedThreshold)
        {
            // Always record the first point
            if (lastRecordedUT < 0)
                return true;

            double elapsed = currentUT - lastRecordedUT;

            // Max interval backstop — always record after this long.
            // Checked BEFORE the min floor so a degenerate config (minInterval > maxInterval)
            // still produces samples instead of starving the recording.
            if (elapsed >= maxInterval)
                return true;

            // Min interval floor — never record inside this window
            if (elapsed < minInterval)
                return false;

            float currentSpeed = currentVelocity.magnitude;
            float lastSpeed = lastVelocity.magnitude;

            // Velocity direction change (guard against zero vectors to avoid NaN)
            if (currentSpeed > 0.1f && lastSpeed > 0.1f)
            {
                float angle = Vector3.Angle(currentVelocity, lastVelocity);
                if (angle > velDirThreshold)
                    return true;
            }

            // Speed change (relative to last speed, with floor to avoid div-by-near-zero)
            float speedDelta = Mathf.Abs(currentSpeed - lastSpeed);
            float reference = Mathf.Max(lastSpeed, 0.1f);
            if (speedDelta / reference > speedThreshold)
                return true;

            return false;
        }

        /// <summary>
        /// Returns the index of the first point where the vessel has meaningfully moved
        /// from its initial position (altitude changed by >= altThreshold meters, or speed
        /// exceeds speedThreshold m/s). Returns 0 if the vessel is moving from the start
        /// or the list is too short.
        /// </summary>
        internal static int FindFirstMovingPoint(List<TrajectoryPoint> points,
            double altThreshold = 1.0, float speedThreshold = 5.0f)
        {
            if (points == null || points.Count < 2) return 0;
            double startAlt = points[0].altitude;
            for (int i = 0; i < points.Count; i++)
            {
                if (System.Math.Abs(points[i].altitude - startAlt) >= altThreshold)
                {
                    ParsekLog.Verbose("TrajectoryMath",
                        $"FindFirstMovingPoint: altitude trigger at index {i} " +
                        $"(alt={points[i].altitude:F1}, startAlt={startAlt:F1}, delta={System.Math.Abs(points[i].altitude - startAlt):F1})");
                    return i;
                }
                if (points[i].velocity.magnitude >= speedThreshold)
                {
                    ParsekLog.Verbose("TrajectoryMath",
                        $"FindFirstMovingPoint: speed trigger at index {i} " +
                        $"(speed={points[i].velocity.magnitude:F1}m/s, threshold={speedThreshold:F1})");
                    return i;
                }
            }
            // Vessel never moved significantly — keep all points
            ParsekLog.Verbose("TrajectoryMath",
                $"FindFirstMovingPoint: vessel never moved significantly across {points.Count} points, keeping all");
            return 0;
        }

        /// <summary>
        /// The recorded closed orbit a recording stands on at <paramref name="ut"/>: an unpredicted elliptic
        /// segment covers it and no recorded track section other than an on-rails one does. Pure.
        /// </summary>
        internal static bool TryFindFlownOrbitAt(
            List<TrackSection> sections, List<OrbitSegment> segments, double ut, out OrbitSegment orbit, bool openToo = false)
        {
            orbit = default(OrbitSegment);
            if (double.IsNaN(ut))
                return false;
            List<OrbitSegment> checkpoints = null;
            int sectionIdx = sections != null ? FindTrackSectionForUT(sections, ut) : -1;
            if (sectionIdx >= 0)
            {
                if (sections[sectionIdx].referenceFrame != ReferenceFrame.OrbitalCheckpoint)
                    return false;
                checkpoints = sections[sectionIdx].checkpoints;
            }
            return TryFindRecordedOrbit(checkpoints, ut, openToo, out orbit) || TryFindRecordedOrbit(segments, ut, openToo, out orbit);
        }

        private static bool TryFindRecordedOrbit(List<OrbitSegment> segments, double ut, bool openToo, out OrbitSegment orbit)
        {
            OrbitSegment? found = segments != null ? FindOrbitSegment(segments, ut) : null;
            orbit = found.GetValueOrDefault();
            return found.HasValue && (IsClosedRecordedOrbit(orbit) || (openToo && IsOpenRecordedOrbit(orbit)));
        }

        internal static bool IsOpenRecordedOrbit(in OrbitSegment segment)
            => !segment.isPredicted && segment.eccentricity > 1.0 && segment.semiMajorAxis < 0.0;

        internal static bool IsClosedRecordedOrbit(in OrbitSegment segment)
            => !segment.isPredicted && segment.eccentricity < 1.0 && segment.semiMajorAxis > 0.0;

        /// <summary>
        /// Find an orbit segment that covers the given UT. Returns null if none match.
        /// Linear scan — the list is tiny (typically 0-3 segments per recording).
        /// </summary>
        internal static OrbitSegment? FindOrbitSegment(List<OrbitSegment> segments, double ut)
        {
            int index = FindOrbitSegmentIndex(segments, ut);
            if (index < 0) return null;
            return segments[index];
        }

        /// <summary>
        /// The index of the segment <see cref="FindOrbitSegment"/> returns: the first one whose
        /// range covers <paramref name="ut"/> (half-open, except the last segment, which is
        /// closed at its endUT), or -1 when none does or the list is null.
        /// </summary>
        internal static int FindOrbitSegmentIndex(List<OrbitSegment> segments, double ut)
        {
            if (segments == null) return -1;
            for (int i = 0; i < segments.Count; i++)
            {
                bool inRange = (i == segments.Count - 1)
                    ? (ut >= segments[i].startUT && ut <= segments[i].endUT)
                    : (ut >= segments[i].startUT && ut < segments[i].endUT);
                if (inRange)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// The index of the first segment whose CLOSED range <c>[startUT, endUT]</c> covers
        /// <paramref name="ut"/>, or -1 when none does or the list is null. Unlike
        /// <see cref="FindOrbitSegmentIndex"/> every segment is closed at both ends, and a
        /// non-finite <paramref name="ut"/> is not rejected: a NaN fails both comparisons and
        /// so reads as covered by the first segment. This is the orbital-checkpoint anchor
        /// pose's segment pick (<see cref="ParsekFlight.TryResolveOrbitalCheckpointAnchorPose"/>).
        /// </summary>
        internal static int FindFirstOrbitSegmentIndexClosed(List<OrbitSegment> segments, double ut)
        {
            if (segments == null || segments.Count == 0)
                return -1;

            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment segment = segments[i];
                if (ut < segment.startUT || ut > segment.endUT)
                    continue;
                return i;
            }

            return -1;
        }

        /// <summary>
        /// The index <c>segments.IndexOf(segments[foundIndex])</c> returns, for a
        /// <paramref name="foundIndex"/> from <see cref="FindOrbitSegmentIndex"/> at
        /// <paramref name="ut"/>, without its per-element boxing on the common path
        /// (<see cref="OrbitSegment"/> has no <c>Equals</c>, so <c>IndexOf</c> boxes every
        /// element it compares and compares fields by reflection).
        /// <para>
        /// <c>IndexOf</c> can only return an earlier index j, for a segment equal to the found
        /// one in every field. Equal fields mean equal startUT and endUT (neither NaN: a NaN
        /// bound never covers a UT), so j covers <paramref name="ut"/> under the half-open test
        /// whenever the found index does under the same test, and the forward scan would have
        /// stopped at j first. The two tests differ only when the found index is the LAST
        /// segment (closed at endUT) and <paramref name="ut"/> is not below its endUT; only that
        /// edge calls <c>IndexOf</c>, so it keeps its exact result.
        /// </para>
        /// </summary>
        internal static int ResolveOrbitSegmentIndexOfFound(
            List<OrbitSegment> segments, int foundIndex, double ut)
        {
            if (foundIndex > 0
                && foundIndex == segments.Count - 1
                && !(ut < segments[foundIndex].endUT))
            {
                return segments.IndexOf(segments[foundIndex]);
            }
            return foundIndex;
        }

        /// <summary>
        /// Pure: enumerate the CROSS-BODY SOI seams of a recorded OrbitSegment
        /// chain — every adjacent pair whose bodies differ and whose endUT /
        /// startUT touch within <paramref name="adjacencyToleranceSeconds"/>.
        /// Returns (indexBefore, indexAfter, seamUT) triples in recorded
        /// order; seamUT is the AFTER segment's startUT (the instant the new
        /// SOI's elements take over, which is where a playback seam teleport
        /// would surface). Pairs separated by a gap wider than the tolerance
        /// are NOT seams — a burn or a recording pause sits between them and
        /// position continuity across it is not a recorded property.
        ///
        /// <para>
        /// The soi-crossing-playback (D6) cells gate on this enumeration over
        /// the looped-interplanetary corpus recording; headless generator
        /// tests pin it against the fixture's two known seams. Same-body
        /// adjacency (segment splits within one SOI) is deliberately excluded:
        /// those boundaries are covered by the map-display carry helpers
        /// above, and this enumerator's single job is the SOI handoff.
        /// </para>
        /// </summary>
        internal static List<(int beforeIndex, int afterIndex, double seamUT)>
            FindCrossBodySoiSeams(List<OrbitSegment> segments,
                                  double adjacencyToleranceSeconds = 1.0)
        {
            var seams = new List<(int, int, double)>();
            if (segments == null || segments.Count < 2)
                return seams;
            for (int i = 0; i + 1 < segments.Count; i++)
            {
                OrbitSegment before = segments[i];
                OrbitSegment after = segments[i + 1];
                if (string.IsNullOrEmpty(before.bodyName)
                    || string.IsNullOrEmpty(after.bodyName)
                    || string.Equals(before.bodyName, after.bodyName,
                                     System.StringComparison.Ordinal))
                    continue;
                double gap = after.startUT - before.endUT;
                if (!IsFinite(gap)
                    || System.Math.Abs(gap) > adjacencyToleranceSeconds)
                    continue;
                seams.Add((i, i + 1, after.startUT));
            }
            return seams;
        }

        /// <summary>
        /// EPOCH-CONSISTENT across reference frames: resolves a segment list at
        /// <paramref name="ut"/> through stock
        /// <c>Orbit.getTruePositionAtUT</c>, which recursively propagates the
        /// REFERENCE BODY to the same UT (decompiled 1.12.5:
        /// <c>getRelativePositionAtUT(UT).xzy + referenceBody.getTruePositionAtUT(UT)</c>),
        /// where <c>getPositionAtUT</c> anchors at the body's CURRENT
        /// position. The distinction is load-bearing exactly when two
        /// evaluations at a RECORDED UT are compared across DIFFERENT bodies
        /// -- the SoiCrossingPlayback seam cells' case: current-anchored
        /// positions would disagree by each body's own displacement since the
        /// recorded instant (millions of km), drowning the seam signal.
        /// Same null/fail-closed contract as the sibling.
        /// </summary>
        internal static Vector3d? EvaluateOrbitSegmentTruePositionAtUT(
            List<OrbitSegment> checkpoints,
            double ut,
            Func<string, CelestialBody> bodyResolver)
        {
            if (checkpoints == null || checkpoints.Count == 0) return null;
            if (bodyResolver == null) return null;

            OrbitSegment? maybeSeg = FindOrbitSegment(checkpoints, ut);
            if (!maybeSeg.HasValue)
            {
                if (ut <= checkpoints[0].startUT)
                    maybeSeg = checkpoints[0];
                else
                    maybeSeg = checkpoints[checkpoints.Count - 1];
            }
            OrbitSegment seg = maybeSeg.Value;
            if (!HasUsableOrbitSegmentElements(seg))
                return null;

            CelestialBody body = bodyResolver(seg.bodyName);
            if (object.ReferenceEquals(body, null)) return null;

            try
            {
                Orbit orbit = new Orbit(
                    seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                    seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis,
                    seg.meanAnomalyAtEpoch, seg.epoch, body);
                Vector3d pos = orbit.getTruePositionAtUT(ut);
                if (double.IsNaN(pos.x) || double.IsNaN(pos.y) || double.IsNaN(pos.z))
                    return null;
                return pos;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Returns true when a stored Kepler segment has enough finite data to construct
        /// and propagate a KSP Orbit. Suborbital ellipses can have semi-major axes below
        /// the body's radius, so validity is intentionally independent of body radius. A fast
        /// escape from a very light moon has a semi-major axis under a metre (mu / v^2: 0.12 m at
        /// 2.1 km/s from the Outer Planets moon Hale) on a path kilometres wide, so an open orbit is
        /// measured by its periapsis distance too.
        /// </summary>
        internal static bool HasUsableOrbitSegmentElements(OrbitSegment segment)
        {
            return IsFinite(segment.inclination)
                && IsFinite(segment.eccentricity)
                && IsFinite(segment.semiMajorAxis)
                && (System.Math.Abs(segment.semiMajorAxis) >= MinUsableOrbitSemiMajorAxisMeters
                    || (segment.eccentricity > 1.0 && segment.semiMajorAxis < 0.0
                        && segment.semiMajorAxis * (1.0 - segment.eccentricity) >= MinUsableOrbitSemiMajorAxisMeters))
                && IsFinite(segment.longitudeOfAscendingNode)
                && IsFinite(segment.argumentOfPeriapsis)
                && IsFinite(segment.meanAnomalyAtEpoch)
                && IsFinite(segment.epoch);
        }

        /// <summary>
        /// The segment a boundary-instant evaluation reads at
        /// <paramref name="ut"/>: the one <see cref="FindOrbitSegment"/> picks, else the first
        /// or last segment when <paramref name="ut"/> lies before or past the sampled range
        /// (a boundary UT a hair outside the partial first / last checkpoint). False for a
        /// null or empty list or a segment without usable elements. Pure.
        /// </summary>
        internal static bool TryPickOrbitSegmentForBoundaryUT(
            List<OrbitSegment> checkpoints, double ut, out OrbitSegment seg)
        {
            seg = default(OrbitSegment);
            if (checkpoints == null || checkpoints.Count == 0) return false;

            OrbitSegment? maybeSeg = FindOrbitSegment(checkpoints, ut);
            if (!maybeSeg.HasValue)
            {
                // FindOrbitSegment returns null only when ut < checkpoints[0].startUT OR
                // ut > checkpoints[Count-1].endUT, so the boundary check picks the endpoint.
                if (ut <= checkpoints[0].startUT)
                    maybeSeg = checkpoints[0];
                else
                    maybeSeg = checkpoints[checkpoints.Count - 1];
            }
            seg = maybeSeg.Value;
            return HasUsableOrbitSegmentElements(seg);
        }

        /// <summary>
        /// Pure: returns true when two orbit segments represent the same underlying orbit
        /// for map-display continuity purposes. Epoch and mean anomaly are intentionally
        /// ignored because the same orbit can be serialized at different times.
        /// </summary>
        internal static bool AreOrbitSegmentsEquivalentForMapDisplay(OrbitSegment a, OrbitSegment b)
        {
            if (string.IsNullOrEmpty(a.bodyName)
                || !string.Equals(a.bodyName, b.bodyName, System.StringComparison.Ordinal))
                return false;

            double smaTolerance = System.Math.Max(10.0, System.Math.Abs(a.semiMajorAxis) * 1e-6);
            const double EccTolerance = 1e-5;
            const double AngleToleranceDeg = 0.01;

            return System.Math.Abs(a.semiMajorAxis - b.semiMajorAxis) <= smaTolerance
                && System.Math.Abs(a.eccentricity - b.eccentricity) <= EccTolerance
                && AngularDeltaDegrees(a.inclination, b.inclination) <= AngleToleranceDeg
                && AngularDeltaDegrees(a.longitudeOfAscendingNode, b.longitudeOfAscendingNode) <= AngleToleranceDeg
                && AngularDeltaDegrees(a.argumentOfPeriapsis, b.argumentOfPeriapsis) <= AngleToleranceDeg;
        }

        /// <summary>
        /// Coalesces consecutive same-orbit OrbitSegments (LOOP-ONLY, IN-MEMORY) into one continuous
        /// segment. The recorder splits a single coast into several fragments with the SAME Kepler
        /// elements (it closes + reopens a segment at every recording-mode transition -
        /// background/foreground vessel switch, scene change - with no coalescing). On the faithful first
        /// play those fragments replay at exact UT over real time and are invisible; but under a LOOP the
        /// compressed span clock can sweep the playback head across a short fragment (e.g. a ~40s parking
        /// tail right before an escape burn) and out of its bounds in under one render frame, opening a
        /// gap where the map icon flashes at the wrong phase (the s15 "Kerbal X" decouple seam). Merging
        /// the fragments into one segment means the head is always inside one continuous segment across
        /// the whole coast, so there is no mid-frame seam to flash on.
        ///
        /// <para>Both map renderers must call this on the list they consume - they do NOT share one
        /// upstream point: the legacy path coalesces inside <c>ReaimSegmentAssembler.ReplaceHeliocentricLeg</c>
        /// (its in-memory re-aim list), and the new MapRender pipeline coalesces inside
        /// <c>ChainAssembler.Build</c> (the raw recorded <c>traj.OrbitSegments</c>). Pure; assumes
        /// <paramref name="segs"/> is sorted by startUT (recorded segments are appended in time order;
        /// re-aim sorts before calling). Never mutates the recorded data - it returns a NEW list.</para>
        ///
        /// <para>Merges adjacent segments while <see cref="AreOrbitSegmentsEquivalentForMapDisplay"/>
        /// holds AND <c>isPredicted</c> matches, taking [first.startUT, last.endUT] and KEEPING the elements +
        /// epoch of the orbit flown LONGEST, the first of equally long ones (the predicate ignores epoch + mean anomaly; a
        /// fragment's own epoch anchors the merged arc). The attitude stays the first fragment's: it is told at its start.
        /// The predicate forgives 10 m of semi-major axis,
        /// and a wait that begins with a second on an orbit 20 cm higher is 750 m off after 400 laps of that one: drawn
        /// on the orbit the ship stayed on, it is off only over the seconds it was on another. Neighbours with one
        /// semi-major axis are one orbit, their time counts together. A second pass reads the kept orbits and may merge
        /// two runs whose first fragments lie apart. A real maneuver (the escape burn changes
        /// sma by millions, ecc 0.0013 -> 1.19) is far outside the predicate tolerance, so boundaries that
        /// matter are preserved; the <c>isPredicted</c> guard keeps a predicted ballistic-tail segment
        /// from folding into a non-predicted coast. Element equivalence is the load-bearing test, NOT the
        /// gap duration - same-orbit fragments coalesce no matter how large the sampling gap.</para>
        /// <para>Two PREDICTED segments never merge (<see cref="CanCoalesceOrbitFragments"/>). The
        /// scene-exit finalizer writes each predicted segment at an event, never at a recording-mode
        /// transition, so there is no fragmentation to undo; and its same-conic split at atmosphere
        /// entry (the coast, then the descent to impact) is the boundary orbit ownership reads. Merged,
        /// the pair is one conic whose span reaches the ground, so the coast lost its orbit ownership
        /// and no surface drew it (todo FAR-WATCH-PREDICTED-COAST-MAP-LINE).</para>
        /// <para>RETURN CONTRACT: the result is READ-ONLY - callers MUST NOT mutate it. It MAY be the input
        /// list returned BY REFERENCE (count &lt; 2, or the no-adjacent-pair-merges hot-path fast exit), and
        /// that input can itself alias recorded <c>Recording.OrbitSegments</c>; a fresh list is allocated
        /// only when a merge actually occurs. Mutating the result would corrupt recorded data. All current
        /// callers (ChainAssembler, the forward-render pass, ReaimSegmentAssembler) only read it.</para>
        /// </summary>
        internal static System.Collections.Generic.List<OrbitSegment> CoalesceSameOrbitFragments(
            System.Collections.Generic.List<OrbitSegment> segs)
        {
            if (segs == null || segs.Count < 2)
                return segs;

            // Hot-path allocation guard (forward-render review finding): this runs once per leg-bearing
            // committed recording per frame on the multi-ghost map path. A single cheap no-alloc scan first
            // checks whether ANY adjacent pair would actually merge; when none would (the common case - a
            // non-fragmented recording, e.g. a ghost on a full-loop parking orbit or a single recorded
            // coast), return the INPUT list by reference and skip the per-frame List<OrbitSegment>
            // allocation entirely. All callers only READ the returned list (ChainAssembler iterates it,
            // the forward pass passes it to ComputeForwardWindow / SelectForwardArcSegmentIndices, the
            // re-aim assembler returns it upward) and the recorded data is still never mutated, so the
            // by-reference return is behaviour-identical to the prior always-copy path.
            bool anyMerge = false;
            for (int i = 1; i < segs.Count; i++)
            {
                if (CanCoalesceOrbitFragments(segs[i - 1], segs[i]))
                {
                    anyMerge = true;
                    break;
                }
            }
            if (!anyMerge)
                return segs;

            var merged = new System.Collections.Generic.List<OrbitSegment>(segs.Count);
            // The run so far with its first fragment's orbit; the orbit it is on last, over its own span; the longest such.
            OrbitSegment current = segs[0], onNow = segs[0], stayedOn = segs[0];
            for (int i = 1; i < segs.Count; i++)
            {
                OrbitSegment next = segs[i];
                if (CanCoalesceOrbitFragments(current, next))
                {
                    // Same orbit, contiguous fragment: extend the running segment over the gap + the new
                    // data. What merges is read against the first fragment; the orbit flown longest is kept.
                    if (next.endUT > current.endUT)
                        current.endUT = next.endUT;
                    if (next.semiMajorAxis != onNow.semiMajorAxis)
                        onNow = next;
                    else if (next.endUT > onNow.endUT)
                        onNow.endUT = next.endUT;
                    if (onNow.endUT - onNow.startUT > stayedOn.endUT - stayedOn.startUT)
                        stayedOn = onNow;
                }
                else
                {
                    merged.Add(Over(stayedOn, current));
                    current = onNow = stayedOn = next;
                }
            }
            merged.Add(Over(stayedOn, current));
            return merged;

            OrbitSegment Over(OrbitSegment orbit, OrbitSegment run)
            {
                run.inclination = orbit.inclination;
                run.eccentricity = orbit.eccentricity;
                run.semiMajorAxis = orbit.semiMajorAxis;
                run.longitudeOfAscendingNode = orbit.longitudeOfAscendingNode;
                run.argumentOfPeriapsis = orbit.argumentOfPeriapsis;
                run.meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch;
                run.epoch = orbit.epoch;
                return run;
            }
        }

        /// <summary>The longest hole the recorder leaves between the orbits on the two sides of a sphere's edge:
        /// one physics frame, also at the highest physics warp (seconds).</summary>
        internal const double EdgeHoleSeconds = 0.1;

        /// <summary>
        /// <paramref name="segments"/>, sorted by time, without the holes at the spheres' edges: where the body
        /// changes the recorder ends one orbit a physics frame before it starts the next, and an orbit is drawn on
        /// up to the next one there. For orbits that no longer lie where they were recorded: a head in the hole is
        /// drawn at the recorded samples, which are not where a turned or aimed path passes. The list itself when
        /// it has no such hole; the input is never changed. Pure.
        /// </summary>
        internal static System.Collections.Generic.List<OrbitSegment> CloseEdgeHoles(
            System.Collections.Generic.List<OrbitSegment> segments)
        {
            System.Collections.Generic.List<OrbitSegment> closed = segments;
            for (int i = 1; segments != null && i < segments.Count; i++)
            {
                double hole = segments[i].startUT - segments[i - 1].endUT;
                if (!(hole > 0.0 && hole <= EdgeHoleSeconds)
                    || string.Equals(segments[i].bodyName, segments[i - 1].bodyName, StringComparison.Ordinal))
                    continue;
                if (ReferenceEquals(closed, segments))
                    closed = new System.Collections.Generic.List<OrbitSegment>(segments);
                OrbitSegment before = closed[i - 1];
                before.endUT = segments[i].startUT;
                closed[i - 1] = before;
            }
            return closed;
        }

        /// <summary>
        /// <paramref name="segments"/>, sorted by time, with the first one begun at <paramref name="recordingStartUT"/>
        /// where it begins a physics frame later: a recording cut at a sphere's edge holds the other side of the
        /// hole <see cref="CloseEdgeHoles"/> closes. The list itself when there is no such hole; the input is never
        /// changed. Pure.
        /// </summary>
        internal static System.Collections.Generic.List<OrbitSegment> BeginAtTheCut(
            System.Collections.Generic.List<OrbitSegment> segments, double recordingStartUT)
        {
            if (segments == null || segments.Count == 0)
                return segments;
            double hole = segments[0].startUT - recordingStartUT;
            if (!(hole > 0.0 && hole <= EdgeHoleSeconds))
                return segments;
            var begun = new System.Collections.Generic.List<OrbitSegment>(segments);
            OrbitSegment first = begun[0];
            first.startUT = recordingStartUT;
            begun[0] = first;
            return begun;
        }

        /// <summary>
        /// Pure: may <see cref="CoalesceSameOrbitFragments"/> fold <paramref name="next"/> into
        /// <paramref name="current"/>? Only two RECORDED fragments of the same orbit merge: a recorded /
        /// predicted pair keeps its boundary (a predicted tail never folds into a recorded coast), and so
        /// does a predicted / predicted pair, because the finalizer's split at atmosphere entry is the
        /// boundary between the orbit-owned coast and the leg-owned descent. The halves of an aimed arc round a
        /// cut or a wait stay apart too: merged, the ship would be drawn where it stood without the cut.
        /// </summary>
        internal static bool CanCoalesceOrbitFragments(OrbitSegment current, OrbitSegment next)
        {
            return !current.isPredicted
                && !next.isPredicted
                && current.aimedClockSeconds == next.aimedClockSeconds
                && AreOrbitSegmentsEquivalentForMapDisplay(current, next);
        }

        /// <summary>
        /// Shortest angular distance in degrees between two angles, accounting for
        /// the 0/360 wraparound. Inputs may be in any range (degrees); the result
        /// is always in [0, 180]. Use this instead of raw <c>Math.Abs(a - b)</c>
        /// for orbital LAN / argument-of-periapsis / true-anomaly comparisons,
        /// since stable orbits routinely cross the 0/360 boundary and a literal
        /// difference produces a false ~360 deg mismatch.
        /// Example: <c>AngularDeltaDegrees(359.997, 0.002) == 0.005</c>.
        /// Inclination (range [0, 180]) is also safe — within that range the
        /// wrap-correction branch is never taken, but the helper keeps math
        /// centralized for all angle deltas.
        /// </summary>
        internal static double AngularDeltaDegrees(double a, double b)
        {
            double delta = System.Math.Abs(a - b) % 360.0;
            return delta > 180.0 ? 360.0 - delta : delta;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(Vector3d value)
        {
            return !double.IsNaN(value.x) && !double.IsInfinity(value.x)
                && !double.IsNaN(value.y) && !double.IsInfinity(value.y)
                && !double.IsNaN(value.z) && !double.IsInfinity(value.z);
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
                && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
                && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        /// <summary>
        /// Velocity-aware world-position interpolation for sparse playback brackets.
        /// Uses cubic Hermite when endpoint velocities agree with the recorded
        /// chord and the curve stays near the legacy lerp. Returns false when
        /// the velocity data is missing, non-finite, frame-inconsistent, or
        /// would introduce a large bow/loop.
        /// </summary>
        internal static bool TryInterpolateWorldHermite(
            Vector3d posBefore,
            Vector3 velocityBefore,
            Vector3d posAfter,
            Vector3 velocityAfter,
            double deltaTimeSeconds,
            float t,
            double maxDeviationMeters,
            out Vector3d hermiteWorld,
            out double deviationMeters,
            out string reason)
        {
            hermiteWorld = Vector3d.zero;
            deviationMeters = double.NaN;
            reason = null;

            if (!IsFinite(posBefore) || !IsFinite(posAfter))
            {
                reason = "position-non-finite";
                return false;
            }
            if (!IsFinite(velocityBefore) || !IsFinite(velocityAfter))
            {
                reason = "velocity-non-finite";
                return false;
            }
            if (double.IsNaN(deltaTimeSeconds)
                || double.IsInfinity(deltaTimeSeconds)
                || deltaTimeSeconds <= 1e-6)
            {
                reason = "dt-invalid";
                return false;
            }
            if (float.IsNaN(t) || float.IsInfinity(t) || t < 0f || t > 1f)
            {
                reason = "t-invalid";
                return false;
            }
            if (double.IsNaN(maxDeviationMeters)
                || double.IsInfinity(maxDeviationMeters)
                || maxDeviationMeters <= 0.0)
            {
                reason = "max-deviation-invalid";
                return false;
            }

            double speedBeforeSq = velocityBefore.sqrMagnitude;
            double speedAfterSq = velocityAfter.sqrMagnitude;
            if (speedBeforeSq < 0.01 || speedAfterSq < 0.01)
            {
                reason = "velocity-missing";
                return false;
            }

            Vector3d v0 = new Vector3d(velocityBefore.x, velocityBefore.y, velocityBefore.z);
            Vector3d v1 = new Vector3d(velocityAfter.x, velocityAfter.y, velocityAfter.z);
            Vector3d chord = posAfter - posBefore;
            double chordMeters = chord.magnitude;
            Vector3d averageVelocityDisplacement = (v0 + v1) * (0.5 * deltaTimeSeconds);
            double velocityChordResidual = (averageVelocityDisplacement - chord).magnitude;
            double maxVelocityChordResidual = System.Math.Max(500.0, chordMeters * 0.75);
            if (velocityChordResidual > maxVelocityChordResidual)
            {
                reason = "velocity-chord-mismatch";
                return false;
            }

            double u = t;
            double u2 = u * u;
            double u3 = u2 * u;
            double h00 = 2.0 * u3 - 3.0 * u2 + 1.0;
            double h10 = u3 - 2.0 * u2 + u;
            double h01 = -2.0 * u3 + 3.0 * u2;
            double h11 = u3 - u2;
            Vector3d tangentBefore = v0 * deltaTimeSeconds;
            Vector3d tangentAfter = v1 * deltaTimeSeconds;

            hermiteWorld =
                posBefore * h00
                + tangentBefore * h10
                + posAfter * h01
                + tangentAfter * h11;
            if (!IsFinite(hermiteWorld))
            {
                reason = "hermite-non-finite";
                return false;
            }

            Vector3d lerpWorld = Vector3d.Lerp(posBefore, posAfter, t);
            deviationMeters = (hermiteWorld - lerpWorld).magnitude;
            if (double.IsNaN(deviationMeters) || double.IsInfinity(deviationMeters))
            {
                reason = "deviation-non-finite";
                return false;
            }
            if (deviationMeters > maxDeviationMeters)
            {
                reason = "deviation-too-large";
                return false;
            }

            reason = "applied";
            return true;
        }

        // A time on one half of an aimed arc, as the other half (the orbit that is drawn) reads it.
        private static double OnClockOf(in OrbitSegment drawn, in OrbitSegment half, double ut)
            => ut + (half.aimedClockSeconds - drawn.aimedClockSeconds);

        private static void ExpandEquivalentOrbitWindow(
            List<OrbitSegment> segments,
            int seedFirstIndex,
            int seedLastIndex,
            out double visibleStartUT,
            out double visibleEndUT,
            out int firstVisibleIndex,
            out int lastVisibleIndex)
        {
            firstVisibleIndex = seedFirstIndex;
            while (firstVisibleIndex > 0
                && AreOrbitSegmentsEquivalentForMapDisplay(
                    segments[firstVisibleIndex - 1], segments[firstVisibleIndex]))
            {
                firstVisibleIndex--;
            }

            lastVisibleIndex = seedLastIndex;
            while (lastVisibleIndex < segments.Count - 1
                && AreOrbitSegmentsEquivalentForMapDisplay(
                    segments[lastVisibleIndex], segments[lastVisibleIndex + 1]))
            {
                lastVisibleIndex++;
            }

            visibleStartUT = OnClockOf(segments[seedFirstIndex], segments[firstVisibleIndex], segments[firstVisibleIndex].startUT);
            visibleEndUT = OnClockOf(segments[seedFirstIndex], segments[lastVisibleIndex], segments[lastVisibleIndex].endUT);
        }

        /// <summary>
        /// Expand-on-read helper for the LOOP-SHIFTED / endpoint-tail map arc clip.
        ///
        /// <para>The loop-shifted ghost path stores a SINGLE currently-applied OrbitSegment's bounds
        /// (<c>ghostOrbitBounds[pid]</c>) and short-circuits the non-loop merge in
        /// <c>GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel</c>, so the orbit-line arc gets
        /// clipped to one same-orbit fragment. When the recorder split a single coast into several
        /// adjacent fragments with IDENTICAL Kepler elements (it closes + reopens a segment at every
        /// recording-mode transition), the incoming SOI-approach hyperbola draws one piece at the
        /// crossing and the rest appears seconds later as the head advances into the next fragment.</para>
        ///
        /// <para>This pure helper locates the RAW recorded segment whose bounds match the stored RAW
        /// window (caller un-shifts the live-frame stored bounds first), then grows the window across
        /// element-equivalent adjacent neighbours using the SAME
        /// <see cref="AreOrbitSegmentsEquivalentForMapDisplay"/> predicate the non-loop merge uses, so a
        /// genuinely different conic (e.g. a captured ellipse after the hyperbola) stops the grow and is
        /// NOT folded in. Unlike <see cref="ExpandEquivalentOrbitWindow"/> the grow ALSO requires
        /// <c>isPredicted</c> to match (mirroring <see cref="CoalesceSameOrbitFragments"/>), so a
        /// predicted ballistic tail never folds into a non-predicted coast even when the elements match.</para>
        ///
        /// <para>READ-ONLY: it only reads <paramref name="segments"/> and returns time bounds; recorded
        /// data is never mutated. Returns <c>false</c> (caller keeps the stored single-segment bounds)
        /// when the list is null/empty or no segment matches the stored window. Returns <c>true</c> with
        /// <paramref name="fragmentCount"/> == 1 when the matched seed has no equivalent neighbour (a true
        /// single-segment ghost, no widening). The caller only widens when <paramref name="fragmentCount"/>
        /// &gt; 1.</para>
        /// </summary>
        internal static bool TryExpandStoredSingleSegmentWindow(
            List<OrbitSegment> segments,
            double storedStartUT,
            double storedEndUT,
            out double expandedStartUT,
            out double expandedEndUT,
            out int firstVisibleIndex,
            out int lastVisibleIndex,
            out int fragmentCount)
        {
            expandedStartUT = storedStartUT;
            expandedEndUT = storedEndUT;
            firstVisibleIndex = -1;
            lastVisibleIndex = -1;
            fragmentCount = 1;

            if (segments == null || segments.Count == 0)
                return false;

            // ghostOrbitBounds is written verbatim from one segment's startUT/endUT, so an exact
            // (within tolerance) startUT match identifies the seed; tie-break on the closer endUT
            // match to disambiguate a (recorder never emits) zero-length collision.
            const double MatchToleranceSeconds = 1e-3;
            int seedIndex = -1;
            double bestStartDelta = double.PositiveInfinity;
            double bestEndDelta = double.PositiveInfinity;
            for (int i = 0; i < segments.Count; i++)
            {
                double startDelta = System.Math.Abs(segments[i].startUT - storedStartUT);
                if (startDelta > MatchToleranceSeconds)
                    continue;

                double endDelta = System.Math.Abs(segments[i].endUT - storedEndUT);
                if (seedIndex < 0
                    || startDelta < bestStartDelta
                    || (startDelta <= bestStartDelta && endDelta < bestEndDelta))
                {
                    seedIndex = i;
                    bestStartDelta = startDelta;
                    bestEndDelta = endDelta;
                }
            }

            if (seedIndex < 0)
                return false;

            // Grow across element-equivalent AND isPredicted-matching neighbours. Inlined (rather than
            // calling ExpandEquivalentOrbitWindow, which ignores isPredicted) so the isPredicted guard is
            // explicit and self-contained per the no-predicted-straddle guardrail.
            firstVisibleIndex = seedIndex;
            while (firstVisibleIndex > 0
                && segments[firstVisibleIndex - 1].isPredicted == segments[firstVisibleIndex].isPredicted
                && AreOrbitSegmentsEquivalentForMapDisplay(
                    segments[firstVisibleIndex - 1], segments[firstVisibleIndex]))
            {
                firstVisibleIndex--;
            }

            lastVisibleIndex = seedIndex;
            while (lastVisibleIndex < segments.Count - 1
                && segments[lastVisibleIndex].isPredicted == segments[lastVisibleIndex + 1].isPredicted
                && AreOrbitSegmentsEquivalentForMapDisplay(
                    segments[lastVisibleIndex], segments[lastVisibleIndex + 1]))
            {
                lastVisibleIndex++;
            }

            expandedStartUT = OnClockOf(segments[seedIndex], segments[firstVisibleIndex], segments[firstVisibleIndex].startUT);
            expandedEndUT = OnClockOf(segments[seedIndex], segments[lastVisibleIndex], segments[lastVisibleIndex].endUT);
            fragmentCount = lastVisibleIndex - firstVisibleIndex + 1;
            return true;
        }

        /// <summary>
        /// Monotonic (never-shrink) combine of a single-segment arc-window EXPANSION with the window it
        /// expanded. <see cref="TryExpandStoredSingleSegmentWindow"/> is purely ADDITIVE by contract: it
        /// widens one applied fragment across its element-equivalent recorded neighbours so a same-orbit
        /// coast draws in one frame. But its seed match keys on <c>startUT</c> only, so when the stored
        /// window is a SYNTHESIZED (re-aimed) span whose start coincides with a recorded fragment but whose
        /// end lies BEYOND that fragment's element-equivalent run (the recorded coast was split mid-course
        /// by an element change &gt; the equivalence tolerance), the walk stops at the split and returns a
        /// window NARROWER than the stored span - truncating the drawn arc partway to the target. Union the
        /// expansion with the stored window so it can only ever WIDEN, never truncate.
        /// <paramref name="clampedToStored"/> reports that the stored window dominated on at least one side
        /// (the raw walk would have truncated) for diagnostics. Pure.
        /// </summary>
        internal static void UnionArcWindowWithStored(
            double storedStartUT, double storedEndUT,
            double expandedStartUT, double expandedEndUT,
            out double startUT, out double endUT, out bool clampedToStored)
        {
            startUT = System.Math.Min(storedStartUT, expandedStartUT);
            endUT = System.Math.Max(storedEndUT, expandedEndUT);
            clampedToStored = expandedStartUT > storedStartUT || expandedEndUT < storedEndUT;
        }

        /// <summary>
        /// Map-view policy helper: return the active orbit segment for the given UT plus
        /// the merged visible time bounds to use for map-line/icon continuity.
        /// Equivalent same-body segments are expanded into one continuous visible window,
        /// including brief gaps between them, so prerecorded same-SOI journeys render as
        /// one uninterrupted map line.
        /// </summary>
        internal static bool TryGetOrbitWindowForMapDisplay(
            List<OrbitSegment> segments,
            double ut,
            out OrbitSegment segment,
            out double visibleStartUT,
            out double visibleEndUT,
            out int firstVisibleIndex,
            out int lastVisibleIndex,
            out bool carriedAcrossGap)
        {
            segment = default(OrbitSegment);
            visibleStartUT = 0;
            visibleEndUT = 0;
            firstVisibleIndex = -1;
            lastVisibleIndex = -1;
            carriedAcrossGap = false;

            if (segments == null || segments.Count == 0)
                return false;

            for (int i = 0; i < segments.Count; i++)
            {
                bool inRange = (i == segments.Count - 1)
                    ? (ut >= segments[i].startUT && ut <= segments[i].endUT)
                    : (ut >= segments[i].startUT && ut < segments[i].endUT);
                if (!inRange)
                    continue;

                segment = segments[i];
                ExpandEquivalentOrbitWindow(
                    segments, i, i,
                    out visibleStartUT, out visibleEndUT,
                    out firstVisibleIndex, out lastVisibleIndex);
                return true;
            }

            if (segments.Count < 2)
                return false;

            int previousIndex = -1;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment candidate = segments[i];
                if (candidate.endUT <= ut)
                {
                    previousIndex = i;
                    continue;
                }

                if (previousIndex < 0 || candidate.startUT <= ut)
                    return false;

                if (!AreOrbitSegmentsEquivalentForMapDisplay(segments[previousIndex], candidate))
                    return false;

                segment = segments[previousIndex];
                carriedAcrossGap = true;
                ExpandEquivalentOrbitWindow(
                    segments, previousIndex, i,
                    out visibleStartUT, out visibleEndUT,
                    out firstVisibleIndex, out lastVisibleIndex);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Map-view policy helper: return the active orbit segment for the given UT plus
        /// the visible time bounds to use for map-line/icon continuity.
        /// </summary>
        internal static bool TryGetOrbitSegmentForMapDisplay(
            List<OrbitSegment> segments, double ut,
            out OrbitSegment segment, out double visibleStartUT, out double visibleEndUT)
        {
            return TryGetOrbitWindowForMapDisplay(
                segments, ut,
                out segment, out visibleStartUT, out visibleEndUT,
                out _, out _, out _);
        }

        /// <summary>
        /// Map-view policy helper: return the active orbit segment for the given UT, or
        /// carry the immediately preceding segment across a gap when the next segment stays
        /// in the same SOI/body. This avoids fragmenting ghost orbit lines across brief
        /// off-rails sections during a continuous same-body journey.
        /// </summary>
        internal static OrbitSegment? FindOrbitSegmentForMapDisplay(List<OrbitSegment> segments, double ut)
        {
            return TryGetOrbitSegmentForMapDisplay(segments, ut,
                out OrbitSegment segment, out _, out _)
                ? (OrbitSegment?)segment
                : null;
        }

        /// <summary>
        /// Map-view body-frame helper: like <see cref="FindOrbitSegmentForMapDisplay"/> but
        /// carries the previous segment across ANY same-body gap, not only orbit-equivalent
        /// gaps. Used by the per-tick orbit-update path to keep a ghost ProtoVessel alive
        /// while the playback head crosses brief inter-segment gaps inside one body frame
        /// (e.g., capture burn between two distinct Mun orbits). The orbit shape stays on
        /// the previous segment until UT enters the next segment; the SOI / body change is
        /// the only event that actually drops the ghost.
        /// </summary>
        internal static OrbitSegment? FindOrbitSegmentOrSameBodyCarry(List<OrbitSegment> segments, double ut)
        {
            if (segments == null || segments.Count == 0)
                return null;

            // Active segment: same inclusive-end-on-last rule as TryGetOrbitWindowForMapDisplay.
            for (int i = 0; i < segments.Count; i++)
            {
                bool inRange = (i == segments.Count - 1)
                    ? (ut >= segments[i].startUT && ut <= segments[i].endUT)
                    : (ut >= segments[i].startUT && ut < segments[i].endUT);
                if (inRange)
                    return segments[i];
            }

            // Gap-carry: previous segment + next segment exist and share a body name.
            // Orbit equivalence is intentionally NOT checked here — the goal is to keep
            // the ghost alive across an intra-body-frame burn / sparse-physics region.
            int previousIndex = -1;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment candidate = segments[i];
                if (candidate.endUT <= ut)
                {
                    previousIndex = i;
                    continue;
                }
                if (previousIndex < 0 || candidate.startUT <= ut)
                    return null;
                if (string.IsNullOrEmpty(segments[previousIndex].bodyName)
                    || !string.Equals(segments[previousIndex].bodyName, candidate.bodyName, System.StringComparison.Ordinal))
                    return null;
                return segments[previousIndex];
            }

            return null;
        }

        /// <summary>
        /// Map-view body-frame helper: return the time bounds covering the run of consecutive
        /// same-body OrbitSegments that contains <paramref name="ut"/> (or that brackets it
        /// across a same-body intra-block gap). Orbit equivalence is NOT required — the run
        /// stops only at a body change or recording boundary. Used by the orbit-line patch
        /// to decide line visibility independent of per-segment orbit-shape changes, so the
        /// rendered orbit line stays on continuously while the ghost crosses inter-segment
        /// gaps within one body frame and only blinks off at an SOI / body change.
        /// </summary>
        internal static bool TryGetBodyFrameBoundsForMapDisplay(
            List<OrbitSegment> segments,
            double ut,
            out double bodyFrameStartUT,
            out double bodyFrameEndUT,
            out string bodyName,
            out int firstIndex,
            out int lastIndex)
        {
            bodyFrameStartUT = 0;
            bodyFrameEndUT = 0;
            bodyName = null;
            firstIndex = -1;
            lastIndex = -1;

            if (segments == null || segments.Count == 0)
                return false;

            int seed = -1;
            for (int i = 0; i < segments.Count; i++)
            {
                bool inRange = (i == segments.Count - 1)
                    ? (ut >= segments[i].startUT && ut <= segments[i].endUT)
                    : (ut >= segments[i].startUT && ut < segments[i].endUT);
                if (inRange)
                {
                    seed = i;
                    break;
                }
            }

            if (seed < 0)
            {
                // Try same-body gap-carry seed.
                int previousIndex = -1;
                for (int i = 0; i < segments.Count; i++)
                {
                    OrbitSegment candidate = segments[i];
                    if (candidate.endUT <= ut)
                    {
                        previousIndex = i;
                        continue;
                    }
                    if (previousIndex < 0 || candidate.startUT <= ut)
                        return false;
                    if (string.IsNullOrEmpty(segments[previousIndex].bodyName)
                        || !string.Equals(segments[previousIndex].bodyName, candidate.bodyName, System.StringComparison.Ordinal))
                        return false;
                    seed = previousIndex;
                    break;
                }
                if (seed < 0)
                    return false;
            }

            string seedBody = segments[seed].bodyName;
            if (string.IsNullOrEmpty(seedBody))
                return false;

            firstIndex = seed;
            while (firstIndex > 0
                && string.Equals(segments[firstIndex - 1].bodyName, seedBody, System.StringComparison.Ordinal))
            {
                firstIndex--;
            }

            lastIndex = seed;
            while (lastIndex < segments.Count - 1
                && string.Equals(segments[lastIndex + 1].bodyName, seedBody, System.StringComparison.Ordinal))
            {
                lastIndex++;
            }

            bodyFrameStartUT = segments[firstIndex].startUT;
            bodyFrameEndUT = segments[lastIndex].endUT;
            bodyName = seedBody;
            return true;
        }

        /// <summary>
        /// Find the waypoint index for interpolation using cached lookup.
        /// Parameterized to work with any point list + cached index.
        /// </summary>
        internal static int FindWaypointIndex(List<TrajectoryPoint> points, ref int cachedIndex, double targetUT)
        {
            if (points.Count < 2)
            {
                ParsekLog.VerboseRateLimited("TrajectoryMath", "waypoint-too-few-points",
                    $"FindWaypointIndex skipped: points.Count={points.Count} targetUT={targetUT:F3}", 5.0);
                return -1;
            }

            if (targetUT < points[0].ut)
                return -1;

            if (targetUT >= points[points.Count - 1].ut)
                return points.Count - 2;

            // Try cached index first (common case: sequential playback)
            if (cachedIndex >= 0 && cachedIndex < points.Count - 1)
            {
                if (points[cachedIndex].ut <= targetUT &&
                    points[cachedIndex + 1].ut > targetUT)
                {
                    DiagnosticsState.health.waypointCacheHits++;
                    return cachedIndex;
                }

                int nextIndex = cachedIndex + 1;
                if (nextIndex < points.Count - 1 &&
                    points[nextIndex].ut <= targetUT &&
                    points[nextIndex + 1].ut > targetUT)
                {
                    cachedIndex = nextIndex;
                    DiagnosticsState.health.waypointCacheHits++;
                    return nextIndex;
                }
            }

            // Binary search fallback
            int low = 0;
            int high = points.Count - 2;

            while (low <= high)
            {
                int mid = (low + high) / 2;

                if (points[mid].ut <= targetUT && points[mid + 1].ut > targetUT)
                {
                    cachedIndex = mid;
                    DiagnosticsState.health.waypointCacheMisses++;
                    return mid;
                }
                else if (points[mid].ut > targetUT)
                {
                    high = mid - 1;
                }
                else
                {
                    low = mid + 1;
                }
            }

            // Linear fallback (shouldn't reach here)
            for (int i = 0; i < points.Count - 1; i++)
            {
                if (points[i].ut <= targetUT && points[i + 1].ut > targetUT)
                {
                    cachedIndex = i;
                    DiagnosticsState.health.waypointCacheMisses++;
                    ParsekLog.VerboseRateLimited("TrajectoryMath", "waypoint-linear-fallback-hit",
                        $"Linear fallback used for targetUT={targetUT:F3}, idx={i}", 5.0);
                    return i;
                }
            }

            ParsekLog.VerboseRateLimited("TrajectoryMath", "waypoint-index-not-found",
                $"No waypoint index found for targetUT={targetUT:F3}", 5.0);
            return -1;
        }

        /// <summary>
        /// Performs point lookup and interpolation factor computation for trajectory playback.
        /// Shared core between flight and KSC interpolation paths.
        /// Returns true if a valid interpolation pair was found; false if targetUT is before
        /// the first point or the list is empty/null (caller should handle single-point fallback).
        /// When true, before/after/t are set for the caller to use with body-specific positioning.
        /// When false and the list is non-empty, before is set to points[0] for single-point fallback.
        /// </summary>
        internal static bool InterpolatePoints(
            List<TrajectoryPoint> points, ref int cachedIndex, double targetUT,
            out TrajectoryPoint before, out TrajectoryPoint after, out float t)
        {
            before = default;
            after = default;
            t = 0f;

            if (points == null || points.Count == 0)
                return false;

            int indexBefore = FindWaypointIndex(points, ref cachedIndex, targetUT);

            if (indexBefore < 0)
            {
                // Before recording start — caller should position at first point
                before = points[0];
                return false;
            }

            before = points[indexBefore];
            after = points[indexBefore + 1];

            double segmentDuration = after.ut - before.ut;
            if (segmentDuration <= 0.0001)
            {
                // Degenerate segment — treat as single point
                t = 0f;
                return true;
            }

            t = (float)((targetUT - before.ut) / segmentDuration);
            t = Mathf.Clamp01(t);
            return true;
        }

        /// <summary>
        /// Returns the nearest recorded TrajectoryPoint at the given UT, or null if the
        /// point list is empty/null or UT is before recording start. For UT past recording
        /// end, returns the last point. For mid-range UT, returns the lower bracket point.
        ///
        /// Uses the bracket point's recorded values directly (no interpolation) for
        /// orbit accuracy — same pattern as VesselSpawner. The bracket point represents
        /// the last sampled physics state, which produces a more physically correct orbit
        /// than interpolated values.
        /// </summary>
        internal static TrajectoryPoint? BracketPointAtUT(
            List<TrajectoryPoint> points, double ut, ref int cachedIndex)
        {
            if (points == null || points.Count == 0)
                return null;

            bool found = InterpolatePoints(points, ref cachedIndex, ut,
                out TrajectoryPoint before, out TrajectoryPoint after, out float t);

            if (!found)
            {
                // InterpolatePoints returns false for empty list or UT before start.
                // Empty already handled above, so this is UT before start → null.
                return null;
            }

            // Past end: t is clamped to 1 — return the upper bracket (last point).
            // Mid-range: return the lower bracket (most recent sampled state).
            return t >= 1f ? after : before;
        }

        internal static double InterpolateAltitude(double altBefore, double altAfter, float t)
        {
            return altBefore + (altAfter - altBefore) * t;
        }

        /// <summary>
        /// Finds the TrackSection covering the given UT.
        /// Returns the index into the sections list, or -1 if none found.
        /// Linear scan — the list is typically small (a handful of sections per recording).
        /// Pure static for testability.
        /// </summary>
        internal static int FindTrackSectionForUT(List<TrackSection> sections, double ut)
        {
            if (sections == null) return -1;
            for (int i = 0; i < sections.Count; i++)
            {
                // Last section uses inclusive end; others use exclusive end
                bool inRange = (i == sections.Count - 1)
                    ? (ut >= sections[i].startUT && ut <= sections[i].endUT)
                    : (ut >= sections[i].startUT && ut < sections[i].endUT);
                if (inRange)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// Boundary tolerance for <see cref="FindTrackSectionForUTWithBoundaryEpsilon"/>.
        /// </summary>
        internal const double SectionBoundaryEpsilonSeconds = 1e-9;

        /// <summary>
        /// Boundary-tolerant section lookup shared by the relative-anchor resolver and the
        /// recording stats. Order is load-bearing: the strict lookup first (so at a shared
        /// contiguous boundary the LATER section wins, because every non-last section's end
        /// is exclusive); then the first section whose startUT is within
        /// <see cref="SectionBoundaryEpsilonSeconds"/>; then the last section whose endUT is
        /// within it. A start match therefore beats an end match when a UT sits within the
        /// tolerance of both sides of a gap. Returns -1 when nothing matches.
        /// Pure static for testability.
        /// </summary>
        internal static int FindTrackSectionForUTWithBoundaryEpsilon(
            List<TrackSection> sections, double ut)
        {
            int strictIndex = FindTrackSectionForUT(sections, ut);
            if (strictIndex >= 0)
                return strictIndex;

            if (sections == null || sections.Count == 0 || !IsFinite(ut))
                return -1;

            for (int i = 0; i < sections.Count; i++)
            {
                if (IsFinite(sections[i].startUT)
                    && System.Math.Abs(ut - sections[i].startUT) <= SectionBoundaryEpsilonSeconds)
                {
                    return i;
                }
            }

            for (int i = sections.Count - 1; i >= 0; i--)
            {
                if (IsFinite(sections[i].endUT)
                    && System.Math.Abs(ut - sections[i].endUT) <= SectionBoundaryEpsilonSeconds)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Returns true if the TrackSection covering the given UT has a surface environment
        /// (SurfaceMobile or SurfaceStationary). Surface vessels should not use orbit segment
        /// interpolation — their Keplerian orbit is a sub-surface path through the planet.
        /// </summary>
        internal static bool IsSurfaceAtUT(List<TrackSection> sections, double ut)
        {
            int idx = FindTrackSectionForUT(sections, ut);
            if (idx < 0) return false;
            var env = sections[idx].environment;
            return env == SegmentEnvironment.SurfaceMobile || env == SegmentEnvironment.SurfaceStationary;
        }

        /// <summary>
        /// Physics.cfg's <c>AerodynamicsFX</c> constants the speed floor is derived from (the
        /// same values <c>AeroFxConstants.StockDefaults</c> and <c>GhostAeroFx.HeatFluxThreshold</c>
        /// carry for the live effect; a unit test keeps them equal).
        /// </summary>
        internal const double AeroFxDensityScalar1 = 0.0091;
        internal const double AeroFxDensityExponent1 = 0.5;
        internal const double AeroFxDensityScalar2 = 0.09;
        internal const double AeroFxDensityExponent2 = 2.0;
        internal const double AeroFxVelocityExponent = 3.5;
        internal const double AeroFxHeatFluxThreshold = 8000000.0;

        /// <summary>
        /// The densest air at any stock surface: Eve at sea level (506.625 kPa, about 6.2 kg/m^3).
        /// Stock's effect starts at a lower speed in denser air, so this air sets the floor.
        /// </summary>
        internal const double StockDensestSurfaceAirDensity = 6.24;

        /// <summary>The share the floor sits below the exact threshold speed.</summary>
        internal const double ReentryPotentialSpeedMargin = 0.05;

        /// <summary>
        /// The lowest speed at which stock's <c>FxScalar</c> rises above 0 in air of this density:
        /// the speed where <c>0.5 * densityFactor(rho) * v^3.5</c> equals the heat flux threshold
        /// (<c>AerodynamicsFX.p0</c>). Stock's scalar has no Mach gate, so this is the effect's start
        /// (condensation first, about 198 m/s at Kerbin sea level, about 80 m/s on Eve). Returns
        /// positive infinity for air too thin or invalid to ever show it.
        /// </summary>
        internal static double MinimumAeroFxSpeed(double density)
        {
            if (double.IsNaN(density) || !(density > 0.0)) return double.PositiveInfinity;
            double densityFactor = Math.Pow(density, AeroFxDensityExponent1) * AeroFxDensityScalar1
                + Math.Pow(density, AeroFxDensityExponent2) * AeroFxDensityScalar2;
            if (!(densityFactor > 0.0)) return double.PositiveInfinity;
            return Math.Pow(2.0 * AeroFxHeatFluxThreshold / densityFactor, 1.0 / AeroFxVelocityExponent);
        }

        /// <summary>
        /// Speed floor for the reentry FX build: the lowest speed at which stock's effect can
        /// appear in the densest stock surface air (Eve's, so it covers every stock body), less
        /// <see cref="ReentryPotentialSpeedMargin"/>. A trajectory that never reaches it and has
        /// no orbit segments can never show the effect anywhere: part showcases, EVA walks, slow
        /// rovers. Anything faster is built, because stock's scalar has no Mach gate (a 350 m/s
        /// pass at Kerbin sea level shows a strong condensation sheath).
        /// </summary>
        internal static readonly float ReentryPotentialSpeedFloor =
            (float)(MinimumAeroFxSpeed(StockDensestSurfaceAirDensity) * (1.0 - ReentryPotentialSpeedMargin));

        /// <summary>
        /// Returns true if the trajectory could plausibly produce reentry visuals during
        /// playback. Used to gate the expensive per-spawn reentry FX build
        /// (<see cref="GhostVisualBuilder.TryBuildReentryFx"/>), which combines all ghost
        /// meshes, allocates a ParticleSystem, and clones glow materials — costs that
        /// multiply across every loop-cycle rebuild of every active ghost.
        ///
        /// Returns true if:
        ///   - the trajectory has any orbit segments (orbital ghosts always de-orbit at
        ///     high speed), OR
        ///   - any recorded trajectory point has velocity magnitude at or above
        ///     <see cref="ReentryPotentialSpeedFloor"/>.
        ///
        /// <b>Velocity frame:</b> <see cref="TrajectoryPoint.velocity"/> is the
        /// Krakensbane-corrected `rb_velocityD + Krakensbane.GetFrameVelocity()` captured
        /// at sample time. In KSP's body-co-rotating world frame this is effectively the
        /// vessel's inertial speed, so a landed/stationary vessel reads about 0 and the
        /// floor excludes showcases, walks and slow rovers while keeping every trajectory
        /// fast enough for stock's effect in some stock air. NaN components in a
        /// point fail the ≥ comparison harmlessly and do not throw.
        ///
        /// Pure function — no Unity dependencies, no side effects. O(n) in trajectory
        /// point count; called once per ghost build, not per frame.
        /// </summary>
        internal static bool HasReentryPotential(IPlaybackTrajectory traj)
        {
            if (traj == null) return false;

            // Orbital ghosts always re-enter at high speed on de-orbit.
            if (traj.HasOrbitSegments) return true;

            var points = traj.Points;
            if (points == null) return false;

            float floorSq = ReentryPotentialSpeedFloor * ReentryPotentialSpeedFloor;
            for (int i = 0; i < points.Count; i++)
            {
                // sqrMagnitude with a NaN component yields NaN; `NaN >= floorSq` is false,
                // so malformed points cannot produce a false positive.
                if (points[i].velocity.sqrMagnitude >= floorSq)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Mean-anomaly advance (radians) that places a co-orbital spawn
        /// <paramref name="alongTrackMeters"/> ahead of its anchor on the SAME
        /// orbit: dM = n * dt with dt = alongTrackMeters / orbitalSpeed and
        /// mean motion n = sqrt(mu / |sma|^3) (elliptic and hyperbolic).
        /// Because both craft share identical orbital elements, their relative
        /// drift is zero to first order - the separation stays alongTrackMeters
        /// for the lifetime of the orbit instead of diverging.
        ///
        /// For a circular orbit this reduces exactly to dM = alongTrackMeters / sma
        /// (v = sqrt(mu/a), n = v/a). A negative offset places the spawn behind
        /// the anchor. Returns false (shift 0) when any input is non-finite,
        /// the speed or gravParameter is not positive, or |sma| is below
        /// <see cref="MinUsableOrbitSemiMajorAxisMeters"/>.
        ///
        /// Pure function - no Unity dependencies, no side effects.
        /// </summary>
        internal static bool TryComputeCoOrbitalMeanAnomalyShift(
            double alongTrackMeters,
            double orbitalSpeedMetersPerSecond,
            double semiMajorAxisMeters,
            double gravParameter,
            out double meanAnomalyShiftRadians)
        {
            meanAnomalyShiftRadians = 0.0;
            if (double.IsNaN(alongTrackMeters) || double.IsInfinity(alongTrackMeters))
                return false;
            if (double.IsNaN(orbitalSpeedMetersPerSecond) || double.IsInfinity(orbitalSpeedMetersPerSecond)
                || orbitalSpeedMetersPerSecond <= 0.0)
                return false;
            double absSma = Math.Abs(semiMajorAxisMeters);
            if (double.IsNaN(absSma) || double.IsInfinity(absSma)
                || absSma < MinUsableOrbitSemiMajorAxisMeters)
                return false;
            if (double.IsNaN(gravParameter) || double.IsInfinity(gravParameter) || gravParameter <= 0.0)
                return false;

            double meanMotion = Math.Sqrt(gravParameter / (absSma * absSma * absSma));
            double shift = (alongTrackMeters / orbitalSpeedMetersPerSecond) * meanMotion;
            if (double.IsNaN(shift) || double.IsInfinity(shift))
                return false;

            meanAnomalyShiftRadians = shift;
            return true;
        }

        /// <summary>
        /// Minimum clearance (metres) above the body radius for
        /// <see cref="IsConicSpanAboveSurface"/> to call a conic span "above the surface".
        /// A ballistic descent segment ENDS at the surface by construction, so its endpoint
        /// radius evaluates to the body radius plus rounding; with no margin that reads as
        /// above-surface and the descent would be handed to the orbit line instead of the
        /// traced leg. The margin therefore biases toward the LEG path, which always draws.
        /// </summary>
        internal const double ConicSurfaceClearanceMeters = 1.0;

        /// <summary>
        /// PURE: the orbital radius (metres from the body centre) of an
        /// <see cref="OrbitSegment"/>'s conic at one UT, from the stored Kepler elements plus
        /// the body's gravitational parameter. Elliptic (ecc &lt; 1, sma &gt; 0) and hyperbolic
        /// (ecc &gt; 1, sma &lt; 0) branches; parabolic and degenerate elements return false.
        ///
        /// No reference frame is involved - radius depends only on sma / ecc / mEp / epoch - so
        /// this is safe headless and never touches Planetarium (unlike
        /// <c>BallisticExtrapolator.TwoBodyOrbit</c>, whose segment I/O crosses the stock element
        /// frame). <c>meanAnomalyAtEpoch</c> is RADIANS per the OrbitSegment unit contract.
        /// </summary>
        internal static bool TryGetConicRadiusAtUT(
            OrbitSegment segment, double gravParameter, double ut, out double radius)
        {
            radius = 0.0;
            double sma = segment.semiMajorAxis;
            double ecc = segment.eccentricity;
            if (double.IsNaN(sma) || double.IsInfinity(sma) || sma == 0.0) return false;
            if (double.IsNaN(ecc) || double.IsInfinity(ecc) || ecc < 0.0) return false;
            if (double.IsNaN(ut) || double.IsInfinity(ut)) return false;

            if (!TryGetConicMeanAnomalyAtUT(segment, gravParameter, ut, out double meanAnomaly))
                return false;

            if (ecc < 1.0)
            {
                if (sma <= 0.0) return false;
                if (!TrySolveEllipticEccentricAnomaly(meanAnomaly, ecc, out double eccentricAnomaly))
                    return false;
                radius = sma * (1.0 - ecc * Math.Cos(eccentricAnomaly));
            }
            else if (ecc > 1.0)
            {
                if (sma >= 0.0) return false;
                if (!TrySolveHyperbolicAnomaly(meanAnomaly, ecc, out double hyperbolicAnomaly))
                    return false;
                radius = sma * (1.0 - ecc * Math.Cosh(hyperbolicAnomaly));
            }
            else
            {
                // Parabolic: the stored element set cannot express it.
                return false;
            }

            return !double.IsNaN(radius) && !double.IsInfinity(radius) && radius > 0.0;
        }

        /// <summary>
        /// PURE: mean anomaly (radians) of a segment's conic at one UT.
        /// <c>M = mEp + n * (ut - epoch)</c> with <c>n = sqrt(mu / |sma|^3)</c>.
        /// </summary>
        internal static bool TryGetConicMeanAnomalyAtUT(
            OrbitSegment segment, double gravParameter, double ut, out double meanAnomaly)
        {
            meanAnomaly = 0.0;
            double absSma = Math.Abs(segment.semiMajorAxis);
            if (double.IsNaN(absSma) || double.IsInfinity(absSma) || absSma <= 0.0) return false;
            if (double.IsNaN(gravParameter) || double.IsInfinity(gravParameter) || gravParameter <= 0.0)
                return false;
            double meanMotion = Math.Sqrt(gravParameter / (absSma * absSma * absSma));
            double m = segment.meanAnomalyAtEpoch + meanMotion * (ut - segment.epoch);
            if (double.IsNaN(m) || double.IsInfinity(m)) return false;
            meanAnomaly = m;
            return true;
        }

        /// <summary>
        /// Residual tolerance on Kepler's equation, <c>|E - e sin E - M|</c>, that
        /// <see cref="TrySolveEllipticEccentricAnomaly"/> must reach before it reports success.
        /// A converged Newton solve lands near machine precision, so this is a divergence
        /// detector rather than an accuracy budget.
        /// </summary>
        internal const double EllipticKeplerResidualTolerance = 1e-9;

        /// <summary>
        /// PURE: solve Kepler's equation for the eccentric anomaly. FAIL-CLOSED.
        ///
        /// Newton seeded at <c>M + e sin M</c> converges in a handful of iterations across the
        /// eccentricities this file's callers usually see, but it is NOT globally convergent:
        /// near periapsis at high eccentricity the derivative <c>1 - e cos E</c> approaches zero,
        /// one step throws the estimate arbitrarily far from the root, and the remaining
        /// iterations wander. Measured at <c>e = 0.9948</c> - the surface-rotation ellipse of
        /// every landed or prelaunch vessel, not an exotic input - 68 of 200000 mean anomalies in
        /// <c>|M| &lt; 0.084</c> ended with residuals up to 1e9 and effectively random radii.
        ///
        /// Returning that estimate made <see cref="TryGetConicRadiusAtUT"/> answer true with a
        /// garbage radius, which <see cref="IsConicSpanAboveSurface"/> then turned into a silent
        /// ownership decision - including handing a descent to the orbit line. The residual check
        /// below is therefore a GATE, not a diagnostic: a non-converged solve reports failure, the
        /// span test answers false ("not orbit-owned"), and the tail falls to the traced-leg path,
        /// which always draws. Unknown costs shape, never a hole.
        ///
        /// Deliberately NOT routed through <c>BallisticExtrapolator.TwoBodyOrbit</c>'s
        /// eccentricity dispatch: that solver exists to reproduce stock <c>Orbit</c> bit for bit,
        /// it returns its BEST ESTIMATE rather than a failure when its iteration cap is reached,
        /// so a residual gate would still be needed here, and borrowing it would tie this
        /// headless-pure helper to a stock-parity contract it does not share.
        /// </summary>
        private static bool TrySolveEllipticEccentricAnomaly(
            double meanAnomaly, double ecc, out double eccentricAnomaly)
        {
            // Wrap into [-pi, pi] so the Newton seed is always near the root.
            double m = meanAnomaly % (2.0 * Math.PI);
            if (m > Math.PI) m -= 2.0 * Math.PI;
            if (m < -Math.PI) m += 2.0 * Math.PI;
            double e = m + ecc * Math.Sin(m);
            for (int i = 0; i < 64; i++)
            {
                double f = e - ecc * Math.Sin(e) - m;
                double fp = 1.0 - ecc * Math.Cos(e);
                if (Math.Abs(fp) < 1e-15) break;
                double step = f / fp;
                e -= step;
                if (Math.Abs(step) < 1e-13) break;
            }
            eccentricAnomaly = e;
            if (double.IsNaN(e) || double.IsInfinity(e)) return false;
            // Residual against the WRAPPED m: that is the equation the loop actually solved.
            double residual = Math.Abs(e - ecc * Math.Sin(e) - m);
            return residual < EllipticKeplerResidualTolerance;
        }

        private static bool TrySolveHyperbolicAnomaly(
            double meanAnomaly, double ecc, out double hyperbolicAnomaly)
        {
            hyperbolicAnomaly = 0.0;
            double h = Math.Abs(meanAnomaly) < 1.0
                ? meanAnomaly / (ecc - 1.0)
                : Math.Sign(meanAnomaly) * Math.Log(2.0 * Math.Abs(meanAnomaly) / ecc + 1.8);
            if (double.IsNaN(h) || double.IsInfinity(h)) return false;
            for (int i = 0; i < 128; i++)
            {
                double f = ecc * Math.Sinh(h) - h - meanAnomaly;
                double fp = ecc * Math.Cosh(h) - 1.0;
                if (Math.Abs(fp) < 1e-15) break;
                double step = f / fp;
                h -= step;
                if (double.IsNaN(h) || double.IsInfinity(h)) return false;
                if (Math.Abs(step) < 1e-13) break;
            }
            hyperbolicAnomaly = h;
            return true;
        }

        /// <summary>
        /// PURE: does a segment's conic stay above <paramref name="bodyRadius"/> over its OWN
        /// <c>[startUT, endUT]</c> span? True only when no periapsis passage falls strictly
        /// inside the span AND both endpoint radii clear the surface by
        /// <see cref="ConicSurfaceClearanceMeters"/>. With no periapsis inside the span the
        /// radius has no interior minimum, so its minimum IS an endpoint - which is what makes
        /// the two-endpoint test sufficient rather than a sampling heuristic.
        ///
        /// Returns FALSE on any unusable input (unknown gravitational parameter, degenerate
        /// elements, empty span). Every caller treats false as "not orbit-owned", so the
        /// unknown case fails closed to the traced-leg path, which always draws.
        /// </summary>
        internal static bool IsConicSpanAboveSurface(
            OrbitSegment segment, double gravParameter, double bodyRadius)
        {
            if (double.IsNaN(bodyRadius) || double.IsInfinity(bodyRadius) || bodyRadius <= 0.0)
                return false;
            if (segment.endUT <= segment.startUT) return false;
            if (!TryGetConicMeanAnomalyAtUT(segment, gravParameter, segment.startUT, out double m0))
                return false;
            if (!TryGetConicMeanAnomalyAtUT(segment, gravParameter, segment.endUT, out double m1))
                return false;
            if (ConicSpanContainsPeriapsis(m0, m1, segment.eccentricity)) return false;
            if (!TryGetConicRadiusAtUT(segment, gravParameter, segment.startUT, out double r0))
                return false;
            if (!TryGetConicRadiusAtUT(segment, gravParameter, segment.endUT, out double r1))
                return false;
            double floor = bodyRadius + ConicSurfaceClearanceMeters;
            return r0 > floor && r1 > floor;
        }

        /// <summary>
        /// PURE: does a periapsis passage fall strictly inside the mean-anomaly interval
        /// <c>(m0, m1)</c>? Periapsis sits at <c>M = 0</c>, repeating every 2*pi on a closed
        /// orbit and occurring exactly once on a hyperbola.
        /// </summary>
        internal static bool ConicSpanContainsPeriapsis(double m0, double m1, double ecc)
        {
            if (m1 <= m0) return false;
            if (ecc >= 1.0) return m0 < 0.0 && m1 > 0.0;
            double twoPi = 2.0 * Math.PI;
            if (m1 - m0 >= twoPi) return true;
            // First multiple of 2*pi strictly greater than m0.
            double k = Math.Floor(m0 / twoPi) + 1.0;
            return k * twoPi < m1;
        }
    }
}
