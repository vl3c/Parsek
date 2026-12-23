using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The restored-world reconcile for unrecorded vessels (todo REWIND-RESTORED-WORLD-PHASE-3
    /// part B) across the load paths: a ship a recording's end spawn made is never copied back
    /// after the load's spawn-state resets, a stock revert drops only the departures the
    /// reverted flight noted, a failed copy leaves no kerbal Assigned, and the copy logs whether
    /// it kept its persistent id.
    /// </summary>
    [Collection("Sequential")]
    public class UnrecordedWorldVesselsLoadPathTests : IDisposable
    {
        private const string GuidA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string GuidB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const string GuidC = "cccccccccccccccccccccccccccccccc";
        private const double T = 1000.0;

        private readonly List<string> logLines = new List<string>();

        public UnrecordedWorldVesselsLoadPathTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(null);
            ParsekScenario.SetPrelaunchEntryLedgerActionIdsForTesting(null);
            ParsekScenario.SetFreshLaunchEntryPendingForTesting(false);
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
            VesselNameStore.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(null);
            ParsekScenario.SetPrelaunchEntryLedgerActionIdsForTesting(null);
            ParsekScenario.SetFreshLaunchEntryPendingForTesting(false);
        }

        private static ConfigNode VesselNode(uint pid, string guid, double lct, string name = "Pod")
        {
            var node = new ConfigNode("VESSEL");
            node.AddValue("persistentId", pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            node.AddValue("pid", new Guid(guid).ToString());
            node.AddValue("name", name);
            node.AddValue("type", "Ship");
            node.AddValue("lct", lct.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            return node;
        }

        private static Recording SpawnedRecording(uint spawnedPid)
        {
            return new Recording
            {
                VesselName = "Station",
                VesselPersistentId = 10,
                RecordedVesselGuid = GuidA,
                SpawnedVesselPersistentId = spawnedPid,
                VesselSpawned = true,
            };
        }

        // ---- review blocker 1: a ship a recording's end spawn made ----

        [Fact]
        public void EndSpawnedShip_LinkedGuid_IsRecordedAfterTheSpawnStateReset()
        {
            // R flies; its end spawn made pid 77 with the fresh guid B, linked B -> A.
            Recording r = SpawnedRecording(77);
            RecordingStore.AddRecordingWithTreeForTesting(r);
            Assert.True(VesselNameStore.AddLink(GuidB, GuidA, VesselIdentityLinkKind.Spawn, "test"));

            // Every restored-world load zeroes the spawned pid before the copy pass.
            r.ClearTransientSpawnState();
            Assert.Equal(0u, r.SpawnedVesselPersistentId);

            CapturedWorldVessel captured = CapturedWorldVessel.FromVesselNode(VesselNode(77, GuidB, 500), isGhost: false);
            Func<uint, string, bool> isRecorded = ParsekScenario.BuildLiveRecordedPredicate();
            Assert.True(isRecorded(77, GuidB));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Recorded,
                UnrecordedWorldVessels.ClassifyCapturedWorldVessel(
                    captured, new List<(uint, string)>(), T, isRecorded, null));
            // An unlinked guid on the same pid is another vessel.
            Assert.False(isRecorded(77, GuidC));
        }

        [Fact]
        public void RecordedPredicate_GuidTheResolverReaches_NeedsNoPid()
        {
            Func<uint, string, bool> isRecorded = UnrecordedWorldVessels.BuildRecordedPredicate(
                null, new List<(uint, string)>(), g => g == GuidB);
            Assert.True(isRecorded(999, GuidB));
            Assert.False(isRecorded(999, GuidC));
            Assert.False(isRecorded(999, null));
        }

        [Theory]
        [InlineData("plain-rewind")]
        [InlineData("refly-start")]
        [InlineData("discard-refly")]
        public void EndSpawnedShip_CaptureMark_SurvivesEachLoadPathsReset(string path)
        {
            // No link row: only the capture-time mark names the spawned vessel.
            Recording r = SpawnedRecording(77);
            RecordingStore.AddRecordingWithTreeForTesting(r);

            Func<uint, bool> isSpawn = RewindLauncher.ReadPreRewindParsekSpawnPids();
            Assert.True(isSpawn(77));
            Assert.False(isSpawn(78));
            Assert.False(isSpawn(0));
            CapturedWorldVessel captured = CapturedWorldVessel.FromVesselNode(
                VesselNode(77, GuidB, 500), isGhost: false, isParsekSpawn: isSpawn(77));

            var empty = new List<(uint pid, string guid)>();
            switch (path)
            {
                case "plain-rewind":
                    RewindLauncher.ResetAllPlaybackState();
                    break;
                case "refly-start":
                    ParsekScenario.ReconcileSpawnStateAfterStrip(empty, RecordingStore.CommittedRecordings);
                    break;
                default:
                    var plan = new RewindSpawnScope.RewindMaterializePlan();
                    plan.SpanningIds.Add(r.RecordingId);
                    ParsekScenario.ResetSpawnStateForRestoredWorld(
                        plan, RecordingStore.CommittedRecordings, empty, "test");
                    break;
            }
            Assert.Equal(0u, r.SpawnedVesselPersistentId);

            Func<uint, string, bool> isRecorded = ParsekScenario.BuildLiveRecordedPredicate();
            Assert.False(isRecorded(77, GuidB)); // the reset left nothing else to match
            UnrecordedWorldVessels.CopyVerdict verdict = UnrecordedWorldVessels.ClassifyCapturedWorldVessel(
                captured, empty, T, isRecorded, null);
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.ParsekSpawn, verdict);
            Assert.Contains("its recording spawns it again", UnrecordedWorldVessels.CopyVerdictReason(verdict));
        }

        // ---- review blocker 2: a stock revert drops only the reverted flight's departures ----

        private static UnrecordedDepartures.Entry Departure(uint pid, string guid, double ut, string kind)
            => new UnrecordedDepartures.Entry { Pid = pid, Guid = guid, UT = ut, Kind = kind, Name = "Pod" };

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StockRevert_KeepsADepartureNotedBeforeTheFlightEntry_WhateverItsUT(bool prelaunch)
        {
            // V recovered at 4000 (departure D, payout booked), then a plain rewind to 1000:
            // D stays in memory with the ledger's recovery row.
            UnrecordedDepartures.Record(Departure(10, GuidA, 4000, UnrecordedDepartures.KindRecovered));
            // A fresh launch at 1200 remembers the flight entry.
            ParsekScenario.SetFreshLaunchEntryPendingForTesting(true);
            ParsekScenario.RememberFlightEntryLedgerRows("test-launch");
            // The flight destroys another unrecorded ship, E.
            UnrecordedDepartures.Record(Departure(20, GuidB, 1300, UnrecordedDepartures.KindDestroyed));
            Assert.Equal(2, UnrecordedDepartures.Count);

            ParsekScenario.ReconcileUnrecordedDeparturesAtLoad(
                LoadKind.StockRevert, 1200, prelaunch ? RevertKind.Prelaunch : RevertKind.Launch);

            // D stays (the ledger keeps its row, rule O2): a later rewind still removes V.
            UnrecordedDepartures.Entry kept = UnrecordedDepartures.Entries.Single();
            Assert.Equal(10u, kept.Pid);
            Assert.Equal(4000, kept.UT);
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]")
                && l.Contains("Unrecorded departures reverted to the " + (prelaunch ? "prelaunch" : "launch") + " target")
                && l.Contains("before=2 after=1 dropped=1"));
        }

        [Fact]
        public void StockRevert_UndoesAKindUpgradeTheRevertedFlightMade()
        {
            UnrecordedDepartures.Record(Departure(10, GuidA, 900, UnrecordedDepartures.KindDestroyed));
            UnrecordedDepartures.RememberFlightEntry(freshLaunch: false, "test");
            Assert.True(UnrecordedDepartures.Record(Departure(10, GuidA, 902, UnrecordedDepartures.KindRecovered)));
            Assert.Equal(UnrecordedDepartures.KindRecovered, UnrecordedDepartures.Entries[0].Kind);

            UnrecordedDepartures.RevertToFlightEntry(prelaunch: false, 900, "test");
            Assert.Equal(UnrecordedDepartures.KindDestroyed, UnrecordedDepartures.Entries.Single().Kind);
        }

        [Fact]
        public void StockRevert_NoRememberedTarget_FallsBackToTheLoadedUT_WithAWarn()
        {
            UnrecordedDepartures.Record(Departure(10, GuidA, 900, UnrecordedDepartures.KindRecovered));
            UnrecordedDepartures.Record(Departure(20, GuidB, 1300, UnrecordedDepartures.KindDestroyed));
            ParsekScenario.ReconcileUnrecordedDeparturesAtLoad(LoadKind.StockRevert, 1200, RevertKind.Launch);
            Assert.Equal(10u, UnrecordedDepartures.Entries.Single().Pid);
            Assert.Contains(logLines, l => l.Contains("[WARN][RestoredWorld]") && l.Contains("no revert-target set remembered"));
        }

        [Fact]
        public void ColdLoadReplace_ForgetsTheLaunchTarget_KeepsThePrelaunchTarget()
        {
            UnrecordedDepartures.RememberFlightEntry(freshLaunch: true, "test");
            Assert.True(UnrecordedDepartures.HasFlightEntrySnapshotForTesting);
            UnrecordedDepartures.Replace(new List<UnrecordedDepartures.Entry>
                { Departure(10, GuidA, 900, UnrecordedDepartures.KindRecovered) }, null, "cold");
            Assert.False(UnrecordedDepartures.HasFlightEntrySnapshotForTesting);
            // Revert-to-editor still goes back to the fresh launch's (empty) set.
            UnrecordedDepartures.RevertToFlightEntry(prelaunch: true, 800, "test");
            Assert.Equal(0, UnrecordedDepartures.Count);
        }

        [Fact]
        public void OtherLoadKinds_LeaveTheDeparturesAlone()
        {
            UnrecordedDepartures.Record(Departure(20, GuidB, 1300, UnrecordedDepartures.KindDestroyed));
            UnrecordedDepartures.RememberFlightEntry(freshLaunch: true, "test");
            UnrecordedDepartures.Entries.ToList();
            foreach (LoadKind kind in new[] { LoadKind.PlainRewind, LoadKind.ReFlyStart, LoadKind.DiscardReFly,
                         LoadKind.QuickloadFlight, LoadKind.InSessionOther })
            {
                UnrecordedDepartures.Record(Departure(30, GuidC, 1400, UnrecordedDepartures.KindDestroyed));
                ParsekScenario.ReconcileUnrecordedDeparturesAtLoad(kind, 1200, RevertKind.None);
                Assert.Equal(2, UnrecordedDepartures.Count);
            }
        }

        // ---- the copy's crew rollback ----

        private sealed class FakeRoster
        {
            internal readonly Dictionary<string, string> Status = new Dictionary<string, string>();
            internal readonly List<string> Created = new List<string>();

            internal bool Create(string name)
            {
                if (Status.ContainsKey(name)) return false;
                Status[name] = "Assigned";
                Created.Add(name);
                return true;
            }

            internal (bool, string) Seat(string name)
            {
                if (!Status.TryGetValue(name, out string prior) || prior == "Assigned")
                    return (false, null);
                Status[name] = "Assigned";
                return (true, prior);
            }
        }

        private static bool RunCopy(FakeRoster roster, Func<bool> copy)
        {
            return UnrecordedWorldVessels.CopyWithCrewRollback<string>(
                new[] { "Bill Kerman", "Jeb Kerman" },
                new[] { "Bill Kerman", "Jeb Kerman", "Val Kerman" },
                roster.Create,
                name => roster.Status.Remove(name),
                roster.Seat,
                (name, prior) => roster.Status[name] = prior,
                copy, "test", 10, "Pod");
        }

        [Theory]
        [InlineData(true)]   // a plain rewind's ProtoVessel threw
        [InlineData(false)]  // a Re-Fly start's RespawnVessel returned no vessel
        public void FailedCopy_RollsTheCrewBack(bool throws)
        {
            var roster = new FakeRoster();
            roster.Status["Jeb Kerman"] = "Available"; // present: not created, only seated
            roster.Status["Val Kerman"] = "Missing";

            bool ok = RunCopy(roster, () =>
            {
                Assert.Equal("Assigned", roster.Status["Val Kerman"]);
                if (throws) throw new InvalidOperationException("boom");
                return false;
            });

            Assert.False(ok);
            Assert.False(roster.Status.ContainsKey("Bill Kerman"));
            Assert.Equal("Available", roster.Status["Jeb Kerman"]);
            Assert.Equal("Missing", roster.Status["Val Kerman"]);
            Assert.Contains(logLines, l => l.Contains("[WARN][RestoredWorld]") && l.Contains("copying pid=10 ('Pod') failed")
                && l.Contains("seatedRestored=2 createdRemoved=1")
                && l.Contains(throws ? "InvalidOperationException: boom" : "the copy returned no vessel"));
        }

        [Fact]
        public void SuccessfulCopy_KeepsTheCrewSeated()
        {
            var roster = new FakeRoster();
            roster.Status["Val Kerman"] = "Available";
            Assert.True(RunCopy(roster, () => true));
            Assert.Equal("Assigned", roster.Status["Bill Kerman"]);
            Assert.Equal("Assigned", roster.Status["Val Kerman"]);
            Assert.DoesNotContain(logLines, l => l.Contains("crew rolled back"));
        }

        [Fact]
        public void CopyUnrecordedVessel_RunsBothBranchesInsideTheRollback()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekScenario.UnrecordedWorldVessels.cs");
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
            int method = src.IndexOf("private static bool CopyUnrecordedVessel(", StringComparison.Ordinal);
            Assert.True(method >= 0);
            int end = src.IndexOf("private static (bool changed", method, StringComparison.Ordinal);
            string body = src.Substring(method, end - method);
            int rollback = body.IndexOf("CopyWithCrewRollback", StringComparison.Ordinal);
            Assert.True(rollback >= 0);
            Assert.True(body.IndexOf("VesselSpawner.RespawnVessel(", StringComparison.Ordinal) > rollback);
            Assert.True(body.IndexOf("new ProtoVessel(", StringComparison.Ordinal) > rollback);
            Assert.True(body.IndexOf("FormatCopiedPidCheck(", StringComparison.Ordinal) > rollback);
            Assert.DoesNotContain("CreateKerbalFromCapture(roster, d.CreatedCrew", body);
        }

        // ---- a dock absorbs a vessel with nothing recording ----

        [Fact]
        public void DockAbsorption_IsNoDeparture_WhateverTheRecorderState()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers");
            string brancher = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "ParsekFlightSplitBrancher.cs")));
            int couple = brancher.IndexOf("internal void OnPartCouple(", StringComparison.Ordinal);
            int note = brancher.IndexOf("host.NoteCoupleAbsorbedVessel(data);", couple, StringComparison.Ordinal);
            int restoreGuard = brancher.IndexOf("if (ParsekFlight.restoringActiveTree)", couple, StringComparison.Ordinal);
            Assert.True(couple >= 0 && note > couple && note < restoreGuard,
                "the couple is noted before any early return of OnPartCouple");

            string flight = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "ParsekFlight.cs")));
            Assert.Contains("if (v != null && !IsDockAbsorption(v.persistentId))", flight);
            Assert.Contains("=> dockingInProgress.Contains(pid) | (coupleAbsorbedPids != null && coupleAbsorbedPids.Remove(pid));", flight);
        }

        // ---- the copied persistent id ----

        [Fact]
        public void CopiedPidCheck_KeptAndChanged()
        {
            string kept = UnrecordedWorldVessels.FormatCopiedPidCheck("plain-rewind", 42, 42, "Kerbal X", out bool k1);
            Assert.True(k1);
            Assert.Equal("Restored-world unrecorded vessel (plain-rewind): copied pid=42 ('Kerbal X') kept its persistent id", kept);
            string changed = UnrecordedWorldVessels.FormatCopiedPidCheck("plain-rewind", 42, 43, "Kerbal X", out bool k2);
            Assert.False(k2);
            Assert.Contains("came back as pid=43", changed);
            UnrecordedWorldVessels.FormatCopiedPidCheck("x", 0, 0, null, out bool k3);
            Assert.False(k3);
        }

        // ---- departures not noted ----

        [Theory]
        [InlineData(0u, GuidA, "Ship", false, false, false, false, "no-persistent-id")]
        [InlineData(10u, null, "Ship", false, false, false, false, "no-launch-guid")]
        [InlineData(10u, GuidA, "Ship", true, false, false, false, "ghost-or-drone")]
        [InlineData(10u, GuidA, "Ship", false, true, false, false, "rewinding")]
        [InlineData(10u, GuidA, "Ship", false, false, true, false, "parsek-removal")]
        [InlineData(10u, GuidA, "Ship", false, false, false, true, "recorded")]
        [InlineData(10u, GuidA, "Debris", false, false, false, false, "type-Debris")]
        [InlineData(10u, GuidA, "EVA", false, false, false, false, "type-EVA")]
        [InlineData(10u, GuidA, "Ship", false, false, false, false, null)]
        public void SkipReason_Table(
            uint pid, string guid, string type, bool ghost, bool rewinding, bool parsekRemoving, bool recorded,
            string expected)
        {
            Assert.Equal(expected,
                UnrecordedDepartures.SkipReason(pid, guid, type, ghost, rewinding, parsekRemoving, recorded));
        }

        // ---- re-review blocker: an adoption stamp is the craft-baked pid ----

        private static Recording AdoptedRecording(uint bakedPid)
        {
            // An adoption stamps the recording's own (craft-baked) pid as its spawned pid.
            return new Recording
            {
                VesselName = "Kerbal X",
                VesselPersistentId = bakedPid,
                RecordedVesselGuid = GuidA,
                SpawnedVesselPersistentId = bakedPid,
                VesselSpawned = true,
            };
        }

        [Fact]
        public void AdoptionStamp_DoesNotMarkAnUnrecordedRelaunchOfTheSameCraft()
        {
            Recording r = AdoptedRecording(500);
            RecordingStore.AddRecordingWithTreeForTesting(r);

            Func<uint, bool> isSpawn = RewindLauncher.ReadPreRewindParsekSpawnPids();
            Assert.False(isSpawn(500));
            Assert.Contains(logLines, l => l.Contains("Pre-rewind Parsek spawn pids: genuine=0 adoptionStampsSkipped=1"));

            // The player relaunched the craft (baked pid 500, fresh guid C) and discarded that flight.
            CapturedWorldVessel relaunch = CapturedWorldVessel.FromVesselNode(
                VesselNode(500, GuidC, 500, "Kerbal X"), isGhost: false, isParsekSpawn: isSpawn(500));
            r.ClearTransientSpawnState();
            var empty = new List<(uint pid, string guid)>();
            Func<uint, string, bool> isRecorded = ParsekScenario.BuildLiveRecordedPredicate();
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack,
                UnrecordedWorldVessels.ClassifyCapturedWorldVessel(relaunch, empty, T, isRecorded, null));

            // The adopted vessel itself still reads as recorded through its pid and guid A.
            CapturedWorldVessel adopted = CapturedWorldVessel.FromVesselNode(
                VesselNode(500, GuidA, 500, "Kerbal X"), isGhost: false, isParsekSpawn: isSpawn(500));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Recorded,
                UnrecordedWorldVessels.ClassifyCapturedWorldVessel(adopted, empty, T, isRecorded, null));
        }

        [Fact]
        public void SpawnPidPredicate_KeepsGenuineSpawns_SkipsAdoptionStamps()
        {
            var list = new List<Recording> { SpawnedRecording(77), AdoptedRecording(500), null, new Recording() };
            Func<uint, bool> isSpawn = RewindLauncher.BuildParsekSpawnPidPredicate(list);
            Assert.True(isSpawn(77));
            Assert.False(isSpawn(500));
            Assert.False(isSpawn(10));
            Assert.False(isSpawn(0));
            Assert.False(RewindLauncher.BuildParsekSpawnPidPredicate(null)(77));
        }

        // ---- a ship a dock absorbed leaves with whatever vessel holds its root part ----

        private const string GuidD = "dddddddddddddddddddddddddddddddd";
        private const string GuidE = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
        private const string GuidF = "ffffffffffffffffffffffffffffffff";

        // B (20, guid C, root part 9001) docks into A (30, guid D, own parts 3001 / 3002).
        private const uint PidA = 30, PidB = 20, RootB = 9001;

        private static UnrecordedDepartures.Absorption Absorb(uint pid, string guid, uint rootUid, string type = "Ship")
            => new UnrecordedDepartures.Absorption
            {
                Pid = pid, Guid = guid, Name = "Ship" + pid, TypeName = type, RootPartUId = rootUid,
            };

        private static void Depart(uint pid, string guid, string kind, double ut, uint[] parts,
            Func<uint, string, bool> inWorld = null)
            => ParsekScenario.NoteDepartureCore(pid, guid, "Ship" + pid, "Ship", kind, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: ut,
                departingPartUIds: new HashSet<uint>(parts), isOwnVesselInWorld: inWorld ?? ((p, g) => false));

        private static UnrecordedDepartures.Entry DepartureOf(uint pid, string guid)
            => UnrecordedDepartures.FindPositive(UnrecordedDepartures.Entries, pid, guid);

        [Fact]
        public void DockThenRecover_NotesTheAbsorbedShipWithTheSameUTAndKind_AndPrunesItsRow()
        {
            Assert.True(UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA));
            Depart(PidA, GuidD, UnrecordedDepartures.KindRecovered, 2000, new[] { 3001u, 3002u, RootB });

            Assert.Equal(2, UnrecordedDepartures.Count);
            UnrecordedDepartures.Entry b = DepartureOf(PidB, GuidC);
            Assert.NotNull(b);
            Assert.Equal(2000, b.UT);
            Assert.Equal(UnrecordedDepartures.KindRecovered, b.Kind);
            Assert.NotNull(DepartureOf(PidA, GuidD));
            Assert.Empty(UnrecordedDepartures.Absorptions);

            // A rewind to before the dock holds B until the recovery.
            UnrecordedWorldVessels.DepartureDecision held = UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(
                PidB, GuidC, 1500, UnrecordedDepartures.Entries, null);
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.HoldUntilDeparture, held.Verdict);
            Assert.Equal(2000, held.Departure.UT);
        }

        [Fact]
        public void DockThenStay_NotesNothing_AndTheRowSurvivesSaveAndRevert()
        {
            UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA);
            Assert.Equal(0, UnrecordedDepartures.Count);
            Assert.Single(UnrecordedDepartures.Absorptions);

            var node = new ConfigNode("PARSEK");
            Assert.Equal(1, UnrecordedDepartures.SaveInto(node)); // rows written: departures plus absorptions
            UnrecordedDepartures.ResetForTesting();
            UnrecordedDepartures.Replace(UnrecordedDepartures.LoadFrom(node),
                UnrecordedDepartures.LoadAbsorptionsFrom(node), "test");
            UnrecordedDepartures.Absorption back = Assert.Single(UnrecordedDepartures.Absorptions);
            Assert.Equal(PidB, back.Pid);
            Assert.Equal(GuidC, back.Guid);
            Assert.Equal(RootB, back.RootPartUId);
            Assert.Equal("Ship", back.TypeName);

            // A stock revert of a flight that docked again and lost A goes back to the entry's rows.
            UnrecordedDepartures.RememberFlightEntry(freshLaunch: true, "test");
            UnrecordedDepartures.RecordAbsorption(Absorb(40, GuidE, 9002), PidA);
            Depart(PidA, GuidD, UnrecordedDepartures.KindDestroyed, 2500, new[] { 3001u, RootB, 9002u });
            Assert.Equal(3, UnrecordedDepartures.Count);
            Assert.Empty(UnrecordedDepartures.Absorptions);
            UnrecordedDepartures.RevertToFlightEntry(prelaunch: false, 1000, "test");
            Assert.Equal(0, UnrecordedDepartures.Count);
            Assert.Equal(PidB, Assert.Single(UnrecordedDepartures.Absorptions).Pid);
        }

        [Fact]
        public void StaleRow_AfterQuickloadOrRewindToBeforeTheDock_NotesAShipThatNeverLeft()
        {
            // B docks into A at UT 100; the player F9s / rewinds to UT 50, where A and B are
            // separate again, and recovers A alone at UT 120.
            UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA);
            // Membership alone keeps B out: A's own parts do not hold B's root part.
            Depart(PidA, GuidD, UnrecordedDepartures.KindRecovered, 120, new[] { 3001u, 3002u });

            Assert.Null(DepartureOf(PidB, GuidC));
            UnrecordedWorldVessels.DepartureDecision d = UnrecordedWorldVessels.ClassifyRestoredVesselDeparture(
                PidB, GuidC, 130, UnrecordedDepartures.Entries, null);
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.None, d.Verdict);
            Assert.Single(UnrecordedDepartures.Absorptions); // kept for a later dock
        }

        [Fact]
        public void OwnVesselInTheWorld_IsNotNoted_EvenWhenItsRootPartIsAboard()
        {
            UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA);
            Depart(PidA, GuidD, UnrecordedDepartures.KindRecovered, 120, new[] { 3001u, RootB },
                (p, g) => p == PidB && g == GuidC);
            Assert.Null(DepartureOf(PidB, GuidC));
            Assert.Contains(logLines, l => l.Contains("not leaving with pid=30: it is a vessel of its own in the world"));
        }

        [Fact]
        public void UndockThenQuickloadToBeforeTheUndock_NotesTheShipOnTheHoldersRecovery()
        {
            // B docks into A; B undocks as B' (50, guid F) at 200; F9 to 150, where B is inside A.
            UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA);
            Depart(PidA, GuidD, UnrecordedDepartures.KindRecovered, 160, new[] { 3001u, RootB });
            Assert.Equal(160, DepartureOf(PidB, GuidC).UT);
        }

        [Fact]
        public void Undock_ThePieceThatLeftWithTheRootPartTakesTheShip()
        {
            UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA);
            Depart(PidA, GuidD, UnrecordedDepartures.KindRecovered, 3000, new[] { 3001u, 3002u });
            Assert.Null(DepartureOf(PidB, GuidC));
            Depart(50, GuidF, UnrecordedDepartures.KindDestroyed, 3100, new[] { RootB, 9010u });
            Assert.Equal(3100, DepartureOf(PidB, GuidC).UT);
        }

        [Fact]
        public void DecoupleCarryingTheRootPartOff_NotesTheShipWithThatPiece_NotOnTheHoldersLaterDeparture()
        {
            UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA);
            // A breakup or decouple carries B's root part off as piece P (60, guid F).
            Depart(60, GuidF, UnrecordedDepartures.KindRecovered, 3000, new[] { RootB, 9011u });
            Assert.Equal(3000, DepartureOf(PidB, GuidC).UT);
            Depart(PidA, GuidD, UnrecordedDepartures.KindRecovered, 3100, new[] { 3001u, 3002u });
            Assert.Equal(3000, DepartureOf(PidB, GuidC).UT);
            Assert.Equal(3, UnrecordedDepartures.Count);
        }

        [Fact]
        public void DockChain_AHoldsBHoldsC_BothLeaveWithA()
        {
            UnrecordedDepartures.RecordAbsorption(Absorb(21, GuidE, 9002), PidB); // C into B
            UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA); // B into A
            Depart(PidA, GuidD, UnrecordedDepartures.KindRecovered, 4000, new[] { 3001u, RootB, 9002u });
            Assert.Equal(4000, DepartureOf(PidB, GuidC).UT);
            Assert.Equal(4000, DepartureOf(21, GuidE).UT);
            Assert.Empty(UnrecordedDepartures.Absorptions);
        }

        [Fact]
        public void Absorption_ARecordedOrDebrisShipIsNotNoted_AndADestroyAfterTheRecoveryKeepsRecovered()
        {
            Recording rec = new Recording { VesselName = "Rec", VesselPersistentId = 21, RecordedVesselGuid = GuidB };
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            UnrecordedDepartures.RecordAbsorption(Absorb(21, GuidB, 9003), PidA);
            UnrecordedDepartures.RecordAbsorption(Absorb(22, GuidC, 9004, type: "Debris"), PidA);
            UnrecordedDepartures.RecordAbsorption(Absorb(23, GuidE, 9005), PidA);

            uint[] parts = { 3001u, 9003u, 9004u, 9005u };
            Depart(PidA, GuidD, UnrecordedDepartures.KindRecovered, 2000, parts);
            Depart(PidA, GuidD, UnrecordedDepartures.KindDestroyed, 2001, parts);

            Assert.Null(DepartureOf(21, GuidB));
            Assert.Null(DepartureOf(22, GuidC));
            Assert.Equal(UnrecordedDepartures.KindRecovered, DepartureOf(23, GuidE).Kind);
            Assert.Equal(2, UnrecordedDepartures.Count);
        }

        [Fact]
        public void Absorption_ParsekRemovalOrRewind_NotesNoAbsorbedShip()
        {
            UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA);
            var parts = new HashSet<uint> { 3001u, RootB };
            ParsekScenario.NoteDepartureCore(PidA, GuidD, "A", "Ship", UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: true, ut: 2000, departingPartUIds: parts,
                isOwnVesselInWorld: (p, g) => false);
            ParsekScenario.NoteDepartureCore(PidA, GuidD, "A", "Ship", UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: true, parsekRemoving: false, ut: 2000, departingPartUIds: parts,
                isOwnVesselInWorld: (p, g) => false);
            Assert.Equal(0, UnrecordedDepartures.Count);
        }

        [Fact]
        public void Absorption_NeedsIdentityAndRootPart()
        {
            Assert.False(UnrecordedDepartures.RecordAbsorption(Absorb(PidB, null, RootB), PidA));
            Assert.False(UnrecordedDepartures.RecordAbsorption(Absorb(0, GuidC, RootB), PidA));
            Assert.False(UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, 0), PidA));
            Assert.Empty(UnrecordedDepartures.Absorptions);
            Assert.True(UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, RootB), PidA));
            Assert.True(UnrecordedDepartures.RecordAbsorption(Absorb(PidB, GuidC, 9099), 40));
            Assert.Equal(9099u, Assert.Single(UnrecordedDepartures.Absorptions).RootPartUId);
        }

        [Fact]
        public void SelectAbsorbedLeaving_Table()
        {
            var rows = new List<UnrecordedDepartures.Absorption>
            {
                Absorb(PidB, GuidC, RootB), Absorb(21, GuidE, 9002), Absorb(PidA, GuidD, 3001),
            };
            var parts = new HashSet<uint> { 3001u, RootB };
            List<UnrecordedDepartures.Absorption> leaving = UnrecordedDepartures.SelectAbsorbedLeaving(
                rows, PidA, GuidD, parts, (p, g) => false);
            Assert.Equal(PidB, Assert.Single(leaving).Pid); // not 21 (part not aboard), not A itself
            Assert.Empty(UnrecordedDepartures.SelectAbsorbedLeaving(rows, PidA, GuidD, parts, (p, g) => p == PidB));
            Assert.Empty(UnrecordedDepartures.SelectAbsorbedLeaving(rows, PidA, GuidD, new HashSet<uint>(), null));
            Assert.Empty(UnrecordedDepartures.SelectAbsorbedLeaving(rows, PidA, GuidD, null, null));
        }

        [Fact]
        public void Couple_RecordsTheAbsorption_AndTheRollbackRemovalWritesNoCrewEvent()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers");
            string flight = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "ParsekFlight.cs")));
            int note = flight.IndexOf("internal void NoteCoupleAbsorbedVessel(", StringComparison.Ordinal);
            Assert.True(flight.IndexOf("ParsekScenario.NoteUnrecordedDockAbsorption(from, to);", note, StringComparison.Ordinal) > note);

            string scenario = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(dir, "ParsekScenario.UnrecordedWorldVessels.cs")));
            Assert.Contains("partUIds: CollectPartUIds(null, pv)", scenario);
            Assert.Contains("partUIds: CollectPartUIds(v, v.protoVessel)", scenario);
            Assert.Contains("Planetarium.GetUniversalTime(), partUIds, IsOwnVesselInWorld, IsFreshSpawnInThisFlight);", scenario);
            int remove = scenario.IndexOf("private static void RemoveCreatedKerbal(", StringComparison.Ordinal);
            int guard = scenario.IndexOf("using (SuppressionGuard.Crew())", remove, StringComparison.Ordinal);
            int call = scenario.IndexOf("roster.Remove(pcm);", remove, StringComparison.Ordinal);
            Assert.True(remove >= 0 && guard > remove && call > guard, "the rollback removal writes no crew event");
        }
    }
}
