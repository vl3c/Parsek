using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The restored-world reconcile for vessels no recording covers (todo
    /// REWIND-RESTORED-WORLD-PHASE-3 part B): the copy decision, the crew decision, the
    /// departure store and the departure (mirror) decision.
    /// </summary>
    [Collection("Sequential")]
    public class UnrecordedWorldVesselsTests : IDisposable
    {
        private const string GuidA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string GuidB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string GuidC = "cccccccccccccccccccccccccccccccc";
        private const double T = 1000.0;

        private readonly List<string> logLines = new List<string>();

        public UnrecordedWorldVesselsTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
        }

        private static CapturedWorldVessel Vessel(
            uint pid, string guid, string type = "Ship", double lct = 500.0, string name = "Pod",
            params string[] crew)
        {
            var v = new CapturedWorldVessel
            {
                Pid = pid, Guid = guid, Name = name, TypeName = type, LaunchUT = lct,
                Node = new ConfigNode("VESSEL"),
            };
            v.Crew.AddRange(crew);
            return v;
        }

        private static readonly Func<uint, string, bool> NotRecorded = (p, g) => false;

        private static UnrecordedWorldVessels.CopyVerdict Classify(
            CapturedWorldVessel v, IReadOnlyList<(uint, string)> world = null,
            Func<uint, string, bool> recorded = null, ICollection<uint> excluded = null, double landing = T)
            => UnrecordedWorldVessels.ClassifyCapturedWorldVessel(
                v, world ?? new List<(uint, string)>(), landing, recorded ?? NotRecorded, excluded);

        // ---- the copy decision ----

        [Fact]
        public void Classify_UnrecordedVesselMissingFromTheSave_ComesBack()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, Classify(Vessel(10, GuidA)));
        }

        [Fact]
        public void Classify_GhostOrDrone_Skipped()
        {
            var ghost = Vessel(10, GuidA);
            ghost.IsGhost = true;
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Ghost, Classify(ghost));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Ghost, Classify(Vessel(11, GuidA, name: "Ghost: Probe")));
        }

        [Fact]
        public void Classify_NoPositiveIdentity_Skipped()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.NoIdentity, Classify(Vessel(0, GuidA)));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.NoIdentity, Classify(Vessel(10, null)));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.NoIdentity, Classify(Vessel(10, "")));
        }

        [Fact]
        public void Classify_ExcludedByTheReFlyStart_Skipped()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Excluded,
                Classify(Vessel(10, GuidA), excluded: new HashSet<uint> { 10 }));
        }

        [Fact]
        public void Classify_SameVesselInTheRestoredWorld_Skipped()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.InSave,
                Classify(Vessel(10, GuidA), world: new List<(uint, string)> { (10, GuidA) }));
            // An unknown guid on the world side matches on pid: never a duplicate.
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.InSave,
                Classify(Vessel(10, GuidA), world: new List<(uint, string)> { (10, null) }));
        }

        [Fact]
        public void Classify_PidUsedByAnotherLaunch_Skipped()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.PidInUse,
                Classify(Vessel(10, GuidA), world: new List<(uint, string)> { (10, GuidB) }));
        }

        [Fact]
        public void Classify_RecordedVessel_LeftToTheRecordings()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Recorded,
                Classify(Vessel(10, GuidA), recorded: (p, g) => p == 10));
        }

        [Fact]
        public void Classify_FlagAndDebris_NeverCopied()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Flag, Classify(Vessel(10, GuidA, type: "Flag")));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Debris, Classify(Vessel(10, GuidA, type: "Debris")));
        }

        [Fact]
        public void Classify_SpaceObject_OnlyWhenTracked()
        {
            var tracked = Vessel(10, GuidA, type: "SpaceObject");
            tracked.DiscoveryLevel = 29; // Presence | Name | StateVectors | Appearance
            var untracked = Vessel(11, GuidB, type: "SpaceObject");
            untracked.DiscoveryLevel = 21; // StateVectors lost
            var noDiscovery = Vessel(12, GuidC, type: "SpaceObject");

            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, Classify(tracked));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.UntrackedSpaceObject, Classify(untracked));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.UntrackedSpaceObject, Classify(noDiscovery));
        }

        [Fact]
        public void IsTrackedSpaceObject_ReadsTheStateVectorsBit()
        {
            Assert.True(UnrecordedWorldVessels.IsTrackedSpaceObject(8));
            Assert.True(UnrecordedWorldVessels.IsTrackedSpaceObject(29));
            Assert.False(UnrecordedWorldVessels.IsTrackedSpaceObject(21));
            Assert.False(UnrecordedWorldVessels.IsTrackedSpaceObject(0));
            Assert.False(UnrecordedWorldVessels.IsTrackedSpaceObject(CapturedWorldVessel.NoDiscoveryLevel));
        }

        [Fact]
        public void Classify_UnknownCreationTime_NotCopied()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.UnknownCreation, Classify(Vessel(10, GuidA, lct: double.NaN)));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.UnknownCreation, Classify(Vessel(10, GuidA, lct: -1.0)));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.UnknownCreation,
                Classify(Vessel(10, GuidA, lct: double.PositiveInfinity)));
        }

        [Fact]
        public void Classify_CreatedAfterTheLanding_NotCopied_AtTheLandingIs()
        {
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.AfterLanding, Classify(Vessel(10, GuidA, lct: T + 1.0)));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, Classify(Vessel(10, GuidA, lct: T)));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, Classify(Vessel(10, GuidA, lct: 0.0)));
        }

        // ---- a ship still on its launch site (PRELAUNCH) ----

        private static GameAction RolloutRow(double ut, uint pid, string guid, string recordingId = null)
        {
            var ctx = LedgerRolloutAdoption.CreateRolloutAdoptionContext(pid, "Jumping Flea", "Runway", guid);
            return new GameAction
            {
                Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.VesselBuild,
                UT = ut,
                RecordingId = recordingId,
                // An adopted row keeps its key here (adoption clears it): the row must still not count.
                DedupKey = LedgerRolloutAdoption.BuildRolloutDedupKey(ut, ctx),
            };
        }

        private static Func<uint, string, double> Rollouts(List<GameAction> rows)
            => (pid, guid) => LedgerRolloutAdoption.FindRolloutUTForLaunch(rows, pid, guid);

        private static CapturedWorldVessel Prelaunch(uint pid, string guid, double capturedLct)
        {
            CapturedWorldVessel v = Vessel(pid, guid, lct: capturedLct, name: "Jumping Flea");
            v.Situation = "PRELAUNCH";
            v.BodyIndex = 1;
            v.Latitude = -0.0489;
            v.Longitude = -74.7102;
            return v;
        }

        /// <summary>RLH-5's measured shape: stock rewrites a PRELAUNCH ship's lct to "now", so the
        /// capture reads a time after the landing; its rollout row before the landing brings it back.</summary>
        [Fact]
        public void Classify_PrelaunchWithRolloutBeforeTheLanding_ComesBack()
        {
            CapturedWorldVessel v = Prelaunch(10, GuidA, capturedLct: T + 49.5);
            var rows = new List<GameAction> { RolloutRow(T - 80.0, 10, GuidA) };
            Assert.Equal(1, UnrecordedWorldVessels.StampRolloutEvidence(new[] { v }, Rollouts(rows)));
            Assert.Equal(T - 80.0, v.RolloutUT);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, Classify(v));
            Assert.Equal("920.0 (rollout row; saved lct=1049.5)", UnrecordedWorldVessels.FormatCreation(v));
        }

        [Fact]
        public void Classify_PrelaunchWithRolloutAfterTheLanding_NotCopied()
        {
            CapturedWorldVessel v = Prelaunch(10, GuidA, capturedLct: T + 49.5);
            UnrecordedWorldVessels.StampRolloutEvidence(new[] { v }, Rollouts(new List<GameAction> { RolloutRow(T + 20.0, 10, GuidA) }));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.AfterLanding, Classify(v));
        }

        /// <summary>RLH-4 / RLH-8's measured shape (sandbox: no rollout row exists): stock
        /// rewrites a loaded PRELAUNCH ship's lct to "now", so its lct is an upper bound on its
        /// creation. A bound at or before the landing proves the ship older than the landing: it
        /// comes back, its line the plain lct the lanes pin.</summary>
        [Fact]
        public void Classify_PrelaunchWithNoRolloutRow_LctBeforeTheLanding_ComesBack()
        {
            // Rows that do not name this launch: another guid, an adopted (recorded) row, another pid.
            var rows = new List<GameAction>
            {
                RolloutRow(T - 80.0, 10, GuidB),
                RolloutRow(T - 70.0, 10, GuidA, recordingId: "rec"),
                RolloutRow(T - 60.0, 11, GuidA),
            };
            CapturedWorldVessel v = Prelaunch(10, GuidA, capturedLct: T - 10.0);
            Assert.Equal(0, UnrecordedWorldVessels.StampRolloutEvidence(new[] { v }, Rollouts(rows)));
            Assert.Equal(T - 10.0, UnrecordedWorldVessels.ResolveCreationUT(v, out UnrecordedWorldVessels.CreationBasis basis));
            Assert.Equal(UnrecordedWorldVessels.CreationBasis.PrelaunchUpperBound, basis);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, Classify(v));
            Assert.Equal("990.0", UnrecordedWorldVessels.FormatCreation(v));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, Classify(Prelaunch(10, GuidA, capturedLct: T)));
        }

        /// <summary>The mirror: a bound past the landing says nothing about when the ship came
        /// into being (it may have stood there since before the landing, or rolled out after):
        /// unknown, never "after the landing", and the line says why.</summary>
        [Fact]
        public void Classify_PrelaunchWithNoRolloutRow_LctAfterTheLanding_UnknownCreation()
        {
            CapturedWorldVessel v = Prelaunch(10, GuidA, capturedLct: T + 49.5);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.UnknownCreation, Classify(v));
            Assert.Equal("1049.5", UnrecordedWorldVessels.FormatCreation(v));
            UnrecordedWorldVessels.ResolveCopyPlan(
                new[] { v }, new List<(uint, string)>(), T, NotRecorded, null,
                n => UnrecordedWorldVessels.CrewFact.Absent, n => false, "refly-start");
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("skip pid=10")
                && l.Contains("its creation time is unknown")
                && l.Contains("PRELAUNCH with no rollout row: its lct only bounds its creation from above"));
            // A ship that left its site keeps stock's lct (frozen at liftoff): after the landing.
            CapturedWorldVessel flown = Vessel(12, GuidC, lct: T + 49.5);
            flown.Situation = "LANDED";
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.AfterLanding, Classify(flown));
            Assert.Equal("1049.5", UnrecordedWorldVessels.FormatCreation(flown));
        }

        [Fact]
        public void FindRolloutUT_EarliestRowOfTheLaunch_PidOptional()
        {
            var rows = new List<GameAction> { RolloutRow(T - 5.0, 10, GuidA), RolloutRow(T - 50.0, 0, GuidA) };
            Assert.Equal(T - 50.0, LedgerRolloutAdoption.FindRolloutUTForLaunch(rows, 10, GuidA));
            Assert.True(double.IsNaN(LedgerRolloutAdoption.FindRolloutUTForLaunch(rows, 10, null)));
            Assert.True(double.IsNaN(LedgerRolloutAdoption.FindRolloutUTForLaunch(null, 10, GuidA)));
        }

        private static CapturedWorldVessel OnSurface(uint pid, string guid, string sit, double lat, double lon)
        {
            CapturedWorldVessel v = Vessel(pid, guid, lct: T - 100.0, name: "Lander " + pid);
            v.Situation = sit;
            v.BodyIndex = 1;
            v.Latitude = lat;
            v.Longitude = lon;
            return v;
        }

        private static UnrecordedWorldVessels.SurfacePresence At(uint pid, string guid, int body, double lat, double lon, string name = null)
            => new UnrecordedWorldVessels.SurfacePresence
            {
                Pid = pid, Guid = guid, Name = name, BodyIndex = body, Latitude = lat, Longitude = lon,
            };

        private static UnrecordedWorldVessels.CopyPlan SurfacePlan(
            IReadOnlyList<CapturedWorldVessel> captured, List<UnrecordedWorldVessels.SurfacePresence> surface)
            => UnrecordedWorldVessels.ResolveCopyPlan(
                captured, new List<(uint, string)>(), T, NotRecorded, null,
                n => UnrecordedWorldVessels.CrewFact.Absent, n => false, "refly-start", surface, b => 600000.0);

        /// <summary>A PRELAUNCH copy onto a site spot a restored vessel holds would put two
        /// vessels in one place: it waits, with the blocker named.</summary>
        [Fact]
        public void ResolveCopyPlan_PrelaunchOnAnOccupiedSite_Waits_FreeSiteCopied()
        {
            CapturedWorldVessel blocked = Prelaunch(10, GuidA, capturedLct: T + 49.5);
            blocked.RolloutUT = T - 80.0;
            UnrecordedWorldVessels.CopyPlan plan = SurfacePlan(new[] { blocked },
                new List<UnrecordedWorldVessels.SurfacePresence> { At(99, GuidC, 1, -0.0489, -74.7101, "Re-flown") });
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.SpotOccupied, plan.Decisions[0].Verdict);
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("hold pid=10")
                && l.Contains("it waits for its place: a vessel of the restored world holds that spot")
                && l.Contains("pid=99 'Re-flown'"));

            // Another body, or far away: free. Two captures on one spot both come back: they
            // stood there together in the pre-rewind world.
            CapturedWorldVessel first = Prelaunch(20, GuidB, capturedLct: T + 49.5);
            first.RolloutUT = T - 80.0;
            CapturedWorldVessel second = Prelaunch(21, GuidC, capturedLct: T + 49.5);
            second.RolloutUT = T - 70.0;
            plan = SurfacePlan(new[] { first, second }, new List<UnrecordedWorldVessels.SurfacePresence>
            {
                At(98, null, 2, -0.0489, -74.7102),
                At(97, null, 1, -0.0489, -74.6),
            });
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[0].Verdict);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[1].Verdict);
        }

        /// <summary>A ship nobody recorded whose place is taken is not lost: it waits in a hold that is due at
        /// once, without the kerbals the restored world has elsewhere.</summary>
        [Fact]
        public void AShipWhosePlaceIsTaken_WaitsInAHold()
        {
            CapturedWorldVessel ship = OnSurface(30, GuidA, "LANDED", 10.0, 20.0);
            ship.Node = new ConfigNode("VESSEL");
            ship.Node.AddValue("persistentId", "30");
            ConfigNode part = ship.Node.AddNode("PART");
            part.AddValue("crew", "Jeb Kerman");
            part.AddValue("crew", "Val Kerman");
            ship.Crew.AddRange(new[] { "Jeb Kerman", "Val Kerman" });
            UnrecordedWorldVessels.CopyDecision d = UnrecordedWorldVessels.ResolveCopyPlan(
                new[] { ship }, new List<(uint, string)>(), T, NotRecorded, null,
                n => n == "Jeb Kerman" ? UnrecordedWorldVessels.CrewFact.Aboard : UnrecordedWorldVessels.CrewFact.Absent,
                n => true, "refly-start", new List<UnrecordedWorldVessels.SurfacePresence> { At(99, GuidC, 1, 10.0, 20.0) },
                b => 600000.0).Decisions[0];
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.SpotOccupied, d.Verdict);
            Assert.Equal(new[] { "Val Kerman" }, d.CreatedCrew.ToArray());

            RewindVesselHold.Hold hold = RewindVesselHold.HoldForItsPlace(d, T, null);
            Assert.True(RewindVesselHold.IsUnusedShip(hold) && hold.WaitsForPlace);
            Assert.True(RewindVesselHold.IsRescuePodDue(hold, T));
            Assert.Equal((30u, GuidA), (hold.Entry.Pid, hold.Entry.LaunchGuid));
            Assert.Equal(new[] { "Val Kerman" }, hold.Snapshot.GetNode("PART").GetValues("crew"));
            Assert.Equal(2, ship.Node.GetNode("PART").GetValues("crew").Length); // the capture keeps its own

            // A rewind to before it was made does not bring it along.
            List<RewindVesselHold.Hold> At2(double landing) => RewindVesselHold.CarryRescueHolds(
                new List<RewindVesselHold.Hold> { hold }, null, landing, new List<(uint pid, string guid)>());
            hold.Snapshot.AddValue("lct", "900");
            Assert.Empty(At2(899));
            Assert.Single(At2(901));
        }

        /// <summary>Stock can give a ship another persistent id: it does not wait for itself.</summary>
        private static CapturedWorldVessel InOrbit(uint pid, string guid)
        {
            CapturedWorldVessel v = Vessel(pid, guid, lct: T - 100.0, name: "Pod " + pid);
            v.Situation = "ORBITING";
            v.BodyIndex = 1;
            return v;
        }

        private static UnrecordedWorldVessels.CopyDecision OrbitDecision(
            CapturedWorldVessel v, Func<CapturedWorldVessel, (UnrecordedWorldVessels.SurfacePresence, double)?> ask)
            => UnrecordedWorldVessels.ResolveCopyPlan(
                new[] { v }, new List<(uint, string)>(), T, NotRecorded, null,
                n => UnrecordedWorldVessels.CrewFact.Absent, n => false, "refly-start",
                new List<UnrecordedWorldVessels.SurfacePresence>(), b => 600000.0, null, ask).Decisions[0];

        // catches: a ship no flight recorded put back on its orbit without a look at what flies there now.
        [Fact]
        public void AnOrbitingShipWhosePlaceIsTaken_WaitsInAHold()
        {
            UnrecordedWorldVessels.CopyDecision d = OrbitDecision(InOrbit(30, GuidA), v => (At(99, GuidC, 1, 0, 0, "Station"), 12.0));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.SpotOccupied, d.Verdict);
            Assert.Equal(12.0, d.BlockerDistance);
            Assert.Contains(logLines, l => l.Contains("hold pid=30") && l.Contains("(pid=99 'Station' at 12.0m)"));
            Assert.True(RewindVesselHold.HoldForItsPlace(d, T, null).WaitsForPlace);

            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, OrbitDecision(InOrbit(30, GuidA), v => null).Verdict);
            // It is there already, under another number: it does not wait for itself.
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.InSave,
                OrbitDecision(InOrbit(30, GuidA), v => (At(98, GuidA, 1, 0, 0), 0.0)).Verdict);
            // One on the ground is asked for there.
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, OrbitDecision(
                OnSurface(30, GuidA, "LANDED", 1, 2), v => throw new InvalidOperationException("not in orbit")).Verdict);
        }

        [Fact]
        public void InOrbit_ANeighbourOfBeforeTheRewind_AndTheShipItself_AreNoBlockers()
        {
            CapturedWorldVessel pod = InOrbit(30, GuidA), station = InOrbit(40, GuidB);
            var at = new Vector3d(700000, 0, 0);
            var box = new SpawnBox(new Bounds(Vector3.zero, new Vector3(2f, 2f, 2f)), Quaternion.identity);
            (UnrecordedWorldVessels.SurfacePresence blocker, double distance)? Pick(
                uint pid, string guid, Vector3d there, Vector3d stationWasAt, string name = "Station")
                => VesselSpawner.PickOrbitBlockerOfCopy(pod, at, box,
                    new List<UnloadedShip> { new UnloadedShip { Centre = there, Radius = 6, Name = name, Pid = pid, LaunchGuid = guid } },
                    new[] { pod, station }, c => c == station ? stationWasAt : at);
            var beside = at + new Vector3d(0, 7, 0);
            var elsewhere = at + new Vector3d(0, 9000, 0);

            Assert.Equal(40u, Pick(40, GuidB, beside, elsewhere).Value.blocker.Pid);   // it came there since
            Assert.Null(Pick(40, GuidB, beside, beside));                              // they flew side by side
            Assert.NotNull(Pick(40, GuidC, beside, beside));                           // the same craft, launched again
            Assert.Null(Pick(40, GuidB, at + new Vector3d(0, 60, 0), elsewhere));      // there is room
            Assert.Null(Pick(30, GuidA, at, elsewhere));
            Assert.Null(Pick(41, GuidC, at, elsewhere, "Ghost: Station"));
        }

        // No game here, so the place cannot be read: not known is not free.
        [Fact]
        public void InOrbit_APlaceThatCannotBeRead_IsNotFree()
        {
            SpawnPlaceWait.ResetForTesting();
            for (int i = 0; i < 2; i++)
                Assert.Contains("not known", VesselSpawner.FindOrbitBlockerOfCopy(
                    InOrbit(30, GuidA), new List<ProtoVessel>(), new List<CapturedWorldVessel>(), T).Value.blocker.Name);
            Assert.Single(logLines.FindAll(l => l.Contains("[WARN]") && l.Contains("unrecorded ship 'Pod 30' pid=30")));
            SpawnPlaceWait.ResetForTesting();
        }

        [Fact]
        public void TheShipItselfAtTheSpot_IsNoBlocker()
        {
            CapturedWorldVessel ship = OnSurface(30, GuidA, "LANDED", 10.0, 20.0);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.InSave, SurfacePlan(new[] { ship },
                new List<UnrecordedWorldVessels.SurfacePresence> { At(31, GuidA, 1, 10.0, 20.0) }).Decisions[0].Verdict);
        }

        [Fact]
        public void Wiring_AShipThatWaitsOrCouldNotBePutBack_IsAddedToTheHolds()
        {
            string code = FarWatchMunFixTests.Read("Controllers/ParsekScenario.UnrecordedWorldVessels.cs");
            Assert.Contains("waiting.Add(RewindVesselHold.HoldForItsPlace(d, landingUT, captured));", code);
            Assert.Contains("RewindVesselHold.AddHolds(waiting,", code);
        }

        /// <summary>Finding 5: the spot check covers every surface copy. A landed or splashed copy
        /// with a restored vessel within 50 m waits; the mirror: a landed copy far from
        /// everything is still copied, and an orbiting copy is never judged by the ground.</summary>
        [Fact]
        public void ResolveCopyPlan_LandedAndSplashedCopies_WaitOnAnOccupiedSpot_CopiedWhenFree()
        {
            CapturedWorldVessel landed = OnSurface(30, GuidA, "LANDED", 10.0, 20.0);
            CapturedWorldVessel splashed = OnSurface(31, GuidB, "SPLASHED", -5.0, 100.0);
            CapturedWorldVessel far = OnSurface(32, GuidC, "LANDED", 40.0, 20.0);
            CapturedWorldVessel orbiting = OnSurface(33, "dddddddd-dddd-dddd-dddd-dddddddddddd", "ORBITING", 10.0, 20.0);
            // 0.0003 deg of latitude on a 600 km body is about 3.1 m.
            var surface = new List<UnrecordedWorldVessels.SurfacePresence>
            {
                At(90, null, 1, 10.0003, 20.0, "Rover"),
                At(91, null, 1, -5.0, 100.0003, "Boat"),
            };
            UnrecordedWorldVessels.CopyPlan plan = SurfacePlan(new[] { landed, splashed, far, orbiting }, surface);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.SpotOccupied, plan.Decisions[0].Verdict);
            Assert.Equal(90u, plan.Decisions[0].Blocker.Value.Pid);
            Assert.InRange(plan.Decisions[0].BlockerDistance, 2.0, 4.0);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.SpotOccupied, plan.Decisions[1].Verdict);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[2].Verdict);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[3].Verdict);
            Assert.Equal(2, plan.Count(UnrecordedWorldVessels.CopyVerdict.SpotOccupied));

            // Just past the clearance: free.
            plan = SurfacePlan(new[] { OnSurface(30, GuidA, "LANDED", 10.0, 20.0) },
                new List<UnrecordedWorldVessels.SurfacePresence> { At(90, null, 1, 10.005, 20.0) });
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[0].Verdict);
        }

        /// <summary>A restored vessel that stood at the same spot in the pre-rewind world (a
        /// station part beside a lander, both there before the rewind) is no blocker: copying
        /// the lander puts back what the world held. One that moved there, or another launch on
        /// that pid, still blocks.</summary>
        [Fact]
        public void ResolveCopyPlan_ARestoredVesselThatStoodThereBefore_DoesNotBlock()
        {
            CapturedWorldVessel lander = OnSurface(30, GuidA, "LANDED", 10.0, 20.0);
            CapturedWorldVessel station = OnSurface(40, GuidB, "LANDED", 10.0003, 20.0);
            UnrecordedWorldVessels.CopyPlan plan = SurfacePlan(new[] { lander, station },
                new List<UnrecordedWorldVessels.SurfacePresence> { At(40, GuidB, 1, 10.0003, 20.0) });
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[0].Verdict);

            // The station moved there since the restored save (it stood elsewhere before the rewind).
            CapturedWorldVessel movedStation = OnSurface(40, GuidB, "LANDED", 10.002, 20.0);
            plan = SurfacePlan(new[] { OnSurface(30, GuidA, "LANDED", 10.0, 20.0), movedStation },
                new List<UnrecordedWorldVessels.SurfacePresence> { At(40, GuidB, 1, 10.0003, 20.0) });
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.SpotOccupied, plan.Decisions[0].Verdict);

            // Another launch on the same baked pid at that spot: not the same vessel.
            plan = SurfacePlan(new[] { OnSurface(30, GuidA, "LANDED", 10.0, 20.0), OnSurface(40, GuidB, "LANDED", 10.0003, 20.0) },
                new List<UnrecordedWorldVessels.SurfacePresence> { At(40, GuidC, 1, 10.0003, 20.0) });
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.SpotOccupied, plan.Decisions[0].Verdict);
        }

        [Fact]
        public void IsOnSurface_LandedSplashedPrelaunchOnly()
        {
            Assert.True(new CapturedWorldVessel { Situation = "LANDED" }.IsOnSurface);
            Assert.True(new CapturedWorldVessel { Situation = "SPLASHED" }.IsOnSurface);
            Assert.True(new CapturedWorldVessel { Situation = "PRELAUNCH" }.IsOnSurface);
            Assert.False(new CapturedWorldVessel { Situation = "ORBITING" }.IsOnSurface);
            Assert.False(new CapturedWorldVessel { Situation = "FLYING" }.IsOnSurface);
            Assert.False(new CapturedWorldVessel().IsOnSurface);
        }

        [Fact]
        public void FromVesselNode_ReadsSituationPositionAndBody()
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("persistentId", "7");
            node.AddValue("sit", "PRELAUNCH");
            node.AddValue("lat", "-0.0489");
            node.AddValue("lon", "-74.7102");
            node.AddNode("ORBIT").AddValue("REF", "1");
            CapturedWorldVessel v = CapturedWorldVessel.FromVesselNode(node, isGhost: false);
            Assert.True(v.IsPrelaunch);
            Assert.Equal(-0.0489, v.Latitude);
            Assert.Equal(-74.7102, v.Longitude);
            Assert.Equal(1, v.BodyIndex);
            Assert.True(double.IsNaN(v.RolloutUT));
        }

        [Fact]
        public void FromVesselNode_ReadsIdentityCreationDiscoveryAndCrew()
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("pid", "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            node.AddValue("persistentId", "4242");
            node.AddValue("name", "Rescue Pod");
            node.AddValue("type", "Ship");
            node.AddValue("lct", "123.5");
            node.AddNode("DISCOVERY").AddValue("state", "29");
            node.AddNode("PART").AddValue("crew", "Bill Kerman");
            ConfigNode p2 = node.AddNode("PART");
            p2.AddValue("crew", "Jeb Kerman");
            p2.AddValue("crew", "Bill Kerman");

            CapturedWorldVessel v = CapturedWorldVessel.FromVesselNode(node, isGhost: false);

            Assert.Equal(4242u, v.Pid);
            Assert.Equal(GuidA, v.Guid);
            Assert.Equal("Rescue Pod", v.Name);
            Assert.Equal(123.5, v.LaunchUT);
            Assert.Equal(29, v.DiscoveryLevel);
            Assert.Equal(new[] { "Bill Kerman", "Jeb Kerman" }, v.Crew.ToArray());
            Assert.Null(CapturedWorldVessel.FromVesselNode(null, false));
        }

        [Fact]
        public void FromVesselNode_MissingCreationTime_ReadsUnknown()
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("persistentId", "7");
            CapturedWorldVessel v = CapturedWorldVessel.FromVesselNode(node, isGhost: true);
            Assert.True(double.IsNaN(v.LaunchUT));
            Assert.True(v.IsGhost);
            Assert.Equal(CapturedWorldVessel.NoDiscoveryLevel, v.DiscoveryLevel);
        }

        // ---- crew ----

        [Theory]
        [InlineData(false, null, null, false, false, (int)UnrecordedWorldVessels.CrewFact.Absent)]
        [InlineData(true, "Crew", "Dead", false, false, (int)UnrecordedWorldVessels.CrewFact.DeadOrMissing)]
        [InlineData(true, "Crew", "Missing", true, true, (int)UnrecordedWorldVessels.CrewFact.DeadOrMissing)]
        [InlineData(true, "Crew", "Assigned", true, false, (int)UnrecordedWorldVessels.CrewFact.Aboard)]
        [InlineData(true, "Crew", "Available", false, true, (int)UnrecordedWorldVessels.CrewFact.Reserved)]
        [InlineData(true, "Crew", "Available", false, false, (int)UnrecordedWorldVessels.CrewFact.AtComplex)]
        [InlineData(true, "Unowned", "Available", false, false, (int)UnrecordedWorldVessels.CrewFact.Free)]
        [InlineData(true, "Tourist", "Assigned", false, false, (int)UnrecordedWorldVessels.CrewFact.Free)]
        [InlineData(true, "Crew", "Assigned", false, false, (int)UnrecordedWorldVessels.CrewFact.Free)]
        public void ClassifyCrewFact_Table(
            bool present, string type, string status, bool aboard, bool reserved, int expected)
        {
            Assert.Equal((UnrecordedWorldVessels.CrewFact)expected, UnrecordedWorldVessels.ClassifyCrewFact(present, type, status, aboard, reserved));
        }

        [Theory]
        [InlineData((int)UnrecordedWorldVessels.CrewFact.Absent, true, (int)UnrecordedWorldVessels.CrewSeat.CreateAndSeat)]
        [InlineData((int)UnrecordedWorldVessels.CrewFact.Absent, false, (int)UnrecordedWorldVessels.CrewSeat.Strip)]
        [InlineData((int)UnrecordedWorldVessels.CrewFact.Free, false, (int)UnrecordedWorldVessels.CrewSeat.Seat)]
        [InlineData((int)UnrecordedWorldVessels.CrewFact.AtComplex, true, (int)UnrecordedWorldVessels.CrewSeat.Strip)]
        [InlineData((int)UnrecordedWorldVessels.CrewFact.Aboard, true, (int)UnrecordedWorldVessels.CrewSeat.Strip)]
        [InlineData((int)UnrecordedWorldVessels.CrewFact.Reserved, true, (int)UnrecordedWorldVessels.CrewSeat.Strip)]
        [InlineData((int)UnrecordedWorldVessels.CrewFact.DeadOrMissing, true, (int)UnrecordedWorldVessels.CrewSeat.Strip)]
        public void DecideCrewSeat_Table(
            int fact, bool captured, int expected)
        {
            Assert.Equal((UnrecordedWorldVessels.CrewSeat)expected,
                UnrecordedWorldVessels.DecideCrewSeat((UnrecordedWorldVessels.CrewFact)fact, captured, out string reason));
            Assert.False(string.IsNullOrEmpty(reason));
        }

        private static UnrecordedWorldVessels.CopyPlan Plan(
            IReadOnlyList<CapturedWorldVessel> captured,
            Dictionary<string, UnrecordedWorldVessels.CrewFact> facts,
            ICollection<string> capturedKerbals,
            IReadOnlyList<(uint, string)> world = null)
        {
            return UnrecordedWorldVessels.ResolveCopyPlan(
                captured, world ?? new List<(uint, string)>(), T, NotRecorded, null,
                name => facts.TryGetValue(name, out var f) ? f : UnrecordedWorldVessels.CrewFact.Absent,
                name => capturedKerbals.Contains(name), "plain-rewind");
        }

        [Fact]
        public void ResolveCopyPlan_CrewClash_KerbalElsewhereIsStripped_AbsentOneIsAdded()
        {
            var pod = Vessel(10, GuidA, crew: new[] { "Jeb Kerman", "Val Kerman", "Lost Kerman", "Tim Kerman" });
            var facts = new Dictionary<string, UnrecordedWorldVessels.CrewFact>
            {
                ["Jeb Kerman"] = UnrecordedWorldVessels.CrewFact.Aboard,
                ["Val Kerman"] = UnrecordedWorldVessels.CrewFact.Free,
            };

            UnrecordedWorldVessels.CopyPlan plan = Plan(new[] { pod }, facts, new[] { "Tim Kerman" });

            UnrecordedWorldVessels.CopyDecision d = plan.Decisions.Single();
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, d.Verdict);
            Assert.Equal(new[] { "Jeb Kerman", "Lost Kerman" }, d.StrippedCrew.Select(k => k.Key).ToArray());
            Assert.Equal(new[] { "Tim Kerman" }, d.CreatedCrew.ToArray());
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("copy pid=10")
                && l.Contains("(crew=4 added=1 stripped=2)"));
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("pid=10 copied without")
                && l.Contains("'Jeb Kerman' (aboard another vessel of the restored world)"));
        }

        [Fact]
        public void ResolveCopyPlan_OneKerbalIsNeverSeatedTwice()
        {
            var first = Vessel(10, GuidA, crew: "Bob Kerman");
            var second = Vessel(11, GuidB, crew: "Bob Kerman");

            UnrecordedWorldVessels.CopyPlan plan = Plan(new[] { first, second },
                new Dictionary<string, UnrecordedWorldVessels.CrewFact>(), new[] { "Bob Kerman" });

            Assert.Equal(new[] { "Bob Kerman" }, plan.Decisions[0].CreatedCrew.ToArray());
            Assert.Empty(plan.Decisions[1].CreatedCrew);
            Assert.Equal("Bob Kerman", plan.Decisions[1].StrippedCrew.Single().Key);
        }

        [Fact]
        public void ResolveCopyPlan_EvaWhoseKerbalIsElsewhere_NotCopied()
        {
            var eva = Vessel(10, GuidA, type: "EVA", crew: "Jeb Kerman");
            var pod = Vessel(11, GuidB, crew: "Jeb Kerman");

            UnrecordedWorldVessels.CopyPlan plan = Plan(new[] { eva, pod },
                new Dictionary<string, UnrecordedWorldVessels.CrewFact>
                {
                    ["Jeb Kerman"] = UnrecordedWorldVessels.CrewFact.AtComplex,
                },
                new[] { "Jeb Kerman" });

            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.EvaKerbalElsewhere, plan.Decisions[0].Verdict);
            Assert.Equal(1, plan.Count(UnrecordedWorldVessels.CopyVerdict.EvaKerbalElsewhere));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[1].Verdict);
        }

        [Fact]
        public void ResolveCopyPlan_EvaWhoseKerbalIsFree_ComesBack_AndHoldsHisSeat()
        {
            var eva = Vessel(10, GuidA, type: "EVA", crew: "Jeb Kerman");
            var pod = Vessel(11, GuidB, crew: "Jeb Kerman");

            UnrecordedWorldVessels.CopyPlan plan = Plan(new[] { eva, pod },
                new Dictionary<string, UnrecordedWorldVessels.CrewFact>(), new[] { "Jeb Kerman" });

            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[0].Verdict);
            Assert.Equal(new[] { "Jeb Kerman" }, plan.Decisions[0].CreatedCrew.ToArray());
            Assert.Equal("Jeb Kerman", plan.Decisions[1].StrippedCrew.Single().Key);
        }

        [Fact]
        public void ResolveCopyPlan_TwoCapturesOfOnePid_OnlyTheFirstComesBack()
        {
            UnrecordedWorldVessels.CopyPlan plan = Plan(new[] { Vessel(10, GuidA), Vessel(10, GuidB) },
                new Dictionary<string, UnrecordedWorldVessels.CrewFact>(), new string[0]);

            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, plan.Decisions[0].Verdict);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.PidInUse, plan.Decisions[1].Verdict);
            Assert.Contains(logLines, l => l.Contains("[WARN][RestoredWorld]") && l.Contains("skip pid=10"));
        }

        [Fact]
        public void ResolveCopyPlan_CountsEveryVerdict_AndLogsSkips()
        {
            var debris = Vessel(12, GuidC, type: "Debris");
            UnrecordedWorldVessels.CopyPlan plan = Plan(
                new[] { Vessel(10, GuidA), Vessel(11, GuidB, lct: T + 50), debris, null },
                new Dictionary<string, UnrecordedWorldVessels.CrewFact>(), new string[0]);

            Assert.Equal(3, plan.Captured);
            Assert.Equal(1, plan.Count(UnrecordedWorldVessels.CopyVerdict.BringBack));
            Assert.Equal(1, plan.Count(UnrecordedWorldVessels.CopyVerdict.AfterLanding));
            Assert.Equal(1, plan.Count(UnrecordedWorldVessels.CopyVerdict.Debris));
            Assert.Contains(logLines, l => l.Contains("[INFO][RestoredWorld]") && l.Contains("skip pid=11")
                && l.Contains("it came into being after the landing"));
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][RestoredWorld]") && l.Contains("skip pid=12"));

            string summary = ParsekScenario.FormatCopySummary(plan, copied: 1, failed: 0, landingUT: T, context: "plain-rewind");
            Assert.Contains("Restored-world unrecorded vessels (plain-rewind): captured=3 copied=1 copyFailed=0", summary);
            Assert.Contains("afterLanding=1", summary);
            Assert.Contains("debris=1", summary);
            Assert.Contains("landingUT=1000.0", summary);
        }

        // ---- what a recording covers ----

        [Fact]
        public void RecordedPredicate_CoversRecordingsSpawnsClaimsAndInertTrees()
        {
            var rec = new Recording { VesselPersistentId = 10, RecordedVesselGuid = GuidA };
            var unknownGuid = new Recording { VesselPersistentId = 20 };
            var spawned = new Recording { VesselPersistentId = 30, RecordedVesselGuid = GuidB, SpawnedVesselPersistentId = 31 };
            var claim = ((uint)40, GuidC);
            var inert = new ConfigNode("RECORDING");
            inert.AddValue("vesselPersistentId", "50");
            inert.AddValue("recordedVesselGuid", GuidA);
            inert.AddValue("spawnedPid", "51");

            List<(uint pid, string guid)> ids = UnrecordedWorldVessels.CollectRecordedIdentities(
                new[] { rec, unknownGuid, spawned, null }, new[] { claim }, new[] { inert });
            Func<uint, string, bool> isRecorded = UnrecordedWorldVessels.BuildRecordedPredicate(null, ids);

            Assert.True(isRecorded(10, GuidA));
            Assert.False(isRecorded(10, GuidB));    // same craft pid, another launch
            Assert.True(isRecorded(20, GuidC));     // recording guid unknown: pid decides
            Assert.True(isRecorded(31, GuidC));     // a Parsek spawn pid
            Assert.True(isRecorded(40, GuidC));
            Assert.False(isRecorded(40, GuidA));
            Assert.True(isRecorded(50, GuidA));
            Assert.True(isRecorded(51, GuidB));
            Assert.False(isRecorded(60, GuidA));
        }

        [Fact]
        public void RecordedPredicate_ReadsTheIdentityResolverFirst()
        {
            Func<uint, string, bool> isRecorded = UnrecordedWorldVessels.BuildRecordedPredicate(
                (pid, guid) => pid == 7 ? new List<Recording> { new Recording() } : null,
                new List<(uint, string)>());
            Assert.True(isRecorded(7, GuidA));
            Assert.False(isRecorded(8, GuidA));
        }

        // ---- departures ----

        [Theory]
        [InlineData(10u, GuidA, "Ship", false, false, false, false, true)]
        [InlineData(10u, GuidA, "Probe", false, false, false, false, true)]
        [InlineData(0u, GuidA, "Ship", false, false, false, false, false)]
        [InlineData(10u, null, "Ship", false, false, false, false, false)]
        [InlineData(10u, GuidA, "Ship", true, false, false, false, false)]
        [InlineData(10u, GuidA, "Ship", false, true, false, false, false)]
        [InlineData(10u, GuidA, "Ship", false, false, true, false, false)]
        [InlineData(10u, GuidA, "Ship", false, false, false, true, false)]
        [InlineData(10u, GuidA, "Debris", false, false, false, false, false)]
        [InlineData(10u, GuidA, "Flag", false, false, false, false, false)]
        [InlineData(10u, GuidA, "EVA", false, false, false, false, false)]
        [InlineData(10u, GuidA, "DroppedPart", false, false, false, false, false)]
        [InlineData(10u, GuidA, "SpaceObject", false, false, false, false, true)]
        public void ShouldRecord_Table(
            uint pid, string guid, string type, bool ghost, bool rewinding, bool parsekRemoving, bool recorded,
            bool expected)
        {
            Assert.Equal(expected,
                UnrecordedDepartures.ShouldRecord(pid, guid, type, ghost, rewinding, parsekRemoving, recorded));
        }

        private static UnrecordedDepartures.Entry Departure(uint pid, string guid, double ut, string kind)
            => new UnrecordedDepartures.Entry { Pid = pid, Guid = guid, UT = ut, Kind = kind, Name = "Pod" };

        [Fact]
        public void Record_CollapsesARepeat_AndARecoveryWinsOverADestroy()
        {
            Assert.True(UnrecordedDepartures.Record(Departure(10, GuidA, 100, UnrecordedDepartures.KindDestroyed)));
            Assert.True(UnrecordedDepartures.Record(Departure(10, GuidA, 101, UnrecordedDepartures.KindRecovered)));
            Assert.False(UnrecordedDepartures.Record(Departure(10, GuidA, 102, UnrecordedDepartures.KindDestroyed)));
            Assert.Equal(1, UnrecordedDepartures.Count);
            Assert.Equal(UnrecordedDepartures.KindRecovered, UnrecordedDepartures.Entries[0].Kind);
            // Outside the window: another departure.
            Assert.True(UnrecordedDepartures.Record(Departure(10, GuidA, 200, UnrecordedDepartures.KindTerminated)));
            Assert.Equal(2, UnrecordedDepartures.Count);
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]")
                && l.Contains("Unrecorded vessel left the world: pid=10") && l.Contains("destroyed at ut=100.0"));
        }

        [Fact]
        public void Record_RefusesMissingIdentityOrTime()
        {
            Assert.False(UnrecordedDepartures.Record(Departure(10, null, 100, UnrecordedDepartures.KindDestroyed)));
            Assert.False(UnrecordedDepartures.Record(Departure(0, GuidA, 100, UnrecordedDepartures.KindDestroyed)));
            Assert.False(UnrecordedDepartures.Record(Departure(10, GuidA, double.NaN, UnrecordedDepartures.KindDestroyed)));
            Assert.False(UnrecordedDepartures.Record(null));
            Assert.Equal(0, UnrecordedDepartures.Count);
        }

        [Fact]
        public void FindPositive_EarliestOfTheSameLaunch_NeverAnotherLaunch()
        {
            var list = new List<UnrecordedDepartures.Entry>
            {
                Departure(10, GuidA, 300, "destroyed"),
                Departure(10, GuidA, 200, "recovered"),
                Departure(10, GuidB, 100, "recovered"),
            };
            Assert.Equal(200, UnrecordedDepartures.FindPositive(list, 10, GuidA).UT);
            Assert.Null(UnrecordedDepartures.FindPositive(list, 10, GuidC));
            Assert.Null(UnrecordedDepartures.FindPositive(list, 10, null));
            Assert.Null(UnrecordedDepartures.FindPositive(list, 11, GuidA));
        }

        [Fact]
        public void ClassifyDeparture_BeforeTheLandingRemoves_AfterHolds()
        {
            var list = new List<UnrecordedDepartures.Entry>
            {
                Departure(10, GuidA, T - 100, "recovered"),
                Departure(11, GuidB, T + 100, "recovered"),
                Departure(12, GuidC, T, "terminated"),
            };
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.Remove,
                UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(10, GuidA, T, list, NotRecorded).Verdict);
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.HoldUntilDeparture,
                UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(11, GuidB, T, list, NotRecorded).Verdict);
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.Remove,
                UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(12, GuidC, T, list, NotRecorded).Verdict);
        }

        [Fact]
        public void ClassifyDeparture_RecordedOrUnknownOrAnotherLaunch_None()
        {
            var list = new List<UnrecordedDepartures.Entry> { Departure(10, GuidA, T - 100, "recovered") };
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.None,
                UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(10, GuidA, T, list, (p, g) => true).Verdict);
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.None,
                UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(10, GuidB, T, list, NotRecorded).Verdict);
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.None,
                UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(10, null, T, list, NotRecorded).Verdict);
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.None,
                UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(10, GuidA, double.NaN, list, NotRecorded).Verdict);
        }

        [Fact]
        public void ResolveDeparturePlan_SkipsExcluded_AndLogsEachDecision()
        {
            var world = new List<(uint, string)> { (10, GuidA), (11, GuidB), (12, GuidC) };
            var list = new List<UnrecordedDepartures.Entry>
            {
                Departure(10, GuidA, T - 100, "recovered"),
                Departure(11, GuidB, T + 100, "destroyed"),
                Departure(12, GuidC, T - 1, "recovered"),
            };

            List<UnrecordedWorldVessels.DepartureDecision> plan = UnrecordedWorldVessels.ResolveDeparturePlan(
                world, new HashSet<uint> { 12 }, T, list, NotRecorded, "refly-start");

            Assert.Equal(2, plan.Count);
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("(refly-start): remove pid=10")
                && l.Contains("departed=recovered"));
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("(refly-start): hold pid=11")
                && l.Contains("ut=1100.0"));
            Assert.DoesNotContain(logLines, l => l.Contains("pid=12 guid="));
        }

        [Fact]
        public void DropAfter_DropsOnlyLaterDepartures()
        {
            UnrecordedDepartures.Record(Departure(10, GuidA, 100, "recovered"));
            UnrecordedDepartures.Record(Departure(11, GuidB, 300, "recovered"));
            Assert.Equal(1, UnrecordedDepartures.DropAfter(200, "test"));
            Assert.Equal(10u, UnrecordedDepartures.Entries.Single().Pid);
            Assert.Equal(0, UnrecordedDepartures.DropAfter(double.NaN, "test"));
            Assert.Equal(1, UnrecordedDepartures.Count);
        }

        [Fact]
        public void SaveLoad_RoundTrips_AndSkipsUnreadableEntries()
        {
            UnrecordedDepartures.Record(Departure(10, GuidA, 100.25, "recovered"));
            UnrecordedDepartures.Record(Departure(11, GuidB, 300, "destroyed"));
            var node = new ConfigNode("PARSEK");
            Assert.Equal(2, UnrecordedDepartures.SaveInto(node));
            ConfigNode bad = node.GetNode(UnrecordedDepartures.NodeName).AddNode(UnrecordedDepartures.EntryNodeName);
            bad.AddValue("pid", "12");
            bad.AddValue("ut", "5");

            List<UnrecordedDepartures.Entry> loaded = UnrecordedDepartures.LoadFrom(node);

            Assert.Equal(2, loaded.Count);
            Assert.Equal(10u, loaded[0].Pid);
            Assert.Equal(GuidA, loaded[0].Guid);
            Assert.Equal(100.25, loaded[0].UT);
            Assert.Equal("recovered", loaded[0].Kind);
            Assert.Equal("Pod", loaded[0].Name);
            Assert.Equal("destroyed", loaded[1].Kind);
            Assert.Empty(UnrecordedDepartures.LoadFrom(new ConfigNode("PARSEK")));
        }

        [Fact]
        public void SaveInto_EmptySet_WritesNoNode()
        {
            var node = new ConfigNode("PARSEK");
            node.AddNode(UnrecordedDepartures.NodeName);
            Assert.Equal(0, UnrecordedDepartures.SaveInto(node));
            Assert.Null(node.GetNode(UnrecordedDepartures.NodeName));
        }

        // ---- load policy ----

        [Fact]
        public void LoadPolicy_ColdLoadsTheSave_StockRevertUndoesTheFlight_OthersKeepMemory()
        {
            Assert.Equal(LoadReconcileAction.Save,
                LoadReconcilePolicy.Decide(LoadKind.Cold, LoadStateCategory.UnrecordedDepartures).Action);
            Assert.Equal(LoadReconcileAction.MemoryUndoRevertedFlight,
                LoadReconcilePolicy.Decide(LoadKind.StockRevert, LoadStateCategory.UnrecordedDepartures).Action);
            foreach (LoadKind kind in new[] { LoadKind.PlainRewind, LoadKind.ReFlyStart, LoadKind.DiscardReFly,
                         LoadKind.QuickloadFlight, LoadKind.InSessionOther })
                Assert.Equal(LoadReconcileAction.Memory,
                    LoadReconcilePolicy.Decide(kind, LoadStateCategory.UnrecordedDepartures).Action);
        }

        // ---- the capture ----

        [Fact]
        public void PreRewindWorldCapture_VesselsOnlyWhileTheRestoredWorldLoadIsInForce()
        {
            PreRewindWorldCapture.ResetForTesting();
            try
            {
                var kerbal = new ConfigNode("KERBAL");
                kerbal.AddValue("name", "Jeb Kerman");
                PreRewindWorldCapture.InstallVessels(
                    new[] { Vessel(10, GuidA, crew: "Jeb Kerman") },
                    new Dictionary<string, ConfigNode> { ["Jeb Kerman"] = kerbal }, "DiscardReFly");

                Assert.True(PreRewindWorldCapture.IsHeld);
                PreRewindWorldCapture.OnScenarioLoad(restoredWorldLoad: true, "test");
                Assert.True(PreRewindWorldCapture.TryGetVessels(out IReadOnlyList<CapturedWorldVessel> vessels));
                Assert.Equal(10u, vessels.Single().Pid);
                Assert.True(PreRewindWorldCapture.TryGetVesselKerbal("Jeb Kerman", out ConfigNode node));
                Assert.Equal("Jeb Kerman", node.GetValue("name"));
                Assert.Contains(logLines, l => l.Contains("Pre-rewind world vessels captured (DiscardReFly): vessels=1 crewAboard=1"));

                PreRewindWorldCapture.OnScenarioLoad(restoredWorldLoad: false, "next load");
                Assert.False(PreRewindWorldCapture.TryGetVessels(out _));
                Assert.False(PreRewindWorldCapture.TryGetVesselKerbal("Jeb Kerman", out _));
            }
            finally
            {
                PreRewindWorldCapture.ResetForTesting();
            }
        }
    }
}
