using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo CHAIN-MAP-GHOST-BEFORE-VESSEL-BORN: a rewind (or a Mission Rewatch) to a time before
    /// an in-mission undock built the undocked lander's chain map stand-in on its final orbit from
    /// the first second, long before the lander existed. The flight chain feed now defers the
    /// stand-in until the clock reaches the chain's GhostStartUT, unless a claimed vessel is in
    /// the scene, and the per-frame playback builds it once that moment comes.
    /// </summary>
    [Collection("Sequential")]
    public class ChainMapStandInBeforeVesselBornTests : IDisposable
    {
        private const uint Lander = 2747893727u;
        private const string TipId = "d53dae04d26a4c449459699b45124e2b";
        private const double UndockUT = 111948398.8;
        private const double SpawnUT = 111948409.3;
        private const double VisitStartUT = 85487711.0;

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> created = new List<string>();
        private readonly List<uint> removed = new List<uint>();
        private readonly HashSet<string> mapVesselRecordingIds = new HashSet<string>();

        public ChainMapStandInBeforeVesselBornTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            RewindVesselHold.ResetForTesting();
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting =
                (chain, tip) => created.Add(chain.OriginalVesselPid + "|" + (tip != null ? tip.RecordingId : "null"));
            ParsekFlightSpawnHost.RemoveChainMapStandInForTesting = pid => removed.Add(pid);
            ParsekFlightSpawnHost.CollectMapVesselRecordingIdsForTesting = ids => ids.UnionWith(mapVesselRecordingIds);
        }

        public void Dispose()
        {
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting = null;
            ParsekFlightSpawnHost.RemoveChainMapStandInForTesting = null;
            ParsekFlightSpawnHost.CollectMapVesselRecordingIdsForTesting = null;
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            RewindVesselHold.ResetForTesting();
            GhostPlaybackLogic.SetIsGhostedOverride(null);
            SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid = 0;
            SessionSuppressionState.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------------------------------------------------------- builders

        private static GhostChain LanderChain()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = Lander,
                LaunchGuid = "0ca84f8005b34d658a54cb879e2fbfac",
                GhostStartUT = UndockUT,
                SpawnUT = SpawnUT,
                TipRecordingId = TipId,
                TipTreeId = "f1cb151f66f548f0aeb3717cecce59c9",
            };
            chain.Links.Add(new ChainLink
            {
                recordingId = TipId,
                treeId = "f1cb151f66f548f0aeb3717cecce59c9",
                ut = UndockUT,
                interactionType = "BACKGROUND_EVENT",
            });
            chain.AddClaimedVessel(Lander, chain.LaunchGuid, UndockUT);
            return chain;
        }

        private static void CommitOrbitingTip(TerminalState terminal = TerminalState.Orbiting)
        {
            RecordingStore.AddCommittedInternal(new Recording
            {
                RecordingId = TipId,
                VesselName = "Duna 4 - CL Test 1 Lander",
                VesselPersistentId = Lander,
                TerminalStateValue = terminal,
            });
        }

        private sealed class FakeVessel : IClaimedVesselRemovalTarget
        {
            internal readonly List<string> Calls = new List<string>();
            public uint PersistentId { get { return Lander; } }
            public string VesselName { get { return "Duna 4 - CL Test 1 Lander"; } }
            public List<string> DetachCrew() { Calls.Add("detach"); return new List<string>(); }
            public void Destroy() { Calls.Add("destroy"); }
            public bool ReleaseCrew(string name) { return false; }
            public int ReattachCrew() { Calls.Add("reattach"); return 0; }
        }

        private static FakeVessel LanderInScene(string liveGuid)
        {
            var vessel = new FakeVessel();
            VesselGhoster.ResolveClaimedVesselForTesting = pid => pid == Lander
                ? new VesselGhoster.ClaimedVesselForGhosting
                {
                    Name = vessel.VesselName,
                    Snapshot = new ConfigNode("VESSEL"),
                    Target = vessel,
                    LaunchGuid = liveGuid,
                }
                : null;
            return vessel;
        }

        private static ParsekFlight Flight(VesselGhoster ghoster)
        {
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            FieldInfo f = typeof(ParsekFlight).GetField("vesselGhoster",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(f);
            f.SetValue(flight, ghoster);
            return flight;
        }

        private static Dictionary<uint, GhostChain> Feed()
        {
            return new Dictionary<uint, GhostChain> { { Lander, LanderChain() } };
        }

        // ---------------------------------------------------------------- the pure decision

        [Fact]
        public void Decide_BeforeBirth_NoClaimedVesselInScene_Defers()
        {
            Assert.Equal(ParsekFlightSpawnHost.ChainMapStandInBeforeVesselBorn,
                ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(LanderChain(), VisitStartUT, false));
        }

        [Fact]
        public void Decide_ClaimedVesselInScene_BuildsBeforeTheClaim()
        {
            Assert.Null(ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(LanderChain(), VisitStartUT, true));
        }

        [Fact]
        public void Decide_AtAndAfterBirth_Builds()
        {
            Assert.Null(ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(LanderChain(), UndockUT, false));
            Assert.Null(ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(LanderChain(), UndockUT + 5.0, false));
            Assert.Null(ParsekFlightSpawnHost.ResolveChainMapStandInDeferReason(null, VisitStartUT, false));
        }

        // ---------------------------------------------------------------- the flight feed

        // catches: the lander's stand-in built on its final orbit at a visit that starts
        // before the undock (the owner's second Duna rewatch).
        [Fact]
        public void Feed_BeforeBirth_NoVesselInScene_DefersStandIn_ChainStaysActive()
        {
            CommitOrbitingTip();
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int exempt);

            Assert.Equal(0, ghosted);
            Assert.True(active.ContainsKey(Lander));
            Assert.Empty(created);
            Assert.Equal(1, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain map stand-in deferred: chain=2747893727")
                && l.Contains("reason=before-vessel-born")
                && l.Contains("ghostStartUT=111948398.8")
                && l.Contains("spawnUT=111948409.3"));
        }

        // The mirror: the stand-in appears once the clock reaches the vessel's birth, once.
        [Fact]
        public void PerFrame_BuildsDeferredStandInAtGhostStartUT_Once()
        {
            CommitOrbitingTip();
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT - 1.0, 0.0);
            Assert.Empty(created);

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT, 0.0);
            Assert.Equal(new List<string> { Lander + "|" + TipId }, created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain map stand-in due: chain=2747893727")
                && l.Contains("ut=111948398.8"));

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 1.0, 0.0);
            Assert.Single(created);
        }

        [Fact]
        public void PerFrame_JumpPastSpawnUT_DropsWithoutBuilding()
        {
            CommitOrbitingTip();
            ParsekFlight flight = Flight(new VesselGhoster());
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;

            flight.SpawnHost.CreateDueChainMapStandIns(SpawnUT + 1.0, 0.0);

            Assert.Empty(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in dropped: chain=2747893727")
                && l.Contains("reason=past-spawn"));
        }

        [Fact]
        public void PerFrame_ChainGoneFromActiveSet_Drops()
        {
            CommitOrbitingTip();
            ParsekFlight flight = Flight(new VesselGhoster());
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = new Dictionary<uint, GhostChain>();

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 1.0, 0.0);

            Assert.Empty(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in dropped: chain=2747893727")
                && l.Contains("reason=chain-inactive"));
        }

        // The usual pad / orbit case: the claimed vessel is in the scene before its first claim,
        // is despawned by the feed, and the stand-in stands in for it from the load on.
        [Fact]
        public void Feed_ClaimedVesselInScene_BuildsStandInAtOnce_AndGhostsIt()
        {
            CommitOrbitingTip();
            FakeVessel live = LanderInScene("0ca84f8005b34d658a54cb879e2fbfac");
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);

            Assert.Equal(1, ghosted);
            Assert.Equal(new List<string> { Lander + "|" + TipId }, created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Equal(new List<string> { "detach", "destroy" }, live.Calls);
            Assert.DoesNotContain(logLines, l => l.Contains("Chain map stand-in deferred"));
        }

        // Another launch of the craft on the claimed pid is not the claimed vessel: it does not
        // make the claimed one exist, so the stand-in still waits.
        [Fact]
        public void Feed_OnlyAnotherLaunchInScene_StillDefers()
        {
            CommitOrbitingTip();
            FakeVessel other = LanderInScene("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int exempt);

            Assert.Equal(1, exempt);
            Assert.Empty(created);
            Assert.Empty(other.Calls);
            Assert.Equal(1, flight.SpawnHost.DeferredChainMapStandInCount);
        }

        // A visit that starts after the undock builds it at once, as before.
        [Fact]
        public void Feed_AfterBirth_BuildsAtOnce()
        {
            CommitOrbitingTip();
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), UndockUT + 2.0, out Dictionary<uint, GhostChain> _, out int _);

            Assert.Single(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
        }

        // A tip with no orbit to carry the vessel never gets a stand-in, deferred or not.
        [Fact]
        public void Feed_LandedTip_NeitherBuildsNorDefers()
        {
            CommitOrbitingTip(TerminalState.Landed);
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int _);

            Assert.Empty(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
        }

        // ---------------------------------------------------------------- the ship's own place before the first claim

        // todo MAP-STAND-IN-NAMED-AFTER-THE-LAST-FLIGHT: a depot a miner docks with much later
        private const uint Miner = 1119998887u;
        private const string DepotRecId = "depot-own-flight";

        private static void CommitMinerTip(bool plays = true)
        {
            RecordingStore.AddCommittedInternal(new Recording
            {
                RecordingId = TipId, VesselName = "Miner", VesselPersistentId = Miner,
                ExplicitStartUT = UndockUT, ExplicitEndUT = SpawnUT,
                TerminalStateValue = TerminalState.Orbiting, PlaybackEnabled = plays,
            });
        }

        private static void CommitDepotFlight(string id, double startUT, double endUT, TerminalState terminal)
        {
            RecordingStore.AddCommittedInternal(new Recording
            {
                RecordingId = id, VesselName = "Depot", VesselPersistentId = Lander,
                RecordedVesselGuid = "0ca84f8005b34d658a54cb879e2fbfac",
                ExplicitStartUT = startUT, ExplicitEndUT = endUT, TerminalStateValue = terminal,
            });
        }

        [Fact]
        public void BeforeTheFirstClaim_TheShipIsWhereItsOwnLastFlightLeftIt_ThenTheTipTakesOver()
        {
            CommitMinerTip();
            CommitDepotFlight("depot-older", VisitStartUT - 900, VisitStartUT - 800, TerminalState.Orbiting);
            CommitDepotFlight(DepotRecId, VisitStartUT - 500, VisitStartUT - 400, TerminalState.Orbiting);
            CommitDepotFlight("depot-later", UndockUT - 50, UndockUT - 40, TerminalState.Landed);
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;
            Assert.Equal(new List<string> { Lander + "|" + DepotRecId }, created);

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT - 100.0, 0.0);
            Assert.Single(created);
            Assert.Empty(removed);

            flight.SpawnHost.CreateDueChainMapStandIns(SpawnUT - 0.01, 1.0);
            Assert.Equal(new List<uint> { Lander }, removed);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in leaves its own orbit: chain=2747893727"));
            // The tip plays now and shows itself; no stand-in beside it.
            Assert.Single(created);
        }

        [Fact]
        public void AtTheFirstClaim_NothingElseShowsIt_TheTipsStandInTakesItsPlaceAtOnce()
        {
            CommitMinerTip(plays: false);
            CommitDepotFlight(DepotRecId, VisitStartUT - 500, VisitStartUT - 400, TerminalState.Orbiting);
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT, 0.0);
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 1.0, 1.0);

            Assert.Equal(new List<uint> { Lander }, removed);
            Assert.Equal(new List<string> { Lander + "|" + DepotRecId, Lander + "|" + TipId }, created);
        }

        [Fact]
        public void BeforeTheFirstClaim_NoOrbitOfItsOwn_NothingIsDrawnUnderTheOtherShipsName()
        {
            CommitMinerTip();
            CommitDepotFlight(DepotRecId, VisitStartUT - 500, VisitStartUT - 400, TerminalState.Landed);
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT - 100.0, 0.0);
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT - 90.0, 10.0);

            Assert.Empty(created);
            Assert.Single(logLines, l => l.Contains("Chain map stand-in waits"));
            Assert.Equal(1, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in waits: chain=2747893727")
                && l.Contains("reason=no-own-place-before-first-claim"));
        }

        [Fact]
        public void StandInRecording_FromTheFirstClaimOnTheTip_BeforeItNeverAnotherShip()
        {
            var tip = new Recording { RecordingId = TipId, VesselPersistentId = Miner,
                TerminalStateValue = TerminalState.Orbiting };
            var none = new List<Recording>();
            Assert.Same(tip, ParsekFlightSpawnHost.ResolveChainStandInRecording(LanderChain(), tip, none, UndockUT));
            Assert.Null(ParsekFlightSpawnHost.ResolveChainStandInRecording(LanderChain(), tip, none, VisitStartUT));
            // Another launch of the same craft is not the ship.
            var other = new Recording { RecordingId = "other", VesselPersistentId = Lander,
                RecordedVesselGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                ExplicitStartUT = 10, ExplicitEndUT = 20, TerminalStateValue = TerminalState.Orbiting };
            Assert.Null(ParsekFlightSpawnHost.ResolveChainStandInRecording(
                LanderChain(), tip, new List<Recording> { other }, VisitStartUT));
            // The same ship's own tip serves while nothing older is recorded.
            tip.VesselPersistentId = Lander;
            Assert.Same(tip, ParsekFlightSpawnHost.ResolveChainStandInRecording(LanderChain(), tip, none, VisitStartUT));
        }

        // ---------------------------------------------------------------- held out of the world

        private static ReFlyHoldEntry HoldEntry(uint pid)
        {
            return new ReFlyHoldEntry
            {
                Pid = pid,
                LaunchGuid = "0ca84f8005b34d658a54cb879e2fbfac",
                FirstClaimUT = UndockUT,
                Evidence = RewindVesselHold.EvidenceChain,
            };
        }

        private static void HoldByRewind(uint pid)
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold
                {
                    Entry = HoldEntry(pid),
                    VesselName = "Duna 4 - CL Test 1 Lander",
                    Snapshot = new ConfigNode("VESSEL"),
                },
            }, "test");
        }

        private static void NothingInScene()
        {
            VesselGhoster.ResolveClaimedVesselForTesting = pid => null;
        }

        [Fact]
        public void Evidence_InSceneGhostedHeld_AndNone()
        {
            var pids = new List<uint> { Lander };
            Func<uint, bool> no = pid => false;
            Func<uint, bool> yes = pid => pid == Lander;
            Assert.Equal(ParsekFlightSpawnHost.ClaimedVesselExistsInScene,
                ParsekFlightSpawnHost.ResolveClaimedVesselExistsEvidence(pids, yes, no, null));
            Assert.Equal(ParsekFlightSpawnHost.ClaimedVesselExistsGhosted,
                ParsekFlightSpawnHost.ResolveClaimedVesselExistsEvidence(pids, no, yes, null));
            Assert.Equal(ParsekFlightSpawnHost.ClaimedVesselExistsHeld,
                ParsekFlightSpawnHost.ResolveClaimedVesselExistsEvidence(
                    pids, no, no, new HashSet<uint> { Lander }));
            Assert.Null(ParsekFlightSpawnHost.ResolveClaimedVesselExistsEvidence(
                pids, no, no, new HashSet<uint> { 42u }));
            Assert.Null(ParsekFlightSpawnHost.ResolveClaimedVesselExistsEvidence(null, yes, yes, null));
        }

        // catches: a station that existed at the rewind UT, which the plain rewind (or the
        // Discard Re-fly load) took out of flightState at OnLoad because a later mission docks
        // to it, losing its map icon until the dock.
        [Fact]
        public void Feed_RewindHeldVessel_NotInScene_BuildsStandInAtOnce()
        {
            CommitOrbitingTip();
            NothingInScene();
            HoldByRewind(Lander);
            ParsekFlight flight = Flight(new VesselGhoster());

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);

            Assert.Equal(0, ghosted);
            Assert.True(active.ContainsKey(Lander));
            Assert.Equal(new List<string> { Lander + "|" + TipId }, created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.DoesNotContain(logLines, l => l.Contains("Chain map stand-in deferred"));
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain map stand-in built before the first claim: chain=2747893727")
                && l.Contains("evidence=held"));
        }

        // A Re-Fly invoke hold of this flight (the host's own set).
        [Fact]
        public void Feed_ReFlyInvokeHeldVessel_NotInScene_BuildsStandInAtOnce()
        {
            CommitOrbitingTip();
            NothingInScene();
            ParsekFlight flight = Flight(new VesselGhoster());
            FieldInfo f = typeof(ParsekFlight).GetField("reFlyInvokeHolds",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(f);
            f.SetValue(flight, new Dictionary<uint, ChainClaimedVessel>
            {
                { Lander, new ChainClaimedVessel { Pid = Lander, FirstClaimUT = UndockUT } },
            });

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int _);

            Assert.Single(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
        }

        // A reload mid Re-Fly: the session marker's saved invoke holds, re-taken after the feed.
        [Fact]
        public void Feed_ReFlyMarkerInvokeHold_NotInScene_BuildsStandInAtOnce()
        {
            CommitOrbitingTip();
            NothingInScene();
            var marker = new ReFlySessionMarker { SessionId = "sess_csb_hold" };
            marker.InvokeHolds.Add(HoldEntry(Lander));
            ParsekScenario.SetInstanceForTesting(new ParsekScenario { ActiveReFlySessionMarker = marker });
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int _);

            Assert.Single(created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
        }

        // A hold of some other vessel does not make the chain's own vessel exist.
        [Fact]
        public void Feed_UnheldAbsentVessel_BeforeBirth_StillDefers()
        {
            CommitOrbitingTip();
            NothingInScene();
            HoldByRewind(42u);
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int _);

            Assert.Empty(created);
            Assert.Equal(1, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in deferred: chain=2747893727")
                && l.Contains("reason=before-vessel-born"));
        }

        // The re-evaluation after a commit: the first feed despawned the claimed vessel, so it is
        // ghosted, not unborn; the stand-in is built again and no deferred line is written.
        [Fact]
        public void Feed_ReEvaluation_AfterFirstFeedDespawned_BuildsAgain_NoDeferredLine()
        {
            CommitOrbitingTip();
            LanderInScene("0ca84f8005b34d658a54cb879e2fbfac");
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int _);
            Assert.True(ghoster.IsGhosted(Lander));
            NothingInScene();

            int ghosted = flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> _, out int _);

            Assert.Equal(0, ghosted);
            Assert.Equal(2, created.Count);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.DoesNotContain(logLines, l => l.Contains("Chain map stand-in deferred"));
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in built before the first claim")
                && l.Contains("evidence=ghosted"));
        }

        // ---------------------------------------------------------------- the lane's preset

        private static RecordingTree MaterializePreset(double saveUT)
        {
            RecordingBuilder[] builders = SyntheticRecordingTests.ChainBornLaterTree(saveUT);
            RecordingTree tree = ScenarioWriter.MaterializeTree(builders);
            for (int i = 0; i < builders.Length; i++)
            {
                Recording rec = tree.Recordings[builders[i].GetRecordingId()];
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(builders[i].BuildTrajectoryNode(), rec);
            }
            return tree;
        }

        // CSB-1's host shape: the walker builds a non-terminated BACKGROUND_EVENT chain whose
        // vessel is born 30 s after the save, ending Orbiting, and the flight feed at the
        // save's clock defers its stand-in and builds it at the birth.
        [Fact]
        public void ChainBornLaterPreset_ChainIsBornAfterTheSave_FeedDefersThenBuildsAtBirth()
        {
            double saveUT = SyntheticRecordingTests.SinglePointHoldSaveUT;
            RecordingTree tree = MaterializePreset(saveUT);
            uint pid = SyntheticRecordingTests.ChainBornLaterLanderPid;
            Recording tip = tree.Recordings[SyntheticRecordingTests.ChainBornLaterTipRecordingId];
            Assert.True(GhostingTriggerClassifier.HasGhostingTriggerEvents(tip));
            Assert.DoesNotContain(pid, GhostChainWalker.GetRootLineageVesselPids(tree));

            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, saveUT, null);

            Assert.Single(chains);
            GhostChain chain = chains[pid];
            Assert.Equal("BACKGROUND_EVENT", chain.Links[0].interactionType);
            Assert.Equal(SyntheticRecordingTests.ChainBornLaterTipRecordingId, chain.TipRecordingId);
            Assert.Equal(saveUT + SyntheticRecordingTests.ChainBornLaterBirthOffsetSeconds, chain.GhostStartUT, 6);
            Assert.Equal(chain.GhostStartUT + SyntheticRecordingTests.ChainBornLaterWindowSeconds, chain.SpawnUT, 6);
            Assert.False(chain.IsTerminated);
            Assert.True(GhostChainWalker.ShouldGhostChainAtUT(chain, saveUT));

            RecordingStore.AddCommittedInternal(tip);
            Assert.True(ParsekFlightSpawnHost.ShouldCreateGhostMapVesselForChainTip(tip));
            ParsekFlight flight = Flight(new VesselGhoster());
            flight.SpawnHost.FilterAndGhostChains(
                chains, saveUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;
            Assert.Empty(created);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in deferred: chain=" + pid)
                && l.Contains("vessel=\"CSB Lander\" tip=csb-lander-rec reason=before-vessel-born ut=421.2 ghostStartUT=451.2 spawnUT=571.2"));

            flight.SpawnHost.CreateDueChainMapStandIns(saveUT + 29.0, 0.0);
            Assert.Empty(created);
            // At the birth the vessel's own recording plays: its own ghost is the vessel, so
            // the stand-in stays held for the whole window (todo CHAIN-STAND-IN-BESIDE-RECORDING-GHOST).
            flight.SpawnHost.CreateDueChainMapStandIns(saveUT + 31.0, 0.0);
            Assert.Empty(created);
            Assert.Equal(1, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in held: chain=" + pid)
                && l.Contains("vessel=\"CSB Lander\" tip=csb-lander-rec rec=csb-lander-rec by=playback ut=452.2 ghostStartUT=451.2 spawnUT=571.2"));
            Assert.DoesNotContain(logLines, l => l.Contains("Chain map stand-in due: chain=" + pid));
            flight.SpawnHost.CreateDueChainMapStandIns(chain.SpawnUT - 1.0, 100.0);
            Assert.Empty(created);
        }

        // ---------------------------------------------------------------- beside its own recording
        // todo CHAIN-STAND-IN-BESIDE-RECORDING-GHOST: the stand-in on the tip's final orbit and
        // the vessel's own recording ghost drew the same vessel twice (CSB-1 at the birth, the
        // owner's Duna 4 rewatch for the whole lander flight).

        private static Recording OwnRecording(string id, double startUT, double endUT,
            uint pid = Lander, string guid = "0ca84f8005b34d658a54cb879e2fbfac")
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Duna 4 - CL Test 1 Lander",
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
            };
        }

        // ---------------------------------------------------------------- recorded before now
        // todo CHAIN-STAND-IN-REFLY-SCRUBBED-VESSEL-UNBORN (lane CI-2): a Re-Fly's save scrub
        // removes another slot's vessel before the scene loads and no hold names it, yet its
        // own earlier recording proves it was born before the clock.

        [Fact]
        public void RecordedEvidence_StartedRecordingOfTheClaim_NotLaterAnotherLaunchOrSpanless()
        {
            GhostChain chain = LanderChain();
            var pids = new List<uint> { Lander };
            const double ut = VisitStartUT;

            Assert.Equal(ParsekFlightSpawnHost.ClaimedVesselExistsRecorded,
                ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids,
                    new List<Recording> { OwnRecording("early", ut - 500.0, ut - 100.0) }, ut));
            Assert.Equal(ParsekFlightSpawnHost.ClaimedVesselExistsRecorded,
                ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids,
                    new List<Recording> { OwnRecording("unknown-guid", ut - 500.0, ut + 100.0, guid: null) }, ut));
            Assert.Null(ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids,
                new List<Recording> { OwnRecording("later", ut + 1.0, UndockUT) }, ut));
            Assert.Null(ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids,
                new List<Recording> { OwnRecording("other-launch", ut - 500.0, ut - 100.0,
                    guid: "ffffffffffffffffffffffffffffffff") }, ut));
            Assert.Null(ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids,
                new List<Recording> { OwnRecording("other-pid", ut - 500.0, ut - 100.0, pid: 42u) }, ut));
            Assert.Null(ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids,
                new List<Recording> { new Recording { RecordingId = "spanless", VesselPersistentId = Lander } }, ut));
            Assert.Null(ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids, null, ut));
        }

        [Fact]
        public void RecordedEvidence_FoldedInClaim_ReadsTheClaimsOwnGuid()
        {
            GhostChain chain = LanderChain();
            const uint station = 3620499050u;
            const string stationGuid = "97813bb6a1b2c3d4e5f60718293a4b5c";
            chain.AddClaimedVessel(station, stationGuid, UndockUT);
            var pids = new List<uint> { station };
            const double ut = VisitStartUT;

            Assert.Equal(ParsekFlightSpawnHost.ClaimedVesselExistsRecorded,
                ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids,
                    new List<Recording> { OwnRecording("station", ut - 500.0, ut - 100.0, station, stationGuid) }, ut));
            Assert.Null(ParsekFlightSpawnHost.ResolveClaimedVesselRecordedEvidence(chain, pids,
                new List<Recording> { OwnRecording("station-as-lander-guid", ut - 500.0, ut - 100.0, station) }, ut));
        }

        [Fact]
        public void Feed_ScrubbedVesselWithEarlierRecording_NotInSceneNorHeld_BuildsStandInAtOnce()
        {
            CommitOrbitingTip();
            RecordingStore.AddCommittedInternal(OwnRecording("lander-earlier", VisitStartUT - 500.0, VisitStartUT - 100.0));
            NothingInScene();
            ParsekFlight flight = Flight(new VesselGhoster());

            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);

            // On the orbit of that earlier recording: the tip's is where it goes later.
            Assert.Equal(new[] { Lander + "|lander-earlier" }, created);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.True(active.ContainsKey(Lander));
            Assert.DoesNotContain(logLines, l => l.Contains("Chain map stand-in deferred"));
            Assert.Contains(logLines, l => l.Contains("Chain claimed vessel recorded before now: pid=2747893727")
                && l.Contains("rec=lander-earlier"));
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in built before the first claim")
                && l.Contains("evidence=recorded"));
        }

        [Fact]
        public void OwnRecording_TipPidAndTipChainPieces_NotAnotherLaunchOrAnEarlierPiece()
        {
            GhostChain chain = LanderChain();
            var tip = new Recording { RecordingId = TipId, ChainId = "c1", TreeId = "t1" };

            Assert.True(ParsekFlightSpawnHost.IsChainOwnRecording(chain, tip, tip));
            Assert.True(ParsekFlightSpawnHost.IsChainOwnRecording(chain, tip, OwnRecording("a", 1, 2)));
            Assert.True(ParsekFlightSpawnHost.IsChainOwnRecording(chain, tip, OwnRecording("b", 1, 2, guid: null)));
            Assert.False(ParsekFlightSpawnHost.IsChainOwnRecording(
                chain, tip, OwnRecording("c", 1, 2, guid: "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")));
            Assert.False(ParsekFlightSpawnHost.IsChainOwnRecording(chain, tip, OwnRecording("d", 1, 2, pid: 42u)));

            Recording piece = OwnRecording("e", UndockUT, UndockUT + 5.0, pid: 7u);
            piece.ChainId = "c1";
            piece.TreeId = "t1";
            Assert.True(ParsekFlightSpawnHost.IsChainOwnRecording(chain, tip, piece));
            Recording earlier = OwnRecording("f", UndockUT - 50.0, UndockUT - 1.0, pid: 7u);
            earlier.ChainId = "c1";
            earlier.TreeId = "t1";
            Assert.False(ParsekFlightSpawnHost.IsChainOwnRecording(chain, tip, earlier));
        }

        [Fact]
        public void OwnRecordingShown_ByMapVessel_OrWhilePlaying_NotOutsideItsSpanOrWithPlaybackOff()
        {
            GhostChain chain = LanderChain();
            Recording rec = OwnRecording("own", UndockUT, UndockUT + 5.0);
            var list = new List<Recording> { rec };

            Assert.Equal("own", ParsekFlightSpawnHost.ResolveChainOwnRecordingShown(
                chain, null, list, UndockUT + 1.0, null, out bool byMap));
            Assert.False(byMap);
            Assert.Null(ParsekFlightSpawnHost.ResolveChainOwnRecordingShown(
                chain, null, list, UndockUT + 5.0, null, out byMap));
            Assert.Equal("own", ParsekFlightSpawnHost.ResolveChainOwnRecordingShown(
                chain, null, list, UndockUT + 9.0, new HashSet<string> { "own" }, out byMap));
            Assert.True(byMap);

            rec.PlaybackEnabled = false;
            Assert.Null(ParsekFlightSpawnHost.ResolveChainOwnRecordingShown(
                chain, null, list, UndockUT + 1.0, null, out byMap));
        }

        // The stand-in built at the load hides once the vessel's own recording has its map
        // vessel, and comes back only after the re-show delay with nothing showing the vessel.
        [Fact]
        public void PerFrame_BuiltStandIn_HiddenByOwnMapVessel_ReshownAfterTheDelay()
        {
            CommitOrbitingTip();
            ParsekFlight flight = Flight(new VesselGhoster());
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), UndockUT + 2.0, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;
            Assert.Single(created);
            Assert.Equal(1, flight.SpawnHost.BuiltChainMapStandInCount);

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 3.0, 10.0);
            Assert.Empty(removed);

            mapVesselRecordingIds.Add(TipId);
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 4.0, 11.0);
            Assert.Equal(new List<uint> { Lander }, removed);
            Assert.Equal(0, flight.SpawnHost.BuiltChainMapStandInCount);
            Assert.Equal(1, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("[Ghoster]")
                && l.Contains("Chain map stand-in hidden: chain=2747893727")
                && l.Contains("rec=" + TipId + " by=map-vessel"));

            // Still shown: nothing happens.
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 5.0, 12.0);
            Assert.Single(created);
            Assert.Single(removed);

            // The map vessel goes for one frame and comes back: no blink.
            mapVesselRecordingIds.Clear();
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 5.1, 12.1);
            mapVesselRecordingIds.Add(TipId);
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 5.2, 12.2);
            mapVesselRecordingIds.Clear();
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 5.3, 12.3);
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 5.4, 12.6);
            Assert.Single(created);

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 5.5, 12.81);
            Assert.Equal(2, created.Count);
            Assert.Equal(1, flight.SpawnHost.BuiltChainMapStandInCount);
            Assert.Equal(0, flight.SpawnHost.DeferredChainMapStandInCount);
            Assert.Contains(logLines, l => l.Contains("Chain map stand-in due: chain=2747893727")
                && l.Contains("no recording of the vessel shows it now"));
        }

        // The mirror at the birth: a stand-in waiting for its vessel is held, never built, while
        // the vessel's own recording plays, and comes once that recording ended (a gap before the
        // tip) after the delay.
        [Fact]
        public void PerFrame_DeferredStandIn_HeldWhileOwnRecordingPlays_BuiltInTheGapAfterIt()
        {
            CommitOrbitingTip();
            RecordingStore.AddCommittedInternal(OwnRecording("lander-early", UndockUT, UndockUT + 4.0));
            ParsekFlight flight = Flight(new VesselGhoster());
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 1.0, 1.0);
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 2.0, 2.0);
            Assert.Empty(created);
            Assert.Single(logLines.FindAll(l => l.Contains("Chain map stand-in held: chain=2747893727")
                && l.Contains("rec=lander-early by=playback")));

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 4.0, 3.0);
            Assert.Empty(created);
            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 5.0, 3.6);
            Assert.Equal(new List<string> { Lander + "|" + TipId }, created);
        }

        // A Re-Fly suppressed or superseded recording is out of the effective set: the stand-in
        // is not held for it.
        [Fact]
        public void PerFrame_OwnRecordingWithPlaybackOff_DoesNotHoldTheStandIn()
        {
            CommitOrbitingTip();
            Recording off = OwnRecording("lander-off", UndockUT, UndockUT + 4.0);
            off.PlaybackEnabled = false;
            RecordingStore.AddCommittedInternal(off);
            ParsekFlight flight = Flight(new VesselGhoster());
            flight.SpawnHost.FilterAndGhostChains(
                Feed(), VisitStartUT, out Dictionary<uint, GhostChain> active, out int _);
            flight.activeGhostChains = active;

            flight.SpawnHost.CreateDueChainMapStandIns(UndockUT + 1.0, 1.0);

            Assert.Single(created);
            Assert.DoesNotContain(logLines, l => l.Contains("Chain map stand-in held"));
        }

        // The wiring: the per-frame playback asks for due stand-ins every frame.
        [Fact]
        public void TimelinePlayback_CallsCreateDueChainMapStandIns()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(System.IO.Path.Combine(root, "Source", "Parsek")));
            int at = src.IndexOf("internal void UpdateTimelinePlaybackViaEngine()", StringComparison.Ordinal);
            Assert.True(at >= 0, "UpdateTimelinePlaybackViaEngine not found");
            int next = src.IndexOf("host.policy.RunSpawnDeathChecks();", at, StringComparison.Ordinal);
            Assert.True(next > at, "RunSpawnDeathChecks not found after UpdateTimelinePlaybackViaEngine");
            string body = src.Substring(at, next - at);
            Assert.Contains("host.SpawnHost.CreateDueChainMapStandIns(currentUT, Time.realtimeSinceStartup);", body);
        }
    }
}
