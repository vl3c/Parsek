using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The date Real Spawn Control warps to for a ship its hold puts back: after another flight's hit, or after the
    /// last pickup of a kerbal out of it (flight recorder design 14.6, todo WARP-TO-REAL-LEFTOVERS).
    /// </summary>
    public class HeldShipReleaseTests
    {
        private static RewindVesselHold.Hold Hold(string evidence, double firstClaimUT, params string[] crew)
        {
            var snapshot = new ConfigNode("VESSEL");
            ConfigNode part = snapshot.AddNode("PART");
            foreach (string name in crew)
                part.AddValue("crew", name);
            return new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry { Pid = 4242u, LaunchGuid = "aa", FirstClaimUT = firstClaimUT, Evidence = evidence },
                VesselName = "Pod",
                Snapshot = snapshot,
            };
        }

        private static GameAction Pickup(double ut, string name) => new GameAction
        {
            UT = ut, Type = GameActionType.KerbalRescue, KerbalName = name, RecordingId = "rescuer",
        };

        private static readonly List<GameAction> NoRows = new List<GameAction>();
        private static readonly Func<RewindVesselHold.Hold, bool> NotUsed = h => false;

        [Fact]
        public void AHitShip_IsRealAtItsHoldsDate()
        {
            Assert.Equal(500.0, RewindVesselHold.ReleaseUT(Hold(ReFlyInvokeHold.EvidenceRescue, 500), NoRows, NotUsed));
        }

        // catches: the Warp going to the first pickup, where the pod is held on for the second.
        [Fact]
        public void APodTwoFlightsTakeAKerbalFrom_IsRealAtTheLastPickup()
        {
            RewindVesselHold.Hold hold = Hold(ReFlyInvokeHold.EvidenceRescue, 500, "Bill Kerman", "Bob Kerman");
            var rows = new List<GameAction> { Pickup(900, "Bob Kerman"), Pickup(500, "Bill Kerman"), Pickup(950, "Val Kerman") };
            Assert.Equal(900.0, RewindVesselHold.ReleaseUT(hold, rows, NotUsed));
        }

        // catches: a Warp offered to a date at which the ship is held on for its next flight, or to one whose hold ends
        // in a recovery: the player would arrive beside nothing.
        [Fact]
        public void AShipItsHoldDoesNotPutBackThen_HasNoDate()
        {
            Assert.True(double.IsNaN(RewindVesselHold.ReleaseUT(Hold(ReFlyInvokeHold.EvidenceRescue, 500), NoRows, h => true)));
            Assert.True(double.IsNaN(RewindVesselHold.ReleaseUT(Hold(ReFlyInvokeHold.EvidenceRecovery, 500), NoRows, NotUsed)));
            Assert.True(double.IsNaN(RewindVesselHold.ReleaseUT(null, NoRows, NotUsed)));
            RewindVesselHold.Hold noCopy = Hold(ReFlyInvokeHold.EvidenceRescue, 500);
            noCopy.Snapshot = null;
            Assert.True(double.IsNaN(RewindVesselHold.ReleaseUT(noCopy, NoRows, NotUsed)));
        }

        [Fact]
        public void TheStandIn_EndsAtTheReleaseAndCarriesTheHoldsCopy()
        {
            RewindVesselHold.Hold hold = Hold(ReFlyInvokeHold.EvidenceRescue, 500);
            Recording standIn = RewindVesselHold.BuildReleaseStandIn("hold:4242", "My pod", hold, 900);
            Assert.Equal("hold:4242", standIn.RecordingId);
            Assert.Equal(900.0, standIn.EndUT);
            Assert.Equal(900.0, GhostPlaybackLogic.BecomesRealAtUT(standIn));
            Assert.Same(hold.Snapshot, standIn.VesselSnapshot);
            // On the ground the jump moves nobody, and the ship stands where its stand-in does.
            Assert.True(TimeJumpManager.EvaluateSurfaceReadyGate(standIn, "Kerbin", 600000, 0, 0).Passed);
        }

        // catches: the hold putting the ship back while the player is still on the way, one frame before the
        // placement: the two would come down in each other.
        [Fact]
        public void TheHoldWaitsForThePlacement()
        {
            string source = FarWatchMunFixTests.Read("Controllers/ParsekScenario.RewindVesselHold.cs");
            int release = source.IndexOf("void ReleaseDueRescuePods(double currentUT)", StringComparison.Ordinal);
            int waits = source.IndexOf("if (TimeJumpManager.HasPendingPlacement) return;", release, StringComparison.Ordinal);
            int pass = source.IndexOf("RewindVesselHold.RunRescuePodReleasePass(", release, StringComparison.Ordinal);
            Assert.True(release >= 0 && waits > release && pass > waits);
        }
    }
}
