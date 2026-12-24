using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using F = Parsek.Tests.DockBranchStationConstraintTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The two looped station dock defects the LSD-1 / LSD-2 flights showed (todo
    /// LOOPED-DOCK-LIVE-STATION, flight follow-ups), over the real harness fixtures:
    /// LSD-1's tree met one station under two identities (the station it docked to and the
    /// station piece the undock left, joined by a link row) and read it as two rendezvous;
    /// LSD-2's first launch moved after a rebuild, which a station re-phased by the jumped
    /// time explains and a period re-read does not (the launch commitment keeps a launch a
    /// re-read still admits).
    /// </summary>
    [Collection("Sequential")]
    public class LoopedDockFlightFixTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        private const string Lsd2Tree = "8c677bba0ec04e558c6ebec4ad8c3c9f";
        internal const string Lsd1Tree = "55111233ca554938af70def7a82db7a5";
        internal const uint StationPid = 3620499050u;
        private const string StationGuid = "97813bb6fd9b462288d98258fcff0bbd";
        internal const uint PiecePid = 3221171894u;
        private const string PieceGuid = "85ee72ccb9e04e6cb39113fd6f1b5bac";

        public LoopedDockFlightFixTests(ITestOutputHelper output)
        {
            this.output = output;
            // Two cells clear the identity link rule; the store's rule is the production one.
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            // These cells are about the launch windows and the laps the phasing knob adds, which a
            // launch from the ground that turns onto the station's pass has no use for.
            StationLadder.GroundLaunchesTurnForTesting = false;
            StationLaunchCommitment.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            StationLadder.GroundLaunchesTurnForTesting = null;
            StationLaunchCommitment.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        internal sealed class SaveStations : IBodyInfo, IStationGeometrySource, IBodyOrbitLimitsSource
        {
            public readonly Dictionary<uint, StationLiveOrbit> Live = new Dictionary<uint, StationLiveOrbit>();
            public readonly List<TestLiveVessel> Vessels = new List<TestLiveVessel>();
            private readonly LiveStationIdentityCache identities = new LiveStationIdentityCache("Test", "test");

            public double RotationPeriod(string b) => b == "Kerbin" ? 21549.425 : double.NaN;
            public double OrbitPeriod(string b) => b == "Kerbin" ? 9203544.6 : double.NaN;
            public string ReferenceBodyName(string b) => b == "Kerbin" ? "Sun" : null;
            public double SoiRadius(string b) => b == "Kerbin" ? 84159286.0 : double.NaN;
            public double OrbitalVelocity(string b) => b == "Kerbin" ? 9284.5 : double.NaN;
            public double GravParameter(string b) => b == "Kerbin" ? StationMeetingPointTests.KerbinMu : double.NaN;
            public double Radius(string b) => StationMeetingPointTests.KerbinRadius;
            public BodyRotation? BodyRotationOf(string bodyName) => StationMeetingPointTests.Bodies(bodyName);

            public bool TryGetOrbitLimits(string bodyName, out BodyOrbitLimits limits)
            {
                limits = bodyName == "Kerbin" ? StationLadderDirectCoastTests.Kerbin() : default(BodyOrbitLimits);
                return bodyName == "Kerbin";
            }

            private bool TryFind(uint pid, string guid, out StationLiveOrbit found)
            {
                found = default(StationLiveOrbit);
                LiveStationIdentity station = identities.For(pid, guid);
                LiveStationMatch m = TestLiveVesselSet.Resolve(station, Vessels, out int index, out _);
                if (m == LiveStationMatch.None || !Live.TryGetValue(Vessels[index].Pid, out found))
                    return false;
                found.Match = m;
                return true;
            }

            public bool TryGetVesselOrbit(uint pid, string g, out double p, out string body)
            {
                p = double.NaN;
                body = null;
                if (!TryFind(pid, g, out StationLiveOrbit o) || o.OnSurface)
                    return false;
                double a = o.Elements.semiMajorAxis;
                double pe = a * (1.0 - o.Elements.eccentricity) - StationMeetingPointTests.KerbinRadius;
                if (!MissionPeriodicity.IsPhaseAnchorEligible(pe, true, 70000.0))
                    return false;
                p = 2.0 * Math.PI * Math.Sqrt(a * a * a / StationMeetingPointTests.KerbinMu);
                body = o.Elements.bodyName;
                return true;
            }

            public StationLiveOrbit ReadStationOrbit(uint vesselPid, string recordedGuid)
                => TryFind(vesselPid, recordedGuid, out StationLiveOrbit o) ? o : default(StationLiveOrbit);
        }

        internal sealed class LoadedFixture
        {
            public RecordingTree Tree;
            public List<Recording> Committed;
            public SaveStations Source;
            public double SaveUT;
        }

        private static double Num(ConfigNode node, string key)
            => double.Parse(node.GetValue(key), CultureInfo.InvariantCulture);

        internal static LoadedFixture Load(string leaf, string treeId)
        {
            string dir = F.FixtureDir(leaf);
            if (dir == null)
                return null;
            ConfigNode root = ConfigNode.Load(Path.Combine(dir, "persistent.sfs"));
            var model = Parsek.Tests.Analyzer.SaveDirectoryLoader.Load(dir, _ => null);
            RecordingTree tree = model.Trees.FirstOrDefault(t => t != null && t.Id == treeId);
            Assert.NotNull(tree);
            ConfigNode treeNode = F.FindTreeNode(root, treeId);
            foreach (ConfigNode bpNode in treeNode.GetNodes("BRANCH_POINT"))
                tree.BranchPoints.Add(RecordingTree.LoadBranchPointFrom(bpNode));
            ConfigNode names = F.FindNodeWithChild(root, VesselNameStore.NodeName);
            if (names != null)
                VesselNameStore.Load(names);
            var src = new SaveStations();
            CollectVessels(root, src);
            ConfigNode game = F.FindNodeWithChild(root, "FLIGHTSTATE");
            double ut = double.NaN;
            ConfigNode fs = game?.GetNode("FLIGHTSTATE");
            if (fs != null)
                ut = Num(fs, "UT");
            return new LoadedFixture
            {
                Tree = tree,
                Committed = new List<Recording>(model.Recordings),
                Source = src,
                SaveUT = ut,
            };
        }

        internal static void CollectVessels(ConfigNode node, SaveStations src)
        {
            if (node == null)
                return;
            if (node.name == "VESSEL" && node.GetNode("ORBIT") != null && node.GetValue("persistentId") != null)
            {
                uint pid = uint.Parse(node.GetValue("persistentId"), CultureInfo.InvariantCulture);
                string guid = node.GetValue("pid");
                string sit = node.GetValue("sit") ?? "";
                ConfigNode orbit = node.GetNode("ORBIT");
                src.Vessels.Add(TestLiveVessel.Of(pid, guid));
                src.Live[pid] = new StationLiveOrbit
                {
                    Found = true,
                    Packed = true,
                    LaunchGuid = VesselLaunchIdentity.NormalizeGuid(guid),
                    VesselName = node.GetValue("name"),
                    OnSurface = sit == "LANDED" || sit == "SPLASHED" || sit == "PRELAUNCH",
                    Elements = new OrbitSegment
                    {
                        bodyName = "Kerbin",
                        semiMajorAxis = Num(orbit, "SMA"),
                        eccentricity = Num(orbit, "ECC"),
                        inclination = Num(orbit, "INC"),
                        longitudeOfAscendingNode = Num(orbit, "LAN"),
                        argumentOfPeriapsis = Num(orbit, "LPE"),
                        meanAnomalyAtEpoch = Num(orbit, "MNA"),
                        epoch = Num(orbit, "EPH"),
                    },
                    BodyGravParameter = StationMeetingPointTests.KerbinMu,
                    BodyRadius = StationMeetingPointTests.KerbinRadius,
                    BodyHasAtmosphere = true,
                    BodyAtmosphereDepth = 70000.0,
                };
                return;
            }
            foreach (ConfigNode child in node.nodes)
                CollectVessels(child, src);
        }

        private static MissionRelaunchSchedule BuildSchedule(LoadedFixture f, Mission mission)
        {
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            foreach (var kv in set.UnitsByOwner)
                if (kv.Value.RelaunchSchedule != null)
                    return kv.Value.RelaunchSchedule;
            return null;
        }

        internal static void SetStation(LoadedFixture f, uint pid, double period, double phaseShiftSeconds, StationLiveOrbit baseOrbit)
        {
            StationLiveOrbit o = baseOrbit;
            double mu = StationMeetingPointTests.KerbinMu;
            double n = period / (2.0 * Math.PI);
            o.Elements.semiMajorAxis = Math.Pow(mu * n * n, 1.0 / 3.0);
            o.Elements.meanAnomalyAtEpoch = baseOrbit.Elements.meanAnomalyAtEpoch + 2.0 * Math.PI * phaseShiftSeconds / period;
            f.Source.Live[pid] = o;
        }

        private static string RepoRoot()
            => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));

        private Mission LoopMission(LoadedFixture f, string treeId)
            => new Mission("fx", treeId, "BDock Loop")
            {
                LoopPlayback = true,
                LoopTimeUnit = LoopTimeUnit.Auto,
                LoopAnchorUT = f.SaveUT,
            };

        private GhostPlaybackLogic.LoopUnit SingleUnit(GhostPlaybackLogic.LoopUnitSet set)
        {
            if (set.Count != 1)
                foreach (string l in logLines)
                    output.WriteLine(l);
            Assert.Equal(1, set.Count);
            foreach (var kv in set.UnitsByOwner)
                return kv.Value;
            return default(GhostPlaybackLogic.LoopUnit);
        }

        // ---- Bug B (LSD-1): one station under two identities --------------------------------

        [Fact]
        public void Lsd1_StationPieceLinkedToTheDockedStation_LocksWithALiveApproach()
        {
            LoadedFixture f = Load("bdock-relative-recorded", Lsd1Tree);
            Assert.True(f != null, "the committed bdock-relative-recorded fixture is missing");

            GhostPlaybackLogic.LoopUnit unit = SingleUnit(MissionLoopUnitBuilder.Build(
                new List<Mission> { LoopMission(f, Lsd1Tree) }, new[] { f.Tree }, f.Committed, 30.0, f.Source));

            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("vessel anchor merge: pid=" + PiecePid + " and pid=" + StationPid)
                && l.Contains("keeping the earlier pid=" + StationPid));
            string extract = logLines.Single(l => l.Contains("ExtractConstraints: tree=" + Lsd1Tree));
            Assert.Contains("support=Supported constraints=2 ", extract);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(extract, @"VesselOrbital\(").Cast<object>());
            Assert.Contains("VesselOrbital(" + StationPid + "@Kerbin)", extract);
            Assert.Contains(logLines, l => l.Contains("StationMeeting: mission='BDock Loop' tree=" + Lsd1Tree)
                && l.Contains(" lock=Locked "));
            // The speed check over the real station: the meeting is the Relative approach's start,
            // the station's velocity its own reconstructed samples there; the undock-returned
            // piece took the undock push after the recorded dock, measured 1.255 m/s, under the
            // 2 m/s limit (it read Moved under 0.4 m/s).
            double speed = F.ParseSpeedDelta(logLines.First(l => l.Contains("StationMeeting: mission='BDock Loop' tree=" + Lsd1Tree)
                && l.Contains(" lock=Locked ")), out StationVelocitySource from);
            F.AssertSpeedReading(output, "LSD-1 relative source", speed, from, StationVelocitySource.SectionSamples, 1.0, 1.5);

            Assert.NotNull(unit.RelaunchSchedule);
            Assert.True(unit.RelaunchSchedule.IsStationLocked);
            LoopStationApproachPlan plan = unit.StationApproach;
            Assert.NotNull(plan);
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.Equal(StationPid, plan.StationPid);
            Assert.Equal(StationGuid, plan.StationGuid);
            Assert.Equal("be48cb1e00854ae99cb77045cd996d56", plan.CarrierRecordingId);
            Assert.Equal(8851.55, plan.DockUT, 2);
            Assert.Contains(logLines, l => l.Contains("[StationApproach]")
                && l.Contains("tree=" + Lsd1Tree + " station approach plan: mode=LiveApproach station=" + StationPid)
                && l.Contains(" dock=8851.55 "));
            // Hidden beside the live station: the docked pair and the station's own piece, which came out
            // of the undock as another vessel. The ship itself (7f40e4ac) flies on.
            Assert.Equal(new[] { "9e845284", "de0a6f3a" }, HiddenIds(f, plan));
        }

        private static string[] HiddenIds(LoadedFixture f, LoopStationApproachPlan plan)
            => plan.HiddenAfterDockMembers.Select(i => f.Committed[i].RecordingId.Substring(0, 8)).OrderBy(id => id).ToArray();

        // catches: the plan anchored on the LAST station-relative section (fable review R1): the
        // carrier's approach to the station is four Relative pieces (14 [8486.43, 8638.75],
        // 15 [.., 8646.95], 16 [.., 8648.61], 17 [.., 8851.55], split at a braking burn and its
        // seams), and the old plan met at 8648.61 with the station 97 m away, so the whole lock
        // correction ran in the lead's Absolute points and the 2250 m -> 97 m closing was never
        // on the live station. The meeting is piece 14's start, and the hand-over / final read
        // the anchor-local frames and the body-fixed shadow across all four pieces, including
        // the 0.12 s at piece 16's end its own frames do not cover.
        [Fact]
        public void Lsd1_ApproachRun_MeetsAtTheFirstPieceAndReadsAcrossThePieces()
        {
            LoadedFixture f = Load("bdock-relative-recorded", Lsd1Tree);
            Assert.True(f != null, "the committed bdock-relative-recorded fixture is missing");
            GhostPlaybackLogic.LoopUnit unit = SingleUnit(MissionLoopUnitBuilder.Build(
                new List<Mission> { LoopMission(f, Lsd1Tree) }, new[] { f.Tree }, f.Committed, 30.0, f.Source));
            LoopStationApproachPlan plan = unit.StationApproach;
            Assert.NotNull(plan);
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.Equal(14, plan.SectionIndex);
            Assert.Equal(17, plan.LastSectionIndex);
            Assert.Equal(8486.43, plan.MeetingUT, 2);
            Assert.Equal(8851.55, plan.SectionEndUT, 2);
            Assert.InRange(plan.HandOverEndUT, plan.MeetingUT + 20.0, 8638.75);
            Assert.Contains(logLines, l => l.Contains("[StationApproach]")
                && l.Contains("tree=" + Lsd1Tree + " station approach plan: mode=LiveApproach")
                && l.Contains(" meeting=8486.43 ") && l.Contains("section=14..17"));

            Recording carrier = f.Committed.First(r => r.RecordingId == plan.CarrierRecordingId);
            List<TrackSection> s = carrier.TrackSections;
            Assert.Equal(8638.75, s[15].startUT, 2);
            Assert.Equal(8646.95, s[16].startUT, 2);
            Assert.Equal(8648.61, s[17].startUT, 2);

            // The draw route: every piece of the run, live, and the dock itself in the final.
            var frame = new LoopStationApproachFrame
            {
                Stretch = StationApproachStretch.HandOver, SectionIndex = plan.SectionIndex,
                LastSectionIndex = plan.LastSectionIndex, DockUT = plan.DockUT, Weight = 0.5,
            };
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 8500.0, false, out var t));
            Assert.Equal(14, t.SectionIndex);
            frame.Stretch = StationApproachStretch.Final;
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 8640.0, false, out t));
            Assert.Equal(15, t.SectionIndex);
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 8648.55, false, out t));
            Assert.Equal(16, t.SectionIndex);
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, 8700.0, false, out t));
            Assert.Equal(17, t.SectionIndex);
            Assert.True(GhostPlaybackEngine.TryResolveStationApproachTarget(carrier, frame, plan.DockUT, false, out t));
            Assert.Equal(17, t.SectionIndex);

            // The shadow at piece 16's uncovered end is piece 17's first sample.
            Assert.True(LoopStationAnchor.TryResolveRunBodyFixedSample(s, 14, 17, 8648.55, out int shadowIdx, out _));
            Assert.Equal(17, shadowIdx);

            // The anchor-local offset closes from about 2250 m to about 3 m with no step at the
            // seams: the run's fastest recorded closing is well under 50 m/s (0.5 m per 0.01 s).
            Assert.True(LoopStationAnchor.TryInterpolateRunOffset(s, 14, 17, plan.MeetingUT, out Vector3d atMeeting, out _));
            Assert.InRange(atMeeting.magnitude, 2000.0, 2500.0);
            Assert.True(LoopStationAnchor.TryInterpolateRunOffset(s, 14, 17, plan.DockUT, out Vector3d atDock, out _));
            Assert.True(atDock.magnitude < 10.0, "offset at the dock " + atDock.magnitude.ToString("R"));
            double maxStep = 0.0;
            Vector3d prev = atMeeting;
            for (double ut = plan.MeetingUT + 0.01; ut <= plan.DockUT; ut += 0.01)
            {
                Assert.True(LoopStationAnchor.TryInterpolateRunOffset(s, 14, 17, ut, out Vector3d o, out _));
                maxStep = Math.Max(maxStep, (o - prev).magnitude);
                prev = o;
            }
            Assert.True(maxStep < 0.5, "offset step " + maxStep.ToString("R"));
        }

        [Fact]
        public void Lsd1_WithoutTheLinkRow_TheTwoIdentitiesStayTwoAnchors()
        {
            // The same tree with the undock link row gone: nothing says the station piece is
            // the station, so the two-different-vessels rule (multi-rendezvous) still holds. The
            // docked station itself is not live (only the piece is), so the loop flies to the recorded one.
            LoadedFixture f = Load("bdock-relative-recorded", Lsd1Tree);
            Assert.True(f != null, "the committed bdock-relative-recorded fixture is missing");
            VesselNameStore.ResetForTesting();
            VesselLaunchIdentity.GuidLinkRule = null;

            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { LoopMission(f, Lsd1Tree) }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

            Assert.Contains(logLines, l => l.Contains("ExtractConstraints: tree=" + Lsd1Tree)
                && l.Contains("support=UnsupportedRendezvous")
                && l.Contains("multiple distinct vessel anchors (multi-rendezvous)"));
            Assert.DoesNotContain(logLines, l => l.Contains("vessel anchor merge:"));
            Assert.Contains(StationPid, Assert.Single(set.UnitsByOwner.Values).StationsAsRecorded);
        }

        [Fact]
        public void Lsd2_TheTimingOnlyTreeStillLocks()
        {
            LoadedFixture f = Load("bdock-recorded", Lsd2Tree);
            Assert.True(f != null, "the committed bdock-recorded fixture is missing");

            GhostPlaybackLogic.LoopUnit unit = SingleUnit(MissionLoopUnitBuilder.Build(
                new List<Mission> { LoopMission(f, Lsd2Tree) }, new[] { f.Tree }, f.Committed, 30.0, f.Source));

            Assert.True(unit.RelaunchSchedule.IsStationLocked);
            Assert.Equal(StationApproachMode.TimingOnly, unit.StationApproach.Mode);
            Assert.Equal(StationPid, unit.StationApproach.StationPid);
            Assert.Equal("5157d6555bd3499592c46d8508dbedf4", unit.StationApproach.CarrierRecordingId);
            Assert.Equal(8949.27, unit.StationApproach.DockUT, 2);
            // The ship's own piece after the undock (4af6cfd7) is drawn.
            Assert.Equal(new[] { "37d0dc07", "f049901e" }, HiddenIds(f, unit.StationApproach));
        }

        [Fact]
        public void IsSameAnchorIdentity_PidOrLinkJoinsAndUnlinkedVesselsStayApart()
        {
            VesselLaunchIdentity.GuidLinkRule = (live, recorded) => live == PieceGuid && recorded == StationGuid;

            Assert.True(MissionPeriodicity.IsSameAnchorIdentity(StationPid, StationGuid, StationPid, StationGuid));
            Assert.True(MissionPeriodicity.IsSameAnchorIdentity(StationPid, null, StationPid, StationGuid));
            Assert.True(MissionPeriodicity.IsSameAnchorIdentity(StationPid, StationGuid, PiecePid, PieceGuid));
            Assert.True(MissionPeriodicity.IsSameAnchorIdentity(PiecePid, PieceGuid, StationPid, StationGuid));
            // Same craft-baked pid, two launches: different.
            Assert.False(MissionPeriodicity.IsSameAnchorIdentity(
                StationPid, StationGuid, StationPid, "0123456789abcdef0123456789abcdef"));
            // Two vessels, no link: different (and an unknown guid never links).
            Assert.False(MissionPeriodicity.IsSameAnchorIdentity(
                StationPid, StationGuid, 42u, "0123456789abcdef0123456789abcdef"));
            Assert.False(MissionPeriodicity.IsSameAnchorIdentity(StationPid, StationGuid, PiecePid, null));
            VesselLaunchIdentity.GuidLinkRule = null;
            Assert.False(MissionPeriodicity.IsSameAnchorIdentity(StationPid, StationGuid, PiecePid, PieceGuid));
        }

        [Fact]
        public void StationPhaseLock_ForeignDockOnTheLinkedStation_IsTheSameStation()
        {
            // The foreign-dock check behind MultipleStations reads the extraction's merge rule:
            // a candidate on the station piece and a dock on the station it left are one
            // station through the link row; an unlinked vessel stays another station.
            VesselLaunchIdentity.GuidLinkRule = (live, recorded) => live == PieceGuid && recorded == StationGuid;
            var dock = new StationMeetingCandidate { StationPid = StationPid, StationGuid = StationGuid };
            Assert.True(StationPhaseLock.IsSameStation(StationPid, StationGuid, dock));
            Assert.True(StationPhaseLock.IsSameStation(PiecePid, PieceGuid, dock));
            Assert.False(StationPhaseLock.IsSameStation(42u, "0123456789abcdef0123456789abcdef", dock));
            VesselLaunchIdentity.GuidLinkRule = null;
            Assert.False(StationPhaseLock.IsSameStation(PiecePid, PieceGuid, dock));
        }

        private static SaveStations LivePiece()
        {
            var src = new SaveStations();
            src.Vessels.Add(TestLiveVessel.Of(PiecePid, PieceGuid));
            src.Live[PiecePid] = new StationLiveOrbit
            {
                Found = true,
                Packed = true,
                LaunchGuid = PieceGuid,
                Elements = new OrbitSegment
                {
                    bodyName = "Kerbin",
                    semiMajorAxis = 709675.64,
                    eccentricity = 0.001,
                    epoch = 8855.0,
                },
            };
            return src;
        }

        private static Dictionary<string, MissionPeriodicity.VesselAnchorInfo> TwoAnchors(bool pieceFirst, string pieceGuid)
        {
            var piece = new MissionPeriodicity.VesselAnchorInfo
            {
                SectionPid = PiecePid, SectionGuid = pieceGuid, EarliestUT = 8854.73,
            };
            var station = new MissionPeriodicity.VesselAnchorInfo
            {
                SectionPid = StationPid, SectionGuid = StationGuid, EarliestUT = 8486.43,
            };
            var anchors = new Dictionary<string, MissionPeriodicity.VesselAnchorInfo>();
            if (pieceFirst)
            {
                anchors["pid:" + PiecePid] = piece;
                anchors["pid:" + StationPid] = station;
            }
            else
            {
                anchors["pid:" + StationPid] = station;
                anchors["pid:" + PiecePid] = piece;
            }
            return anchors;
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Classify_LinkedAnchors_MergeOnTheEarliestRendezvousIdentity(bool pieceFirst)
        {
            // Whichever entry is read first, the constraint names the vessel the mission met
            // first (the docked station, UT 8486.43), and the live lookup follows the link to
            // the piece that is in the save.
            Assert.True(VesselNameStore.AddLink(PieceGuid, StationGuid, VesselIdentityLinkKind.UndockReturn, "test"));

            var result = MissionPeriodicity.ClassifyVesselOrbitalConstraint(
                TwoAnchors(pieceFirst, PieceGuid), "Kerbin", 390.0, 1575386027u,
                "7b0f6fc6aaaa4bbbbccccddddeeeefff", LivePiece(), new List<Recording>(),
                new List<PhaseConstraint>(), out PhaseConstraint constraint, out string reject, out _);

            Assert.True(result == MissionPeriodicity.VesselOrbitalClassification.Emitted, "rejected: " + reject);
            Assert.Equal(StationPid, constraint.AnchorVesselPid);
            Assert.Equal(8486.43 - 390.0, constraint.PhaseOffsetSeconds, 6);
            Assert.Contains(logLines, l => l.Contains("vessel anchor merge:")
                && l.Contains("keeping the earlier pid=" + StationPid));
        }

        [Fact]
        public void Classify_UnlinkedAnchors_StayAMultiRendezvous()
        {
            Assert.True(VesselNameStore.AddLink(PieceGuid, StationGuid, VesselIdentityLinkKind.UndockReturn, "test"));

            var result = MissionPeriodicity.ClassifyVesselOrbitalConstraint(
                TwoAnchors(true, "0123456789abcdef0123456789abcdef"), "Kerbin", 390.0, 1575386027u,
                null, LivePiece(), new List<Recording>(),
                new List<PhaseConstraint>(), out _, out string reject, out _);

            Assert.Equal(MissionPeriodicity.VesselOrbitalClassification.Rejected, result);
            Assert.Equal("multiple distinct vessel anchors (multi-rendezvous)", reject);
        }

        // ---- Bug A (LSD-2): a rebuild moved the first launch --------------------------------

        // The phase shift that reproduces the flight's first build from the fixture orbit at the
        // flight's live period reading: launch#0 k=3 d=9 at UT 65039.35.
        private const double FlightPhaseSeconds = 0.0;

        private MissionRelaunchSchedule BuildLsd2(LoadedFixture f, Mission mission, double period, double phase,
            StationLiveOrbit baseOrbit)
        {
            SetStation(f, StationPid, period, phase, baseOrbit);
            MissionRelaunchSchedule s = BuildSchedule(f, mission);
            Assert.NotNull(s);
            Assert.True(s.IsStationLocked);
            return s;
        }

        [Fact]
        public void Lsd2_FlightPeriodReRead_KeepsTheCommittedLaunch()
        {
            LoadedFixture f = Load("bdock-recorded", Lsd2Tree);
            Assert.True(f != null, "the committed bdock-recorded fixture is missing");
            StationLiveOrbit baseOrbit = f.Source.Live[StationPid];
            Mission mission = LoopMission(f, Lsd2Tree);

            MissionRelaunchSchedule first = BuildLsd2(f, mission, 1997.26, FlightPhaseSeconds, baseOrbit);
            Assert.Equal(65039.35, first.FirstLaunchUT, 2);
            Assert.Equal(9L, first.ResolvedStationLaunches[0].ShiftRevs);
            Assert.Equal(0, first.CommittedLaunchesKept);

            logLines.Clear();
            MissionRelaunchSchedule reRead = BuildLsd2(f, mission, 1997.24, FlightPhaseSeconds, baseOrbit);
            Assert.Equal(65039.35, reRead.FirstLaunchUT, 2);
            Assert.Equal(9L, reRead.ResolvedStationLaunches[0].ShiftRevs);
            Assert.True(reRead.CommittedLaunchesKept >= 1);
            Assert.True(reRead.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.True(Math.Abs(leftover) < 16.66, "the kept launch is within the station tolerance");
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("station lock window: launch#0 k=3 d=9")
                && l.Contains("kept (committed by the previous build)"));
        }

        [Fact]
        public void Lsd2_StationRePhasedByTheJump_ReleasesTheLaunch()
        {
            // What the flight's second build saw: the station 148.39 s behind (bias=-148.39s
            // after the forward jump) at period 1997.24. The committed launch is out of the
            // station tolerance, so it is released and the next window is k=4 d=2 at 86588.77,
            // the flight's numbers. A period re-read alone keeps it (the cell above).
            LoadedFixture f = Load("bdock-recorded", Lsd2Tree);
            Assert.True(f != null, "the committed bdock-recorded fixture is missing");
            StationLiveOrbit baseOrbit = f.Source.Live[StationPid];
            Mission mission = LoopMission(f, Lsd2Tree);

            BuildLsd2(f, mission, 1997.26, FlightPhaseSeconds, baseOrbit);
            logLines.Clear();
            MissionRelaunchSchedule moved = BuildLsd2(f, mission, 1997.24, FlightPhaseSeconds - 148.39, baseOrbit);
            Assert.Equal(86588.77, moved.FirstLaunchUT, 2);
            Assert.Equal(2L, moved.ResolvedStationLaunches[0].ShiftRevs);
            Assert.Equal(0, moved.CommittedLaunchesKept);
            Assert.Contains(logLines, l => l.Contains("station lock commitment released: launch#0 launchUT=65039.35 d=9")
                && l.Contains("out of tolerance under the new reading"));
        }

        [Fact]
        public void ReReadThatAdmitsAnEarlierWindow_KeepsTheCommittedLaunch()
        {
            // At this station phase the 1997.26 reading commits launch#0 at 86588.77 (d=10); the
            // 1997.24 re-read alone would now pick 21940.50 (d=1), a launch 18 hours EARLIER
            // than the one already scheduled. The commitment keeps 86588.77 while it is still
            // within tolerance.
            const double phase = 485.0;
            LoadedFixture f = Load("bdock-recorded", Lsd2Tree);
            Assert.True(f != null, "the committed bdock-recorded fixture is missing");
            StationLiveOrbit baseOrbit = f.Source.Live[StationPid];
            Mission mission = LoopMission(f, Lsd2Tree);

            MissionRelaunchSchedule first = BuildLsd2(f, mission, 1997.26, phase, baseOrbit);
            Assert.Equal(86588.77, first.FirstLaunchUT, 2);
            Assert.Equal(10L, first.ResolvedStationLaunches[0].ShiftRevs);

            MissionRelaunchSchedule kept = BuildLsd2(f, mission, 1997.24, phase, baseOrbit);
            Assert.Equal(86588.77, kept.FirstLaunchUT, 2);
            Assert.Equal(10L, kept.ResolvedStationLaunches[0].ShiftRevs);
            Assert.True(kept.CommittedLaunchesKept >= 1);

            // The same re-read with no commitment (a fresh timeline) picks the earlier window.
            StationLaunchCommitment.ResetForTesting();
            MissionRelaunchSchedule fresh = BuildLsd2(f, mission, 1997.24, phase, baseOrbit);
            Assert.Equal(21940.50, fresh.FirstLaunchUT, 2);
            Assert.Equal(1L, fresh.ResolvedStationLaunches[0].ShiftRevs);
        }

        // ---- Bug A, pure: the schedule alone at the flight's periods ---------------------------

        // The flight's pad and station: the launch site's rotation (21549.425 s) anchors the
        // schedule, the station (1997.26 s, then 1997.24 s, tolerance 16.64 s) is the locked
        // constraint. No knob, so windows are rarer than the flight's (which also shifts revs).
        private const double PadPeriod = 21549.425;
        private const double StationTolerance = 16.64;

        private static MissionRelaunchSchedule PureStationSchedule(
            double stationPeriod, double stationBias, IReadOnlyList<StationCommittedLaunch> committed)
        {
            var input = new StationLockScheduleInput
            {
                AnchorBiasSeconds = 0.0,
                OtherBiases = new[] { stationBias },
                StationPeriodSeconds = stationPeriod,
                StationRelativeBiasSeconds = stationBias,
                StationGroup = StationScheduleGroup.Other,
                StationIndex = 0,
            };
            return new MissionRelaunchSchedule(
                8951.79, PadPeriod, new[] { stationPeriod }, new[] { StationTolerance },
                17500.0, 64, PadPeriod, null, input, committed);
        }

        [Fact]
        public void Pure_PeriodReReadThatAdmitsAnEarlierWindow_KeepsTheChosenLaunch()
        {
            // At this station phase the 1997.26 s reading picks the launch at 526137.99; the
            // 1997.24 s re-read alone would pick 116698.92, a window about 4.7 days EARLIER than
            // the one already chosen. The chosen launch is still within the station tolerance
            // under the re-read, so the re-solve keeps it.
            const double bias = 88.0;
            MissionRelaunchSchedule first = PureStationSchedule(1997.26, bias, null);
            Assert.Equal(526137.99, first.FirstLaunchUT, 2);
            Assert.Equal(0, first.CommittedLaunchesKept);

            MissionRelaunchSchedule fresh = PureStationSchedule(1997.24, bias, null);
            Assert.Equal(116698.92, fresh.FirstLaunchUT, 2);

            logLines.Clear();
            MissionRelaunchSchedule kept = PureStationSchedule(1997.24, bias, first.ResolvedStationLaunches);
            Assert.Equal(526137.99, kept.FirstLaunchUT, 2);
            Assert.True(kept.CommittedLaunchesKept >= 1);
            Assert.True(kept.TryGetStationLeftoverSeconds(0, out double leftover));
            Assert.True(Math.Abs(leftover) <= StationTolerance, "the kept launch is within the station tolerance");
            Assert.Equal(first.ResolvedStationLaunches[0].LaunchUT, kept.ResolvedStationLaunches[0].LaunchUT, 9);
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("station lock window: launch#0")
                && l.Contains("kept (committed by the previous build)"));
            // A launch far down the list may drift out of the tolerance under the 0.02 s re-read
            // and be released then (with every later one); the chosen next launch is not.
            Assert.DoesNotContain(logLines, l => l.Contains("station lock commitment released: launch#0 "));
        }

        [Fact]
        public void Pure_StationPhaseMovedPastTheTolerance_ReleasesTheLaunch()
        {
            // The same launch with the station 148.39 s behind (the LSD-2 station after the
            // jump): the station no longer admits it, so it is released and the schedule is
            // the fresh solve at the new reading.
            const double bias = 88.0;
            MissionRelaunchSchedule first = PureStationSchedule(1997.26, bias, null);
            MissionRelaunchSchedule fresh = PureStationSchedule(1997.24, bias - 148.39, null);

            logLines.Clear();
            MissionRelaunchSchedule moved = PureStationSchedule(1997.24, bias - 148.39, first.ResolvedStationLaunches);
            Assert.Equal(0, moved.CommittedLaunchesKept);
            Assert.Equal(fresh.FirstLaunchUT, moved.FirstLaunchUT, 9);
            Assert.NotEqual(first.FirstLaunchUT, moved.FirstLaunchUT, 2);
            Assert.Contains(logLines, l => l.Contains("station lock commitment released: launch#0 launchUT=526137.99")
                && l.Contains("station out of tolerance under the new reading"));
        }

        [Fact]
        public void Pure_BoundedBestLaunch_IsKeptWhileTheStationAdmitsIt()
        {
            // StationPhaseBiasTests' shape: anchor 100 s, the station (1000 s, 1 s tolerance)
            // within at k = 10, 20, ...; a second constraint (777 s, 0.001 s) never within, so
            // the strict search takes the bounded-best k = 30 among the station-admissible k. A
            // re-read that still admits the station keeps that launch: the search's own rule is
            // the station's tolerance, not every constraint's.
            double[] periods = { 1000.0, 777.0 };
            double[] tols = { 1.0, 0.001 };
            var input = new StationLockScheduleInput
            {
                StationPeriodSeconds = 1000.0,
                StationGroup = StationScheduleGroup.Other,
                StationIndex = 0,
            };
            var first = new MissionRelaunchSchedule(0.0, 100.0, periods, tols, 0.0, 64, 0.0, null, input);
            Assert.Equal(3000.0, first.FirstLaunchUT, 9);
            Assert.False(first.AllLaunchesWithinTolerance);

            var reRead = new StationLockScheduleInput
            {
                OtherBiases = new[] { 0.5, 0.0 },
                StationPeriodSeconds = 1000.0,
                StationRelativeBiasSeconds = 0.5,
                StationGroup = StationScheduleGroup.Other,
                StationIndex = 0,
            };
            logLines.Clear();
            var kept = new MissionRelaunchSchedule(
                0.0, 100.0, periods, tols, 0.0, 64, 0.0, null, reRead, first.ResolvedStationLaunches);
            Assert.Equal(3000.0, kept.FirstLaunchUT, 9);
            Assert.True(kept.CommittedLaunchesKept >= 1);
            Assert.DoesNotContain(logLines, l => l.Contains("station lock commitment released"));
        }

        [Fact]
        public void Commitment_ChangedRelaunchSpacing_IsNotUsed()
        {
            var launches = new List<StationCommittedLaunch>
            {
                new StationCommittedLaunch { LaunchUT = 65039.35, ShiftRevs = 9 },
            };
            StationLaunchCommitment.Publish("fx", 21549.425, launches);
            Assert.Same(launches, StationLaunchCommitment.For("fx", 21549.425));
            Assert.Null(StationLaunchCommitment.For("other", 21549.425));

            logLines.Clear();
            Assert.Null(StationLaunchCommitment.For("fx", 43098.85));
            Assert.Contains(logLines, l => l.Contains("[MissionPeriodicity]")
                && l.Contains("station lock commitment not used: mission=fx relaunch spacing changed"));
        }

        [Fact]
        public void LaunchCommitment_ClearedOnLoad()
        {
            LoadedFixture f = Load("bdock-recorded", Lsd2Tree);
            Assert.True(f != null, "the committed bdock-recorded fixture is missing");
            MissionRelaunchSchedule s = BuildSchedule(f, LoopMission(f, Lsd2Tree));
            Assert.NotNull(StationLaunchCommitment.LaunchesForTesting("fx"));
            Assert.Same(s.ResolvedStationLaunches, StationLaunchCommitment.LaunchesForTesting("fx"));
            StationLaunchCommitment.ResetForLoad();
            Assert.Null(StationLaunchCommitment.LaunchesForTesting("fx"));
            Assert.Contains(logLines, l => l.Contains("[StationApproach]")
                && l.Contains("station launch commitment cleared on load: missions=1"));
        }

        // Kerbin as KSP 1.12.5 builds it (radius 600 km, atmosphere 70 km, rotating frame
        // below 100 km, SOI 84,159,286 m) with the Mun (orbit radius 12,000 km, SOI 2,429,559 m)
        // and Minmus (orbit radius 47,000 km, SOI 2,247,428 m).
        private const double KerbinRadius = 600000.0;
        private const double KerbinSoi = 84159286.0;
        private const double TargetUt = 65024.35;

        private static readonly ForwardJumpChildBand[] KerbinMoons =
        {
            TimeJumpManager.BuildForwardJumpChildBand("Mun", 12000000.0, 12000000.0, 2429559.0),
            TimeJumpManager.BuildForwardJumpChildBand("Minmus", 47000000.0, 47000000.0, 2247428.0),
        };

        /// <summary>LSD-2's station in bdock-recorded: Pe 102.1 km, Ap 117.2 km, not active,
        /// no patched conic solver (stock attaches one to the active vessel only).</summary>
        private static ForwardJumpOrbitFacts StationFacts()
        {
            double peR = KerbinRadius + 102143.9;
            double apR = KerbinRadius + 117207.4;
            return new ForwardJumpOrbitFacts
            {
                Mode = OrbitDriver.UpdateMode.UPDATE,
                IsActiveVessel = false,
                Eccentricity = (apR - peR) / (apR + peR),
                PeriapsisRadius = peR,
                ApoapsisRadius = apR,
                BodyRadius = KerbinRadius,
                BodyHasAtmosphere = true,
                AtmosphereDepth = 70000.0,
                BodyRotates = true,
                RotatingFrameThresholdAltitude = 100000.0,
                RotatingFrameActive = false,
                SphereOfInfluence = KerbinSoi,
                HasPatchSolver = false,
                PatchEndTransition = Orbit.PatchTransitionType.INITIAL,
                PatchEndUT = 0.0,
                TargetUT = TargetUt,
                ChildBands = KerbinMoons,
            };
        }

        /// <summary>A vessel in a Mun-crossing orbit (Pe 200 km, Ap 11,000 km): its radius range
        /// reaches the Mun's SOI band.</summary>
        private static ForwardJumpOrbitFacts MunCrossingFacts()
        {
            ForwardJumpOrbitFacts f = StationFacts();
            f.PeriapsisRadius = KerbinRadius + 200000.0;
            f.ApoapsisRadius = 11000000.0;
            f.Eccentricity = (f.ApoapsisRadius - f.PeriapsisRadius) / (f.ApoapsisRadius + f.PeriapsisRadius);
            return f;
        }

        private static ForwardJumpPlacementVerdict Decide(ForwardJumpOrbitFacts f)
            => TimeJumpManager.DecideForwardJumpPlacement(f, out _);

        [Fact]
        public void ForwardJump_LsdTwoStation_IsPlaced()
        {
            // The LSD-2 station: elliptic, inside Kerbin's SOI, above the air, out of reach of
            // both moons. It has no patched conic solver, so the moon bands alone prove it.
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(StationFacts()));
        }

        [Fact]
        public void ForwardJump_LandedOrUnderPhysics_IsKept()
        {
            ForwardJumpOrbitFacts f = StationFacts();
            f.Mode = OrbitDriver.UpdateMode.IDLE;
            Assert.Equal(ForwardJumpPlacementVerdict.NotOrbiting, Decide(f));
            f.Mode = OrbitDriver.UpdateMode.TRACK_Phys;
            Assert.Equal(ForwardJumpPlacementVerdict.NotOrbiting, Decide(f));
        }

        [Fact]
        public void ForwardJump_Hyperbolic_IsKept()
        {
            ForwardJumpOrbitFacts f = StationFacts();
            f.Eccentricity = 1.2;
            f.ApoapsisRadius = -2.0e6; // a hyperbola's ApR is negative
            Assert.Equal(ForwardJumpPlacementVerdict.NotElliptic, Decide(f));
            f.Eccentricity = 1.0;
            Assert.Equal(ForwardJumpPlacementVerdict.NotElliptic, Decide(f));
        }

        [Fact]
        public void ForwardJump_ApoapsisBeyondTheSoi_IsKept()
        {
            ForwardJumpOrbitFacts f = StationFacts();
            f.ApoapsisRadius = KerbinSoi + 1000.0;
            f.Eccentricity = 0.98;
            Assert.Equal(ForwardJumpPlacementVerdict.LeavesSoi, Decide(f));
            f.ApoapsisRadius = KerbinSoi;
            Assert.Equal(ForwardJumpPlacementVerdict.LeavesSoi, Decide(f));
        }

        [Fact]
        public void ForwardJump_EscapeOrEncounterPatchEndingBeforeTheTarget_IsKept()
        {
            // The active vessel's solver says its patch ends before the target: never placed,
            // whatever the geometry says.
            foreach (Orbit.PatchTransitionType t in new[]
            {
                Orbit.PatchTransitionType.ESCAPE,
                Orbit.PatchTransitionType.ENCOUNTER,
                Orbit.PatchTransitionType.IMPACT,
            })
            {
                ForwardJumpOrbitFacts f = StationFacts();
                f.HasPatchSolver = true;
                f.PatchEndTransition = t;
                f.PatchEndUT = TargetUt - 100.0;
                Assert.Equal(ForwardJumpPlacementVerdict.PatchEndsBeforeTarget, Decide(f));
            }
            ForwardJumpOrbitFacts mun = MunCrossingFacts();
            mun.HasPatchSolver = true;
            mun.PatchEndTransition = Orbit.PatchTransitionType.ENCOUNTER;
            mun.PatchEndUT = TargetUt - 1.0;
            Assert.Equal(ForwardJumpPlacementVerdict.PatchEndsBeforeTarget, Decide(mun));
        }

        [Fact]
        public void ForwardJump_EncounterPatchEndingAfterTheTarget_IsPlaced()
        {
            ForwardJumpOrbitFacts f = MunCrossingFacts();
            f.HasPatchSolver = true;
            f.PatchEndTransition = Orbit.PatchTransitionType.ENCOUNTER;
            f.PatchEndUT = TargetUt + 500.0;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
            f.PatchEndUT = TargetUt;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
        }

        [Fact]
        public void ForwardJump_MoonCrossingOrbit_NeedsAPatchThatReachesTheTarget()
        {
            // No solver (a non-active vessel): the band crossing alone keeps it.
            ForwardJumpOrbitFacts f = MunCrossingFacts();
            Assert.Equal(ForwardJumpPlacementVerdict.MayMeetChildBody, Decide(f));
            // A FINAL patch proves one period only (EndUT = StartUT + period).
            f.HasPatchSolver = true;
            f.PatchEndTransition = Orbit.PatchTransitionType.FINAL;
            f.PatchEndUT = TargetUt - 30000.0;
            Assert.Equal(ForwardJumpPlacementVerdict.MayMeetChildBody, Decide(f));
            f.PatchEndUT = TargetUt + 10.0;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
            // A maneuver node ends the computed patch; the conic past it is unknown.
            f.PatchEndTransition = Orbit.PatchTransitionType.MANEUVER;
            f.PatchEndUT = TargetUt - 10.0;
            Assert.Equal(ForwardJumpPlacementVerdict.MayMeetChildBody, Decide(f));
            // A solver that never computed the patch (INITIAL) proves nothing.
            f.PatchEndTransition = Orbit.PatchTransitionType.INITIAL;
            f.PatchEndUT = TargetUt + 10.0;
            Assert.Equal(ForwardJumpPlacementVerdict.MayMeetChildBody, Decide(f));
        }

        [Fact]
        public void ForwardJump_ManeuverOrFinalPatch_OnAnOrbitClearOfTheMoons_IsPlaced()
        {
            ForwardJumpOrbitFacts f = StationFacts();
            f.HasPatchSolver = true;
            f.PatchEndTransition = Orbit.PatchTransitionType.MANEUVER;
            f.PatchEndUT = TargetUt - 1000.0;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
            f.PatchEndTransition = Orbit.PatchTransitionType.FINAL;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
        }

        [Fact]
        public void ForwardJump_SubOrbitalOrInTheAtmosphere_IsKept()
        {
            ForwardJumpOrbitFacts f = StationFacts();
            f.PeriapsisRadius = KerbinRadius + 40000.0; // dips into the air
            Assert.Equal(ForwardJumpPlacementVerdict.IntoAirOrGround, Decide(f));
            f.PeriapsisRadius = KerbinRadius + 70000.0; // exactly at the top
            Assert.Equal(ForwardJumpPlacementVerdict.IntoAirOrGround, Decide(f));
            f.PeriapsisRadius = KerbinRadius - 300000.0; // sub-orbital
            Assert.Equal(ForwardJumpPlacementVerdict.IntoAirOrGround, Decide(f));
            // An airless body: the surface is the floor.
            f.BodyHasAtmosphere = false;
            f.AtmosphereDepth = 0.0;
            f.BodyRotates = false;
            f.PeriapsisRadius = KerbinRadius - 1.0;
            Assert.Equal(ForwardJumpPlacementVerdict.IntoAirOrGround, Decide(f));
            f.PeriapsisRadius = KerbinRadius + 5000.0;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
        }

        [Fact]
        public void ForwardJump_RotatingFrame_IsLeftOnRailsForStock()
        {
            // A rotating frame active now (Zup follows the clock only at the next CBUpdate): the
            // orbit holds, so stock places it at its first fixed update (todo
            // FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS; it was kept in place before).
            ForwardJumpOrbitFacts f = StationFacts();
            f.RotatingFrameActive = true;
            Assert.Equal(ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate, Decide(f));
            // The active vessel on an 85 km orbit: the frame check after a placement in the jump
            // frame could switch into the rotating frame, so stock places it.
            f = StationFacts();
            f.IsActiveVessel = true;
            f.PeriapsisRadius = KerbinRadius + 85000.0;
            Assert.Equal(ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate, Decide(f));
            // A non-active vessel on the same orbit does not move the frame.
            f.IsActiveVessel = false;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
            // The active station itself (Pe 102.1 km) stays above Kerbin's 100 km threshold.
            f = StationFacts();
            f.IsActiveVessel = true;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
            // A body that does not rotate has no rotating frame.
            f.BodyRotates = false;
            f.PeriapsisRadius = KerbinRadius + 85000.0;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
        }

        [Fact]
        public void ForwardJump_NonFiniteFacts_AreKept()
        {
            ForwardJumpOrbitFacts f = StationFacts();
            f.PeriapsisRadius = double.NaN;
            Assert.Equal(ForwardJumpPlacementVerdict.NonFinite, Decide(f));
            f = StationFacts();
            f.AtmosphereDepth = double.NaN;
            Assert.Equal(ForwardJumpPlacementVerdict.NonFinite, Decide(f));
            f = StationFacts();
            f.Eccentricity = double.NaN;
            Assert.Equal(ForwardJumpPlacementVerdict.NonFinite, Decide(f));
            f = StationFacts();
            f.SphereOfInfluence = double.NaN;
            Assert.Equal(ForwardJumpPlacementVerdict.NonFinite, Decide(f));
            // The Sun's SOI is infinite: no escape.
            f = StationFacts();
            f.SphereOfInfluence = double.PositiveInfinity;
            Assert.Equal(ForwardJumpPlacementVerdict.Place, Decide(f));
            // A moon band that cannot be read fails closed.
            f = StationFacts();
            f.ChildBands = new[] { new ForwardJumpChildBand { Name = "X", MinRadius = double.NaN, MaxRadius = double.NaN } };
            Assert.Equal(ForwardJumpPlacementVerdict.MayMeetChildBody, Decide(f));
        }

        [Fact]
        public void ForwardJump_StepsWithNothingPlaced_AreTodaysOffRailsOnly()
        {
            Assert.Equal(new[] { ForwardJumpStep.TakeKeptVesselsOffRails },
                TimeJumpManager.ForwardJumpStepsAfterPlacement(0, 0, false));
        }

        [Fact]
        public void ForwardJump_StepsWithAVesselPlaced_FollowStocksPostOrbitSet()
        {
            // FlightGlobals.PostOrbitSet (decompiled, KSP 1.12.5): updateFromParameters;
            // CollisionEnhancer.bypass; FloatingOrigin.SetOffset(active); CheckReferenceFrame;
            // HoldVesselUnpack(10); IgnoreGForces(20) / IgnoreSpeed(20). No GoOffRails for a
            // placed vessel: stock unpacks it after the hold. The placed active vessel stays
            // packed, so the Krakensbane frame is zeroed before any kept vessel goes off rails.
            Assert.Equal(new[]
            {
                ForwardJumpStep.ZeroKrakensbaneFrame,
                ForwardJumpStep.TakeKeptVesselsOffRails,
                ForwardJumpStep.OriginOnActiveVessel,
                ForwardJumpStep.CheckReferenceFrame,
                ForwardJumpStep.HoldVesselUnpack,
                ForwardJumpStep.IgnoreGForcesOnPlaced,
            }, TimeJumpManager.ForwardJumpStepsAfterPlacement(1, 0, true));
            Assert.Equal(10, TimeJumpManager.ForwardJumpUnpackHoldFixedUpdates);
            Assert.Equal(20, TimeJumpManager.ForwardJumpIgnoreGForceFrames);
        }

        [Fact]
        public void ForwardJump_PlacesBetweenTheClockMoveAndTheStepPlan()
        {
            // No FixedUpdate runs inside the jump, so the placement must follow the clock move
            // and precede every unpack step (LSD-2's station, bias -148.39 s).
            string body = SourceMethodBody(
                Path.Combine("Controllers", "TimeJumpManager.cs"), "internal static void ExecuteForwardJump(");
            int setUt = body.IndexOf("Planetarium.SetUniversalTime(targetUT);", StringComparison.Ordinal);
            int place = body.IndexOf("PlaceOnRailsVesselsFromOrbit(onRailsVessels, alreadyPacked, targetUT);", StringComparison.Ordinal);
            int plan = body.IndexOf("ForwardJumpStepsAfterPlacement(placement.Placed.Count, placement.LeftOnRails.Count,", StringComparison.Ordinal);
            int run = body.IndexOf("RunForwardJumpStepsAfterPlacement(", StringComparison.Ordinal);
            Assert.True(setUt >= 0 && place >= 0 && plan >= 0 && run >= 0, "the jump's steps are present");
            Assert.True(setUt < place && place < run, "placement runs after the clock moves and before the step plan");
            Assert.True(body.IndexOf("TakeVesselsOffRails(", StringComparison.Ordinal) < 0,
                "the jump unpacks only through the step plan");
            Assert.True(body.IndexOf(".GoOffRails(", StringComparison.Ordinal) < 0,
                "the jump unpacks only through the step plan");
        }

        [Fact]
        public void ForwardJump_StepRunner_MapsEachStepToItsStockCall()
        {
            string body = SourceMethodBody(
                Path.Combine("Controllers", "TimeJumpManager.ForwardJumpPlacement.cs"),
                "private static void RunForwardJumpStepsAfterPlacement(");
            AssertCaseCalls(body, "ForwardJumpStep.ZeroKrakensbaneFrame", "ZeroKrakensbaneFrameWhileAllPacked(");
            AssertCaseCalls(body, "ForwardJumpStep.TakeKeptVesselsOffRails", "TakeVesselsOffRails(placement.Kept);");
            AssertCaseCalls(body, "ForwardJumpStep.OriginOnActiveVessel", "CollisionEnhancer.bypass = true;");
            AssertCaseCalls(body, "ForwardJumpStep.OriginOnActiveVessel", "FloatingOrigin.SetOffset(active.transform.position);");
            AssertCaseCalls(body, "ForwardJumpStep.CheckReferenceFrame", "OrbitPhysicsManager.CheckReferenceFrame();");
            AssertCaseCalls(body, "ForwardJumpStep.HoldVesselUnpack",
                "OrbitPhysicsManager.HoldVesselUnpack(ForwardJumpUnpackHoldFixedUpdates);");
            AssertCaseCalls(body, "ForwardJumpStep.IgnoreGForcesOnPlaced", "v.IgnoreGForces(ForwardJumpIgnoreGForceFrames);");
            AssertCaseCalls(body, "ForwardJumpStep.IgnoreGForcesOnPlaced", "v.IgnoreSpeed(ForwardJumpIgnoreGForceFrames);");
            int bypass = body.IndexOf("CollisionEnhancer.bypass = true;", StringComparison.Ordinal);
            int offset = body.IndexOf("FloatingOrigin.SetOffset(", StringComparison.Ordinal);
            Assert.True(bypass < offset, "stock sets the collision bypass before the origin shift");

            // The placement itself is stock's updateFromParameters, never UpdateOrbit (whose
            // dominant-body check reads body positions the jump frame has not moved yet).
            string place = SourceMethodBody(
                Path.Combine("Controllers", "TimeJumpManager.ForwardJumpPlacement.cs"),
                "private static ForwardJumpPlacement PlaceOnRailsVesselsFromOrbit(");
            Assert.Contains("v.orbitDriver.updateFromParameters();", place);
            Assert.DoesNotContain("UpdateOrbit(", place);
            Assert.Contains("DecidePlacementFor(", place);
            string decide = SourceMethodBody(
                Path.Combine("Controllers", "TimeJumpManager.ForwardJumpPlacement.cs"),
                "private static ForwardJumpPlacementVerdict DecidePlacementFor(");
            Assert.Contains("DecideForwardJumpPlacement(facts, out detail)", decide);
        }

        private static void AssertCaseCalls(string body, string caseLabel, string call)
        {
            int c = body.IndexOf("case " + caseLabel + ":", StringComparison.Ordinal);
            Assert.True(c >= 0, "missing " + caseLabel);
            int next = body.IndexOf("case ForwardJumpStep.", c + 1, StringComparison.Ordinal);
            if (next < 0) next = body.Length;
            int at = body.IndexOf(call, c, StringComparison.Ordinal);
            Assert.True(at > c && at < next, caseLabel + " no longer runs " + call);
        }

        private static string SourceMethodBody(string relPath, string signature)
        {
            string src = SourceScanText.StripCSharpComments(
                File.ReadAllText(Path.Combine(RepoRoot(), "Source", "Parsek", relPath)).Replace("\r\n", "\n"));
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "signature not found: " + signature);
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced braces after " + signature);
        }

    }
}
