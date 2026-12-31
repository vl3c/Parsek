using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S2-G1 (recorder design 12.9.6): a ship other flights damaged is put back without the parts
    /// it lost, from a stored snapshot that stays whole.
    /// </summary>
    [Collection("Sequential")]
    public class ShipDamageSpawnCopyTests : IDisposable
    {
        private const double EndUT = 100.0;
        private readonly List<string> logLines = new List<string>();

        public ShipDamageSpawnCopyTests()
        {
            Reset();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
        }

        private static Recording RoverRecording()
        {
            return new Recording
            {
                RecordingId = "rec-rover", VesselName = "Mining Rover RC", TreeId = "tree-rover",
                ExplicitStartUT = 0.0, ExplicitEndUT = EndUT, TerminalStateValue = TerminalState.Landed,
                VesselSnapshot = SnapshotPartRemovalTests.Rover(),
            };
        }

        private static void Hit(double ut, params uint[] lostParts)
        {
            Ledger.AddAction(new GameAction
            {
                UT = ut, Type = GameActionType.VesselDamaged, RecordingId = "rec-lander",
                LostRecordingId = "rec-rover", LostPartUids = new List<uint>(lostParts),
            });
        }

        private IEnumerable<string> DamageLines() => logLines.Where(l => l.Contains("[ShipDamage]"));

        private static int Apply(ConfigNode copy, Recording rec, Func<uint, uint> originalUid, params uint[] lost)
            => ShipDamage.ApplyToSpawnCopy(copy, rec, new HashSet<uint>(lost), originalUid, 150.0, "test");

        [Fact]
        public void OnlyTheHitsAfterTheEndAndUpToNow_TakePartsOut()
        {
            Recording rec = RoverRecording();
            string stored = rec.VesselSnapshot.ToString();
            Hit(50.0, SnapshotPartRemovalTests.TankUid);
            Hit(EndUT, SnapshotPartRemovalTests.TankUid);
            Hit(150.0, SnapshotPartRemovalTests.DrillUid);
            Hit(200.0, SnapshotPartRemovalTests.AdapterUid);
            Hit(400.0, SnapshotPartRemovalTests.TankUid);
            ConfigNode copy = rec.VesselSnapshot.CreateCopy();

            Assert.Equal(2, ShipDamage.ApplyToSpawnCopy(copy, rec, 200.0, "test"));

            Assert.Equal(SnapshotPartRemovalTests.RoverParts - 2, copy.GetNodes("PART").Length);
            Assert.Null(SnapshotPartRemovalTests.PartOf(copy, SnapshotPartRemovalTests.DrillUid));
            Assert.Null(SnapshotPartRemovalTests.PartOf(copy, SnapshotPartRemovalTests.AdapterUid));
            Assert.Equal(stored, rec.VesselSnapshot.ToString());
            string line = Assert.Single(DamageLines());
            Assert.Contains("Damage applied: rec=rec-rover vessel=\"Mining Rover RC\" removed=2 of=27 hitUT=", line);
            Assert.Contains("context=test", line);
        }

        [Fact]
        public void AShipWithoutDamage_StaysWhole_AndSaysNothing()
        {
            Recording rec = RoverRecording();
            string stored = rec.VesselSnapshot.ToString();

            Assert.Equal(0, ShipDamage.ApplyToSpawnCopy(rec.VesselSnapshot, rec, 1000.0, "test"));
            Assert.Equal(0, ShipDamage.ApplyToSpawnCopy(null, rec, 1000.0, "test"));

            Assert.Equal(stored, rec.VesselSnapshot.ToString());
            Assert.Empty(DamageLines());
        }

        // The snapshot of a ship flown on after Parsek put it back carries that spawn's ids.
        [Fact]
        public void APart_IsMatchedByTheIdItWasLaunchedWith()
        {
            Recording rec = RoverRecording();

            int removed = Apply(rec.VesselSnapshot, rec,
                uid => uid == SnapshotPartRemovalTests.AdapterUid ? 900001u : uid, 900001u);

            Assert.Equal(1, removed);
            Assert.Null(SnapshotPartRemovalTests.PartOf(rec.VesselSnapshot, SnapshotPartRemovalTests.AdapterUid));
        }

        [Fact]
        public void DamageThatCannotBeTakenOut_KeepsTheWholeShip_AndWarns()
        {
            Recording rec = RoverRecording();
            string stored = rec.VesselSnapshot.ToString();

            Assert.Equal(0, Apply(rec.VesselSnapshot, rec, uid => uid,
                SnapshotPartRemovalTests.RootUid, SnapshotPartRemovalTests.AdapterUid));

            Assert.Equal(stored, rec.VesselSnapshot.ToString());
            string line = Assert.Single(DamageLines());
            Assert.Contains("[WARN]", line);
            Assert.Contains("reason=root-part-lost", line);
        }

        [Fact]
        public void DamageThatNamesNoPartOfTheSnapshot_SaysSo()
        {
            Recording rec = RoverRecording();
            Assert.Equal(0, Apply(rec.VesselSnapshot, rec, uid => uid, 5u));
            Assert.Contains("Damage names no part of the snapshot", Assert.Single(DamageLines()));
        }

        [Fact]
        public void TheSnapshotAGuardReads_IsTheDamagedOne_AndTheStoredOneStaysWhole()
        {
            Recording rec = RoverRecording();
            Assert.Same(rec.VesselSnapshot, ShipDamage.SnapshotAfterDamage(rec.VesselSnapshot, rec));

            Hit(150.0, SnapshotPartRemovalTests.TankUid);
            ConfigNode damaged = ShipDamage.SnapshotAfterDamage(rec.VesselSnapshot, rec);

            Assert.Equal(SnapshotPartRemovalTests.RoverParts - 9, damaged.GetNodes("PART").Length);
            Assert.Equal(SnapshotPartRemovalTests.RoverParts, rec.VesselSnapshot.GetNodes("PART").Length);
            Assert.Empty(DamageLines());
        }

        /// <summary>
        /// The end spawns that take their copy through ChainTipRouteCargo.ApplyToSpawnCopy (pinned by
        /// ChainTipRouteCargoTests) take the damage out right after it: before the crew is seated and
        /// long before the part ids are regenerated.
        /// </summary>
        [Fact]
        public void EveryEndSpawnCopy_TakesTheDamageOutRightAfterTheRouteCargo()
        {
            const string Cargo = "ChainTipRouteCargo.ApplyToSpawnCopy(";
            var pair = new Regex(@"ChainTipRouteCargo\.ApplyToSpawnCopy\(\s*(\w+)\s*,[^;]*;\s*"
                + @"ShipDamage\.ApplyToSpawnCopy\(\s*\1\s*,[^;]*;");
            int sites = 0;
            string source = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            foreach (string file in Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories))
            {
                if (!SourceTextCache.ReadAllText(file).Contains(Cargo)) continue;
                string code = SourceScanText.ReadCode(file);
                int calls = Regex.Matches(code, Regex.Escape(Cargo)).Count;
                Assert.True(calls == pair.Matches(code).Count,
                    Path.GetFileName(file) + ": a spawn copy keeps the parts the ship lost");
                sites += calls;
            }
            Assert.Equal(3, sites);
        }
    }
}
