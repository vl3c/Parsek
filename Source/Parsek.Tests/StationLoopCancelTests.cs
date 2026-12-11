using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;
using D = Parsek.Tests.StationMeetingDiagnosticTests;
using F = Parsek.Tests.DockBranchStationConstraintTests;

namespace Parsek.Tests
{
    // Step 6 of the looped station dock (todo LOOPED-DOCK-LIVE-STATION, plan section 2.5): the
    // INVALIDATION. A looped mission that docks with one station outside it builds no loop unit
    // while the live station does not pass the recorded meeting point (Gone, NotAnOrbit,
    // OtherBody, Moved), and builds it again by itself once the station matches again. The
    // player hears it once per transition (one screen message), never on the first reading after
    // a load, and reads the standing reason in the Missions tab's next-launch hover.
    [Collection("Sequential")]
    public class StationLoopCancelTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private double clock = 1000.0;

        private const string StationName = "Station Alpha";

        public StationLoopCancelTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => screenMessages.Add(text);
            ParsekLog.ClockOverrideForTesting = () => clock;
            MissionLoopUnitBuilder.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        // --- Helpers ---

        private static Mission LoopMission(string id = "m1") => new Mission(id, "t1", "Loopy")
        {
            LoopPlayback = true,
            LoopTimeUnit = LoopTimeUnit.Auto,
        };

        private static StationLiveOrbit Named(StationLiveOrbit live)
        {
            live.VesselName = StationName;
            return live;
        }

        private static StationLiveOrbit MatchStation() => Named(D.LiveStation(D.StationElements()));

        private static StationLiveOrbit MovedStation(double smaDelta = 20000.0)
        {
            OrbitSegment e = D.StationElements();
            e.semiMajorAxis += smaDelta;
            return Named(D.LiveStation(e));
        }

        private static StationLiveOrbit OtherBodyStation()
        {
            OrbitSegment e = D.StationElements();
            e.bodyName = "Mun";
            return Named(D.LiveStation(e));
        }

        private static StationLiveOrbit LandedStation()
        {
            StationLiveOrbit live = MatchStation();
            live.OnSurface = true;
            return live;
        }

        private sealed class Fixture
        {
            public RecordingTree Tree;
            public List<Recording> Committed;
            public D.StationBodies Source;
        }

        private static Fixture DockFixture(StationLiveOrbit station)
        {
            RecordingTree tree = D.DockTree(D.StationElements(), out List<Recording> committed);
            return new Fixture
            {
                Tree = tree,
                Committed = committed,
                Source = new D.StationBodies { Station = station },
            };
        }

        private static GhostPlaybackLogic.LoopUnitSet Build(Fixture f, Mission mission)
            => MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        private List<string> CancelLines()
            => logLines.FindAll(l => l.Contains("[" + StationLoopCancel.Tag + "]") && l.Contains("Station loop"));

        // --- The build ---

        // catches: the cancel firing on a matching station (a looped station mission must keep
        // its unit while the station is where it was recorded).
        [Fact]
        public void Build_StationMatches_BuildsTheUnit()
        {
            Fixture f = DockFixture(MatchStation());
            GhostPlaybackLogic.LoopUnitSet set = Build(f, LoopMission());
            Assert.Equal(1, set.Count);
            Assert.Null(StationLoopCancel.StandingReason("m1"));
            Assert.Empty(screenMessages);
            Assert.Contains(CancelLines(), l => l.Contains("Station loop seeded") && l.Contains("cancelled=false"));
        }

        // catches: a phase-only change of the station (it is further along the same orbit)
        // being read as a move: the loop must keep its unit.
        [Fact]
        public void Build_StationShiftedInPhaseOnly_StillMatchesAndBuilds()
        {
            OrbitSegment e = D.StationElements(mEp: 2.0);
            Fixture f = DockFixture(Named(D.LiveStation(e)));
            GhostPlaybackLogic.LoopUnitSet set = Build(f, LoopMission());
            Assert.Equal(1, set.Count);
            Assert.Null(StationLoopCancel.StandingReason("m1"));
        }

        public static IEnumerable<object[]> NonMatchingStations()
        {
            yield return new object[] { "Moved" };
            yield return new object[] { "Gone" };
            yield return new object[] { "NotAnOrbit" };
            yield return new object[] { "OtherBody" };
        }

        private static StationLiveOrbit StationFor(string kind)
        {
            switch (kind)
            {
                case "Moved": return MovedStation();
                case "Gone": return default(StationLiveOrbit);
                case "NotAnOrbit": return LandedStation();
                case "OtherBody": return OtherBodyStation();
                default: throw new ArgumentException(kind);
            }
        }

