using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo FRAME-COST-MANY-RECORDINGS: what the flight flags pass keeps between two frames (each
    /// recording's bounds, the chain index, the settled skip line) never changes what it answers.
    /// One career is flown twice through the same steps, each of which changes one thing the pass
    /// reads: once with everything kept, once with all of it thrown away before every pass. Every
    /// flag, every ghost CommNet input and every log line has to be the same after every step.
    /// </summary>
    [Collection("Sequential")]
    public class PlaybackFlagsPassHeldAnswersTests : IDisposable
    {
        private delegate TrajectoryPlaybackFlags[] FlagsPass(
            IReadOnlyList<Recording> committed, double currentUT, ReFlySessionMarker marker);

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const BindingFlags AnyInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly List<string> logLines = new List<string>();

        public PlaybackFlagsPassHeldAnswersTests()
        {
            Reset();
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ReFlySettleStabilityTracker.Reset();
            RelativeAnchorResolver.ResetForTesting();
            CommittedChainIndexScope.ResetForTesting();
            LaunchSiteOnlyGhost.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            GhostPlaybackLogic.ResetIsGhostedOverride();
            GhostPlaybackLogic.ResetLiveVesselsOverrideForTesting();
            GhostPlaybackLogic.ResetVesselCacheForTesting();
            StockDebrisSettings.MaxPersistentDebrisForTesting = null;
            FlightRecorder.FrameCountProviderForTesting = null;
        }

        /// <summary>One run of the career: the state the steps change and the pass that answers.</summary>
        private sealed class Flight
        {
            internal ParsekScenario Scenario;
            internal ParsekFlightPlaybackHost Host;
            internal FlagsPass Pass;
            internal double UT = RealCareerShape.NowUT;
            internal double Clock = 1024.0;
            internal readonly HashSet<uint> LivePids = new HashSet<uint>();
            internal readonly Dictionary<uint, string> LiveGuids = new Dictionary<uint, string>();
            internal readonly HashSet<uint> ChainHeld = new HashSet<uint>();

            internal IReadOnlyList<Recording> Rows => RecordingStore.CommittedRecordings;

            /// <summary>The n-th row with a chain of its own to change.</summary>
            internal Recording Chained(int n) => Nth(n, r => r.IsChainRecording && r.ChainBranch == 0 && !r.IsDebris);

            /// <summary>The n-th plain row: no chain, not debris, in a tree.</summary>
            internal Recording Plain(int n) => Nth(n, r => !r.IsChainRecording && !r.IsDebris
                && r.TreeId != null && r.ChildBranchPointId == null);

            /// <summary>The n-th plain row whose vessel would be put back at its end.</summary>
            internal Recording Spawnable(int n) => Nth(n, r => !r.IsDebris
                && GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(r, false, null, true).needsSpawn);

            private Recording Nth(int n, Func<Recording, bool> which)
            {
                List<Recording> found = Rows.Where(which).ToList();
                return found[n % found.Count];
            }
        }

        private sealed class Step
        {
            internal readonly string Name;
            internal readonly Action<Flight> Do;
            internal Step(string name, Action<Flight> change) { Name = name; Do = change; }
        }

        private static TrackSection Section(double start, double end, SegmentEnvironment environment = SegmentEnvironment.Atmospheric)
        {
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                environment = environment,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = end, bodyName = "Kerbin" },
                },
            };
        }

        /// <summary>Every input of the pass that a kept answer could miss, one change per step. The
        /// first half flies after the whole career, the second after a rewind to its start.</summary>
        private static IEnumerable<Step> Steps()
        {
            yield return new Step("steady", f => { });
            foreach (Step s in Changes("history: ")) yield return s;
            yield return new Step("rewound", f => f.UT = 1.0);
            yield return new Step("replayed to mid career", f => f.UT = 1000000.0);
            yield return new Step("replayed to the end", f => f.UT = RealCareerShape.NowUT);
            foreach (Step s in Changes("replayed: ")) yield return s;
        }

        private static IEnumerable<Step> Changes(string when)
        {
            Step On(string name, Action<Flight> change) => new Step(when + name, change);

            // Bounds: the three lists, their sections' own lists, the explicit ends.
            yield return On("point added at the end", f =>
                f.Plain(0).Points.Add(new TrajectoryPoint { ut = f.UT + 500.0, bodyName = "Kerbin" }));
            yield return On("last point replaced", f =>
            {
                List<TrajectoryPoint> points = f.Plain(0).Points;
                points[points.Count - 1] = new TrajectoryPoint { ut = f.UT - 50.0, bodyName = "Kerbin" };
            });
            yield return On("points emptied", f => f.Plain(1).Points.Clear());
            yield return On("points list swapped", f => f.Plain(2).Points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 10.0, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = f.UT + 60.0, bodyName = "Kerbin" },
            });
            yield return On("orbit segment added", f =>
                f.Plain(3).OrbitSegments.Add(new OrbitSegment { startUT = f.UT - 100.0, endUT = f.UT + 900.0, bodyName = "Kerbin" }));
            yield return On("its vessel is live", f => f.LivePids.Add(f.Plain(3).VesselPersistentId));
            yield return On("orbit segment predicted", f =>
            {
                List<OrbitSegment> segments = f.Plain(3).OrbitSegments;
                OrbitSegment last = segments[segments.Count - 1];
                last.isPredicted = true;
                segments[segments.Count - 1] = last;
            });
            yield return On("section added", f => f.Plain(4).TrackSections.Add(Section(f.UT - 10.0, f.UT + 300.0)));
            yield return On("frame changed inside that section", f =>
            {
                List<TrajectoryPoint> frames = f.Plain(4).TrackSections[f.Plain(4).TrackSections.Count - 1].frames;
                frames[1] = new TrajectoryPoint { ut = f.UT - 5.0, bodyName = "Kerbin" };
            });
            yield return On("frame added inside it", f =>
                f.Plain(4).TrackSections[f.Plain(4).TrackSections.Count - 1].frames
                    .Add(new TrajectoryPoint { ut = f.UT + 40.0, bodyName = "Kerbin" }));
            yield return On("section removed", f => f.Plain(4).TrackSections.RemoveAt(f.Plain(4).TrackSections.Count - 1));
            yield return On("sections emptied", f => f.Plain(5).TrackSections.Clear());
            yield return On("explicit end", f => f.Plain(6).ExplicitEndUT = f.UT + 1234.5);
            yield return On("explicit start", f => f.Plain(6).ExplicitStartUT = 5.0);
            yield return On("explicit ends dropped", f => f.Plain(6).ExplicitStartUT = f.Plain(6).ExplicitEndUT = double.NaN);

            // Chains and trees.
            yield return On("chain piece ends later", f => f.Chained(1).ExplicitEndUT = f.UT + 77.0);
            yield return On("chain piece loops", f => f.Chained(2).LoopPlayback = true);
            yield return On("chain index moved up", f => f.Chained(3).ChainIndex += 40);
            yield return On("chain piece on another branch", f => f.Chained(4).ChainBranch = 1);
            yield return On("chain piece in another chain", f => f.Chained(5).ChainId = f.Chained(12).ChainId);
            yield return On("chain piece on its own", f => f.Chained(6).ChainId = null);
            yield return On("plain row looped", f => f.Plain(7).LoopPlayback = true);
            yield return On("child branch point", f => f.Plain(8).ChildBranchPointId = "bp-held");
            yield return On("another row starts there", f =>
            {
                f.Plain(9).ParentBranchPointId = "bp-held";
                f.Plain(9).VesselPersistentId = f.Rows.First(r => r.ChildBranchPointId == "bp-held").VesselPersistentId;
            });
            yield return On("as a switch continuation", f =>
                f.Rows.First(r => r.ParentBranchPointId == "bp-held").SwitchSegmentSessionId = "switch-1");
            yield return On("parent of a branch point in its tree", f =>
                RecordingStore.FindCommittedTreeOf(f.Spawnable(0)).BranchPoints.Add(new BranchPoint
                {
                    Id = "bp-listed-" + when,
                    ParentRecordingIds = new List<string> { "other", f.Spawnable(0).RecordingId },
                }));
            yield return On("branch point becomes a kerbal side branch", f =>
                f.Rows.Select(r => RecordingStore.FindCommittedTreeOf(r)).Where(t => t != null)
                    .SelectMany(t => t.BranchPoints).First(b => b.Id == "bp-listed-" + when)
                    .Type = BranchPointType.GroundPartPlaced);

            // The end spawn.
            yield return On("terminal state", f => f.Spawnable(1).TerminalStateValue = TerminalState.Destroyed);
            yield return On("escape terminal", f =>
            {
                Recording rec = f.Spawnable(1);
                rec.TerminalStateValue = TerminalState.SubOrbital;
                rec.TerminalOrbitBody = "Kerbin";
                rec.TerminalOrbitSemiMajorAxis = -800000.0;
                rec.TerminalOrbitEccentricity = 1.5;
            });
            yield return On("no terminal, unsafe snapshot", f =>
            {
                Recording rec = f.Spawnable(2);
                rec.TerminalStateValue = null;
                rec.VesselSnapshot.SetValue("sit", "FLYING");
            });
            yield return On("vessel spawned", f => f.Spawnable(2).VesselSpawned = true);
            yield return On("vessel destroyed", f => f.Spawnable(2).VesselDestroyed = true);
            yield return On("spawned pid", f => f.Spawnable(2).SpawnedVesselPersistentId = 4242u);
            yield return On("spawn given up", f => f.Spawnable(2).SpawnAbandoned = true);
            yield return On("spawn owned by a later row", f =>
                f.Spawnable(2).TerminalSpawnSupersededByRecordingId = f.Plain(0).RecordingId);
            yield return On("rewind block", f =>
            {
                f.Spawnable(2).SpawnSuppressedByRewind = true;
                f.Spawnable(2).SpawnSuppressedByRewindReason = "other";
            });
            yield return On("recovered in the ledger", f => Ledger.AddAction(new GameAction
            {
                ActionId = "recovered-" + when,
                Type = GameActionType.VesselRecovered,
                UT = f.UT,
                RecordingId = f.Spawnable(3).RecordingId,
            }));

            // Who else shows the vessel.
            yield return On("live vessels", f =>
            {
                for (int i = 0; i < f.Rows.Count; i += 7)
                    f.LivePids.Add(f.Rows[i].VesselPersistentId);
            });
            yield return On("live vessels are another launch", f =>
            {
                foreach (Recording r in f.Rows)
                    if (r.VesselPersistentId % 2 == 0)
                        f.LiveGuids[r.VesselPersistentId] = Guid.Empty.ToString("N").Replace('0', 'b');
            });
            yield return On("launch guid recorded", f => f.Rows[7].RecordedVesselGuid = Guid.Empty.ToString("N").Replace('0', 'c'));
            yield return On("held by a ghost chain", f => f.ChainHeld.Add(f.Rows[7].VesselPersistentId));
            yield return On("recording made active in its tree", f =>
                RecordingStore.FindCommittedTreeOf(f.Rows[14]).ActiveRecordingId = f.Rows[14].RecordingId);
            yield return On("superseded", f =>
            {
                f.Scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
                {
                    RelationId = "rsr-" + when,
                    OldRecordingId = f.Plain(3).RecordingId,
                    NewRecordingId = f.Plain(4).RecordingId,
                });
                f.Scenario.BumpSupersedeStateVersion();
            });
            yield return On("rewind-retired", f =>
            {
                f.Scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement
                {
                    RetirementId = "rrr-" + when,
                    RecordingId = f.Plain(5).RecordingId,
                });
                f.Scenario.BumpSupersedeStateVersion();
            });

            // The row itself.
            yield return On("hidden", f => f.Plain(6).PlaybackEnabled = false);
            yield return On("becomes debris", f => f.Plain(8).IsDebris = true);
            yield return On("not committed", f => f.Plain(9).MergeState = MergeState.NotCommitted);
            yield return On("renamed", f => f.Plain(9).VesselName = "Renamed " + when);
            yield return On("id changed", f => f.Plain(9).RecordingId = "id-" + when.Trim());
            yield return On("list version moved", f => RecordingStore.BumpStateVersion());
            yield return On("row removed", f => RecordingStore.RemoveCommittedAt(11, null));
            yield return On("row inserted", f =>
            {
                var rec = new Recording { RecordingId = "inserted-" + when, VesselName = "Inserted" };
                rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" });
                rec.Points.Add(new TrajectoryPoint { ut = f.UT + 5.0, bodyName = "Kerbin" });
                RecordingStore.InsertCommittedAt(3, rec);
            });

            // The skip line.
            yield return On("verbose off", f => ParsekLog.VerboseOverrideForTesting = false);
            yield return On("hidden while verbose is off", f => f.Plain(0).PlaybackEnabled = false);
            yield return On("verbose on", f => ParsekLog.VerboseOverrideForTesting = true);
            yield return On("shown again", f => f.Plain(0).PlaybackEnabled = true);
            yield return On("log silenced", f => ParsekLog.SuppressLogging = true);
            yield return On("hidden while silenced", f => f.Plain(0).PlaybackEnabled = false);
            yield return On("log back", f => ParsekLog.SuppressLogging = false);
            yield return On("log state forgotten", f => ParsekLog.ResetRateLimits());
            yield return On("shown after it", f => f.Plain(0).PlaybackEnabled = true);
            yield return On("skip log state cleared", f => f.Host.ClearGhostSkipReasonLogState());
            yield return On("hidden before a clear", f => f.Plain(0).PlaybackEnabled = false);
            yield return On("cleared while verbose is off", f =>
            {
                ParsekLog.VerboseOverrideForTesting = false;
                f.Host.ClearGhostSkipReasonLogState();
            });
            yield return On("verbose on and shown", f =>
            {
                ParsekLog.VerboseOverrideForTesting = true;
                f.Plain(0).PlaybackEnabled = true;
            });
        }

        private Flight Begin()
        {
            Reset();
            logLines.Clear();
            var flight = new Flight();
            ParsekLog.ResetTestOverrides();
            int testThread = Environment.CurrentManagedThreadId;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (Environment.CurrentManagedThreadId == testThread)
                    logLines.Add(line);
            };
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => flight.Clock;
            FlightRecorder.FrameCountProviderForTesting = () => 123;
            RelativeAnchorResolver.FrameProviderForTesting = () => 7;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(flight.LivePids.Contains);
            GhostPlaybackLogic.SetVesselGuidResolverOverrideForTesting(
                pid => flight.LiveGuids.TryGetValue(pid, out string guid) ? guid : null);
            GhostPlaybackLogic.SetIsGhostedOverride(flight.ChainHeld.Contains);
            GhostPlaybackLogic.SetLiveVesselsOverrideForTesting(Array.Empty<(uint, string)>);
            StockDebrisSettings.MaxPersistentDebrisForTesting = StockDebrisSettings.UnlimitedBudget;
            flight.Scenario = RealCareerShape.Install(2);
            flight.Host = FlightPlaybackExplainabilityTests.CreateFlightHostForPlaybackFlagTests().PlaybackHost;
            // The pass's own stall timer reads the wall clock; this one never reaches its limit.
            Field("playbackFlagsPassTimer").SetValue(flight.Host, new PlaybackFlagsPassTimer(Stopwatch.Frequency * 1000000L));
            flight.Pass = (FlagsPass)Delegate.CreateDelegate(typeof(FlagsPass), flight.Host,
                typeof(ParsekFlightPlaybackHost).GetMethod("ComputePlaybackFlags", AnyInstance));
            return flight;
        }

        private static FieldInfo Field(string name)
        {
            FieldInfo field = typeof(ParsekFlightPlaybackHost).GetField(name, AnyInstance);
            Assert.NotNull(field);
            return field;
        }

        private static readonly FieldInfo BoundsMemo = typeof(Recording).GetField("boundsMemo", AnyInstance);

        /// <summary>Throws away everything the pass kept from the frame before.</summary>
        private static void DropEverythingKept(Flight flight)
        {
            foreach (Recording rec in flight.Rows)
                BoundsMemo.SetValue(rec, null);
            CommittedChainIndexScope.ResetForTesting();
            Field("skipReasonLogKeys").SetValue(flight.Host, new ParsekFlightPlaybackHost.GhostSkipReasonLogKey[0]);
        }

        private static readonly FieldInfo[] FlagFields = typeof(TrajectoryPlaybackFlags).GetFields(AnyInstance);
        private static readonly FieldInfo[] InputFields = typeof(GhostCommNetEligibilityInput).GetFields(AnyInstance);

        private static void Describe(StringBuilder into, FieldInfo[] fields, object row)
        {
            foreach (FieldInfo field in fields)
            {
                object value = field.GetValue(row);
                into.Append(field.Name).Append('=')
                    .Append(value is double d ? d.ToString("R", IC) : Convert.ToString(value, IC)).Append(' ');
            }
        }

        private sealed class StepResult
        {
            internal string Name;
            internal string[] Rows;
            internal string[] Log;
        }

        private List<StepResult> Fly(bool keep)
        {
            Assert.NotNull(BoundsMemo);
            Flight flight = Begin();
            var results = new List<StepResult>();
            foreach (Step step in Steps())
            {
                logLines.Clear();
                step.Do(flight);
                // Two frames, the second a repeat, then one past every rate limit's interval.
                for (int frame = 0; frame < 3; frame++)
                {
                    flight.Clock += frame == 2 ? 31.0 : 0.02;
                    if (!keep)
                        DropEverythingKept(flight);
                    TrajectoryPlaybackFlags[] flags = flight.Pass(flight.Rows, flight.UT, null);
                    if (frame == 1)
                        continue;
                    var inputs = (GhostCommNetEligibilityInput[])Field("ghostCommNetInputs").GetValue(flight.Host);
                    var rows = new string[flags.Length];
                    for (int i = 0; i < rows.Length; i++)
                    {
                        var text = new StringBuilder();
                        Describe(text, FlagFields, flags[i]);
                        Describe(text, InputFields, inputs[i]);
                        rows[i] = text.ToString();
                    }
                    results.Add(new StepResult
                    {
                        Name = step.Name + (frame == 2 ? " (repeated)" : ""),
                        Rows = rows,
                        Log = logLines.ToArray(),
                    });
                    logLines.Clear();
                }
            }
            return results;
        }

        [Fact]
        public void EveryAnswerAndLogLine_IsTheOneOfAPassThatKeepsNothing()
        {
            Assert.True(TrajectoryBoundsMemo.Usable);
            List<StepResult> dropped = Fly(keep: false);
            List<StepResult> kept = Fly(keep: true);

            Assert.Equal(dropped.Count, kept.Count);
            int stepsThatChangedAnAnswer = 0;
            for (int s = 0; s < dropped.Count; s++)
            {
                string step = dropped[s].Name;
                Assert.Equal(step, kept[s].Name);
                Assert.True(dropped[s].Rows.Length == kept[s].Rows.Length, step + ": row count");
                for (int i = 0; i < dropped[s].Rows.Length; i++)
                    Assert.True(dropped[s].Rows[i] == kept[s].Rows[i],
                        step + ": row " + i.ToString(IC) + "\nkept nothing: " + dropped[s].Rows[i] + "\nkept:         " + kept[s].Rows[i]);
                Assert.True(dropped[s].Log.SequenceEqual(kept[s].Log),
                    step + ": log\nkept nothing:\n" + string.Join("\n", dropped[s].Log.Except(kept[s].Log))
                    + "\nkept:\n" + string.Join("\n", kept[s].Log.Except(dropped[s].Log)));
                if (s > 0 && !dropped[s].Rows.SequenceEqual(dropped[s - 1].Rows))
                    stepsThatChangedAnAnswer++;
            }
            // The steps are worth comparing only while they change what the pass answers.
            Assert.True(stepsThatChangedAnAnswer >= 70, stepsThatChangedAnAnswer.ToString(IC));
        }

        /// <summary>The pass counts a run of neighbours with one spawn-suppression reason at once;
        /// the summary line has the counts of a row-by-row count.</summary>
        [Fact]
        public void SpawnSuppressedSummary_CountsEveryRowUnderItsReason()
        {
            Flight flight = Begin();
            flight.Pass(flight.Rows, 1.0, null);
            // Three neighbours of three kinds, and a last row alone with its reason.
            flight.Rows[1].VesselSpawned = true;
            flight.Rows[2].VesselSpawned = true;
            Recording last = flight.Rows.Last(r => !r.IsDebris);
            last.VesselDestroyed = true;
            flight.Clock += 31.0;
            logLines.Clear();
            TrajectoryPlaybackFlags[] flags = flight.Pass(flight.Rows, flight.UT, null);

            var expected = new Dictionary<string, int>();
            int total = 0;
            for (int i = 0; i < flags.Length; i++)
            {
                Recording rec = flight.Rows[i];
                Assert.NotEqual(GhostPlaybackSkipReason.HistoricalNotReplayed, flags[i].skipReason);
                if (rec.IsDebris || flags[i].needsSpawn)
                    continue;
                string reason = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false, null, true).reason;
                expected.TryGetValue(reason, out int n);
                expected[reason] = n + 1;
                total++;
            }
            Assert.True(expected.Count >= 4, expected.Count.ToString(IC));
            Assert.Contains(logLines, l => l.Contains(ParsekFlight.BuildSpawnSuppressedSummary(total, expected)));
        }
    }
}
