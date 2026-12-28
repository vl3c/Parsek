using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Kerbals frozen aboard a recorded ship by DeepFreeze or by USI Life Support's cryo tank stay with
    /// it (todo DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD). The mod's classes are shaped like
    /// DeepFreeze 1.33.0.3's (namespace DF below).
    /// </summary>
    [Collection("Sequential")]
    public class FrozenCrewTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Bill = "Bill Kerman";
        private const string Bob = "Bob Kerman";
        private const string Val = "Valentina Kerman";
        private const uint FreezerUid = 900;
        private const uint PodUid = 901;
        private static readonly Guid ShipId = new Guid("11111111-2222-3333-4444-555555555555");
        private static readonly Guid OtherId = new Guid("99999999-2222-3333-4444-555555555555");

        private readonly List<string> logLines = new List<string>();
        private readonly HighLogic priorFetch = HighLogic.fetch;

        public FrozenCrewTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            DF.DeepFreeze.Instance = new DF.DeepFreeze();
            DF.DeepFreeze.APIReady = true;
        }

        public void Dispose()
        {
            HighLogic.fetch = priorFetch;
            LoadedMods.AllForTesting = null;
            DF.DeepFreeze.Instance = null;
            DF.DeepFreeze.APIReady = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void LoadDeepFreeze() => LoadedModsTests.Load(("DeepFreeze", "DeepFreeze"));

        private static DeepFreezeBook LoadedBook()
        {
            LoadDeepFreeze();
            DeepFreezeBook book = DeepFreezeBooks.Current();
            Assert.NotNull(book);
            return book;
        }

        private static DF.DFGameSettings Mod => DF.DeepFreeze.Instance.Settings;

        /// <summary>The mod's record of a freeze, as it writes one.</summary>
        private static void Freeze(string name, uint part, Guid ship, bool awake = false, string trait = "Pilot")
        {
            Mod.KnownFrozenKerbals[name] = new DF.KerbalInfo(50)
            {
                status = ProtoCrewMember.RosterStatus.Dead,
                type = awake ? ProtoCrewMember.KerbalType.Tourist : ProtoCrewMember.KerbalType.Unowned,
                vesselID = ship, vesselName = "Ark", partID = part, seatIdx = 2, seatName = "Seat3",
                experienceTraitName = trait,
            };
            Mod.knownFreezerParts[part] = new DF.PartInfo { vesselID = ship, numFrznCrew = 1, timeLastElectricity = 50, outofEC = true };
            Mod.knownVessels[ship] = new DF.VesselInfo { vesselName = "Ark", numFrznCrew = 1 };
        }

        private static ConfigNode Ship(params string[] seated)
        {
            var ship = new ConfigNode("VESSEL");
            ship.AddValue("pid", ShipId.ToString("N"));
            ship.AddValue("name", "Ark");
            ConfigNode pod = ship.AddNode("PART");
            pod.AddValue("uid", PodUid);
            pod.AddValue("persistentId", 7001);
            foreach (string name in seated)
                pod.AddValue("crew", name);
            ConfigNode freezer = ship.AddNode("PART");
            freezer.AddValue("uid", FreezerUid);
            freezer.AddValue("persistentId", 7000);
            return ship;
        }

        private static ConfigNode AddCryoTank(ConfigNode ship, bool on, string names)
        {
            ConfigNode module = ship.GetNodes("PART")[1].AddNode("MODULE");
            module.AddValue("name", "ModuleCryoFreezer");
            module.AddValue("KerbalName", names);
            module.AddValue("FreezerEngaged", on);
            return module;
        }

        private static ConfigNode Reloaded(ConfigNode node)
        {
            string path = Path.GetTempFileName();
            try
            {
                node.Save(path);
                return ConfigNode.Load(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ---------------------------------------------------------------- the note on the snapshot

        [Fact]
        public void Capture_NotesWhoIsFrozenAboardThisShip()
        {
            DeepFreezeBook book = LoadedBook();
            Freeze(Jeb, FreezerUid, ShipId);
            Freeze(Bill, 555, OtherId);
            Freeze(Bob, FreezerUid, ShipId, awake: true);

            ConfigNode ship = Ship(Val, Bob);
            Assert.Equal(new[] { Jeb }, FrozenCrewSnapshot.Capture(ship, book, true));

            ship = Reloaded(ship);
            Assert.Equal(new[] { Jeb }, FrozenCrewSnapshot.Names(ship));
            ConfigNode note = ship.GetNode(FrozenCrewSnapshot.NodeName);
            Assert.Equal(FreezerUid.ToString(), note.GetNode("KERBAL").GetValue("part"));
            Assert.Equal("Seat3", note.GetNode("KERBAL").GetNode("KerbalInfo").GetValue("seatName"));
            Assert.Equal(FreezerUid.ToString(), note.GetNode("PartInfo").GetValue("flightID"));
            Assert.NotNull(note.GetNode("VesselInfo"));
        }

        [Fact]
        public void Capture_NobodyFrozen_LeavesNoNote()
        {
            ConfigNode ship = Ship(Jeb);
            Assert.Empty(FrozenCrewSnapshot.Capture(ship, LoadedBook(), true));
            Assert.False(FrozenCrewSnapshot.HasCapture(ship));
        }

        [Theory]
        [InlineData(true, true, 2)]
        [InlineData(false, true, 0)] // thawed: the tank keeps the names
        [InlineData(true, false, 0)] // the mod is not there
        public void Capture_ReadsARunningCryoTank(bool on, bool modLoaded, int expected)
        {
            ConfigNode ship = Ship(Val);
            AddCryoTank(ship, on, Jeb + "|" + Bill);
            Assert.Equal(expected, FrozenCrewSnapshot.Capture(ship, null, modLoaded).Count);
            Assert.Equal(expected, FrozenCrewSnapshot.Names(ship).Count);
        }

        [Fact]
        public void AnOldSnapshotOfARunningCryoTank_ReadsAsBefore()
        {
            ConfigNode ship = Ship(Val);
            AddCryoTank(ship, true, Jeb);
            Assert.Equal(new[] { Val }, CrewReservationManager.ExtractCrewFromSnapshot(ship));
        }

        [Fact]
        public void TheListIsNotReadBeforeTheModHasLoadedIt()
        {
            LoadDeepFreeze();
            Freeze(Jeb, FreezerUid, ShipId);
            DF.DeepFreeze.APIReady = false;
            DeepFreezeBook book = DeepFreezeBooks.Current();
            Assert.True(book == null || !book.Names().Contains(Jeb));
        }

        // ---------------------------------------------------------------- he is crew

        private static ConfigNode ShipWithFrozenJeb()
        {
            DeepFreezeBook book = LoadedBook();
            Freeze(Jeb, FreezerUid, ShipId);
            ConfigNode ship = Ship(Val);
            FrozenCrewSnapshot.Capture(ship, book, false);
            return ship;
        }

        [Fact]
        public void AFrozenKerbal_IsReadAsCrew_InHisFreezer()
        {
            ConfigNode ship = ShipWithFrozenJeb();
            Assert.Equal(new[] { Val, Jeb }, CrewReservationManager.ExtractCrewFromSnapshot(ship));
            Dictionary<string, uint> seats = KerbalsModule.ExtractCrewPartPids(ship, null);
            Assert.Equal(7001u, seats[Val]);
            Assert.Equal(7000u, seats[Jeb]);
        }

        [Theory]
        [InlineData(TerminalState.Orbiting, KerbalEndState.Aboard)]
        [InlineData(TerminalState.Recovered, KerbalEndState.Recovered)]
        [InlineData(TerminalState.Destroyed, KerbalEndState.Dead)]
        public void FrozenAtTheEnd_HeSharesTheFateOfHisShip(TerminalState ending, KerbalEndState expected)
        {
            var rec = new Recording
            {
                RecordingId = "frozen", VesselName = "Ark", TerminalStateValue = ending,
                GhostVisualSnapshot = Ship(Val, Jeb), VesselSnapshot = ShipWithFrozenJeb(),
            };
            KerbalsModule.PopulateCrewEndStates(rec);
            Assert.Equal(expected, rec.CrewEndStates[Jeb]);
            Assert.Equal(expected, rec.CrewEndStates[Val]);
        }

        [Fact]
        public void TheCrewNameCache_SeesAChangeOfTheFrozen()
        {
            var cache = new RecordingCrewNameCache();
            var rec = new Recording { VesselSnapshot = ShipWithFrozenJeb() };
            Assert.Equal(new[] { Val, Jeb }, cache.Get(rec));
            Assert.Equal(new[] { Val, Jeb }, cache.Get(rec));
            cache.TakeCounts(out int reused, out int read);
            Assert.Equal((1, 1), (reused, read));

            FrozenCrewSnapshot.RenameKerbals(rec.VesselSnapshot, name => Bob);
            Assert.Equal(new[] { Val, Bob }, cache.Get(rec));
            FrozenCrewSnapshot.Drop(rec.VesselSnapshot, name => true);
            Assert.Equal(new[] { Val }, cache.Get(rec));
        }

        [Fact]
        public void AFrozenStandIn_IsNotedUnderHisOwner_AndComesBackHimself()
        {
            ConfigNode ship = ShipWithFrozenJeb();
            KerbalsModule.ReverseMapCrewNamesInSnapshot(
                ship, new Dictionary<string, string> { { Bill, Jeb } }, "test");
            Assert.Equal(new[] { Bill }, FrozenCrewSnapshot.Names(ship));

            Assert.Equal(1, KerbalsModule.SeatStandInsWhoFlew(ship, "test"));
            Assert.Equal(new[] { Jeb }, FrozenCrewSnapshot.Names(ship));
        }

        // ---------------------------------------------------------------- the ship is taken away

        [Fact]
        public void TakingAShipAway_TakesItsKerbalsOffTheList_AndNobodyElse()
        {
            DeepFreezeBook book = LoadedBook();
            Freeze(Jeb, FreezerUid, ShipId);
            Freeze(Bob, FreezerUid, ShipId, awake: true);
            Freeze(Bill, 555, OtherId);

            Assert.Equal(new[] { Bob, Jeb }, FrozenCrewReader.TakeOffList(book, ShipId).OrderBy(n => n));
            Assert.Equal(new[] { Bill }, Mod.KnownFrozenKerbals.Keys);
            Assert.Empty(FrozenCrewReader.TakeOffList(book, Guid.Empty));
        }

        private static ConfigNode Kerbal(ConfigNode roster, string name, string type, string state, string trait = "Pilot")
        {
            ConfigNode kerbal = roster.AddNode("KERBAL");
            kerbal.AddValue("name", name);
            kerbal.AddValue("type", type);
            kerbal.AddValue("trait", trait);
            kerbal.AddValue("state", state);
            return kerbal;
        }

        [Fact]
        public void AShipTakenOutOfASave_LeavesItsFrozenKerbalsAlive()
        {
            var game = new ConfigNode("GAME");
            ConfigNode roster = game.AddNode("ROSTER");
            ConfigNode jeb = Kerbal(roster, Jeb, "Unowned", "Dead");
            ConfigNode guest = Kerbal(roster, Bob, "Unowned", "Dead", "Tourist");
            ConfigNode bill = Kerbal(roster, Bill, "Crew", "Missing");
            ConfigNode other = Kerbal(roster, Val, "Unowned", "Dead");
            Freeze(Jeb, FreezerUid, ShipId);
            Freeze(Bob, FreezerUid, ShipId, trait: "Tourist");
            Freeze(Val, 555, OtherId);
            ConfigNode scenario = game.AddNode("SCENARIO");
            scenario.AddValue("name", "DeepFreeze");
            Mod.Save(scenario);
            ConfigNode ship = Ship();
            AddCryoTank(ship, true, Bill);

            var freed = FrozenCrewReader.ReleaseInSave(game, new[] { ship }, new ConfigNode[0], "test");

            Assert.Equal(new[] { Jeb, Bob, Bill }, freed);
            Assert.Equal("Crew Available", jeb.GetValue("type") + " " + jeb.GetValue("state"));
            Assert.Equal("Tourist Available", guest.GetValue("type") + " " + guest.GetValue("state"));
            Assert.Equal("Crew Available", bill.GetValue("type") + " " + bill.GetValue("state"));
            Assert.Equal("Unowned Dead", other.GetValue("type") + " " + other.GetValue("state"));
            Assert.Equal(new[] { Val }, DeepFreezeBooks.OpenSaved(game).Names());
        }

        /// <summary>A save made while the mod works on a kerbal. It freezes him in one step at the
        /// end, so until then he is ordinary crew in his seat. A thaw makes him Assigned at its start
        /// and takes him off the list, into his seat, at its end.</summary>
        [Theory]
        [InlineData(true, false, "Available")]
        [InlineData(true, true, "Assigned")]
        [InlineData(false, false, "Assigned")]
        public void ASaveMadeDuringAFreezeOrAThaw_LosesNobody(bool listed, bool seated, string expected)
        {
            var game = new ConfigNode("GAME");
            ConfigNode jeb = Kerbal(game.AddNode("ROSTER"), Jeb, "Crew", "Assigned");
            if (listed)
                Freeze(Jeb, FreezerUid, ShipId, awake: seated);
            ConfigNode scenario = game.AddNode("SCENARIO");
            scenario.AddValue("name", "DeepFreeze");
            Mod.Save(scenario);

            var freed = FrozenCrewReader.ReleaseInSave(game, new[] { Ship() }, new ConfigNode[0], "test");

            Assert.Equal(listed ? new[] { Jeb } : new string[0], freed);
            Assert.Equal("Crew " + expected, jeb.GetValue("type") + " " + jeb.GetValue("state"));
            Assert.Empty(DeepFreezeBooks.OpenSaved(game).Names());
        }

        [Theory]
        [InlineData("Rewind/PostLoadStripper.cs", "v.Die();")]
        [InlineData("Rewind/RewindInvoker.InPlaceDebris.cs", "v.Die();")]
        [InlineData("Controllers/ClaimedVesselRemoval.cs", "vessel.Die();")]
        [InlineData("Controllers/ParsekScenario.VesselStrip.cs", "protoVessels.RemoveAt(i);")]
        [InlineData("Controllers/ParsekScenario.RewindVesselHold.cs", "protoVessels.RemoveAt(index);")]
        public void EveryRemoval_FreesTheFrozenFirst(string file, string removal)
        {
            string code = SourceScanText.ReadCode(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", file));
            int at = code.IndexOf(removal, StringComparison.Ordinal);
            Assert.True(at > 0);
            int from = 0;
            for (; at >= 0; from = at + 1, at = code.IndexOf(removal, from, StringComparison.Ordinal))
                Assert.Contains("FrozenCrewKeeper.Release(", code.Substring(from, at - from));
        }

        // ---------------------------------------------------------------- the ship comes back

        [Fact]
        public void TheShipIsBack_HeIsOnTheListAgain_UnderItsNewIds_WithFreshClocks()
        {
            ConfigNode ship = ShipWithFrozenJeb();
            Mod.KnownFrozenKerbals.Clear();
            Mod.knownFreezerParts.Clear();
            Mod.knownVessels.Clear();
            Assert.Equal(2, FrozenCrewSnapshot.RemapPartUids(ship, new Dictionary<uint, uint> { { FreezerUid, 1234u } }));

            Assert.Equal(new[] { Jeb }, FrozenCrewKeeper.PutOnList(
                DeepFreezeBooks.Current(), ship, OtherId, "Ark II", 5000, name => true));

            DF.KerbalInfo jeb = Mod.KnownFrozenKerbals[Jeb];
            Assert.Equal((OtherId, 1234u, 2, "Seat3", "Pilot"),
                (jeb.vesselID, jeb.partID, jeb.seatIdx, jeb.seatName, jeb.experienceTraitName));
            Assert.Equal(ProtoCrewMember.KerbalType.Unowned, jeb.type);
            DF.PartInfo part = Mod.knownFreezerParts[1234];
            Assert.Equal((OtherId, 1, 5000.0, false), (part.vesselID, part.numFrznCrew, part.timeLastElectricity, part.outofEC));
            Assert.Equal("Ark II", Mod.knownVessels[OtherId].vesselName);
        }

        [Fact]
        public void PutOnList_LeavesOutAKerbalTheRosterDoesNotHave()
        {
            ConfigNode ship = ShipWithFrozenJeb();
            Mod.KnownFrozenKerbals.Clear();
            Assert.Empty(FrozenCrewKeeper.PutOnList(DeepFreezeBooks.Current(), ship, OtherId, "Ark", 1, name => false));
            Assert.Empty(FrozenCrewKeeper.PutOnList(null, ship, OtherId, "Ark", 1, name => true));
            Assert.Empty(Mod.KnownFrozenKerbals);
        }

        [Fact]
        public void TheSavedList_TakesAKerbalToo()
        {
            ConfigNode ship = ShipWithFrozenJeb();
            var game = new ConfigNode("GAME");
            ConfigNode scenario = game.AddNode("SCENARIO");
            scenario.AddValue("name", "DeepFreeze");
            Mod.KnownFrozenKerbals.Clear();
            Mod.Save(scenario);

            FrozenCrewKeeper.PutOnList(DeepFreezeBooks.OpenSaved(game), ship, OtherId, "Ark", 10, name => true);

            var loaded = new DF.DFGameSettings();
            loaded.Load(Reloaded(scenario));
            Assert.Equal(OtherId, loaded.KnownFrozenKerbals[Jeb].vesselID);
            Assert.Equal(OtherId, loaded.knownFreezerParts[FreezerUid].vesselID);
            Assert.True(loaded.knownVessels.ContainsKey(OtherId));
        }

        // catches: a rewind to a save from before the mod, whose scenario stock has just added empty.
        [Fact]
        public void ASaveFromBeforeTheMod_GetsItsListWithTheFirstKerbal()
        {
            ConfigNode ship = ShipWithFrozenJeb();
            var game = new ConfigNode("GAME");
            ConfigNode scenario = game.AddNode("SCENARIO");
            scenario.AddValue("name", "DeepFreeze");

            DeepFreezeBook book = DeepFreezeBooks.OpenSaved(game);
            Assert.Empty(book.Names());
            Assert.False(scenario.HasNode("DFGameSettings"));
            FrozenCrewKeeper.PutOnList(book, ship, OtherId, "Ark", 10, name => true);

            var loaded = new DF.DFGameSettings();
            loaded.Load(Reloaded(scenario));
            Assert.Equal(OtherId, loaded.KnownFrozenKerbals[Jeb].vesselID);
            Assert.Single(scenario.GetNodes("DFGameSettings"));
        }

        // catches: a kerbal left Assigned to no ship, whom stock takes for lost at the next load.
        [Fact]
        public void WhoCannotBeFrozenAgain_IsFree()
        {
            ConfigNode ship = ShipWithFrozenJeb();
            ProtoCrewMember jeb = KscCrewSwapTests.NewGame(Jeb)[Jeb];
            KscCrewSwapTests.SetField(jeb, "_rosterStatus", ProtoCrewMember.RosterStatus.Assigned);
            LoadedMods.AllForTesting = null;
            DF.DeepFreeze.APIReady = false;

            FrozenCrewKeeper.Restore(ship, OtherId, "Ark", "test");

            Assert.Equal(ProtoCrewMember.RosterStatus.Available, jeb.rosterStatus);
            Assert.Contains(logLines, l => l.Contains("[FrozenCrew]") && l.Contains("could not be frozen again"));
        }

        // catches: a frozen stand-in read as gone from the roster, so a new kerbal is made for him
        // at every recalculation.
        [Fact]
        public void AFrozenStandIn_IsStillOnTheRoster()
        {
            KerbalRoster roster = KscCrewSwapTests.NewGame(Jeb);
            KscCrewSwapTests.SetField(roster[Jeb], "_type", ProtoCrewMember.KerbalType.Unowned);
            KscCrewSwapTests.SetField(roster[Jeb], "_rosterStatus", ProtoCrewMember.RosterStatus.Dead);
            var facade = (KerbalsModule.IKerbalRosterFacade)Activator.CreateInstance(
                typeof(KerbalsModule).GetNestedType("KerbalRosterFacade", BindingFlags.NonPublic), roster);

            Assert.True(facade.TryGetStatus(Jeb, out ProtoCrewMember.RosterStatus status));
            Assert.Equal(ProtoCrewMember.RosterStatus.Dead, status);
            Assert.False(facade.TryGetStatus(Bill, out status));
        }

        // catches: a ship given up because everybody seated is dead, with a living kerbal frozen in it.
        [Theory]
        [InlineData(ProtoCrewMember.RosterStatus.Available, false)]
        [InlineData(ProtoCrewMember.RosterStatus.Dead, true)]
        public void ALivingFrozenKerbal_KeepsAShipOfTheDead(ProtoCrewMember.RosterStatus jebIs, bool givenUp)
        {
            ConfigNode ship = ShipWithFrozenJeb();
            KerbalRoster roster = KscCrewSwapTests.NewGame(Jeb, Val);
            KscCrewSwapTests.SetField(roster[Val], "_rosterStatus", ProtoCrewMember.RosterStatus.Dead);
            KscCrewSwapTests.SetField(roster[Jeb], "_rosterStatus", jebIs);

            Assert.Equal(givenUp, VesselSpawner.ShouldBlockSpawnForDeadCrewInSnapshot(ship, out _));
        }

        [Fact]
        public void ACryoTank_NamesWhoIsStillInIt()
        {
            ConfigNode ship = Ship();
            ConfigNode tank = AddCryoTank(ship, true, Jeb + "|" + Bill);
            FrozenCrewSnapshot.Capture(ship, null, true);

            FrozenCrewSnapshot.WriteCryoTanks(ship);
            Assert.Equal(Jeb + "|" + Bill, tank.GetValue("KerbalName"));

            FrozenCrewSnapshot.Drop(ship, name => name == Jeb);
            FrozenCrewSnapshot.WriteCryoTanks(ship);
            Assert.Equal(Bill + " True", tank.GetValue("KerbalName") + " " + tank.GetValue("FreezerEngaged"));

            FrozenCrewSnapshot.Drop(ship, name => true);
            FrozenCrewSnapshot.WriteCryoTanks(ship);
            Assert.Equal(" False", tank.GetValue("KerbalName") + " " + tank.GetValue("FreezerEngaged"));
        }

        [Fact]
        public void AKerbalAboardAnotherShip_IsNotFrozenHereToo()
        {
            ConfigNode ship = ShipWithFrozenJeb();
            Assert.Equal(1, VesselSpawner.RemoveDuplicateCrewFromSnapshotCore(
                ship, new Dictionary<string, string> { { Jeb, "\"Other\" (pid=5)" } }));
            Assert.Empty(FrozenCrewSnapshot.Names(ship));
            Assert.Contains(logLines, l => l.Contains("[Spawner]") && l.Contains("not frozen again"));
        }

        [Fact]
        public void AShipCarriedOverARewind_CountsItsFrozenAsCrew()
        {
            CapturedWorldVessel ship = CapturedWorldVessel.FromVesselNode(ShipWithFrozenJeb(), isGhost: false);
            Assert.Equal(new[] { Val, Jeb }, ship.Crew);
        }
    }
}

// Shaped like DeepFreeze 1.33.0.3: names, visibility and save keys are what Parsek reads.
namespace DF
{
    public class DeepFreeze
    {
        public static DeepFreeze Instance;
        public static bool APIReady;
        internal DFGameSettings DFgameSettings = new DFGameSettings();
        internal DFGameSettings Settings => DFgameSettings;
    }

    internal class DFGameSettings
    {
        internal readonly Dictionary<string, KerbalInfo> KnownFrozenKerbals = new Dictionary<string, KerbalInfo>();
        internal readonly Dictionary<Guid, VesselInfo> knownVessels = new Dictionary<Guid, VesselInfo>();
        internal readonly Dictionary<uint, PartInfo> knownFreezerParts = new Dictionary<uint, PartInfo>();

        internal void Save(ConfigNode scenario)
        {
            ConfigNode list = scenario.AddNode("DFGameSettings");
            foreach (var e in KnownFrozenKerbals) e.Value.Save(list).AddValue("kerbalName", e.Key);
            foreach (var e in knownVessels) e.Value.Save(list).AddValue("Guid", e.Key);
            foreach (var e in knownFreezerParts) e.Value.Save(list).AddValue("flightID", e.Key);
        }

        internal void Load(ConfigNode scenario)
        {
            ConfigNode list = scenario.GetNode("DFGameSettings");
            foreach (ConfigNode n in list.GetNodes("KerbalInfo"))
                KnownFrozenKerbals.Add(n.GetValue("kerbalName"), KerbalInfo.Load(n));
            foreach (ConfigNode n in list.GetNodes("VesselInfo"))
                knownVessels[new Guid(n.GetValue("Guid"))] = VesselInfo.Load(n);
            foreach (ConfigNode n in list.GetNodes("PartInfo"))
                knownFreezerParts[uint.Parse(n.GetValue("flightID"))] = PartInfo.Load(n);
        }
    }

    public class KerbalInfo
    {
        public double lastUpdate;
        public ProtoCrewMember.RosterStatus status;
        public ProtoCrewMember.KerbalType type;
        public Guid vesselID;
        public string vesselName;
        public uint partID;
        public int seatIdx;
        public string seatName;
        public string experienceTraitName;

        public KerbalInfo(double currentTime) { lastUpdate = currentTime; }

        public static KerbalInfo Load(ConfigNode node) => new KerbalInfo(
            double.Parse(node.GetValue("lastUpdate"), CultureInfo.InvariantCulture))
        {
            status = (ProtoCrewMember.RosterStatus)Enum.Parse(typeof(ProtoCrewMember.RosterStatus), node.GetValue("status")),
            type = (ProtoCrewMember.KerbalType)Enum.Parse(typeof(ProtoCrewMember.KerbalType), node.GetValue("type")),
            vesselID = new Guid(node.GetValue("vesselID")),
            vesselName = node.GetValue("VesselName"),
            partID = uint.Parse(node.GetValue("partID")),
            seatIdx = int.Parse(node.GetValue("seatIdx")),
            seatName = node.GetValue("seatName"),
            experienceTraitName = node.GetValue("experienceTraitName"),
        };

        public ConfigNode Save(ConfigNode config)
        {
            ConfigNode node = config.AddNode("KerbalInfo");
            node.AddValue("lastUpdate", lastUpdate);
            node.AddValue("status", status);
            node.AddValue("type", type);
            node.AddValue("vesselID", vesselID);
            node.AddValue("VesselName", vesselName);
            node.AddValue("partID", partID);
            node.AddValue("seatIdx", seatIdx);
            node.AddValue("seatName", seatName);
            node.AddValue("experienceTraitName", experienceTraitName);
            return node;
        }
    }

    internal class PartInfo
    {
        internal Guid vesselID;
        internal int numFrznCrew;
        internal double timeLastElectricity;
        internal bool outofEC;

        internal static PartInfo Load(ConfigNode node) => new PartInfo
        {
            vesselID = new Guid(node.GetValue("vesselID")),
            numFrznCrew = int.Parse(node.GetValue("numFrznCrew")),
            timeLastElectricity = double.Parse(node.GetValue("timeLastElectricity"), CultureInfo.InvariantCulture),
            outofEC = bool.Parse(node.GetValue("outofEC")),
        };

        internal ConfigNode Save(ConfigNode config)
        {
            ConfigNode node = config.AddNode("PartInfo");
            node.AddValue("vesselID", vesselID);
            node.AddValue("numFrznCrew", numFrznCrew);
            node.AddValue("timeLastElectricity", timeLastElectricity);
            node.AddValue("outofEC", outofEC);
            return node;
        }
    }

    internal class VesselInfo
    {
        internal string vesselName;
        internal int numFrznCrew;

        internal static VesselInfo Load(ConfigNode node) => new VesselInfo
        {
            vesselName = node.GetValue("vesselName"),
            numFrznCrew = int.Parse(node.GetValue("numFrznCrew")),
        };

        internal ConfigNode Save(ConfigNode config)
        {
            ConfigNode node = config.AddNode("VesselInfo");
            node.AddValue("vesselName", vesselName);
            node.AddValue("numFrznCrew", numFrznCrew);
            return node;
        }
    }
}
