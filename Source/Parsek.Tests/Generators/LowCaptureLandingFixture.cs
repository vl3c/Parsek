using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.LoopRules;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>low-capture-landing</c> injection preset: the flight of <see cref="LowCaptureOrbitFixture"/> (low
    /// Kerbin orbit, a 40 s capture burn 10 km over Dres that ends as the orbit closes, 6.5 turns) that then comes
    /// down and lands (todo REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK). Consumer: lane LCO-2.
    ///
    /// <para>The flight is committed through the product's own commit, which cuts it into four rows: up to the
    /// deorbit burn (the capture burn and the parking orbit are in this one row, which is what the todo is
    /// about), the burn and the fall, the descent, and the stay. The rows are written into the save by the
    /// product's own writers.</para>
    ///
    /// <para>The ground. No committed flight tells a terrain height on Dres, and only the game can read one. So the
    /// ship comes down straight over its place for the last 8 km and to altitude 0, which is under Dres's ground
    /// everywhere: the game keeps a ghost on the ground it reaches. The stay carries a ground clearance of 0, so it
    /// is drawn on the terrain whatever its height; no sample in space or on the way down carries one (the game
    /// would draw it on the terrain, LCO-1's first flight). A watch has to end above Dres's highest ground.</para>
    /// </summary>
    internal static class LowCaptureLandingFixture
    {
        internal const string RecordingId = "lowcapturelanding00000000000lco2";
        internal const string VesselName = "Low Capture Lander";
        internal const string TreeId = "tree-" + RecordingId;
        internal const uint GhostRootPartPid = 100000u;

        /// <summary>Over every hill of Dres (its highest ground is about 5,700 m).</summary>
        internal const double ClearOfTheGroundAltitude = 7000.0;

        internal static MoonLaunchFixture.Chain BuildChain() => LowCaptureOrbitFixture.BuildChain(lands: true);

        /// <summary>When the ship, coming straight down, is at <see cref="ClearOfTheGroundAltitude"/>.</summary>
        internal static double ClearOfTheGroundUT(MoonLaunchFixture.Chain c) => c.BrakesFromUT + MoonLaunchFixture.BrakeSeconds
            + (MoonLaunchFixture.SiteDropFrom - ClearOfTheGroundAltitude) / MoonLaunchFixture.SiteDropSpeed;

        /// <summary>The flight as the recorder leaves it, one row.</summary>
        internal static Recording Flown(MoonLaunchFixture.Chain c)
        {
            RecordingBuilder b = MoonLaunchFixture.Record(c, RecordingId, VesselName)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(RecordingId));
            var rec = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(b.BuildV3Metadata(), rec);
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(b.BuildTrajectoryNode(), rec);
            rec.VesselPersistentId = GhostRootPartPid;
            foreach (List<TrajectoryPoint> frames in rec.TrackSections.Where(s => s.frames != null).Select(s => s.frames))
                for (int i = 0; i < frames.Count; i++)
                {
                    TrajectoryPoint p = frames[i];
                    if (p.bodyName != c.Opt.Target) continue;
                    p.velocity = Velocity(c, p.ut);
                    frames[i] = p;
                }
            rec.ExplicitStartUT = c.LaunchUT;
            rec.ExplicitEndUT = c.EndUT;
            if (!TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(rec, allowRelativeSections: true))
                throw new InvalidOperationException("the sections carry no whole flight");
            return rec;
        }

        // As the recorder stores it: against the stars, north as y. The map refuses an orbit for a sample without one.
        private static UnityEngine.Vector3 Velocity(MoonLaunchFixture.Chain c, double ut)
        {
            double half = 0.05, end = c.EndUT - 30.0;
            // Standing on the ground: with the ground, at the speed of the place itself.
            Vector3d At(double t)
            {
                TrajectoryPoint p = MoonLaunchFixture.OverTheGround(c, ut >= end ? end : t);
                double la = p.latitude * Math.PI / 180.0, r = p.altitude + SplitRuleV4.BodyOf(c.Opt.Target).Radius,
                    lo = (p.longitude + c.Opt.TargetGroundAtZeroDeg + 360.0 * (t / SplitRuleV4.BodyOf(c.Opt.Target).RotationPeriod % 1.0)) * Math.PI / 180.0;
                return new Vector3d(r * Math.Cos(la) * Math.Cos(lo), r * Math.Cos(la) * Math.Sin(lo), r * Math.Sin(la));
            }
            Vector3d v = (At(ut + half) - At(ut - half)) / (2.0 * half);
            return new UnityEngine.Vector3((float)v.x, (float)v.z, (float)v.y);
        }

        /// <summary>The flight committed and cut by the product, in stores it empties first. Each cut row then gets an
        /// id of its own that is the same in every run (<see cref="ForgeIds.Settle"/>).</summary>
        internal static RecordingTree Commit(MoonLaunchFixture.Chain c)
        {
            LoopFlight.ResetStores();
            Recording flown = Flown(c);
            var tree = new RecordingTree
            { Id = TreeId, TreeName = VesselName, RootRecordingId = RecordingId, ActiveRecordingId = RecordingId };
            tree.AddOrReplaceRecording(flown);
            flown.TreeId = TreeId;
            flown.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            if (!TreeCommitService.CommitTree(tree))
                throw new InvalidOperationException("the commit refused the flight");
            CommittedListOptimizer.RunOptimizationPass();
            tree = RecordingStore.CommittedTrees.Single();
            List<Recording> rows = RecordingStore.CommittedRecordings.OrderBy(r => r.StartUT).ToList();
            LoopFlight.ResetStores();
            ForgeIds.Settle(tree, rows, new[] { RecordingId });
            return tree;
        }

        /// <summary>Writes the flight into <paramref name="saveDir"/>: the rows' files once, the tree into each of <paramref name="files"/> that exists. Its clock stays.</summary>
        internal static void Inject(string saveDir, params string[] files)
        {
            using (ParsekLog.SuppressScope())
            {
                RecordingTree tree = Commit(BuildChain());
                foreach (Recording r in tree.Recordings.Values)
                    ForgedSave.WriteSidecars(r, VesselSnapshotBuilder.FlatProbeLander(VesselName, GhostRootPartPid)
                        .WithLaunchGuid(r.RecordedVesselGuid).Build(), Path.Combine(saveDir, "Parsek", "Recordings"));
                var node = new ConfigNode("RECORDING_TREE");
                tree.Save(node);
                ScenarioWriter writer = new ScenarioWriter().AddTree(node);
                foreach (string file in files.Select(n => Path.Combine(saveDir, n)).Where(File.Exists))
                    File.WriteAllText(file, writer.InjectIntoSave(File.ReadAllText(file)));
                LoopFlight.ResetStores();
            }
        }
    }
}
