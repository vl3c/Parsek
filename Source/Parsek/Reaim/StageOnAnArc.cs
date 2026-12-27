using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// A stage dropped on the way between two planets (docs/dev/plans/plan-slingshot-missions.md section 3). What was
    /// recorded of it lies on the recorded way, which no launch flies, so it falls from the ship on the launch's arc: off the
    /// same side and as fast as recorded, then on its own orbit round the root. The arc is a coast, so the ship does not
    /// thrust away from it.
    /// </summary>
    internal static class StageOnAnArc
    {
        // The parting speed is the middle one of the steps in this long.
        private const double PartingSeconds = 3.0;

        // The seams the coverage rule for dropped stages draws across (DebrisRelativePlaybackPolicy): between two stretches, and
        // from the last sample of one to its end.
        private const double JoinSeconds = 0.5, PastTheSampleSeconds = 3.0;

        /// <summary>
        /// The orbits of <paramref name="stage"/> beside a ship on <paramref name="arc"/> up to <paramref name="untilUT"/>: one
        /// orbit, over each stretch it was recorded in. Empty when its samples do not say how it came off.
        /// <paramref name="recordedWay"/> is an orbit of the ship as recorded, for the way it was held.
        /// </summary>
        internal static List<OrbitSegment> Of(IPlaybackTrajectory stage, OrbitSegment recordedWay, OrbitSegment arc, double untilUT, TourBody root)
        {
            var over = new List<OrbitSegment>();
            if (!(untilUT > stage.StartUT) || !(FallOf(stage, recordedWay, arc, root) is OrbitSegment fall))
                return over;
            foreach (KeyValuePair<double, double> stretch in Recorded(stage))
            {
                fall.startUT = Math.Max(stretch.Key, stage.StartUT);
                fall.endUT = Math.Min(stretch.Value, untilUT);
                if (fall.endUT > fall.startUT)
                    over.Add(fall);
            }
            return over;
        }

        /// <summary>The recorded times of <paramref name="stage"/> that something was recorded or predicted for: a hole in its
        /// recording stays one on every launch.</summary>
        internal static List<KeyValuePair<double, double>> Recorded(IPlaybackTrajectory stage)
        {
            var parts = new List<KeyValuePair<double, double>>();
            foreach (TrackSection s in stage.TrackSections ?? new List<TrackSection>())
            {
                double from = s.startUT, until = s.endUT;
                if (s.referenceFrame == ReferenceFrame.Relative)
                {
                    if (s.bodyFixedFrames == null || s.bodyFixedFrames.Count < 2)
                        continue;
                    double first = s.bodyFixedFrames[0].ut, last = s.bodyFixedFrames[s.bodyFixedFrames.Count - 1].ut;
                    from = first - from <= PastTheSampleSeconds ? from : first;
                    until = until - last <= PastTheSampleSeconds ? until : last;
                }
                parts.Add(new KeyValuePair<double, double>(from, until));
            }
            foreach (OrbitSegment s in stage.OrbitSegments ?? new List<OrbitSegment>())
                if (s.isPredicted)
                    parts.Add(new KeyValuePair<double, double>(s.startUT, s.endUT));
            var joined = new List<KeyValuePair<double, double>>();
            foreach (KeyValuePair<double, double> part in parts.OrderBy(p => p.Key))
            {
                int at = joined.Count - 1;
                if (at >= 0 && part.Key <= joined[at].Value + JoinSeconds)
                    joined[at] = new KeyValuePair<double, double>(joined[at].Key, Math.Max(joined[at].Value, part.Value));
                else
                    joined.Add(part);
            }
            return joined;
        }

        private static OrbitSegment? FallOf(IPlaybackTrajectory stage, OrbitSegment recordedWay, OrbitSegment arc, TourBody root)
        {
            double from = stage.StartUT;
            if (!TryPlaces(stage.TrackSections, from, root.Name, out List<TrajectoryPoint> beside, out List<TrajectoryPoint> places)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(recordedWay, root.Mu, out TwoBodyOrbit flown)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(arc, root.Mu, out TwoBodyOrbit drawn))
                return null;
            // Both in the ship's orbital frame, so they keep their side of it on any arc.
            var offsets = new List<Vector3>();
            for (int i = 0; i < beside.Count; i++)
            {
                flown.GetStateAtUT(beside[i].ut, out Vector3d p, out Vector3d v);
                Quaternion toOrbital = TrajectoryMath.PureInverse(OrbitalFrame(p, v, root.GroundAngleDeg(beside[i].ut)));
                Quaternion ship = TrajectoryMath.PureMultiply(TrajectoryMath.PureNormalize(places[i].rotation),
                    TrajectoryMath.PureInverse(TrajectoryMath.PureNormalize(beside[i].rotation)));
                offsets.Add(TrajectoryMath.PureRotateVector(TrajectoryMath.PureMultiply(toOrbital, ship),
                    new Vector3((float)beside[i].latitude, (float)beside[i].longitude, (float)beside[i].altitude)));
            }
            // One step can hold a jump of a physics frame at the ship's speed, 200 m at 10 km/s, so not the first or the mean.
            List<Vector3> steps = Enumerable.Range(1, offsets.Count - 1).Where(i => beside[i].ut > beside[i - 1].ut)
                .Select(i => (offsets[i] - offsets[i - 1]) / (float)(beside[i].ut - beside[i - 1].ut)).OrderBy(s => s.magnitude).ToList();
            if (steps.Count == 0)
                return null;

            drawn.GetStateAtUT(from, out Vector3d at, out Vector3d velocity);
            Quaternion onArc = OrbitalFrame(at, velocity, 0.0);
            if (!TryOrbit(at + Turned(onArc, offsets[0]), velocity + Turned(onArc, steps[steps.Count / 2]), root.Mu, from, out OrbitSegment orbit))
                return null;
            flown.GetStateAtUT(from, out Vector3d firstP, out Vector3d firstV);
            orbit.orbitalFrameRotation = TrajectoryMath.PureNormalize(TrajectoryMath.PureMultiply(
                TrajectoryMath.PureInverse(OrbitalFrame(firstP, firstV, root.GroundAngleDeg(from))), TrajectoryMath.PureNormalize(places[0].rotation)));
            orbit.bodyName = root.Name;
            orbit.aimedClockSeconds = arc.aimedClockSeconds;
            ParsekLog.Verbose("Reaim", string.Format(CultureInfo.InvariantCulture,
                "dropped stage on an arc: rec={0} ut={1:F1} off={2:F1}m parts={3:F2}m/s", stage.RecordingId ?? "?", from,
                offsets[0].magnitude, steps[steps.Count / 2].magnitude));
            return orbit;
        }

        // The stage's first samples beside the ship it came off, and the same ones over the ground of the root. None when it came
        // off at a planet that the tour leaves out: they are over another ground.
        private static bool TryPlaces(List<TrackSection> sections, double from, string root, out List<TrajectoryPoint> beside, out List<TrajectoryPoint> places)
        {
            beside = new List<TrajectoryPoint>();
            places = new List<TrajectoryPoint>();
            int s = TrajectoryMath.FindTrackSectionForUT(sections, from);
            if (s < 0 || sections[s].referenceFrame != ReferenceFrame.Relative || sections[s].frames == null || sections[s].bodyFixedFrames == null)
                return false;
            List<TrajectoryPoint> frames = sections[s].frames, over = sections[s].bodyFixedFrames;
            for (int i = 0; i < frames.Count && i < over.Count && frames[i].ut <= from + PartingSeconds && frames[i].ut == over[i].ut
                && string.Equals(over[i].bodyName, root, StringComparison.Ordinal); i++)
            {
                beside.Add(frames[i]);
                places.Add(over[i]);
            }
            return beside.Count > 1;
        }

        // The game's axes over the ground (y up the pole) of an orbit's state, whose z goes up the pole: forward along the
        // way, up away from the root.
        private static Quaternion OrbitalFrame(Vector3d position, Vector3d velocity, double groundAngleDeg)
        {
            double angle = groundAngleDeg % 360.0 * Math.PI / 180.0, cos = Math.Cos(angle), sin = Math.Sin(angle);
            Vector3 OverTheGround(Vector3d v)
            {
                double size = v.magnitude;
                return new Vector3((float)((v.x * cos + v.y * sin) / size), (float)(v.z / size), (float)((v.y * cos - v.x * sin) / size));
            }
            return TrajectoryMath.PureLookRotation(OverTheGround(velocity), OverTheGround(position));
        }

        private static Vector3d Turned(Quaternion onArc, Vector3 inOrbitalFrame)
        {
            Vector3 v = TrajectoryMath.PureRotateVector(onArc, inOrbitalFrame);
            return new Vector3d(v.x, v.z, v.y);
        }

        /// <summary>
        /// The orbit through a state in the stored element frame. The stage is metres from a ship ten million km from the
        /// root, so every angle is an arc tangent: the arc cosines of <see cref="TwoBodyOrbit.TryCreate"/> are good for
        /// 1e-8 near an apsis, a hundred metres there.
        /// </summary>
        internal static bool TryOrbit(Vector3d p, Vector3d v, double mu, double ut, out OrbitSegment orbit)
        {
            orbit = default(OrbitSegment);
            Vector3d h = Vector3d.Cross(p, v), e = Vector3d.Cross(v, h) / mu - p / p.magnitude;
            double ecc = e.magnitude, energy = 0.5 * v.sqrMagnitude - mu / p.magnitude, level = Math.Sqrt(h.x * h.x + h.y * h.y);
            if (!(h.magnitude > 0.0) || !(ecc > 1e-9) || !(Math.Abs(ecc - 1.0) > 1e-9) || !(Math.Abs(energy) > 0.0))
                return false;
            Vector3d node = level > 0.0 ? new Vector3d(-h.y / level, h.x / level, 0.0) : new Vector3d(1.0, 0.0, 0.0), pole = h / h.magnitude,
                low = e / ecc;
            double trueAnomaly = Math.Atan2(Vector3d.Dot(p, Vector3d.Cross(pole, low)), Vector3d.Dot(p, low)), half = Math.Tan(0.5 * trueAnomaly), mean;
            if (ecc < 1.0)
            {
                double eccentric = 2.0 * Math.Atan(Math.Sqrt((1.0 - ecc) / (1.0 + ecc)) * half);
                mean = eccentric - ecc * Math.Sin(eccentric);
            }
            else
            {
                double x = Math.Sqrt((ecc - 1.0) / (ecc + 1.0)) * half, hyperbolic = Math.Log((1.0 + x) / (1.0 - x));
                mean = ecc * Math.Sinh(hyperbolic) - hyperbolic;
            }
            const double Deg = 180.0 / Math.PI;
            orbit = new OrbitSegment
            {
                inclination = Math.Atan2(level, h.z) * Deg, eccentricity = ecc, semiMajorAxis = -mu / (2.0 * energy),
                longitudeOfAscendingNode = Math.Atan2(node.y, node.x) * Deg,
                argumentOfPeriapsis = Math.Atan2(Vector3d.Dot(low, Vector3d.Cross(pole, node)), Vector3d.Dot(low, node)) * Deg,
                meanAnomalyAtEpoch = mean, epoch = ut,
            };
            return !double.IsNaN(mean) && !double.IsInfinity(mean);
        }
    }
}
