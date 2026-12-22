using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo BG-ONRAILS-ORBIT-LOST-AFTER-LOAD: a recorder rebuilt over a restored tree gives every
    /// background member a minimal on-rails state with no open orbit segment, and a member whose
    /// vessel is already on rails gets no go-on-rails event to open one. The attach now opens it
    /// from the recording's own last recorded UT, so the on-rails span is covered and the later
    /// go-off-rails closes it into a checkpoint section.
    /// </summary>
    [Collection("Sequential")]
    public class RestoredOnRailsMemberSeedTests : IDisposable
    {
        private const uint Pid = 1780168214u;
        private const string RecId = "rec_mothership";
        private const double LastRecordedUT = 3399384.7;
        private const double LoadUT = 3399410.0;
        private const double OffRailsUT = 3402683.6;

        private readonly List<string> logLines = new List<string>();

        public RestoredOnRailsMemberSeedTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- the pure decision ----

        [Fact]
        public void Decide_PackedOrbitingMember_OpensAtTheLastRecordedUT()
        {
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                OrbitingFacts("Mun"), true, LastRecordedUT, "Mun", LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.OpenOrbit, d.Kind);
            Assert.Equal(LastRecordedUT, d.SegmentStartUT);
            Assert.Equal("last-recorded", d.Reason);
            Assert.False(d.PackedInsideAtmosphere);
        }

        [Fact]
        public void Decide_LoadedButPackedMember_AlsoOpens()
        {
            BackgroundRecorder.RestoredMemberVesselFacts facts = OrbitingFacts("Mun");
            facts.Loaded = true;
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                facts, true, LastRecordedUT, "Mun", LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.OpenOrbit, d.Kind);
            Assert.Equal(LastRecordedUT, d.SegmentStartUT);
        }

        [Fact]
        public void Decide_NoVessel_KeepsMinimal()
        {
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                null, true, LastRecordedUT, "Mun", LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.KeepMinimalNoVessel, d.Kind);
            Assert.True(double.IsNaN(d.SegmentStartUT));
        }

        [Fact]
        public void Decide_VesselInPhysics_KeepsMinimal()
        {
            BackgroundRecorder.RestoredMemberVesselFacts facts = OrbitingFacts("Mun");
            facts.Loaded = true;
            facts.Packed = false;
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                facts, true, LastRecordedUT, "Mun", LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.KeepMinimalInPhysics, d.Kind);
        }

        [Fact]
        public void Decide_LandedMember_KeepsMinimal()
        {
            BackgroundRecorder.RestoredMemberVesselFacts facts = OrbitingFacts("Mun");
            facts.IsLanded = true;
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                facts, true, LastRecordedUT, "Mun", LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.KeepMinimalLanded, d.Kind);
        }

        [Fact]
        public void Decide_NoOrbitOrPadInsideAtmosphere_KeepsMinimal()
        {
            BackgroundRecorder.RestoredMemberVesselFacts noOrbit = OrbitingFacts("Mun");
            noOrbit.HasOrbit = false;
            BackgroundRecorder.RestoredMemberVesselFacts pad = OrbitingFacts("Kerbin");
            pad.IsPrelaunch = true;
            pad.InsideAtmosphere = true;

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.KeepMinimalNoOrbit,
                BackgroundRecorder.DecideRestoredOnRailsSeed(noOrbit, true, LastRecordedUT, "Mun", LoadUT).Kind);
            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.KeepMinimalNoOrbit,
                BackgroundRecorder.DecideRestoredOnRailsSeed(pad, true, LastRecordedUT, "Kerbin", LoadUT).Kind);
        }

        [Fact]
        public void Decide_RecordingRunsPastTheClock_KeepsMinimal()
        {
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                OrbitingFacts("Mun"), true, LoadUT + 10.0, "Mun", LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.KeepMinimalRecordedPastNow, d.Kind);
        }

        [Fact]
        public void Decide_NoClock_KeepsMinimal()
        {
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                OrbitingFacts("Mun"), true, LastRecordedUT, "Mun", double.NaN);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.KeepMinimalNoClock, d.Kind);
        }

        [Fact]
        public void Decide_BodyChangedSinceTheLastSample_OpensAtTheClock()
        {
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                OrbitingFacts("Mun"), true, LastRecordedUT, "Kerbin", LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.OpenOrbit, d.Kind);
            Assert.Equal(LoadUT, d.SegmentStartUT);
            Assert.Equal("body-changed", d.Reason);
        }

        [Fact]
        public void Decide_NoRecordedData_OpensAtTheClock()
        {
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                OrbitingFacts("Mun"), false, double.NaN, null, LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.OpenOrbit, d.Kind);
            Assert.Equal(LoadUT, d.SegmentStartUT);
            Assert.Equal("no-recorded-data", d.Reason);
        }

        [Fact]
        public void Decide_PackedInsideTheAtmosphere_OpensTheAtmosphereConic()
        {
            BackgroundRecorder.RestoredMemberVesselFacts facts = OrbitingFacts("Kerbin");
            facts.InsideAtmosphere = true;
            BackgroundRecorder.RestoredOnRailsSeedDecision d = BackgroundRecorder.DecideRestoredOnRailsSeed(
                facts, true, LastRecordedUT, "Kerbin", LoadUT);

            Assert.Equal(BackgroundRecorder.RestoredOnRailsSeedKind.OpenOrbit, d.Kind);
            Assert.True(d.PackedInsideAtmosphere);
        }

        // ---- the last recorded UT ----

        [Fact]
        public void LastRecordedUT_TakesTheLatestRecordedDataAndIgnoresPredictedSegments()
        {
            Recording rec = MemberRecording();
            rec.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Mun", startUT = 3399000.0, endUT = 3399100.0, semiMajorAxis = 230000.0
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin", startUT = 3399400.0, endUT = 3500000.0, semiMajorAxis = 700000.0,
                isPredicted = true
            });

            Assert.True(BackgroundRecorder.TryResolveLastRecordedUT(rec, out double ut, out string body));
            Assert.Equal(LastRecordedUT, ut);
            Assert.Equal("Mun", body);
        }

        [Fact]
        public void LastRecordedUT_ACheckpointSectionAfterThePointsWins()
        {
            Recording rec = MemberRecording();
            var checkpoint = new OrbitSegment
            {
                bodyName = "Mun", startUT = LastRecordedUT, endUT = LastRecordedUT + 50.0,
                semiMajorAxis = 230000.0
            };
            rec.TrackSections.Add(OrbitSegmentCheckpointBridge.BuildClosedCheckpointSection(checkpoint));

            Assert.True(BackgroundRecorder.TryResolveLastRecordedUT(rec, out double ut, out string body));
            Assert.Equal(LastRecordedUT + 50.0, ut);
            Assert.Equal("Mun", body);
        }

        [Fact]
        public void LastRecordedUT_EmptyRecording_False()
        {
            Assert.False(BackgroundRecorder.TryResolveLastRecordedUT(
                new Recording { RecordingId = "empty" }, out _, out _));
        }

        // ---- the restore pass over a recorder ----

        [Fact]
        public void RestoredPackedOrbitingMember_GetsAnOpenSegment_AndGoOffRailsClosesItIntoACheckpoint()
        {
            Recording rec = MemberRecording();
            var bg = new BackgroundRecorder(TreeWith(rec));
            Assert.False(bg.GetOnRailsHasOpenSegment(Pid));
            var builtAt = new List<double>();

            int opened = bg.OpenOrbitSegmentsForRestoredOnRailsMembers(
                pid => pid == Pid ? OrbitingFacts("Mun") : (BackgroundRecorder.RestoredMemberVesselFacts?)null,
                (pid, recordingId, startUT) =>
                {
                    builtAt.Add(startUT);
                    return MunSegment(startUT);
                },
                LoadUT,
                "RestoreActiveTreeFromPending");

            Assert.Equal(1, opened);
            Assert.Equal(new[] { LastRecordedUT }, builtAt);
            Assert.True(bg.GetOnRailsHasOpenSegment(Pid));
            Assert.False(bg.GetOnRailsPackedInsideAtmosphereForTesting(Pid));
            string line = Assert.Single(logLines, l => l.Contains("Restored on-rails member: orbit segment opened"));
            Assert.Contains("[Parsek][INFO][BgRecorder]", line);
            Assert.Contains("pid=" + Pid, line);
            Assert.Contains("rec=" + RecId, line);
            Assert.Contains("startUT=3399384.70", line);
            Assert.Contains("start=last-recorded", line);
            Assert.Contains(logLines, l => l.Contains("Restored on-rails members: reason=RestoreActiveTreeFromPending")
                && l.Contains("opened=1 keptMinimal=0 skipped=0"));

            Assert.True(bg.EndOnRailsStateForGoOffRails(Pid, OffRailsUT));

            TrackSection checkpointSection = Assert.Single(rec.TrackSections,
                s => s.referenceFrame == ReferenceFrame.OrbitalCheckpoint);
            Assert.Equal(LastRecordedUT, checkpointSection.startUT);
            Assert.Equal(OffRailsUT, checkpointSection.endUT);
            Assert.Equal(SegmentEnvironment.ExoBallistic, checkpointSection.environment);
            Assert.Contains(rec.OrbitSegments, s => s.startUT == LastRecordedUT && s.endUT == OffRailsUT);
        }

        [Fact]
        public void WithoutThePass_GoOffRailsClosesNothing()
        {
            // The defect the pass fixes: the constructor's minimal state carries no segment.
            Recording rec = MemberRecording();
            var bg = new BackgroundRecorder(TreeWith(rec));

            Assert.True(bg.EndOnRailsStateForGoOffRails(Pid, OffRailsUT));

            Assert.DoesNotContain(rec.TrackSections, s => s.referenceFrame == ReferenceFrame.OrbitalCheckpoint);
            Assert.Empty(rec.OrbitSegments);
        }

        [Fact]
        public void RestorePass_KeepsMinimalForMissingVesselAndSkipsEndedOrOpenMembers()
        {
            Recording gone = MemberRecording("rec_gone", 101);
            Recording ended = MemberRecording("rec_ended", 102);
            ended.TerminalStateValue = TerminalState.Orbiting;
            Recording open = MemberRecording("rec_open", 103);
            Recording landed = MemberRecording("rec_landed", 104);
            RecordingTree tree = TreeWith(gone, ended, open, landed);
            var bg = new BackgroundRecorder(tree);
            bg.InjectOpenOrbitSegmentForTesting(103, MunSegment(3399000.0).Value);
            var facts = new Dictionary<uint, BackgroundRecorder.RestoredMemberVesselFacts>
            {
                [102] = OrbitingFacts("Mun"),
                [103] = OrbitingFacts("Mun"),
                [104] = LandedFacts(),
            };
            int builds = 0;

            int opened = bg.OpenOrbitSegmentsForRestoredOnRailsMembers(
                pid => facts.TryGetValue(pid, out var f) ? f : (BackgroundRecorder.RestoredMemberVesselFacts?)null,
                (pid, recordingId, startUT) =>
                {
                    builds++;
                    return MunSegment(startUT);
                },
                LoadUT,
                "unit");

            Assert.Equal(0, opened);
            Assert.Equal(0, builds);
            Assert.False(bg.GetOnRailsHasOpenSegment(101));
            Assert.False(bg.GetOnRailsHasOpenSegment(104));
            Assert.True(bg.GetOnRailsHasOpenSegment(103));
            Assert.Contains(logLines, l => l.Contains("kept minimal: pid=101") && l.Contains("decision=no-vessel"));
            Assert.Contains(logLines, l => l.Contains("kept minimal: pid=104") && l.Contains("decision=landed"));
            Assert.Contains(logLines, l => l.Contains("Restored on-rails members: reason=unit")
                && l.Contains("opened=0 keptMinimal=2 skipped=2"));
        }

        [Fact]
        public void EnsureBackgroundRecorderAttached_OpensRestoredSegmentsAfterTheMissingMemberCheck()
        {
            string src = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek")));
            int attach = src.IndexOf("internal void EnsureBackgroundRecorderAttached(", StringComparison.Ordinal);
            Assert.True(attach >= 0);
            int end = src.IndexOf("void OnVesselSituationChange(", attach, StringComparison.Ordinal);
            string body = System.Text.RegularExpressions.Regex.Replace(
                src.Substring(attach, end - attach), @"//[^\r\n]*", "");
            int close = body.IndexOf("CloseMissingBackgroundMembersAtLoad(", StringComparison.Ordinal);
            int open = body.IndexOf("OpenOrbitSegmentsForRestoredOnRailsMembers(", StringComparison.Ordinal);
            Assert.True(close >= 0, "the missing-member check must stay in the attach");
            Assert.True(open > close, "the restored on-rails pass must follow the missing-member check");
        }

        // ---- fixtures ----

        private static BackgroundRecorder.RestoredMemberVesselFacts OrbitingFacts(string body)
        {
            return new BackgroundRecorder.RestoredMemberVesselFacts
            {
                Loaded = false,
                Packed = true,
                HasOrbit = true,
                BodyName = body
            };
        }

        private static BackgroundRecorder.RestoredMemberVesselFacts LandedFacts()
        {
            return new BackgroundRecorder.RestoredMemberVesselFacts
            {
                Loaded = false,
                Packed = true,
                IsLanded = true,
                HasOrbit = true,
                BodyName = "Mun"
            };
        }

        private static OrbitSegment? MunSegment(double startUT)
        {
            return new OrbitSegment
            {
                bodyName = "Mun",
                startUT = startUT,
                semiMajorAxis = 230000.0,
                eccentricity = 0.001,
                inclination = 2.0,
                epoch = startUT
            };
        }

        private static Recording MemberRecording(string recId = RecId, uint pid = Pid)
        {
            var rec = new Recording
            {
                RecordingId = recId,
                VesselName = "Minmus 8 - CL2",
                VesselPersistentId = pid
            };
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i < 3; i++)
            {
                var point = new TrajectoryPoint
                {
                    ut = LastRecordedUT - 2.0 * (2 - i),
                    latitude = 0.0,
                    longitude = 85.5,
                    altitude = 30000.0,
                    bodyName = "Mun"
                };
                frames.Add(point);
                rec.Points.Add(point);
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = frames[0].ut,
                endUT = LastRecordedUT,
                frames = frames,
                checkpoints = new List<OrbitSegment>()
            });
            return rec;
        }

        private static RecordingTree TreeWith(params Recording[] recordings)
        {
            var tree = new RecordingTree { Id = "tree-bg-onrails", TreeName = "BG on rails" };
            foreach (Recording rec in recordings)
            {
                tree.Recordings[rec.RecordingId] = rec;
                tree.BackgroundMap[rec.VesselPersistentId] = rec.RecordingId;
            }
            return tree;
        }
    }
}
