using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>A probe that a ship of a forged flight lets go on its way: on along the ship's orbit until it burns, once, and
    /// then wherever that leads, out of the planet's space and round the Sun.</summary>
    internal sealed class ProbeLetGo
    {
        internal double PartsUT, BurnUT;
        /// <summary>What the burn changes, in the element frame of the orbit it was made on.</summary>
        internal Vector3d Burn;
        /// <summary>The orbits it flew from the parting on, whether they are on record or not.</summary>
        internal readonly List<OrbitSegment> Flown = new List<OrbitSegment>();
        internal Recording Recording;

        /// <param name="push">The speed after the burn, from the place, the speed before and the pull of the body there.</param>
        /// <param name="recordedAfterSeconds">How long after the parting its own record begins.</param>
        /// <param name="flies">How long it is on record from there on.</param>
        /// <param name="inStore">The flight is in the <see cref="RecordingStore"/>, and so goes the probe's record.</param>
        internal static ProbeLetGo Add(LoopWorld world, ForgedFlight f, double partsUT, double burnsAfterSeconds,
            Func<Vector3d, Vector3d, double, Vector3d> push, double flies, double recordedAfterSeconds = 0.0, string id = "probe", bool inStore = true)
        {
            var sky = (Reaim.ITourBodies)world.Bodies;
            Recording ship = f.Committed.Last(r => r.StartUT <= partsUT && r.EndUT >= partsUT && r.OrbitSegments.Any(s => s.startUT <= partsUT && s.endUT > partsUT));
            OrbitSegment on = ship.OrbitSegments.Last(s => s.startUT <= partsUT && s.endUT > partsUT);
            var made = new ProbeLetGo { PartsUT = partsUT, BurnUT = partsUT + burnsAfterSeconds };
            string body = on.bodyName;
            TwoBodyOrbit.TryCreateFromSegmentStoredFrame(on, sky.Find(body).Mu, out TwoBodyOrbit orbit);
            double from = partsUT, end = partsUT + recordedAfterSeconds + flies;
            bool burnt = false;
            while (from < end || !burnt)
            {
                double until = burnt ? end : made.BurnUT;
                Reaim.TourBody at = sky.Find(body);
                Vector3d p, v;
                if (at.Parent != null)
                    for (double ut = from + 10.0; ut < until; ut += 10.0)
                    {
                        orbit.GetStateAtUT(ut, out p, out v);
                        if (p.magnitude >= at.SoiRadius && Vector3d.Dot(p, v) > 0.0)
                            until = ut;
                    }
                if (until > from)
                    made.Flown.Add(BallisticExtrapolator.CreateSegmentStoredFrame(orbit, body, from, until));
                orbit.GetStateAtUT(until, out p, out v);
                if (!burnt && until == made.BurnUT)
                {
                    Vector3d after = push(p, v, at.Mu);
                    made.Burn = after - v;
                    v = after;
                    burnt = true;
                }
                else if (until < end)
                {
                    at.StateAt(until, out Vector3d planet, out Vector3d moves);
                    p += planet;
                    v += moves;
                    body = at.Parent;
                }
                Assert.True(TwoBodyOrbit.TryCreate(p, v, sky.Find(body).Mu, until, out orbit));
                from = until;
            }
            made.Recording = new Recording
            {
                RecordingId = id, TreeId = f.Tree.Id, VesselName = id, VesselPersistentId = 777u + (uint)f.Tree.BranchPoints.Count,
                RecordedVesselGuid = ForgeIds.Id(id, 1), ParentAnchorRecordingId = ship.RecordingId,
                StartBodyName = on.bodyName, StartSituation = "Orbiting", ParentBranchPointId = "parts-" + id,
                ExplicitStartUT = partsUT + recordedAfterSeconds, ExplicitEndUT = end,
            };
            foreach (OrbitSegment flown in made.Flown)
            {
                OrbitSegment s = flown;
                s.startUT = Math.Max(s.startUT, partsUT + recordedAfterSeconds);
                if (s.endUT > s.startUT)
                    made.Recording.OrbitSegments.Add(s);
            }
            var bp = new BranchPoint { Id = "parts-" + id, UT = partsUT, Type = BranchPointType.JointBreak };
            bp.ParentRecordingIds.Add(ship.RecordingId);
            bp.ChildRecordingIds.Add(id);
            f.Tree.BranchPoints.Add(bp);
            f.Tree.Recordings[id] = made.Recording;
            if (inStore)
                RecordingStore.AddRecordingWithTreeForTesting(made.Recording);
            return made;
        }

        /// <summary>The same for a flight that is written into a save (<see cref="ForgedSave"/>): the probe's record as the recorder
        /// leaves one it only followed on rails, with ids that are the same each time.</summary>
        internal static void AddAsRecorded(LoopWorld world, ForgedFlight f, double partsUT, Func<Vector3d, Vector3d, double, Vector3d> push, double flies)
        {
            string id = ForgeIds.Id(f.Tree.Id, 4000);
            Recording r = Add(world, f, partsUT, 0.0, push, flies, id: id, inStore: false).Recording;
            r.VesselName = "Probe";
            r.VesselPersistentId = ForgeWriter.ProbePid;
            r.TreeOrder = f.Committed.Count;
            foreach (OrbitSegment s in r.OrbitSegments)
                r.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint, source = TrackSectionSource.Checkpoint,
                    startUT = s.startUT, endUT = s.endUT, checkpoints = new List<OrbitSegment> { s }, frames = new List<TrajectoryPoint>(),
                    minAltitude = float.NaN, maxAltitude = float.NaN,
                });
            ForgeWriter.EndInOrbit(r, r.OrbitSegments[r.OrbitSegments.Count - 1]);
            BranchPoint off = f.Tree.BranchPoints.Single(b => b.Id == r.ParentBranchPointId);
            off.Id = r.ParentBranchPointId = "bp" + ForgeIds.Id(f.Tree.Id, 4001).Substring(2);
            off.SplitCause = "DECOUPLE";
            off.DecouplerPartId = f.Committed[0].VesselPersistentId + 200u;
            off.CoalesceWindow = 0.5;
            off.ParentContinues = true;
            RecordingOptimizer.StampSplitRulesAtCommit(r, "forged flight");
            f.Committed.Add(r);
            f.OtherShipsEndUT = Math.Max(f.OtherShipsEndUT, r.ExplicitEndUT);
        }

        /// <summary>A burn along the way, so many m/s faster.</summary>
        internal static Func<Vector3d, Vector3d, double, Vector3d> Faster(double by) => (p, v, mu) => v + by * v.normalized;

        /// <summary>A burn away from a planet that is left this fast.</summary>
        internal static Func<Vector3d, Vector3d, double, Vector3d> Away(double leavesAt)
            => (p, v, mu) => v.normalized * Math.Sqrt(2.0 * mu / p.magnitude + leavesAt * leavesAt);
    }
}
