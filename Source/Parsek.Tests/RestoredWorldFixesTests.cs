using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The restored-world follow-ups (todo REWIND-RESTORED-WORLD-PHASE-3 validation fixes): the
    /// restored-world carry (a later-hired kerbal and a station's real progress kept past the
    /// load's own scene, owner ruling 2026-12-11), the occupancy audit carried across a scene
    /// change and its Assigned-with-no-seat check, the stock-registered cluster replaced, the two
    /// guarded halves of the unrecorded pass, the capture dropped on a failed load, the stale-world
    /// apply core and a second rewind over the first one's world.
    /// </summary>
    [Collection("Sequential")]
    public class RestoredWorldFixesTests : IDisposable
    {
        private const string GuidA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string GuidB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private static readonly Guid StationA = new Guid("a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1");
        private static readonly Guid StationB = new Guid("b2b2b2b2b2b2b2b2b2b2b2b2b2b2b2b2");

        private static ClusterStationKey Station(uint pid, Guid vessel) => new ClusterStationKey(pid, vessel);
        private static ClusterStationKey Station(uint pid) => new ClusterStationKey(pid, Guid.Empty);
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public RestoredWorldFixesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            PreRewindWorldCapture.ResetForTesting();
            RestoredWorldCarry.ResetForTesting();
            GroundScienceClusterRestore.ResetForTesting();
            KerbalOccupancyAudit.ResetForLoad();
        }

        public void Dispose()
        {
            PreRewindWorldCapture.ResetForTesting();
            RestoredWorldCarry.ResetForTesting();
            GroundScienceClusterRestore.ResetForTesting();
            KerbalOccupancyAudit.ResetForLoad();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ fixtures

        private static ConfigNode Kerbal(string name, string trait = "Pilot")
        {
            var k = new ConfigNode("KERBAL");
            k.AddValue("name", name);
            k.AddValue("trait", trait);
            return k;
        }

        /// <summary>A SCIENCECLUSTER of one controller and one experiment part.</summary>
        private static ConfigNode Cluster(uint controller, uint experimentPart, double generated)
        {
            var c = new ConfigNode(GroundScienceClusterCopy.ClusterNodeName);
            c.AddValue(GroundScienceClusterCopy.ControlModulePartIdKey, controller.ToString(ic));
            ConfigNode parts = c.AddNode(GroundScienceClusterCopy.PartsNodeName);
            ConfigNode part = parts.AddNode(GroundScienceClusterCopy.PartNodeName);
            part.AddValue(GroundScienceClusterCopy.PartIdKey, experimentPart.ToString(ic));
            ConfigNode exp = part.AddNode(GroundScienceClusterCopy.ExperimentNodeName);
            exp.AddValue(GroundScienceClusterCopy.TotalScienceGeneratedKey, generated.ToString("R", ic));
            return c;
        }

        private static double GeneratedOf(ConfigNode cluster) => GroundScienceClusterCopy.SumScienceGenerated(cluster);

        // ================================================================== fix 1 / fix 2: the carry

        [Fact]
        public void SelectKerbals_KeepsOnlyHiresMissingFromTheRoster_CaptureWins()
        {
            var captured = new Dictionary<string, ConfigNode>
            {
                ["Later Kerman"] = Kerbal("Later Kerman", "Engineer"),
                ["Jeb Kerman"] = Kerbal("Jeb Kerman"),
            };
            var carried = new Dictionary<string, ConfigNode>
            {
                ["Later Kerman"] = Kerbal("Later Kerman", "Pilot"),
                ["Old Kerman"] = Kerbal("Old Kerman"),
                ["Gone Kerman"] = Kerbal("Gone Kerman"),
            };
            // Jeb is on the restored roster; Gone is named by no hire row any more.
            var hires = new[] { "Later Kerman", "Old Kerman", "Jeb Kerman" };

            Dictionary<string, ConfigNode> kept = RestoredWorldCarry.SelectKerbals(
                captured, carried, hires, name => name == "Jeb Kerman", out RestoredWorldCarry.SelectCounts counts);

            Assert.Equal(new[] { "Later Kerman", "Old Kerman" }, kept.Keys.OrderBy(k => k).ToArray());
            Assert.Equal("Engineer", kept["Later Kerman"].GetValue("trait"));
            Assert.Equal(1, counts.FromCapture);
            Assert.Equal(1, counts.Carried);
            Assert.Equal(1, counts.Dropped);
        }

        [Fact]
        public void SelectClusters_KeepsOnlyCommittedStations_CaptureWins()
        {
            var captured = new Dictionary<ClusterStationKey, ConfigNode> { [Station(100, StationA)] = Cluster(100, 101, 40) };
            var carried = new Dictionary<ClusterStationKey, ConfigNode>
            {
                [Station(100, StationA)] = Cluster(100, 101, 25),
                [Station(200, StationB)] = Cluster(200, 201, 12),
                [Station(300)] = Cluster(300, 301, 7),
            };

            Dictionary<ClusterStationKey, ConfigNode> kept = RestoredWorldCarry.SelectClusters(
                captured, carried, new[] { Station(100, StationA), Station(200, StationB), Station(0) },
                out RestoredWorldCarry.SelectCounts counts);

            Assert.Equal(new uint[] { 100, 200 }, kept.Keys.Select(k => k.ControllerPid).OrderBy(k => k).ToArray());
            Assert.Equal(40.0, GeneratedOf(kept[Station(100, StationA)]));
            Assert.Equal(12.0, GeneratedOf(kept[Station(200, StationB)]));
            Assert.Equal(1, counts.FromCapture);
            Assert.Equal(1, counts.Carried);
            Assert.Equal(1, counts.Dropped);
        }

        /// <summary>
        /// A controller persistentId is baked into the craft: a second station of the same craft
        /// carries the same controller pid. Each station keeps its own counters, and a lookup
        /// that names one never gets the other's.
        /// </summary>
        [Fact]
        public void SelectClusters_SameCraftSecondStation_EachKeepsItsOwnCounters()
        {
            var captured = new Dictionary<ClusterStationKey, ConfigNode>
            {
                [Station(100, StationA)] = Cluster(100, 101, 40),
                [Station(100, StationB)] = Cluster(100, 101, 7),
            };

            RestoredWorldCarry.Update(new Dictionary<string, ConfigNode>(), captured, new string[0], name => false,
                new[] { Station(100, StationA), Station(100, StationB) }, "plain-rewind");
            PreRewindWorldCapture.ResetForTesting();

            Assert.Equal(2, RestoredWorldCarry.ClusterCount);
            Assert.True(RestoredWorldCarry.TryGetCluster(100, StationA, out ConfigNode a));
            Assert.Equal(40.0, GeneratedOf(a));
            Assert.True(RestoredWorldCarry.TryGetCluster(100, StationB, out ConfigNode b));
            Assert.Equal(7.0, GeneratedOf(b));
            // An unknown vessel over a shared pid is ambiguous: no carried copy, never a guess.
            Assert.False(RestoredWorldCarry.TryGetCluster(100, Guid.Empty, out _));

            // The restore asks for the station it spawns.
            string source = GroundScienceClusterRestore.ResolveStoredCluster(100, StationB,
                PreRewindWorldCapture.TryGetCluster, RestoredWorldCarry.TryGetCluster,
                new Dictionary<ClusterStationKey, ConfigNode> { [Station(100, StationB)] = Cluster(100, 101, 1) }, out ConfigNode stored);
            Assert.Equal("carried", source);
            Assert.Equal(7.0, GeneratedOf(stored));
        }

        /// <summary>
        /// A Re-Fly that deploys the station again gives the controller the same baked pid on a
        /// new vessel. Once the new attempt is the committed one, the superseded attempt's
        /// carried counters are dropped and never reach the redeployed station.
        /// </summary>
        [Fact]
        public void SelectClusters_ReFlyRedeploy_SupersededAttemptsProgressIsNotCarried()
        {
            var carried = new Dictionary<ClusterStationKey, ConfigNode> { [Station(100, StationA)] = Cluster(100, 101, 40) };

            Dictionary<ClusterStationKey, ConfigNode> kept = RestoredWorldCarry.SelectClusters(
                new Dictionary<ClusterStationKey, ConfigNode>(), carried, new[] { Station(100, StationB) },
                out RestoredWorldCarry.SelectCounts counts);
            Assert.Empty(kept);
            Assert.Equal(1, counts.Dropped);

            // Before the merge the old attempt is still committed and its entry stays, but the
            // redeployed station (new vessel) does not read it: it falls back to its own copy.
            RestoredWorldCarry.Replace(null, carried, "test");
            string source = GroundScienceClusterRestore.ResolveStoredCluster(100, StationB,
                PreRewindWorldCapture.TryGetCluster, RestoredWorldCarry.TryGetCluster,
                new Dictionary<ClusterStationKey, ConfigNode> { [Station(100, StationB)] = Cluster(100, 101, 3) }, out ConfigNode stored);
            Assert.Equal("recording", source);
            Assert.Equal(3.0, GeneratedOf(stored));
        }

        /// <summary>
        /// The capture keys each live cluster by station: two Parsek-spawned stations of one craft
        /// share the recorded controller pid, and the live vessel of each controller, carried
        /// through the spawn lineage to its recorded guid, keeps them apart.
        /// </summary>
        [Fact]
        public void Capture_KeysEachLiveStationByItsRecordedVessel()
        {
            Guid liveA = new Guid("c3c3c3c3c3c3c3c3c3c3c3c3c3c3c3c3");
            Guid liveB = new Guid("d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4");
            var lineage = new GroundScienceSpawnLineage();
            lineage.LivePartToRecorded[510] = 100;
            lineage.LivePartToRecorded[610] = 100;
            lineage.LiveGuidToRecorded[liveA] = StationA;
            lineage.LiveGuidToRecorded[liveB] = StationB;

            PreRewindWorldCapture.Install(
                new Dictionary<uint, ConfigNode> { [510] = Cluster(510, 511, 40), [610] = Cluster(610, 611, 7) },
                null, "Rewind", lineage, new Dictionary<uint, Guid> { [510] = liveA, [610] = liveB });
            PreRewindWorldCapture.OnScenarioLoad(true, "rewind load");

            Assert.Equal(new[] { Station(100, StationA), Station(100, StationB) },
                PreRewindWorldCapture.HeldClusters().Keys.OrderBy(k => k.VesselGuid.ToString("N")).ToArray());
            Assert.True(PreRewindWorldCapture.TryGetCluster(100, StationA, out ConfigNode a));
            Assert.Equal(40.0, GeneratedOf(a));
            Assert.True(PreRewindWorldCapture.TryGetCluster(100, StationB, out ConfigNode b));
            Assert.Equal(7.0, GeneratedOf(b));
            Assert.False(PreRewindWorldCapture.TryGetCluster(100, Guid.Empty, out _));
            Assert.Contains(logLines, l => l.Contains("Pre-rewind world captured (Rewind): clusters=2 ")
                && l.Contains("clustersWithVessel=2"));
        }

        [Fact]
        public void ClusterStationKey_UnknownGuidMatchesOnlyAnUnambiguousPid()
        {
            var map = new Dictionary<ClusterStationKey, int> { [Station(100, StationA)] = 1, [Station(200)] = 2 };
            Assert.True(ClusterStationKey.TryFind(map, Station(100), out int v1));
            Assert.Equal(1, v1);
            Assert.True(ClusterStationKey.TryFind(map, Station(200, StationB), out int v2));
            Assert.Equal(2, v2);
            Assert.False(ClusterStationKey.TryFind(map, Station(100, StationB), out int _));
            map[Station(100, StationB)] = 3;
            Assert.False(ClusterStationKey.TryFind(map, Station(100), out int _));
            Assert.True(ClusterStationKey.TryFind(map, Station(100, StationB), out int v3));
            Assert.Equal(3, v3);
            Assert.False(ClusterStationKey.TryFind(map, Station(0), out int _));
        }

        [Fact]
        public void Update_LogsTheCounts_AndSaveLoadRoundTrips()
        {
            RestoredWorldCarry.Update(
                new Dictionary<string, ConfigNode> { ["Later Kerman"] = Kerbal("Later Kerman") },
                new Dictionary<ClusterStationKey, ConfigNode>
                {
                    [Station(100, StationA)] = Cluster(100, 101, 40),
                    [Station(300)] = Cluster(300, 301, 5),
                },
                new[] { "Later Kerman" }, name => false, new[] { Station(100, StationA), Station(300) }, "plain-rewind");

            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]")
                && l.Contains("Restored-world carry (plain-rewind): kerbals=1 (capture=1 carried=0 dropped=0) "
                    + "clusters=2 (capture=2 carried=0 dropped=0)"));

            var parsek = new ConfigNode("SCENARIO");
            Assert.Equal(3, RestoredWorldCarry.SaveInto(parsek));
            ConfigNode saved = parsek.GetNode(RestoredWorldCarry.NodeName);
            Assert.NotNull(saved);
            ConfigNode[] entries = saved.GetNodes(RestoredWorldCarry.ClusterEntryNodeName);
            Assert.Equal(StationA.ToString("N"), entries[0].GetValue(RestoredWorldCarry.VesselKey));
            Assert.Null(entries[1].GetValue(RestoredWorldCarry.VesselKey));

            RestoredWorldCarry.ResetForTesting();
            RestoredWorldCarry.LoadFrom(parsek, out Dictionary<string, ConfigNode> kerbals,
                out Dictionary<ClusterStationKey, ConfigNode> clusters, out int skipped);
            RestoredWorldCarry.Replace(kerbals, clusters, "load Cold");

            Assert.Equal(0, skipped);
            Assert.True(RestoredWorldCarry.TryGetKerbal("Later Kerman", out ConfigNode k));
            Assert.Equal("Later Kerman", k.GetValue("name"));
            Assert.True(RestoredWorldCarry.TryGetCluster(100, StationA, out ConfigNode c));
            Assert.Equal(40.0, GeneratedOf(c));
            Assert.False(RestoredWorldCarry.TryGetCluster(100, StationB, out _));
            Assert.True(RestoredWorldCarry.TryGetCluster(300, StationB, out ConfigNode unknown));
            Assert.Equal(5.0, GeneratedOf(unknown));
        }

        [Fact]
        public void SaveInto_EmptyCarry_WritesNoNode_AndLoadSkipsMalformedEntries()
        {
            var parsek = new ConfigNode("SCENARIO");
            Assert.Equal(0, RestoredWorldCarry.SaveInto(parsek));
            Assert.Null(parsek.GetNode(RestoredWorldCarry.NodeName));

            ConfigNode root = parsek.AddNode(RestoredWorldCarry.NodeName);
            root.AddNode(RestoredWorldCarry.CrewNodeName).AddValue(RestoredWorldCarry.NameKey, "No Node Kerman");
            ConfigNode badCluster = root.AddNode(RestoredWorldCarry.ClusterEntryNodeName);
            badCluster.AddValue(RestoredWorldCarry.ControllerKey, "0");
            badCluster.AddNode(Cluster(0, 1, 1));

            RestoredWorldCarry.LoadFrom(parsek, out Dictionary<string, ConfigNode> kerbals,
                out Dictionary<ClusterStationKey, ConfigNode> clusters, out int skipped);
            Assert.Empty(kerbals);
            Assert.Empty(clusters);
            Assert.Equal(2, skipped);
        }

        /// <summary>
        /// The defect: the capture lives for its restored-world load only. A hire reached and a
        /// station spawned in a LATER scene of that world found nothing; the carry answers them.
        /// </summary>
        [Fact]
        public void Carry_SurvivesTheSceneChange_HireAndStationReadIt()
        {
            PreRewindWorldCapture.Install(
                new Dictionary<uint, ConfigNode> { [100] = Cluster(100, 101, 40) },
                new Dictionary<string, ConfigNode> { ["Later Kerman"] = Kerbal("Later Kerman") },
                "Rewind", null, new Dictionary<uint, Guid> { [100] = StationA });
            PreRewindWorldCapture.OnScenarioLoad(true, "rewind load");
            RestoredWorldCarry.Update(PreRewindWorldCapture.HeldKerbals(), PreRewindWorldCapture.HeldClusters(),
                new[] { "Later Kerman" }, name => false, new[] { Station(100, StationA) }, "plain-rewind");

            // The next scene change drops the capture.
            PreRewindWorldCapture.OnScenarioLoad(false, "scene change");
            Assert.False(PreRewindWorldCapture.TryGetKerbal("Later Kerman", out _));
            Assert.False(PreRewindWorldCapture.TryGetCluster(100, Guid.Empty, out _));

            string kerbalSource = KerbalsModule.ResolvePreRewindKerbalSource(
                (string n, out ConfigNode c) => PreRewindWorldCapture.TryGetKerbal(n, out c),
                (string n, out ConfigNode c) => RestoredWorldCarry.TryGetKerbal(n, out c),
                "Later Kerman", out ConfigNode kerbal);
            Assert.Equal("carried", kerbalSource);
            Assert.Equal("Later Kerman", kerbal.GetValue("name"));

            // Owner ruling 2026-12-11: the real progress (40) wins over the commit-time copy (10).
            var recordingCopies = new Dictionary<ClusterStationKey, ConfigNode> { [Station(100, StationA)] = Cluster(100, 101, 10) };
            string clusterSource = GroundScienceClusterRestore.ResolveStoredCluster(100, StationA,
                PreRewindWorldCapture.TryGetCluster, RestoredWorldCarry.TryGetCluster, recordingCopies,
                out ConfigNode stored);
            Assert.Equal("carried", clusterSource);
            Assert.Equal(40.0, GeneratedOf(stored));
        }

        [Fact]
        public void ResolvePreRewindKerbalSource_CaptureThenCarryThenNone()
        {
            KerbalsModule.TryGetKerbalNode has = (string n, out ConfigNode c) => { c = Kerbal(n); return true; };
            KerbalsModule.TryGetKerbalNode none = (string n, out ConfigNode c) => { c = null; return false; };

            Assert.Equal("capture", KerbalsModule.ResolvePreRewindKerbalSource(has, has, "A", out _));
            Assert.Equal("carried", KerbalsModule.ResolvePreRewindKerbalSource(none, has, "A", out _));
            Assert.Null(KerbalsModule.ResolvePreRewindKerbalSource(none, none, "A", out ConfigNode node));
            Assert.Null(node);
        }

        /// <summary>G3: a restored station never earns its post-commit stretch twice.</summary>
        [Fact]
        public void ResolveStoredCluster_RealProgressWins_NeverTheCommitTimeCopy()
        {
            var commit = new Dictionary<ClusterStationKey, ConfigNode> { [Station(100, StationA)] = Cluster(100, 101, 10) };
            Guid askedFor = Guid.Empty;
            GroundScienceClusterRestore.TryGetClusterNode live =
                (uint k, Guid g, out ConfigNode c) => { askedFor = g; c = Cluster(k, 101, 40); return true; };
            GroundScienceClusterRestore.TryGetClusterNode carried =
                (uint k, Guid g, out ConfigNode c) => { askedFor = g; c = Cluster(k, 101, 33); return true; };
            GroundScienceClusterRestore.TryGetClusterNode none =
                (uint k, Guid g, out ConfigNode c) => { c = null; return false; };

            Assert.Equal("prewind", GroundScienceClusterRestore.ResolveStoredCluster(100, StationA, live, carried, commit, out ConfigNode a));
            Assert.Equal(40.0, GeneratedOf(a));
            Assert.Equal(StationA, askedFor);
            Assert.Equal("carried", GroundScienceClusterRestore.ResolveStoredCluster(100, StationB, none, carried, commit, out ConfigNode b));
            Assert.Equal(33.0, GeneratedOf(b));
            Assert.Equal(StationB, askedFor);
            // A station the pre-rewind world never held: only the commit-time copy exists.
            Assert.Equal("recording", GroundScienceClusterRestore.ResolveStoredCluster(100, StationA, none, none, commit, out ConfigNode c2));
            Assert.Equal(10.0, GeneratedOf(c2));
            Assert.Null(GroundScienceClusterRestore.ResolveStoredCluster(200, StationA, none, none, commit, out _));
            // Another vessel's commit-time copy of the same baked controller pid is never lent.
            Assert.Null(GroundScienceClusterRestore.ResolveStoredCluster(100, StationB, none, none, commit, out _));
        }

        [Fact]
        public void CollectCommittedHireNames_And_ClusterControllers()
        {
            var actions = new List<GameAction>
            {
                new GameAction { Type = GameActionType.KerbalHire, KerbalName = "Later Kerman" },
                new GameAction { Type = GameActionType.KerbalHire, KerbalName = "Later Kerman" },
                new GameAction { Type = GameActionType.FundsEarning, KerbalName = "Not Hired" },
                new GameAction { Type = GameActionType.KerbalHire, KerbalName = "" },
                null,
            };
            Assert.Equal(new[] { "Later Kerman" }, ParsekScenario.CollectCommittedHireNames(actions).ToArray());

            var snapshotB = new ConfigNode("VESSEL");
            snapshotB.AddValue("pid", StationB.ToString("N"));
            var recs = new List<Recording>
            {
                new Recording { RecordingId = "a", GroundScienceClusterNode = Cluster(100, 101, 1),
                    RecordedVesselGuid = StationA.ToString("N") },
                new Recording { RecordingId = "b" },
                new Recording { RecordingId = "c", GroundScienceClusterNode = Cluster(100, 101, 2),
                    RecordedVesselGuid = StationA.ToString("N") },
                new Recording { RecordingId = "d", GroundScienceClusterNode = Cluster(0, 1, 1) },
                // Same craft, second station: same controller pid, its own vessel (snapshot guid wins).
                new Recording { RecordingId = "e", GroundScienceClusterNode = Cluster(100, 101, 3),
                    RecordedVesselGuid = StationA.ToString("N"), VesselSnapshot = snapshotB },
                new Recording { RecordingId = "f", GroundScienceClusterNode = Cluster(300, 301, 3) },
                null,
            };
            Assert.Equal(new[] { Station(100, StationA), Station(100, StationB), Station(300) },
                ParsekScenario.CollectCommittedClusterControllers(recs).ToArray());
        }

        [Fact]
        public void Policy_RestoredWorldCarry_ColdTakesTheSave_TimeTravelKeepsMemory()
        {
            Assert.Equal(LoadReconcileAction.Save,
                LoadReconcilePolicy.Decide(LoadKind.Cold, LoadStateCategory.RestoredWorldCarry).Action);
            foreach (LoadKind kind in new[] { LoadKind.PlainRewind, LoadKind.ReFlyStart, LoadKind.DiscardReFly,
                         LoadKind.StockRevert, LoadKind.QuickloadFlight, LoadKind.InSessionOther })
                Assert.Equal(LoadReconcileAction.Memory,
                    LoadReconcilePolicy.Decide(kind, LoadStateCategory.RestoredWorldCarry).Action);
            Assert.False(LoadReconcilePolicy.IsConsumedEarly(LoadStateCategory.RestoredWorldCarry));
        }

        [Fact]
        public void Wiring_CarryRunsAfterTheUnrecordedPass_AtEveryRestoredWorldLoad_AndIsSaved()
        {
            AssertInOrder(MethodBodyOf(ReadParsekSource("Controllers", "ParsekScenario.RewindLoad.cs"),
                    "private void HandleRewindOnLoad("),
                "ApplyUnrecordedWorldVessels(",
                "ApplyRestoredWorldCarry(RewindSpawnScope.RestoredWorldContextPlainRewind)",
                "LedgerOrchestrator.RecalculateAndPatch(");
            AssertInOrder(MethodBodyOf(ReadParsekSource("Rewind", "RewindInvoker.StripActivate.cs"),
                    "private static void RunStripActivateMarker("),
                "ParsekScenario.ApplyUnrecordedWorldVessels(",
                "ParsekScenario.ApplyRestoredWorldCarry(RewindSpawnScope.RestoredWorldContextReFlyStart)");
            string scenario = ReadParsekSource("Controllers", "ParsekScenario.cs");
            Assert.Contains("RestoredWorldCarry.SaveInto(node);", scenario);
            Assert.Contains("LoadRestoredWorldCarry(node, LoadKind.Cold);", scenario);
        }

        // ================================================================== fix 3: the occupancy audit

        private static KerbalOccupancyAudit.VesselCrew Crew(string label, params string[] names)
            => new KerbalOccupancyAudit.VesselCrew { VesselLabel = label, CrewNames = names };

        [Fact]
        public void FindAssignedWithoutSeat_ListsAssignedKerbalsNoVesselCarries()
        {
            var vessels = new List<KerbalOccupancyAudit.VesselCrew> { Crew("A", "Jeb Kerman"), Crew("B", "Bill Kerman") };
            List<string> noSeat = KerbalOccupancyAudit.FindAssignedWithoutSeat(
                new[] { "Jeb Kerman", "Lost Kerman", "Lost Kerman", "", "Bill Kerman" }, vessels);
            Assert.Equal(new[] { "Lost Kerman" }, noSeat.ToArray());
            Assert.Empty(KerbalOccupancyAudit.FindAssignedWithoutSeat(null, vessels));
        }

        [Fact]
        public void Report_WarnsAnAssignedKerbalWithNoSeat_AndCountsIt()
        {
            int findings = KerbalOccupancyAudit.Report(
                new List<KerbalOccupancyAudit.VesselCrew> { Crew("'Pod' pid=1", "Jeb Kerman") }, "discard-refly",
                new[] { "Jeb Kerman", "Lost Kerman" });

            Assert.Equal(1, findings);
            Assert.Contains(logLines, l => l.Contains("[WARN][RestoredWorld]")
                && l.Contains("Kerbal Assigned with no seat after a restored-world load (discard-refly): 'Lost Kerman'"));
            Assert.Contains(logLines, l => l.Contains("[INFO][RestoredWorld]")
                && l.Contains("Kerbal occupancy audit (discard-refly): vessels=1 crewSeats=1 onSeveralVessels=0 assignedNoSeat=1"));
        }

        [Theory]
        [InlineData(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Assigned, true)]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Assigned, false)]
        [InlineData(ProtoCrewMember.KerbalType.Tourist, ProtoCrewMember.RosterStatus.Assigned, false)]
        [InlineData(ProtoCrewMember.KerbalType.Applicant, ProtoCrewMember.RosterStatus.Assigned, false)]
        [InlineData(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Available, false)]
        [InlineData(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Dead, false)]
        public void IsAuditedForNoSeat_OnlyAssignedCrew(
            ProtoCrewMember.KerbalType type, ProtoCrewMember.RosterStatus status, bool expected)
        {
            Assert.Equal(expected, KerbalOccupancyAudit.IsAuditedForNoSeat("Some Kerman", type, status));
            Assert.False(KerbalOccupancyAudit.IsAuditedForNoSeat("", type, status));
        }

        [Fact]
        public void Audit_ContractKerbalsAssignedWithNoSeat_AreNoFindings()
        {
            // cs-career-mun4's shape: stock's rescue / tourism contract kerbals sit Unowned or
            // Tourist and Assigned with no vessel; only the crew kerbal with no seat is a finding.
            var roster = new List<(string name, ProtoCrewMember.KerbalType type, ProtoCrewMember.RosterStatus status)>
            {
                ("Barfurt Kerman", ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Assigned),
                ("Stelney Kerman", ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Assigned),
                ("Tourist Kerman", ProtoCrewMember.KerbalType.Tourist, ProtoCrewMember.RosterStatus.Assigned),
                ("Jeb Kerman", ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Assigned),
            };
            Func<List<string>> readAssigned = () => roster
                .Where(k => KerbalOccupancyAudit.IsAuditedForNoSeat(k.name, k.type, k.status))
                .Select(k => k.name).ToList();

            KerbalOccupancyAudit.OnScenarioLoad(RewindSpawnScope.RestoredWorldContextReFlyStart, coldLoad: false);
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f,
                () => new List<KerbalOccupancyAudit.VesselCrew> { Crew("'Pod' pid=1", "Jeb Kerman") }, readAssigned);
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f + KerbalOccupancyAudit.DelaySeconds + 1f,
                () => new List<KerbalOccupancyAudit.VesselCrew> { Crew("'Pod' pid=1", "Jeb Kerman") }, readAssigned);

            Assert.DoesNotContain(logLines, l => l.Contains("Kerbal Assigned with no seat"));
            Assert.Contains(logLines, l => l.Contains("[INFO][RestoredWorld]")
                && l.Contains("Kerbal occupancy audit (" + RewindSpawnScope.RestoredWorldContextReFlyStart
                    + "): vessels=1 crewSeats=1 onSeveralVessels=0 assignedNoSeat=0"));
        }

        [Fact]
        public void Wiring_TheLiveAssignedReader_FiltersThroughIsAuditedForNoSeat()
        {
            string body = StripLineComments(MethodBodyOf(ReadParsekSource("Controllers", "ParsekScenario.cs"),
                "private static List<string> ReadAssignedKerbalNamesForOccupancyAuditCore()"));
            Assert.Contains("KerbalOccupancyAudit.IsAuditedForNoSeat(pcm.name, pcm.type, pcm.rosterStatus)", body);
            Assert.DoesNotContain("RosterStatus.Assigned", body);
        }

        [Theory]
        [InlineData(false, false, false, (int)KerbalOccupancyAudit.PendingAtLoad.None)]
        [InlineData(false, true, true, (int)KerbalOccupancyAudit.PendingAtLoad.None)]
        [InlineData(true, false, false, (int)KerbalOccupancyAudit.PendingAtLoad.Carried)]
        [InlineData(true, false, true, (int)KerbalOccupancyAudit.PendingAtLoad.Skipped)]
        [InlineData(true, true, false, (int)KerbalOccupancyAudit.PendingAtLoad.Replaced)]
        [InlineData(true, true, true, (int)KerbalOccupancyAudit.PendingAtLoad.Replaced)]
        public void DecidePendingAtLoad_Table(bool pending, bool restored, bool cold, int expected)
        {
            Assert.Equal((KerbalOccupancyAudit.PendingAtLoad)expected, KerbalOccupancyAudit.DecidePendingAtLoad(pending, restored, cold));
        }

        [Fact]
        public void Audit_SceneChangeInsideTheDelay_CarriesIt_AndItStillRuns()
        {
            KerbalOccupancyAudit.OnScenarioLoad(RewindSpawnScope.RestoredWorldContextDiscardReFly, coldLoad: false);
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(1f, () => new List<KerbalOccupancyAudit.VesselCrew>());

            Assert.Equal(KerbalOccupancyAudit.PendingAtLoad.Carried,
                KerbalOccupancyAudit.OnScenarioLoad(null, coldLoad: false));
            Assert.True(KerbalOccupancyAudit.IsArmedForTesting);
            Assert.Contains(logLines, l => l.Contains("carried to the next scene") && l.Contains("(carried=1)"));

            // The delay counts again from the next scene's first tick.
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(100f, () => new List<KerbalOccupancyAudit.VesselCrew>());
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(105f, () => new List<KerbalOccupancyAudit.VesselCrew>());
            Assert.True(KerbalOccupancyAudit.IsArmedForTesting);
            KerbalOccupancyAudit.TickAfterRestoredWorldLoad(111f,
                () => new List<KerbalOccupancyAudit.VesselCrew> { Crew("A", "Jeb Kerman"), Crew("B", "Jeb Kerman") },
                () => new List<string> { "Jeb Kerman" });

            Assert.False(KerbalOccupancyAudit.IsArmedForTesting);
            Assert.Contains(logLines, l => l.Contains(
                "Kerbal occupancy audit (discard-refly, after 1 scene change(s)): vessels=2 crewSeats=2 onSeveralVessels=1 assignedNoSeat=0"));
        }

        [Fact]
        public void Audit_ColdLoadInsideTheDelay_SkipsItWithAnInfo()
        {
            KerbalOccupancyAudit.OnScenarioLoad(RewindSpawnScope.RestoredWorldContextPlainRewind, coldLoad: false);
            Assert.Equal(KerbalOccupancyAudit.PendingAtLoad.Skipped,
                KerbalOccupancyAudit.OnScenarioLoad(null, coldLoad: true));
            Assert.False(KerbalOccupancyAudit.IsArmedForTesting);
            Assert.Contains(logLines, l => l.Contains("[INFO][RestoredWorld]")
                && l.Contains("Kerbal occupancy audit (plain-rewind) skipped: a cold load replaced the restored world"));
        }

        [Fact]
        public void ResolveRestoredWorldAuditContext_ArmsOnEveryRestoredWorldLoad_DiscardReFlyIncluded()
        {
            Assert.Equal("plain-rewind", ParsekScenario.ResolveRestoredWorldAuditContext(true, false, false));
            Assert.Equal("refly-start", ParsekScenario.ResolveRestoredWorldAuditContext(false, true, false));
            Assert.Equal("discard-refly", ParsekScenario.ResolveRestoredWorldAuditContext(false, false, true));
            Assert.Null(ParsekScenario.ResolveRestoredWorldAuditContext(false, false, false));
        }

        // ================================================================== fix 4: stock registered first

        [Theory]
        [InlineData(false, false, false, (int)GroundScienceClusterRestore.LiveClusterAction.Register)]
        [InlineData(false, true, true, (int)GroundScienceClusterRestore.LiveClusterAction.Register)]
        [InlineData(true, true, false, (int)GroundScienceClusterRestore.LiveClusterAction.Merge)]
        [InlineData(true, true, true, (int)GroundScienceClusterRestore.LiveClusterAction.Merge)]
        [InlineData(true, false, true, (int)GroundScienceClusterRestore.LiveClusterAction.Replace)]
        [InlineData(true, false, false, (int)GroundScienceClusterRestore.LiveClusterAction.LeaveAlone)]
        public void DecideLiveClusterAction_Table(bool live, bool byParsek, bool spawnedThisLoad,
            int expected)
        {
            Assert.Equal((GroundScienceClusterRestore.LiveClusterAction)expected, GroundScienceClusterRestore.DecideLiveClusterAction(live, byParsek, spawnedThisLoad));
        }

        [Fact]
        public void SumScienceGenerated_SumsEveryExperiment_IgnoresBadValues()
        {
            ConfigNode c = Cluster(100, 101, 12.5);
            ConfigNode part = c.GetNode(GroundScienceClusterCopy.PartsNodeName).AddNode(GroundScienceClusterCopy.PartNodeName);
            part.AddNode(GroundScienceClusterCopy.ExperimentNodeName)
                .AddValue(GroundScienceClusterCopy.TotalScienceGeneratedKey, "2.5");
            c.GetNode(GroundScienceClusterCopy.PartsNodeName).AddNode(GroundScienceClusterCopy.PartNodeName)
                .AddNode(GroundScienceClusterCopy.ExperimentNodeName)
                .AddValue(GroundScienceClusterCopy.TotalScienceGeneratedKey, "NaN");
            Assert.Equal(15.0, GeneratedOf(c));
            Assert.Equal(0.0, GeneratedOf(null));
        }

        // ================================================================== fix 5: the two halves

        [Fact]
        public void UnrecordedHalves_DeparturesThrow_CopiesStillRun_EachHasItsOwnWarn()
        {
            bool copiesRan = false;
            int changed = ParsekScenario.RunUnrecordedWorldHalves(
                () => throw new InvalidOperationException("boom"),
                () => { copiesRan = true; return 2; },
                "plain-rewind");

            Assert.True(copiesRan);
            Assert.Equal(2, changed);
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Restored-world unrecorded departures (plain-rewind) threw (non-fatal): InvalidOperationException: boom; the copies still run"));
        }

        [Fact]
        public void UnrecordedHalves_CopiesThrow_DeparturesCount()
        {
            int departuresRuns = 0, copiesRuns = 0;
            int changed = ParsekScenario.RunUnrecordedWorldHalves(
                () => { departuresRuns++; return 3; },
                () => { copiesRuns++; throw new ArgumentException("bad"); }, "refly-start");
            Assert.Equal(3, changed);
            Assert.Equal(1, departuresRuns);
            Assert.Equal(1, copiesRuns);
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Restored-world unrecorded copies (refly-start) threw (non-fatal): ArgumentException: bad"));
            Assert.DoesNotContain(logLines, l => l.Contains("Restored-world unrecorded departures (refly-start) threw"));
        }

        [Fact]
        public void UnrecordedHalves_NoThrow_EachHalfRunsOnce_DeparturesFirst()
        {
            var order = new List<string>();
            int changed = ParsekScenario.RunUnrecordedWorldHalves(
                () => { order.Add("departures"); return 1; },
                () => { order.Add("copies"); return 2; }, "discard-refly");
            Assert.Equal(3, changed);
            Assert.Equal(new[] { "departures", "copies" }, order.ToArray());
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("Restored-world unrecorded"));
        }

        /// <summary>
        /// The real entry runs both applies through the guarded wrapper, each as its own half,
        /// departures first; nothing else calls them, so neither can run outside its guard.
        /// </summary>
        [Fact]
        public void Wiring_ApplyUnrecordedWorldVessels_RunsEachApplyAsItsOwnGuardedHalf()
        {
            string source = StripLineComments(ReadParsekSource("Controllers", "ParsekScenario.UnrecordedWorldVessels.cs")
                .Replace("\r\n", "\n"));
            string entry = MethodBodyOf(source, "internal static int ApplyUnrecordedWorldVessels(");
            int call = entry.IndexOf("RunUnrecordedWorldHalves(", StringComparison.Ordinal);
            Assert.True(call >= 0, "the entry must run the halves through RunUnrecordedWorldHalves");
            string args = entry.Substring(call);
            args = args.Substring(0, args.IndexOf(");\n", StringComparison.Ordinal) + 1);
            string[] lambdas = args.Split(new[] { "() =>" }, StringSplitOptions.None);
            Assert.Equal(3, lambdas.Length);
            Assert.StartsWith("ApplyUnrecordedDepartures(", lambdas[1].Trim());
            Assert.DoesNotContain("ApplyUnrecordedCopies(", lambdas[1]);
            Assert.StartsWith("ApplyUnrecordedCopies(", lambdas[2].Trim());
            Assert.DoesNotContain("ApplyUnrecordedDepartures(", lambdas[2]);
            // One call site each in the whole file (its declaration aside): the wrapper's.
            Assert.Equal(2, CountOf(source, "ApplyUnrecordedDepartures("));
            Assert.Equal(2, CountOf(source, "ApplyUnrecordedCopies("));
            Assert.Equal(1, CountOf(entry, "ApplyUnrecordedDepartures("));
            Assert.Equal(1, CountOf(entry, "ApplyUnrecordedCopies("));
        }

        /// <summary>The copy half stamps each captured vessel's rollout row (a PRELAUNCH ship's
        /// creation evidence) before it plans, and hands the plan the restored world's surface
        /// vessels with a body radius (the launch site check).</summary>
        [Fact]
        public void Wiring_ApplyUnrecordedCopies_StampsRolloutEvidence_AndPassesTheSurfaceWorld()
        {
            string source = StripLineComments(ReadParsekSource("Controllers", "ParsekScenario.UnrecordedWorldVessels.cs")
                .Replace("\r\n", "\n"));
            string body = MethodBodyOf(source, "private static int ApplyUnrecordedCopies(");
            int els = body.IndexOf("IReadOnlyList<GameAction> effectiveRows = EffectiveState.ComputeELS();", StringComparison.Ordinal);
            int stamp = body.IndexOf("LedgerRolloutAdoption.FindRolloutUTForLaunch(effectiveRows, pid, guid)", StringComparison.Ordinal);
            Assert.True(els >= 0 && body.IndexOf("UnrecordedWorldVessels.StampRolloutEvidence(captured,", StringComparison.Ordinal) > els,
                "the stamp must read the effective ledger");
            int plan = body.IndexOf("UnrecordedWorldVessels.ResolveCopyPlan(", StringComparison.Ordinal);
            Assert.True(stamp >= 0, "the copy half must stamp the rollout evidence from the effective ledger");
            Assert.True(plan > stamp, "the stamp must come before the plan");
            string planCall = body.Substring(plan);
            planCall = planCall.Substring(0, planCall.IndexOf(");\n", StringComparison.Ordinal));
            Assert.Contains("context, surface, ReadBodyRadiusCore", planCall);
            Assert.Contains("ReadSurfacePresence(protoVessels)", body);
            // The coexistence exemption needs the restored vessel's launch guid.
            string reader = MethodBodyOf(source, "private static List<UnrecordedWorldVessels.SurfacePresence> ReadSurfacePresence(");
            Assert.Contains("Guid = pv.vesselID.ToString(),", reader);
        }

        [Theory]
        [InlineData("career", "career", false)]
        [InlineData("career", "sandbox", true)]
        [InlineData("career", null, true)]
        [InlineData("Career", "career", true)]
        public void IsSaveFolderChange_AnyOtherFolderOrTheFirstLoad(string current, string last, bool changed)
        {
            Assert.Equal(changed, ParsekScenario.IsSaveFolderChange(current, last));
        }

        /// <summary>Findings 3 and 4: OnLoad hands the ground-science links and the occupancy
        /// audit their "new save session" flag before DetectSaveFolderChange runs (which is
        /// what clears initialLoadDone for another folder), so a load of another save folder
        /// drops both; the links are kept by an F9 or pause-menu load (no SaveFileLoadIntent),
        /// the audit is not.</summary>
        [Fact]
        public void Wiring_OnLoad_DropsLinksAndAuditOnANewSaveSession()
        {
            string source = StripLineComments(ReadParsekSource("Controllers", "ParsekScenario.cs").Replace("\r\n", "\n"));
            int session = source.IndexOf(
                "bool newSaveSession = !initialLoadDone || IsSaveFolderChange(HighLogic.SaveFolder, lastSaveFolder);",
                StringComparison.Ordinal);
            Assert.True(session >= 0, "OnLoad must compute the new-session flag from the folder too");
            int links = source.IndexOf("GroundScienceClusterRestore.OnScenarioLoad(", session, StringComparison.Ordinal);
            int audit = source.IndexOf("KerbalOccupancyAudit.OnScenarioLoad(", session, StringComparison.Ordinal);
            Assert.True(links > session && audit > session);
            string linksCall = source.Substring(links, source.IndexOf(");", links, StringComparison.Ordinal) - links);
            Assert.Contains("newSaveSession, restoredWorldLoad || DiscardReFlyLoadIntent.IsArmed", linksCall);
            Assert.DoesNotContain("SaveFileLoadIntent", linksCall);
            string auditCall = source.Substring(audit, source.IndexOf(");\n", audit, StringComparison.Ordinal) - audit);
            Assert.Contains("newSaveSession || SaveFileLoadIntent.IsArmed", auditCall);
            Assert.True(source.IndexOf("DetectSaveFolderChange();", StringComparison.Ordinal) > audit,
                "the folder check reads lastSaveFolder before DetectSaveFolderChange moves it");
            string steps = StripLineComments(ReadParsekSource("Controllers", "ParsekScenario.LoadSteps.cs").Replace("\r\n", "\n"));
            Assert.Contains("if (IsSaveFolderChange(currentSave, lastSaveFolder))", steps);
        }

        private static int CountOf(string text, string token)
        {
            int n = 0;
            for (int at = text.IndexOf(token, StringComparison.Ordinal); at >= 0;
                 at = text.IndexOf(token, at + token.Length, StringComparison.Ordinal))
                n++;
            return n;
        }

        // ================================================================== fix 6: failed load drops the capture

        [Theory]
        [InlineData("RewindLauncher.cs", "PreRewindWorldCapture.CaptureLive(")]
        [InlineData("RewindInvoker.cs", "PreRewindWorldCapture.CaptureLive(")]
        [InlineData("RevertInterceptor.cs", "PreRewindWorldCapture.CaptureLiveVessels(")]
        public void EveryCatchAfterTheCapture_DropsIt(string file, string captureCall)
        {
            string source = ReadParsekSource("Rewind", file).Replace("\r\n", "\n");
            int capture = source.IndexOf(captureCall, StringComparison.Ordinal);
            Assert.True(capture >= 0, captureCall + " not in " + file);
            int methodEnd = source.IndexOf("\n        }\n", capture, StringComparison.Ordinal);
            Assert.True(methodEnd > capture);
            string span = source.Substring(capture, methodEnd - capture);
            int catches = 0;
            int at = 0;
            while ((at = span.IndexOf("catch (", at, StringComparison.Ordinal)) >= 0)
            {
                int next = span.IndexOf("catch (", at + 1, StringComparison.Ordinal);
                string block = span.Substring(at, (next < 0 ? span.Length : next) - at);
                Assert.True(block.Contains("PreRewindWorldCapture.Drop("),
                    file + ": a catch after the capture does not drop it:\n" + block);
                catches++;
                at += 1;
            }
            Assert.True(catches >= 1, file + ": no catch after the capture");
        }

        [Fact]
        public void Drop_AfterAFailedLoad_NothingStaleIsKeptForTheNextDiscard()
        {
            PreRewindWorldCapture.Install(
                new Dictionary<uint, ConfigNode> { [100] = Cluster(100, 101, 40) },
                new Dictionary<string, ConfigNode> { ["Later Kerman"] = Kerbal("Later Kerman") }, "Rewind");
            PreRewindWorldCapture.Drop("rewind load threw");
            Assert.False(PreRewindWorldCapture.IsHeld);
            Assert.Empty(PreRewindWorldCapture.HeldKerbals());
            Assert.Empty(PreRewindWorldCapture.HeldClusters());
        }

        // ================================================================== G2: the stale-world apply core

        private static RewindSpawnScope.StaleWorldDecision StaleDecision(
            uint pid, RewindSpawnScope.StaleWorldVerdict verdict, params string[] latch)
        {
            var d = new RewindSpawnScope.StaleWorldDecision { Pid = pid, Guid = GuidA, Verdict = verdict };
            foreach (string id in latch) d.LatchIds.Add(id);
            return d;
        }

        [Fact]
        public void ApplyStaleWorldDecisions_LatchesAReplaceOnlyOnceItsVesselIsGone()
        {
            var decisions = new List<RewindSpawnScope.StaleWorldDecision>
            {
                StaleDecision(1, RewindSpawnScope.StaleWorldVerdict.Replace, "removed-rec", "removed-rec-chain"),
                StaleDecision(2, RewindSpawnScope.StaleWorldVerdict.Replace, "failed-rec"),
                StaleDecision(3, RewindSpawnScope.StaleWorldVerdict.Replace, "absent-rec"),
                StaleDecision(4, RewindSpawnScope.StaleWorldVerdict.Left),
                StaleDecision(5, RewindSpawnScope.StaleWorldVerdict.KeepRefused, "kept-rec"),
                StaleDecision(6, RewindSpawnScope.StaleWorldVerdict.LeavePredicted, "predicted-rec"),
                null,
            };
            var removedPids = new List<uint>();

            HashSet<string> latch = ParsekScenario.ApplyStaleWorldDecisions(
                decisions,
                d => d.Pid == 3 ? -1 : (int)d.Pid,
                (d, index) =>
                {
                    if (d.Pid == 2) throw new InvalidOperationException("remove failed");
                    removedPids.Add(d.Pid);
                    return 1;
                },
                "plain-rewind",
                out ParsekScenario.StaleWorldApplyCounts counts);

            Assert.Equal(new[] { "removed-rec", "removed-rec-chain" }, latch.OrderBy(x => x).ToArray());
            Assert.Equal(new uint[] { 1, 4 }, removedPids.ToArray());
            Assert.Equal(2, counts.Removed);
            Assert.Equal(1, counts.NotInWorld);
            Assert.Equal(1, counts.RemoveFailed);
            Assert.Equal(2, counts.CrewReleased);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("removing pid=2 threw")
                && l.Contains("its later recording is not latched"));
            Assert.Contains(logLines, l => l.Contains("pid=3") && l.Contains("not in the flight state; nothing removed"));
        }

        // ================================================================== G4: a second rewind

        private static CapturedWorldVessel WorldVessel(uint pid, string guid, double lct = 500.0)
            => new CapturedWorldVessel
            {
                Pid = pid, Guid = guid, Name = "Rover", TypeName = "Rover", LaunchUT = lct,
                Node = new ConfigNode("VESSEL"),
            };

        private static UnrecordedWorldVessels.CopyPlan CopyPlan(
            IReadOnlyList<CapturedWorldVessel> captured, IReadOnlyList<(uint, string)> world)
            => UnrecordedWorldVessels.ResolveCopyPlan(captured, world, 1000.0, (p, g) => false, null,
                name => UnrecordedWorldVessels.CrewFact.Absent, name => false, "plain-rewind");

        [Fact]
        public void SecondRewind_OverTheFirstRewindsWorld_CopiesTheUnrecordedShipOnce()
        {
            // First rewind: the save lacks the unrecorded rover, so it comes back.
            var rover = WorldVessel(10, GuidA);
            UnrecordedWorldVessels.CopyPlan first = CopyPlan(new[] { rover }, new List<(uint, string)> { (20, GuidB) });
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, first.Decisions.Single().Verdict);

            // The first rewind's world (the save's ship plus the copy, which the player then
            // drove) is the second rewind's world when its save already holds the copy.
            var firstWorld = new List<(uint, string)> { (20, GuidB), (10, GuidA) };
            var drivenCopy = WorldVessel(10, GuidA);
            UnrecordedWorldVessels.CopyPlan second = CopyPlan(new[] { drivenCopy }, firstWorld);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.InSave, second.Decisions.Single().Verdict);
            Assert.Equal(0, second.Count(UnrecordedWorldVessels.CopyVerdict.BringBack));

            // A second rewind to the older save (no copy in it) brings the driven copy back once.
            UnrecordedWorldVessels.CopyPlan older = CopyPlan(new[] { drivenCopy },
                new List<(uint, string)> { (20, GuidB) });
            Assert.Equal(1, older.Count(UnrecordedWorldVessels.CopyVerdict.BringBack));
        }

        // ------------------------------------------------------------------ source helpers

        private static string ReadParsekSource(params string[] parts)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            var all = new List<string> { root, "Source", "Parsek" };
            all.AddRange(parts);
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(all.ToArray())));
        }

        private static string MethodBodyOf(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "signature not found: " + signature);
            int brace = source.IndexOf('{', start);
            int depth = 0;
            for (int i = brace; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(brace, i - brace + 1);
            }
            throw new InvalidOperationException("unbalanced body: " + signature);
        }

        private static string StripLineComments(string source)
        {
            var lines = source.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int at = lines[i].IndexOf("//", StringComparison.Ordinal);
                if (at >= 0)
                    lines[i] = lines[i].Substring(0, at);
            }
            return string.Join("\n", lines);
        }

        private static void AssertInOrder(string body, params string[] tokens)
        {
            int last = -1;
            foreach (string token in tokens)
            {
                int at = body.IndexOf(token, last + 1, StringComparison.Ordinal);
                Assert.True(at > last, "expected '" + token + "' after the previous step");
                last = at;
            }
        }
    }
}
