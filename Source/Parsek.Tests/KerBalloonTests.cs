using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;
using static Parsek.Tests.ModPartModuleTests;

namespace Parsek.Tests
{
    /// <summary>
    /// KerBalloons' balloon (todo KERBALLOONS-SUPPORT), from its flags to the ghost's fill. The stand-in
    /// carries the member names and the behaviour of KerBalloons 0.6.0.1's <c>ModuleKerBalloon</c>.
    /// </summary>
    [Collection("Sequential")]
    public class KerBalloonTests : IDisposable
    {
        private const uint Pid = 100000u;
        private const string PartName = "universalBalloonHP";

        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium previousPlanetarium;

        public KerBalloonTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            previousPlanetarium = InstallPlanetarium(1000.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = previousPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class BalloonStub : PartModule
        {
            public bool isInflating, hasInflated, isInflated, isDeflating, hasBurst;
            public float scaleInc, minAtmoPressure = 5f, maxAtmoPressure = 102f, minScale = 1f, maxScale = 5f;
            public string CFGballoonObject = "Balloon", CFGropeObject = "Rope14.2";
        }

        private sealed class RenamedStub : PartModule
        {
            public bool isInflating, hasInflated, isInflated, isDeflating;
            public string CFGballoonObject = "Balloon";
        }

        private static BalloonStub Balloon()
        {
            var stub = Module<BalloonStub>(KerBalloonModule.ModuleName);
            // The support builds modules without running their initializers.
            stub.minAtmoPressure = 5f;
            stub.maxAtmoPressure = 102f;
            stub.minScale = 1f;
            stub.maxScale = 5f;
            stub.CFGballoonObject = "Balloon";
            return stub;
        }

        private static PartEvent Evt(double ut, float value) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, partName = PartName, eventType = PartEventType.ModulePoseSet, value = value,
        };

        private static float? State(bool inflated = false, bool inflating = false, bool had = false,
            bool deflating = false, bool burst = false)
        {
            string[] flags = { inflated.ToString(), inflating.ToString(), had.ToString(), deflating.ToString(), burst.ToString() };
            return KerBalloonModule.State(i => flags[i]);
        }

        // ------------------------------------------------------------- the module's own rules

        [Fact]
        public void TheFlags_ReadAsOneState()
        {
            Assert.Equal(KerBalloonModule.Packed, State());
            Assert.Equal(KerBalloonModule.Inflated, State(inflating: true));
            Assert.Equal(KerBalloonModule.Inflated, State(inflated: true, had: true));
            Assert.Equal(KerBalloonModule.Gone, State(had: true, deflating: true));
            Assert.Equal(KerBalloonModule.Gone, State(had: true));
            // The tick it bursts the module still calls it inflated.
            Assert.Equal(KerBalloonModule.Gone, State(inflated: true, had: true, burst: true));
            // The inflate action on one let out before sets the flag, and nothing fills.
            Assert.Equal(KerBalloonModule.Gone, State(inflating: true, had: true));
            Assert.Null(KerBalloonModule.State(i => i == 3 ? null : "False"));
            Assert.Null(KerBalloonModule.State(i => i == 4 ? "maybe" : "False"));
        }

        // BalloonProperties.getScale for the standard small balloon of Kerbin (5 to 102 kPa, 1 to 5).
        [Theory]
        [InlineData(101.325, 1.0124)]
        [InlineData(50.0, 2.2491)]
        [InlineData(5.0, 5.0)]
        [InlineData(double.NaN, 1.0)]
        public void TheSize_FollowsThePressure(double pressure, double expected)
            => Assert.Equal(expected, KerBalloonModule.FullScale(pressure, 5.0, 102.0, 1.0, 5.0), 3);

        [Fact]
        public void ASizeWithoutAPressureRange_IsTheSmallest()
            => Assert.Equal(1.0, KerBalloonModule.FullScale(50.0, 0.0, 0.0, 1.0, 5.0));

        [Theory]
        [InlineData(0.44, 2.44f)]
        [InlineData(3.0, 2.99f)]
        [InlineData(-1.0, 2f)]
        [InlineData(double.NaN, 2f)]
        public void TheEventOfOneLetOut_CarriesItsShare_AndStaysGone(double share, float value)
        {
            Assert.Equal((double)value, KerBalloonModule.GoneFrom(share), 4);
            Assert.Equal(KerBalloonModule.Gone, KerBalloonModule.StateOf(KerBalloonModule.GoneFrom(share)));
            Assert.Equal(value - 2.0, KerBalloonModule.ShareOf(KerBalloonModule.GoneFrom(share)), 4);
        }

