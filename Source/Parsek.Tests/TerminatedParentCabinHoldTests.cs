using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// TERMINATED-PARENT-FREES-THE-KERBAL-IN-ITS-CABIN (game actions design 9.3): Bob left the ship in
    /// a cabin that flies on as a recording of its own, and the ship is terminated, or destroyed by
    /// another flight. Bob's hold ends with the cabin, never with the ship. Jeb stayed aboard.
    /// </summary>
    [Collection("Sequential")]
    public class TerminatedParentCabinHoldTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman", Bob = "Bob Kerman", Hanley = "Hanley Kerman";
        private const double EndUT = 400.0, Respawn = 7200.0;

        private readonly List<string> logLines = new List<string>();
        private readonly RecordingTree tree = new RecordingTree { Id = "tree", TreeName = "tree", RootRecordingId = "ship" };
        private readonly List<GameAction> rows = new List<GameAction>();
        private readonly KerbalsModule module = new KerbalsModule();

        public TerminatedParentCabinHoldTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            LedgerOrchestrator.SetKerbalsForTesting(module);
        }

        public void Dispose()
        {
            LiveVesselSnapshot.BodyResolverForTesting = null;
            LedgerOrchestrator.SetKerbalsForTesting(new KerbalsModule());
            CrewReservationManager.ResetReplacementsForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            GameStateStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------- the mission ----------------

        private Recording Fly(string id, uint pid, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, TreeId = tree.Id, VesselPersistentId = pid,
                ExplicitStartUT = startUT, ExplicitEndUT = endUT,
            };
            tree.AddOrReplaceRecording(rec);
            return rec;
        }

        private void Branch(string id, BranchPointType type, double ut, string[] parents, params string[] children)
        {
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = id, Type = type, UT = ut,
                ParentRecordingIds = new List<string>(parents), ChildRecordingIds = new List<string>(children),
            });
            foreach (string child in children) tree.Recordings[child].ParentBranchPointId = id;
        }

        private void Crew(string recordingId, string kerbal, KerbalEndState state)
        {
            Recording rec = tree.Recordings[recordingId];
            rows.Add(new GameAction
            {
                UT = rec.StartUT, Type = GameActionType.KerbalAssignment, RecordingId = recordingId,
                KerbalName = kerbal, KerbalRole = "Pilot", StartUT = (float)rec.StartUT, EndUT = (float)rec.EndUT,
                KerbalEndStateField = state,
            });
        }

        /// <summary>The ship flies on past the split; the cabin comes off it with Bob inside.</summary>
        private void CabinLeavesTheShip(KerbalEndState bobInTheCabin = KerbalEndState.Aboard)
        {
            Fly("ship", 1, 100, 300).ChildBranchPointId = "split";
            Fly("cabin", 2, 120, 300);
            Branch("split", BranchPointType.JointBreak, 120, new[] { "ship" }, "cabin");
            Crew("ship", Jeb, KerbalEndState.Aboard);
            Crew("ship", Bob, KerbalEndState.Unknown);
            Crew("cabin", Bob, bobInTheCabin);
        }

        /// <summary>The row of a terminated ship, or of one another flight destroyed.
        /// <paramref name="lostCrew"/> null: no crew stamp (nobody aboard, or an older build).</summary>
        private void ShipEnds(string recordingId, string lostCrew, double ut = EndUT, bool destroyed = false)
        {
            rows.Add(new GameAction
            {
                UT = ut,
                Type = destroyed ? GameActionType.VesselDestroyed : GameActionType.VesselTerminated,
                RecordingId = destroyed ? "the-flight-that-hit-it" : recordingId,
                LostRecordingId = destroyed ? recordingId : null,
                CrewRespawns = lostCrew != null ? true : (bool?)null,
                CrewRespawnSeconds = lostCrew != null ? Respawn : double.NaN,
                LostCrew = lostCrew,
            });
        }

        private void Walk(double nowUT = 1e6)
        {
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in tree.Recordings.Values) RecordingStore.AddCommittedInternal(rec);
            WalkAgain(nowUT);
        }

        private void WalkAgain(double nowUT)
        {
            module.Reset();
            module.PrePass(rows, nowUT);
            foreach (GameAction row in rows) module.ProcessAction(row);
            module.PostWalk();
        }

        private double HeldUntil(string kerbal) => module.Reservations[kerbal].ReservedUntilUT;

        private void AssertStillHeld()
        {
            Assert.True(double.IsPositiveInfinity(HeldUntil(Bob)), "held until " + HeldUntil(Bob));
            Assert.False(module.Reservations[Bob].IsPermanent);
            Assert.True(module.IsReservedNow(Bob));
        }

        private static void Scenario(List<RecordingSupersedeRelation> supersedes,
            List<RecordingRewindRetirement> retirements = null)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = supersedes,
                RecordingRewindRetirements = retirements ?? new List<RecordingRewindRetirement>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            EffectiveState.ResetCachesForTesting();
        }

        // ---------------- the cabin still flies ----------------

        // Red before the fix: free from the end of the ship on.
        [Theory]
        [InlineData(Jeb, false)]
        [InlineData(null, false)] // nobody was aboard the ship, or the row is an older build's
        [InlineData(Jeb, true)]
        [InlineData("", true)] // a stamped loss of a ship with nobody in it
        public void TheShipEnds_TheKerbalInTheCabinStaysHeld(string lostCrew, bool destroyed)
        {
            CabinLeavesTheShip();
            ShipEnds("ship", lostCrew, destroyed: destroyed);

            Walk(EndUT - 50); // a rewind to before it
            AssertStillHeld();
            WalkAgain(1e6);
            AssertStillHeld();
            Assert.Equal(lostCrew == Jeb ? EndUT + Respawn : EndUT, HeldUntil(Jeb), 3);
            Assert.False(module.IsReservedNow(Jeb));
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Termination does not end the hold: '" + Bob + "' is aboard recording 'cabin'")
                && l.Contains("last='ship'") && l.Contains("shipsHeLeft=1") && l.Contains("closures=1"));
        }

        // ---------------- the ship is retired at the Space Center ----------------

        /// <summary>The recording ends parked on the launch pad, so its ship never becomes real.</summary>
        private void RetiredAtKsc(string recordingId, params string[] crew)
        {
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            typeof(CelestialBody).GetField("isHomeWorld").SetValue(kerbin, true);
            LiveVesselSnapshot.BodyResolverForTesting = (string name, out CelestialBody body) =>
            {
                body = name == "Kerbin" ? kerbin : null;
                return name == "Kerbin";
            };
            double lat = SpawnCollisionDetector.KscPadLatitude, lon = SpawnCollisionDetector.KscPadLongitude;
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("lat", lat.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            snapshot.AddValue("lon", lon.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            snapshot.AddValue("alt", "70");
            ConfigNode part = snapshot.AddNode("PART");
            foreach (string name in crew) part.AddValue("crew", name);
            Recording rec = tree.Recordings[recordingId];
            rec.VesselSnapshot = rec.GhostVisualSnapshot = snapshot;
            rec.TerminalStateValue = TerminalState.Landed;
            rec.VesselSpawned = rec.SpawnAbandoned = true;
            foreach (double ut in new[] { rec.StartUT, rec.EndUT })
                rec.Points.Add(new TrajectoryPoint { ut = ut, latitude = lat, longitude = lon, altitude = 70, bodyName = "Kerbin" });
            Assert.True(VesselSpawner.IsKscRetiredFinalFlight(rec));
        }

        // Red before the fix: free from the end of the ship's recording on.
        [Fact]
        public void TheShipIsRetiredAtKsc_TheKerbalInTheCabinStaysHeld_UntilTheCabinsOwnEnd()
        {
            CabinLeavesTheShip();
            RetiredAtKsc("ship", Jeb);
            Walk();
            AssertStillHeld();
            Assert.Equal(300, HeldUntil(Jeb));
            Assert.Contains(logLines, l => l.Contains("KSC retirement does not end the hold: '" + Bob + "' is aboard recording 'cabin'"));

            rows.Add(new GameAction
                { UT = 500, Type = GameActionType.KerbalRecovered, RecordingId = "cabin", KerbalName = Bob });
            WalkAgain(1e6);
            Assert.Equal(500, HeldUntil(Bob));
        }

        // The mirror: the ship that is retired has him aboard at its end, so he had gone back to it.
        [Fact]
        public void TheRetiredShipHasHimAboard_HeIsFreeAtItsEnd()
        {
            CabinLeavesTheShip();
            rows.RemoveAll(r => r.RecordingId == "ship" && r.KerbalName == Bob);
            Crew("ship", Bob, KerbalEndState.Aboard);
            RetiredAtKsc("ship", Jeb, Bob);
            Walk();
            Assert.Equal(300, HeldUntil(Bob));
        }

        [Fact]
        public void TheCabinIsRetiredToo_HeIsFreeAtItsEnd()
        {
            CabinLeavesTheShip();
            RetiredAtKsc("ship", Jeb);
            RetiredAtKsc("cabin", Bob);
            Walk();
            Assert.Equal(300, HeldUntil(Bob));
        }

        // ---------------- the cabin's own end ----------------

        // Red before the fix on a row without the crew stamp: free at the end of the ship.
        [Theory]
        [InlineData(Jeb)]
        [InlineData(null)]
        public void TheCabinIsRecoveredLater_TheHoldEndsThere(string lostCrew)
        {
            CabinLeavesTheShip();
            ShipEnds("ship", lostCrew);
            rows.Add(new GameAction
                { UT = 500, Type = GameActionType.KerbalRecovered, RecordingId = "cabin", KerbalName = Bob });
            Walk();
            Assert.Equal(500, HeldUntil(Bob));
            Assert.False(module.IsReservedNow(Bob));
        }

        [Theory]
        [InlineData(Jeb, Bob, false, 500 + Respawn)]
        [InlineData(null, Bob, false, 500 + Respawn)]
        [InlineData(null, Bob, true, 500 + Respawn)]
        [InlineData(null, null, false, 500.0)] // an older build's row
        public void TheCabinEndsLater_TheHoldEndsThere(string lostWithShip, string lostWithCabin, bool destroyed, double until)
        {
            CabinLeavesTheShip();
            ShipEnds("ship", lostWithShip);
            ShipEnds("cabin", lostWithCabin, 500, destroyed);
            Walk();
            Assert.Equal(until, HeldUntil(Bob), 3);
            Assert.False(module.IsReservedNow(Bob));
        }

        [Fact]
        public void TheCabinCrashedInItsRecording_HeIsDead_AndARecoveredOneFreesHimAtItsEnd()
        {
            CabinLeavesTheShip(KerbalEndState.Dead);
            ShipEnds("ship", Jeb);
            Walk();
            Assert.True(module.Reservations[Bob].IsPermanent);

            rows.RemoveAll(r => r.Type == GameActionType.KerbalAssignment && r.RecordingId == "cabin");
            Crew("cabin", Bob, KerbalEndState.Recovered);
            WalkAgain(1e6);
            Assert.Equal(300, HeldUntil(Bob));
        }

        // ---------------- he went back ----------------

        // Not recorded, but the row names who was aboard. catches: a hold on a cabin he is not in.
        [Fact]
        public void HeWentBackToTheShip_TheRowNamesHim_HeIsLostWithIt()
        {
            CabinLeavesTheShip();
            ShipEnds("ship", Jeb + "|" + Bob);
            Walk(EndUT + 1);
            Assert.True(KerbalsModule.IsLossHold(module.Reservations[Bob]));
            Assert.Equal(EndUT + Respawn, HeldUntil(Bob), 3);
        }

        [Fact]
        public void HeWentBackThroughADock_TheShipThatEndsHasHim()
        {
            Fly("ship", 1, 100, 200).ChildBranchPointId = "dock";
            Fly("cabin", 2, 120, 200).ChildBranchPointId = "dock";
            Branch("split", BranchPointType.JointBreak, 120, new[] { "ship" }, "cabin");
            Fly("docked", 1, 200, 250).ChildBranchPointId = "undock";
            Branch("dock", BranchPointType.Dock, 200, new[] { "ship", "cabin" }, "docked");
            Fly("ship-again", 1, 250, 300);
            Fly("cabin-again", 3, 250, 300);
            Branch("undock", BranchPointType.Undock, 250, new[] { "docked" }, "ship-again", "cabin-again");
            Crew("ship", Bob, KerbalEndState.Unknown);
            Crew("cabin", Bob, KerbalEndState.Aboard);
            Crew("docked", Bob, KerbalEndState.Aboard);
            Crew("ship-again", Bob, KerbalEndState.Aboard);
            ShipEnds("ship-again", Bob);
            Walk();
            Assert.Equal(EndUT + Respawn, HeldUntil(Bob), 3);
            Assert.False(module.IsReservedNow(Bob));
        }

        // ---------------- on EVA ----------------

        // Red before the fix, on EVA and aboard the ship he boarded since.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HeLeftOnEva_TheShipEnds_HeStaysHeld(bool boardsTheStation)
        {
            Fly("ship", 1, 100, 300);
            Recording eva = Fly("eva", 2, 120, boardsTheStation ? 200 : 300);
            eva.EvaCrewName = Bob;
            Branch("eva-point", BranchPointType.EVA, 120, new[] { "ship" }, "eva");
            Crew("ship", Bob, KerbalEndState.Unknown);
            Crew("eva", Bob, boardsTheStation ? KerbalEndState.Unknown : KerbalEndState.Aboard);
            if (boardsTheStation)
            {
                Fly("station", 9, 100, 200).ChildBranchPointId = "board";
                eva.ChildBranchPointId = "board";
                Fly("station-again", 9, 200, 300);
                Branch("board", BranchPointType.Board, 200, new[] { "station", "eva" }, "station-again");
                Crew("station-again", Bob, KerbalEndState.Aboard);
            }
            ShipEnds("ship", null);
            Walk();
            AssertStillHeld();
        }

        // ---------------- more than one level ----------------

        // Red before the fix, whichever of the two ships he left ends.
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void APieceOfTheCabinCarriesHimOn_NoShipHeLeftEndsHisHold(bool shipEnds, bool cabinEnds)
        {
            CabinLeavesTheShip(KerbalEndState.Unknown);
            Fly("piece", 3, 200, 300);
            Branch("split-2", BranchPointType.Undock, 200, new[] { "cabin" }, "piece");
            Crew("piece", Bob, KerbalEndState.Aboard);
            if (shipEnds) ShipEnds("ship", Jeb);
            if (cabinEnds) ShipEnds("cabin", null, 450);
            Walk();
            AssertStillHeld();

            ShipEnds("piece", null, 600);
            WalkAgain(1e6);
            Assert.Equal(600, HeldUntil(Bob));
        }

        // The optimizer cut both flights after the cabin left: the split hangs on the ship's first
        // half, the row that ends the ship and Bob's own rows on the second halves. Red before the fix.
        [Fact]
        public void BothFlightsAreCutInHalves_TheCabinStillCameOffTheShip()
        {
            Recording[] halves =
            {
                Fly("ship", 1, 100, 200), Fly("ship-2", 1, 200, 300),
                Fly("cabin", 2, 120, 200), Fly("cabin-2", 2, 200, 300),
            };
            for (int i = 0; i < halves.Length; i++)
            {
                halves[i].ChainId = i < 2 ? "ship-chain" : "cabin-chain";
                halves[i].ChainIndex = i % 2;
                halves[i].ChainBranch = 0;
            }
            Branch("split", BranchPointType.JointBreak, 120, new[] { "ship" }, "cabin");
            Crew("ship-2", Bob, KerbalEndState.Unknown);
            Crew("cabin", Bob, KerbalEndState.Recovered); // a chain's middle ends at its cut
            Crew("cabin-2", Bob, KerbalEndState.Aboard);
            ShipEnds("ship-2", null);
            Walk();
            AssertStillHeld();
        }

        // ---------------- what is no evidence ----------------

        // The todo's constraint: the row names the stand-in who flew in Jeb's seat, not Jeb.
        [Fact]
        public void TheOwnerOfAStandInsSeat_NamedNowhere_IsFreeAtTheEndOfTheShip()
        {
            Fly("ship", 1, 100, 300);
            Crew("ship", Jeb, KerbalEndState.Aboard);
            ShipEnds("ship", Hanley);
            Walk();
            Assert.Equal(EndUT, HeldUntil(Jeb));
            Assert.False(module.IsReservedNow(Jeb));
        }

        // An older build's flight files the cabin's seat under Jeb and names Hanley aboard. Hanley went
        // back and was lost with the ship: nothing would end Jeb's hold on the cabin.
        [Fact]
        public void TheStandInWentBackAndWasLost_TheOwnerIsFree()
        {
            RetiredStandInTests.LoadSlot(module, Jeb, Hanley);
            Fly("ship", 1, 100, 300);
            Recording cabin = Fly("cabin", 2, 120, 300);
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode("PART").AddValue("crew", Hanley);
            cabin.GhostVisualSnapshot = snapshot;
            Branch("split", BranchPointType.JointBreak, 120, new[] { "ship" }, "cabin");
            Crew("ship", Jeb, KerbalEndState.Unknown);
            Crew("cabin", Jeb, KerbalEndState.Aboard);
            ShipEnds("ship", Hanley);
            Walk(EndUT + 1);
            Assert.Equal(EndUT, HeldUntil(Jeb));
            Assert.Equal(EndUT + Respawn, HeldUntil(Hanley), 3);
        }

        // A flight a Re-Fly replaced can have a crew row again after a load; one a rewind retired too.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AReplacedOrRetiredCabin_KeepsNobody(bool superseded)
        {
            CabinLeavesTheShip();
            Fly("fork", 2, 120, 290);
            tree.Recordings["fork"].ParentBranchPointId = "split";
            Crew("fork", Bob, KerbalEndState.Recovered);
            ShipEnds("ship", Jeb);
            Scenario(
                superseded
                    ? new List<RecordingSupersedeRelation>
                    {
                        new RecordingSupersedeRelation { RelationId = "rsr_1", OldRecordingId = "cabin", NewRecordingId = "fork", UT = 130 },
                    }
                    : new List<RecordingSupersedeRelation>(),
                superseded
                    ? null
                    : new List<RecordingRewindRetirement>
                    {
                        new RecordingRewindRetirement { RetirementId = "rrt_1", RecordingId = "cabin" },
                    });
            Walk();
            Assert.Equal(EndUT, HeldUntil(Bob));
            Assert.False(module.IsReservedNow(Bob));
        }

        // The Re-Fly of the cabin hangs on the same split, which does not list it. Red before the fix.
        [Fact]
        public void TheRefliedCabin_HoldsHimInItsPlace()
        {
            CabinLeavesTheShip();
            Fly("fork", 2, 120, 320);
            tree.Recordings["fork"].ParentBranchPointId = "split";
            Crew("fork", Bob, KerbalEndState.Aboard);
            ShipEnds("ship", Jeb);
            Scenario(new List<RecordingSupersedeRelation>
            {
                new RecordingSupersedeRelation { RelationId = "rsr_1", OldRecordingId = "cabin", NewRecordingId = "fork", UT = 130 },
            });
            Walk();
            AssertStillHeld();
        }

        // A tombstoned row is not in the walk's list.
        [Fact]
        public void TheCabinsCrewRowIsTombstoned_TheShipEndsHisHold()
        {
            CabinLeavesTheShip();
            rows.RemoveAll(r => r.RecordingId == "cabin");
            ShipEnds("ship", Jeb);
            Walk();
            Assert.Equal(EndUT, HeldUntil(Bob));
        }

        // Unknown says he was not seen aboard the cabin at its end: no evidence he is there.
        [Fact]
        public void HeIsNotAboardTheCabinAtItsEnd_TheShipEndsHisHold()
        {
            CabinLeavesTheShip(KerbalEndState.Unknown);
            ShipEnds("ship", Jeb);
            Walk();
            Assert.Equal(EndUT, HeldUntil(Bob));
        }

        // An EVA of somebody else ended the ship's recording, and the row names the first half. The
        // ship's own next recording lies behind a split too, and is not a ship that came off it.
        [Fact]
        public void TheShipsOwnNextRecording_EndsWithTheShip()
        {
            Fly("ship", 1, 100, 200).ChildBranchPointId = "eva-point";
            Fly("ship-again", 1, 200, 300);
            Branch("eva-point", BranchPointType.EVA, 200, new[] { "ship" }, "ship-again");
            Crew("ship", Bob, KerbalEndState.Aboard);
            Crew("ship-again", Bob, KerbalEndState.Aboard);
            ShipEnds("ship", null);
            Walk();
            Assert.Equal(EndUT, HeldUntil(Bob));
        }

        // ---------------- the way back through the tree ----------------

        [Fact]
        public void CameOffShip_Cases()
        {
            CabinLeavesTheShip();
            Fly("ship-later", 1, 500, 600);
            Branch("switch", BranchPointType.VesselSwitchContinuation, 500, new[] { "ship" }, "ship-later");
            Fly("cabin-later", 2, 500, 600);
            Branch("switch-2", BranchPointType.VesselSwitchContinuation, 500, new[] { "cabin" }, "cabin-later");
            Fly("joined", 7, 310, 400);
            Branch("launch", BranchPointType.Launch, 310, new[] { "cabin" }, "joined");
            Fly("other-half", 4, 120, 300).ParentBranchPointId = "split";

            Assert.True(KerbalsModule.CameOffShip(tree, "cabin", "ship"));
            Assert.True(KerbalsModule.CameOffShip(tree, "cabin-later", "ship"));
            Assert.False(KerbalsModule.CameOffShip(tree, "ship", "cabin"));
            Assert.False(KerbalsModule.CameOffShip(tree, "ship", "ship"));
            Assert.False(KerbalsModule.CameOffShip(tree, "ship-later", "ship")); // the same ship, no split
            Assert.False(KerbalsModule.CameOffShip(tree, "cabin-later", "cabin"));
            Assert.False(KerbalsModule.CameOffShip(tree, "joined", "ship")); // joined the tree
            Assert.False(KerbalsModule.CameOffShip(tree, "cabin", "other-half"));
            Assert.False(KerbalsModule.CameOffShip(tree, "cabin", "nowhere"));
            Assert.False(KerbalsModule.CameOffShip(null, "cabin", "ship"));
            Assert.False(KerbalsModule.CameOffShip(tree, null, "ship"));

            // A split a newer build wrote reads as an undock and proves nothing.
            tree.BranchPoints[0].UnknownTypeNumber = 99;
            Assert.False(KerbalsModule.CameOffShip(tree, "cabin", "ship"));
        }

        // catches: a damaged tree whose links run in a circle hanging the walk.
        [Fact]
        public void CameOffShip_ACircleEnds()
        {
            Fly("a", 1, 100, 200);
            Fly("b", 2, 100, 200);
            Fly("ship", 3, 100, 200);
            Branch("ab", BranchPointType.Undock, 100, new[] { "a" }, "b");
            Branch("ba", BranchPointType.Undock, 100, new[] { "b" }, "a");
            Assert.False(KerbalsModule.CameOffShip(tree, "a", "ship"));
        }
    }
}
