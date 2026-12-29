using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Finds the saved ships and the path a ghost's marks are read from (<see cref="GhostMarkPlan"/>): all
    /// the recordings of the row it belongs to, and the pieces that came off on the way. Reads only.
    /// </summary>
    internal static class GhostMarkSource
    {
        private const string Tag = "GhostMarks";
        internal const int MaxPlans = 64;
        // Two pieces of one row meet to the tick; a rewound flight's old and new ends overlap.
        private const double SeamSeconds = 1.0;

        private struct KeptPlan
        {
            internal int version;
            internal GhostMarkPlan plan;
        }

        private static readonly Dictionary<string, KeptPlan> plans = new Dictionary<string, KeptPlan>(StringComparer.Ordinal);

        /// <summary>The marks of the row <paramref name="traj"/> belongs to; null when no part of it has any
        /// of the mod's data. Kept until a recording is added or changed.</summary>
        internal static GhostMarkPlan For(IPlaybackTrajectory traj)
        {
            string id = ShipRowId.Recorded(traj.RecordingId);
            Recording rec = FindRecorded(id, out RecordingTree tree) ?? traj as Recording;
            if (rec == null) return null;
            if (tree == null) return Build(rec, null, new GameWorld());
            int version = RecordingStore.StateVersion;
            if (plans.TryGetValue(id, out KeptPlan kept) && kept.version == version) return kept.plan;
            if (plans.Count >= MaxPlans) plans.Clear();
            GhostMarkPlan plan = Build(rec, tree, new GameWorld());
            plans[id] = new KeptPlan { version = version, plan = plan };
            return plan;
        }

        private static Recording FindRecorded(string id, out RecordingTree tree)
        {
            tree = null;
            if (string.IsNullOrEmpty(id)) return null;
            foreach (RecordingTree candidate in RecordingStore.CommittedTrees)
                if (candidate?.Recordings != null && candidate.Recordings.TryGetValue(id, out Recording rec) && rec != null)
                {
                    tree = candidate;
                    return rec;
                }
            return null;
        }

        internal static GhostMarkPlan Build(Recording rec, RecordingTree tree, IGhostMarkWorld world)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            List<Recording> row = Row(rec, tree);
            Recording first = row[0], last = row[row.Count - 1];
            ConfigNode startShip = first.GhostVisualSnapshot;
            Dictionary<uint, GhostMarkPart> start = GhostMarkPart.ReadAll(startShip);
            Dictionary<uint, GhostMarkPart> end = GhostMarkPart.ReadAll(RecordingSidecarStore.ReadVesselSnapshotWithoutKeeping(last));
            if (start == null && end == null) return null;

            Dictionary<uint, List<uint>> children = GhostVisualBuilder.BuildPartSubtreeMap(startShip ?? last.VesselSnapshot);
            var path = GhostMarkPath.Along(row, world, pid => Below(children, pid));
            var plan = GhostMarkPlan.Build(path, first.StartUT, start, ShipsOnTheWay(row, tree), last.EndUT, end,
                cameOff: !string.IsNullOrEmpty(first.ParentBranchPointId));
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Marks planned: rec={0} vessel='{1}' pieces={2} parts={3} startShip={4} endShip={5} startedClean={6} " +
                "heat={7:G4} burned={8:F1}s nearGround={9:F1}s ms={10:F1}",
                rec.RecordingId, rec.VesselName, row.Count, plan.PartCount, start != null, end != null, plan.StartedClean,
                path.scorch.Total, path.allEngines.Total, path.dust.Total, clock.Elapsed.TotalMilliseconds));
            return plan;
        }

        // The pieces of the row in flight order: along the chain from this one, each starting where the one
        // before it ends, so that of two flights from one rewind point only the asked one's is taken.
        private static List<Recording> Row(Recording rec, RecordingTree tree)
        {
            var row = new List<Recording> { rec };
            if (tree?.Recordings == null || string.IsNullOrEmpty(rec.ChainId)) return row;
            for (Recording r = rec; (r = Beside(r, tree, before: true)) != null;) row.Insert(0, r);
            for (Recording r = rec; (r = Beside(r, tree, before: false)) != null;) row.Add(r);
            return row;
        }

        private static Recording Beside(Recording rec, RecordingTree tree, bool before)
        {
            Recording nearest = null;
            foreach (Recording r in tree.Recordings.Values)
            {
                if (r == null || r.ChainBranch != rec.ChainBranch || !string.Equals(r.ChainId, rec.ChainId, StringComparison.Ordinal))
                    continue;
                if (before ? r.ChainIndex >= rec.ChainIndex || Math.Abs(r.EndUT - rec.StartUT) > SeamSeconds
                        : r.ChainIndex <= rec.ChainIndex || Math.Abs(r.StartUT - rec.EndUT) > SeamSeconds)
                    continue;
                if (nearest == null || (before ? r.ChainIndex > nearest.ChainIndex : r.ChainIndex < nearest.ChainIndex)) nearest = r;
            }
            return nearest;
        }

        // Stages, undocked ships, docked pairs and broken-off pieces: each begins with the ship as it was then.
        private static IEnumerable<KeyValuePair<double, Dictionary<uint, GhostMarkPart>>> ShipsOnTheWay(
            List<Recording> row, RecordingTree tree)
        {
            if (tree?.BranchPoints == null) yield break;
            foreach (BranchPoint bp in tree.BranchPoints)
            {
                if (bp?.ParentRecordingIds == null || bp.ChildRecordingIds == null
                    || !row.Exists(r => bp.ParentRecordingIds.Contains(r.RecordingId)))
                    continue;
                foreach (string childId in bp.ChildRecordingIds)
                    if (childId != null && tree.Recordings.TryGetValue(childId, out Recording child)
                        && child?.GhostVisualSnapshot != null && !row.Contains(child))
                        yield return new KeyValuePair<double, Dictionary<uint, GhostMarkPart>>(
                            bp.UT, GhostMarkPart.ReadAll(child.GhostVisualSnapshot));
            }
        }

        private static IEnumerable<uint> Below(Dictionary<uint, List<uint>> children, uint pid)
        {
            var open = new Stack<uint>();
            var seen = new HashSet<uint>();
            open.Push(pid);
            while (open.Count > 0)
            {
                if (!children.TryGetValue(open.Pop(), out List<uint> below)) continue;
                foreach (uint child in below)
                    if (seen.Add(child)) open.Push(child);
            }
            return seen;
        }

        private sealed class GameWorld : IGhostMarkWorld
        {
            private string name;
            private CelestialBody body;

            [MethodImpl(MethodImplOptions.NoInlining)]
            private CelestialBody Body(string bodyName)
            {
                if (name != bodyName)
                {
                    name = bodyName;
                    body = string.IsNullOrEmpty(bodyName) ? null : FlightGlobals.GetBodyByName(bodyName);
                }
                return body;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public double AirDensity(string bodyName, double altitude)
            {
                CelestialBody at = Body(bodyName);
                if (at == null || !at.atmosphere || altitude >= at.atmosphereDepth) return 0.0;
                double pressure = at.GetPressure(altitude);
                return pressure > 0.0 ? at.GetDensity(pressure, at.GetTemperature(altitude)) : 0.0;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public Vector3d OverTheGround(in TrajectoryPoint from, in TrajectoryPoint to)
            {
                CelestialBody at = Body(from.bodyName);
                if (at == null) return Vector3d.zero;
                Vector3d way = at.GetWorldSurfacePosition(to.latitude, to.longitude, to.altitude)
                    - at.GetWorldSurfacePosition(from.latitude, from.longitude, from.altitude);
                return at.bodyTransform.InverseTransformDirection(way);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public double GroundAltitude(in TrajectoryPoint sample)
            {
                CelestialBody at = Body(sample.bodyName);
                if (at == null) return double.NaN;
                // Ground below the datum is ground (a basin of the Mun); below the sea it is not.
                double ground = LiveGround.ReadAltitude(at, sample.latitude, sample.longitude);
                return at.ocean ? Math.Max(ground, 0.0) : ground;
            }
        }
    }
}
