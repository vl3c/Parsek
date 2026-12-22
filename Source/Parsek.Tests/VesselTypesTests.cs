using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using KSP.UI.Screens;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Ruling 11 of design-vessel-and-mission-names.md: the ship TYPE follows the same rules as
    /// the name (a type row on the decision, its own coverage and stale rule, refused kinds),
    /// and a ghost map vessel's stock rename accept renames the SHIP it replays (7.12).
    /// </summary>
    [Collection("Sequential")]
    public class VesselTypesTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorStoreSuppress;

        private const string G1 = "11111111111111111111111111111111";
        private const string G2 = "22222222222222222222222222222222";

        public VesselTypesTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionStructureBuilder.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            VesselNameStore.ResetForTesting();
            VesselNameStore.NowUtProviderForTesting = () => 1000.0;
            VesselNameGhostRename.ResetForTesting();
            DisplayNames.ResetSubscribersForTesting();
        }

        public void Dispose()
        {
            VesselNameGhostRename.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = priorStoreSuppress;
            DisplayNames.ResetSubscribersForTesting();
            MissionStructureBuilder.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ---------------------------------------------------------------- builders

        private static ConfigNode Snap(string type)
        {
            var n = new ConfigNode("VESSEL");
            if (type != null) n.AddValue("type", type);
            return n;
        }

        private static Recording Rec(string id, string vessel, double start, double end,
            uint pid = 0, string guid = null, string type = "Ship", string chain = null, int chainIndex = -1,
            bool debris = false)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = vessel,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ChainId = chain,
                ChainIndex = chainIndex,
                IsDebris = debris,
                TerminalStateValue = TerminalState.Orbiting,
                StartBodyName = "Kerbin",
                VesselSnapshot = type != null ? Snap(type) : null,
            };
        }

        private static RecordingTree Tree(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = id, RootRecordingId = recs[0].RecordingId };
            foreach (Recording r in recs)
            {
                r.TreeId = id;
                tree.Recordings[r.RecordingId] = r;
            }
            return tree;
        }

        private static void UseUniverse(params RecordingTree[] trees)
        {
            VesselNameStore.TreesProviderForTesting = () => trees;
        }

        private static VesselIdentity.Resolution Resolve(params RecordingTree[] trees)
            => VesselIdentity.Resolve(trees, null);

        private sealed class FakeVessel
        {
            internal readonly List<string> Writes = new List<string>();
            internal readonly List<VesselType> TypeWrites = new List<VesselType>();
            internal LiveVesselEntry Entry;
        }

        private static FakeVessel Live(string guid, uint pid, string name, VesselType type, string recordingLegId = null)
        {
            var f = new FakeVessel();
            f.Entry = new LiveVesselEntry
            {
                Guid = guid, Pid = pid, Name = name, RecordingLegId = recordingLegId, Type = type,
                Write = n => { f.Writes.Add(n); f.Entry.Name = n; return true; },
                WriteType = t => { f.TypeWrites.Add(t); f.Entry.Type = t; return true; },
            };
            return f;
        }

        // ---------------------------------------------------------------- kinds and parsing

        [Theory]
        [InlineData(VesselType.Debris)]
        [InlineData(VesselType.SpaceObject)]
        [InlineData(VesselType.Unknown)]
        [InlineData(VesselType.EVA)]
        [InlineData(VesselType.Flag)]
        [InlineData(VesselType.DeployedScienceController)]
        [InlineData(VesselType.DeployedSciencePart)]
        [InlineData(VesselType.DroppedPart)]
        [InlineData(VesselType.DeployedGroundPart)]
        public void RefusedKinds_AreNeverAChoice(VesselType t)
        {
            Assert.True(VesselNameStore.IsRefusedTypeKind(t));
            Assert.True(VesselTypeKinds.IsRefused(t));
            Assert.False(VesselRenameWriter.IsWritableTypeChange(VesselType.Ship, t));
            Assert.False(VesselRenameWriter.IsWritableTypeChange(t, VesselType.Ship));
        }

        [Theory]
        [InlineData(VesselType.Probe)]
        [InlineData(VesselType.Relay)]
        [InlineData(VesselType.Rover)]
        [InlineData(VesselType.Lander)]
        [InlineData(VesselType.Ship)]
        [InlineData(VesselType.Plane)]
        [InlineData(VesselType.Station)]
        [InlineData(VesselType.Base)]
        public void ShipKinds_AreChoices(VesselType t)
        {
            Assert.False(VesselNameStore.IsRefusedTypeKind(t));
            Assert.True(VesselRenameWriter.IsWritableTypeChange(VesselType.Ship, t));
        }

        [Fact]
        public void SnapshotType_ParsesAsStockDoes()
        {
            Assert.True(VesselNameStore.TryParseSnapshotType(Snap("Probe"), out VesselType p));
            Assert.Equal(VesselType.Probe, p);
            Assert.True(VesselNameStore.TryParseSnapshotType(Snap("relay"), out VesselType r));
            Assert.Equal(VesselType.Relay, r);
            Assert.False(VesselNameStore.TryParseSnapshotType(Snap("Banana"), out _));
            Assert.False(VesselNameStore.TryParseSnapshotType(Snap("999"), out _));
            Assert.False(VesselNameStore.TryParseSnapshotType(Snap(null), out _));
            Assert.False(VesselNameStore.TryParseSnapshotType(null, out _));
        }

        // ---------------------------------------------------------------- type row (ruling 11)

        // catches: a type row that covers a leg stock retyped into debris (a debris leg would
        // take the chosen type), or that keeps a refused kind as a prior type (the live write
        // would then retype a debris vessel into the chosen type).
        [Fact]
        public void TypeRow_CoversShipLegs_LeavesDebrisAndRefusedKindsAlone()
        {
            Recording h = Rec("h", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship", chain: "c", chainIndex: 0);
            Recording k = Rec("k", "Ship", 10, 20, pid: 1, guid: G1, type: "Debris", chain: "c", chainIndex: 1);
            RecordingTree t = Tree("T", h, k);
            VesselIdentity.Resolution res = Resolve(t);
            Assert.True(res.TryGetIdentity("h", out VesselIdentity.Identity identity));

            VesselTypeRow row = VesselNameStore.BuildTypeRow(res, identity, VesselType.Probe, null,
                new[] { VesselType.Debris, VesselType.Lander });

            Assert.Equal(VesselType.Probe, row.Type);
            Assert.Contains("h", row.CoveredLegIds);
            Assert.Contains("k", row.UncoveredLegIds);
            Assert.Equal(new[] { VesselType.Lander, VesselType.Ship }.OrderBy(x => x), row.PriorTypes.OrderBy(x => x));
            Assert.DoesNotContain(VesselType.Debris, row.PriorTypes);
            Assert.Equal(VesselType.Ship, row.CapturedTypes["h"]);
        }

        // catches: a later leg classified by name instead of type, or an unknown type read as
        // covered (a leg with no snapshot must wait, not take the chosen type).
        [Fact]
        public void ClassifyTypeLegs_LaterLegs_ByTheirOwnCapturedType()
        {
            var row = new VesselTypeRow { Type = VesselType.Probe };
            row.PriorTypes.Add(VesselType.Ship);
            Recording a = Rec("a", "S", 0, 10, pid: 1, guid: G1, type: "Probe", chain: "c", chainIndex: 0);
            Recording b = Rec("b", "S", 10, 20, pid: 1, guid: G1, type: "Ship", chain: "c", chainIndex: 1);
            Recording c = Rec("c", "S", 20, 30, pid: 1, guid: G1, type: "Rover", chain: "c", chainIndex: 2);
            Recording d = Rec("d", "S", 30, 40, pid: 1, guid: G1, type: null, chain: "c", chainIndex: 3);
            Recording e = Rec("e", "S", 40, 50, pid: 1, guid: G1, type: "Probe", chain: "c", chainIndex: 4, debris: true);
            RecordingTree t = Tree("T", a, b, c, d, e);
            VesselIdentity.Resolution res = Resolve(t);
            Assert.True(res.TryGetIdentity("a", out VesselIdentity.Identity identity));

            int covered = VesselNameStore.ClassifyTypeLegs(row, identity, res, out int uncovered);

            Assert.Equal(2, covered);
            Assert.Equal(2, uncovered);
            Assert.Contains("a", row.CoveredLegIds);
            Assert.Contains("b", row.CoveredLegIds);
            Assert.Contains("c", row.UncoveredLegIds);
            Assert.Contains("e", row.UncoveredLegIds);
            Assert.False(row.IsClassified("d"));
        }

        [Fact]
        public void DecideLiveTypeWrite_Verdicts()
        {
            var d = new VesselNameDecision { Seq = 1, Name = "P1", TypeRow = new VesselTypeRow { Type = VesselType.Probe } };
            d.TypeRow.PriorTypes.Add(VesselType.Ship);
            d.TypeRow.CoveredLegIds.Add("c");
            d.TypeRow.CapturedTypes["c"] = VesselType.Lander;
            d.TypeRow.UncoveredLegIds.Add("u");
            Assert.Equal(LiveWriteVerdict.NoDecision,
                VesselNameLiveSync.DecideLiveTypeWrite(new VesselNameDecision { Name = "x" }, "c", VesselType.Ship));
            Assert.Equal(LiveWriteVerdict.NoCurrentLeg, VesselNameLiveSync.DecideLiveTypeWrite(d, null, VesselType.Ship));
            Assert.Equal(LiveWriteVerdict.Uncovered, VesselNameLiveSync.DecideLiveTypeWrite(d, "u", VesselType.Ship));
            Assert.Equal(LiveWriteVerdict.Unclassified, VesselNameLiveSync.DecideLiveTypeWrite(d, "new", VesselType.Ship));
            Assert.Equal(LiveWriteVerdict.AlreadyNamed, VesselNameLiveSync.DecideLiveTypeWrite(d, "c", VesselType.Probe));
            Assert.Equal(LiveWriteVerdict.RefusedKind, VesselNameLiveSync.DecideLiveTypeWrite(d, "c", VesselType.Debris));
            Assert.Equal(LiveWriteVerdict.Write, VesselNameLiveSync.DecideLiveTypeWrite(d, "c", VesselType.Ship));
            Assert.Equal(LiveWriteVerdict.Write, VesselNameLiveSync.DecideLiveTypeWrite(d, "c", VesselType.Lander));
            Assert.Equal(LiveWriteVerdict.UnchosenName, VesselNameLiveSync.DecideLiveTypeWrite(d, "c", VesselType.Rover));
        }

        // ---------------------------------------------------------------- Parsek rename with a type

        [Fact]
        public void ParsekRename_NameAndType_OneDecisionWithATypeRow()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);

            Assert.True(VesselNameStore.RecordParsekRename(a, "Relay-1", new[] { t }, out _, VesselType.Relay));

            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Equal("Relay-1", d.Name);
            Assert.True(d.NameChosen);
            Assert.Equal(VesselType.Relay, d.TypeRow.Type);
            Assert.Contains("a", d.TypeRow.CoveredLegIds);
            Assert.Contains(VesselType.Ship, d.TypeRow.PriorTypes);
            Assert.Equal("Relay-1", a.VesselName);
            Assert.True(VesselNameStore.TryGetDisplayType("a", out VesselType shown));
            Assert.Equal(VesselType.Relay, shown);
            Assert.Equal(VesselType.Relay, GhostMapPresence.ResolveVesselType(a.VesselSnapshot, "a"));
            // The recording's own snapshot is never edited (owner rule 4).
            Assert.Equal("Ship", a.VesselSnapshot.GetValue("type"));
        }

        // catches: a type-only choice written as a name decision (it would rename the ship to
        // its own name, covering legs stock named automatically) or not written at all.
        [Fact]
        public void ParsekRename_TypeOnly_AddsATypeOnlyDecision_NoNameChange()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            int names = DisplayNames.Version;

            Assert.True(VesselNameStore.RecordParsekRename(a, "Ship", new[] { t }, out _, VesselType.Station));

            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.False(d.NameChosen);
            Assert.Empty(d.CoveredLegIds);
            Assert.Equal(VesselType.Station, d.TypeRow.Type);
            Assert.Equal("Ship", a.VesselName);
            Assert.NotEqual(names, DisplayNames.Version);
            Assert.Null(VesselNameSpawn.ResolveSpawnStampName(Resolve(t), a, out string why));
            Assert.Equal(VesselType.Station, VesselNameSpawn.ResolveSpawnStampType(Resolve(t), a, out _));
            Assert.Null(VesselNameStore.DecisionNameForVessel(G1, 0u));
            Assert.Contains(logLines, l => l.Contains("[INFO][VesselNames]") && l.Contains("Vessel type decision recorded")
                && l.Contains("type=Station") && l.Contains("nameChosen=false"));

            // The live write rule writes the type, never a name, for a type-only decision.
            FakeVessel live = Live(G1, 1, "Ship", VesselType.Ship);
            VesselNameLiveSync.ApplyLiveWriteRule(Resolve(t), new[] { live.Entry }, null, "test", "test");
            Assert.Empty(live.Writes);
            Assert.Equal(new[] { VesselType.Station }, live.TypeWrites.ToArray());
        }

        // catches: a type-only choice that drops the name row (the earlier name decision would be
        // lost) or re-covers its uncovered legs.
        [Fact]
        public void ParsekRename_TypeOnlyAfterAName_KeepsTheNameRow()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            Assert.True(VesselNameStore.RecordParsekRename(a, "Named", new[] { t }, out _));
            VesselNameDecision named = Assert.Single(VesselNameStore.Decisions);
            named.UncoveredLegIds.Add("ghost-leg");

            Assert.True(VesselNameStore.RecordParsekRename(a, "Named", new[] { t }, out _, VesselType.Lander));

            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.True(d.Seq > named.Seq);
            Assert.True(d.NameChosen);
            Assert.Equal("Named", d.Name);
            Assert.Contains("a", d.CoveredLegIds);
            Assert.Contains("ghost-leg", d.UncoveredLegIds);
            Assert.Equal(VesselType.Lander, d.TypeRow.Type);
        }

        // catches: ruling 9 / 11 broken - a debris row taking a ship type, or a refused chosen
        // type landing anywhere; the name is still recorded.
        [Fact]
        public void ParsekRename_DebrisRowOrRefusedType_RecordsTheNameOnly()
        {
            Recording deb = Rec("d", "Ship Debris", 0, 10, pid: 5, guid: G2, type: "Debris", debris: true);
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a, deb);
            UseUniverse(t);

            Assert.True(VesselNameStore.RecordParsekRename(deb, "Fairing", new[] { t }, out _, VesselType.Probe));
            Assert.True(VesselNameStore.RecordParsekRename(a, "Renamed", new[] { t }, out _, VesselType.Debris));

            Assert.Null(VesselNameStore.FindByGuid(G2).TypeRow);
            Assert.Equal("Fairing", VesselNameStore.FindByGuid(G2).Name);
            Assert.Null(VesselNameStore.FindByGuid(G1).TypeRow);
            Assert.Equal("Renamed", a.VesselName);
            Assert.Contains(logLines, l => l.Contains("Parsek type choice dropped") && l.Contains("reason=type-row-kind"));
            Assert.Contains(logLines, l => l.Contains("Parsek type choice dropped") && l.Contains("reason=type-kind"));

            // A type-only choice that is refused writes nothing.
            int before = VesselNameStore.Decisions.Count;
            Assert.False(VesselNameStore.RecordParsekRename(deb, "Fairing", new[] { t }, out string refusal, VesselType.Probe));
            Assert.Equal(VesselNameStore.RefusalUnchanged, refusal);
            Assert.Equal(before, VesselNameStore.Decisions.Count);
        }

        [Fact]
        public void TypeDecision_Refusals()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            Recording noGuid = Rec("n", "Old", 0, 10, pid: 2, type: "Ship");
            RecordingTree t = Tree("T", a, noGuid);
            VesselIdentity.Resolution res = Resolve(t);

            Assert.False(VesselNameStore.TryRecordTypeDecision(res, null, VesselType.Probe, VesselNameSource.ParsekRename,
                1.0, out _, out string r0));
            Assert.Equal(VesselNameStore.RefusalNoRecording, r0);
            Assert.False(VesselNameStore.TryRecordTypeDecision(res, a, VesselType.Flag, VesselNameSource.ParsekRename,
                1.0, out _, out string r1));
            Assert.Equal(VesselNameStore.RefusalTypeKind, r1);
            Assert.False(VesselNameStore.TryRecordTypeDecision(res, a, VesselType.Ship, VesselNameSource.ParsekRename,
                1.0, out _, out string r2));
            Assert.Equal(VesselNameStore.RefusalTypeUnchanged, r2);
            Assert.False(VesselNameStore.TryRecordTypeDecision(res, noGuid, VesselType.Probe, VesselNameSource.ParsekRename,
                1.0, out _, out string r3));
            Assert.Equal(VesselNameStore.RefusalNoGuid, r3);
            Assert.Empty(VesselNameStore.Decisions);
        }

        // ---------------------------------------------------------------- live type rule

        // catches: the live type rule writing over a type stock chose automatically (a decoupled
        // stage stock retyped), or failing to write a stale prior type.
        [Fact]
        public void LiveTypeRule_WritesAStaleType_KeepsStockAutomaticTypeOnTheOpenLeg()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            Assert.True(VesselNameStore.RecordParsekRename(a, "Ship", new[] { t }, out _, VesselType.Probe));

            FakeVessel stale = Live(G1, 1, "Ship", VesselType.Ship, recordingLegId: "a");
            LiveWriteResult r1 = VesselNameLiveSync.ApplyLiveWriteRule(Resolve(t), new[] { stale.Entry }, null, "test", "test");
            Assert.Equal(new[] { VesselType.Probe }, stale.TypeWrites.ToArray());
            Assert.Equal(1, r1.TypesWritten);

            FakeVessel auto = Live(G1, 1, "Ship", VesselType.Rover, recordingLegId: "a");
            LiveWriteResult r2 = VesselNameLiveSync.ApplyLiveWriteRule(Resolve(t), new[] { auto.Entry }, null, "test", "test");
            Assert.Empty(auto.TypeWrites);
            Assert.Equal(1, r2.LegsUncoveredByStockType);
            Assert.Contains("a", VesselNameStore.FindByGuid(G1).TypeRow.UncoveredLegIds);
            Assert.Contains(logLines, l => l.Contains("stock automatic type kept") && l.Contains("open leg marked type-uncovered"));

            FakeVessel debris = Live(G1, 1, "Ship", VesselType.Debris);
            LiveWriteResult r3 = VesselNameLiveSync.ApplyLiveWriteRule(Resolve(t), new[] { debris.Entry }, null, "test", "test");
            Assert.Empty(debris.TypeWrites);
        }

        // ---------------------------------------------------------------- stock accept on a real ship

        [Fact]
        public void StockAccept_TypeOnly_OnARealShip_IsAStockDecision()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);

            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "Ship", "Ship",
                VesselNameSource.StockDialog, null, null, 1000.0, out VesselNameDecision d, out string outcome,
                VesselType.Ship, VesselType.Probe));

            Assert.Equal("recorded", outcome);
            Assert.False(d.NameChosen);
            Assert.Equal(VesselNameSource.StockDialog, d.Source);
            Assert.Equal(VesselType.Probe, d.TypeRow.Type);
            Assert.Contains(VesselType.Ship, d.TypeRow.PriorTypes);
            Assert.Equal("Ship", a.VesselName);
        }

        [Fact]
        public void StockAccept_NameAndType_OneDecision_TypeToDebrisIsNotRecorded()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);

            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "Ship", "Lander-1",
                VesselNameSource.StockDialog, null, null, 1000.0, out VesselNameDecision d, out _,
                VesselType.Ship, VesselType.Lander));
            Assert.Equal("Lander-1", d.Name);
            Assert.Equal(VesselType.Lander, d.TypeRow.Type);

            Assert.False(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "Lander-1", "Lander-1",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out string refused,
                VesselType.Lander, VesselType.Debris));
            Assert.Equal("type-refused-kind", refused);
            Assert.Equal(VesselType.Lander, VesselNameStore.FindByGuid(G1).TypeRow.Type);

            Assert.False(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, true, "Lander-1", "X",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out string ghost,
                VesselType.Lander, VesselType.Probe));
            Assert.Equal("ghost-map", ghost);
        }

        // catches: a stock type change that survives a revert (ruling 5 applies to the type row
        // exactly as to the name).
        [Fact]
        public void Revert_UndoesAStockTypeChange()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            Assert.True(VesselNameStore.RecordParsekRename(a, "Kept", new[] { t }, out _, VesselType.Relay));
            VesselNameStore.NoteFlightReady(new object());
            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "Kept", "Kept",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out _, VesselType.Relay, VesselType.Rover));
            Assert.Equal(VesselType.Rover, VesselNameStore.FindByGuid(G1).TypeRow.Type);

            VesselNameStore.UndoCurrentFlightEpoch("onload:StockRevert");

            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Equal(VesselType.Relay, d.TypeRow.Type);
            Assert.Equal(VesselNameSource.ParsekRename, d.Source);
        }

        // ---------------------------------------------------------------- codec

        [Fact]
        public void Codec_TypeRowAndTypeOnlyDecision_RoundTrip()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            Recording b = Rec("b", "Other", 0, 10, pid: 2, guid: G2, type: "Ship");
            RecordingTree t = Tree("T", a, b);
            UseUniverse(t);
            Assert.True(VesselNameStore.RecordParsekRename(a, "Named", new[] { t }, out _, VesselType.Probe));
            Assert.True(VesselNameStore.RecordParsekRename(b, "Other", new[] { t }, out _, VesselType.Base));

            var scenario = new ConfigNode("SCENARIO");
            VesselNameStore.Save(scenario);
            ConfigNode node = scenario.GetNode(VesselNameStore.NodeName);
            // The named decision is a DECISION with a TYPE child; the type-only one is a
            // TYPE_DECISION, a node a build before ruling 11 never reads (it drops it on save).
            ConfigNode[] dns = node.GetNodes("DECISION");
            Assert.Single(dns);
            Assert.Equal("Probe", dns[0].GetNode(VesselNameStore.TypeNodeName).GetValue("type"));
            ConfigNode[] typeOnlyNodes = node.GetNodes(VesselNameStore.TypeDecisionNodeName);
            Assert.Single(typeOnlyNodes);
            ConfigNode typeOnly = typeOnlyNodes[0];
            Assert.Null(typeOnly.GetValue("nameChosen"));
            Assert.Empty(typeOnly.GetValues("covered"));
            Assert.Equal("Base", typeOnly.GetNode(VesselNameStore.TypeNodeName).GetValue("type"));

            VesselNameStore.Load(scenario);

            VesselNameDecision named = VesselNameStore.FindByGuid(G1);
            Assert.True(named.NameChosen);
            Assert.Equal(VesselType.Probe, named.TypeRow.Type);
            Assert.Contains("a", named.TypeRow.CoveredLegIds);
            Assert.Equal(VesselType.Ship, named.TypeRow.CapturedTypes["a"]);
            Assert.Contains(VesselType.Ship, named.TypeRow.PriorTypes);
            VesselNameDecision other = VesselNameStore.FindByGuid(G2);
            Assert.False(other.NameChosen);
            Assert.Equal(VesselType.Base, other.TypeRow.Type);
            // The per-row origin seqs the revert undo reads are memory only (no key is written;
            // a revert never crosses a cold load): a load gives each row its decision's own seq.
            Assert.Null(dns[0].GetValue("nameRowSeq"));
            Assert.Equal(named.Seq, named.NameRowSeq);
            Assert.Equal(named.Seq, named.TypeRow.OriginSeq);
            Assert.Equal(0, other.NameRowSeq);
            Assert.Equal(other.Seq, other.TypeRow.OriginSeq);

            // What a build before ruling 11 keeps: the DECISION nodes with their TYPE child
            // stripped. It reads as the named decision alone, with no type row.
            var olderScenario = new ConfigNode("SCENARIO");
            ConfigNode olderNode = olderScenario.AddNode(VesselNameStore.NodeName);
            olderNode.AddValue("nextSeq", node.GetValue("nextSeq"));
            ConfigNode copy = dns[0].CreateCopy();
            copy.RemoveNodes(VesselNameStore.TypeNodeName);
            olderNode.AddNode(copy);
            VesselNameStore.Load(olderScenario);
            Assert.Equal(1, VesselNameStore.DecisionCount);
            Assert.Null(VesselNameStore.FindByGuid(G1).TypeRow);
            Assert.Null(VesselNameStore.FindByGuid(G2));
        }

        // catches: a TYPE_DECISION with no readable type row loaded as an empty decision (it would
        // then be a decision naming nothing and typing nothing), or one with a blank name skipped.
        [Fact]
        public void Codec_TypeDecisionNeedsATypeRow_AndMayHaveABlankName()
        {
            var scenario = new ConfigNode("SCENARIO");
            ConfigNode node = scenario.AddNode(VesselNameStore.NodeName);
            node.AddValue("nextSeq", "9");
            ConfigNode good = node.AddNode(VesselNameStore.TypeDecisionNodeName);
            good.AddValue("seq", "3");
            good.AddValue("guid", G1);
            good.AddValue("name", "");
            good.AddValue("source", "StockDialog");
            ConfigNode gt = good.AddNode(VesselNameStore.TypeNodeName);
            gt.AddValue("type", "Relay");
            gt.AddValue("covered", "a");
            ConfigNode bad = node.AddNode(VesselNameStore.TypeDecisionNodeName);
            bad.AddValue("seq", "4");
            bad.AddValue("guid", G2);
            bad.AddValue("name", "No Type");

            VesselNameStore.Load(scenario);

            VesselNameDecision d = VesselNameStore.FindByGuid(G1);
            Assert.NotNull(d);
            Assert.False(d.NameChosen);
            Assert.Equal(VesselType.Relay, d.TypeRow.Type);
            Assert.Contains("a", d.TypeRow.CoveredLegIds);
            Assert.Null(VesselNameStore.FindByGuid(G2));
            Assert.Contains(logLines, l => l.Contains("[WARN][VesselNames]")
                && l.Contains("TYPE_DECISION seq=4") && l.Contains("no readable TYPE row"));
        }

        // catches: a decision written by a build before ruling 11 (no TYPE, no nameChosen) read as
        // type-only, or a malformed TYPE child taking the whole decision with it.
        [Fact]
        public void Codec_OlderNodeLoads_AndAnUnreadableTypeRowIsDroppedAlone()
        {
            var scenario = new ConfigNode("SCENARIO");
            ConfigNode node = scenario.AddNode(VesselNameStore.NodeName);
            node.AddValue("nextSeq", "4");
            ConfigNode old = node.AddNode("DECISION");
            old.AddValue("seq", "1");
            old.AddValue("guid", G1);
            old.AddValue("name", "Old Build");
            old.AddValue("covered", "a");
            old.AddValue("source", "ParsekRename");
            old.AddValue("ut", "5");
            ConfigNode bad = node.AddNode("DECISION");
            bad.AddValue("seq", "2");
            bad.AddValue("guid", G2);
            bad.AddValue("name", "Bad Type");
            bad.AddValue("source", "ParsekRename");
            bad.AddValue("ut", "6");
            bad.AddNode(VesselNameStore.TypeNodeName).AddValue("type", "Debris");

            VesselNameStore.Load(scenario);

            VesselNameDecision d1 = VesselNameStore.FindByGuid(G1);
            Assert.True(d1.NameChosen);
            Assert.Null(d1.TypeRow);
            VesselNameDecision d2 = VesselNameStore.FindByGuid(G2);
            Assert.NotNull(d2);
            Assert.Equal("Bad Type", d2.Name);
            Assert.Null(d2.TypeRow);
            Assert.Contains(logLines, l => l.Contains("[WARN][VesselNames]") && l.Contains("Debris"));
        }

        // ---------------------------------------------------------------- spawn stamp

        [Fact]
        public void SpawnStamp_Type_SetsVesselAndPriorityPart_RefusesDebris()
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("type", "Ship");
            ConfigNode p0 = node.AddNode("PART");
            ConfigNode p1 = node.AddNode("PART");
            ConfigNode vn = p1.AddNode("VESSELNAMING");
            vn.AddValue("name", "Core");
            vn.AddValue("type", "Ship");
            vn.AddValue("priority", "2");

            Assert.Equal(1, VesselNameSpawn.StampSpawnNodeType(node, VesselType.Probe));
            Assert.Equal("Probe", node.GetValue("type"));
            Assert.Equal("Probe", vn.GetValue("type"));
            Assert.Equal("Core", vn.GetValue("name"));
            Assert.Null(p0.GetNode("VESSELNAMING"));

            var debris = new ConfigNode("VESSEL");
            debris.AddValue("type", "Debris");
            Assert.Equal(-2, VesselNameSpawn.StampSpawnNodeType(debris, VesselType.Probe));
            Assert.Equal("Debris", debris.GetValue("type"));
            Assert.Equal(-2, VesselNameSpawn.StampSpawnNodeType(node, VesselType.Flag));
            Assert.Equal("Probe", node.GetValue("type"));
        }

        [Fact]
        public void PriorityNaming_TypeWrite_TouchesOnlyTheType()
        {
            var parts = new List<VesselNaming>
            {
                null,
                new VesselNaming { vesselName = "low", namingPriority = 1, vesselType = VesselType.Ship },
                new VesselNaming { vesselName = "best", namingPriority = 3, vesselType = VesselType.Ship },
            };
            Assert.Equal(2, VesselRenameWriter.ApplyTypeToPriorityNaming(parts, VesselType.Relay));
            Assert.Equal(VesselType.Relay, parts[2].vesselType);
            Assert.Equal("best", parts[2].vesselName);
            Assert.Equal(3, parts[2].namingPriority);
            Assert.Equal(VesselType.Ship, parts[1].vesselType);
        }

        // ---------------------------------------------------------------- ghost path (7.12)

        [Fact]
        public void Ghost_PrefixStrip_Seed_AndRouting()
        {
            string prefix = GhostMapPresence.GhostVesselNamePrefix;
            Assert.Equal("Ship", VesselNameGhostRename.StripGhostPrefix(prefix + "Ship"));
            Assert.Equal("Ship", VesselNameGhostRename.StripGhostPrefix(prefix + prefix + "Ship "));
            Assert.Equal("Plain", VesselNameGhostRename.StripGhostPrefix("Plain"));
            Assert.Null(VesselNameGhostRename.StripGhostPrefix(null));

            GhostRenameDialogSeed s1 = VesselNameGhostRename.DecideDialogSeed("Ship", prefix + "Ship", VesselType.Probe);
            Assert.Equal("Ship", s1.Name);
            Assert.Equal(VesselType.Probe, s1.Type);
            Assert.True(s1.AllowTypeChange);
            GhostRenameDialogSeed s2 = VesselNameGhostRename.DecideDialogSeed(null, prefix + "Booster", VesselType.Debris);
            Assert.Equal("Booster", s2.Name);
            Assert.False(s2.AllowTypeChange);

            Assert.True(VesselNameGhostRename.ShouldRouteAccept(true, false));
            Assert.False(VesselNameGhostRename.ShouldRouteAccept(true, true));
            Assert.False(VesselNameGhostRename.ShouldRouteAccept(false, false));
        }

        private List<string> ArmGhost(Recording rec, bool inFlight, RecordingTree universe)
            => ArmGhost(rec, inFlight ? GameScenes.FLIGHT : GameScenes.SPACECENTER, universe);

        private List<string> ArmGhost(Recording rec, GameScenes scene, RecordingTree universe)
        {
            var locks = new List<string>();
            VesselNameGhostRename.RemoveControlLockForTesting = id => locks.Add(id);
            VesselNameGhostRename.GhostRecordingProviderForTesting = pid => rec;
            VesselNameGhostRename.SceneProviderForTesting = () => scene;
            VesselNameGhostRename.UniverseProviderForTesting = () => new[] { universe };
            return locks;
        }

        // catches: the skipped stock body leaving the rename dialog's control lock held (every
        // input stays locked), on any outcome.
        [Fact]
        public void GhostAccept_RenamesTheShip_AndAlwaysRemovesTheLock()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            string prefix = GhostMapPresence.GhostVesselNamePrefix;

            List<string> locks = ArmGhost(a, true, t);
            // The refresh runs after the decision and before the unlock: stock's Vessel Info
            // panel re-reads the ghost's name on the lock change, so it must already be new.
            Action refresh = () => locks.Add("refresh:" + a.VesselName);
            Assert.True(VesselNameGhostRename.OnGhostRenameAccepted(900u, prefix + "Ship", VesselType.Ship,
                prefix + "Courier", VesselType.Relay, refresh, out string outcome));
            Assert.Equal(VesselNameGhostRename.OutcomeRecorded, outcome);
            Assert.Equal(new[] { "refresh:Courier", "vesselRenameDialog" }, locks.ToArray());
            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Equal("Courier", d.Name);
            Assert.Equal(VesselNameSource.ParsekRename, d.Source);
            Assert.Equal(VesselType.Relay, d.TypeRow.Type);
            Assert.Equal("Courier", a.VesselName);
            Assert.Contains(logLines, l => l.Contains("[INFO][VesselNames]") && l.Contains("Ghost rename accept: pid=900")
                && l.Contains("outcome=recorded"));

            // Unchanged: still unlocks, records nothing.
            locks.Clear();
            Assert.False(VesselNameGhostRename.OnGhostRenameAccepted(900u, prefix + "Courier", VesselType.Relay,
                "Courier", VesselType.Relay, refresh, out string same));
            Assert.Equal(VesselNameGhostRename.OutcomeUnchanged, same);
            Assert.Equal(new[] { "vesselRenameDialog" }, locks.ToArray());

            // Outside FLIGHT and the Tracking Station: refused, unlocked.
            locks = ArmGhost(a, false, t);
            Assert.False(VesselNameGhostRename.OnGhostRenameAccepted(900u, prefix + "Courier", VesselType.Relay,
                "Elsewhere", VesselType.Relay, refresh, out string outside));
            Assert.Equal(VesselNameGhostRename.OutcomeWrongScene, outside);
            Assert.Single(locks);
            Assert.Equal("Courier", a.VesselName);
            Assert.Equal(VesselNameGhostRename.OutcomeWrongScene, VesselNameGhostRename.LastAccept.Outcome);

            // No recording: refused, unlocked.
            locks = ArmGhost(null, true, t);
            Assert.False(VesselNameGhostRename.OnGhostRenameAccepted(901u, prefix + "X", VesselType.Ship,
                "Y", VesselType.Ship, refresh, out string none));
            Assert.Equal(VesselNameGhostRename.OutcomeNoRecording, none);
            Assert.Single(locks);

            // A throwing lookup: refused, unlocked.
            locks = ArmGhost(a, true, t);
            VesselNameGhostRename.GhostRecordingProviderForTesting = pid => throw new InvalidOperationException("boom");
            Assert.False(VesselNameGhostRename.OnGhostRenameAccepted(902u, prefix + "X", VesselType.Ship,
                "Y", VesselType.Ship, refresh, out _));
            Assert.Equal(new[] { "vesselRenameDialog" }, locks.ToArray());
            Assert.Contains(logLines, l => l.Contains("[WARN][VesselNames]") && l.Contains("Ghost rename accept threw"));

            // A throwing refresh: the decision stands, the lock is still removed.
            locks = ArmGhost(a, true, t);
            Assert.True(VesselNameGhostRename.OnGhostRenameAccepted(900u, prefix + "Courier", VesselType.Relay,
                "Courier Two", VesselType.Relay, () => throw new InvalidOperationException("refresh boom"), out string thrown));
            Assert.Equal(VesselNameGhostRename.OutcomeRecorded, thrown);
            Assert.Equal("Courier Two", a.VesselName);
            Assert.Equal(new[] { "vesselRenameDialog" }, locks.ToArray());
            Assert.Contains(logLines, l => l.Contains("[WARN][VesselNames]") && l.Contains("ghost refresh threw"));
        }

        [Fact]
        public void GhostAccept_GuidlessLegacyGhost_IsRefused_DebrisGhostRenamesItsDebrisOnly()
        {
            Recording legacy = Rec("l", "Legacy", 0, 10, pid: 1, type: "Ship");
            Recording deb = Rec("d", "Ship Debris", 0, 10, pid: 2, guid: G2, type: "Debris", debris: true);
            Recording ship = Rec("s", "Ship", 0, 10, pid: 3, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", ship, legacy, deb);
            UseUniverse(t);

            ArmGhost(legacy, true, t);
            Assert.False(VesselNameGhostRename.OnGhostRenameAccepted(1u, "Ghost: Legacy", VesselType.Ship,
                "New", VesselType.Ship, null, out string noGuid));
            Assert.Equal(VesselNameStore.RefusalNoGuid, noGuid);
            Assert.Equal("Legacy", legacy.VesselName);

            ArmGhost(deb, true, t);
            Assert.True(VesselNameGhostRename.OnGhostRenameAccepted(2u, "Ghost: Ship Debris", VesselType.Debris,
                "Fairing Half", VesselType.Debris, null, out string ok));
            Assert.Equal(VesselNameGhostRename.OutcomeRecorded, ok);
            Assert.Equal("Fairing Half", deb.VesselName);
            Assert.Equal("Ship", ship.VesselName);
            Assert.Null(VesselNameStore.FindByGuid(G2).TypeRow);
        }

        // catches: the in-place ghost proto refresh retyping a proto that already shows the
        // ship's type (a needless write per tick) or missing a changed type.
        [Fact]
        public void GhostProtoRetype_OnlyWhenTheShipTypeDiffers()
        {
            Assert.Null(GhostMapPresence.ResolveGhostProtoRetype(VesselType.Probe, VesselType.Probe));
            Assert.Equal(VesselType.Relay, GhostMapPresence.ResolveGhostProtoRetype(VesselType.Probe, VesselType.Relay));
            Assert.Null(GhostMapPresence.ResolveGhostProtoRename("Ghost: Ship", "Ship"));
            Assert.Equal("Ghost: Courier", GhostMapPresence.ResolveGhostProtoRename("Ghost: Ship", "Courier"));
        }

        // catches: a ghost icon reading the snapshot's type while a decision's type row covers
        // the leg (the chosen type must win), or reading a chosen type for a leg the row leaves
        // uncovered (a debris leg keeps its snapshot type).
        [Fact]
        public void GhostType_ChosenTypeWinsOnlyOnCoveredLegs()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            Recording deb = Rec("d", "Ship Debris", 10, 20, pid: 2, guid: G1, type: "Debris", debris: true);
            RecordingTree t = Tree("T", a, deb);
            UseUniverse(t);
            Assert.Equal(VesselType.Ship, GhostMapPresence.ResolveVesselType(a.VesselSnapshot, "a"));
            Assert.True(VesselNameStore.RecordParsekRename(a, "Ship", new[] { t }, out _, VesselType.Station));
            Assert.Equal(VesselType.Station, GhostMapPresence.ResolveVesselType(a.VesselSnapshot, "a"));
            Assert.Equal(VesselType.Debris, GhostMapPresence.ResolveVesselType(deb.VesselSnapshot, "d"));
            Assert.Equal(VesselType.Ship, GhostMapPresence.ResolveVesselType(a.VesselSnapshot, null));
        }

        // catches: the Tracking Station's ghost accept refused as an outside-FLIGHT accept
        // (ruling 11: the Vessel Info panel there renames the ship too), and any scene other
        // than FLIGHT or the Tracking Station recording a rename.
        [Fact]
        public void GhostAccept_InTheTrackingStation_RenamesTheShip_OtherScenesRefuse()
        {
            Assert.True(VesselNameGhostRename.IsGhostRenameScene(GameScenes.FLIGHT));
            Assert.True(VesselNameGhostRename.IsGhostRenameScene(GameScenes.TRACKSTATION));
            Assert.False(VesselNameGhostRename.IsGhostRenameScene(GameScenes.SPACECENTER));
            Assert.False(VesselNameGhostRename.IsGhostRenameScene(GameScenes.EDITOR));
            Assert.False(VesselNameGhostRename.IsGhostRenameScene(GameScenes.MAINMENU));
            Assert.False(VesselNameGhostRename.IsGhostRenameScene(GameScenes.LOADING));

            Recording a = Rec("a", "Relay", 0, 10, pid: 1, guid: G1, type: "Relay");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            string prefix = GhostMapPresence.GhostVesselNamePrefix;

            List<string> locks = ArmGhost(a, GameScenes.EDITOR, t);
            Assert.False(VesselNameGhostRename.OnGhostRenameAccepted(900u, prefix + "Relay", VesselType.Relay,
                "Editor Name", VesselType.Probe, null, out string editor));
            Assert.Equal(VesselNameGhostRename.OutcomeWrongScene, editor);
            Assert.Empty(VesselNameStore.Decisions);
            Assert.Equal(new[] { "vesselRenameDialog" }, locks.ToArray());

            locks = ArmGhost(a, GameScenes.TRACKSTATION, t);
            Action refresh = () => locks.Add("refresh:" + a.VesselName);
            GhostRenameDialogSeed seed = VesselNameGhostRename.BuildDialogSeedForGhost(900u, prefix + "Relay", VesselType.Relay);
            Assert.Equal("Relay", seed.Name);
            Assert.Equal(VesselType.Relay, seed.Type);
            Assert.True(VesselNameGhostRename.OnGhostRenameAccepted(900u, prefix + "Relay", VesselType.Relay,
                prefix + "TS Courier", VesselType.Probe, refresh, out string ts));
            Assert.Equal(VesselNameGhostRename.OutcomeRecorded, ts);
            Assert.Equal(new[] { "refresh:TS Courier", "vesselRenameDialog" }, locks.ToArray());
            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Equal("TS Courier", d.Name);
            Assert.Equal(VesselNameSource.ParsekRename, d.Source);
            Assert.Equal(VesselType.Probe, d.TypeRow.Type);
            Assert.Equal(900u, VesselNameGhostRename.LastAccept.Pid);
            Assert.Equal("a", VesselNameGhostRename.LastAccept.RecordingId);
            Assert.Equal(VesselNameGhostRename.OutcomeRecorded, VesselNameGhostRename.LastAccept.Outcome);
            Assert.Contains(logLines, l => l.Contains("[INFO][VesselNames]") && l.Contains("Ghost rename accept: pid=900")
                && l.Contains("scene=TRACKSTATION outcome=recorded"));

            VesselNameGhostRename.ClearLastAccept();
            Assert.Null(VesselNameGhostRename.LastAccept);
        }

        // catches: a ghost rename recorded as a stock rename, which the stock revert of the
        // flight it was made in would undo (ruling 5 keeps a Parsek rename).
        [Fact]
        public void GhostAccept_SurvivesTheRevertOfItsFlight()
        {
            Recording a = Rec("a", "Ship", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            VesselNameStore.NoteFlightReady(new object());
            ArmGhost(a, true, t);
            Assert.True(VesselNameGhostRename.OnGhostRenameAccepted(900u, "Ghost: Ship", VesselType.Ship,
                "Courier", VesselType.Relay, null, out _));

            VesselNameStore.UndoCurrentFlightEpoch("onload:StockRevert");

            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Equal("Courier", d.Name);
            Assert.Equal(VesselNameSource.ParsekRename, d.Source);
            Assert.Equal(VesselType.Relay, d.TypeRow.Type);
            Assert.Equal("Courier", a.VesselName);
        }

        // catches: a ghost dialog seeded from the vessel snapshot alone, which a chain head after
        // a split, a Destroyed ending or debris does not have: the dialog opened on an invented
        // Ship, a name-only accept recorded Ship as a type the player never chose, and the live
        // rule then retyped the real probe (ruling 11: a type is recorded only as a choice).
        [Fact]
        public void GhostSeed_NoVesselSnapshot_SeedsTheShownType_NameOnlyAcceptRecordsNoType()
        {
            Recording a = Rec("a", "P", 0, 10, pid: 1, guid: G1, type: null);
            a.GhostVisualSnapshot = Snap("Probe");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            ArmGhost(a, true, t);

            GhostRenameDialogSeed seed = VesselNameGhostRename.BuildDialogSeedForGhost(900u, "Ghost: P", VesselType.Ship);
            Assert.Equal(VesselType.Probe, seed.Type);
            Assert.True(seed.TypeKnown);
            Assert.True(seed.AllowTypeChange);
            Assert.Equal("P", seed.Name);

            Assert.True(VesselNameGhostRename.OnGhostRenameAccepted(900u, "Ghost: P", VesselType.Ship,
                "Q", seed.Type, null, out string outcome));
            Assert.Equal(VesselNameGhostRename.OutcomeRecorded, outcome);
            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Equal("Q", d.Name);
            Assert.Null(d.TypeRow);
            Assert.Null(VesselNameSpawn.ResolveSpawnStampType(Resolve(t), a, out _));
            Assert.Contains(logLines, l => l.Contains("Ghost rename accept: pid=900") && l.Contains("opened=Probe")
                && l.Contains("typeChoice=none"));

            // The real probe keeps its type; only the name is written.
            FakeVessel live = Live(G1, 1, "P", VesselType.Probe, recordingLegId: "a");
            VesselNameLiveSync.ApplyLiveWriteRule(Resolve(t), new[] { live.Entry }, null, "test", "test");
            Assert.Empty(live.TypeWrites);
            Assert.Equal(new[] { "Q" }, live.Writes.ToArray());

            // A type the player moves off the opened one is still recorded.
            GhostRenameDialogSeed again = VesselNameGhostRename.BuildDialogSeedForGhost(900u, "Ghost: Q", VesselType.Probe);
            Assert.Equal(VesselType.Probe, again.Type);
            Assert.True(VesselNameGhostRename.OnGhostRenameAccepted(900u, "Ghost: Q", VesselType.Probe,
                "Q", VesselType.Relay, null, out _));
            Assert.Equal(VesselType.Relay, VesselNameStore.FindByGuid(G1).TypeRow.Type);
            Assert.Equal("Q", VesselNameStore.FindByGuid(G1).Name);
        }

        // catches: a dialog with no resolvable type offering (and recording) the ghost proto's
        // default type as the ship's.
        [Fact]
        public void GhostSeed_NoTypeResolvable_HidesTheTypeButtons_AndNeverRecordsAType()
        {
            Recording a = Rec("a", "P", 0, 10, pid: 1, guid: G1, type: null);
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            ArmGhost(a, true, t);

            GhostRenameDialogSeed seed = VesselNameGhostRename.BuildDialogSeedForGhost(900u, "Ghost: P", VesselType.Ship);
            Assert.False(seed.TypeKnown);
            Assert.False(seed.AllowTypeChange);
            Assert.Equal(VesselType.Ship, seed.Type);

            Assert.True(VesselNameGhostRename.OnGhostRenameAccepted(900u, "Ghost: P", VesselType.Ship,
                "Q", VesselType.Probe, null, out _));
            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Equal("Q", d.Name);
            Assert.Null(d.TypeRow);
            Assert.Contains(logLines, l => l.Contains("Ghost rename accept: pid=900") && l.Contains("opened=unknown"));
        }

        [Fact]
        public void GhostAcceptTypeChoice_ComparesWithWhatTheDialogOpenedWith()
        {
            var known = new GhostRenameDialogSeed { Type = VesselType.Probe, TypeKnown = true };
            var unknown = new GhostRenameDialogSeed { Type = VesselType.Ship, TypeKnown = false };
            Assert.Null(VesselNameGhostRename.DecideAcceptedTypeChoice(true, known, VesselType.Ship, VesselType.Probe));
            Assert.Equal(VesselType.Ship,
                VesselNameGhostRename.DecideAcceptedTypeChoice(true, known, VesselType.Ship, VesselType.Ship));
            Assert.Null(VesselNameGhostRename.DecideAcceptedTypeChoice(true, unknown, VesselType.Ship, VesselType.Relay));
            // Unseeded (the seed patch did not run): stock's dialog opened on the ghost proto's type.
            Assert.Null(VesselNameGhostRename.DecideAcceptedTypeChoice(false, default, VesselType.Ship, VesselType.Ship));
            Assert.Equal(VesselType.Relay,
                VesselNameGhostRename.DecideAcceptedTypeChoice(false, default, VesselType.Ship, VesselType.Relay));

            // A held seed is consumed once, and only by its own ghost and recording.
            VesselNameGhostRename.NoteDialogOpened(5u, "r", known);
            Assert.False(VesselNameGhostRename.TryTakeOpenedSeed(6u, "r", out _));
            Assert.False(VesselNameGhostRename.TryTakeOpenedSeed(5u, "other", out _));
            Assert.True(VesselNameGhostRename.TryTakeOpenedSeed(5u, "r", out GhostRenameDialogSeed taken));
            Assert.Equal(VesselType.Probe, taken.Type);
            Assert.False(VesselNameGhostRename.TryTakeOpenedSeed(5u, "r", out _));
        }

        // ---------------------------------------------------------------- revert undo per row

        // catches: a Parsek type-only choice carrying a same-flight stock NAME past the revert
        // (the type-only decision copied the stock name row under its own ParsekRename source,
        // so the undo kept it and wrote the reverted name onto the live ship). Ruling 5: the
        // stock name goes, the Parsek type stays.
        [Fact]
        public void Revert_StockNameThenParsekType_UndoesTheNameKeepsTheType()
        {
            Recording a = Rec("a", "A", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            VesselNameStore.NoteFlightReady(new object());
            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "A", "B",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out _, VesselType.Ship, VesselType.Ship));
            Assert.Equal("B", a.VesselName);
            Assert.True(VesselNameStore.RecordParsekRename(a, "B", new[] { t }, out _, VesselType.Probe));
            VesselNameDecision typed = Assert.Single(VesselNameStore.Decisions);
            Assert.True(typed.NameChosen);
            Assert.Equal("B", typed.Name);

            VesselNameStore.UndoResult r = VesselNameStore.UndoEpoch(VesselNameStore.FlightEpoch, Resolve(t), "revert");

            Assert.Equal(1, r.KeptParsekRename);
            Assert.Equal(1, r.RowsUndone);
            Assert.Equal(0, r.KeptReplacedLater);
            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.False(d.NameChosen);
            Assert.Empty(d.CoveredLegIds);
            Assert.Equal(VesselType.Probe, d.TypeRow.Type);
            Assert.Equal(VesselNameSource.ParsekRename, d.Source);
            Assert.Equal("A", a.VesselName);
            Assert.Null(VesselNameStore.DecisionNameForVessel(G1, 0u));
            Assert.Null(VesselNameSpawn.ResolveSpawnStampName(Resolve(t), a, out _));
            Assert.Contains(logLines, l => l.Contains("Revert undo: stock decision seq=") && l.Contains("name 'B' -> none")
                && l.Contains("its own rows kept"));

            // The live ship (back to A after the stock revert, or still B) is never renamed;
            // its type is written to the Parsek choice.
            FakeVessel liveA = Live(G1, 1, "A", VesselType.Ship, recordingLegId: "a");
            FakeVessel liveB = Live(G1, 1, "B", VesselType.Ship, recordingLegId: "a");
            VesselNameLiveSync.ApplyLiveWriteRule(Resolve(t), new[] { liveA.Entry, liveB.Entry }, null, "test", "test");
            Assert.Empty(liveA.Writes);
            Assert.Empty(liveB.Writes);
            Assert.Equal(new[] { VesselType.Probe }, liveA.TypeWrites.ToArray());
        }

        // catches: the mirror - a Parsek name-only rename carrying a same-flight stock TYPE past
        // the revert (the restored ship was retyped to the cancelled type).
        [Fact]
        public void Revert_StockTypeThenParsekName_UndoesTheTypeKeepsTheName()
        {
            Recording a = Rec("a", "Alpha", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            VesselNameStore.NoteFlightReady(new object());
            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "Alpha", "Alpha",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out _, VesselType.Ship, VesselType.Probe));
            Assert.True(VesselNameStore.RecordParsekRename(a, "Beta", new[] { t }, out _));
            Assert.Equal(VesselType.Probe, VesselNameStore.FindByGuid(G1).TypeRow.Type);

            VesselNameStore.UndoResult r = VesselNameStore.UndoEpoch(VesselNameStore.FlightEpoch, Resolve(t), "revert");

            Assert.Equal(1, r.RowsUndone);
            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.True(d.NameChosen);
            Assert.Equal("Beta", d.Name);
            Assert.Null(d.TypeRow);
            Assert.Equal("Beta", a.VesselName);
            Assert.NotEqual(LiveWriteVerdict.Write, VesselNameLiveSync.DecideLiveTypeWrite(d, "a", VesselType.Ship));
            Assert.False(VesselNameStore.TryGetDisplayType("a", out _));

            FakeVessel live = Live(G1, 1, "Alpha", VesselType.Ship, recordingLegId: "a");
            VesselNameLiveSync.ApplyLiveWriteRule(Resolve(t), new[] { live.Entry }, null, "test", "test");
            Assert.Empty(live.TypeWrites);
            Assert.Equal(new[] { "Beta" }, live.Writes.ToArray());
        }

        // catches: a per-row undo that restores the wrong row: a stock name that replaced an
        // earlier Parsek name goes back to that Parsek name (not to none), and a stock choice
        // whose rows a later choice replaced entirely is still kept.
        [Fact]
        public void Revert_RowUndo_RestoresTheRowItReplaced_AndKeepsAFullyReplacedStockChoice()
        {
            Recording a = Rec("a", "A", 0, 10, pid: 1, guid: G1, type: "Ship");
            RecordingTree t = Tree("T", a);
            UseUniverse(t);
            Assert.True(VesselNameStore.RecordParsekRename(a, "Named", new[] { t }, out _));
            VesselNameStore.NoteFlightReady(new object());
            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "Named", "Stocked",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out _, VesselType.Ship, VesselType.Ship));
            Assert.True(VesselNameStore.RecordParsekRename(a, "Stocked", new[] { t }, out _, VesselType.Lander));

            VesselNameStore.UndoEpoch(VesselNameStore.FlightEpoch, Resolve(t), "revert");

            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.True(d.NameChosen);
            Assert.Equal("Named", d.Name);
            Assert.Equal(VesselType.Lander, d.TypeRow.Type);
            Assert.Equal("Named", a.VesselName);

            // Stock name, then a Parsek rename that sets the name again: nothing of the stock
            // choice is carried on, so it is kept as replaced later.
            VesselNameStore.NoteFlightReady(new object());
            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "Named", "S2",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out _, VesselType.Lander, VesselType.Lander));
            Assert.True(VesselNameStore.RecordParsekRename(a, "P2", new[] { t }, out _));
            VesselNameStore.UndoResult r = VesselNameStore.UndoEpoch(VesselNameStore.FlightEpoch, Resolve(t), "revert");
            Assert.Equal(1, r.KeptReplacedLater);
            Assert.Equal(0, r.RowsUndone);
            Assert.Equal("P2", VesselNameStore.FindByGuid(G1).Name);
            Assert.Equal(VesselType.Lander, VesselNameStore.FindByGuid(G1).TypeRow.Type);
        }

        // catches: a stock name made in the reverted flight surviving on a ship that split off
        // the renamed one. The stock decision stays current for the guid it kept, so the undo
        // removed it and skipped the carried-on row walk; the split-off ship's Parsek type
        // choice had copied the stock name row and kept it (todo VN-REVERT-UNDO-ROW-ON-SPLIT-OFF-GUID).
        [Fact]
        public void Revert_StockNameThenSplitThenParsekTypeOnTheSplitOff_UndoesTheNameOnBoth()
        {
            Recording h = Rec("h", "A", 0, 10, pid: 1, guid: G1, type: "Ship", chain: "c", chainIndex: 0);
            Recording k = Rec("k", "A", 10, 20, pid: 2, guid: G2, type: "Ship", chain: "c", chainIndex: 1);
            RecordingTree t = Tree("T", h, k);
            UseUniverse(t);
            VesselNameStore.NoteFlightReady(new object());
            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "A", "B",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out _, VesselType.Ship, VesselType.Ship));
            VesselNameDecision stock = Assert.Single(VesselNameStore.Decisions);
            Assert.Equal(2, stock.Guids.Count);
            Assert.Equal("B", k.VesselName);

            // The two are apart now; the player picks a type for the split-off one.
            k.ChainId = null;
            k.ChainIndex = -1;
            Assert.True(VesselNameStore.RecordParsekRename(k, "B", new[] { t }, out _, VesselType.Probe));
            Assert.Equal(2, VesselNameStore.Decisions.Count);
            Assert.Same(stock, VesselNameStore.FindByGuid(G1));
            VesselNameDecision typed = VesselNameStore.FindByGuid(G2);
            Assert.Equal(stock.Seq, typed.NameRowSeq);

            VesselNameStore.UndoResult r = VesselNameStore.UndoEpoch(VesselNameStore.FlightEpoch, Resolve(t), "revert");

            Assert.Equal(1, r.Undone);
            Assert.Equal(1, r.KeptParsekRename);
            Assert.Equal(1, r.RowsUndone);
            // The stock decision is gone; the split-off ship keeps only the Parsek type.
            Assert.Null(VesselNameStore.FindByGuid(G1));
            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Same(d, VesselNameStore.FindByGuid(G2));
            Assert.False(d.NameChosen);
            Assert.Empty(d.CoveredLegIds);
            Assert.Equal(VesselType.Probe, d.TypeRow.Type);
            Assert.Equal(VesselNameSource.ParsekRename, d.Source);
            Assert.Equal("A", h.VesselName);
            Assert.Equal("A", k.VesselName);
            Assert.Null(VesselNameStore.DecisionNameForVessel(G2, 0u));
            Assert.Contains(logLines, l => l.Contains("Revert undo: stock decision seq=") && l.Contains("name 'B' -> none")
                && l.Contains("its own rows kept"));
        }

        // catches: the mirror - a stock TYPE made in the reverted flight surviving on a ship
        // that split off and was then renamed by Parsek (the name-only rename copied the row).
        [Fact]
        public void Revert_StockTypeThenSplitThenParsekNameOnTheSplitOff_UndoesTheTypeOnBoth()
        {
            Recording h = Rec("h", "Alpha", 0, 10, pid: 1, guid: G1, type: "Ship", chain: "c", chainIndex: 0);
            Recording k = Rec("k", "Alpha", 10, 20, pid: 2, guid: G2, type: "Ship", chain: "c", chainIndex: 1);
            RecordingTree t = Tree("T", h, k);
            UseUniverse(t);
            VesselNameStore.NoteFlightReady(new object());
            Assert.True(VesselNameLiveSync.RecordStockRename(Resolve(t), G1, 1, false, "Alpha", "Alpha",
                VesselNameSource.StockDialog, null, null, 1000.0, out _, out _, VesselType.Ship, VesselType.Probe));
            k.ChainId = null;
            k.ChainIndex = -1;
            Assert.True(VesselNameStore.RecordParsekRename(k, "Beta", new[] { t }, out _));
            Assert.Equal(VesselType.Probe, VesselNameStore.FindByGuid(G2).TypeRow.Type);

            VesselNameStore.UndoResult r = VesselNameStore.UndoEpoch(VesselNameStore.FlightEpoch, Resolve(t), "revert");

            Assert.Equal(1, r.Undone);
            Assert.Equal(1, r.RowsUndone);
            Assert.Null(VesselNameStore.FindByGuid(G1));
            VesselNameDecision d = Assert.Single(VesselNameStore.Decisions);
            Assert.Same(d, VesselNameStore.FindByGuid(G2));
            Assert.True(d.NameChosen);
            Assert.Equal("Beta", d.Name);
            Assert.Null(d.TypeRow);
            Assert.Equal("Beta", k.VesselName);
            Assert.Equal("Alpha", h.VesselName);
            Assert.False(VesselNameStore.TryGetDisplayType("k", out _));
            Assert.False(VesselNameStore.TryGetDisplayType("h", out _));
        }

        // ---------------------------------------------------------------- Harmony targets

        // catches: a stock signature or parameter-name drift (Harmony binds Prefix / Postfix
        // arguments by NAME: a rename would throw at patch time or bind nothing).
        [Fact]
        public void HarmonyTargets_ResolveToTheDecompiledSignatures()
        {
            var accept = (MethodInfo)VesselRenameAcceptCapturePatch.ResolveTargetMethodForTesting();
            Assert.NotNull(accept);
            Assert.Equal(new[] { "newVesselName", "newVesselType" }, accept.GetParameters().Select(p => p.Name).ToArray());

            var spawn = (MethodInfo)VesselRenameDialogGhostSeedPatch.ResolveTargetMethodForTesting();
            Assert.NotNull(spawn);
            Assert.True(spawn.IsStatic);
            Assert.Equal(typeof(VesselRenameDialog), spawn.ReturnType);
            Assert.Equal("v", spawn.GetParameters()[0].Name);

            var start = (MethodInfo)VesselRenameDialogGhostSeedPatch.ResolveStartMethodForTesting();
            Assert.NotNull(start);
            Assert.False(start.IsStatic);
            Assert.Empty(start.GetParameters());

            var expected = new Dictionary<string, Type>
            {
                { "vesselName", typeof(string) }, { "vesselType", typeof(VesselType) }, { "allowTypeChange", typeof(bool) },
            };
            foreach (string f in VesselRenameDialogGhostSeedPatch.SeedFieldNames)
            {
                FieldInfo fi = typeof(VesselRenameDialog).GetField(f, BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(fi);
                Assert.Equal(expected[f], fi.FieldType);
            }
            foreach (string f in VesselRenameDialogGhostSeedPatch.HiddenToggleFieldNames)
            {
                FieldInfo fi = typeof(VesselRenameDialog).GetField(f, BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(fi);
                Assert.Equal(typeof(TypeButton), fi.FieldType);
            }
        }

        // catches: the accept Prefix skipping stock's body for a non-ghost, or skipping it
        // without recording and unlocking.
        [Fact]
        public void Wiring_AcceptPrefix_SkipsTheBodyOnlyOnTheGhostRoute()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Patches", "VesselRenameCapturePatch.cs");
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
            int start = src.IndexOf("static bool Prefix(Vessel __instance, string newVesselName", StringComparison.Ordinal);
            Assert.True(start > 0);
            int end = src.IndexOf("static void Postfix(Vessel __instance, AcceptState __state)", start, StringComparison.Ordinal);
            string prefix = src.Substring(start, end - start);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(prefix, "return false;").Cast<object>());
            int route = prefix.IndexOf("VesselNameGhostRename.ShouldRouteAccept(", StringComparison.Ordinal);
            int handler = prefix.IndexOf("VesselNameGhostRename.OnGhostRenameAccepted(", StringComparison.Ordinal);
            int skip = prefix.IndexOf("return false;", StringComparison.Ordinal);
            Assert.True(route > 0 && handler > route && skip > handler);
            // The handler gets the in-place ghost refresh, which it runs before the unlock.
            Assert.Contains("GhostMapPresence.RefreshGhostProtoNamesAndTypes(", prefix);
            string postfix = src.Substring(end, 400);
            Assert.Contains("GhostRouted) return;", postfix);
        }
    }
}
