using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner requests 2026-12-11 (docs/parsek-timeline-design.md 4.1 / 4.2): the Spawn row of
    /// a vessel the player cannot control directly (deployed ground science, a placed or
    /// dropped part: no command part, no kerbal aboard) shows in Details only, and a tech
    /// unlock row reads and looks the same whether it comes from the ledger or from a legacy
    /// TechResearched event with no ledger twin.
    /// </summary>
    [Collection("Sequential")]
    public class TimelineUncontrollableAndTechRowsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TimelineUncontrollableAndTechRowsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekTimeFormat.ResetForTesting();
        }

        // ---------------- snapshot helpers ----------------

        private static ConfigNode Vessel(string type, params ConfigNode[] parts)
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("name", "v");
            if (type != null) v.AddValue("type", type);
            foreach (ConfigNode p in parts) v.AddNode(p);
            return v;
        }

        private static ConfigNode Part(string name, string crew = null, params string[] modules)
        {
            var p = new ConfigNode("PART");
            p.AddValue("name", name);
            if (crew != null) p.AddValue("crew", crew);
            foreach (string m in modules)
            {
                ConfigNode mod = p.AddNode("MODULE");
                mod.AddValue("name", m);
            }
            return p;
        }

        private static ConfigNode ControlStation() => Vessel("DeployedScienceController",
            Part("DeployedCentralStation", null, "ModuleGroundExpControl", "ModuleGroundPart", "ModuleCargoPart"));

        private static ConfigNode SolarPanel() => Vessel("DeployedSciencePart",
            Part("DeployedSolarPanel", null, "ModuleGroundSciencePart", "ModuleGroundPart", "ModuleCargoPart"));

        private static Recording Rec(string name, ConfigNode snapshot, TerminalState? terminal = TerminalState.Landed,
            string evaCrew = null)
        {
            return new Recording
            {
                ExplicitStartUT = 100,
                ExplicitEndUT = 200,
                VesselName = name,
                TerminalStateValue = terminal,
                RecordingId = Guid.NewGuid().ToString("N"),
                EvaCrewName = evaCrew,
                VesselSnapshot = snapshot,
            };
        }

        private static bool InOverview(TimelineEntry e) =>
            TimelineWindowUI.IsEntryVisibleInView(TimelineWindowUI.TimelineTierFilterMode.Overview,
                e, false, true, true, true, null, null);

        private static bool InDetails(TimelineEntry e) =>
            TimelineWindowUI.IsEntryVisibleInView(TimelineWindowUI.TimelineTierFilterMode.Details,
                e, false, true, true, true, null, null);

        // ---------------- the controllability predicate ----------------

        [Fact]
        public void DeployedGroundScience_IsUncontrollable()
        {
            string why;
            Assert.True(VesselSnapshotOps.IsUncontrollableSnapshot(ControlStation(), out why));
            Assert.Equal("no-command-part type=DeployedScienceController", why);
            Assert.True(VesselSnapshotOps.IsUncontrollableSnapshot(SolarPanel(), out why));
            Assert.Equal("no-command-part type=DeployedSciencePart", why);
            Assert.True(VesselSnapshotOps.IsUncontrollableSnapshot(
                Vessel("DroppedPart", Part("fuelTankSmallFlat")), out why));
            Assert.True(VesselSnapshotOps.IsUncontrollableSnapshot(
                Vessel(null, Part("fuelTankSmallFlat")), out why));
            Assert.Equal("no-command-part type=(none)", why);
        }

        [Fact]
        public void CommandPartEvaOrKerbalAboard_IsControllable()
        {
            string why;
            Assert.False(VesselSnapshotOps.IsUncontrollableSnapshot(
                Vessel("Probe", Part("probeCoreOcto.v2", null, "ModuleCommand", "ModuleSAS")), out why));
            Assert.Equal("command-part", why);
            Assert.False(VesselSnapshotOps.IsUncontrollableSnapshot(
                Vessel("Ship", Part("mk1pod.v2", "Jebediah Kerman", "ModuleCommand")), out why));
            Assert.Equal("command-part", why);
            // A dropped probe core: the type says dropped, the command part decides.
            Assert.False(VesselSnapshotOps.IsUncontrollableSnapshot(
                Vessel("DroppedPart", Part("probeCoreSphere.v2", null, "ModuleCommand")), out why));
            Assert.False(VesselSnapshotOps.IsUncontrollableSnapshot(
                Vessel("EVA", Part("kerbalEVA", "Bill Kerman")), out why));
            Assert.Equal("eva", why);
            Assert.False(VesselSnapshotOps.IsUncontrollableSnapshot(
                Vessel("Rover", Part("seatExternalCmd", "Bob Kerman", "KerbalSeat"), Part("roverBody.v2")), out why));
            Assert.Equal("crewed", why);
        }

        [Fact]
        public void NoSnapshotOrNoParts_IsNotProvenUncontrollable()
        {
            string why;
            Assert.False(VesselSnapshotOps.IsUncontrollableSnapshot(null, out why));
            Assert.Equal("no-snapshot", why);
            Assert.False(VesselSnapshotOps.IsUncontrollableSnapshot(Vessel("Ship"), out why));
            Assert.Equal("no-parts", why);
        }

        [Fact]
        public void GetVesselSpawnTier_UncontrollableIsDetailsOnly_EvaKeepsItsRule()
        {
            Assert.Equal(SignificanceTier.T2,
                TimelineEntryDisplay.GetVesselSpawnTier(false, TerminalState.Landed, uncontrollable: true));
            Assert.Equal(SignificanceTier.T1,
                TimelineEntryDisplay.GetVesselSpawnTier(false, TerminalState.Landed, uncontrollable: false));
            // An EVA kerbal left standing is never demoted by the snapshot rule.
            Assert.Equal(SignificanceTier.T1,
                TimelineEntryDisplay.GetVesselSpawnTier(true, TerminalState.Landed, uncontrollable: true));
        }

        // ---------------- Spawn rows on the built timeline ----------------

        [Fact]
        public void GroundScienceSpawnRows_AreDetailsOnly_ShipSpawnStaysInOverview()
        {
            var lander = Rec("Mun Lander", Vessel("Lander", Part("mk1pod.v2", "Jebediah Kerman", "ModuleCommand")));
            var station = Rec("Probodobodyne Experiment Control Station", ControlStation());
            var panel = Rec("OX-Stat-PD Photovoltaic Panel", SolarPanel());

            List<TimelineEntry> entries = TimelineBuilder.Build(
                new List<Recording> { lander, station, panel },
                new List<GameAction>(), new List<Milestone>(), null);

            TimelineEntry landerSpawn = entries.Single(e => e.DisplayText.StartsWith("Spawn: Mun Lander"));
            TimelineEntry stationSpawn = entries.Single(e => e.DisplayText.StartsWith("Spawn: Probodobodyne"));
            TimelineEntry panelSpawn = entries.Single(e => e.DisplayText.StartsWith("Spawn: OX-Stat-PD"));

            Assert.Equal(SignificanceTier.T1, landerSpawn.Tier);
            Assert.True(InOverview(landerSpawn));
            Assert.Equal(SignificanceTier.T2, stationSpawn.Tier);
            Assert.False(InOverview(stationSpawn));
            Assert.True(InDetails(stationSpawn));
            Assert.Equal(SignificanceTier.T2, panelSpawn.Tier);
            Assert.False(InOverview(panelSpawn));
            Assert.True(InDetails(panelSpawn));

            Assert.Contains(logLines, l => l.Contains("[Timeline]") && l.Contains("+Spawn")
                && l.Contains("Probodobodyne") && l.Contains("uncontrollable=True")
                && l.Contains("control=no-command-part type=DeployedScienceController"));
            Assert.Contains(logLines, l => l.Contains("[Timeline]") && l.Contains("Recording collector:")
                && l.Contains("uncontrollableSpawnDetails=2"));
        }

        [Fact]
        public void SpawnWithoutSnapshot_StaysInOverview()
        {
            var rec = Rec("Old Flight", null);
            List<TimelineEntry> entries = TimelineBuilder.Build(new List<Recording> { rec },
                new List<GameAction>(), new List<Milestone>(), null);
            TimelineEntry spawn = entries.Single(e => e.Type == TimelineEntryType.VesselSpawn);
            Assert.Equal(SignificanceTier.T1, spawn.Tier);
        }

        // ---------------- tech unlock rows ----------------

        [Fact]
        public void TechUnlockText_LedgerAndLegacyReadTheSame()
        {
            var ledger = new GameAction
            {
                UT = 300, Type = GameActionType.ScienceSpending, Effective = true,
                NodeId = "precisionEngineering", Cost = 160f
            };
            var milestone = new Milestone
            {
                Committed = true,
                Events = new List<GameStateEvent>
                {
                    new GameStateEvent
                    {
                        ut = 500, eventType = GameStateEventType.TechResearched,
                        key = "heavyRocketry", detail = "cost=90;parts=liquidEngine3.v2"
                    }
                }
            };

            List<TimelineEntry> entries = TimelineBuilder.Build(new List<Recording>(),
                new List<GameAction> { ledger }, new List<Milestone> { milestone }, _ => true);

            TimelineEntry ledgerRow = entries.Single(e => e.UT == 300);
            TimelineEntry legacyRow = entries.Single(e => e.UT == 500);
            Assert.Equal("Tech: Precision Engineering -160 sci", ledgerRow.DisplayText);
            Assert.Equal("Tech: Heavy Rocketry -90 sci", legacyRow.DisplayText);
            Assert.Equal(TimelineSource.Legacy, legacyRow.Source);

            // Same look and same filters as the ledger row.
            Assert.Equal(ledgerRow.DisplayColor, legacyRow.DisplayColor);
            Assert.Equal(ledgerRow.IsPlayerAction, legacyRow.IsPlayerAction);
            Assert.True(legacyRow.IsPlayerAction);
            Assert.Equal(ledgerRow.Tier, legacyRow.Tier);
            Assert.Equal(TimelineCareerCategory.Tech, legacyRow.CareerCategory);
            Assert.Equal(ledgerRow.CareerCategory, legacyRow.CareerCategory);
            Assert.Equal("heavyRocketry", legacyRow.CareerSubjectId);
            Assert.Equal(TimelineWindowUI.TimelineSourceToggle.Actions,
                TimelineWindowUI.ResolveSourceToggle(legacyRow.Source, legacyRow.IsPlayerAction));
            Assert.Contains(logLines, l => l.Contains("[Timeline]")
                && l.Contains("Legacy tech unlock row(s) with no ledger twin drawn in the ledger form: 1"));
        }

        [Fact]
        public void NotCountedLedgerTechRow_HidesItsLegacyTwin()
        {
            // Owner's career 2026-12-11: heavyRocketry researched at Y4, then again earlier at
            // Y1 after a rewind; the Y4 ledger row is not charged (Effective = false). Its
            // TechResearched event must not come back as a second, charged-looking row.
            var notCounted = new GameAction
            {
                UT = 27738079.290350258, Type = GameActionType.ScienceSpending, Effective = false,
                NodeId = "heavyRocketry", Cost = 90f
            };
            var counted = new GameAction
            {
                UT = 3168727.61039548, Type = GameActionType.ScienceSpending, Effective = true,
                NodeId = "heavyRocketry", Cost = 90f
            };
            var milestone = new Milestone
            {
                Committed = true,
                Events = new List<GameStateEvent>
                {
                    new GameStateEvent
                    {
                        ut = 27738079.290350258, eventType = GameStateEventType.TechResearched,
                        key = "heavyRocketry", detail = "cost=90;parts=Pollux"
                    }
                }
            };

            List<TimelineEntry> entries = TimelineBuilder.Build(new List<Recording>(),
                new List<GameAction> { counted, notCounted }, new List<Milestone> { milestone }, _ => true);

            Assert.DoesNotContain(entries, e => e.Source == TimelineSource.Legacy);
            TimelineEntry late = entries.Single(e => e.UT == 27738079.290350258);
            Assert.Equal(TimelineSource.GameAction, late.Source);
            Assert.False(late.IsEffective);
            Assert.Equal(SignificanceTier.T2, late.Tier);
            Assert.False(InOverview(late));
            Assert.Contains(logLines, l => l.Contains("[Timeline]")
                && l.Contains("Filtered 1 duplicate legacy event(s)"));
        }

        [Fact]
        public void LegacyTechText_FreeAndUnknownCost()
        {
            Assert.Equal("Tech: Survivability (free)", TimelineBuilder.BuildLegacyDisplayText(new GameStateEvent
            {
                eventType = GameStateEventType.TechResearched,
                key = "survivability",
                detail = "cost=0;free=1;nodeCost=45;parts="
            }));
            Assert.Equal("Tech: Basic Rocketry", TimelineBuilder.BuildLegacyDisplayText(new GameStateEvent
            {
                eventType = GameStateEventType.TechResearched,
                key = "basicRocketry"
            }));
            // Other legacy rows keep their "Category: description" text.
            Assert.Equal("Part: \"liquidEngine2\" (1200 funds)", TimelineBuilder.BuildLegacyDisplayText(new GameStateEvent
            {
                eventType = GameStateEventType.PartPurchased,
                key = "liquidEngine2",
                detail = "cost=1200"
            }));
        }

        [Fact]
        public void LedgerTechRow_ZeroCostReadsFree()
        {
            Assert.Equal("Tech: Start (free)", TimelineEntryDisplay.GetTechUnlockText("start", 0f));
            Assert.Equal("Tech: Adv Rocketry -45 sci", TimelineEntryDisplay.GetTechUnlockText("advRocketry", 45f));
            Assert.Equal("Tech: Unknown", TimelineEntryDisplay.GetTechUnlockText(null, null));
        }
    }
}