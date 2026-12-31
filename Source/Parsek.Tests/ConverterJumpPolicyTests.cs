using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a Parsek time jump is for drills, refineries and labs: working time for a ship that was
    /// there before it, nothing for one put back in it or after it (owner rulings 2026-12-29 and
    /// 2026-10-17, todo DESIGN-REVIEW-2026-12-23 item 2).
    /// </summary>
    [Collection("Sequential")]
    public class ConverterJumpPolicyTests : IDisposable
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        public ConverterJumpPolicyTests()
        {
            ParsekLog.TestSinkForTesting = line => { };
        }

        public void Dispose()
        {
            ConverterJumpPolicy.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static List<KeyValuePair<double, double>> Spans(params double[] prePost)
        {
            var list = new List<KeyValuePair<double, double>>();
            for (int i = 0; i + 1 < prePost.Length; i += 2)
                list.Add(new KeyValuePair<double, double>(prePost[i], prePost[i + 1]));
            return list;
        }

        // A vessel that spawns after a jump crossed its recording end arrives with its end
        // snapshot (owner ruling 2026-10-17, MINE-9: the rover came up with 4.3 Ore it never mined).

        [Fact]
        public void SpawnSnapshot_EndInsideTheJump_ArrivesAtTheJumpTarget()
        {
            // MINE-9: recorded end 1829.9, TimeJump 60 -> 5500, spawn at 5500.
            var outcome = ConverterJumpPolicy.ComputeSpawnSnapshotTimestamp(
                1829.9, Spans(60.0, 5500.0), currentUT: 5500.0, out double newTime);

            Assert.Equal(ConverterJumpPolicy.ShiftOutcome.Shifted, outcome);
            Assert.Equal(5500.0, newTime, 6);
        }

        [Fact]
        public void SpawnSnapshot_EndBeforeTheJump_KeepsTheTimeThatReallyPassed()
        {
            // End 1000, played on to 2000, jumped 2000 -> 9000, spawned later at 9100:
            // 1000 s before the jump and 100 s after it are real; 7000 s are removed.
            var outcome = ConverterJumpPolicy.ComputeSpawnSnapshotTimestamp(
                1000.0, Spans(2000.0, 9000.0), currentUT: 9100.0, out double newTime);

            Assert.Equal(ConverterJumpPolicy.ShiftOutcome.Shifted, outcome);
            Assert.Equal(8000.0, newTime, 6);
            Assert.Equal(1100.0, 9100.0 - newTime, 6);
        }

        [Fact]
        public void SpawnSnapshot_SeveralJumps_RemovesEachJumpedPartAfterTheClock()
        {
            var outcome = ConverterJumpPolicy.ComputeSpawnSnapshotTimestamp(
                1500.0, Spans(100.0, 1000.0, 1200.0, 3000.0, 3500.0, 6000.0), currentUT: 6000.0,
                out double newTime);

            Assert.Equal(ConverterJumpPolicy.ShiftOutcome.Shifted, outcome);
            // 1500..3000 and 3500..6000 removed; 3000..3500 really passed.
            Assert.Equal(5500.0, newTime, 6);
        }

        [Fact]
        public void SpawnSnapshot_TakenAfterTheJump_OrNoJump_OrNeverRan_IsUntouched()
        {
            Assert.Equal(ConverterJumpPolicy.ShiftOutcome.NoJump,
                ConverterJumpPolicy.ComputeSpawnSnapshotTimestamp(
                    6000.0, Spans(60.0, 5500.0), currentUT: 6100.0, out double after));
            Assert.Equal(6000.0, after);
            Assert.Equal(ConverterJumpPolicy.ShiftOutcome.NoJump,
                ConverterJumpPolicy.ComputeSpawnSnapshotTimestamp(
                    1829.9, Spans(), currentUT: 1830.0, out double none));
            Assert.Equal(1829.9, none);
            Assert.Equal(ConverterJumpPolicy.ShiftOutcome.NeverRan,
                ConverterJumpPolicy.ComputeSpawnSnapshotTimestamp(
                    0.0, Spans(60.0, 5500.0), currentUT: 5500.0, out double never));
            Assert.Equal(0.0, never);
        }

        [Fact]
        public void SpawnSnapshot_SpanFromAFutureTheClockLeft_IsIgnored()
        {
            // Jumped 60 -> 5500, then a rewind took the clock back to 30; a spawn at 1830
            // during normal play must not lose the abandoned jump.
            var outcome = ConverterJumpPolicy.ComputeSpawnSnapshotTimestamp(
                1829.9, Spans(60.0, 5500.0), currentUT: 1830.0, out double newTime);

            Assert.Equal(ConverterJumpPolicy.ShiftOutcome.NoJump, outcome);
            Assert.Equal(1829.9, newTime);
        }

        [Fact]
        public void SpawnSnapshotModules_ShiftsOnlyConverterClocks()
        {
            var vessel = new ConfigNode("VESSEL");
            var drill = vessel.AddNode("PART");
            var harvester = drill.AddNode("MODULE");
            harvester.AddValue("name", "ModuleResourceHarvester");
            harvester.AddValue("lastUpdateTime", "1829.9");
            var anim = drill.AddNode("MODULE");
            anim.AddValue("name", "ModuleAnimationGroup");
            anim.AddValue("lastUpdateTime", "1829.9");
            var isru = vessel.AddNode("PART").AddNode("MODULE");
            isru.AddValue("name", "ModuleResourceConverter");
            isru.AddValue("lastUpdateTime", "1829.9");

            int shifted = ConverterJumpPolicy.ShiftSpawnSnapshotModules(
                vessel, Spans(60.0, 5500.0), 5500.0, 1829.9,
                n => n == "ModuleResourceHarvester" || n == "ModuleResourceConverter",
                out double maxRemoved);

            Assert.Equal(2, shifted);
            Assert.Equal(3670.1, maxRemoved, 6);
            Assert.Equal(5500.0, double.Parse(harvester.GetValue("lastUpdateTime"), ic), 6);
            Assert.Equal(5500.0, double.Parse(isru.GetValue("lastUpdateTime"), ic), 6);
            Assert.Equal("1829.9", anim.GetValue("lastUpdateTime"));
        }

        [Fact]
        public void JumpedSpans_AreNotedCappedAndCleared()
        {
            ConverterJumpPolicy.ResetForTesting();
            ConverterJumpPolicy.NoteJumpedSpan(60.0, 5500.0);
            ConverterJumpPolicy.NoteJumpedSpan(5500.0, 5500.0); // not a jump
            Assert.Equal(1, ConverterJumpPolicy.JumpedSpanCount);
            for (int i = 0; i < ConverterJumpPolicy.MaxJumpedSpans + 5; i++)
                ConverterJumpPolicy.NoteJumpedSpan(10000.0 + i * 10, 10005.0 + i * 10);
            Assert.Equal(ConverterJumpPolicy.MaxJumpedSpans, ConverterJumpPolicy.JumpedSpanCount);
            ConverterJumpPolicy.ClearJumpedSpans("test");
            Assert.Equal(0, ConverterJumpPolicy.JumpedSpanCount);
        }

        // A ship out of range last ran its drill at 400 and its recording ended at 1000 (600 s it still
        // owed then). Put back by a jump 1000 -> 51000 it owes those 600 s and nothing of the jump;
        // a jump inside the recording (500 -> 700) was working time for it.
        [Theory]
        [InlineData(1000.0, 51000.0, 1000.0, 600.0)]
        [InlineData(900.0, 51000.0, 1000.0, 600.0)]
        [InlineData(500.0, 700.0, 1000.0, 50600.0)]
        public void SpawnSnapshot_KeepsWhatTheShipOwedWhenItsRecordingEnded(
            double pre, double post, double recordedUntil, double owed)
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode drill = vessel.AddNode("PART").AddNode("MODULE");
            drill.AddValue("name", "ModuleResourceHarvester");
            drill.AddValue("lastUpdateTime", "400");

            ConverterJumpPolicy.ShiftSpawnSnapshotModules(
                vessel, Spans(pre, post), 51000.0, recordedUntil, name => true, out _);

            Assert.Equal(owed, 51000.0 - double.Parse(drill.GetValue("lastUpdateTime"), ic), 6);
        }

        // Mods whose labs keep a clock of their own (todo NEOS-LAB-WORKS-THROUGH-A-JUMP).

        private static bool NoConverter(string name) => false;

        [Fact]
        public void SpawnSnapshot_OrbitalMaterialScienceLab_GetsNoWorkForTheJump()
        {
            var vessel = new ConfigNode("VESSEL");
            var part = vessel.AddNode("PART");
            var lab = part.AddNode("MODULE");
            lab.AddValue("name", "MSL_Module");
            lab.AddValue("last_active", "1829.9");
            var other = part.AddNode("MODULE");
            other.AddValue("name", "SomeModdedTimer");
            other.AddValue("last_active", "1829.9");

            int shifted = ConverterJumpPolicy.ShiftSpawnSnapshotModules(
                vessel, Spans(60.0, 5500.0), 5500.0, 1829.9, NoConverter, out double maxRemoved);

            Assert.Equal(1, shifted);
            Assert.Equal(3670.1, maxRemoved, 6);
            Assert.Equal(5500.0, double.Parse(lab.GetValue("last_active"), ic), 6);
            Assert.Equal("1829.9", other.GetValue("last_active"));
        }

