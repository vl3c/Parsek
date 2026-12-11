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
            var captured = new Dictionary<uint, ConfigNode> { [100] = Cluster(100, 101, 40) };
            var carried = new Dictionary<uint, ConfigNode>
            {
                [100] = Cluster(100, 101, 25),
                [200] = Cluster(200, 201, 12),
                [300] = Cluster(300, 301, 7),
            };

            Dictionary<uint, ConfigNode> kept = RestoredWorldCarry.SelectClusters(
                captured, carried, new uint[] { 100, 200, 0 }, out RestoredWorldCarry.SelectCounts counts);

            Assert.Equal(new uint[] { 100, 200 }, kept.Keys.OrderBy(k => k).ToArray());
            Assert.Equal(40.0, GeneratedOf(kept[100]));
            Assert.Equal(12.0, GeneratedOf(kept[200]));
            Assert.Equal(1, counts.FromCapture);
            Assert.Equal(1, counts.Carried);
            Assert.Equal(1, counts.Dropped);
        }

        [Fact]
        public void Update_LogsTheCounts_AndSaveLoadRoundTrips()
        {
            RestoredWorldCarry.Update(
                new Dictionary<string, ConfigNode> { ["Later Kerman"] = Kerbal("Later Kerman") },
                new Dictionary<uint, ConfigNode> { [100] = Cluster(100, 101, 40) },
                new[] { "Later Kerman" }, name => false, new uint[] { 100 }, "plain-rewind");

            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]")
                && l.Contains("Restored-world carry (plain-rewind): kerbals=1 (capture=1 carried=0 dropped=0) "
                    + "clusters=1 (capture=1 carried=0 dropped=0)"));

            var parsek = new ConfigNode("SCENARIO");
            Assert.Equal(2, RestoredWorldCarry.SaveInto(parsek));
            ConfigNode saved = parsek.GetNode(RestoredWorldCarry.NodeName);
            Assert.NotNull(saved);

            RestoredWorldCarry.ResetForTesting();
            RestoredWorldCarry.LoadFrom(parsek, out Dictionary<string, ConfigNode> kerbals,
                out Dictionary<uint, ConfigNode> clusters, out int skipped);
            RestoredWorldCarry.Replace(kerbals, clusters, "load Cold");

            Assert.Equal(0, skipped);
            Assert.True(RestoredWorldCarry.TryGetKerbal("Later Kerman", out ConfigNode k));
            Assert.Equal("Later Kerman", k.GetValue("name"));
            Assert.True(RestoredWorldCarry.TryGetCluster(100, out ConfigNode c));
            Assert.Equal(40.0, GeneratedOf(c));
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
                out Dictionary<uint, ConfigNode> clusters, out int skipped);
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
                "Rewind");
            PreRewindWorldCapture.OnScenarioLoad(true, "rewind load");
            RestoredWorldCarry.Update(PreRewindWorldCapture.HeldKerbals(), PreRewindWorldCapture.HeldClusters(),
                new[] { "Later Kerman" }, name => false, new uint[] { 100 }, "plain-rewind");

            // The next scene change drops the capture.
            PreRewindWorldCapture.OnScenarioLoad(false, "scene change");
            Assert.False(PreRewindWorldCapture.TryGetKerbal("Later Kerman", out _));
            Assert.False(PreRewindWorldCapture.TryGetCluster(100, out _));

            string kerbalSource = KerbalsModule.ResolvePreRewindKerbalSource(
                (string n, out ConfigNode c) => PreRewindWorldCapture.TryGetKerbal(n, out c),
                (string n, out ConfigNode c) => RestoredWorldCarry.TryGetKerbal(n, out c),
                "Later Kerman", out ConfigNode kerbal);
            Assert.Equal("carried", kerbalSource);
            Assert.Equal("Later Kerman", kerbal.GetValue("name"));

            // Owner ruling 2026-12-11: the real progress (40) wins over the commit-time copy (10).
            var recordingCopies = new Dictionary<uint, ConfigNode> { [100] = Cluster(100, 101, 10) };
            string clusterSource = GroundScienceClusterRestore.ResolveStoredCluster(100,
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
            var commit = new Dictionary<uint, ConfigNode> { [100] = Cluster(100, 101, 10) };
            GroundScienceClusterRestore.TryGetClusterNode live =
                (uint k, out ConfigNode c) => { c = Cluster(k, 101, 40); return true; };
            GroundScienceClusterRestore.TryGetClusterNode carried =
                (uint k, out ConfigNode c) => { c = Cluster(k, 101, 33); return true; };
            GroundScienceClusterRestore.TryGetClusterNode none =
                (uint k, out ConfigNode c) => { c = null; return false; };

            Assert.Equal("prewind", GroundScienceClusterRestore.ResolveStoredCluster(100, live, carried, commit, out ConfigNode a));
            Assert.Equal(40.0, GeneratedOf(a));
            Assert.Equal("carried", GroundScienceClusterRestore.ResolveStoredCluster(100, none, carried, commit, out ConfigNode b));
            Assert.Equal(33.0, GeneratedOf(b));
            // A station the pre-rewind world never held: only the commit-time copy exists.
            Assert.Equal("recording", GroundScienceClusterRestore.ResolveStoredCluster(100, none, none, commit, out ConfigNode c2));
            Assert.Equal(10.0, GeneratedOf(c2));
            Assert.Null(GroundScienceClusterRestore.ResolveStoredCluster(200, none, none, commit, out _));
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

            var recs = new List<Recording>
            {
                new Recording { RecordingId = "a", GroundScienceClusterNode = Cluster(100, 101, 1) },
                new Recording { RecordingId = "b" },
                new Recording { RecordingId = "c", GroundScienceClusterNode = Cluster(100, 101, 2) },
                new Recording { RecordingId = "d", GroundScienceClusterNode = Cluster(0, 1, 1) },
                null,
            };
            Assert.Equal(new uint[] { 100 }, ParsekScenario.CollectCommittedClusterControllers(recs).ToArray());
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
            int changed = ParsekScenario.RunUnrecordedWorldHalves(
                () => 3, () => throw new ArgumentException("bad"), "refly-start");
            Assert.Equal(3, changed);
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Restored-world unrecorded copies (refly-start) threw (non-fatal): ArgumentException: bad"));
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
            return File.ReadAllText(Path.Combine(all.ToArray()));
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
