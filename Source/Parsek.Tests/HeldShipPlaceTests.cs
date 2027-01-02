using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A chain tip and a ship a rewind holds come back only where nothing real stands, loaded or not. A
    /// held ship whose place is taken goes beside it or waits; it is never lost.
    /// </summary>
    [Collection("Sequential")]
    public class HeldShipPlaceTests : IDisposable
    {
        private const uint Pid = 4711u;
        private const string Guid = "aaaabbbbccccddddeeeeffff00001111";
        private const double R = 600000.0;
        private readonly List<string> logLines = new List<string>();

        public HeldShipPlaceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RewindVesselHold.ResetForTesting();
            SpawnPlaceWait.ResetForTesting();
            SpawnPlaceWait.RealTimeOverrideForTesting = () => now;
            SpawnPlaceWait.VesselCountOverrideForTesting = () => vessels;
        }

        private float now = 100f;
        private int vessels = 7;

        public void Dispose()
        {
            SpawnPlaceWait.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode Ship(string type = "Ship", string sit = "LANDED")
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("name", "Base Alpha");
            v.AddValue("type", type);
            v.AddValue("sit", sit);
            v.AddValue("lat", "1.5");
            v.AddValue("lon", "-70.25");
            v.AddValue("alt", "66.5");
            v.AddValue("rot", "0,0,0,1");
            v.AddNode("PART").AddValue("name", "mk1pod.v2");
            return v;
        }

        private static RewindVesselHold.Hold Held(
            double claimUT = 500, string evidence = ReFlyInvokeHold.EvidenceRescue, string rec = "rec-rescue")
            => new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry
                    { Pid = Pid, LaunchGuid = Guid, FirstClaimUT = claimUT, Evidence = evidence, RecordingId = rec },
                VesselName = "Base Alpha", Snapshot = Ship(), HeldAtUT = 200,
            };

        // ---- who stands in the place ----

        [Fact]
        public void TheShipThatTakesThePlaceIsNamed_NotOneThatOnlyStandsNear()
        {
            var tip = new Recording { RecordingId = "tip", VesselName = "Base Alpha" };
            var beside = new LandedSpot(1.5 + 8.0 / (Math.PI * R / 180.0), -70.25, default, takesPlace: false) { Who = "'Near' (pid=1)" };
            Assert.False(VesselSpawner.IsPlaceTaken(tip, R, 1.5, -70.25, new List<LandedSpot> { beside }, default,
                "chain-tip", out double nearest, out _));
            Assert.Equal(8.0, nearest, 1);
            Assert.DoesNotContain(logLines, l => l.Contains("Place taken"));

            var inIt = new LandedSpot(1.5, -70.25, default, takesPlace: true) { Who = "'Island Plane' (pid=2)" };
            Assert.True(VesselSpawner.IsPlaceTaken(tip, R, 1.5, -70.25, new List<LandedSpot> { beside, inIt }, default,
                "chain-tip", out _, out LandedSpot taker));
            Assert.Equal("'Island Plane' (pid=2)", taker.Who);
            Assert.Single(logLines.FindAll(l => l.Contains("[Spawner]") && l.Contains("Place taken: 'Base Alpha' rec=tip site=chain-tip")
                && l.Contains("by 'Island Plane' (pid=2)")));
        }

        // ---- a held ship: beside or wait ----

        [Theory]
        [InlineData(false, true, false, false)]
        [InlineData(true, true, false, true)]   // its place is a pad: what stands there is about to leave
        [InlineData(false, false, false, true)] // no spot beside it
        [InlineData(false, true, true, true)]   // the spot beside it is on a pad
        public void ATakenPlace_BesideItOnlyAwayFromALaunchSite(bool onSite, bool found, bool spotOnSite, bool waits)
            => Assert.Equal(waits, VesselSpawner.HeldShipWaits(onSite, found, spotOnSite));

        [Fact]
        public void TheCopyIsMovedOnlyWhenTheShipGoesBeside_AndTheHoldKeepsItsOwn()
        {
            ConfigNode own = Ship();
            Assert.Same(own, default(HeldShipPlace).PutInto(own));
            Assert.Same(own, new HeldShipPlace { Taken = true, Waits = true, Latitude = 9 }.PutInto(own));
            ConfigNode moved = new HeldShipPlace
            {
                Taken = true, Latitude = 1.5005, Longitude = -70.25, Altitude = 67.125, Rotation = new Quaternion(0.5f, 0.5f, 0.5f, 0.5f),
            }.PutInto(own);
            Assert.Equal("1.5", own.GetValue("lat"));
            Assert.Equal("1.5005", moved.GetValue("lat"));
            Assert.Equal("67.125", moved.GetValue("alt"));
            Assert.Equal("0.5,0.5,0.5,0.5", moved.GetValue("rot"));
            Assert.Equal("mk1pod.v2", moved.GetNode("PART").GetValue("name"));
        }

        [Fact]
        public void TheStandInOfAHeldShip_KnowsHowItStands()
        {
            Recording lander = VesselSpawner.HeldShipStandIn(
                Held(), CapturedWorldVessel.FromVesselNode(Ship(), isGhost: false), null);
            Assert.Equal(TerminalState.Landed, lander.TerminalStateValue);
            Assert.True(string.IsNullOrEmpty(lander.EvaCrewName));
            Recording boat = VesselSpawner.HeldShipStandIn(
                Held(), CapturedWorldVessel.FromVesselNode(Ship(sit: "SPLASHED"), isGhost: false), new Recording { RecordingId = "own" });
            Assert.Equal(TerminalState.Splashed, boat.TerminalStateValue);
            Assert.Equal("own", boat.RecordingId);
            Assert.Equal("Base Alpha", VesselSpawner.HeldShipStandIn(
                Held(), CapturedWorldVessel.FromVesselNode(Ship("EVA"), isGhost: false), null).EvaCrewName);
        }

        // ---- F3: the release of a due hold ----

        [Fact]
        public void ADueShipWhosePlaceIsTaken_StaysHeldUntilItIsFree()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Held() }, "test");
            bool taken = true;
            int asked = 0, prepared = 0, spawned = 0;
            int Pass(double ut) => RewindVesselHold.ReleaseDueRescuePods(ut, n => false, pid => prepared++,
                (h, left) => { spawned++; return 99u; }, waitsForPlace: h => { asked++; return taken; });

            Assert.True(RewindVesselHold.HasDueHoldNotYetAsked(RewindVesselHold.Holds, 600));
            Assert.Equal(0, Pass(600));
            Assert.Equal(0, Pass(601));
            Assert.Equal(2, asked);
            Assert.Equal(0, prepared + spawned);
            Assert.True(Assert.Single(RewindVesselHold.Holds).WaitsForPlace);
            Assert.False(RewindVesselHold.HasDueHoldNotYetAsked(RewindVesselHold.Holds, 601));
            Assert.Single(logLines.FindAll(l => l.Contains("Rescue pod release pass: due=1 released=0") && l.Contains("waitForPlace=1")));

            taken = false;
            Assert.Equal(1, Pass(700));
            Assert.Equal(1, spawned);
            Assert.Equal(1, prepared);
            Assert.Empty(RewindVesselHold.Holds);
        }

        // A ship on a launch pad waits for the Space Center while the player is in flight, but not one whose own
        // later flight starts there: that flight's replay takes it over, and its place is never asked for.
        [Fact]
        public void ADueShipALaterFlightUses_IsHandedToIt_WithoutAskingForItsPlace()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Held() }, "test");
            RewindVesselHold.Hold hold = RewindVesselHold.Holds[0];
            var flight = new ReFlyHoldEntry { Pid = hold.Entry.Pid, FirstClaimUT = 900, RecordingId = "rec-next",
                Evidence = ReFlyInvokeHold.EvidenceFlies };
            flight.FlyingRecordingIds.Add("rec-next");
            int asked = 0, spawned = 0;
            foreach (double ut in new[] { 600.0, 899.0, 901.0 })
                RewindVesselHold.RunRescuePodReleasePass(ut, false, new List<GameAction>(), null, null,
                    (h, left) => { spawned++; return 99u; }, nextUseOf: h => flight,
                    waitsForPlace: h => { asked++; return true; });
            Assert.Equal(0, asked + spawned);
            Assert.False(hold.WaitsForPlace);
            Assert.Equal(900.0, hold.Entry.FirstClaimUT);
            Assert.Equal("rec-next", hold.Entry.RecordingId);
        }

        // ---- F4: a ship no flight uses any more ----

        [Fact]
        public void AShipNoFlightUses_WaitsForItsPlace_AndAFailedReturnKeepsIt()
        {
            RewindVesselHold.Hold hold = Held(900, ReFlyInvokeHold.EvidenceFlies, "rec-deleted");
            hold.Entry.FlyingRecordingIds.Add("rec-deleted");
            Assert.False(RewindVesselHold.IsRescuePodDue(hold, 1000));
            RewindVesselHold.WaitForItsPlace(hold, 400);
            Assert.True(RewindVesselHold.IsUnusedShip(hold));
            Assert.True(RewindVesselHold.IsRescuePodDue(hold, 400));
            Assert.Equal(200.0, hold.Entry.FirstClaimUT);
            Assert.False(RewindVesselHold.IsUnusedShip(Held()));

            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { hold }, "test");
            Assert.Equal(0, RewindVesselHold.ReleaseDueRescuePods(400, n => false, null, (h, left) => 0u));
            Assert.Same(hold, Assert.Single(RewindVesselHold.Holds));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("could not be put back, its hold stays"));
            // Tried again, but not every frame.
            Assert.True(RewindVesselHold.HasDueRescuePod(RewindVesselHold.Holds, 401));
            Assert.False(RewindVesselHold.HasDueHoldNotYetAsked(RewindVesselHold.Holds, 401));
            Assert.Equal(1, RewindVesselHold.ReleaseDueRescuePods(405, n => false, null, (h, left) => Pid));
            Assert.Empty(RewindVesselHold.Holds);
        }

        // ---- a rewind or a load while it waits ----

        [Fact]
        public void AWaitingShipIsCarriedToATimeAfterItsDate_TheSaveKeepsThat()
        {
            RewindVesselHold.Hold hold = Held(500);
            var world = new List<(uint pid, string guid)>();
            List<RewindVesselHold.Hold> Carried(RewindVesselHold.Hold h, List<(uint pid, string guid)> w) =>
                RewindVesselHold.CarryRescueHolds(new List<RewindVesselHold.Hold> { h }, null, 800, w);
            // Its date has passed and it does not wait: it was put back before the landing.
            Assert.Empty(Carried(hold, world));
            hold.WaitsForPlace = true;
            Assert.Single(Carried(hold, world));
            Assert.Empty(Carried(hold, new List<(uint pid, string guid)> { (Pid, Guid) }));

            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { hold }, "test");
            var node = new ConfigNode("PARSEK");
            RewindVesselHold.SaveInto(node);
            Assert.True(Assert.Single(RewindVesselHold.LoadFrom(node)).WaitsForPlace);
            hold.WaitsForPlace = false;
            var plain = new ConfigNode("PARSEK");
            RewindVesselHold.SaveInto(plain);
            Assert.DoesNotContain(RewindVesselHold.WaitsForPlaceKey, plain.ToString());
        }

        [Fact]
        public void ALoadOfASaveFromBeforeNothingUsedIt_KeepsTheWaitingHold()
        {
            RewindVesselHold.Hold waiting = Held(900, ReFlyInvokeHold.EvidenceFlies);
            RewindVesselHold.WaitForItsPlace(waiting, 400);
            var saved = new List<RewindVesselHold.Hold> { Held(900, ReFlyInvokeHold.EvidenceFlies) };
            Assert.Same(waiting, Assert.Single(RewindVesselHold.MergeRescueHoldsFromSave(
                new List<RewindVesselHold.Hold> { waiting }, saved)));
            // A save written after it was put back holds nothing: the ship is in that world.
            Assert.Empty(RewindVesselHold.MergeRescueHoldsFromSave(new List<RewindVesselHold.Hold> { waiting }, null));
        }

        // ---- one ship, not two: the hold and the end of the ship's own recording ----

        private static Recording OwnFlight(uint pid = Pid, string guid = Guid)
        {
            var rec = new Recording
            {
                RecordingId = "rec-own", VesselName = "Base Alpha", VesselPersistentId = pid, RecordedVesselGuid = guid,
                ExplicitStartUT = 50, ExplicitEndUT = 150, TerminalStateValue = TerminalState.Landed,
                VesselSnapshot = Ship(), PlaybackEnabled = true,
                Points = new List<TrajectoryPoint>
                    { new TrajectoryPoint { ut = 50, bodyName = "Kerbin" }, new TrajectoryPoint { ut = 150, bodyName = "Kerbin" } },
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        private static (bool needsSpawn, string reason) EndSpawn(Recording rec)
            => GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false, null, false, nowUT: 400);

        [Theory]
        [InlineData(Pid, Guid)]                                // the ship as it was recorded
        [InlineData(99u, "99999999999999999999999999999999")]  // as Parsek had put it back once
        public void AShipNoFlightUses_ComesBackOnce_ByItsHoldOnly(uint heldPid, string heldGuid)
        {
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            VesselNameStore.ResetForTesting();
            try
            {
                Recording rec = OwnFlight();
                if (heldPid != Pid)
                    VesselNameStore.AddLink(heldGuid, Guid, VesselIdentityLinkKind.Spawn, "test");
                Assert.True(EndSpawn(rec).needsSpawn);
                RewindVesselHold.Hold hold = Held(900, ReFlyInvokeHold.EvidenceFlies, null);
                hold.Entry.Pid = heldPid;
                hold.Entry.LaunchGuid = heldGuid;
                RewindVesselHold.WaitForItsPlace(hold, 400);
                RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { hold }, "test");
                Assert.Equal((false, GhostPlaybackLogic.HeldForPlaceSpawnReason), EndSpawn(rec));

                bool taken = true;
                int Pass() => RewindVesselHold.RunRescuePodReleasePass(400, false, null, new List<(uint pid, string guid)>(), null,
                    (h, left) => 1234u, null, h => false, (h, pid) => ParsekScenario.NoteHeldShipStands(h, pid, 400),
                    waitsForPlace: h => taken);
                Assert.Equal(0, Pass());
                Assert.False(EndSpawn(rec).needsSpawn);
                taken = false;
                Assert.Equal(1, Pass());
                Assert.Empty(RewindVesselHold.Holds);
                Assert.False(EndSpawn(rec).needsSpawn);
                Assert.Equal(1234u, rec.SpawnedVesselPersistentId);
            }
            finally
            {
                RecordingStore.ResetForTesting();
                EffectiveState.ResetCachesForTesting();
                VesselNameStore.ResetForTesting();
            }
        }

        // Mirror: a hold of another launch of the same craft, and a hold that waits for a flight, leave the
        // recording's own end spawn alone.
        [Fact]
        public void AnotherLaunchesHold_DoesNotKeepTheShipAway()
        {
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            Recording rec = OwnFlight();
            RewindVesselHold.Hold other = Held(900, ReFlyInvokeHold.EvidenceFlies, null);
            other.Entry.LaunchGuid = "12121212121212121212121212121212";
            RewindVesselHold.WaitForItsPlace(other, 400);
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { other, Held() }, "test");
            Assert.True(EndSpawn(rec).needsSpawn);
            Assert.Equal(0, ParsekScenario.NoteUnusedShipStands(other, 5u, 400));
            Assert.Equal(0u, rec.SpawnedVesselPersistentId);
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        [Fact]
        public void AShipThatStandsUnderAnotherIdentityAlready_DoesNotWaitForItself()
        {
            const string putBack = "99999999999999999999999999999999";
            VesselNameStore.ResetForTesting();
            VesselNameStore.AddLink(putBack, Guid, VesselIdentityLinkKind.Spawn, "test");
            try
            {
                List<(uint pid, string guid)> World(string g) => new List<(uint pid, string guid)> { (99u, g) };
                Assert.True(RewindVesselHold.IsPutBackAlready(Guid, World(putBack)));
                Assert.True(RewindVesselHold.IsPutBackAlready(putBack, World(Guid)));
                Assert.False(RewindVesselHold.IsPutBackAlready(Guid, World("12121212121212121212121212121212")));
                Assert.False(RewindVesselHold.IsPutBackAlready(null, World(putBack)));
            }
            finally { VesselNameStore.ResetForTesting(); }
        }

        // ---- when the release pass runs ----

        [Fact]
        public void ADueShipIsAskedAtOnce_AWaitingOneByTheClock()
        {
            float now = 50f;
            SpawnPlaceWait.RealTimeOverrideForTesting = () => now;
            SpawnPlaceWait.VesselCountOverrideForTesting = () => 4;
            try
            {
                RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Held(500) }, "test");
                Assert.False(ParsekScenario.ShouldAskDueHolds(499));
                Assert.True(ParsekScenario.ShouldAskDueHolds(500));
                SpawnPlaceWait.NoteAsked(ParsekScenario.HeldShipsAskKey);
                RewindVesselHold.Holds[0].WaitsForPlace = true;
                Assert.False(ParsekScenario.ShouldAskDueHolds(501));
                now += SpawnPlaceWait.RetrySeconds;
                Assert.True(ParsekScenario.ShouldAskDueHolds(506));
                // Another ship becomes due meanwhile: it does not wait for the clock of the first.
                SpawnPlaceWait.NoteAsked(ParsekScenario.HeldShipsAskKey);
                RewindVesselHold.Hold second = Held(507);
                second.Entry.Pid = 5u;
                RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { RewindVesselHold.Holds[0], second }, "test");
                Assert.False(ParsekScenario.ShouldAskDueHolds(506));
                Assert.True(ParsekScenario.ShouldAskDueHolds(507));
            }
            finally { SpawnPlaceWait.ResetForTesting(); }
        }

        // ---- the release pass fails ----

        [Fact]
        public void APassThatFails_KeepsEveryDueShipForTheNextTry()
        {
            RewindVesselHold.Hold later = Held(900);
            later.Entry.Pid = 5u;
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Held(500), later }, "test");
            Assert.Equal(1, RewindVesselHold.KeepDueHoldsWaiting(600));
            Assert.Equal(2, RewindVesselHold.Holds.Count);
            Assert.False(RewindVesselHold.HasDueHoldNotYetAsked(RewindVesselHold.Holds, 600));
            Assert.False(later.WaitsForPlace);
        }

        // ---- F5: chain tips ----

        [Fact]
        public void AChainTipAsksForShipsThatAreNotLoadedToo()
        {
            string Read(string module, string file) => SourceScanText.ReadCode(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", module, file)).Replace("\r\n", "\n");
            string beside = Read("Controllers", "VesselSpawner.SpotBeside.cs");
            string ask = beside.Substring(beside.IndexOf(" AskPlace(", StringComparison.Ordinal));
            ask = ask.Substring(0, ask.IndexOf("\n        }", StringComparison.Ordinal));
            // Only a loaded blocker, or an end that is not on the ground, skips the ships that are not loaded.
            Assert.Contains("if (loaded.overlap || !standing)\n                return loaded;", ask);
            Assert.Contains("return IsPlaceTaken(rec, body.Radius, lat, lon, notLoaded,", ask);

            string tips = Read("Ghost", "VesselGhoster.cs");
            // The walk back is for an end off the ground, where every real ship counts by its orbit.
            Assert.Contains("if (!VesselSpawner.IsSurfaceTerminal(tipRecording.TerminalStateValue)\n"
                + "                    && ShouldRunWalkbackRescan(", tips);
            Assert.Contains("(pos, candidateUT, candidateRotation) => SpawnCollisionDetector.CheckOverlapOffTheGround(", tips);
        }

        // A landed chain tip whose place is taken waited for ever in flight, while the Space Center put the
        // same ship beside it (owner ruling 2026-12-29: exactly where it stood, else beside).
        [Theory]
        [InlineData(TerminalState.Landed, true, true)]
        [InlineData(TerminalState.Splashed, true, true)]
        [InlineData(TerminalState.Landed, false, false)]   // no spot beside it: it waits
        [InlineData(TerminalState.SubOrbital, true, false)] // does not stand: it walks back along its track
        public void ALandedChainTip_GoesBesideItsTakenPlace_AndWaitsOnlyWhenThereIsNoSpot(
            TerminalState end, bool spotThere, bool goesBeside)
        {
            var tip = new Recording { RecordingId = "tip", VesselName = "Base Alpha", TerminalStateValue = end, VesselSnapshot = Ship() };
            var turn = new Quaternion(0f, 0.5f, 0f, 0.8660254f);
            double lat = 1.5, lon = -70.25, alt = 66.5;
            Assert.Equal(goesBeside, VesselGhoster.TakeSpotBeside(tip, "Wreckage", "chain-tip",
                () => spotThere ? new SurfaceSpawnPlace
                {
                    Altitude = 70.25, GroundTurn = turn,
                    Spot = new SpawnCollisionDetector.DeOverlapResult { Latitude = 1.501, Longitude = -70.251, NudgeMeters = 12 },
                } : (SurfaceSpawnPlace?)null,
                ref lat, ref lon, ref alt, out Quaternion? groundTurn));
            Assert.Equal(goesBeside ? (1.501, -70.251, 70.25) : (1.5, -70.25, 66.5), (lat, lon, alt));
            Assert.Equal(goesBeside ? turn : (Quaternion?)null, groundTurn);
            // Its recording keeps its own place: the next return asks for that one again.
            Assert.Equal("1.5", tip.VesselSnapshot.GetValue("lat"));
            Assert.Equal(goesBeside, logLines.Exists(l => l.Contains("Chain tip 'Base Alpha' rec=tip comes back 12.0m from its place")));
        }

        [Theory]
        [InlineData("SpawnAtChainTip")]      // at once, when it comes due
        [InlineData("TrySpawnBlockedChain")] // and each time it is asked about again
        public void EveryQuestionOfAChainTipLooksBesideItsPlace(string question)
        {
            var method = ILCallSet.Method(typeof(VesselGhoster), question);
            Assert.Equal(1, ILCallSet.CallCount(method, typeof(VesselGhoster), "TakeSpotBeside"));
            Assert.Equal(1, ILCallSet.CallCount(method, typeof(VesselGhoster), "FindSpotBeside"));
        }

        // ---- the live halves ask before they put anything back ----

        [Fact]
        public void EveryReturnOfAHeldShipAsksForItsPlaceFirst()
        {
            string Read(string file) => SourceScanText.ReadCode(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "Controllers", file)).Replace("\r\n", "\n");
            string release = Read("ParsekScenario.RewindVesselHold.cs");
            Assert.Contains("hold => (place = AskPlaceOfHeldShip(hold, \"held-ship-release\", lookBeside: true)).Waits", release);
            Assert.Contains("place.PutInto(BuildReleasedCopy(hold, currentUT))", release);
            string carried = Read("ParsekScenario.CarriedHolds.cs");
            int ask = carried.IndexOf("AskPlaceOfHeldShip(unused[i],", StringComparison.Ordinal);
            int put = carried.IndexOf("if (!place.Waits\n                    && ReturnHeldShipToTheWorld(unused[i], place,", StringComparison.Ordinal);
            int wait = carried.IndexOf("RewindVesselHold.WaitForItsPlace(unused[i], cutoffUT);", StringComparison.Ordinal);
            Assert.True(ask >= 0 && ask < put && put < wait);
        }

        [Fact]
        public void HeldShipsAreAskedByTheClock_AndAPassThatFailsKeepsThem()
        {
            string release = SourceScanText.ReadCode(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "Controllers", "ParsekScenario.RewindVesselHold.cs"));
            Assert.Contains("if (!ShouldAskDueHolds(currentUT)) return;", release);
            Assert.Contains("SpawnPlaceWait.NoteAsked(HeldShipsAskKey);", release);
            Assert.DoesNotContain("frameCount", release);
            Assert.Contains("RewindVesselHold.KeepDueHoldsWaiting(currentUT)", release);
        }
    }
}
