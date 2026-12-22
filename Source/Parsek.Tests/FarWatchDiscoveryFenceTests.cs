using System;
using System.IO;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    // Todo FAR-WATCH-DRONE-LOAD-BUBBLE-CHANGES-DISCOVERY: while the camera drone is the active
    // vessel, the vessels its load range loads must not change career state: a rescue target is
    // not made Owned and an asteroid or comet is not raised to tracked.
    public class FarWatchDiscoveryFenceTests
    {
        private const int Presence = 1;
        private const int Tracked = 1 | 8 | 16; // Presence | StateVectors | Appearance, what PostInit adds

        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, false, false)]
        // The hand-back waits beside the ship with the drone still active: a target near the
        // ship would have loaded for the ship, so it is discovered.
        [InlineData(true, true, false)]
        public void RescueDiscovery_SkippedOnlyWhileTheDroneIsActiveAwayFromTheShip(bool droneActive, bool nearShip, bool expected)
        {
            Assert.Equal(expected, FarWatchDiscoveryFencePolicy.ShouldSkipRescueDiscovery(droneActive, nearShip));
        }

        [Theory]
        [InlineData(0.0, true)]
        [InlineData(2500.0, true)]
        [InlineData(2500.1, false)]
        [InlineData(double.NaN, false)]
        public void NearShip_InsideTheLoadRangeMargin(double distance, bool expected)
        {
            Assert.Equal(expected, FarWatchDiscoveryFencePolicy.IsNearShip(distance));
        }

        [Theory]
        // The raise of a loaded rock while the drone is active is held.
        [InlineData(true, true, false, false, Presence, Tracked, true)]
        // No drone active: stock's own raise goes through.
        [InlineData(false, true, false, false, Presence, Tracked, false)]
        // Not a space object (a ship, a ghost map vessel, the drone itself).
        [InlineData(true, false, false, false, Presence, Tracked, false)]
        [InlineData(true, true, true, false, Presence, Tracked, false)]
        // Near the player's ship: it would have loaded for the ship.
        [InlineData(true, true, false, true, Presence, Tracked, false)]
        // Nothing new: the same level, or a lowering (the untracked decay) goes through.
        [InlineData(true, true, false, false, Tracked, Tracked, false)]
        [InlineData(true, true, false, false, Tracked, Presence, false)]
        public void SpaceObjectDiscovery_HeldOnlyForARaiseWhileTheDroneIsActive(bool droneActive, bool spaceObject,
            bool isDrone, bool nearShip, int current, int asked, bool expected)
        {
            Assert.Equal(expected, FarWatchDiscoveryFencePolicy.ShouldHoldSpaceObjectDiscovery(
                droneActive, spaceObject, isDrone, nearShip, current, asked));
        }

        [Fact]
        public void LogLines_AreInvariantAndNameTheVessel()
        {
            Assert.Equal("held space object discovery while the drone is active vessel='Ast. HSJ-227' pid=42 level=1 asked=25",
                FarWatchDiscoveryFencePolicy.FormatHeldDiscovery("Ast. HSJ-227", 42u, 1, 25));
            Assert.Equal("skipped rescue target discovery while the drone is active vessel='Bill's Wreck' pid=7",
                FarWatchDiscoveryFencePolicy.FormatSkippedRescue("Bill's Wreck", 7u));
        }

        [Fact]
        public void Patches_TargetTheStockMembersTheDecompileNames()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Patches", "FarWatchDiscoveryFencePatches.cs");
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
            Assert.Contains("typeof(Contracts.Templates.RecoverAsset), \"DiscoverAsset\"", src);
            Assert.Contains("typeof(DiscoveryInfo), \"SetLevel\"", src);
            // Each prefix reads the drone first: no drone, stock runs untouched.
            Assert.Equal(2, CountOf(src, "if (!CameraDroneIdentity.Exists)"));
        }

        [Fact]
        public void DiscoveryLevels_TheTrackedBitsAreTheOnesTheModulesRaise()
        {
            Assert.Equal(Presence, (int)DiscoveryLevels.Presence);
            Assert.Equal(Tracked, (int)(DiscoveryLevels.Presence
                | DiscoveryLevels.StateVectors | DiscoveryLevels.Appearance));
        }

        private static int CountOf(string s, string needle)
        {
            int n = 0, i = 0;
            while ((i = s.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }
    }
}