        // catches: a station that left the recorded orbit still getting a unit (the ghost would
        // replay a docking to a station that is not there), or the reason not being logged.
        [Theory]
        [MemberData(nameof(NonMatchingStations))]
        public void Build_StationDoesNotMatch_NoUnitWithTheReason(string kind)
        {
            Fixture f = DockFixture(StationFor(kind));
            GhostPlaybackLogic.LoopUnitSet set = Build(f, LoopMission());

            Assert.Equal(0, set.Count);
            Assert.Contains(CancelLines(), l => l.Contains("Station loop seeded")
                && l.Contains("cancelled=true") && l.Contains("class=" + kind) && l.Contains("reason='"));
            string reason = StationLoopCancel.StandingReason("m1");
            Assert.NotNull(reason);
            Assert.StartsWith("Loop stopped: ", reason);
            // The first reading since the load seeds: no screen message.
            Assert.Empty(screenMessages);
        }

        // catches: the cancel being sticky (owner ruling Q2: the loop resumes by itself), or a
        // per-frame message flood instead of one message per transition.
        [Fact]
        public void Build_StopAndResume_OneScreenMessagePerTransition()
        {
            Mission mission = LoopMission();
            Fixture f = DockFixture(MatchStation());

            Assert.Equal(1, Build(f, mission).Count); // seeds: looping, no message
            Assert.Empty(screenMessages);

            f.Source.Station = MovedStation();
            Assert.Equal(0, Build(f, mission).Count);
            Assert.Equal(0, Build(f, mission).Count);
            Assert.Equal(0, Build(f, mission).Count);
            Assert.Single(screenMessages);
            Assert.Equal("Loop stopped: Station Alpha is no longer on the orbit Loopy was recorded to",
                screenMessages[0]);
            Assert.Single(CancelLines(), l => l.Contains("Station loop cancelled:"));

            // Still cancelled with another reading: the reason is logged and refreshed, no message.
            f.Source.Station = OtherBodyStation();
            Assert.Equal(0, Build(f, mission).Count);
            Assert.Single(screenMessages);
            Assert.Contains(CancelLines(), l => l.Contains("Station loop still cancelled, reading changed")
                && l.Contains("class=OtherBody"));
            Assert.Contains("it orbits another body", StationLoopCancel.StandingReason("m1"));

            clock += StationLoopCancel.MinMessageSpacingSeconds;
            f.Source.Station = MatchStation();
            Assert.Equal(1, Build(f, mission).Count);
            Assert.Equal(1, Build(f, mission).Count);
            Assert.Equal(2, screenMessages.Count);
            Assert.Equal("Loop resumed: Station Alpha is back on the orbit Loopy was recorded to",
                screenMessages[1]);
            Assert.Null(StationLoopCancel.StandingReason("m1"));
            Assert.Contains(CancelLines(), l => l.Contains("Station loop resumed:"));
        }

        // catches: a station flickering across the limit posting a message per flip.
        [Fact]
        public void Build_FlickerInsideTheSpacing_HoldsTheMessage()
        {
            Mission mission = LoopMission();
            Fixture f = DockFixture(MatchStation());
            Build(f, mission);
            f.Source.Station = MovedStation();
            Build(f, mission);
            Assert.Single(screenMessages);

            clock += 1.0;
            f.Source.Station = MatchStation();
            Assert.Equal(1, Build(f, mission).Count); // the unit follows the reading at once
            f.Source.Station = MovedStation();
            Assert.Equal(0, Build(f, mission).Count);
            Assert.Single(screenMessages); // back where it was announced: nothing to say
            Assert.Contains(logLines, l => l.Contains("Station loop screen message held"));

            clock += StationLoopCancel.MinMessageSpacingSeconds;
            f.Source.Station = MatchStation();
            Build(f, mission);
            Assert.Equal(2, screenMessages.Count);
            Assert.StartsWith("Loop resumed: ", screenMessages[1]);
        }

