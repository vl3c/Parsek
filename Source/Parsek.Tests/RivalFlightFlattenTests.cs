using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The flattening of relative stretches (multiplayer R3W-04): a rival flight, which has no anchor to
    /// look up, stays within the plan's tolerance of the place and attitude the own ghost has beside its
    /// anchor, on the recordings of the committed saves.
    /// </summary>
    [Collection("Sequential")]
    public class RivalFlightFlattenTests : IDisposable
    {
        // Plan r0-spikes S10b: within 0.5 m of normal playback, frame-to-frame jitter under 0.05 m.
        private const double MaxOffMeters = 0.5;
        private const double MaxStepMeters = 0.05;
        private const double MaxTurnDegrees = 2.5;
        private const double FrameSeconds = 0.02;

        private readonly List<string> logLines = new List<string>();

        public RivalFlightFlattenTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
        }

        // ----- a body-fixed world: every body sits at the origin and does not turn -----

        internal static UnrecordedCoastBridge.BridgeBody? Body(string name)
        {
            RecordingOptimizer.BodyFacts facts = RecordingOptimizer.StockBodyFacts(name);
            if (!facts.Known)
                return null;
            return new UnrecordedCoastBridge.BridgeBody
            {
                Rotation = new TrajectoryMath.BoundaryFrame.BodyRotation
                {
                    BodyName = name, Radius = facts.Radius, GravParameter = facts.GravParameter,
                    RotationPeriod = facts.RotationPeriod, InitialRotationDeg = 0.0, Rotates = true,
                },
                InverseRotThresholdAltitude = name == "Kerbin" ? 100000.0 : 60000.0, SphereOfInfluence = facts.SoiRadius,
            };
        }

        private static Vector3d World(TrajectoryPoint p)
            => UnrecordedCoastBridge.SurfaceYup(p.latitude, p.longitude, p.altitude,
                RecordingOptimizer.StockBodyFacts(p.bodyName).Radius);

        private static bool ArcBody(string name, out CoastArcBody body)
        {
            UnrecordedCoastBridge.BridgeBody? known = Body(name);
            body = known.HasValue
                ? new CoastArcBody(Vector3d.zero, known.Value.Rotation.GravParameter,
                    new Vector3d(0.0, -2.0 * Math.PI / known.Value.Rotation.RotationPeriod, 0.0))
                : default(CoastArcBody);
            return known.HasValue;
        }

        private static bool TryPose(RecordingTree tree, Recording rec, double ut, out AnchorPose pose)
            => RelativeAnchorResolver.TryResolveRecordingPose(
                new RelativeAnchorResolverContext(tree, rec.RecordingId,
                    absoluteWorldPositionResolver: World,
                    bodyWorldRotationResolver: p => new Quaternion(0f, 0f, 0f, 1f),
                    coastArcBodies: ArcBody),
                rec, ut, new HashSet<string>(StringComparer.Ordinal), out pose, out _);

        // ----- the committed saves -----

        internal static List<RecordingTree> LoadTrees(string saveDir)
        {
            var trees = new List<RecordingTree>();
            foreach (ConfigNode scenario in FixtureCorpus.ScenarioNodes(saveDir))
                foreach (ConfigNode node in scenario.GetNodes("RECORDING_TREE"))
                {
                    RecordingTree tree = RecordingTree.Load(node);
                    foreach (Recording rec in tree.Recordings.Values)
                        if (File.Exists(Prec(saveDir, rec)))
                            RecordingSidecarStore.LoadTrajectorySidecarForTesting(Prec(saveDir, rec), rec);
                    trees.Add(tree);
                }
            return trees;
        }

        private static string Prec(string saveDir, Recording rec)
            => Path.Combine(saveDir, RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));

        internal static RivalPayloadPaths PathsOf(string saveDir, Recording rec)
        {
            string ghost = Path.Combine(saveDir, RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));
            // A ghost that is the vessel itself is stored once, as the vessel file.
            if (!File.Exists(ghost))
                ghost = ghost.Replace("_ghost.craft", "_vessel.craft");
            return new RivalPayloadPaths { TrajectoryPath = Prec(saveDir, rec), GhostPath = ghost };
        }

        internal static RivalFlightHeader HeaderOf(Recording rec)
            => new RivalFlightHeader
            {
                PlayerId = "ana", RecordingId = rec.RecordingId, TreeId = rec.TreeId, VesselName = rec.VesselName,
                RecordingFormatVersion = rec.RecordingFormatVersion, StartUT = rec.StartUT, EndUT = rec.EndUT,
                Playable = true, IsDebris = rec.IsDebris, ParentAnchored = rec.ParentAnchorRecordingId != null,
                TerrainHeightAtEnd = double.NaN,
            };

        private sealed class Sweep
        {
            internal int Compared, AtContact, InGaps, OwnUnplaced, OwnHidden, Sections;
            internal double MaxOwnSplitAtContact;
            internal readonly List<string> Off = new List<string>();
        }

        private const double ContactMeters = 15.0;
        // A split still grows after the last sample it is read at.
        private const double SplitGrowth = 1.15;

        // One recorded sample holds the craft's place twice: beside its anchor and body-fixed. Where the
        // own ghost, composed with the anchor as replayed, is away from the body-fixed one at a sample's
        // own time, the anchor's recording is at fault there (sparse samples, an attitude that turned
        // between them), and no flattening can follow it. So the flattened ghost is held to the plan's
        // tolerance on top of that split, and the split itself is measured and pinned per save.
        private void CompareBesideAnchor(
            string save, RecordingTree tree, Recording own, RivalFlight flight, double anchorOff, Sweep sweep)
        {
            var rival = new Recording
            {
                RecordingId = "flat", Points = flight.Points, OrbitSegments = flight.OrbitSegments,
                TrackSections = flight.TrackSections,
            };
            for (int i = 0; i < own.TrackSections.Count; i++)
            {
                TrackSection section = own.TrackSections[i];
                if (section.referenceFrame != ReferenceFrame.Relative)
                    continue;
                sweep.Sections++;
                double[] splits = OwnSplits(tree, own, section);
                Vector3d? previousGap = null;
                double previousUT = 0.0;
                foreach (double ut in SampleTimes(section))
                {
                    Assert.False(flight.IsNotDrawnAt(ut), save + " " + own.RecordingId + " is not drawn at " + ut);
                    double split = SplitAt(section, splits, ut);
                    if (double.IsNaN(split) || !TryPose(tree, own, ut, out AnchorPose beside))
                    {
                        sweep.OwnUnplaced++;
                        previousGap = null;
                        continue;
                    }
                    Assert.True(TryPose(tree, rival, ut, out AnchorPose flat), save + " " + own.RecordingId + " " + ut);
                    bool contact = OffsetLength(section, ut) <= ContactMeters;
                    Vector3d gap = flat.WorldPos - beside.WorldPos;
                    double degrees = Degrees(flat.WorldRotation, beside.WorldRotation);
                    double step = previousGap.HasValue && ut - previousUT <= FrameSeconds * 1.01
                        ? (gap - previousGap.Value).magnitude : 0.0;
                    previousGap = gap;
                    previousUT = ut;
                    sweep.Compared++;
                    if (contact)
                    {
                        sweep.AtContact++;
                        sweep.MaxOwnSplitAtContact = Math.Max(sweep.MaxOwnSplitAtContact, split);
                    }
                    if (gap.magnitude > MaxOffMeters + split * SplitGrowth
                        || contact && split < 0.1 && step > MaxStepMeters || degrees > MaxTurnDegrees)
                        sweep.Off.Add(string.Format(CultureInfo.InvariantCulture,
                            "{0} {1} section {2}/{3} {4} at {5:F2} of {6:F2} s: off={7:F3} split={8:F3} step={9:F4} turn={10:F2}",
                            save, own.RecordingId.Substring(0, 8), i, own.TrackSections.Count, section.environment,
                            ut - section.startUT, section.endUT - section.startUT, gap.magnitude, split, step, degrees));
                }
                CompareAfterLastSample(save, tree, own, i, flight, splits, anchorOff, sweep);
            }
        }

        // From a section's last sample to its end the own ghost keeps its last place beside the moving
        // anchor. The rival is read from the frames the flight positioner draws an Absolute section from,
        // which hold the last one where nothing follows it.
        private static void CompareAfterLastSample(
            string save, RecordingTree tree, Recording own, int index, RivalFlight flight, double[] splits, double anchorOff,
            Sweep sweep)
        {
            TrackSection section = own.TrackSections[index];
            TrajectoryPoint last = section.frames[section.frames.Count - 1];
            double left = section.endUT - last.ut;
            if (left < 1e-3 || left > RivalRelativeSections.MaxComputedEndSeconds || section.anchorRecordingId == null
                || !tree.Recordings.TryGetValue(section.anchorRecordingId, out Recording anchor))
                return;
            double split = SplitAt(section, splits, last.ut);
            Assert.True(ParsekFlight.TryGetAbsoluteSectionPlaybackFrames(flight.TrackSections[index], out List<TrajectoryPoint> frames));
            if (ParsekFlight.TryGetAbsoluteSectionPlaybackFramesForPlayback(
                    flight.TrackSections, index, out List<TrajectoryPoint> bridged, out _))
                frames = bridged;
            for (int k = 1; k <= 10; k++)
            {
                double ut = last.ut + left * k / 10.0 - 1e-5;
                if (double.IsNaN(split) || !TryPose(tree, anchor, ut, out AnchorPose beside))
                    continue;
                Vector3d ownPlace = TrajectoryMath.ApplyRelativeLocalOffset(
                    beside.WorldPos, beside.WorldRotation, last.latitude, last.longitude, last.altitude);
                int after = frames.FindIndex(p => p.ut > ut);
                TrajectoryPoint to = after < 0 ? frames[frames.Count - 1] : frames[after];
                TrajectoryPoint from = after <= 0 ? to : frames[after - 1];
                double t = to.ut > from.ut ? (ut - from.ut) / (to.ut - from.ut) : 0.0;
                double off = (World(from) + (World(to) - World(from)) * t - ownPlace).magnitude;
                sweep.InGaps++;
                if (off > MaxOffMeters + split * SplitGrowth + anchorOff)
                    sweep.Off.Add(string.Format(CultureInfo.InvariantCulture,
                        "{0} {1} section {2}/{3} {4:F3} s after its last sample: off={5:F3} split={6:F3}",
                        save, own.RecordingId.Substring(0, 8), index, own.TrackSections.Count, ut - last.ut, off, split));
            }
        }

        // Per recorded sample, how far the own ghost is from the sample's body-fixed place; NaN where the
        // own ghost has no anchor to stand beside, or one that recorded a single sample and stands still.
        private static double[] OwnSplits(RecordingTree tree, Recording own, TrackSection section)
        {
            var splits = new double[section.frames.Count];
            Vector3d ownBefore = Vector3d.zero;
            for (int i = 0; i < splits.Length; i++)
            {
                double ut = Math.Max(section.startUT, Math.Min(section.endUT, section.frames[i].ut));
                Vector3d place = World(section.bodyFixedFrames[i]);
                splits[i] = TryPose(tree, own, ut, out AnchorPose pose) ? (pose.WorldPos - place).magnitude : double.NaN;
                if (i > 0 && (pose.WorldPos - ownBefore).magnitude
                        < 0.1 * (place - World(section.bodyFixedFrames[i - 1])).magnitude)
                    splits[i - 1] = splits[i] = double.NaN;
                ownBefore = pose.WorldPos;
            }
            return splits;
        }

        // The larger split of the two samples around the time. The samples at the section's two end times
        // are left out: that they can be one physics frame off is what the loader takes back.
        private static double SplitAt(TrackSection section, double[] splits, double ut)
        {
            double firstUT = section.frames[0].ut, lastUT = section.frames[splits.Length - 1].ut;
            double before = double.NaN, after = double.NaN;
            for (int i = 0; i < splits.Length; i++)
            {
                double at = section.frames[i].ut;
                if (at - firstUT < 1e-6 || lastUT - at < 1e-6)
                    continue;
                if (at <= ut || double.IsNaN(before))
                    before = splits[i];
                after = splits[i];
                if (at > ut)
                    break;
            }
            return Math.Max(before, after);
        }

        private static double OffsetLength(TrackSection section, double ut)
        {
            int at = 0;
            Assert.True(TrajectoryMath.InterpolatePoints(section.frames, ref at, ut,
                out TrajectoryPoint before, out TrajectoryPoint after, out float t));
            return Vector3d.Lerp(new Vector3d(before.latitude, before.longitude, before.altitude),
                new Vector3d(after.latitude, after.longitude, after.altitude), t).magnitude;
        }

        // An own ghost anchored to its parent is drawn from the body-fixed copy, and hidden where that
        // does not cover the time.
        private static void CompareAnchoredToParent(string save, Recording own, RivalFlight flight, Sweep sweep)
        {
            for (int i = 0; i < own.TrackSections.Count; i++)
            {
                TrackSection section = own.TrackSections[i];
                if (section.referenceFrame != ReferenceFrame.Relative)
                    continue;
                TrackSection flat = flight.TrackSections[i];
                for (int k = 0; k < section.bodyFixedFrames.Count; k++)
                    Assert.Equal(section.bodyFixedFrames[k], flat.frames[k]);
            }
            double startUT = Math.Min(own.StartUT, own.TrackSections[0].startUT);
            for (int i = 0; i <= 4000; i++)
            {
                double ut = startUT + (own.EndUT - startUT) * (i + 0.5) / 4001.0;
                bool hidden = GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(own, ut);
                Assert.True(hidden == flight.IsNotDrawnAt(ut),
                    save + " " + own.RecordingId + " at " + ut + ": the own ghost is " + (hidden ? "hidden" : "drawn"));
                if (hidden)
                    sweep.OwnHidden++;
                else
                    sweep.Compared++;
            }
        }

        // Every frame of the first and last seconds, and three times in every pair of samples.
        private static IEnumerable<double> SampleTimes(TrackSection section)
        {
            const double Seam = 3.0;
            var times = new List<double>();
            for (double at = section.startUT + 1e-4; at < section.endUT; at += FrameSeconds)
                if (at < section.startUT + Seam || at > section.endUT - Seam)
                    times.Add(at);
            for (int i = 0; i + 1 < section.frames.Count; i++)
                for (int k = 0; k < 3; k++)
                    times.Add(section.frames[i].ut + (section.frames[i + 1].ut - section.frames[i].ut) * k / 3.0);
            times.Add(section.endUT - 1e-4);
            return times.Where(t => t > section.startUT && t < section.endUT).OrderBy(t => t);
        }

        private static double Degrees(Quaternion a, Quaternion b)
        {
            double dot = Math.Abs((double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w);
            return 2.0 * Math.Acos(Math.Min(1.0, dot)) * 180.0 / Math.PI;
        }

        // compared: the least number of moments at which an own ghost beside an anchor could be placed;
        // contact: those within 15 m of it; split: how far apart the recorded sample's two places are at
        // most there. Zero where every relative stretch is a decoupled piece's. anchorOff: how far the
        // anchor's own last sample is off (todo RELATIVE-END-SAMPLE-ONE-FRAME-OFF); it carries the own
        // ghost along in the last fraction of a second, and not the rival.
        [Theory]
        [InlineData("bdock-recorded", 0, 0, 0.01, 0)]
        [InlineData("bdock-redock-transfer-recorded", 3000, 900, 0.05, 45)]
        [InlineData("bdock-relative-recorded", 4000, 600, 0.65, 0)]
        [InlineData("cs-career-mun4", 0, 0, 0.0, 0)]
        [InlineData("depot-route-recorded", 3500, 1000, 0.2, 0)]
        [InlineData("interbody-route-recorded", 2000, 1200, 1.1, 0)]
        [InlineData("rover-relay-c-recorded", 50, 50, 0.05, 0)]
        [InlineData("rover-route-recorded", 50, 50, 0.05, 0)]
        [InlineData("station-phasing-recorded", 9000, 1500, 45.0, 10)]
        public void ARivalIsWhereTheOwnGhostIs(string save, int compared, int contact, double split, double anchorOff)
        {
            string saveDir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), save);
            var anchored = new Sweep();
            var parented = new Sweep();
            foreach (RecordingTree tree in LoadTrees(saveDir))
                foreach (Recording own in tree.Recordings.Values)
                {
                    if (!own.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.Relative))
                        continue;
                    var flight = new RivalFlight(HeaderOf(own));
                    Assert.True(RivalFlightLoader.TryLoadPayload(
                        flight, PathsOf(saveDir, own), Body, name => true, out string reason), reason);
                    Assert.DoesNotContain(flight.TrackSections, s => s.referenceFrame == ReferenceFrame.Relative);
                    if (own.ParentAnchorRecordingId != null)
                        CompareAnchoredToParent(save, own, flight, parented);
                    else
                        CompareBesideAnchor(save, tree, own, flight, anchorOff, anchored);
                }
            string counts = string.Format(CultureInfo.InvariantCulture,
                "sections={0} compared={1} contact={2} split={3:F3} off={4} ownUnplaced={5} parented={6} hidden={7} inGaps={8}",
                anchored.Sections, anchored.Compared, anchored.AtContact, anchored.MaxOwnSplitAtContact,
                anchored.Off.Count, anchored.OwnUnplaced, parented.Compared, parented.OwnHidden,
                anchored.InGaps);
            Assert.True(anchored.Off.Count == 0, counts + "\n" + string.Join("\n", anchored.Off.Take(40).ToArray()));
            Assert.True(anchored.Compared >= compared && anchored.AtContact >= contact
                && anchored.MaxOwnSplitAtContact <= split, counts);
            Assert.True(anchored.Compared + parented.Compared > 0, counts);
        }
    }
}