        // ------------------------------------------------------------- both recorders

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFlight_WritesOneEventPerChange(bool background)
        {
            BalloonStub b = Balloon();
            Vessel v = MakeVessel(PartName, b);
            Side side = background ? BackgroundSide(v) : ActiveSide(v);
            side.Poll(1000.0);
            Assert.Empty(side.Events());

            b.isInflating = true;
            side.Poll(1010.0);
            b.isInflating = false;
            b.isInflated = b.hasInflated = true;
            side.Poll(1014.0);
            side.Poll(1500.0);
            b.hasBurst = true;
            side.Poll(1600.0);
            b.isInflated = false;
            side.Poll(1600.1);
            // A kerbal packs it again.
            b.hasBurst = b.hasInflated = false;
            side.Poll(1700.0);
            Assert.Equal(new[] { (1010.0, 1f), (1600.0, 2f), (1700.0, 0f) }, side.Events().Select(e => (e.ut, e.value)));
            Assert.All(side.Events(), e => Assert.Equal(
                (PartEventType.ModulePoseSet, Pid, 0), (e.eventType, e.partPersistentId, e.moduleIndex)));
        }

        // Filled on the ground to 1.01, let out where a full one is 2.25: it goes on from the 1.01.
        [Fact]
        public void ABalloonLetOut_WritesTheShareItsModuleGoesOnFrom_AndABurstNone()
        {
            BalloonStub b = Balloon();
            b.hasInflated = b.isDeflating = true;
            b.scaleInc = 1.0124f;
            PartEvent evt = KerBalloonModule.WithDeflateShare(Evt(10.0, KerBalloonModule.Gone), b, _ => 50.0);
            Assert.Equal(2.45, (double)evt.value, 2);
            Assert.Contains(logLines, l => l.Contains("[Recorder]") && l.Contains("KerBalloon let out") && l.Contains("share=0.45"));

            Assert.Equal(1f, KerBalloonModule.WithDeflateShare(Evt(10.0, 1f), b, _ => 50.0).value);
            // After a load the module's counter is empty, and it is gone at once.
            b.scaleInc = 0f;
            Assert.Equal(2f, KerBalloonModule.WithDeflateShare(Evt(10.0, 2f), b, _ => 50.0).value);
            b.scaleInc = 1f;
            b.isDeflating = false;
            b.hasBurst = true;
            Assert.Equal(2f, KerBalloonModule.WithDeflateShare(Evt(10.0, 2f), b, _ => 50.0).value);
        }

        [Fact]
        public void AModuleOfAnotherShape_IsLeftOutWithOneLine()
        {
            var renamed = Module<RenamedStub>(KerBalloonModule.ModuleName);
            renamed.CFGballoonObject = "Balloon";
            Assert.Null(ModPartModulePoll.Cache(MakeVessel(PartName, renamed), "Recorder"));
            Assert.Single(logLines, l => l.Contains("[WARN][Recorder]") && l.Contains("has no hasBurst"));
        }

        [Fact]
        public void ARecordingThatStartsWithItOut_SeedsTheState()
        {
            BalloonStub b = Balloon();
            Part part = MakeVessel(PartName, b).parts[0];
            var sets = new PartTrackingSets();
            ModPartModulePoll.SeedPart(part, sets, "Recorder");
            Assert.Empty(sets.modPoseTargets);
            b.isInflated = b.hasInflated = true;
            ModPartModulePoll.SeedPart(part, sets, "Recorder");
            Assert.Equal(KerBalloonModule.Inflated, Assert.Single(sets.modPoseTargets).Value);
        }

        // ------------------------------------------------------------- the saved craft

        private static ConfigNode Saved(params (string key, string value)[] values)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", PartName);
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", KerBalloonModule.ModuleName);
            foreach (string flag in KerBalloonModule.StateFields)
                module.AddValue(flag, values.Any(v => v.key == flag) ? "True" : "False");
            foreach ((string key, string value) in values)
                if (!module.HasValue(key)) module.AddValue(key, value);
            return part;
        }

        [Fact]
        public void TheSnapshot_GivesTheState()
        {
            float Read(params (string, string)[] values)
                => Assert.Single(GhostVisualBuilder.TryParseSnapshotPartBaseline(Saved(values)).modPoseTargets).Value;
            Assert.Equal(0f, Read());
            Assert.Equal(1f, Read(("isInflated", "True"), ("hasInflated", "True")));
            Assert.Equal(2f, Read(("hasInflated", "True")));
        }

