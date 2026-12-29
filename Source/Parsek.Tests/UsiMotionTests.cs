using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The moving parts of MKS and Konstruction the table covers (todo USI-KONSTRUCTION-AND-MKS): the
    /// habitat ring's spin, the inflatable tank that follows its fill, the orbital shipyards' frames.
    /// </summary>
    [Collection("Sequential")]
    public class UsiMotionTests : System.IDisposable
    {
        private const string Tank = "USIAnimatedFuelTank";
        private const string Yard = "USI_BasicDeployableModule";

        public void Dispose() => ModPartPoses.AutomaticPoseForTesting = null;

        private static ConfigNode PartNode(string module, params string[] values)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "part");
            part.AddValue("persistentId", "7");
            ConfigNode node = part.AddNode("MODULE");
            node.AddValue("name", module);
            for (int i = 0; i < values.Length; i += 2) node.AddValue(values[i], values[i + 1]);
            return part;
        }

        private static ConfigNode TankNode(params double[] amounts)
        {
            ConfigNode part = PartNode(Tank);
            for (int i = 0; i < amounts.Length; i += 2)
            {
                ConfigNode resource = part.AddNode("RESOURCE");
                resource.AddValue("name", "R" + i);
                resource.AddValue("amount", amounts[i]);
                resource.AddValue("maxAmount", amounts[i + 1]);
            }
            return part;
        }

        // ---------------------------------------------------------------- the tank

        [Fact]
        public void TheTankTakesTheClipsOfAPartWithoutADeployModule()
        {
            Assert.Equal(1, ModPartModulePoll.ClipHolder(new[] { "ModuleFuelJettison", Tank }, false));
            Assert.Equal(-1, ModPartModulePoll.ClipHolder(new[] { "ModuleFuelJettison" }, false));
            Assert.True(ModPartModulePoll.IsFillClip(new[] { Tank, "ModuleFuelJettison" }, false, 0));
            Assert.False(ModPartModulePoll.IsFillClip(new[] { Tank }, false, 1));
            // The ring's own clip belongs to a deploy module and is nobody's fill.
            Assert.False(ModPartModulePoll.IsFillClip(new[] { "USIAnimation" }, false, 0));
        }

        [Theory]
        [InlineData(0.0, 700.0, 0f)]
        [InlineData(350.0, 700.0, 0.5f)]
        [InlineData(800.0, 700.0, 1f)]
        public void TheFillIsTheShareOfAllResourcesTogether(double amount, double most, float level)
            => Assert.Equal(level, ModPartModulePoll.FillLevel(amount, most));

        [Fact]
        public void ATankThatHoldsNothingHasNoFill() => Assert.Null(ModPartModulePoll.FillLevel(0.0, 0.0));

        // catches: an event every physics tick while the engine drains the tank.
        [Fact]
        public void ATankFlownDryWritesAnEventEveryTwentiethAndOneAtTheEnd()
        {
            var levels = new Dictionary<ulong, float>();
            var events = new List<PartEvent>();
            for (int i = 0; i <= 1000; i++)
            {
                PartEvent? evt = ModPartModulePoll.CheckClipLevel(
                    7, 0, "tank", 1f - i / 1000f, levels, i, ModClipEvents.FillStep);
                if (evt.HasValue) events.Add(evt.Value);
            }

            Assert.InRange(events.Count, 20, 23);
            Assert.Equal(1f, events[0].value);
            Assert.InRange(events[events.Count - 1].value, 0f, ModClipEvents.LevelEpsilon);
            Assert.True(events.Zip(events.Skip(1), (a, b) => a.value - b.value).All(d => d < 0.06f));
            Assert.Empty(levels);
        }

        // catches: a nearly empty tank whose seeded level is dropped, so that running dry writes nothing.
        [Fact]
        public void ANearlyEmptyTankStillWritesItsEnd()
        {
            var levels = new Dictionary<ulong, float>();
            Assert.NotNull(ModPartModulePoll.CheckClipLevel(7, 0, "tank", 0.03f, levels, 0.0));
            Assert.Null(ModPartModulePoll.CheckClipLevel(7, 0, "tank", 0.02f, levels, 1.0, ModClipEvents.FillStep));
            Assert.Equal(0f, ModPartModulePoll.CheckClipLevel(7, 0, "tank", 0f, levels, 2.0, ModClipEvents.FillStep)?.value);
        }

        // catches: a quick fill that the replay draws over the clip's own 42 seconds (PP-148's first flight).
        [Theory]
        [InlineData(0.05f)]
        [InlineData(0.6f)]
        public void TheReplayStandsAtTheFillASecondLater_WhateverTheStep(float level)
        {
            var c = new ModClipGhostInfo
            {
                kind = ModClipKind.Held, followsFill = true, partPersistentId = 7, seconds = 41.63, returnSeconds = 41.63,
            };
            GhostPlaybackLogic.SetModClipLevel(c, level, 100.0, snap: false);
            Assert.Equal(level / 2.0, GhostPlaybackLogic.ModClipPositionAt(c, 100.5), 5);
            Assert.Equal(level, GhostPlaybackLogic.ModClipPositionAt(c, 101.0), 5);
            GhostPlaybackLogic.SetModClipLevel(c, 0f, 200.0, snap: false);
            Assert.Equal(level / 2.0, GhostPlaybackLogic.ModClipPositionAt(c, 200.5), 5);
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipPositionAt(c, 201.0), 5);
        }

        [Fact]
        public void TheSnapshotTankStandsAtItsSavedFill()
        {
            SnapshotPartBaseline half = PartStateSeeder.TryParseSnapshotPartBaseline(TankNode(150, 300, 200, 400));
            Assert.Equal(new KeyValuePair<int, float>(0, 0.5f), Assert.Single(half.modClipNumbers));
        }

        [Fact]
        public void ATankThatEmptiesIsNobodysDoing()
        {
            var evt = new PartEvent { eventType = PartEventType.ModuleClipPlayed, partName = "tank", moduleIndex = 0 };
            ModPartPoses.AutomaticPoseForTesting = (part, slot) => part == "tank" && slot == 0;
            Assert.True(ModPartPoses.IsAutomaticEvent(evt));
            evt.eventType = PartEventType.LightOn;
            Assert.False(ModPartPoses.IsAutomaticEvent(evt));
        }

        // ---------------------------------------------------------------- the ring

        [Fact]
        public void TheRingTurnsAfterItsDeployAndStandsWhereItIsAfterwards()
        {
            Assert.True(ModPartModuleTable.TryGetRow("USIAnimation", ModPartStateFamily.Deploy, out ModPartModuleRow row));
            ModClipRow spin = Assert.Single(row.clips);
            Assert.Equal((ModClipKind.DeployLoop, "secondaryAnimationName", false),
                (spin.kind, spin.clipField, spin.startsWithDeploy));
            Assert.Equal(0.0, GhostPlaybackLogic.ModClipReturnSeconds(spin, 5.0, 5.0));
        }

        // ---------------------------------------------------------------- the shipyards

        [Theory]
        [InlineData("0", 0f)]
        [InlineData("0.43219874", 0.43219874f)]
        [InlineData("1", 1f)]
        public void TheSnapshotShipyardShowsWhatIsPaid(string paid, float target)
        {
            SnapshotPartBaseline b = PartStateSeeder.TryParseSnapshotPartBaseline(
                PartNode(Yard, "PartialDeployPercentage", paid));
            Assert.Equal(new KeyValuePair<int, float>(0, target), Assert.Single(b.modPoseTargets));
        }

        [Theory]
        [InlineData(0.2f, 0.0, false)]
        [InlineData(0.2f, 0.19, false)]
        [InlineData(0.6f, 0.6, true)]
        [InlineData(1f, 0.99, false)]
        [InlineData(1f, 1.0, true)]
        public void AFrameIsInSightFromItsShareOn(float from, double paid, bool shows)
            => Assert.Equal(shows, GhostPlaybackLogic.ModPoseShows(from, paid));

        // catches: a frame that comes into sight long after the press.
        [Fact]
        public void ThePaidFrameIsThereAtOnce()
        {
            Assert.True(ModPartModuleTable.TryGetRow(Yard, ModPartStateFamily.Pose, out ModPartModuleRow row));
            var pose = new ModPoseGhostInfo { unitsPerSecond = GhostVisualBuilder.ResolveModPoseRate(Assert.Single(row.poses), null) };
            GhostPlaybackLogic.SendModPose(pose, 0.4, 100.0, snap: false);
            Assert.Equal(0.4, GhostPlaybackLogic.ModPoseValueAt(pose, 100.02));
        }
    }
}