        // catches: a load posting a message for a state the save already had (the memory is
        // runtime only; the first reading after a load seeds it).
        [Fact]
        public void Build_AfterLoad_FirstReadingSeedsWithoutAMessage()
        {
            Mission mission = LoopMission();
            Fixture f = DockFixture(MatchStation());
            Build(f, mission);
            f.Source.Station = MovedStation();
            Build(f, mission);
            Assert.Single(screenMessages);

            StationLoopCancel.ResetForLoad();
            Assert.Null(StationLoopCancel.StandingReason("m1"));
            clock += 100.0;
            screenMessages.Clear();
            f.Source.Station = MatchStation();
            Assert.Equal(1, Build(f, mission).Count);
            Assert.Empty(screenMessages);

            StationLoopCancel.ResetForLoad();
            f.Source.Station = MovedStation();
            Assert.Equal(0, Build(f, mission).Count);
            clock += StationLoopCancel.MinMessageSpacingSeconds;
            Assert.Equal(0, Build(f, mission).Count);
            Assert.Empty(screenMessages);
            Assert.NotNull(StationLoopCancel.StandingReason("m1"));
        }

        // catches: the cancel reaching a route's backing mission (the Logistics read side, step 7,
        // owns those), or the backing mission's id shape drifting from the suffix the check reads.
        [Fact]
        public void Build_RouteBackingMission_NotCancelledHere()
        {
            Mission backing = LoopMission("route-1" + StationLoopCancel.RouteBackingIdSuffix);
            Fixture f = DockFixture(MovedStation());
            Assert.Equal(1, Build(f, backing).Count);
            Assert.Empty(screenMessages);
            Assert.Null(StationLoopCancel.StandingReason(backing.Id));

            Route route = new Parsek.Tests.Generators.RouteFixtureBuilder().Build();
            Mission built = RouteBackingMission.BuildMission(route, 0.0);
            Assert.NotNull(built);
            Assert.True(StationLoopCancel.IsRouteBackingMissionId(built.Id), built.Id);
            Assert.False(StationLoopCancel.IsRouteBackingMissionId(Guid.NewGuid().ToString("N")));
        }

        // catches: a looped rover mission that docks with a base on the ground (its target reads
        // NotAnOrbit live by construction) losing its loop to a cancel meant for orbiting
        // stations.
        [Fact]
        public void Build_GroundMeeting_NeverCancelled()
        {
            Fixture f = DockFixture(LandedStation());
            TrackSection sec = f.Committed[0].TrackSections[0];
            sec.environment = SegmentEnvironment.SurfaceStationary;
            f.Committed[0].TrackSections[0] = sec;
            Assert.True(StationLoopCancel.IsGroundMeeting(new StationMeetingCandidate
            {
                Origin = StationMeetingOrigin.DockBranchPoint,
                Carrier = f.Committed[0],
                UT = D.DockUT,
            }));

            Assert.Equal(1, Build(f, LoopMission()).Count);
            Assert.Null(StationLoopCancel.StandingReason("m1"));
            Assert.Empty(screenMessages);
            Assert.Contains(CancelLines(), l => l.Contains("Station loop seeded")
                && l.Contains("cancelled=false") && l.Contains("groundMeeting=true"));
        }

        // catches: a mission that meets no station being touched by the cancel.
        [Fact]
        public void Observe_NoStationOrNotEvaluated_NeverCancels()
        {
            Mission mission = LoopMission();
            var none = new StationLockResult { State = StationLockState.NoStation };
            Assert.False(StationLoopCancel.Observe(mission, none, null));
            var notRead = new StationLockResult { State = StationLockState.NotEvaluated };
            Assert.False(StationLoopCancel.Observe(mission, notRead, null));
            Assert.Empty(screenMessages);
            Assert.Null(StationLoopCancel.StandingReason(mission.Id));
        }

        // --- The rebuild signature ---

        // catches: a change of the station's class or of its rounded miss distance not changing
        // the per-frame signature (the unit would not be rebuilt, so the cancel or the resume
        // would never reach the scene), or an unchanged reading allocating a new token.
        [Fact]
        public void SignatureToken_FoldsClassAndRoundedMiss()
        {
            Mission mission = LoopMission();
            Fixture f = DockFixture(MatchStation());
            f.Source.Station = Packed(MatchStation());
            Build(f, mission);

            string match = StationLockMemo.SignatureToken("m1", f.Source);
            Assert.Contains("=Match@", match);
            Assert.Same(match, StationLockMemo.SignatureToken("m1", f.Source));

            f.Source.Station = Packed(MovedStation(20000.0));
            string moved20 = StationLockMemo.SignatureToken("m1", f.Source);
            Assert.Contains("=Moved~", moved20);
            Assert.NotEqual(match, moved20);

            f.Source.Station = Packed(MovedStation(40000.0));
            string moved40 = StationLockMemo.SignatureToken("m1", f.Source);
            Assert.Contains("=Moved~", moved40);
            Assert.NotEqual(moved20, moved40);

            f.Source.Station = default(StationLiveOrbit);
            Assert.EndsWith("=G", StationLockMemo.SignatureToken("m1", f.Source));

            string sigMatch, sigMoved;
            f.Source.Station = Packed(MatchStation());
            sigMatch = MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            f.Source.Station = Packed(MovedStation());
            sigMoved = MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
            Assert.NotEqual(sigMatch, sigMoved);
        }

