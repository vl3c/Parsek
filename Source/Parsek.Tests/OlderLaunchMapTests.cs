using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Tests.LoopRules;
using Parsek.Tests.MapRender;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The ship is always drawn (docs/dev/route-and-loop-rules.md), on the map: a launch that is still falling past
    /// the recorded span when the next one leaves keeps its icon, orbit and marker beside the newest launch's, on a
    /// loop unit whose cycles are not uniform. Which launches, where each one is, and each one's own turn of the body.
    /// </summary>
    [Collection("Sequential")]
    public class OlderLaunchMapTests : IDisposable
    {
        // Recorded span [31, 140.5], the core [119, 332.4] with its predicted fall. One launch every 150 s from 200,
        // 20 s of waiting cut out: launch n reaches the span end at 289.5 + 150 n and lands at 481.4 + 150 n.
        private const double Anchor = 200, SpanStart = 31, SpanEnd = 140.5, CoreStart = 119, CoreEnd = 332.4;
        private const double FallFrom = 289.5, Period = 150;
        private const int Core = 1;

        public OlderLaunchMapTests() => Reset();

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static GhostPlaybackLogic.LoopUnit Unit(
            double coreEnd = CoreEnd, bool uniform = false, bool launchHold = false)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(SpanStart, SpanEnd),
                [Core] = new GhostPlaybackLogic.LoopUnit.MemberWindow(CoreStart, coreEnd)
            };
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, Core }, SpanStart, SpanEnd, Period, Anchor, Period, windows, null, null, null,
                loiterCuts: uniform ? null : new[] { new GhostPlaybackLogic.LoopCut { StartUT = 60, LengthSeconds = 20 } },
                launchHoldEngaged: launchHold, renderSpanEndUT: coreEnd);
        }

        private static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit unit)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex)).WithFallCopies();

        private static Recording CoreRec(double end = CoreEnd) => new Recording
        {
            RecordingId = "core", VesselName = "Core", ExplicitStartUT = CoreStart, ExplicitEndUT = end
        };

        private static List<(long cycle, double headUT)> Heads(
            GhostPlaybackLogic.LoopUnitSet units, double ut, Recording rec = null, int index = Core)
        {
            var heads = new List<(long cycle, double headUT)>();
            Assert.Equal(GhostMapPresence.TryGetOlderLaunchHeadUTs(rec ?? CoreRec(), index, units, ut, heads), heads.Count > 0);
            return heads;
        }

        // ---- which launches ----

        [Theory]
        [InlineData(199, 0)]     // nothing has left
        [InlineData(349, 0)]     // the first launch is still the newest: the recording's own map vessel
        [InlineData(351, 1)]     // the second has left, the first falls on
        [InlineData(481, 1)]
        [InlineData(482, 0)]     // it has landed
        [InlineData(500.5, 1)]   // the third has left, the second falls on
        public void OlderLaunch_IsOnTheMap_FromTheNextLaunchToItsOwnEnd(double ut, int count)
            => Assert.Equal(count, Heads(SetOf(Unit()), ut).Count);

        [Fact]
        public void OlderLaunch_StandsAtItsOwnFallClock_NotAtTheNewestLaunchs()
        {
            var head = Assert.Single(Heads(SetOf(Unit()), 430));
            Assert.Equal(0, head.cycle);
            Assert.Equal(SpanEnd + (430 - FallFrom), head.headUT, 6);
        }

        [Fact]
        public void SeveralLaunchesFalling_AreAllDrawn_NewestFirst_UpToTheCap()
        {
            const double longEnd = SpanEnd + 100 * Period;
            var heads = Heads(SetOf(Unit(longEnd)), Anchor + 50 * Period + 1, CoreRec(longEnd));
            // the newest launch, on the recording's own vessel, is one of the cap
            Assert.Equal(GhostPlayback.MaxOverlapGhostsPerRecording - 1, heads.Count);
            Assert.Equal(49, heads[0].cycle);
            for (int i = 1; i < heads.Count; i++)
            {
                Assert.Equal(heads[i - 1].cycle - 1, heads[i].cycle);
                Assert.Equal(heads[i - 1].headUT + Period, heads[i].headUT, 6);
            }
        }

        [Fact]
        public void NoOlderLaunch_WhereAnotherPathDrawsThem_OrTheEngineDrawsOneCopy()
        {
            Assert.Empty(Heads(SetOf(Unit(uniform: true)), 430));               // one map vessel per launch already
            Assert.Empty(Heads(SetOf(Unit(launchHold: true)), 430));            // its second ghost is the next launch
            Assert.Empty(Heads(SetOf(Unit()), 430, index: 0));                  // a member with no fall
            Assert.Empty(Heads(GhostPlaybackLogic.LoopUnitSet.Empty, 430));     // no loop
            GhostPlaybackLogic.LoopUnit unit = Unit();
            Assert.True(GhostPlaybackLogic.DrawsOlderLaunches(unit, Core, CoreEnd));
            Assert.False(GhostPlaybackLogic.DrawsOlderLaunches(unit, Core, SpanEnd));
        }

        [Fact]
        public void HiddenRecording_HasNoOlderLaunchOnTheMap()
        {
            Recording rec = CoreRec();
            rec.PlaybackEnabled = false;
            Assert.Empty(Heads(SetOf(Unit()), 430, rec));
        }

        // catches: a supply ship drawn on the map that never left.
        [Theory]
        [InlineData(200.0, 0)]
        [InlineData(350.0, 1)]
        public void LaunchThatStayedHome_IsNotOnTheMap(double stayedHomeUT, int count)
        {
            GhostPlaybackLogic.LoopUnit unit = Unit();
            unit.Launches.SetStayedHome(new[] { stayedHomeUT }, 1.0);
            Assert.Equal(count, Heads(SetOf(unit), 430).Count);
        }

        [Fact]
        public void UniformUnit_LeavesOutTheLaunchThatStayedHome_ButNeverTheNewest()
        {
            GhostPlaybackLogic.LoopUnit unit = Unit(uniform: true);
            GhostPlaybackLogic.LoopUnitSet units = SetOf(unit);
            var committed = new List<Recording>
            {
                new Recording { RecordingId = "a", ExplicitStartUT = SpanStart, ExplicitEndUT = SpanEnd }, CoreRec()
            };
            var heads = new List<(long cycle, double headUT)>();
            Assert.True(GhostMapPresence.TryGetLiveOverlapHeadUTs(committed[Core], Core, committed, units, 445, heads));
            Assert.Equal(new long[] { 0, 1 }, heads.Select(h => h.cycle));

            unit.Launches.SetStayedHome(new[] { 200.0, 350.0 }, 1.0);
            Assert.True(GhostMapPresence.TryGetLiveOverlapHeadUTs(committed[Core], Core, committed, units, 445, heads));
            Assert.Equal(new long[] { 1 }, heads.Select(h => h.cycle));
            Assert.Equal(new long[] { 0 }, GhostMapPresence.CollectLaunchesThatStayedHome(
                committed[Core], Core, units, 0, 1, 445));
            Assert.Null(GhostMapPresence.CollectLaunchesThatStayedHome(
                committed[Core], Core, GhostPlaybackLogic.LoopUnitSet.Empty, 0, 1, 445));
        }

        // ---- the changes ----

        [Fact]
        public void Changes_CreateTheMissingNewestFirst_AndRemoveOnlyWhatIsOver()
        {
            var underWay = new List<(long cycle, double headUT)> { (9, 150), (8, 300), (7, 450) };
            GhostPlaybackLogic.DecideOlderLaunchChanges(
                new List<long> { 8, 3 }, underWay, out List<(long cycle, double headUT)> missing, out List<long> over);
            Assert.Equal(new[] { underWay[0], underWay[2] }, missing);
            Assert.Equal(new long[] { 3 }, over);

            GhostPlaybackLogic.DecideOlderLaunchChanges(new List<long> { 7, 8, 9 }, underWay, out missing, out over);
            Assert.Empty(missing);
            Assert.Empty(over);
        }

        [Fact]
        public void OverlapChanges_ALaunchThatStayedHome_IsRemovedAndTakesNoBudget()
        {
            GhostMapPresence.DecideOverlapInstanceChanges(
                existingCycles: new List<long> { 2 }, firstCycle: 0, lastCycle: 4, spawnBudget: 2,
                toCreate: out List<long> toCreate, toDestroy: out List<long> toDestroy, stayedHome: new List<long> { 2, 3 });
            Assert.Equal(new long[] { 4, 1 }, toCreate);
            Assert.Equal(new long[] { 2 }, toDestroy);
        }

        // ---- the ghosts ----

        [Fact]
        public void OlderLaunchsIcon_IsSampledAtItsOwnClock_AndIsGoneOnceItLanded()
        {
            Recording rec = CoreRec();
            GhostPlaybackLogic.LoopUnitSet units = SetOf(Unit());
            var rows = new List<Recording> { new Recording(), rec };
            Assert.Equal(SpanEnd + (430 - FallFrom),
                GhostMapPresence.ResolveOverlapCycleSampleUT(rec, Core, 0, true, 430, rows, units), 6);
            Assert.True(double.IsNaN(GhostMapPresence.ResolveOverlapCycleSampleUT(rec, Core, 1, true, 430, rows, units)));
            Assert.True(double.IsNaN(GhostMapPresence.ResolveOverlapCycleSampleUT(rec, Core, 0, true, 482, rows, units)));
        }

        // catches: watching or flying to the recording's ship picks an older launch while the newest has no map ghost.
        [Fact]
        public void OlderLaunchsVessel_IsNeverTheRecordingsOwn()
        {
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            vessel.persistentId = 4711;
            GhostMapPresence.StoreOverlapCopy(Core, 0, StateVectorOrbitUpdateCharacterizationTests.Alive(vessel));
            Assert.Equal(4711u, GhostMapPresence.GetGhostVesselPidForRecording(Core));

            MethodInfo mark = typeof(GhostMapPresence).GetMethod(
                "MarkCompanionInstance", BindingFlags.NonPublic | BindingFlags.Static);
            mark.Invoke(null, new object[] { Core, 0L, true });
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(Core));
            Assert.False(GhostMapPresence.HasGhostVesselForRecording(Core));
            Assert.Equal(4711u, GhostMapPresence.GetNewestOverlapInstancePidForRecording(Core));

            mark.Invoke(null, new object[] { Core, 0L, false });
            Assert.Equal(4711u, GhostMapPresence.GetGhostVesselPidForRecording(Core));
        }

        // ---- the map checks know which launch an icon stands for ----

        // Lane FFL-153's first flight (2026-12-29_0823), after its time jump: the recording's own icon went from launch 0 to
        // launch 1, and launch 0 had an icon of its own in the same frame. The tracer called it a jump of 10.5 million km.
        [Theory]
        [InlineData(true, 73039401.8, 102030247.3, true, true)]
        [InlineData(true, 73039401.8, 102030247.3, false, false)] // the ship it stood for is gone from the map
        [InlineData(true, 102030247.3, 73039401.8, true, false)]  // back to an older launch
        [InlineData(true, 73039401.8, 73039402.0, true, false)]   // the same launch
        [InlineData(false, 0.0, 102030247.3, true, false)]
        public void AnIconThatGoesToANewerLaunch_HasNotJumped(
            bool hasPrevious, double before, double now, bool olderDrawn, bool expected)
            => Assert.Equal(expected, MapRenderTrace.IsHandedToANewerLaunch(hasPrevious, before, now, olderDrawn));

        [Fact]
        public void AnOlderLaunch_IsFoundByTheShiftItReplaysAt()
        {
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            vessel.persistentId = 4712;
            GhostMapPresence.StoreOverlapCopy(Core, 0, StateVectorOrbitUpdateCharacterizationTests.Alive(vessel));
            Assert.False(GhostMapPresence.AnOlderLaunchReplaysAtShift(Core, 0.0)); // it has no clock yet
            GhostMapPresence.ghostOrbitEpochShift[4712] = 73039401.8;
            Assert.True(GhostMapPresence.AnOlderLaunchReplaysAtShift(Core, 73039402.0));
            Assert.False(GhostMapPresence.AnOlderLaunchReplaysAtShift(Core, 102030247.3));
            Assert.False(GhostMapPresence.AnOlderLaunchReplaysAtShift(Core + 1, 73039401.8));
        }

        // The same flight in the Tracking Station: launch 0's orbit was held to launch 1's, 6.7 million km away.
        [Fact]
        public void TheCheckOfADrawnOrbit_KnowsTheOrbitsOfAnOlderLaunch()
        {
            string preset = ForgedSave.Prefix + RetouchedFlights.OutOfMoho;
            using (var m = new ReplayLaneModel("pad-runway-pair", ForgedSave.TreeId(preset), forged: preset))
            {
                GhostPlaybackLogic.LoopUnitSet units = m.Units.WithFallCopies(); // as flight and the Tracking Station have it
                GhostMapPresence.NoteMapLoopUnits(units);
                Recording rec = m.Committed.Single(r => r.OrbitSegments.Any(s => s.isPredicted));
                int row = m.Committed.IndexOf(rec);
                double edge = rec.OrbitSegments.Single(s => s.isPredicted && s.bodyName == "Sun").startUT;
                Assert.Equal(1L, LaunchTable.First(m.Unit, 2).Last().Cycle);
                Assert.True(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(m.Unit, 1, out double recordedTo));
                double liveUT = recordedTo + edge - m.Unit.SpanEndUT + 1e6; // launch 1 has left Moho too
                var heads = new List<(long cycle, double headUT)>();
                Assert.True(GhostMapPresence.TryGetOlderLaunchHeadUTs(rec, row, units, liveUT, heads));
                Assert.Equal(0, heads.Single().cycle);
                double headUT = heads[0].headUT;

                OrbitSegment drawn = TrajectoryMath.FindOrbitSegment(
                    GhostMapPresence.ResolveCopyWindowSegments(row, rec, liveUT, units, 0), headUT).Value;
                Assert.True(GhostMapPresence.TryGetOwnLegOfTheLaunch(row, rec, liveUT, headUT, out OrbitSegment? own, 0));
                Assert.Equal(drawn.semiMajorAxis, own.Value.semiMajorAxis, 0);
                Assert.True(GhostMapPresence.TryGetOwnLegOfTheLaunch(row, rec, liveUT, headUT, out OrbitSegment? newest));
                Assert.True(Math.Abs(newest.Value.semiMajorAxis - drawn.semiMajorAxis) > 1e6, "the two launches fly one orbit");
            }
        }

        // ---- the turn of the body belongs to the launch that is drawn ----

        // Launch 0 leaves at 1000 with 1000 s of parking laps left out (its span ends at 2000), launch 1 at 2000 with
        // 1000 s added (MissionLoiterKnobTests.MakeKnobConfig). The member falls 3000 s past the span of 2000.
        private static GhostPlaybackLogic.LoopUnit KnobUnit()
        {
            var knob = new PhasingKnobConfig
            {
                RunStartUT = 100.0, RunEndUT = 1350.0, PeriodSeconds = 250.0, RecordedRevs = 5,
                StaticCuts = new List<GhostPlaybackLogic.LoopCut>(), SpanSeconds = 2000.0,
                ShiftPeriods = new[] { 600.0 }, ShiftTolerances = new[] { 1.0 }, ShiftMin = -4, ShiftMax = 10
            };
            var schedule = new MissionRelaunchSchedule(
                0.0, 1000.0, new double[0], new double[0], 0.0,
                MissionPeriodicity.ScheduleLookaheadMultiples, 0.0, knob);
            return new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, 0, 2000, 3000, 1000, 3000,
                new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
                {
                    [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(0, 5000)
                },
                schedule, null, null, renderSpanEndUT: 5000);
        }

        [Fact]
        public void LaunchOfAHead_IsTheOneWhoseClockStandsThere()
        {
            GhostPlaybackLogic.LoopUnit unit = KnobUnit();
            Assert.Equal(2000, unit.Launches.EndUT(0), 6);
            Assert.True(GhostPlaybackLogic.TryFindOlderLaunchAt(unit, 0, 3000, 3000, out long cycle));
            Assert.Equal(0, cycle);
            Assert.True(GhostPlaybackLogic.TryFindOlderLaunchAt(unit, 0, 3000, 3000.9, out _));   // a stored loop shift
            Assert.False(GhostPlaybackLogic.TryFindOlderLaunchAt(unit, 0, 3000, 2900, out _));    // no launch is there
            Assert.False(GhostPlaybackLogic.TryFindOlderLaunchAt(unit, 0, 3000, 900, out _));     // the newest, in its span
            Assert.False(GhostPlaybackLogic.TryFindOlderLaunchAt(unit, 0, 1999.5, 1999.5, out _));
        }

        // catches: an older ship's orbit and marker jump round the planet when the next launch leaves with other laps.
        [Fact]
        public void OlderLaunch_KeepsItsOwnTurn_WhenTheNextLaunchFliesOtherLaps()
        {
            GhostPlaybackLogic.LoopUnitSet units = SetOf(KnobUnit());
            double Shift(double live, double head)
                => GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(0, live, head, units);
            Assert.Equal(-1000, Shift(1999, 1999), 6);
            Assert.Equal(-1000, Shift(2001, 2001), 6);
            Assert.Equal(-1000, Shift(3000, 3000), 6);
            Assert.Equal(-1000, GhostPlaybackLogic.ResolveCopyMarkerShiftSeconds(0, 3000, units, 3000), 6);
            // the newest launch, before its added laps
            Assert.Equal(0, Shift(2050, 50), 6);
            Assert.Equal(0, GhostPlaybackLogic.ResolveCopyMarkerShiftSeconds(0, 50, units, 2050), 6);
        }

        // catches: a refresh with no fresh Director seed that puts a further launch's vessel on the orbit its caller turned,
        // which leaves out the knob's share, in place of the one the Director's next drive gives it.
        [Fact]
        public void ARefreshedLaunch_IsTurnedAsTheDirectorTurnsIt()
        {
            const uint pid = 70_222u;
            const double live = 4500, head = 1500, shift = live - head; // behind the 1000 s added to launch 1
            using (var bodies = new StockReaimBodies())
            {
                CelestialBody kerbin = bodies["Kerbin"];
                var fall = new OrbitSegment
                {
                    startUT = 1400, endUT = 1900, epoch = 1400, bodyName = "Kerbin", isPredicted = true,
                    semiMajorAxis = 640000, eccentricity = 0.12, meanAnomalyAtEpoch = 2.6
                };
                var rec = new Recording
                {
                    RecordingId = "falls", VesselName = "Falls", ExplicitStartUT = 0, ExplicitEndUT = 1900,
                    TerminalStateValue = TerminalState.Destroyed, OrbitSegments = { fall }
                };
                RecordingStore.AddCommittedInternal(rec);
                ((Dictionary<uint, int>)typeof(GhostMapPresence).GetField("vesselPidToRecordingIndex",
                    BindingFlags.NonPublic | BindingFlags.Static).GetValue(null))[pid] = 0;
                GhostMapPresence.NoteMapLoopUnits(SetOf(KnobUnit()));
                GhostMapPresence.CurrentUTNow = () => live;

                OrbitSegment byTheDirector = GhostMapPresence.TurnDisplayedSegmentForGhost(pid, fall, shift, kerbin, "test");
                OrbitSegment byItsCaller = GhostPlaybackLogic.TurnMapTailSegment(rec, fall, shift, kerbin, "test");
                Assert.True(Math.Abs(byItsCaller.longitudeOfAscendingNode - byTheDirector.longitudeOfAscendingNode) > 1.0);

                var orbit = new Orbit { referenceBody = kerbin };
                Assert.True(GhostMapPresence.PutUnseededOrbitOnLiveClock(pid, 10, orbit, fall, kerbin, shift, () => live));
                Assert.Equal(byTheDirector.longitudeOfAscendingNode, orbit.LAN, 9);
                Assert.Equal(fall.epoch + shift, orbit.epoch, 6);
            }
        }

        [Fact]
        public void LiveTimeOfTheLaunchDrawn_MovesForAnOlderLaunchOnly()
        {
            GhostPlaybackLogic.LoopUnitSet units = SetOf(KnobUnit());
            Assert.InRange(GhostPlaybackLogic.LiveUTOfTheLaunchDrawn(0, units, 3000, 3000), 1999.9, 2000);
            Assert.Equal(3000, GhostPlaybackLogic.LiveUTOfTheLaunchDrawn(0, units, 3000, 900));
            Assert.Equal(3000, GhostPlaybackLogic.LiveUTOfTheLaunchDrawn(5, units, 3000, 3000));
            Assert.Equal(3000, GhostPlaybackLogic.LiveUTOfTheLaunchDrawn(0, null, 3000, 3000));
        }

        // ---- the hookups no headless test can drive ----

        [Fact]
        public void TheSweepAndBothMapScenes_AskForTheOlderLaunches()
        {
            string Read(string folder, string file) => SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(
                System.IO.Path.GetFullPath(System.IO.Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", folder, file))));
            Assert.Contains("|| TryEnsureOlderLaunchInstances(", Read("Ghost", "GhostMapPresence.OverlapInstances.cs"));
            string flight = Read("Controllers", "ParsekFlightMapMarkers.cs");
            Assert.Contains("summary.Drawn += DrawOlderLaunchMarkers(committed, currentUT);", flight);
            Assert.Contains("TryGetOlderLaunchHeadUTs(", flight);
            Assert.Contains("TryGetOlderLaunchHeadUTs(rec, i, loopUnits, currentUT, tsOverlapHeadUtBuffer)",
                Read("Controllers", "ParsekTrackingStation.cs"));
            string probe = Read("MapRender", "MapRenderProbe.cs");
            Assert.Contains("&& !WasHandedToANewerLaunch(pid, dPos)", probe);
            Assert.Contains("prevLoopShift[pid] = GhostMapPresence.GetGhostOrbitEpochShift(pid);", probe);
            Assert.Contains("GhostMapPresence.TryGetOverlapCycleForPid(pid, out int _, out long copyCycle)", probe);
        }
    }
}
