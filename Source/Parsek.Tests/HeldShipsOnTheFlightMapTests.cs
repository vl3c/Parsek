using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship that waits for its next saved flight after a rewind is on the map the whole time (todo
    /// WAITING-SHIP-DARK-ON-THE-MAP): a science lab in orbit, flown a few times and later docked to by a depot, had
    /// no icon and no orbit line in flight, neither before its first flight (only its 3D stand-in was drawn) nor
    /// between its last one and the docking (its map vessel hid itself past the recorded stretch).
    /// </summary>
    [Collection("Sequential")]
    public class HeldShipsOnTheFlightMapTests : IDisposable
    {
        private const uint Lab = 3142u, Depot = 5150u;
        private const string LabLaunch = "11111111111111111111111111111111", OtherLaunch = "22222222222222222222222222222222";
        private const double FirstFlightUT = 200, DockUT = 900;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> created = new List<string>();
        private readonly List<uint> removed = new List<uint>();

        public HeldShipsOnTheFlightMapTests()
        {
            Reset();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting = (chain, tip) => created.Add(tip.RecordingId);
            ParsekFlightSpawnHost.RemoveChainMapStandInForTesting = pid => removed.Add(pid);
            ParsekFlightSpawnHost.CollectMapVesselRecordingIdsForTesting = ids => { };
        }

        public void Dispose()
        {
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting = null;
            ParsekFlightSpawnHost.RemoveChainMapStandInForTesting = null;
            ParsekFlightSpawnHost.CollectMapVesselRecordingIdsForTesting = null;
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        private static string Body(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signature);
            int end = src.IndexOf("\n        }", start, StringComparison.Ordinal);
            return src.Substring(start, end - start);
        }

        private static ParsekFlight NewHost()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.activeGhostChains = new Dictionary<uint, GhostChain>();
            typeof(ParsekFlight).GetField("reFlyInvokeHolds",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(host, new Dictionary<uint, ChainClaimedVessel>());
            return host;
        }

        private static ChainClaimedVessel Claim(double ut, string launch = LabLaunch)
            => new ChainClaimedVessel { Pid = Lab, LaunchGuid = launch, FirstClaimUT = ut };

        private static void HoldLab(double firstUse, string launch = LabLaunch)
            => RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold
                {
                    Entry = new ReFlyHoldEntry { Pid = Lab, LaunchGuid = launch, FirstClaimUT = firstUse },
                    VesselName = "Lab", Snapshot = new ConfigNode("VESSEL"),
                },
            }, "test");

        private static GhostChain DockChain()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = Depot, LaunchGuid = OtherLaunch, GhostStartUT = DockUT, SpawnUT = 2000, TipRecordingId = "joined",
            };
            chain.AddClaimedVessel(Lab, LabLaunch, DockUT);
            return chain;
        }

        // ---------------------------------------------------- past its end, on its end orbit

        // catches: the recorded stretch kept as the window of an orbit that has no end, so the clock is past it from
        // the first frame and the line patch hides line and icon until the docking.
        [Theory]
        [InlineData("EndpointTail", 0.0, 214.5, true)]
        [InlineData("EndpointTail", 0.0, 200.0, false)]
        [InlineData("EndpointTail", 5000.0, 214.5, false)]
        [InlineData("Segment", 0.0, 214.5, false)]
        public void EndOrbit_IsDrawnWhole_OnceTheRecordingIsOver(string source, double shift, double ut, bool whole)
            => Assert.Equal(whole, GhostMapPresence.CoastsPastEndOnEndpointTail(
                (GhostMapPresence.TrackingStationGhostSource)Enum.Parse(typeof(GhostMapPresence.TrackingStationGhostSource), source),
                shift, 200.0, ut));

        [Fact]
        public void SourceGate_TheWindowGoesAfterBothBoundsAreWritten()
        {
            string body = Body(FarWatchMunFixTests.Read("Ghost/GhostMapPresence.ProtoVesselLifecycle.cs"),
                "internal static void UpdateGhostOrbitForRecording(");
            int apply = body.IndexOf("ApplyOrbitToVessel(", StringComparison.Ordinal);
            int bounds = body.LastIndexOf("ghostBodyFrameOrbitBounds[vessel.persistentId]", StringComparison.Ordinal);
            int drop = body.IndexOf("DropStoredOrbitWindow(vessel.persistentId);", StringComparison.Ordinal);
            Assert.True(apply >= 0 && apply < bounds && bounds < drop, "the window must go after everything that writes it");
        }

        // ---------------------------------------------------- the copy a hold keeps goes out of date

        // catches: after the lab's own flights the stand-in came back on the orbit of the rewind save's copy, and the
        // ghost of its last flight, which is the ship, was left without a model.
        [Fact]
        public void HeldCopy_IsTheShipOnlyUntilItsOwnFirstFlight()
        {
            ParsekFlight host = NewHost();
            Assert.Equal(DockUT, host.PlaybackHost.WithFirstUseOfTheHold(Claim(DockUT)).FirstClaimUT);

            HoldLab(FirstFlightUT);
            Assert.Equal(FirstFlightUT, host.PlaybackHost.WithFirstUseOfTheHold(Claim(DockUT)).FirstClaimUT);
            HoldLab(5000);
            Assert.Equal(DockUT, host.PlaybackHost.WithFirstUseOfTheHold(Claim(DockUT)).FirstClaimUT);
            HoldLab(FirstFlightUT, OtherLaunch);
            Assert.Equal(DockUT, host.PlaybackHost.WithFirstUseOfTheHold(Claim(DockUT)).FirstClaimUT);

            RewindVesselHold.ResetForTesting();
            host.reFlyInvokeHolds[Lab] = Claim(FirstFlightUT);
            Assert.Equal(FirstFlightUT, host.PlaybackHost.WithFirstUseOfTheHold(Claim(DockUT)).FirstClaimUT);
        }

        [Fact]
        public void HeldCopy_LetGoAtTheFirstFlight_NotAtTheDocking()
        {
            ParsekFlight host = NewHost();
            host.activeGhostChains[Depot] = DockChain();
            HoldLab(FirstFlightUT);
            Assert.Equal("unknown", host.PlaybackHost.ResolveHoldReleaseReason(Lab, FirstFlightUT - 1));
            Assert.Equal("claimed", host.PlaybackHost.ResolveHoldReleaseReason(Lab, FirstFlightUT));
            Assert.Equal("claimed", host.PlaybackHost.ResolveHoldReleaseReason(Lab, DockUT - 1));
        }

        // ---------------------------------------------------- one icon per ship

        private static void ShowHold(ParsekFlight host, uint pid)
            => host.PlaybackHost.claimedVesselHoldGhosts[pid] = new ParsekFlight.ClaimedVesselHoldGhostState { pid = pid };

        // catches: the chain's stand-in beside the held ship, on the orbit the docked pair ends in much later.
        [Fact]
        public void ChainStandIn_YieldsToTheHeldShip()
        {
            ParsekFlight host = NewHost();
            GhostChain chain = DockChain();
            Assert.False(host.PlaybackHost.ShowsHeldShipOfChainOnMap(chain, 100));
            ShowHold(host, Lab);
            Assert.True(host.PlaybackHost.ShowsHeldShipOfChainOnMap(chain, 100));
            // From the chain's first claim on, another ship it still holds back says nothing about its own.
            Assert.False(host.PlaybackHost.ShowsHeldShipOfChainOnMap(chain, DockUT));
            ShowHold(host, Depot);
            Assert.True(host.PlaybackHost.ShowsHeldShipOfChainOnMap(chain, DockUT));
            Assert.False(host.PlaybackHost.ShowsHeldShipOfChainOnMap(null, 100));
        }

        [Fact]
        public void ChainStandIn_BuiltAtTheLoad_GoesWhenTheHoldShowsTheShip_AndComesBackAfterIt()
        {
            RecordingStore.AddCommittedInternal(new Recording
            {
                RecordingId = "joined", VesselName = "Lab and Depot", VesselPersistentId = Depot, TerminalStateValue = TerminalState.Orbiting,
            });
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = Lab, LaunchGuid = LabLaunch, FirstClaimUT = DockUT } },
            }, "test");
            ParsekFlight host = NewHost();
            host.vesselGhoster = new VesselGhoster();
            host.SpawnHost.FilterAndGhostChains(new Dictionary<uint, GhostChain> { { Depot, DockChain() } }, 100,
                out Dictionary<uint, GhostChain> active, out _);
            host.activeGhostChains = active;
            Assert.Equal(new[] { "joined" }, created);

            ShowHold(host, Lab);
            host.SpawnHost.CreateDueChainMapStandIns(101, 1);
            Assert.Equal(new[] { Depot }, removed);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]") && l.Contains("Chain map stand-in hidden: chain=5150")
                && l.Contains("rec=(held-ship)"));
            host.SpawnHost.CreateDueChainMapStandIns(102, 5);
            Assert.Single(created);

            // A merge in mid-flight walks the chains again: the hold still shows the ship.
            host.SpawnHost.FilterAndGhostChains(new Dictionary<uint, GhostChain> { { Depot, DockChain() } }, 103, out _, out _);
            Assert.Single(created);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in held: chain=5150") && l.Contains("rec=(held-ship)"));

            // Nothing shows it any more: the stand-in is the fallback it was.
            host.PlaybackHost.claimedVesselHoldGhosts.Clear();
            host.SpawnHost.CreateDueChainMapStandIns(104, 6);
            host.SpawnHost.CreateDueChainMapStandIns(105, 7);
            Assert.Equal(2, created.Count);
        }

        // catches: the map left out of the frame that draws the stand-in ghosts.
        [Fact]
        public void SourceGate_TheMapFollowsTheStandInGhosts()
        {
            string host = FarWatchMunFixTests.Read("Controllers/ParsekFlightPlaybackHost.cs");
            string update = Body(host, "internal void UpdateClaimedVesselHoldGhosts(");
            Assert.Equal(2, update.Split(new[] { "UpdateFlightMapOfHeldShips(currentUT);" }, StringSplitOptions.None).Length - 1);
            string map = Body(host, "private void UpdateFlightMapOfHeldShips(");
            Assert.Contains("GhostMapPresence.UpdateFlightMapHeldShips(", map);
            Assert.Contains("onMap: true", map);
        }
    }
}