        // catches: the rounding moving a sub-100 m change of the miss (physics noise) into the
        // signature, or the token rounding a distance differently from the cancel's own reading.
        [Fact]
        public void RoundMissTo100m_WholeHundreds()
        {
            Assert.Equal(0L, StationLoopCancel.RoundMissTo100m(0.0));
            Assert.Equal(0L, StationLoopCancel.RoundMissTo100m(49.9));
            Assert.Equal(1L, StationLoopCancel.RoundMissTo100m(50.0));
            Assert.Equal(12L, StationLoopCancel.RoundMissTo100m(1234.0));
            Assert.Equal(-1L, StationLoopCancel.RoundMissTo100m(double.NaN));
            Assert.Equal(-1L, StationLoopCancel.RoundMissTo100m(-5.0));
        }

        // catches: a loaded station (its elements move with physics noise every frame) being
        // classified on every call, or never again.
        [Fact]
        public void SignatureToken_LoadedStation_ReclassifiedOncePerSecondOfEpoch()
        {
            Mission mission = LoopMission();
            Fixture f = DockFixture(MatchStation());
            Build(f, mission);
            string first = StationLockMemo.SignatureToken("m1", f.Source);
            Assert.Contains("=Match~", first);
            Assert.DoesNotContain("@", first); // a loaded station's bias is noise: left out

            // Moved but the epoch advanced less than a second: the last reading stands.
            StationLiveOrbit moved = MovedStation();
            moved.Elements.epoch = 0.5;
            f.Source.Station = moved;
            Assert.Same(first, StationLockMemo.SignatureToken("m1", f.Source));

            moved.Elements.epoch = StationLockMemo.LoadedReclassifySeconds;
            f.Source.Station = moved;
            Assert.Contains("=Moved~", StationLockMemo.SignatureToken("m1", f.Source));
        }

        private static StationLiveOrbit Packed(StationLiveOrbit live)
        {
            live.Packed = true;
            return live;
        }

        // --- Player text ---

        [Fact]
        public void Messages_TheWordsThePlayerReads()
        {
            Assert.Equal("Loop stopped: Station Alpha is no longer on the orbit Loopy was recorded to",
                StationLoopCancel.FormatStoppedMessage("Station Alpha", "Loopy"));
            Assert.Equal("Loop resumed: Station Alpha is back on the orbit Loopy was recorded to",
                StationLoopCancel.FormatResumedMessage("Station Alpha", "Loopy"));
            Assert.Equal("Loop stopped: the station is no longer on the orbit the mission was recorded to",
                StationLoopCancel.FormatStoppedMessage(null, ""));
            Assert.Equal(
                "Loop stopped: Station Alpha is no longer on the recorded orbit "
                + "(it passes 12.3 km from where the ships met); it resumes when the station is back",
                StationLoopCancel.FormatStandingReason("Station Alpha", StationOrbitClass.Moved, 123));
            Assert.Contains("(it is gone)",
                StationLoopCancel.FormatStandingReason("S", StationOrbitClass.Gone, -1));
            Assert.Contains("(it is not in a stable orbit)",
                StationLoopCancel.FormatStandingReason("S", StationOrbitClass.NotAnOrbit, -1));
            Assert.Contains("(its orbit moved)",
                StationLoopCancel.FormatStandingReason("S", StationOrbitClass.Moved, -1));
        }

        // catches: a Gone station (no live name) being announced as "the station" when a
        // committed recording of it carries its name.
        [Fact]
        public void ResolveStationName_FallsBackToTheRecordedName()
        {
            var committed = new List<Recording>
            {
                new Recording { RecordingId = "d", VesselName = "Debris", VesselPersistentId = D.StationPid, IsDebris = true },
                new Recording { RecordingId = "s", VesselName = "Old Station", VesselPersistentId = D.StationPid, RecordedVesselGuid = D.StationGuid },
            };
            var result = new StationLockResult
            {
                State = StationLockState.NotMatched,
                HaveCandidate = true,
                Candidate = new StationMeetingCandidate { StationPid = D.StationPid, StationGuid = D.StationGuid },
            };
            Assert.Equal("Old Station", StationLoopCancel.ResolveStationName(result, committed));
            result.StationName = "Live Name";
            Assert.Equal("Live Name", StationLoopCancel.ResolveStationName(result, committed));
        }

