using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The parts a ghost build leaves out because its recording lost them before its first
    /// instant (<see cref="GhostGoneParts"/>, todo GHOST-BUILD-GONE-PARTS). A part left out
    /// wrongly is a ghost with a missing part, so every keep rule has a cell that fails when the
    /// rule is dropped, and a sweep replays every committed fixture recording over a full build
    /// and over the reduced one and compares what is drawn and heard at every event.
    /// </summary>
    [Collection("Sequential")]
    public class GhostGonePartsTests : IDisposable
    {
        private const double T0 = 1000.0;
        private readonly List<string> logLines = new List<string>();
        private readonly ITestOutputHelper output;

        public GhostGonePartsTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ a small staged ship
        // 0 pod(1) - 1 decoupler(2) - 2 tank(3) - 3 engine(4); 4 strut on the pod(5)

        private static ConfigNode Ship(params (uint pid, int parent)[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach ((uint pid, int parent) in parts)
            {
                ConfigNode p = vessel.AddNode("PART");
                p.AddValue("name", "part" + pid.ToString(CultureInfo.InvariantCulture));
                p.AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
                p.AddValue("parent", parent.ToString(CultureInfo.InvariantCulture));
            }
            return vessel;
        }

        private static ConfigNode StagedShip() => Ship((1, 0), (2, 0), (3, 1), (4, 2), (5, 0));

        private static PartEvent Ev(double ut, uint pid, PartEventType type, float value = 0f, string name = "part")
            => new PartEvent { ut = ut, partPersistentId = pid, eventType = type, partName = name, value = value };

        private static Recording Rec(ConfigNode ship, params PartEvent[] events)
        {
            var rec = new Recording
            {
                RecordingId = "gone-parts-test",
                VesselName = "Gone Parts",
                GhostVisualSnapshot = ship,
                ExplicitStartUT = T0,
                ExplicitEndUT = T0 + 100.0,
            };
            rec.PartEvents.AddRange(events);
            return rec;
        }

        private static GhostGoneParts.Plan Resolve(Recording rec)
            => GhostVisualBuilder.ResolvePartsGoneAtStart(rec, rec.GhostVisualSnapshot, rec.GhostVisualSnapshot.GetNodes("PART"));

        private static string Skipped(GhostGoneParts.Plan plan)
            => plan.skip == null ? "" : string.Join(",", plan.skip.Select((s, i) => s ? i.ToString(CultureInfo.InvariantCulture) : null)
                .Where(s => s != null));

        private static readonly PartEvent Shutdown = Ev(T0, 4, PartEventType.EngineShutdown);

        // ------------------------------------------------------------------ what is left out

        [Fact]
        public void DecoupledAtStart_LeavesOutItsWholeSubtree()
        {
            GhostGoneParts.Plan plan = Resolve(Rec(StagedShip(), Ev(T0, 2, PartEventType.Decoupled), Shutdown));
            Assert.Equal("1,2,3", Skipped(plan));
            Assert.Equal(3, plan.skipped);
            Assert.Equal(0, plan.keptGone);
            Assert.Equal(GhostGoneParts.ReasonSkipping, plan.reason);
        }

        [Theory]
        [InlineData(PartEventType.Destroyed)]
        [InlineData(PartEventType.ParachuteDestroyed)]
        public void DestroyedAtStart_LeavesOutThatPartAlone(PartEventType type)
        {
            Assert.Equal("4", Skipped(Resolve(Rec(StagedShip(), Ev(T0, 5, type), Shutdown))));
            // The tank's engine stays on the ship, so the tank is built (and hidden) as before.
            GhostGoneParts.Plan tank = Resolve(Rec(StagedShip(), Ev(T0, 3, type), Shutdown));
            Assert.Null(tank.skip);
            Assert.Equal(1, tank.keptGone);
            Assert.Equal(GhostGoneParts.ReasonAllKept, tank.reason);
        }

        [Fact]
        public void SeedsThatOnlyPoseAGonePart_DoNotKeepIt()
        {
            GhostGoneParts.Plan plan = Resolve(Rec(StagedShip(),
                Ev(T0, 4, PartEventType.ShroudJettisoned), Ev(T0, 2, PartEventType.Decoupled),
                Ev(T0, 3, PartEventType.FairingJettisoned), Shutdown,
                Ev(T0, 3, PartEventType.DeployableExtended), Ev(T0, 2, PartEventType.GearRetracted),
                Ev(T0, 2, PartEventType.CargoBayOpened)));
            Assert.Equal("1,2,3", Skipped(plan));
        }

        // ------------------------------------------------------------------ what is still built

        [Fact]
        public void RemovalAfterTheStart_IsBuilt()
        {
            GhostGoneParts.Plan plan = Resolve(Rec(StagedShip(), Shutdown, Ev(T0 + 1e-6, 2, PartEventType.Decoupled)));
            Assert.Null(plan.skip);
            Assert.Equal(GhostGoneParts.ReasonNoRemoval, plan.reason);
        }

        [Fact]
        public void RemovalBehindALaterEvent_IsBuilt()
        {
            // The replay walks the list in order and stops at the first later event.
            Assert.Null(Resolve(Rec(StagedShip(),
                Ev(T0 + 5.0, 4, PartEventType.EngineShutdown), Ev(T0, 2, PartEventType.Decoupled))).skip);
        }

        [Theory]
        [InlineData(PartEventType.ShroudJettisoned)]
        [InlineData(PartEventType.FairingJettisoned)]
        [InlineData(PartEventType.InventoryPartRemoved)]
        [InlineData(PartEventType.ParachuteCut)]
        [InlineData(PartEventType.Undocked)]
        public void EventsThatDoNotRemoveThePart_BuildEverything(PartEventType type)
            => Assert.Equal(GhostGoneParts.ReasonNoRemoval, Resolve(Rec(StagedShip(), Ev(T0, 5, type), Shutdown)).reason);

        [Theory]
        [InlineData(PartEventType.InventoryPartPlaced)]
        [InlineData(PartEventType.InventoryPartRemoved)]
        [InlineData(PartEventType.Docked)]
        [InlineData(PartEventType.Destroyed)]
        [InlineData(PartEventType.EngineShutdown)]
        public void AnyLaterEventOnAGonePart_BuildsItAndItsAncestors(PartEventType type)
        {
            // The engine below still is left out; the decoupler above is kept for the tank.
            GhostGoneParts.Plan plan = Resolve(Rec(StagedShip(), Ev(T0, 2, PartEventType.Decoupled), Shutdown,
                Ev(T0 + 10.0, 3, type)));
            Assert.Equal("3", Skipped(plan));
            Assert.Equal(2, plan.keptGone);
        }

        [Theory]
        [InlineData(PartEventType.EngineIgnited)]
        [InlineData(PartEventType.EngineThrottle)]
        [InlineData(PartEventType.RCSActivated)]
        [InlineData(PartEventType.ParachuteDeployed)]
        [InlineData(PartEventType.InventoryPartPlaced)]
        [InlineData(PartEventType.LightOn)]
        [InlineData(PartEventType.RoboticMotionStopped)]
        public void ASeedWithAnEffectOfItsOwn_KeepsThePart(PartEventType type)
        {
            // Today an ignition seed after the decouple seed still starts that engine's sound
            // (it plays from the camera pivot, not from the hidden part).
            GhostGoneParts.Plan plan = Resolve(Rec(StagedShip(), Ev(T0, 2, PartEventType.Decoupled), Shutdown,
                Ev(T0, 4, type, 1f)));
            Assert.Null(plan.skip);
            Assert.Equal(3, plan.keptGone);
        }

        [Fact]
        public void DuplicatePersistentId_BuildsEverything()
        {
            GhostGoneParts.Plan plan = Resolve(Rec(Ship((1, 0), (2, 0), (3, 1), (3, 0)),
                Ev(T0, 2, PartEventType.Decoupled), Shutdown));
            Assert.Null(plan.skip);
            Assert.Equal(GhostGoneParts.ReasonDuplicatePid, plan.reason);
        }

        [Fact]
        public void PartWithoutAnId_IsBuiltWithItsAncestors()
        {
            // Part index 2 hangs on the dropped decoupler but has no id, so today nothing hides it.
            GhostGoneParts.Plan plan = Resolve(Rec(Ship((1, 0), (2, 0), (0, 1), (4, 1)),
                Ev(T0, 2, PartEventType.Decoupled), Shutdown));
            Assert.Equal("3", Skipped(plan));
        }

        [Fact]
        public void NoEngineEventAtAll_BuildsEverything()
        {
            GhostGoneParts.Plan plan = Resolve(Rec(StagedShip(), Ev(T0, 2, PartEventType.Decoupled)));
            Assert.Null(plan.skip);
            Assert.Equal(GhostGoneParts.ReasonNoEngineEvents, plan.reason);
        }

        [Fact]
        public void KerbalDecoupledAtTheRecordingsEnd_IsBuilt()
        {
            Recording rec = Rec(StagedShip(), Shutdown, Ev(T0, 5, PartEventType.Decoupled, name: "kerbalEVA"),
                Ev(T0, 2, PartEventType.Decoupled));
            rec.ExplicitEndUT = T0 + 0.1;
            Assert.Equal(5u, GhostPlaybackLogic.FindKerbalDecoupledAtRecordingEnd(rec));
            Assert.Equal("1,2,3", Skipped(Resolve(rec)));
            rec.ExplicitEndUT = T0 + 100.0;
            Assert.Equal("1,2,3,4", Skipped(Resolve(rec)));
        }

        [Fact]
        public void EverythingGone_BuildsEverything()
        {
            GhostGoneParts.Plan plan = Resolve(Rec(StagedShip(), Ev(T0, 1, PartEventType.Decoupled), Shutdown));
            Assert.Null(plan.skip);
            Assert.Equal(GhostGoneParts.ReasonNothingLeft, plan.reason);
        }

        [Fact]
        public void ATrajectoryWithItsOwnStart_BuildsEverything()
        {
            // A re-aimed window starts at its first orbit segment: the staging before it is real
            // playback of the recording, not a start seed.
            Recording rec = Rec(StagedShip(), Ev(T0, 2, PartEventType.Decoupled), Shutdown);
            var window = new Reaim.ReaimedTrajectory(rec, new List<OrbitSegment>
            {
                new OrbitSegment { startUT = T0 + 50.0, endUT = T0 + 90.0, bodyName = "Kerbin" },
            });
            GhostGoneParts.Plan plan = GhostVisualBuilder.ResolvePartsGoneAtStart(
                window, rec.GhostVisualSnapshot, rec.GhostVisualSnapshot.GetNodes("PART"));
            Assert.Null(plan.skip);
            Assert.Equal(GhostGoneParts.ReasonNotARecording, plan.reason);
        }

        [Fact]
        public void NoEventsOrNoSnapshot_BuildsEverything()
        {
            Assert.Null(Resolve(Rec(StagedShip())).skip);
            Assert.Null(GhostVisualBuilder.ResolvePartsGoneAtStart(null, StagedShip(), StagedShip().GetNodes("PART")).skip);
            Assert.Null(GhostVisualBuilder.ResolvePartsGoneAtStart(Rec(StagedShip(), Shutdown), null, null).skip);
        }

        // ------------------------------------------------------------------ the build's walk

        [Fact]
        public void ABuildThatDrewNothing_GoesOverTheLeftOutParts()
        {
            var build = new PendingGhostVisualBuild
            {
                rootName = "t", partNodes = StagedShip().GetNodes("PART"),
                goneAtStart = new[] { false, true, true, true, false }, nextPartIndex = 5,
            };
            Assert.True(GhostVisualBuilder.HasPartLeftToBuild(build));
            Assert.True(build.buildingGoneParts);
            Assert.Equal(0, build.nextPartIndex);
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("no visual without them"));
            build.nextPartIndex = 5;
            Assert.False(GhostVisualBuilder.HasPartLeftToBuild(build));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void ABuildThatDrewSomethingOrLeftNothingOut_IsDone(bool leftOut, bool drew)
        {
            var build = new PendingGhostVisualBuild
            {
                partNodes = StagedShip().GetNodes("PART"), nextPartIndex = 5, addedAnyVisual = drew,
                goneAtStart = leftOut ? new[] { false, true, true, true, false } : null,
            };
            Assert.False(GhostVisualBuilder.HasPartLeftToBuild(build));
            build.nextPartIndex = 4;
            Assert.True(GhostVisualBuilder.HasPartLeftToBuild(build));
            Assert.False(build.buildingGoneParts);
        }

        [Fact]
        public void TheLogLine_NamesTheCounts()
        {
            GhostGoneParts.Plan plan = Resolve(Rec(StagedShip(), Ev(T0, 2, PartEventType.Decoupled), Shutdown,
                Ev(T0 + 10.0, 3, PartEventType.Docked)));
            Assert.Equal("Parts gone at start: skipped=1 keptGone=2 parts=5 reason=skipping vessel='V' rec=r1",
                GhostGoneParts.FormatLine(plan, 5, "V", "r1"));
        }

        // ------------------------------------------------------------------ the recordings sweep

        /// <summary>What a ghost draws and plays, over the parts that were built: the applier's
        /// rules (<c>ApplyOnePartEvent</c>) without the meshes. A lookup by id finds the first
        /// built part carrying it, as <c>Transform.Find</c> does.</summary>
        private sealed class GhostModel
        {
            private readonly uint[] pids;
            private readonly bool[] active;
            private readonly Dictionary<uint, int> byPid = new Dictionary<uint, int>();
            private readonly Dictionary<uint, List<uint>> tree;
            private readonly SortedSet<string> sounding = new SortedSet<string>(StringComparer.Ordinal);
            private readonly uint heldPid;

            internal GhostModel(ConfigNode[] parts, Dictionary<uint, List<uint>> tree, bool[] skip, uint heldPid)
            {
                this.tree = tree;
                this.heldPid = heldPid;
                pids = new uint[parts.Length];
                active = new bool[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    uint.TryParse(parts[i].GetValue("persistentId"), out pids[i]);
                    if (skip != null && skip[i]) continue;
                    active[i] = true;
                    if (!byPid.ContainsKey(pids[i])) byPid[pids[i]] = i;
                }
            }

            internal int Built => byPid.Count;
            internal int Visible => active.Count(a => a);

            private void Set(uint pid, bool on)
            {
                if (byPid.TryGetValue(pid, out int i)) active[i] = on;
                if (!on) sounding.RemoveWhere(s => s.StartsWith(pid + ":", StringComparison.Ordinal));
            }

            private void Sound(PartEvent e, bool on)
            {
                if (!byPid.ContainsKey(e.partPersistentId)) return;
                string key = e.partPersistentId + ":" + e.moduleIndex;
                if (on) sounding.Add(key); else sounding.Remove(key);
            }

            internal void Apply(PartEvent e)
            {
                switch (e.eventType)
                {
                    case PartEventType.Decoupled:
                        if (e.partPersistentId == heldPid) break;
                        foreach (uint pid in GhostPlaybackLogic.CollectSubtreePids(e.partPersistentId, tree)) Set(pid, false);
                        break;
                    case PartEventType.Destroyed:
                    case PartEventType.ParachuteDestroyed:
                    case PartEventType.InventoryPartRemoved:
                        Set(e.partPersistentId, false);
                        break;
                    case PartEventType.InventoryPartPlaced:
                        Set(e.partPersistentId, true);
                        break;
                    case PartEventType.EngineIgnited:
                    case PartEventType.EngineThrottle:
                    case PartEventType.RCSActivated:
                    case PartEventType.RCSThrottle:
                        Sound(e, e.value > 0f);
                        break;
                    case PartEventType.EngineShutdown:
                    case PartEventType.RCSStopped:
                        Sound(e, false);
                        break;
                }
            }

            internal string State()
                => string.Join(",", pids.Where((p, i) => active[i])) + "|" + string.Join(",", sounding);
        }

        private sealed class SweepCounts
        {
            internal int Saves, Recordings, WithGone, Skipping, Parts, Built, Compared;
        }

        private void SweepSave(string dir, SweepCounts n, HashSet<string> done, bool report)
        {
            if (!SplitRuleV4Phase0Tests.Load(dir, 0)) return;
            n.Saves++;
            foreach (Recording rec in RecordingStore.CommittedRecordings)
            {
                // Several fixture saves carry the same flight.
                if (!done.Add(rec.RecordingId + ":" + rec.PartEvents?.Count)) continue;
                ConfigNode snapshot = GhostVisualBuilder.GetGhostSnapshot(rec);
                ConfigNode[] parts = snapshot?.GetNodes("PART");
                if (parts == null || parts.Length == 0) continue;
                n.Recordings++;
                string snapshotBefore = snapshot.ToString();
                int eventsBefore = rec.PartEvents.Count;
                GhostGoneParts.Plan plan = GhostVisualBuilder.ResolvePartsGoneAtStart(rec, snapshot, parts);
                Assert.Equal(snapshotBefore, snapshot.ToString());
                Assert.Equal(eventsBefore, rec.PartEvents.Count);
                if (plan.skipped + plan.keptGone > 0) n.WithGone++;
                if (plan.skip == null)
                {
                    if (report && plan.keptGone > 0)
                        output.WriteLine($"built whole: {rec.RecordingId.Substring(0, 8)} '{rec.VesselName}' parts={parts.Length} gone={plan.keptGone} reason={plan.reason}");
                    continue;
                }

                // No ghost is drawn before the instant the skip assumes.
                Assert.True(rec.TryGetGhostActivationStartUT(out double activation) && activation >= rec.StartUT,
                    rec.RecordingId);
                Dictionary<uint, List<uint>> tree = GhostVisualBuilder.BuildPartSubtreeMap(snapshot);
                // Whether the dismount is held is decided over the tree; both answers must agree.
                foreach (uint held in new[] { 0u, GhostPlaybackLogic.FindKerbalDecoupledAtRecordingEnd(rec) }.Distinct())
                {
                    var today = new GhostModel(parts, tree, null, held);
                    var reduced = new GhostModel(parts, tree, plan.skip, held);
                    int e = 0;
                    for (double ut = rec.StartUT; ; ut = rec.PartEvents[e].ut)
                    {
                        for (; e < rec.PartEvents.Count && rec.PartEvents[e].ut <= ut; e++)
                        {
                            today.Apply(rec.PartEvents[e]);
                            reduced.Apply(rec.PartEvents[e]);
                        }
                        Assert.True(today.State() == reduced.State(),
                            $"{Path.GetFileName(dir)} {rec.RecordingId} '{rec.VesselName}' ut={ut:R}: full build draws/plays "
                            + $"[{today.State()}], reduced build [{reduced.State()}]");
                        n.Compared++;
                        if (held == 0u && ut == rec.StartUT)
                        {
                            n.Skipping++;
                            n.Parts += parts.Length;
                            n.Built += reduced.Built;
                            if (report)
                                output.WriteLine($"{rec.RecordingId.Substring(0, 8)} '{rec.VesselName}' ch={rec.ChainIndex} built before={parts.Length} after={reduced.Built} shown={reduced.Visible} keptGone={plan.keptGone}");
                        }
                        if (e >= rec.PartEvents.Count) break;
                    }
                }
            }
        }

        private static List<string> RecordingIdsIn(string dir)
            => System.Text.RegularExpressions.Regex
                .Matches(File.ReadAllText(Path.Combine(dir, "persistent.sfs")), @"\brecordingId = (\w+)")
                .Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).Distinct().ToList();

        private void WriteCounts(SweepCounts n)
            => output.WriteLine($"saves={n.Saves} recordings={n.Recordings} withGoneParts={n.WithGone} leavingPartsOut={n.Skipping} "
                + $"partsBefore={n.Parts} partsAfter={n.Built} statesCompared={n.Compared}");

        [Fact]
        public void EveryFixtureRecording_DrawsAndPlaysTheSameFromTheReducedBuild()
        {
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            var n = new SweepCounts();
            var done = new HashSet<string>(StringComparer.Ordinal);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            // Largest save first: many fixtures are earlier copies of the same flights, and a
            // save with no recording left to see is not worth its load.
            foreach (KeyValuePair<string, List<string>> save in OptimizerRepeatPassSweepTests.FixtureSaveDirs()
                .Select(d => new KeyValuePair<string, List<string>>(d, RecordingIdsIn(d)))
                .OrderByDescending(kv => kv.Value.Count))
            {
                if (save.Value.All(seenIds.Contains)) continue;
                seenIds.UnionWith(save.Value);
                SweepSave(save.Key, n, done, report: false);
            }
            WriteCounts(n);
            // Not vacuous: the corpus holds chain pieces of staged ships.
            Assert.True(n.Skipping >= 40, $"only {n.Skipping} fixture recordings leave parts out");
            Assert.True(n.Built * 10 < n.Parts * 7, $"parts {n.Parts} -> {n.Built}");
        }

        /// <summary>The same sweep over a save outside the repo, named by PARSEK_GONE_PARTS_SAVE
        /// (a copy: the sweep only reads, but a player's save is never the test's input).</summary>
        [Fact]
        public void ALocalSave_DrawsAndPlaysTheSameFromTheReducedBuild()
        {
            string dir = Environment.GetEnvironmentVariable("PARSEK_GONE_PARTS_SAVE");
            if (string.IsNullOrEmpty(dir)) return;
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            var n = new SweepCounts();
            SweepSave(dir, n, new HashSet<string>(StringComparer.Ordinal), report: true);
            WriteCounts(n);
            Assert.True(n.Skipping > 0, "the save holds no recording with parts gone at its start");
        }
    }
}
