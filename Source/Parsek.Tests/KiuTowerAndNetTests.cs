using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The KIU Pack's CZ-10B launch tower and the recovery ship with a booster in its net (todo
    /// KIU-PACK-SUPPORT): the chosen height, the arms' and the net's motion, and what hangs in the
    /// cables. The nodes are written here; none of the pack's files is copied.
    /// </summary>
    [Collection("Sequential")]
    public class KiuTowerAndNetTests : IDisposable
    {
        private const uint Pid = 7;


        public KiuTowerAndNetTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Module(string name, string values = "")
        {
            var node = new ConfigNode("MODULE");
            node.AddValue("name", name);
            foreach (string pair in values.Split('|'))
            {
                int at = pair.IndexOf('=');
                if (at > 0) node.AddValue(pair.Substring(0, at), pair.Substring(at + 1));
            }
            return node;
        }

        private static ConfigNode Part(uint pid, int parent, params ConfigNode[] modules)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "p");
            part.AddValue("persistentId", pid.ToString());
            part.AddValue("parent", parent.ToString());
            foreach (ConfigNode module in modules) part.AddNode(module);
            return part;
        }

        // ----- height -----

        private const string Tower = "CZ10BLaunchErector", Net = "LHZNetController";

        private static ExtensibleMastPlan Mast(string module, string config, string saved, params string[] others)
            => GhostExtensibleMast.Resolve(
                Part(0, 0, others.Select(o => Module(o)).Concat(new[] { Module(module, config) }).ToArray()),
                saved == null ? null : Part(1, 0, Module(module, saved)));

        [Fact]
        public void ATallTower_IsFilledWithWholeBays_AndOneRemainder()
        {
            ExtensibleMastPlan plan = Mast(Tower, "heightSegments=2|heightSegmentLength=0.5|modelHeightSegments=2", "heightSegments=15");
            Assert.Equal(15, plan.Segments);
            Assert.Equal(6.5f, plan.UpperRise);
            Assert.Equal(new[] { "HeightBayTemplate:0", "HeightBayTemplate:3", "HeightRemainder3:6" },
                plan.Copies.Select(c => c.Key + ":" + c.Value));
            Assert.Equal(6, plan.Templates.Distinct().Count());
        }

        [Theory]
        [InlineData("", null, 2, 0f, "HeightRemainder2:0")]
        [InlineData("", "heightSegments=0", 0, -1f, "")]
        [InlineData("", "heightSegments=1", 1, -0.5f, "HeightExtensionTemplate:0")]
        [InlineData("", "heightSegments=6", 6, 2f, "HeightBayTemplate:0")]
        [InlineData("maxHeightSegments=3", "heightSegments=50", 3, 0.5f, "HeightRemainder3:0")]
        public void ATowersHeight_StaysWithinItsOwnLimits(string config, string saved, int segments, float rise, string copies)
        {
            ExtensibleMastPlan plan = Mast(Tower, config, saved);
            Assert.Equal(segments, plan.Segments);
            Assert.Equal(rise, plan.UpperRise);
            Assert.Equal(copies, string.Join(" ", plan.Copies.Select(c => c.Key + ":" + c.Value)));
        }

        [Fact]
        public void TheTowersVariants_AreTheSwitchersWhereThereIsOne()
        {
            Assert.Equal(new[] { "NativeStretch", "Fairing75", "LowerLegR7" }, Mast(Tower, "", null).Hidden);
            Assert.Equal(new[] { "NativeStretch" }, Mast(Tower, "", null, "ModuleB9PartSwitch").Hidden);
        }

        [Theory]
        [InlineData("heightSegments=12", 12, 1.25f)]
        [InlineData("heightSegments=40", 15, 1.3125f)]
        [InlineData(null, 0, 1f)]
        public void TheNetsMast_GrowsByAMetreAPiece_AndItsStaysStretch(string saved, int segments, float stretch)
        {
            ExtensibleMastPlan plan = Mast(Net, "heightSegments=0", saved);
            Assert.True(plan.UpperFromZero);
            Assert.Equal((float)segments, plan.UpperRise);
            Assert.Equal(stretch, plan.Stretch);
            Assert.Equal(Enumerable.Range(0, segments).Select(i => (float)i), plan.Copies.Select(c => c.Value));
        }

        [Fact]
        public void APartWithoutAMast_HasNoPlan()
        {
            Assert.Null(GhostExtensibleMast.Resolve(Part(0, 0, Module("Other")), null));
            Assert.Null(GhostExtensibleMast.Resolve(null, null));
        }

        // ----- the recorded motion -----

        private sealed class ErectorStub
        {
            public float bottomProgress, topProgress, prepareProgress, releaseProgress;
            public float bottomDuration = 2f, topDuration = 2f, prepareDuration = 2f, releaseDuration = 4f;
        }

        private static ModPartModuleRow Row(string module)
            => ModPartModuleTable.TryGetRow(module, ModPartStateFamily.Deploy, out ModPartModuleRow row) ? row : null;

        private static List<PartEvent> Poll(ModPartModuleEntry entry, object module, Dictionary<ulong, float> levels, double ut)
            => entry.clips.Select(c => ModPartModulePoll.PollClip(
                    c, module, Pid, "tower", new ModPartStateSets { clipLevels = levels }, ut))
                .Where(e => e.HasValue).Select(e => e.Value).ToList();

        [Fact]
        public void TheTower_HasNoDeployState_AndIsNotReportedAsUnreadable()
        {
            ModPartModuleEntry entry = ModPartModulePoll.BuildEntry(new ErectorStub(), Row(Tower), out string failure);
            Assert.Null(failure);
            Assert.Equal(5, entry.clips.Count);
            Assert.Equal(ModPartStateRead.Unreadable, entry.ReadState());
            Assert.Equal(ModPartStateRead.Unreadable, Row(Tower).ReadSaved(Module(Tower, "released=True")));
        }

        // catches: an event per frame of a motion that takes 2 s.
        [Fact]
        public void AnArm_WritesItsStartAndItsEnd_AndNothingBetween()
        {
            var stub = new ErectorStub();
            var levels = new Dictionary<ulong, float>();
            ModPartModuleEntry entry = ModPartModulePoll.BuildEntry(stub, Row(Tower), out _);
            var written = new List<PartEvent>();
            for (int tick = 0; tick <= 120; tick++)
            {
                stub.bottomProgress = Math.Min(1f, tick * 0.01f);
                written.AddRange(Poll(entry, stub, levels, tick));
            }
            Assert.Equal(new[] { (1.0, 0.01f, 0), (100.0, 1f, 0) },
                written.Select(e => (e.ut, e.value, e.moduleIndex)));
            Assert.All(written, e => Assert.Equal(PartEventType.ModuleClipPlayed, e.eventType));

            // The release moves two clips off one number.
            stub.releaseProgress = 0.02f;
            Assert.Equal(new[] { 3, 4 }, Poll(entry, stub, levels, 200).Select(e => e.moduleIndex));
        }

        private sealed class NetStub { public float bufferElapsed; }

        [Fact]
        public void TheNet_WritesACatch_AReplayOfIt_AndTheRelease()
        {
            var stub = new NetStub();
            var levels = new Dictionary<ulong, float>();
            ModPartModuleEntry entry = ModPartModulePoll.BuildEntry(stub, Row(Net), out _);
            var values = new List<float>();
            foreach (float elapsed in new[] { 0f, 0.026f, 1.3f, 2.6f, 2.6f, 0.26f, 2f, 2.6f, 0f, 0f })
            {
                stub.bufferElapsed = elapsed;
                values.AddRange(Poll(entry, stub, levels, 1.0).Select(e => e.value));
            }
            Assert.Equal("0.01 1 0.1 1 0", string.Join(" ", values.Select(v => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))));
        }

        // ----- the motion on the ghost -----

        private static ModClipGhostInfo RunClip(int slot = 0) => new ModClipGhostInfo
        {
            partPersistentId = Pid, slot = slot, kind = ModClipKind.Held, seconds = 2.0, returnSeconds = 2.0, runsToEnd = true,
        };

        private static GhostPlaybackState StateWith(params ModClipGhostInfo[] clips) => new GhostPlaybackState
        {
            vesselName = "Probe", synthesizedMotionInfos = new SynthesizedMotionGhostInfos { modClips = clips.ToList() },
        };

        private static PartEvent Evt(double ut, float value) => new PartEvent
        {
            ut = ut, partPersistentId = Pid, eventType = PartEventType.ModuleClipPlayed, partName = "tower", value = value,
        };

        [Fact]
        public void AnArm_GoesOnFromTheLevelItWasSeenAt_ToItsEnd()
        {
            ModClipGhostInfo c = RunClip();
            GhostPlaybackState state = StateWith(c);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 99.0));
            Assert.Equal(GhostPartEventOutcome.Applied, GhostPlaybackLogic.ApplyModClipEvent(state, Evt(100.0, 0.1f), 0.0));
            Assert.Equal(0.1, GhostPlaybackLogic.ModClipPositionAt(c, 100.0), 5);
            Assert.Equal(0.6, GhostPlaybackLogic.ModClipPositionAt(c, 101.0), 5);
            Assert.Equal(1.0, GhostPlaybackLogic.ModClipPositionAt(c, 103.0), 5);
            Assert.Equal(GhostPartEventOutcome.Applied, GhostPlaybackLogic.ApplyModClipEvent(state, Evt(101.8, 1f), 0.0));
            Assert.Equal(1.0, GhostPlaybackLogic.ModClipPositionAt(c, 101.8), 5);
            Assert.Equal(GhostPartEventOutcome.AlreadyInState, GhostPlaybackLogic.ApplyModClipEvent(state, Evt(105.0, 1f), 0.0));
        }

        // A released tower's own flight starts with its arms on the way: its snapshot and its first event
        // hold the same level, and only the event says when.
        [Fact]
        public void AFlightThatStartsWithinTheMotion_PlaysTheRest()
        {
            ModClipGhostInfo c = RunClip();
            GhostPlaybackState state = StateWith(c);
            c.spawnLevel = 0.25f;
            GhostPlaybackLogic.ResetModClip(c);
            Assert.Equal(GhostPartEventOutcome.Applied, GhostPlaybackLogic.ApplyModClipEvent(state, Evt(500.0, 0.25f), 500.0));
            Assert.Equal(0.25, GhostPlaybackLogic.ModClipPositionAt(c, 500.0), 5);
            Assert.Equal(0.75, GhostPlaybackLogic.ModClipPositionAt(c, 501.0), 5);

            // One that starts after it stands at the end at once.
            c.spawnLevel = 1f;
            GhostPlaybackLogic.ResetModClip(c);
            Assert.Equal(1.0, GhostPlaybackLogic.ModClipPositionAt(c, 0.0));
        }

        [Fact]
        public void TheNetsClip_PosesTheBoosterByItsOwnWriter()
        {
            var written = new List<double>();
            ModClipGhostInfo c = RunClip();
            c.write = written.Add;
            GhostPlaybackLogic.WriteModClip(c, 0.5);
            Assert.Equal(0.5, c.writtenPosition);
            // The baseline leaves the write to the frame, when every hook has its own.
            GhostPlaybackLogic.ApplyModClipBaseline(StateWith(c), Pid, new SnapshotPartBaseline
            {
                modClipNumbers = new List<KeyValuePair<int, float>> { new KeyValuePair<int, float>(0, 1f) },
            });
            Assert.Equal(new[] { 0.5 }, written);
            Assert.True(double.IsNaN(c.writtenPosition));
            Assert.Equal(1.0, GhostPlaybackLogic.ModClipPositionAt(c, 0.0));
        }

        // ----- what hangs in the net -----

        private const string Pairs = "hookRopePairs=21:0,22:1,23:2,24:3";

        private static ConfigNode Hook(uint pid, int parent, string animTime = "0")
            => Part(pid, parent, Module("LHZHookProbe"), Module("ModuleAnimateGeneric", "animTime=" + animTime));

        /// <summary>0 the ship, 1 the hook that is held, 2 the booster on it, 3 to 6 its other hooks, 7 a
        /// part on the booster, 8 a mast on the ship.</summary>
        private static ConfigNode[] Caught(string saved) => new[]
        {
            Part(10, 0, Module(Net, saved)), Hook(21, 0, "1"), Part(30, 1), Hook(22, 2), Hook(23, 2), Hook(24, 2),
            Hook(25, 2, "1"), Part(31, 2), Part(32, 0),
        };

        private static RecoveryNetPlan Plan(ConfigNode[] parts)
            => GhostRecoveryNet.Resolve(parts, 0, Part(0, 0, Module(Net, "minimumAperture=5.6|cableCenterDrop=8")));

        [Fact]
        public void ACaughtBooster_IsEverythingOnTheHeldHook()
        {
            RecoveryNetPlan plan = Plan(Caught(Pairs + "|heightSegments=4|railPositions=-3,2.5,-4,99"));
            Assert.True(plan.Holds);
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, plan.CaughtParts.OrderBy(i => i));
            Assert.Equal(new[] { "1:0", "3:1", "4:2", "5:3", "6:-1" },
                plan.Hooks.OrderBy(h => h.Key).Select(h => h.Key + ":" + h.Value));
            Assert.Equal(66.5f, plan.Plane);
            Assert.Equal(new[] { -3f, 2.5f, -4f, 2.8f }, plan.Rails);
        }

        [Theory]
        [InlineData("")]
        [InlineData("hookRopePairs=21:0,22:1,23:2")]
        [InlineData("hookRopePairs=21:0,22:1,23:2,24:2")]
        [InlineData("hookRopePairs=21:0,22:1,23:2,99:3")]
        [InlineData("hookRopePairs=21:0,22:1,23:2,24:x")]
        public void WithoutFourSavedPairsOnBoard_NothingSinks(string saved)
            => Assert.False(Plan(Caught(saved)).Holds);

        // A rival's file may name very many parts, and this runs in one frame: going through all of them for each took minutes.
        [Fact]
        public void AVeryLongList_IsReadOnce()
        {
            ConfigNode[] parts = Caught(Pairs).Concat(Enumerable.Range(0, 50000).Select(i => Part((uint)(1000 + i), 1))).ToArray();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(50007, Plan(parts).CaughtParts.Count);
            Assert.True(clock.Elapsed.TotalSeconds < 5.0, clock.Elapsed.ToString());
        }

        // After a release the pairs stay saved, but the booster is a ship of its own.
        [Fact]
        public void AnEmptyNet_HasItsCablesAtHome()
        {
            RecoveryNetPlan plan = Plan(new[] { Part(10, 0, Module(Net, Pairs)), Part(32, 0) });
            Assert.False(plan.Holds);
            Assert.Equal(new[] { -2.8f, 2.8f, -2.8f, 2.8f }, plan.Rails);
            Assert.Null(GhostRecoveryNet.Resolve(new[] { Part(10, 0) }, 0, Part(0, 0)));
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(0.65f, 8.45f)]
        [InlineData(1.25f, 7.75f)]
        [InlineData(2.1f, 8f)]
        [InlineData(2.6f, 8f)]
        public void TheBooster_YieldsReboundsOnce_AndHangs(float seconds, float depth)
            => Assert.Equal((double)depth, GhostRecoveryNet.SinkAt(seconds, 8f), 3);

        // The pack's hook, measured on its model: folded by 50 degrees its mouth stands 3.56 m higher.
        [Fact]
        public void TheBooster_SinksByTheCablesDropAndTheRiseOfItsHooks()
        {
            RecoveryNetPlan plan = Plan(Caught(Pairs));
            Assert.Equal(8f, plan.CableDrop);
            Assert.Equal(8f, plan.Sink);
            float sink = GhostRecoveryNet.SinkFor(plan.Sink, plan.CableDrop, 3.25f);
            sink = GhostRecoveryNet.SinkFor(sink, plan.CableDrop, 3.5f);
            Assert.Equal(11.5f, sink);
            Assert.Equal(11.5f, GhostRecoveryNet.SinkFor(sink, plan.CableDrop, 1f));
            Assert.Equal(8f, GhostRecoveryNet.SinkFor(8f, 8f, -2f));
        }

        [Fact]
        public void ALoadedCable_RunsFromEndToEndThroughItsHook()
        {
            var points = new Vector3[GhostRecoveryNet.CablePoints];
            var mouth = new Vector3(3f, 54f, 4f);
            GhostRecoveryNet.FillCable(points, 1, 3f, 62f, mouth);
            Assert.Equal(new Vector3(-22f, 62f, 4.02f), points[0]);
            Assert.Equal(mouth, points[16]);
            Assert.Equal(new Vector3(22f, 62f, 4.02f), points[32]);

            GhostRecoveryNet.FillCable(points, 2, -2.8f, 62.5f, null);
            Assert.Equal(new Vector3(-2.8f, 62.5f, -20.98f), points[0]);
            Assert.Equal(-2.8f, points[16].x);
            Assert.Equal(62.5f, points[16].y);
        }

        [Fact]
        public void ACarriage_GoesWithTheNearestCableEnd()
        {
            Assert.Equal(0, GhostRecoveryNet.CableOfCarriage(new Vector3(-21f, 60f, -4f), 62.5f));
            Assert.Equal(1, GhostRecoveryNet.CableOfCarriage(new Vector3(21f, 60f, 6f), 62.5f));
            Assert.Equal(2, GhostRecoveryNet.CableOfCarriage(new Vector3(-5f, 60f, 22f), 62.5f));
            Assert.Equal(3, GhostRecoveryNet.CableOfCarriage(new Vector3(5f, 60f, -20f), 62.5f));
        }

        [Fact]
        public void AHook_FoldsToWhereItsHingeStandsAtTheAngle()
        {
            // 110 degrees in five even steps, the last sample out.
            var angles = new[] { 110f, 110f, 80f, 40f, 0f };
            Assert.Equal(0.6875, (double)GhostRecoveryNet.FoldPosition(angles, 50f).Value, 4);
            Assert.Null(GhostRecoveryNet.FoldPosition(angles, 120f));
            Assert.Null(GhostRecoveryNet.FoldPosition(null, 50f));
        }
    }
}
