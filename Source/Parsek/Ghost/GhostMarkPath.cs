using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>A sum that only grows, known at some moments and even between them.</summary>
    internal sealed class GhostMarkCurve
    {
        private readonly List<double> uts = new List<double>();
        private readonly List<double> sums = new List<double>();
        // For the scorch curve: the sum of dose times airflow direction, in the vessel's axes.
        private readonly List<Vector3d> directions;

        internal GhostMarkCurve(bool withDirection = false)
        {
            if (withDirection) directions = new List<Vector3d>();
        }

        internal double Total => sums.Count > 0 ? sums[sums.Count - 1] : 0.0;
        internal Vector3d TotalDirection => directions != null && directions.Count > 0 ? directions[directions.Count - 1] : Vector3d.zero;
        internal int Count => uts.Count;

        /// <summary>The sum at <paramref name="ut"/>; a moment before the last one known is not taken.</summary>
        internal void Add(double ut, double sum, Vector3d direction = default(Vector3d))
        {
            int last = uts.Count - 1;
            if (last >= 0 && ut < uts[last]) return;
            // Nothing in a straight, flat stretch but its two ends.
            if (last >= 1 && sums[last] == sum && sums[last - 1] == sum)
            {
                uts[last] = ut;
                return;
            }
            uts.Add(ut);
            sums.Add(sum);
            directions?.Add(direction);
        }

        internal double At(double ut)
        {
            int i = Find(ut, out double f);
            return i < 0 ? 0.0 : f > 0.0 ? sums[i] + (sums[i + 1] - sums[i]) * f : sums[i];
        }

        internal Vector3d DirectionAt(double ut)
        {
            if (directions == null) return Vector3d.zero;
            int i = Find(ut, out double f);
            return i < 0 ? Vector3d.zero : f > 0.0 ? directions[i] + (directions[i + 1] - directions[i]) * f : directions[i];
        }

        private int Find(double ut, out double f)
        {
            f = 0.0;
            int low = 0, high = uts.Count - 1;
            if (high < 0 || ut < uts[0]) return -1;
            if (ut >= uts[high]) return high;
            while (high - low > 1)
            {
                int mid = (low + high) >> 1;
                if (uts[mid] <= ut) low = mid; else high = mid;
            }
            double span = uts[high] - uts[low];
            if (span > 0.0) f = (ut - uts[low]) / span;
            return low;
        }
    }

    /// <summary>What the flown path must be asked about the planets, answered by the game or by a test.</summary>
    internal interface IGhostMarkWorld
    {
        /// <summary>Air density (kg/m3); 0 without air.</summary>
        double AirDensity(string bodyName, double altitude);
        /// <summary>From one sample to the next over the ground, in the axes <c>srfRelRotation</c> is stored in.</summary>
        Vector3d OverTheGround(in TrajectoryPoint from, in TrajectoryPoint to);
        /// <summary>The altitude of the ground or the sea below a sample.</summary>
        double GroundAltitude(in TrajectoryPoint at);
    }

    /// <summary>
    /// When along a recorded flight marks were laid down. The saved ships say how much each part had at a
    /// few moments; these curves say how that spread over the time between: scorch by the mod's own heating
    /// formula over the recorded path, soot by the time the engines burned, dust by the time they burned
    /// close to the ground. Pure.
    /// </summary>
    internal sealed class GhostMarkPath
    {
        // ModuleLosketBurn.FixedUpdate of 1.2.4: Sutton-Graves heating over a threshold, from 200 m/s.
        internal const double HeatConstant = 1.83e-4, HeatThreshold = 5000.0, MinSpeed = 200.0;
        /// <summary>Engines raise dust below this height, less the higher they are.</summary>
        internal const double DustHeight = 100.0;

        internal readonly GhostMarkCurve scorch = new GhostMarkCurve(withDirection: true);
        internal readonly GhostMarkCurve dust = new GhostMarkCurve();
        internal readonly GhostMarkCurve allEngines = new GhostMarkCurve();
        internal readonly Dictionary<uint, GhostMarkCurve> engines = new Dictionary<uint, GhostMarkCurve>();

        /// <summary>The time a part's own engines burned; the whole ship's for a part that has none.</summary>
        internal GhostMarkCurve Soot(uint pid) => engines.TryGetValue(pid, out GhostMarkCurve own) ? own : allEngines;

        /// <param name="pieces">The recordings of one row, in the order they were flown.</param>
        /// <param name="subtree">The parts that leave with a part, itself among them or not; null for none.</param>
        internal static GhostMarkPath Along(IReadOnlyList<IPlaybackTrajectory> pieces, IGhostMarkWorld world,
            Func<uint, IEnumerable<uint>> subtree)
        {
            var path = new GhostMarkPath();
            if (pieces.Count == 0) return path;
            path.ReadEngines(pieces, subtree);
            path.ReadSamples(pieces, world);
            return path;
        }

        private void ReadEngines(IReadOnlyList<IPlaybackTrajectory> pieces, Func<uint, IEnumerable<uint>> subtree)
        {
            var throttles = new Dictionary<ulong, float>();
            var sums = new Dictionary<uint, double>();
            double last = pieces[0].StartUT, all = 0.0, end = last;
            allEngines.Add(last, 0.0);

            void RunTo(double ut)
            {
                if (!(ut > last)) return;
                double total = 0.0;
                foreach (KeyValuePair<ulong, float> engine in throttles)
                {
                    uint pid = (uint)(engine.Key >> 8);
                    sums.TryGetValue(pid, out double sum);
                    sums[pid] = sum + engine.Value * (ut - last);
                    total += engine.Value;
                }
                all += total * (ut - last);
                last = ut;
                allEngines.Add(ut, all);
                foreach (KeyValuePair<uint, double> own in sums) engines[own.Key].Add(ut, own.Value);
            }

            foreach (IPlaybackTrajectory piece in pieces)
            {
                if (piece.EndUT > end) end = piece.EndUT;
                List<PartEvent> events = piece.PartEvents;
                for (int i = 0; events != null && i < events.Count; i++)
                {
                    PartEvent e = events[i];
                    ulong key = ((ulong)e.partPersistentId << 8) | (uint)(e.moduleIndex & 0xFF);
                    switch (e.eventType)
                    {
                        case PartEventType.EngineIgnited:
                        case PartEventType.EngineThrottle:
                        case PartEventType.EngineShutdown:
                            RunTo(e.ut);
                            float throttle = e.eventType == PartEventType.EngineShutdown || !(e.value > 0f) ? 0f : Math.Min(e.value, 1f);
                            if (!engines.ContainsKey(e.partPersistentId))
                            {
                                var own = new GhostMarkCurve();
                                own.Add(last, 0.0);
                                engines[e.partPersistentId] = own;
                                sums[e.partPersistentId] = 0.0;
                            }
                            throttles[key] = throttle;
                            break;
                        case PartEventType.Decoupled:
                        case PartEventType.Destroyed:
                            if (throttles.Count == 0) break;
                            RunTo(e.ut);
                            Stop(throttles, e.partPersistentId);
                            IEnumerable<uint> gone = subtree?.Invoke(e.partPersistentId);
                            if (gone != null) foreach (uint pid in gone) Stop(throttles, pid);
                            break;
                    }
                }
            }
            RunTo(end);
        }

        private static void Stop(Dictionary<ulong, float> throttles, uint pid)
        {
            for (uint module = 0; module <= 0xFF; module++)
            {
                ulong key = ((ulong)pid << 8) | module;
                if (throttles.ContainsKey(key)) throttles[key] = 0f;
                else if (module > 8) break;
            }
        }

        private void ReadSamples(IReadOnlyList<IPlaybackTrajectory> pieces, IGhostMarkWorld world)
        {
            double heat = 0.0, dusty = 0.0;
            Vector3d from = Vector3d.zero;
            // The ground under a launch is a pad or a runway, where the mod raises no dust.
            bool leaving = string.Equals(pieces[0].StartSituation, "Prelaunch", StringComparison.OrdinalIgnoreCase);
            // How far the ship may still move before it can be low enough to raise dust again.
            double clear = 0.0;
            scorch.Add(pieces[0].StartUT, 0.0);
            dust.Add(pieces[0].StartUT, 0.0);
            foreach (IPlaybackTrajectory piece in pieces)
                foreach (List<TrajectoryPoint> samples in BodyFixedSamples(piece))
                    for (int i = 1; i < samples.Count; i++)
                    {
                        TrajectoryPoint a = samples[i - 1], b = samples[i];
                        double dt = b.ut - a.ut;
                        if (!(dt >= GhostSurfaceVelocity.MinBracketSeconds) || dt > GhostSurfaceVelocity.MaxBracketSeconds
                            || !string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
                            continue;
                        Vector3d way = world.OverTheGround(a, b);
                        double length = way.magnitude;
                        if (double.IsNaN(length) || double.IsInfinity(length)) continue;

                        double speed = length / dt;
                        if (speed >= MinSpeed)
                        {
                            double flux = HeatFlux(world.AirDensity(a.bodyName, 0.5 * (a.altitude + b.altitude)), speed);
                            if (flux > 0.0)
                            {
                                scorch.Add(a.ut, heat, from);
                                heat += flux * dt;
                                Vector3 inShip = TrajectoryMath.PureRotateVector(
                                    TrajectoryMath.PureInverse(b.rotation), (Vector3)(way / length));
                                from += (Vector3d)inShip * (flux * dt);
                                scorch.Add(b.ut, heat, from);
                            }
                        }

                        clear -= length;
                        if (clear > 0.0) continue;
                        double burned = allEngines.At(b.ut) - allEngines.At(a.ut);
                        if (!leaving && !(burned > 0.0)) continue;
                        double height = b.altitude - world.GroundAltitude(b);
                        if (double.IsNaN(height)) continue;
                        // Half of it: the ground may rise to meet the ship.
                        clear = 0.5 * (height - DustHeight);
                        if (height >= DustHeight) leaving = false;
                        if (leaving || height >= DustHeight || !(burned > 0.0)) continue;
                        double near = 1.0 - Math.Max(height, 0.0) / DustHeight;
                        dust.Add(a.ut, dusty);
                        dusty += burned * near * near;
                        dust.Add(b.ut, dusty);
                    }
        }

        internal static double HeatFlux(double density, double speed)
        {
            if (!(density > 0.0) || !(speed >= MinSpeed)) return 0.0;
            double flux = HeatConstant * Math.Sqrt(density) * speed * speed * speed - HeatThreshold;
            return flux > 0.0 ? flux : 0.0;
        }

        // The stretches with latitude, longitude and altitude in them. An orbit on rails lays nothing down,
        // and a Relative section's own samples are metres from its anchor.
        private static IEnumerable<List<TrajectoryPoint>> BodyFixedSamples(IPlaybackTrajectory piece)
        {
            List<TrackSection> sections = piece.TrackSections;
            if (sections == null || sections.Count == 0)
            {
                if (piece.Points != null) yield return piece.Points;
                yield break;
            }
            for (int i = 0; i < sections.Count; i++)
            {
                List<TrajectoryPoint> samples = sections[i].referenceFrame == ReferenceFrame.Absolute
                    ? sections[i].frames : GhostSurfaceVelocity.SelectRelativeSectionBodyFixedFrames(sections[i]);
                if (samples != null) yield return samples;
            }
        }
    }
}
