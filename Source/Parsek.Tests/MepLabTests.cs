using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Orbital Material Science's MEP-825 lab (todo NEOS-PLATFORM-NOT-ON-REPLAYS): its platform and robot arm,
    /// from the module's state and clips to the ghost. The stand-in carries the member names of 0.10.0's
    /// <c>MEP_Module</c>; without a Unity animation only the state is read here.
    /// </summary>
    [Collection("Sequential")]
    public class MepLabTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string PartName = "NE.MEP";
        private static readonly double[] Seconds = { 4.875, 9.6666667, 4.5833335 };

        private readonly Planetarium previousPlanetarium;

        public MepLabTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // The mod's MEPLabStatus.
        public enum LabState { NOT_READY, READY, RUNNING, ERROR_ON_START, ERROR_ON_STOP, NONE }

        private sealed class LabStub : PartModule
        {
            public LabState MEPlabState;
        }

        private static float? Place(string state, int clip = -1, float speed = 1f)
            => MepLabArm.Place(state, c => c == clip ? speed : (float?)null);

        // ------------------------------------------------------------- where the arm goes

        [Fact]
        public void AStandingArm_IsWhereTheStateSays()
        {
            Assert.Equal(new float?[] { 0f, 0f, 1f, -1f, 2f, null }, new[]
            {
                Place("NOT_READY"), Place("READY"), Place("RUNNING"), Place("ERROR_ON_START"),
                Place("ERROR_ON_STOP"), Place("NONE"),
            });
            Assert.Null(MepLabArm.Place(null, null));
        }

        // Every playAnimation call of MEP_Module: the state is still the old one while the clip runs.
        [Theory]
        [InlineData("READY", 1, 1f, 1f)]            // the experiment starts
        [InlineData("RUNNING", 1, -1f, 0f)]         // it is brought back
        [InlineData("READY", 0, 1f, -1f)]           // it jams on the way out
        [InlineData("ERROR_ON_START", 0, -1f, 0f)]  // and is fixed
        [InlineData("RUNNING", 2, -1f, 2f)]         // it jams on the way back
        [InlineData("ERROR_ON_STOP", 2, 1f, 1f)]    // and is fixed
        public void AMovingArm_IsWhereItsClipEnds(string state, int clip, float speed, float place)
            => Assert.Equal(place, Place(state, clip, speed));

        // ------------------------------------------------------------- both recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AVisit_WritesThePlatformAndTheArm(bool background)
        {
            var lab = Module<LabStub>(MepLabArm.ModuleName);
            Vessel v = MakeVessel(PartName, lab);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1000.0);
            Assert.Empty(side.Events());

            void At(double ut, LabState state)
            {
                lab.MEPlabState = state;
                side.Poll(ut);
                side.Poll(ut + 2.0);
            }
            At(1010.0, LabState.READY);
            At(1020.0, LabState.RUNNING);
            // The old state for a frame after a clip has ended is no move.
            lab.MEPlabState = LabState.READY;
            side.Poll(1025.0);
            At(1025.1, LabState.RUNNING);
            At(1030.0, LabState.ERROR_ON_STOP);
            At(1040.0, LabState.RUNNING);
            At(1050.0, LabState.READY);
            At(1060.0, LabState.ERROR_ON_START);
            At(1070.0, LabState.READY);
            At(1080.0, LabState.NOT_READY);

            Assert.Equal(new[]
                {
                    (1010.0, PartEventType.DeployableExtended), (1080.0, PartEventType.DeployableRetracted),
                },
                side.Events().Where(e => e.eventType != PartEventType.ModulePoseSet).Select(e => (e.ut, e.eventType)));
            Assert.Equal(new[] { (1020.0, 1f), (1030.0, 2f), (1040.0, 1f), (1050.0, 0f), (1060.0, -1f), (1070.0, 0f) },
                side.Events().Where(e => e.eventType == PartEventType.ModulePoseSet).Select(e => (e.ut, e.value)));
        }

        [Fact]
        public void TheClipsAreTheRowsOwn_SoThePlatformHasADeployState()
            => Assert.False(ModPartModulePoll.IsOneWay(
                ModPartModuleTable.RowsOf(MepLabArm.ModuleName)[0], Module<LabStub>(MepLabArm.ModuleName)));

        // The state, and with it the start snapshot, is still the old one while a clip runs.
        [Theory]
        [InlineData(LabState.RUNNING, 0f, 1f)]          // on its way home
        [InlineData(LabState.READY, 1f, 0f)]            // on its way out
        [InlineData(LabState.ERROR_ON_START, 0f, -1f)]  // being repaired
        public void ARecordingThatStartsWhileTheArmMoves_WritesWhereItGoes(LabState state, float goal, float seeded)
        {
            var lab = Module<LabStub>(MepLabArm.ModuleName);
            lab.MEPlabState = state;
            ModPartModuleEntry entry = ModPartModulePoll.Cache(MakeVessel(PartName, lab), "Recorder")
                .Single(e => e.row.family == ModPartStateFamily.Pose);
            entry.poses[0].readState = () => goal;
            var targets = new Dictionary<ulong, float>();
            ModPartPoses.Seed(entry, Pid, targets);
            Assert.Equal(seeded, targets.Values.DefaultIfEmpty(0f).Single());

            PartEvent? Poll(double ut) => ModPartPoses.PollTarget(entry.poses[0], lab, Pid, PartName, targets, ut);
            Assert.Null(Poll(1000.0));
            PartEvent written = Poll(1001.5).Value;
            Assert.Equal((1000.0, goal), (written.ut, written.value));
        }

        [Fact]
        public void ARecordingThatStartsWhileThePlatformFolds_StartsWithItOut()
        {
            var lab = Module<LabStub>(MepLabArm.ModuleName);
            lab.MEPlabState = LabState.READY;
            ModPartModuleEntry entry = ModPartModulePoll.Cache(MakeVessel(PartName, lab), "Recorder")
                .Single(e => e.row.family == ModPartStateFamily.Deploy);
            entry.sharedClipSpeed = () => -1f;
            Assert.Equal((ModPartStateRead.On, ModPartStateRead.Off), (entry.ReadSeedState(), entry.ReadState()));
        }

        // ------------------------------------------------------------- the saved craft

        [Theory]
        [InlineData("NOT_READY", false, 0f)]
        [InlineData("READY", true, 0f)]
        [InlineData("RUNNING", true, 1f)]
        [InlineData("ERROR_ON_START", true, -1f)]
        [InlineData("ERROR_ON_STOP", true, 2f)]
        public void TheSnapshot_GivesBoth_FromTheKeyTheModuleSaves(string state, bool platform, float arm)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", PartName);
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", MepLabArm.ModuleName);
            module.AddValue("Mep_State", state);
            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(part);
            Assert.Equal(platform, baseline.animateGenericDeployed);
            Assert.Equal(new KeyValuePair<int, float>(0, arm), Assert.Single(baseline.modPoseTargets));
            Assert.Equal(new[] { "Mep_State" }, StandingShipPose.KeysOf(
                Module<LabStub>(MepLabArm.ModuleName), MepLabArm.ModuleName, new[] { MepLabArm.ModuleName }));
        }

        // ------------------------------------------------------------- the ghost

        [Fact]
        public void TheLine_IsMeasuredInTheClipsOwnSeconds()
        {
            Assert.Equal(new[] { -4.875, 0.0, 9.6666667, 14.2500002 },
                new[] { -1.0, 0.0, 1.0, 2.0 }.Select(p => Math.Round(MepLabArm.SecondsAt(p, Seconds), 7)));
            (int, double) At(double at)
            {
                int clip = MepLabArm.ClipAt(at, Seconds, out double position);
                return (clip, Math.Round(position, 6));
            }
            Assert.Equal((0, 1.0), At(-4.875));
            Assert.Equal((0, 0.2), At(-0.975));
            Assert.Equal((1, 0.0), At(0.0));
            Assert.Equal((1, 1.0), At(9.6666667));
            // The jam on the way back is the end of its clip run backwards.
            Assert.Equal((2, 0.5), At(9.6666667 + 4.5833335 / 2.0));
            Assert.Equal((2, 0.0), At(20.0));
        }

        private static ModPoseGhostInfo Arm() => new ModPoseGhostInfo
        {
            partPersistentId = Pid, armClips = new[] { Clip(), Clip(), Clip() }, armSeconds = Seconds,
        };

        private static ModClipGhostInfo Clip() => new ModClipGhostInfo { kind = ModClipKind.Held };

        private static GhostPlaybackState StateWith(ModPoseGhostInfo p) => new GhostPlaybackState
        {
            vesselName = "Lab",
            synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = new List<ModPoseGhostInfo> { p } },
        };

        private static PartEvent Evt(double ut, float place) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, partName = PartName, eventType = PartEventType.ModulePoseSet, value = place,
        };

        [Fact]
        public void TheGhostsArm_TakesAsLongAsItsClips()
        {
            ModPoseGhostInfo p = Arm();
            GhostPlaybackState state = StateWith(p);
            GhostPartEventOutcome Apply(double ut, float place) => GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(ut, place), 10.0);
            double At(double ut) => Math.Round(GhostPlaybackLogic.ModPoseShownAt(p, ut), 4);

            Assert.Equal(GhostPartEventOutcome.Applied, Apply(20.0, 1f));
            Assert.Equal(new[] { 0.0, 5.0, 9.6667, 9.6667 }, new[] { At(20.0), At(25.0), At(30.0), At(900.0) });
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, Apply(40.0, 1f));
            Apply(50.0, 2f);
            Assert.Equal(new[] { 10.6667, 14.25 }, new[] { At(51.0), At(55.0) });
            Apply(60.0, 1f);
            Assert.Equal(9.6667, At(65.0));
            Apply(70.0, 0f);
            Assert.Equal(new[] { 8.6667, 0.0 }, new[] { At(71.0), At(80.0) });
            Apply(90.0, -1f);
            Assert.Equal(new[] { -1.0, -4.875 }, new[] { At(91.0), At(95.0) });
        }

        [Fact]
        public void TheSnapshotsArm_StandsAtItsPlace_AndARestartGoesBackThere()
        {
            ModPoseGhostInfo p = Arm();
            GhostPlaybackState state = StateWith(p);
            Assert.Equal(1, GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, new SnapshotPartBaseline
            {
                modPoseTargets = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(0, 2f) },
            }));
            Assert.Equal(14.25, p.writtenValue, 4);
            // The jam does not move the sample rack, which stands out: the way out is posed at its end first.
            Assert.Equal((1.0, 0.0), (p.armClips[1].writtenPosition, Math.Round(p.armClips[2].writtenPosition, 4)));
            GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(100.0, 1f), 50.0);
            Assert.Equal(9.6667, GhostPlaybackLogic.ModPoseShownAt(p, 200.0), 4);
            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.Equal(14.25, GhostPlaybackLogic.ModPoseShownAt(p, 60.0), 4);
        }
    }
}