        // catches: the Missions hover showing the generic "not aligned" explanation instead of
        // why the loop stopped.
        [Fact]
        public void NextLaunchTooltip_CancelReasonReplacesTheStateExplanation()
        {
            string reason = StationLoopCancel.FormatStandingReason("S", StationOrbitClass.Gone, -1);
            Assert.Equal(reason, MissionPresentation.BuildNextLaunchCellTooltip(
                MissionPresentation.NextLaunchTextNotAligned, "station orbit drifted", reason));
            Assert.Equal(MissionPresentation.NextLaunchTooltipNotAligned,
                MissionPresentation.BuildNextLaunchCellTooltip(MissionPresentation.NextLaunchTextNotAligned, null, null));
        }

        // --- The committed fixture (the LSD-1 host) ---

        // catches: the cancel misreading a real recorded station dock: the station as the save
        // holds it (returned by an undock, joined through the save's link row) keeps the loop;
        // the same station moved to another orbit past the limit cancels it.
        [Fact]
        public void BdockRelativeRecorded_SavedStationLoops_MovedStationCancels()
        {
            const string treeId = "55111233ca554938af70def7a82db7a5";
            const uint livePid = 3221171894u;
            const string liveGuid = "85ee72ccb9e04e6cb39113fd6f1b5bac";
            string dir = F.FixtureDir("bdock-relative-recorded");
            if (dir == null) { output.WriteLine("SKIP: bdock-relative-recorded fixture not found"); return; }

            ConfigNode root = ConfigNode.Load(Path.Combine(dir, "persistent.sfs"));
            var model = Parsek.Tests.Analyzer.SaveDirectoryLoader.Load(dir, _ => null);
            RecordingTree tree = model.Trees.FirstOrDefault(t => t != null && t.Id == treeId);
            Assert.NotNull(tree);
            ConfigNode treeNode = F.FindTreeNode(root, treeId);
            Assert.NotNull(treeNode);
            foreach (ConfigNode bpNode in treeNode.GetNodes("BRANCH_POINT"))
                tree.BranchPoints.Add(RecordingTree.LoadBranchPointFrom(bpNode));
            var committed = new List<Recording>(model.Recordings);
            VesselNameStore.Load(F.FindNodeWithChild(root, VesselNameStore.NodeName));

            var live = new F.Stations
            {
                Vessels = new List<TestLiveVessel> { TestLiveVessel.Of(livePid, liveGuid) },
            };
            StationLiveOrbit saved = F.SavedOrbit(root, livePid, liveGuid);
            saved.VesselName = "Fixture Station";
            live.Live[livePid] = saved;
            var mission = new Mission("fx", treeId, "BDock Loop")
            {
                LoopPlayback = true,
                LoopTimeUnit = LoopTimeUnit.Auto,
            };
            var missions = new List<Mission> { mission };

            GhostPlaybackLogic.LoopUnitSet asSaved = MissionLoopUnitBuilder.Build(
                missions, new[] { tree }, committed, 30.0, live);
            output.WriteLine("as saved: units=" + asSaved.Count + " " + string.Join(" | ", CancelLines()));
            Assert.True(asSaved.Count >= 1, "the station as the save holds it must keep the loop");
            Assert.Null(StationLoopCancel.StandingReason("fx"));

            StationLiveOrbit moved = saved;
            moved.Elements.semiMajorAxis += 20000.0;
            live.Live[livePid] = moved;
            clock += StationLoopCancel.MinMessageSpacingSeconds;
            GhostPlaybackLogic.LoopUnitSet afterMove = MissionLoopUnitBuilder.Build(
                missions, new[] { tree }, committed, 30.0, live);
            output.WriteLine("moved: units=" + afterMove.Count + " " + string.Join(" | ", CancelLines()));
            Assert.Equal(0, afterMove.Count);
            Assert.Single(screenMessages);
            Assert.Equal("Loop stopped: Fixture Station is no longer on the orbit BDock Loop was recorded to",
                screenMessages[0]);
            Assert.Contains("km from where the ships met", StationLoopCancel.StandingReason("fx"));

            live.Live[livePid] = saved;
            clock += StationLoopCancel.MinMessageSpacingSeconds;
            Assert.True(MissionLoopUnitBuilder.Build(missions, new[] { tree }, committed, 30.0, live).Count >= 1);
            Assert.Equal(2, screenMessages.Count);
            Assert.StartsWith("Loop resumed: Fixture Station", screenMessages[1]);
        }
    }
}