        [Fact]
        public void TheCraftsNamesAndNumbers_GoBeforeThePartConfigs()
        {
            BalloonStub prefab = Balloon();
            prefab.CFGropeObject = "Rope14.2";
            ConfigNode saved = Saved(("CFGropeObject", "Rope"), ("maxAtmoPressure", "7.3")).GetNode("MODULE");
            Assert.Equal("Rope", GhostVisualBuilder.KerBalloonText(prefab, saved, "CFGropeObject"));
            Assert.Equal("Rope14.2", GhostVisualBuilder.KerBalloonText(prefab, null, "CFGropeObject"));
            Assert.Equal(7.3, GhostVisualBuilder.KerBalloonNumber(prefab, saved, "maxAtmoPressure", 0.0), 4);
            Assert.Equal(5.0, GhostVisualBuilder.KerBalloonNumber(prefab, saved, "minAtmoPressure", 0.0), 4);
            Assert.Equal(1.0, GhostVisualBuilder.KerBalloonNumber(prefab, saved, "noSuchNumber", 1.0), 4);
        }

        // ------------------------------------------------------------- the ghost

        private static ModPoseGhostInfo Info()
            => new ModPoseGhostInfo { partPersistentId = Pid, ordinal = 0, balloon = new KerBalloonGhost() };

        private static GhostPlaybackState StateWith(ModPoseGhostInfo p) => new GhostPlaybackState
        {
            vesselName = "Montgolfier",
            synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modPoses = new List<ModPoseGhostInfo> { p } },
        };

        [Fact]
        public void TheGhost_FillsInFourSeconds_AndEmptiesFromItsShare()
        {
            ModPoseGhostInfo p = Info();
            GhostPlaybackState state = StateWith(p);
            GhostPartEventOutcome Apply(double ut, float value)
                => GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(ut, value), 10.0);
            double Fill(double ut) => GhostPlaybackLogic.KerBalloonFillAt(p, ut);

            Assert.Equal(0.0, Fill(15.0));
            Assert.Equal(GhostPartEventOutcome.Applied, Apply(20.0, 1f));
            Assert.Equal(new[] { 0.0, 0.25, 1.0, 1.0 }, new[] { Fill(20.0), Fill(21.0), Fill(24.0), Fill(900.0) });
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, Apply(30.0, 1f));
            Assert.Equal(1.0, Fill(30.0));

            Assert.Equal(GhostPartEventOutcome.Applied, Apply(40.0, 2.5f));
            Assert.Equal(0.5, Fill(40.0), 6);
            Assert.Equal(0.25, Fill(40.5), 6);
            Assert.Equal(0.0, Fill(41.0), 6);
            // The same state again, without its share: a seed at a cut of the recording.
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, Apply(40.2, 2f));

            Apply(50.0, 0f);
            Apply(60.0, 1f);
            Apply(70.0, 2f);
            Assert.Equal(0.0, Fill(70.0));
        }

        [Fact]
        public void AnEventAtTheStartOfTheReplay_IsAState()
        {
            ModPoseGhostInfo p = Info();
            GhostPlaybackState state = StateWith(p);
            GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(10.0, 1f), 10.0);
            Assert.Equal(1.0, GhostPlaybackLogic.KerBalloonFillAt(p, 10.0));
            GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(10.0, 2.7f), 10.0);
            Assert.Equal(0.0, GhostPlaybackLogic.KerBalloonFillAt(p, 10.0));
        }

        [Fact]
        public void ARestartedReplay_GoesBackToTheSnapshotsState()
        {
            ModPoseGhostInfo p = Info();
            GhostPlaybackState state = StateWith(p);
            Assert.Equal(1, GhostPlaybackLogic.ApplyModPoseBaseline(state, Pid, new SnapshotPartBaseline
            {
                modPoseTargets = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(0, 1f) },
            }));
            Assert.Equal((1.0, 1.0), (p.writtenValue, GhostPlaybackLogic.KerBalloonFillAt(p, 500.0)));
            GhostPlaybackLogic.ApplyModPoseEvent(state, Evt(100.0, 2f), 50.0);
            GhostPlaybackLogic.UpdateKerBalloons(state, 100.0);
            Assert.Equal((2.0, 0.0), (p.writtenValue, GhostPlaybackLogic.KerBalloonFillAt(p, 100.0)));
            GhostPlaybackLogic.RestartModPartMotion(state);
            Assert.Equal((1.0, 1.0), (p.writtenValue, GhostPlaybackLogic.KerBalloonFillAt(p, 60.0)));
        }

        // The size and planet choices of the part change no look the builder does not read.
        [Fact]
        public void TheBalloonsSizeRules_AreKnownToLookLikeNothing()
            => Assert.Contains(KerBalloonModule.ModuleName, GhostB9Subtypes.LooklessModules);
    }
}
