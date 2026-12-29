using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Who sits in a ship the Space Center brings back at a recording's end
    /// (<see cref="ParsekKSC.SeatRecordedCrew"/>, todo REWIND-CREW-XP-LOST-TO-STAND-IN): the
    /// kerbals who flew it. The Space Center used to seat the stand-in of every held kerbal
    /// (v1 todo 167), which no other scene does. Also the in-flight swap's stand-in roster gate.
    /// </summary>
    [Collection("Sequential")]
    public partial class KscCrewSwapTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Bill = "Bill Kerman";
        private const string Val = "Valentina Kerman";
        private const string Mitcal = "Mitcal Kerman";
        private const string Dudrey = "Dudrey Kerman";

        private readonly List<string> logLines = new List<string>();
        private readonly HighLogic priorFetch = HighLogic.fetch;

        public KscCrewSwapTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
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
            CrewReservationManager.ResetReplacementsForTesting();
            HighLogic.fetch = priorFetch;
        }

        #region Who sits in a ship the Space Center brings back

        /// <summary>A vessel snapshot with one PART per crew list.</summary>
        private static ConfigNode Ship(params string[][] partCrews)
        {
            var snapshot = new ConfigNode("VESSEL");
            foreach (string[] crew in partCrews)
            {
                ConfigNode part = snapshot.AddNode("PART");
                part.AddValue("name", "mk1-3pod");
                foreach (string name in crew)
                    part.AddValue("crew", name);
                part.AddValue("mass", "2");
            }
            return snapshot;
        }

        /// <summary>The snapshot the recorder writes: stand-ins aboard are renamed to their
        /// owners and named in the seat record.</summary>
        private static ConfigNode AsRecorded(ConfigNode live, params string[] ownerThenStandIn)
        {
            var map = new Dictionary<string, string>();
            for (int i = 0; i < ownerThenStandIn.Length; i += 2)
                map[ownerThenStandIn[i]] = ownerThenStandIn[i + 1];
            KerbalsModule.ReverseMapCrewNamesInSnapshot(live, map, "test");
            return live;
        }

        private static List<string> SeatAtKsc(ConfigNode snapshot)
        {
            ParsekKSC.SeatRecordedCrew(snapshot, new Recording { VesselName = "Mun Lander" }, 7);
            return CrewReservationManager.ExtractCrewFromSnapshot(snapshot);
        }

        // catches: the ship coming back with the stand-in in the seat of the kerbal who flew it.
        [Fact]
        public void AHeldKerbal_ComesBackInHisOwnSeat()
        {
            CrewReservationManager.SetReplacement(Jeb, Mitcal);

            Assert.Equal(new[] { Jeb, Bill }, SeatAtKsc(Ship(new[] { Jeb, Bill })));
            Assert.Contains(logLines, l => l.Contains("[KSCSpawn]")
                && l.Contains("Crew seats for #7 \"Mun Lander\": the crew who flew it: "
                    + "Jebediah Kerman, Bill Kerman (standIns=0)"));
        }

        [Fact]
        public void EveryHeldKerbalOfACrew_ComesBackInHisOwnSeat()
        {
            CrewReservationManager.SetReplacement(Jeb, Mitcal);
            CrewReservationManager.SetReplacement(Val, Dudrey);

            Assert.Equal(new[] { Jeb, Bill, Val }, SeatAtKsc(Ship(new[] { Jeb }, new[] { Bill, Val })));
        }

        // The todo's symptom end to end, over the crew passes that decide it: the seat, then the
        // open deeds the spawn gives back by name.
        // catches: `[CrewFlightLog] Restore: 'Jebediah Kerman' outcome=NotAboard`.
        [Fact]
        public void AHeldKerbal_GetsHisOpenDeedsBack()
        {
            CrewReservationManager.SetReplacement(Jeb, Mitcal);
            ConfigNode snapshot = Ship(new[] { Jeb });
            CrewFlightLogSnapshot.WriteKerbal(snapshot, Jeb,
                new List<KerbalCareerLogEntry> { new KerbalCareerLogEntry(0, "PlantFlag", "Kerbin") });
            var jeb = (ProtoCrewMember)FormatterServices.GetUninitializedObject(typeof(ProtoCrewMember));
            jeb.careerLog = new FlightLog();
            jeb.flightLog = new FlightLog();

            SeatAtKsc(snapshot);
            CrewFlightLogSnapshot.RestoreForSpawnCore(snapshot, name => name == Jeb ? jeb : null, "RespawnVessel");

            Assert.Equal("PlantFlag", Assert.Single(jeb.flightLog.Entries).type);
            Assert.Contains(logLines, l => l.Contains("Restore: 'Jebediah Kerman' outcome=Added recorded=1 open=1"));
        }

        // Jeb's own flight can still be ahead when a flight his stand-in flew ends (two rewinds in
        // a row). catches: Jeb put in a ship he never flew, and so in two places later.
        [Fact]
        public void ASeatAStandInFlew_GoesToThatStandIn()
        {
            // The slot's stand-in of today is not the one who flew.
            CrewReservationManager.SetReplacement(Jeb, Dudrey);
            ConfigNode snapshot = AsRecorded(Ship(new[] { Bill, Mitcal }), Jeb, Mitcal);
            Assert.Equal(new[] { Bill, Jeb }, CrewReservationManager.ExtractCrewFromSnapshot(snapshot));

            Assert.Equal(new[] { Bill, Mitcal }, SeatAtKsc(snapshot));
            Assert.Contains(logLines, l => l.Contains("[KSCSpawn]")
                && l.Contains("the crew who flew it: Bill Kerman, Mitcal Kerman (standIns=1)"));
        }

        // An EVA is the kerbal himself. Lane EVA-21: the stand-in is flying another ship.
        [Fact]
        public void AHeldKerbalOnEva_ComesBackHimself()
        {
            CrewReservationManager.SetReplacement(Jeb, Mitcal);
            ConfigNode eva = Ship(new[] { Jeb });
            eva.GetNode("PART").SetValue("name", "kerbalEVA");

            Assert.Equal(new[] { Jeb }, SeatAtKsc(eva));
        }

        [Fact]
        public void ACrewlessShip_IsLeftAlone()
        {
            CrewReservationManager.SetReplacement(Jeb, Mitcal);
            Assert.Empty(SeatAtKsc(Ship(new string[0])));
            Assert.DoesNotContain(logLines, l => l.Contains("Crew seats for"));
        }

        // catches: the Space Center deciding its seats from today's reservations again.
        [Fact]
        public void Wiring_TheSpaceCenterSpawn_ReadsNoStandInMap()
        {
            string source = SourceScanText.ReadCode(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekKSC.cs"))).Replace("\r", "");
            int body = source.IndexOf("private static void SpawnAtKscEnd(", StringComparison.Ordinal);
            int seats = source.IndexOf("SeatRecordedCrew(spawnSnapshot, rec, recIdx);", body, StringComparison.Ordinal);
            int spawn = source.IndexOf("VesselSpawner.SpawnAtPosition(", body, StringComparison.Ordinal);
            Assert.True(body > 0 && seats > body && spawn > seats, $"body={body} seats={seats} spawn={spawn}");
            Assert.DoesNotContain("CrewReplacements", source);
        }

        #endregion

        #region A stand-in aboard a ship survives the spawn that seats his owner

        private static T Blank<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        internal static void SetField(object target, string name, object value) =>
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        /// <summary>A current game with a real roster of Available crew and no vessels: what a
        /// rewind to the Space Center leaves (RescueOrphanedCrew frees everybody).</summary>
        internal static KerbalRoster NewGame(params string[] names)
        {
            var roster = Blank<KerbalRoster>();
            FieldInfo kerbalsField = typeof(KerbalRoster).GetField("kerbals", BindingFlags.Instance | BindingFlags.NonPublic);
            var kerbals = (DictionaryValueList<string, ProtoCrewMember>)Activator.CreateInstance(kerbalsField.FieldType);
            kerbalsField.SetValue(roster, kerbals);
            foreach (string name in names)
            {
                var pcm = Blank<ProtoCrewMember>();
                SetField(pcm, "_name", name);
                SetField(pcm, "_rosterStatus", ProtoCrewMember.RosterStatus.Available);
                kerbals.Add(name, pcm);
            }
            var game = Blank<Game>();
            game.CrewRoster = roster;
            game.flightState = Blank<FlightState>();
            game.flightState.protoVessels = new List<ProtoVessel>();
            // HighLogic.CurrentGame reads and writes HighLogic.fetch, which is null headless.
            HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
            HighLogic.CurrentGame = game;
            return roster;
        }

        /// <summary>The Space Center spawn's crew passes in their own order (RespawnVessel /
        /// SpawnAtPosition), then the seats as stock's ProtoVessel fills them: each name looked
        /// up on the roster, null when he is not there (ProtoPartSnapshot).</summary>
        private static List<ProtoCrewMember> SpawnAtKsc(ConfigNode snapshot, string shipName, uint pid)
        {
            Game game = HighLogic.CurrentGame;
            ParsekKSC.SeatRecordedCrew(snapshot, new Recording { VesselName = shipName }, 1);
            VesselSpawner.RescueReservedMissingCrewInSnapshot(snapshot, new List<string>());
            VesselSpawner.RemoveDeadCrewFromSnapshot(snapshot);
            VesselSpawner.EnsureCrewExistInRoster(snapshot);
            CrewReservationManager.UnreserveCrewInSnapshot(snapshot);
            var holders = new Dictionary<string, string>();
            foreach (ProtoVessel other in game.flightState.protoVessels)
                foreach (string name in other.protoPartSnapshots[0].protoCrewNames)
                    holders[name] = other.vesselName;
            VesselSpawner.RemoveDuplicateCrewFromSnapshotCore(snapshot, holders);

            var part = Blank<ProtoPartSnapshot>();
            part.protoCrewNames = CrewReservationManager.ExtractCrewFromSnapshot(snapshot);
            part.protoModuleCrew = part.protoCrewNames.Select(n => game.CrewRoster[n]).ToList();
            var ship = Blank<ProtoVessel>();
            ship.vesselName = shipName;
            ship.persistentId = pid;
            ship.protoPartSnapshots = new List<ProtoPartSnapshot> { part };
            game.flightState.protoVessels.Add(ship);
            return part.protoModuleCrew;
        }

        // Two rewinds: Mitcal flew B while Jeb was held, B ends first. catches: Mitcal deleted
        // from the roster while he sits in B, when Jeb's own flight A ends.
        [Fact]
        public void AStandInAboardAnotherShip_IsKeptWhenHisOwnersFlightEnds()
        {
            KerbalRoster roster = NewGame(Jeb, Mitcal);
            ProtoCrewMember mitcal = roster[Mitcal];
            CrewReservationManager.SetReplacement(Jeb, Mitcal);

            Assert.Equal(new[] { mitcal }, SpawnAtKsc(AsRecorded(Ship(new[] { Mitcal }), Jeb, Mitcal), "B", 11));
            List<ProtoCrewMember> aboardA = SpawnAtKsc(Ship(new[] { Jeb }), "A", 12);

            Assert.Equal(new[] { roster[Jeb] }, aboardA);
            Assert.Same(mitcal, roster[Mitcal]);
            Assert.False(CrewReservationManager.CrewReplacements.ContainsKey(Jeb));
            Assert.Contains(logLines, l => l.Contains("Kept replacement 'Mitcal Kerman' (status: Available, aboard \"B\" (pid=11)"));
        }

        // Owner and stand-in flew one ship: the snapshot names Jeb twice. catches: Mitcal seated,
        // then deleted before the ProtoVessel reads the roster, which puts a null in the crew.
        [Fact]
        public void AStandInWhoFlewWithHisOwner_IsKeptAndSeated()
        {
            KerbalRoster roster = NewGame(Jeb, Mitcal);
            ProtoCrewMember mitcal = roster[Mitcal];
            CrewReservationManager.SetReplacement(Jeb, Mitcal);

            List<ProtoCrewMember> crew = SpawnAtKsc(AsRecorded(Ship(new[] { Mitcal, Jeb }), Jeb, Mitcal), "Rescue", 11);

            Assert.Equal(new[] { mitcal, roster[Jeb] }, crew);
            Assert.DoesNotContain(null, crew);
            Assert.False(CrewReservationManager.CrewReplacements.ContainsKey(Jeb));
            Assert.Contains(logLines, l => l.Contains("Kept replacement 'Mitcal Kerman' (status: Available, seated in this snapshot"));
        }

        // The mirror: an unused stand-in at home still leaves with the hold.
        [Fact]
        public void AStandInAtHome_IsStillRemoved()
        {
            KerbalRoster roster = NewGame(Jeb, Bill, Mitcal);
            CrewReservationManager.SetReplacement(Jeb, Mitcal);
            SpawnAtKsc(Ship(new[] { Bill }), "Other", 11);

            SpawnAtKsc(Ship(new[] { Jeb }), "A", 12);

            Assert.Null(roster[Mitcal]);
            Assert.Contains(logLines, l => l.Contains("Removed replacement 'Mitcal Kerman' (was unused)"));
        }

        // catches: a kerbal aboard a spawned ship offered for the next launch.
        [Fact]
        public void TheCrewOfASpawnedShip_IsAssigned_AndNobodyElse()
        {
            KerbalRoster roster = NewGame(Jeb, Bill, Val, Mitcal);
            SetField(roster[Val], "_rosterStatus", ProtoCrewMember.RosterStatus.Dead);

            Assert.Equal(1, VesselSpawner.AssignSpawnedCrew(Ship(new[] { Jeb, Val, "Nobody Kerman" }), "RespawnVessel"));

            Assert.Equal(ProtoCrewMember.RosterStatus.Assigned, roster[Jeb].rosterStatus);
            Assert.Equal(ProtoCrewMember.RosterStatus.Dead, roster[Val].rosterStatus);
            Assert.Equal(ProtoCrewMember.RosterStatus.Available, roster[Bill].rosterStatus);
            Assert.Equal(0, VesselSpawner.AssignSpawnedCrew(Ship(new[] { Jeb }), "RespawnVessel"));
            Assert.Single(logLines, l => l.Contains("Spawned crew Available -> Assigned (RespawnVessel): Jebediah Kerman"));
        }

        // Only a ship that really loaded: a failed load leaves the crew free.
        [Fact]
        public void Wiring_BothSpawnPrimitives_AssignTheCrewAfterTheLoad()
        {
            string source = SourceScanText.StripCSharpComments(VesselSpawnerSourceFiles.ReadAll(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"))));
            foreach (string context in new[] { "RespawnVessel", "SpawnAtPosition" })
            {
                int assign = source.IndexOf("AssignSpawnedCrew(spawnNode, \"" + context + "\");", StringComparison.Ordinal);
                int loaded = source.IndexOf("\"" + context + " null vesselRef\"", StringComparison.Ordinal);
                Assert.True(loaded > 0 && assign > loaded, $"{context}: loaded={loaded} assign={assign}");
            }
        }

        // A ghost map vessel is no ship. catches: a ghost's crew list keeping a stand-in.
        [Fact]
        public void AStandInNamedOnlyByAGhostMapVessel_IsStillRemoved()
        {
            KerbalRoster roster = NewGame(Jeb, Mitcal);
            CrewReservationManager.SetReplacement(Jeb, Mitcal);
            SpawnAtKsc(AsRecorded(Ship(new[] { Mitcal }), Jeb, Mitcal), "Ghost: B", 4242);
            GhostMapPresence.ghostMapVesselPids.Add(4242);
            try { CrewReservationManager.UnreserveCrewInSnapshot(Ship(new[] { Jeb })); }
            finally { GhostMapPresence.ghostMapVesselPids.Remove(4242); }

            Assert.Null(roster[Mitcal]);
        }

        #endregion

        #region SeatStandInsWhoFlew: the inverse of the recorder's reverse map

        private static string SeatsText(ConfigNode snapshot) => string.Join("|",
            snapshot.GetNodes("PART").Select(p => string.Join(";", p.GetValues("crew"))));

        [Fact]
        public void SeatStandInsWhoFlew_UndoesTheReverseMap_SeatForSeat()
        {
            string[][] crews = { new[] { Bill, Mitcal, Val }, new string[0], new[] { Dudrey } };
            string live = SeatsText(Ship(crews));
            ConfigNode snapshot = AsRecorded(Ship(crews), Jeb, Mitcal, "Bob Kerman", Dudrey);
            Assert.NotEqual(live, SeatsText(snapshot));

            Assert.Equal(2, KerbalsModule.SeatStandInsWhoFlew(snapshot, "test"));

            Assert.Equal(live, SeatsText(snapshot));
        }

        // A stand-in who rescues the kerbal he stands in for: both are aboard, and the recorder
        // writes the owner's name twice. catches: the stand-in seated twice in one ship.
        [Fact]
        public void SeatStandInsWhoFlew_OwnerAboardToo_EachSitsOnce()
        {
            ConfigNode snapshot = AsRecorded(Ship(new[] { Mitcal }, new[] { Jeb }), Jeb, Mitcal);
            Assert.Equal(new[] { Jeb, Jeb }, CrewReservationManager.ExtractCrewFromSnapshot(snapshot));

            Assert.Equal(1, KerbalsModule.SeatStandInsWhoFlew(snapshot, "test"));

            Assert.Equal(new[] { Mitcal, Jeb }, CrewReservationManager.ExtractCrewFromSnapshot(snapshot));
        }

        [Fact]
        public void SeatStandInsWhoFlew_TwoStandInsOfOneOwner_EachSitsOnce()
        {
            ConfigNode snapshot = Ship(new[] { Jeb, Jeb });
            ConfigNode record = snapshot.AddNode(KerbalsModule.SeatedStandInNodeName);
            record.AddValue("seat", Jeb + "|" + Mitcal);
            record.AddValue("seat", Jeb + "|" + Dudrey);

            Assert.Equal(2, KerbalsModule.SeatStandInsWhoFlew(snapshot, "test"));

            Assert.Equal(new[] { Mitcal, Dudrey }, CrewReservationManager.ExtractCrewFromSnapshot(snapshot));
        }

        // Mitcal owns a slot too, and his own stand-in is aboard as well.
        [Fact]
        public void SeatStandInsWhoFlew_AStandInWhoOwnsASlot_IsNotRenamedAgain()
        {
            ConfigNode snapshot = AsRecorded(Ship(new[] { Mitcal, Dudrey }), Jeb, Mitcal, Mitcal, Dudrey);
            Assert.Equal(new[] { Jeb, Mitcal }, CrewReservationManager.ExtractCrewFromSnapshot(snapshot));

            Assert.Equal(2, KerbalsModule.SeatStandInsWhoFlew(snapshot, "test"));

            Assert.Equal(new[] { Mitcal, Dudrey }, CrewReservationManager.ExtractCrewFromSnapshot(snapshot));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Jebediah Kerman")]
        [InlineData("|Mitcal Kerman")]
        [InlineData("Jebediah Kerman|")]
        public void SeatStandInsWhoFlew_NoUsableRecord_ChangesNothing(string seat)
        {
            Assert.Equal(0, KerbalsModule.SeatStandInsWhoFlew(null, "test"));
            ConfigNode snapshot = Ship(new[] { Jeb });
            if (seat != null)
                snapshot.AddNode(KerbalsModule.SeatedStandInNodeName).AddValue("seat", seat);

            Assert.Equal(0, KerbalsModule.SeatStandInsWhoFlew(snapshot, "test"));
            Assert.Equal(new[] { Jeb }, CrewReservationManager.ExtractCrewFromSnapshot(snapshot));
        }

        #endregion

        #region IsStandInPlaceable - roster status gate

        [Theory]
        [InlineData(ProtoCrewMember.RosterStatus.Available, true)]
        [InlineData(ProtoCrewMember.RosterStatus.Assigned, false)]
        [InlineData(ProtoCrewMember.RosterStatus.Dead, false)]
        [InlineData(ProtoCrewMember.RosterStatus.Missing, false)]
        public void IsStandInPlaceable_OnlyAvailableIsPlaceable(
            ProtoCrewMember.RosterStatus status, bool expected)
        {
            Assert.Equal(expected, CrewReservationManager.IsStandInPlaceable(status));
        }

        [Fact]
        public void ClassifyStandInForPlacement_InRoster_MapsStatusToVerdict()
        {
            // Internal enum cannot appear in a public Theory signature, so the
            // mapping is pinned in one fact: Available places, Missing rescues
            // then places, Assigned and Dead skip.
            Assert.Equal(CrewReservationManager.StandInPlacementCheck.Place,
                CrewReservationManager.ClassifyStandInForPlacement(
                    true, ProtoCrewMember.RosterStatus.Available));
            Assert.Equal(CrewReservationManager.StandInPlacementCheck.PlaceAfterMissingRescue,
                CrewReservationManager.ClassifyStandInForPlacement(
                    true, ProtoCrewMember.RosterStatus.Missing));
            Assert.Equal(CrewReservationManager.StandInPlacementCheck.SkipAssigned,
                CrewReservationManager.ClassifyStandInForPlacement(
                    true, ProtoCrewMember.RosterStatus.Assigned));
            Assert.Equal(CrewReservationManager.StandInPlacementCheck.SkipDead,
                CrewReservationManager.ClassifyStandInForPlacement(
                    true, ProtoCrewMember.RosterStatus.Dead));
        }

        [Fact]
        public void ClassifyStandInForPlacement_NotInRoster_AlwaysSkips()
        {
            Assert.Equal(CrewReservationManager.StandInPlacementCheck.SkipNotInRoster,
                CrewReservationManager.ClassifyStandInForPlacement(
                    false, ProtoCrewMember.RosterStatus.Available));
            Assert.Equal(CrewReservationManager.StandInPlacementCheck.SkipNotInRoster,
                CrewReservationManager.ClassifyStandInForPlacement(
                    false, ProtoCrewMember.RosterStatus.Assigned));
        }

        #endregion
    }
}
