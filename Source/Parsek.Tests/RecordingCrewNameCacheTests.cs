using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.Tests.Analyzer;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The kerbals walk keeps each recording's crew names from one ledger recalculation to the
    /// next (<see cref="RecordingCrewNameCache"/>, todo LEDGER-CLOCK-CROSSING-STALL). Every
    /// answer must equal a fresh read of the snapshot: after each way Parsek edits a snapshot's
    /// crew in place, after random edits, and over whole careers recalculated at every row with
    /// the cache on and off.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingCrewNameCacheTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Bill = "Bill Kerman";
        private const string StandIn = "Kirrim Kerman";

        private readonly ITestOutputHelper output;

        public RecordingCrewNameCacheTests(ITestOutputHelper output)
        {
            this.output = output;
            CareerSaveFixture.Reset();
        }

        public void Dispose() => CareerSaveFixture.Reset();

        // ---- one recording ----

        private static Recording Flight(params string[] crew)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", "Ship");
            ConfigNode first = snapshot.AddNode("PART");
            first.AddValue("name", "mk1pod.v2");
            foreach (string name in crew)
                first.AddValue("crew", name);
            snapshot.AddNode("PART").AddValue("name", "fuelTank");
            snapshot.AddNode("ORBIT").AddValue("SMA", "700000");
            return new Recording { RecordingId = "rec", VesselSnapshot = snapshot, GhostVisualSnapshot = snapshot };
        }

        private static List<string> Fresh(Recording rec)
        {
            List<string> names = CrewReservationManager.ExtractCrewFromSnapshot(rec.GhostVisualSnapshot ?? rec.VesselSnapshot);
            if (names.Count == 0 && !string.IsNullOrEmpty(rec.EvaCrewName))
                names.Add(rec.EvaCrewName);
            return names;
        }

        /// <summary>A seat changes hands in the snapshot in place, as the spawn's crew pass does.</summary>
        private static void SeatStandIn(ConfigNode snapshot, string owner, string standIn)
        {
            snapshot.AddNode(KerbalsModule.SeatedStandInNodeName).AddValue("seat", owner + "|" + standIn);
            KerbalsModule.SeatStandInsWhoFlew(snapshot, "test");
            snapshot.RemoveNodes(KerbalsModule.SeatedStandInNodeName);
        }

        private static void AssertCounts(RecordingCrewNameCache cache, int reused, int read)
        {
            int r, d;
            cache.TakeCounts(out r, out d);
            Assert.Equal(reused, r);
            Assert.Equal(read, d);
        }

        [Fact]
        public void AnUnchangedSnapshot_IsAnsweredFromTheCache_WithTheSameNames()
        {
            Recording rec = Flight(Jeb, Bill);
            var cache = new RecordingCrewNameCache();
            Assert.Equal(new[] { Jeb, Bill }, cache.Get(rec));
            Assert.Equal(new[] { Jeb, Bill }, cache.Get(rec));
            // A non-crew edit that keeps every count: the names cannot have moved.
            rec.VesselSnapshot.GetNodes("PART")[1].SetValue("name", "fuelTank.long");
            rec.VesselSnapshot.GetNode("ORBIT").SetValue("SMA", "800000");
            Assert.Equal(new[] { Jeb, Bill }, cache.Get(rec));
            AssertCounts(cache, reused: 2, read: 1);
        }

        public static IEnumerable<object[]> Edits()
        {
            yield return new object[] { "stand-in swap", (Action<Recording>)(r =>
                SeatStandIn(r.VesselSnapshot, Jeb, StandIn)) };
            yield return new object[] { "stand-in reverse map", (Action<Recording>)(r =>
            {
                SeatStandIn(r.VesselSnapshot, Jeb, StandIn);
                KerbalsModule.ReverseMapCrewNamesInSnapshot(r.VesselSnapshot,
                    new Dictionary<string, string> { { Jeb, StandIn } }, "test");
            }) };
            yield return new object[] { "remove one kerbal", (Action<Recording>)(r =>
                VesselSnapshotOps.RemoveSpecificCrewFromSnapshot(r.VesselSnapshot, new HashSet<string> { Bill })) };
            yield return new object[] { "strip all crew", (Action<Recording>)(r =>
                VesselSnapshotOps.StripAllCrewFromSnapshot(r.VesselSnapshot)) };
            yield return new object[] { "set a crew value in place", (Action<Recording>)(r =>
                r.VesselSnapshot.GetNodes("PART")[0].SetValue("crew", StandIn)) };
            yield return new object[] { "remove and add the same name", (Action<Recording>)(r =>
            {
                ConfigNode part = r.VesselSnapshot.GetNodes("PART")[0];
                part.RemoveValues("crew");
                part.AddValue("crew", Bill);
                part.AddValue("crew", Jeb);
            }) };
            yield return new object[] { "crew added to a crewless part", (Action<Recording>)(r =>
                r.VesselSnapshot.GetNodes("PART")[1].AddValue("crew", StandIn)) };
            yield return new object[] { "a crewed part added", (Action<Recording>)(r =>
                r.VesselSnapshot.AddNode("PART").AddValue("crew", StandIn)) };
            yield return new object[] { "the crewed part removed", (Action<Recording>)(r =>
                r.VesselSnapshot.RemoveNode(r.VesselSnapshot.GetNodes("PART")[0])) };
            yield return new object[] { "the ghost snapshot replaced", (Action<Recording>)(r =>
                r.GhostVisualSnapshot = Flight(StandIn).VesselSnapshot) };
            yield return new object[] { "the ghost snapshot dropped (vessel snapshot read)", (Action<Recording>)(r =>
            {
                r.VesselSnapshot = Flight(Bill).VesselSnapshot;
                r.GhostVisualSnapshot = null;
            }) };
            yield return new object[] { "no snapshot, EVA name", (Action<Recording>)(r =>
            {
                r.VesselSnapshot = null;
                r.GhostVisualSnapshot = null;
                r.EvaCrewName = StandIn;
            }) };
            yield return new object[] { "a crewless snapshot and a new EVA name", (Action<Recording>)(r =>
            {
                VesselSnapshotOps.StripAllCrewFromSnapshot(r.VesselSnapshot);
                r.EvaCrewName = Bill;
            }) };
        }

        [Theory]
        [MemberData(nameof(Edits))]
        public void EveryWayASnapshotsCrewChanges_IsReadAgain(string edit, Action<Recording> change)
        {
            Recording rec = Flight(Jeb, Bill);
            var cache = new RecordingCrewNameCache();
            Assert.Equal(Fresh(rec), cache.Get(rec));
            change(rec);
            Assert.Equal(Fresh(rec), cache.Get(rec));
            AssertCounts(cache, reused: 0, read: 2);
            Assert.Equal(Fresh(rec), cache.Get(rec));
            AssertCounts(cache, reused: 1, read: 0);
            output.WriteLine(edit + ": " + string.Join(", ", Fresh(rec)));
        }

        [Fact]
        public void RandomEdits_NeverLeaveAStaleAnswer()
        {
            var random = new Random(20261218);
            string[] names = { Jeb, Bill, StandIn, "Valentina Kerman", "" };
            int reusedTotal = 0;
            for (int trial = 0; trial < 300; trial++)
            {
                Recording rec = Flight(names[random.Next(3)]);
                var cache = new RecordingCrewNameCache();
                for (int step = 0; step < 12; step++)
                {
                    Assert.Equal(Fresh(rec), cache.Get(rec));
                    ConfigNode snapshot = rec.GhostVisualSnapshot ?? rec.VesselSnapshot;
                    ConfigNode[] parts = snapshot.GetNodes("PART");
                    ConfigNode part = parts.Length == 0 ? snapshot.AddNode("PART") : parts[random.Next(parts.Length)];
                    string name = names[random.Next(names.Length)];
                    switch (random.Next(9))
                    {
                        case 0: part.AddValue("crew", name); break;
                        case 1: part.RemoveValues("crew"); break;
                        case 2: part.SetValue("crew", name); break;
                        case 3: snapshot.AddNode("PART").AddValue("crew", name); break;
                        case 4: if (parts.Length > 0) snapshot.RemoveNode(part); break;
                        case 5:
                            SeatStandIn(snapshot, names[random.Next(3)], name == "" ? StandIn : name);
                            break;
                        case 6: part.SetValue("name", "part" + step); break;
                        case 7: rec.EvaCrewName = name; break;
                        default: break;
                    }
                }
                Assert.Equal(Fresh(rec), cache.Get(rec));
                int reused, read;
                cache.TakeCounts(out reused, out read);
                reusedTotal += reused;
            }
            // The cache answered some of them (the no-op and non-crew steps).
            Assert.True(reusedTotal > 0);
        }

        // ---- whole careers ----

        private static string Digest(IEnumerable<string> lines)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", lines))));
        }

        private static readonly Regex CacheCounts = new Regex(@" crewNamesReused=\d+ crewNamesRead=\d+");

        /// <summary>Recalculates the career at every row clock, the cache on or off, and keeps a
        /// digest of the kerbals module's state and of every log line after each one, and of
        /// the whole career state after the last (the crew names reach the rest of the career
        /// only through the kerbals module, and a whole state per frame is too slow here).</summary>
        private static List<string> Walk(Action career, bool cache, Action<int> beforeFrame = null)
        {
            CareerSaveFixture.Reset();
            career();
            LedgerOrchestrator.Initialize();
            LedgerOrchestrator.Kerbals.CrewNameCacheEnabled = cache;
            List<double> clocks = FlightClockRun.ClocksOverTheLedger();
            var run = new FlightClockRun { PassCrewRows = false, ReleaseHolds = false };
            var digests = new List<string>();
            var lines = new List<string>();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            ParsekLog.TestSinkForTesting = line => lines.Add(CacheCounts.Replace(RecalculationTimingText.Strip(line), ""));
            run.LoadAt(clocks[0]);
            for (int i = 1; i < clocks.Count; i++)
            {
                beforeFrame?.Invoke(i);
                lines.Clear();
                ParsekLog.ResetRateLimitsForTesting();
                int recalculated = run.Recalculated.Count;
                run.Frame(clocks[i]);
                // A frame that reached no row walked nothing.
                if (run.Recalculated.Count == recalculated)
                    continue;
                digests.Add(Digest(CareerStateDump.CaptureKerbals().Where(l => !l.Contains("CrewNameCache")))
                    + " " + Digest(lines));
            }
            digests.Add(Digest(run.Career().Where(l => !l.Contains("CrewNameCache"))));
            ParsekLog.TestSinkForTesting = null;
            return digests;
        }

        private void SameBothWays(string label, Action career, Action<int> beforeFrame = null)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            List<string> off = Walk(career, cache: false, beforeFrame: beforeFrame);
            List<string> on = Walk(career, cache: true, beforeFrame: beforeFrame);
            Assert.Equal(off.Count, on.Count);
            for (int i = 0; i < off.Count; i++)
                Assert.True(off[i] == on[i], label + ": the career differs at frame " + i);
            output.WriteLine(label + ": " + on.Count + " frames, rows=" + Ledger.Actions.Count
                + " recordings=" + RecordingStore.CommittedRecordings.Count
                + " seconds=" + watch.Elapsed.TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
        }

        [Theory]
        [InlineData("C1Career")]
        [InlineData("C2Career")]
        [InlineData("C2CareerPostFix")]
        public void ACommittedCareer_IsTheSameWithTheCache_AtEveryRow(string fixture)
        {
            string save = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "Fixtures", fixture));
            SameBothWays(fixture, () => CareerSaveFixture.Load(save));
        }

        [Fact]
        public void ASyntheticCareer_WithCrewSwappedInPlaceBetweenRows_IsTheSameWithTheCache()
        {
            // Every few frames a stand-in takes a seat in one recording's snapshot, in place, as
            // the spawn and flight crew swaps do; the next walk must read the new names.
            Action<int> swap = frame =>
            {
                if (frame % 7 != 3) return;
                Recording rec = RecordingStore.CommittedRecordings[(frame * 5) % RecordingStore.CommittedRecordings.Count];
                ConfigNode snapshot = rec.GhostVisualSnapshot ?? rec.VesselSnapshot;
                List<string> crew = CrewReservationManager.ExtractCrewFromSnapshot(snapshot);
                if (crew.Count > 0)
                    SeatStandIn(snapshot, crew[0], "Stand-in " + frame + " Kerman");
            };
            SameBothWays("synthetic", () => LedgerCrossingScaleProbe.BuildCareer(40), swap);

            // The swaps reached the walk: a stand-in's name is in the recordings' crew it read.
            List<string> state = CareerStateDump.Capture();
            Assert.Contains(state, l => l.Contains("rawRecordingCrew") && l.Contains("Stand-in "));
        }

        // ---- the walk's lines ----

        [Fact]
        public void RowsExtendingAReservation_AreOneLinePerKerbal_WithTheMergedHold()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            LedgerCrossingScaleProbe.BuildCareer(6);
            var module = new KerbalsModule();
            List<GameAction> rows = Ledger.Actions.ToList();
            module.PrePass(rows, 100000.0);
            foreach (GameAction row in rows)
                module.ProcessAction(row);
            module.PostWalk();

            // Six flights over the probe's crew rotation: each kerbal flies once, no extension.
            Assert.DoesNotContain(lines, l => l.Contains("Reservation extended"));
            Assert.Contains(lines, l => l.Contains("PrePass summary") && l.Contains("crewNamesRead=6"));

            CareerSaveFixture.Reset();
            lines.Clear();
            ParsekLog.TestSinkForTesting = lines.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            LedgerCrossingScaleProbe.BuildCareer(60);
            module = new KerbalsModule();
            rows = Ledger.Actions.ToList();
            for (int pass = 0; pass < 2; pass++)
            {
                lines.Clear();
                module.Reset();
                module.PrePass(rows, 100000.0);
                foreach (GameAction row in rows)
                    module.ProcessAction(row);
                module.PostWalk();
            }

            // 60 flights over 24 kerbals: 36 rows extend a hold, one line per kerbal they reach.
            List<string> extended = lines.Where(l => l.Contains("[KerbalsModule] Reservation extended: ")).ToList();
            Assert.Equal(24, extended.Count);
            Assert.Equal(36, extended.Sum(l => int.Parse(Regex.Match(l, @" rows=(\d+)$").Groups[1].Value)));
            string kerbal0 = LedgerCrossingScaleProbe.KerbalName(0);
            double lastEnd = 1000.0 + 48 * 600.0 + 450.0;
            Assert.Contains(extended, l => l.EndsWith(
                "Reservation extended: '" + kerbal0 + "' endUT->" + lastEnd.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
                + " (permanent=False) rows=2", StringComparison.Ordinal));
            // The second walk read no snapshot again.
            Assert.Contains(lines, l => l.Contains("PrePass summary") && l.Contains("crewNamesReused=60 crewNamesRead=0"));
        }

        [Fact]
        public void WritesVerbose_IsFalseUnderASuppressScope_AndWithVerboseOff()
        {
            ParsekLog.TestSinkForTesting = line => { };
            ParsekLog.VerboseOverrideForTesting = true;
            Assert.True(ParsekLog.WritesVerbose);
            using (ParsekLog.SuppressScope())
                Assert.False(ParsekLog.WritesVerbose);
            Assert.True(ParsekLog.WritesVerbose);
            ParsekLog.VerboseOverrideForTesting = false;
            Assert.False(ParsekLog.WritesVerbose);
        }
    }
}