#pragma warning disable CS0649, CS0414, IDE0044, IDE0052
        // The shape of NE_Science.Lab: the clock is text, the work owed a private field of the base.
        private abstract class Lab
        {
            public string last_active = "0";
            private double owed_time = 0;
            internal double Owed => owed_time;
        }

        private sealed class MPL_Module : Lab { }
        private sealed class MSL_Module : Lab { }
        private sealed class MEP_Module : Lab { }
        private sealed class Kemini_Module : Lab { }
        private sealed class KEES_Lab : Lab { }
        private sealed class SomeOtherLab : Lab { }
        private sealed class WBIOmniConverter { public string last_active = "900"; }
#pragma warning restore CS0649, CS0414, IDE0044, IDE0052

        public static IEnumerable<object[]> LabModules()
        {
            yield return new object[] { new MPL_Module() };
            yield return new object[] { new MSL_Module() };
            yield return new object[] { new MEP_Module() };
            yield return new object[] { new Kemini_Module() };
            yield return new object[] { new KEES_Lab() };
        }

        // catches: a loaded lab of this mod gets nothing for a jump, because it counts fixed updates.
        [Theory]
        [MemberData(nameof(LabModules))]
        public void LoadedOrbitalMaterialScienceLab_AtWork_OwesTheJump(object module)
        {
            var lab = (Lab)module;
            lab.last_active = "900.5";

            Assert.True(ConverterJumpPolicy.OweJumpToLoadedLab(lab, 50000.0));
            Assert.True(ConverterJumpPolicy.OweJumpToLoadedLab(lab, 100.0));

            Assert.Equal(50100.0, lab.Owed);
            Assert.Equal("900.5", lab.last_active);
        }

        [Fact]
        public void LoadedLab_RestingGarbledOrUnknown_OwesNothing()
        {
            var resting = new MPL_Module();
            var garbled = new MPL_Module { last_active = "never" };
            var other = new SomeOtherLab { last_active = "900.5" };
            var working = new MPL_Module { last_active = "900.5" };

            Assert.False(ConverterJumpPolicy.OweJumpToLoadedLab(resting, 50000.0));
            Assert.False(ConverterJumpPolicy.OweJumpToLoadedLab(garbled, 50000.0));
            Assert.False(ConverterJumpPolicy.OweJumpToLoadedLab(other, 50000.0));
            Assert.False(ConverterJumpPolicy.OweJumpToLoadedLab(working, 0.0));
            Assert.False(ConverterJumpPolicy.OweJumpToLoadedLab(new WBIOmniConverter(), 50000.0));
            Assert.False(ConverterJumpPolicy.OweJumpToLoadedLab(null, 50000.0));

            Assert.Equal(0.0, resting.Owed + garbled.Owed + other.Owed + working.Owed);
        }

        // catches: a ship that was in the world until now, taken out and set back as it was, losing
        // the work of an earlier jump.
        [Theory]
        [InlineData("Recording/ChainTipStaleVessel.cs")]
        [InlineData("Ghost/VesselGhoster.cs")]
        public void AShipSetBackAsItWas_KeepsItsClocks(string file)
        {
            string code = SourceScanText.StripCSharpComments(
                System.IO.File.ReadAllText(FindParsekSourceFile(file)));
            Assert.Contains("stayedInWorld: true", code);
        }

        [Fact]
        public void BothJumpEntryPoints_ApplyThePolicy_AndExecuteJumpSpawnsNothing()
        {
            string raw = System.IO.File.ReadAllText(FindParsekSourceFile("Controllers/TimeJumpManager.cs"))
                .Replace("\r\n", "\n");
            string code = SourceScanText.StripCSharpComments(raw);

            string epochShift = MethodBody(code, "internal static void ExecuteJump(");
            string forward = MethodBody(code, "internal static void ExecuteForwardJump(");

            int epochApply = epochShift.IndexOf("ConverterJumpPolicy.Apply(", StringComparison.Ordinal);
            int epochClock = epochShift.IndexOf("Planetarium.SetUniversalTime(", StringComparison.Ordinal);
            int epochShiftApply = epochShift.IndexOf("ApplyEpochShifts(", StringComparison.Ordinal);
            Assert.True(epochApply > 0, "ExecuteJump (Real Spawn Control warp) must apply the converter policy");
            Assert.True(epochClock >= 0 && epochApply > epochClock, "the policy runs after the clock moves");
            Assert.True(epochApply < epochShiftApply, "the policy runs before the epoch shift");
            Assert.True(epochShift.IndexOf("SpawnAtChainTip(", StringComparison.Ordinal) < 0,
                "ExecuteJump spawns nothing itself: the playback loop owns end spawns");

            int fwdApply = forward.IndexOf("ConverterJumpPolicy.Apply(", StringComparison.Ordinal);
            int fwdClock = forward.IndexOf("Planetarium.SetUniversalTime(", StringComparison.Ordinal);
            Assert.True(fwdClock >= 0 && fwdApply > fwdClock, "ExecuteForwardJump must apply the converter policy after the clock moves");
        }

        // catches: the drills of a ship put back a moment ago staying off over the jump. Every jump
        // entry point runs Apply right after the clock moves, so the call belongs there.
        [Fact]
        public void EveryJump_StartsTheDrillsOfAShipJustPutBack()
        {
            string code = SourceScanText.StripCSharpComments(System.IO.File.ReadAllText(
                FindParsekSourceFile("Controllers/ConverterJumpPolicy.cs")).Replace("\r\n", "\n"));
            Assert.Contains("SpawnedHarvesterRestore.CarryThroughJump();",
                MethodBody(code, "internal static void Apply("));
        }

        private static string MethodBody(string code, string signature)
        {
            int start = code.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signature);
            int open = code.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}' && --depth == 0)
                    return code.Substring(open, i - open + 1);
            }
            return code.Substring(open);
        }

        private static string FindParsekSourceFile(string fileName)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 8; i++)
            {
                string candidate = System.IO.Path.Combine(dir, "Source", "Parsek", fileName);
                if (System.IO.File.Exists(candidate))
                    return candidate;
                var parent = System.IO.Directory.GetParent(dir);
                if (parent == null) break;
                dir = parent.FullName;
            }
            throw new System.IO.FileNotFoundException(fileName);
        }
    }
}
