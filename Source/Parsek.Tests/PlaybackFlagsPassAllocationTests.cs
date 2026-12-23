using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Parsek.Analyzer;
using Parsek.Tests.Analyzer;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo PLAYBACK-FLAGS-GARBAGE-PER-FRAME: the flight playback flags pass
    /// (<c>ParsekFlightPlaybackHost.ComputePlaybackFlags</c>) runs every frame over every
    /// committed recording, and over a career of recordings that are not replaying it allocates
    /// nothing, so it does not feed the garbage collector. The reused flags array never shows a
    /// previous frame's values, and the skip line keeps its text and its print-on-change cadence.
    ///
    /// Allocation is read with the runtime's per-thread allocated-bytes counter, which mono (CI)
    /// has and the Windows .NET Framework test host does not; there the allocation cells return
    /// without asserting, as in <see cref="PlaybackZeroGhostFrameCostTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class PlaybackFlagsPassAllocationTests : IDisposable
    {
        private const int CareerSize = 400;
        private const double NowUT = 500000.0;

        private static readonly MethodInfo AllocatedBytesMethod = typeof(GC).GetMethod(
            "GetAllocatedBytesForCurrentThread",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly Func<long> AllocatedBytes = AllocatedBytesMethod == null
            ? null
            : (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), AllocatedBytesMethod);

        private delegate TrajectoryPlaybackFlags[] FlagsPass(
            IReadOnlyList<Recording> committed, double currentUT, ReFlySessionMarker marker);

        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();
        private double logClock = 1024.0;

        public PlaybackFlagsPassAllocationTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            // Test classes outside this collection run beside it and share the sink: keep this thread's lines.
            int testThread = Environment.CurrentManagedThreadId;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (Environment.CurrentManagedThreadId == testThread)
                    logLines.Add(line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => logClock;
            FlightRecorder.FrameCountProviderForTesting = () => 123;
            RecordingStore.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ReFlySettleStabilityTracker.Reset();
            RelativeAnchorResolver.ResetForTesting();
            RelativeAnchorResolver.FrameProviderForTesting = () => 7;
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
            GhostPlaybackLogic.SetLiveVesselsOverrideForTesting(Array.Empty<(uint, string)>);
            // Headless, the stock setting's read throws and is caught on every call.
            StockDebrisSettings.MaxPersistentDebrisForTesting = StockDebrisSettings.UnlimitedBudget;
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ReFlySettleStabilityTracker.Reset();
            RelativeAnchorResolver.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            StockDebrisSettings.MaxPersistentDebrisForTesting = null;
            GhostPlaybackLogic.ResetLiveVesselsOverrideForTesting();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            FlightRecorder.FrameCountProviderForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static FlagsPass BindPass(ParsekFlight host)
        {
            MethodInfo method = typeof(ParsekFlightPlaybackHost).GetMethod(
                "ComputePlaybackFlags", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            // The pass's own stall timer warns on a pass slower than 250 ms of wall-clock time,
            // which a loaded test machine reaches (a collection inside a 400-recording pass);
            // that line is not what these cells pin and would fail their no-new-line check.
            // A timer that counts a million times fewer milliseconds keeps every other line in it.
            FieldInfo timer = typeof(ParsekFlightPlaybackHost).GetField(
                "playbackFlagsPassTimer", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(timer);
            timer.SetValue(host.PlaybackHost, new PlaybackFlagsPassTimer(Stopwatch.Frequency * 1000000L));
            return (FlagsPass)Delegate.CreateDelegate(typeof(FlagsPass), host.PlaybackHost, method);
        }

        private static Recording MakeRecording(int n, double startUT)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            return new Recording
            {
                // The shape of a real id and of a real vessel name: the skip line is built from both.
                RecordingId = n.ToString("x8", CultureInfo.InvariantCulture) + "aaaabbbbccccddddeeeeffff",
                VesselName = "Career Vessel " + n.ToString(CultureInfo.InvariantCulture),
                VesselPersistentId = (uint)(100000 + n),
                VesselSnapshot = snapshot,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = startUT, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = startUT + 300.0, bodyName = "Kerbin" },
                },
            };
        }

        /// <summary>
        /// A long career at a UT past all of it and never rewound, so nothing replays: ten
        /// recordings per tree covering each way a recording stays dormant and each reason its
        /// end spawn is refused (chain pieces, every terminal, already spawned, superseded,
        /// retired, hidden, no data, debris).
        /// </summary>
        private static void BuildDormantCareer(int count)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            RecordingTree tree = null;
            for (int n = 0; n < count; n++)
            {
                int kind = n % 10;
                Recording rec = MakeRecording(n, 1000.0 + n * 400.0);
                if (kind == 0)
                    tree = new RecordingTree { Id = "tree-" + n.ToString(CultureInfo.InvariantCulture), TreeName = rec.VesselName };
                rec.TreeId = tree.Id;
                switch (kind)
                {
                    case 0:
                    case 1:
                    case 2:
                        rec.ChainId = "chain-" + tree.Id;
                        rec.ChainIndex = kind;
                        if (n % 20 < 10)
                            rec.SplitRuleVersion = LinkedOldTip.SplitRuleVersion;
                        rec.TerminalStateValue = kind == 2 ? TerminalState.Orbiting : (TerminalState?)null;
                        break;
                    case 3:
                        rec.TerminalStateValue = TerminalState.Destroyed;
                        rec.IsDebris = true;
                        break;
                    case 4:
                        rec.TerminalStateValue = n % 20 == 4 ? TerminalState.SubOrbital : TerminalState.Recovered;
                        break;
                    case 5:
                        rec.TerminalStateValue = TerminalState.Landed;
                        rec.SpawnedVesselPersistentId = (uint)(900000 + n);
                        break;
                    case 6:
                        rec.TerminalStateValue = TerminalState.Landed;
                        rec.TerminalSpawnSupersededByRecordingId = tree.Id + "-later";
                        break;
                    case 7:
                        if (n % 20 == 7)
                            rec.PlaybackEnabled = false;
                        else
                            rec.Points.Clear();
                        break;
                    case 8:
                        scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
                        {
                            RelationId = "rsr-" + n.ToString(CultureInfo.InvariantCulture),
                            OldRecordingId = rec.RecordingId,
                            NewRecordingId = "fork-" + n.ToString(CultureInfo.InvariantCulture),
                        });
                        break;
                    case 9:
                        rec.TerminalStateValue = TerminalState.Docked;
                        if (n % 20 == 9)
                        {
                            scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement
                            {
                                RetirementId = "rrt-" + n.ToString(CultureInfo.InvariantCulture),
                                RecordingId = rec.RecordingId,
                            });
                        }
                        break;
                }
                tree.Recordings[rec.RecordingId] = rec;
                RecordingStore.AddCommittedInternal(rec);
                if (kind == 9 || n == count - 1)
                {
                    tree.RebuildBackgroundMap();
                    RecordingStore.AddCommittedTreeForTesting(tree);
                }
            }
        }

        /// <summary>Bytes per pass over <paramref name="frames"/> steady passes (clock held, so no
        /// rate-limited line falls due), after a warm-up. Allocation is read around each pass and
        /// summed over the passes that were not slow: a pass the timer measured over
        /// <see cref="PlaybackFlagsPassTimer.SlowPassThresholdMs"/> may write the slow-pass Warn,
        /// whose text is built from that pass's numbers. Its bytes are the diagnostic's, and the
        /// wall clock (a busy machine preempting the test thread, a collection another test
        /// started) makes a pass slow whatever it decided.</summary>
        private double MeasureBytesPerPass(
            FlagsPass pass, int frames, double startUT = NowUT, bool rewoundBefore = false)
        {
            var host = (ParsekFlightPlaybackHost)pass.Target;
            double ut = startUT;
            if (rewoundBefore)
                pass(RecordingStore.CommittedRecordings, 1.0, null);
            for (int f = 0; f < 10; f++)
                pass(RecordingStore.CommittedRecordings, ut += 0.02, null);
            int linesBefore = logLines.Count;
            long bytes = 0;
            int measured = 0;
            for (int f = 0; f < frames; f++)
            {
                long before = AllocatedBytes();
                pass(RecordingStore.CommittedRecordings, ut += 0.02, null);
                long after = AllocatedBytes();
                if (PlaybackFlagsPassTimer.IsSlowPass(host.LastPlaybackFlagsPass.TotalMs))
                    continue;
                bytes += after - before;
                measured++;
            }
            // The slow-pass Warn reads the wall clock, not what the pass decided or allocated, so
            // it is not one of the lines this measurement forbids.
            Assert.Equal(new string[0], logLines.Skip(linesBefore)
                .Where(l => !l.Contains("[Diagnostics] Playback flags pass slow:")));
            Assert.True(measured > frames / 2, string.Format(CultureInfo.InvariantCulture,
                "{0} of {1} passes were slower than {2} ms", frames - measured, frames,
                PlaybackFlagsPassTimer.SlowPassThresholdMs));
            return bytes / (double)measured;
        }

        [Fact]
        public void DormantCareer_FlagsPassAllocatesNothing()
        {
            if (AllocatedBytes == null)
                return;
            BuildDormantCareer(CareerSize);
            FlagsPass pass = BindPass(FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests());

            double perPass = MeasureBytesPerPass(pass, 100);

            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "flags pass over {0} recordings: {1:F0} bytes per frame", RecordingStore.CommittedRecordings.Count, perPass));
            Assert.Equal(CareerSize, logLines.Count(l => l.Contains("Ghost playback skip state")));
            Assert.True(perPass < 16.0, string.Format(CultureInfo.InvariantCulture,
                "the flags pass over {0} dormant recordings allocated {1:F0} bytes per frame", CareerSize, perPass));
        }

        /// <summary>
        /// The same career after a rewind to before all of it and play past its end, with every vessel
        /// it left behind in the world: nothing is dormant by history, every end spawn is decided.
        /// </summary>
        [Fact]
        public void ReplayedCareer_FlagsPassAllocatesNothing()
        {
            if (AllocatedBytes == null)
                return;
            BuildDormantCareer(CareerSize);
            string liveGuid = "0123456789abcdef0123456789abcdef";
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                rec.RecordedVesselGuid = liveGuid;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => true);
            GhostPlaybackLogic.SetVesselGuidResolverOverrideForTesting(pid => liveGuid);
            FlagsPass pass = BindPass(FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests());

            double perPass = MeasureBytesPerPass(pass, 100, rewoundBefore: true);

            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "flags pass over {0} replayed recordings: {1:F0} bytes per frame",
                RecordingStore.CommittedRecordings.Count, perPass));
            Assert.True(perPass < 16.0, string.Format(CultureInfo.InvariantCulture,
                "the flags pass over {0} replayed recordings allocated {1:F0} bytes per frame", CareerSize, perPass));
        }

        private static Recording Dormant(int n)
        {
            Recording rec = MakeRecording(n, 1000.0 + n * 400.0);
            rec.TerminalStateValue = TerminalState.Landed;
            return rec;
        }

        private static void SetCommitted(params Recording[] recordings)
        {
            RecordingStore.ResetForTesting();
            foreach (Recording rec in recordings)
                RecordingStore.AddCommittedInternal(rec);
        }

        private static TrajectoryPlaybackFlags[] RunPass(FlagsPass pass)
        {
            return pass(RecordingStore.CommittedRecordings, NowUT, null);
        }

        [Fact]
        public void SteadyCount_ReusesTheArray_AndALengthChangeReplacesIt()
        {
            FlagsPass pass = BindPass(FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests());
            Recording a = Dormant(1), b = Dormant(2), c = Dormant(3);
            SetCommitted(a, b);

            TrajectoryPlaybackFlags[] first = RunPass(pass);
            Assert.Same(first, RunPass(pass));

            // Consumers read flags.Length as the committed count, so a longer array is never handed out.
            SetCommitted(a, b, c);
            Assert.Equal(new[] { a.RecordingId, b.RecordingId, c.RecordingId },
                RunPass(pass).Select(f => f.recordingId));
            SetCommitted(c);
            Assert.Equal(new[] { c.RecordingId }, RunPass(pass).Select(f => f.recordingId));
            SetCommitted();
            Assert.Empty(RunPass(pass));
        }

        /// <summary>Every field of every element equals what a host that never ran before computes,
        /// after the list changed order and content at the same length.</summary>
        [Fact]
        public void SameLengthListOfOtherRecordings_ShowsNothingOfThePreviousFrame()
        {
            FlagsPass pass = BindPass(FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests());
            Recording hidden = Dormant(1), debris = Dormant(2), head = Dormant(3), tip = Dormant(4), live = Dormant(5);
            hidden.PlaybackEnabled = false;
            debris.IsDebris = true;
            head.ChainId = tip.ChainId = "chain-x";
            head.ChainIndex = 0;
            tip.ChainIndex = 1;
            tip.LoopPlayback = true;
            SetCommitted(hidden, head, tip);
            TrajectoryPlaybackFlags[] previous = RunPass(pass);
            Assert.True(previous[0].skipGhost);
            Assert.True(previous[1].isMidChain);

            SetCommitted(live, debris, hidden);
            PlaybackScopeTracker.NotePlayhead(live.RecordingId, 0.0, live.StartUT);
            TrajectoryPlaybackFlags[] reused = RunPass(pass);
            TrajectoryPlaybackFlags[] fresh = RunPass(
                BindPass(FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests()));

            Assert.Same(previous, reused);
            Assert.NotSame(reused, fresh);
            Assert.False(reused[0].skipGhost);
            Assert.True(reused[0].needsSpawn);
            foreach (FieldInfo field in typeof(TrajectoryPlaybackFlags).GetFields())
                for (int i = 0; i < fresh.Length; i++)
                    Assert.Equal(field.GetValue(fresh[i]), field.GetValue(reused[i]));
        }

        [Fact]
        public void SkipLine_PrintsOnChangeWithTheSuppressedCount_AndFollowsTheRecordingAtTheIndex()
        {
            FlagsPass pass = BindPass(FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests());
            Recording a = Dormant(1), b = Dormant(2);
            a.PlaybackEnabled = false;
            b.PlaybackEnabled = false;
            SetCommitted(a);
            for (int f = 0; f < 4; f++)
                RunPass(pass);
            a.PlaybackEnabled = true;
            a.Points.Clear();
            RunPass(pass);
            SetCommitted(b);
            RunPass(pass);
            RunPass(pass);

            List<string> lines = logLines.Where(l => l.Contains("Ghost playback skip state")).ToList();
            Assert.Equal(3, lines.Count);
            Assert.All(lines, l => Assert.StartsWith("[Parsek][VERBOSE][Flight] ", l));
            Assert.Contains(a.RecordingId, lines[0]);
            Assert.Contains("playback-disabled", lines[0]);
            Assert.DoesNotContain("suppressed=3", lines[0]);
            Assert.Contains("no-renderable-data", lines[1]);
            Assert.EndsWith(" | suppressed=3", lines[1]);
            Assert.Contains(b.RecordingId, lines[2]);
            Assert.Contains("Career Vessel 2", lines[2]);
        }

        [Fact]
        public void TimelineInactiveMap_IsSharedWhileNothingChanged_AndSeesARowBeforeItsVersionBump()
        {
            Recording a = Dormant(1), b = Dormant(2);
            SetCommitted(a, b);
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            Func<Dictionary<string, TimelineInactiveReason>> read = () =>
                EffectiveState.ComputeLiveTimelineInactiveRecordingIds(RecordingStore.CommittedRecordings);

            var empty = read();
            Assert.Empty(empty);
            Assert.Same(empty, read());

            scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
            {
                RelationId = "rsr-1", OldRecordingId = a.RecordingId, NewRecordingId = "fork",
            });
            Assert.Equal(TimelineInactiveReason.SupersededByRelation, read()[a.RecordingId]);

            // A retirement wins over a relation, and a replaced list is read afresh.
            scenario.RecordingRewindRetirements = new List<RecordingRewindRetirement>
            {
                new RecordingRewindRetirement { RetirementId = "rrt-1", RecordingId = a.RecordingId },
            };
            scenario.BumpSupersedeStateVersion();
            Assert.Equal(TimelineInactiveReason.RewindRetired, read()[a.RecordingId]);

            // Another list is computed from its own rows.
            Assert.Empty(EffectiveState.ComputeTimelineInactiveRecordingIds(
                new List<Recording> { a, b }, null, null));
        }

        [Theory]
        [InlineData("0123456789abcdef0123456789abcdef", "0123456789abcdef0123456789abcdef")]
        [InlineData(" 0123456789abcdef0123456789abcdef ", "0123456789abcdef0123456789abcdef")]
        [InlineData("0123456789ABCDEF0123456789abcdef", "0123456789abcdef0123456789abcdef")]
        [InlineData("01234567-89ab-cdef-0123-456789abcdef", "0123456789abcdef0123456789abcdef")]
        [InlineData("not-a-guid", "not-a-guid")]
        [InlineData("0123456789abcdef0123456789abcdeg", "0123456789abcdef0123456789abcdeg")]
        [InlineData("   ", null)]
        public void NormalizeGuid_KeepsItsAnswerForEverySpelling(string spelled, string expected)
        {
            Assert.Equal(expected, VesselLaunchIdentity.NormalizeGuid(spelled));
        }

        [Fact]
        public void LaunchGuidText_IsTheNForm()
        {
            Guid id = Guid.NewGuid();
            Assert.Equal(id.ToString("N"), VesselLaunchIdentity.LaunchGuidToText(id));
            Assert.Same(VesselLaunchIdentity.LaunchGuidToText(id), VesselLaunchIdentity.LaunchGuidToText(id));
        }

        [Fact]
        public void SpawnRejectReasonText_KeepsTheWordingForEveryTerminal()
        {
            foreach (TerminalState state in Enum.GetValues(typeof(TerminalState)))
            {
                Assert.Equal("terminal state " + state, SpawnRejectReasonText.TerminalState(state));
                Assert.Equal("recovered after commit (recovery ledger row, terminal " + state + ")",
                    SpawnRejectReasonText.RecoveredAfterCommit(state));
                Assert.Equal("terminated by the player after commit (termination ledger row, terminal " + state + ")",
                    SpawnRejectReasonText.TerminatedAfterCommit(state));
                Assert.Equal("unfinalized recording, snapshot situation maps to terminal " + state,
                    SpawnRejectReasonText.UnfinalizedSituation(state));
            }
            Assert.Equal("terminal state 99", SpawnRejectReasonText.TerminalState((TerminalState)99));
            Assert.Equal("terminal state -1", SpawnRejectReasonText.TerminalState((TerminalState)(-1)));
            Assert.Equal("recovered after commit (recovery ledger row, terminal <none>)",
                SpawnRejectReasonText.RecoveredAfterCommit(null));
            Assert.Equal("already spawned (pid=4211800151)", SpawnRejectReasonText.AlreadySpawned(4211800151));
            Assert.Equal("terminal spawn superseded by recording rec-x", SpawnRejectReasonText.SupersededBy("rec-x"));
        }

        [Theory]
        [InlineData("ORBITING", true, TerminalState.Orbiting)]
        [InlineData(" Prelaunch ", true, TerminalState.Landed)]
        [InlineData("sub_orbital", true, TerminalState.SubOrbital)]
        [InlineData("DOCKED", true, TerminalState.Docked)]
        [InlineData("elsewhere", false, TerminalState.SubOrbital)]
        public void SituationName_MapsWhateverItsSpelling(string name, bool mapped, TerminalState expected)
        {
            Assert.Equal(mapped, GhostPlaybackLogic.TryMapSituationNameToTerminalState(name, out TerminalState state));
            Assert.Equal(expected, state);
        }

        [Fact]
        public void ContinuationHoldLine_PrintsOncePerChange_PerSceneAndRecording()
        {
            Action<string, string, double> held = (key, scene, until) =>
                GhostCommNetMath.LogContinuationHold(key, "Relay", scene, true, 100.0, until, "chain", null);
            string id = "hold-" + Guid.NewGuid().ToString("N");

            held(id, "FLIGHT", 500.0);
            held(id, "FLIGHT", 500.0);
            held(id, "FLIGHT", 600.0);
            GhostCommNetMath.LogContinuationHold(id, "Relay", "FLIGHT", false, 100.0, 0.0, null, "spawned");
            held(id + "-other", "FLIGHT", 600.0);
            held(id, "TRACKSTATION", 600.0);
            GhostCommNetMath.LogContinuationHold(id, "Relay", "FLIGHT", false, 100.0, 0.0, null, "spawned");

            string[] lines = logLines.Where(l => l.Contains("Continuation hold: key=" + id)).ToArray();
            Assert.Equal(5, lines.Length);
            Assert.Contains("scene=FLIGHT endUT=100.0 until=500.0 takeover=chain (a later", lines[0]);
            Assert.Contains("until=600.0", lines[1]);
            Assert.EndsWith("| suppressed=1", lines[1]);
            Assert.Contains("scene=FLIGHT endUT=100.0 none (spawned)", lines[2]);
            Assert.Contains("-other ", lines[3]);
            Assert.Contains("scene=TRACKSTATION", lines[4]);
        }

        [Fact]
        public void LinkedOldTip_ListFormAgreesWithTheEnumerableForm()
        {
            Recording head = Dormant(1), tip = Dormant(2), branch = Dormant(3), old = Dormant(4);
            foreach (Recording rec in new[] { head, tip, branch, old })
            {
                rec.SplitRuleVersion = LinkedOldTip.SplitRuleVersion;
                rec.ChainId = "chain-l";
            }
            tip.ChainIndex = 1;
            branch.ChainIndex = 2;
            branch.ChainBranch = 1;
            old.SplitRuleVersion = 1;
            var rows = new List<Recording> { head, null, tip, branch, old };

            Assert.True(LinkedOldTip.Is(head, rows));
            Assert.False(LinkedOldTip.Is(tip, rows));
            foreach (Recording rec in rows)
                Assert.Equal(LinkedOldTip.Is(rec, (IEnumerable<Recording>)rows), LinkedOldTip.Is(rec, rows));
        }

        /// <summary>
        /// Manual measurement over a real save's committed recordings (mono only): the same
        /// reading at the UT its newest recording started, with nothing rewound. Reads
        /// PARSEK_DUMP_SAVE, as <see cref="RecordingSectionDump"/> does, and never writes.
        /// </summary>
        [RecordingSectionDump.DumpSaveFact]
        [Trait("Category", "Manual")]
        public void Manual_RealSave_FlagsPassBytesPerFrame()
        {
            if (AllocatedBytes == null)
                return;
            AnalyzerModel model = SaveDirectoryLoader.Load(
                Environment.GetEnvironmentVariable("PARSEK_DUMP_SAVE"), null);
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(model.SupersedeRelations),
                RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            foreach (RecordingTree tree in model.Trees)
            {
                tree.RebuildBackgroundMap();
                RecordingStore.AddCommittedTreeForTesting(tree);
            }
            foreach (Recording rec in model.Recordings)
                RecordingStore.AddCommittedInternal(rec);
            FlagsPass pass = BindPass(FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests());

            logLines.Clear();
            double perPass = MeasureBytesPerPass(pass, 100, model.Recordings.Max(r => r.StartUT) + 60.0);

            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "flags pass over {0} real recordings ({1} skipped): {2:F0} bytes per frame",
                RecordingStore.CommittedRecordings.Count,
                logLines.Count(l => l.Contains("Ghost playback skip state")), perPass));
            double replayed = MeasureBytesPerPass(
                pass, 100, model.Recordings.Max(r => r.StartUT) + 60.0, rewoundBefore: true);
            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "flags pass over the same save after a rewind to its start: {0:F0} bytes per frame", replayed));
        }
    }
}
