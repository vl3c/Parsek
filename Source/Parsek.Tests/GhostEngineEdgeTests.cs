using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// When a ghost's engine started or stopped (todo WATERFALL-CURVE-AT-SEPARATION): Avalanche draws a
    /// separation motor's whole flame by a curve that runs from the ignition, and the recording of a
    /// dropped piece begins with the motor already lit.
    /// </summary>
    [Collection("Sequential")]
    public class GhostEngineEdgeTests : IDisposable
    {
        private const uint Pid = 4242u;
        private const uint OtherPid = 777u;
        private const float CurveSeconds = 4f;

        public GhostEngineEdgeTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static PartEvent On(double ut, uint pid = Pid)
            => new PartEvent { ut = ut, eventType = PartEventType.EngineIgnited, partPersistentId = pid, value = 1f };

        private static PartEvent Off(double ut, uint pid = Pid)
            => new PartEvent { ut = ut, eventType = PartEventType.EngineShutdown, partPersistentId = pid };

        private static Recording Row(double startUT, double endUT, params PartEvent[] events)
        {
            var rec = new Recording { ExplicitStartUT = startUT, ExplicitEndUT = endUT };
            rec.PartEvents.AddRange(events);
            return rec;
        }

        // A ghost of one engine whose plume is a curve from the ignition, or from the flameout.
        private static GhostPlaybackState Ghost(bool ignition = true)
        {
            var engine = new EngineGhostInfo { partPersistentId = Pid };
            var plan = new WaterfallPlumeModulePlan();
            plan.controllers.Add(new WaterfallControllerPlan
            {
                name = "firing", input = WaterfallPlumeInput.EngineEvent, onIgnition = ignition, eventDuration = CurveSeconds,
                curve = new List<WaterfallCurveKey>
                {
                    new WaterfallCurveKey { time = 0f, value = 0f, inTangent = 0.25f, outTangent = 0.25f },
                    new WaterfallCurveKey { time = CurveSeconds, value = 1f, inTangent = 0.25f, outTangent = 0.25f },
                },
            });
            var set = new WaterfallPlumeSet
            {
                plan = plan,
                controllers = new[] { new WaterfallPlumeController { plan = plan.controllers[0], engine = engine } },
            };
            return new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo> { [FlightRecorder.EncodeEngineKey(Pid, 0)] = engine },
                waterfallPlumes = GhostWaterfallPlumes.From(new List<WaterfallPlumeSet> { set }),
            };
        }

        private static GhostPlaybackState Bind(GhostPlaybackState state, Recording rec,
            Func<Recording, Recording> chain = null, Func<Recording, Recording> split = null)
        {
            GhostPlaybackLogic.BindEngineEdges(state, rec, chain ?? (r => null), split ?? (r => null));
            return state;
        }

        // The walk from the first event, as playback runs it at spawn, on a new loop cycle and after a scrub.
        private static void Walk(GhostPlaybackState state, Recording rec, double ut)
        {
            EngineGhostInfo engine = state.engineInfos.Values.First();
            engine.currentPower = 0f;
            GhostPlaybackLogic.RestartEngineEdges(state);
            state.partEventIndex = 0;
            foreach (PartEvent e in rec.PartEvents.Where(e => e.ut <= ut))
            {
                if (e.partPersistentId == Pid) engine.currentPower = e.value;
                GhostPlaybackLogic.ApplyEngineEdgeEvent(state, e, rec.StartUT);
                state.partEventIndex++;
            }
        }

        // What the curve shows: the seconds since the ignition over its length, 0 when it does not play.
        private static double Curve(GhostPlaybackState state, double ut)
        {
            WaterfallPlumeEval.Update(state.waterfallPlumes.sets[0], new WaterfallPlumeFrame { deltaTime = 0.02f, ut = ut });
            return state.waterfallPlumes.sets[0].controllers[0].values[0];
        }

        private static void Near(double expected, double actual) => Assert.InRange(actual, expected - 0.01, expected + 0.01);

        private static double At(GhostPlaybackState state, Recording rec, double ut)
        {
            Walk(state, rec, ut);
            return Curve(state, ut);
        }

        [Fact]
        public void AnIgnitionInFlight_PlaysFromItsRecordedMomentAndIsOverAfterTheCurve()
        {
            Recording rec = Row(100, 300, Off(100), On(150));
            GhostPlaybackState g = Bind(Ghost(), rec);
            Near(0, At(g, rec, 149));
            Near(0.25, At(g, rec, 151));
            Near(0.75, Curve(g, 153));
            Near(0, Curve(g, 154.1));
            Near(0, Curve(g, 250));
        }

        // The fault: the motor fires as the stage comes off, and the stage's recording begins lit.
        [Fact]
        public void ADroppedPieceWithItsMotorLit_PlaysFromTheSplit()
        {
            Recording ship = Row(100, 500, Off(100));
            Recording stage = Row(200, 260, On(200.02));
            GhostPlaybackState g = Bind(Ghost(), stage, split: r => r == stage ? ship : null);
            Near(0.25, At(g, stage, 201.02));
            Near(0, At(g, stage, 210));
            // The ship's rows say nothing of the engine: it did not burn there either.
            g = Bind(Ghost(), stage, split: r => r == stage ? Row(100, 500, On(100, OtherPid)) : null);
            Near(0.25, At(g, stage, 201.02));
        }

        // The recorder saw the motor light on the ship before the stage was gone.
        [Fact]
        public void ADroppedPiecesMotorThatTheShipLit_PlaysFromThatMoment()
        {
            Recording ship = Row(100, 500, Off(100), On(199));
            Recording stage = Row(200, 260, On(200));
            GhostPlaybackState g = Bind(Ghost(), stage, split: r => r == stage ? ship : null);
            Near(0.5, At(g, stage, 201));
        }

        [Fact]
        public void ALongBurnThatGoesOnThroughASplitOrARowCut_DoesNotFlashAgain()
        {
            Recording launch = Row(100, 200, Off(100), On(110));
            Recording after = Row(200, 400, On(200));
            Near(0, At(Bind(Ghost(), after, split: r => r == after ? launch : null), after, 200.5));
            Near(0, At(Bind(Ghost(), after, chain: r => r == after ? launch : null), after, 200.5));
            // Burning already when the first row began: nobody knows since when.
            Recording burning = Row(100, 200, On(100));
            Near(0, At(Bind(Ghost(), after, chain: r => r == after ? burning : null), after, 200.5));
            Near(0, At(Bind(Ghost(), burning), burning, 100.5));
        }

        // An undock or an EVA under thrust: the recorder closes the row with a shutdown of its own for each
        // engine still burning, and the next row begins with the engine lit.
        [Fact]
        public void AnEngineThatBurnsThroughARowsEnd_NeverStopped()
        {
            Recording Closed(double endUT, params PartEvent[] events)
            {
                Recording row = Row(100, endUT, events);
                row.PartEvents.AddRange(FlightRecorder.EmitTerminalEngineAndRcsEvents(
                    new HashSet<ulong> { FlightRecorder.EncodeEngineKey(Pid, 0) }, null, null, null, endUT - 0.02, "Recorder"));
                Assert.Equal(PartEventType.EngineShutdown, row.PartEvents.Last().eventType);
                return row;
            }
            Recording after = Row(200, 400, On(200), Off(300), On(320));
            GhostPlaybackState Next(Recording before, bool ignition = true)
                => Bind(Ghost(ignition), after, split: r => r == after ? before : null);
            Recording longBurn = Closed(200, Off(100), On(110));
            GhostPlaybackState g = Next(longBurn);
            Near(0, At(g, after, 201));
            Near(0.25, At(g, after, 321));
            // Lit inside the curve: it goes on with it. Its true stop still counts.
            Near(0.5, At(Next(Closed(200, Off(100), On(199))), after, 201));
            Near(0, At(Next(longBurn, ignition: false), after, 201));
            Near(0.25, At(Next(longBurn, ignition: false), after, 301));
            // The next row says the engine is off: it stopped with the cut, and a later start is one.
            Recording off = Row(200, 400, Off(200), On(200.3));
            Near(0.25, At(Bind(Ghost(false), Row(200, 400, Off(200)), split: r => longBurn), Row(200, 400, Off(200)), 201));
            Near(0.25, At(Bind(Ghost(), off, split: r => r == off ? longBurn : null), off, 201.3));
        }

        // Waterfall plays an ignition curve to its end; Pasiphae's motor burns 2.7 s of its 4 s.
        [Fact]
        public void AMotorThatBurnsOutInsideTheCurve_KeepsItsFlameToTheEndOfIt()
        {
            Recording rec = Row(100, 300, Off(100), On(150), Off(152.7));
            GhostPlaybackState g = Bind(Ghost(), rec);
            Near(0.875, At(g, rec, 153.5));
            Near(0, At(g, rec, 155));
            // The stage is cut off after the burnout: its own recording goes on with the flame.
            Recording stage = Row(153, 260, Off(153));
            Near(0.875, At(Bind(Ghost(), stage, split: r => r == stage ? rec : null), stage, 153.5));
        }

        // A cut within the curve: the later row goes on where the earlier one stopped.
        [Fact]
        public void ARowCutInTheMiddleOfTheCurve_GoesOnWithIt()
        {
            Recording first = Row(100, 201, Off(100), On(200));
            Recording second = Row(201, 260, On(201));
            Near(0.5, At(Bind(Ghost(), second, chain: r => r == second ? first : null), second, 202));
        }

        // A Re-Fly attempt flies a vessel loaded from a save; a launch and a dock have no row before.
        [Fact]
        public void ARowThatBeginsLitWithNoSplitBefore_DoesNotFlash()
        {
            Recording rec = Row(200, 260, On(200.2), Off(210), On(220));
            GhostPlaybackState g = Bind(Ghost(), rec);
            Near(0, At(g, rec, 201));
            Near(0.25, At(g, rec, 221));
        }

        [Fact]
        public void ALoopAScrubAHiddenStretchAndALateWatch_ShowWhatTheMomentShows()
        {
            Recording rec = Row(100, 300, Off(100), On(150));
            GhostPlaybackState g = Bind(Ghost(), rec);
            Near(0, At(g, rec, 280));
            // The next cycle: the reset puts the engine off, then the walk starts again.
            GhostPlaybackLogic.ResetForLoopCycle(g, 1);
            Assert.False(g.engineInfos.Values.First().edge.lit);
            Near(0, Curve(g, 100));
            Near(0.25, At(g, rec, 151));
            // Hidden and shown again, in the curve and long after it.
            GhostPlaybackLogic.HideWaterfallPlumes(g);
            Near(0.5, Curve(g, 152));
            GhostPlaybackLogic.HideWaterfallPlumes(g);
            Near(0, Curve(g, 200));
            // Entered in the middle of the burn, and scrubbed back into the curve.
            g = Bind(Ghost(), rec);
            Near(0, At(g, rec, 200));
            Near(0.75, At(g, rec, 153));
        }

        [Fact]
        public void ABoosterDroppedAfterBurnout_KeepsItsTailOff()
        {
            Recording ship = Row(100, 500, On(100), Off(198));
            Recording booster = Row(199, 260, Off(199));
            GhostPlaybackState g = Bind(Ghost(ignition: false), booster, split: r => r == booster ? ship : null);
            Near(0.5, At(g, booster, 200));
            Near(0, At(g, booster, 203));
            // One that never burned has no tail-off.
            Recording idle = Row(100, 500, Off(100));
            Near(0, At(Bind(Ghost(ignition: false), booster, split: r => r == booster ? idle : null), booster, 200));
        }

        // A piece with no engine event at all plays its engines running (the orphan auto-start).
        [Fact]
        public void APieceWithNoEngineEvent_TakesTheIgnitionOfTheShipOrPlaysNone()
        {
            Recording piece = Row(200, 260);
            GhostPlaybackState g = Bind(Ghost(), piece, split: r => r == piece ? Row(100, 500, Off(100), On(199)) : null);
            g.engineInfos.Values.First().currentPower = 1f;
            Near(0.5, Curve(g, 201));
            g = Bind(Ghost(), piece);
            g.engineInfos.Values.First().currentPower = 1f;
            Near(0, Curve(g, 201));
        }

        [Fact]
        public void AnEngineWhosePartLeftTheGhost_PlaysNothing()
        {
            Recording rec = Row(100, 300, Off(100), On(150));
            GhostPlaybackState g = Bind(Ghost(), rec);
            Near(0.25, At(g, rec, 151));
            GhostPlaybackLogic.ClearTrackedEnginePowerForPart(g, Pid);
            Near(0, Curve(g, 151));
        }

        // A handed-over ghost is bound again with its walk at the start; the photo tool binds after it.
        [Fact]
        public void ABindAfterTheWalk_StepsTheEventsAlreadyConsumed()
        {
            Recording rec = Row(100, 300, Off(100), On(150));
            GhostPlaybackState g = Bind(Ghost(), rec);
            Walk(g, rec, 151);
            Bind(g, rec);
            Near(0.25, Curve(g, 151));
        }

        [Fact]
        public void AGhostWithoutSuchACurve_KeepsNoTimes()
        {
            GhostPlaybackState g = Ghost();
            g.waterfallPlumes.usesEngineEvents = false;
            Recording rec = Row(100, 300, Off(100), On(150));
            Bind(g, rec);
            Walk(g, rec, 151);
            Assert.False(g.engineInfos.Values.First().edge.known);
        }

        [Fact]
        public void Rows_GoBackAlongTheChainAndIntoTheShip_AndTellWhereASplitWas()
        {
            Recording launch = Row(0, 10), head = Row(10, 20), stage = Row(15, 30), tail = Row(30, 40);
            Func<Recording, Recording> chain = r => r == head ? launch : r == tail ? stage : null;
            Func<Recording, Recording> split = r => r == stage ? head : null;
            List<Recording> rows = GhostPlaybackLogic.CollectEngineEdgeRows(tail, chain, split, out List<bool> atSplit);
            Assert.Equal(new[] { launch, head, stage }, rows);
            Assert.Equal(new[] { false, false, true, false }, atSplit);
            // A loop in the links ends the search.
            rows = GhostPlaybackLogic.CollectEngineEdgeRows(tail, r => r == tail ? stage : tail, null, out atSplit);
            Assert.Equal(new[] { stage }, rows);
            Assert.Equal(rows.Count + 1, atSplit.Count);
            Assert.Empty(GhostPlaybackLogic.CollectEngineEdgeRows(null, chain, split, out atSplit));
            Assert.Equal(new[] { false }, atSplit);
        }

        // The appliers around the walk write Unity objects, so its calls are pinned in the source.
        [Fact]
        public void Wiring_SpawnHandoverWalkAndFrames()
        {
            string walk = Code("GhostPlaybackLogic.PartEvents.cs");
            int loop = walk.IndexOf("while (evtIdx < rec.PartEvents.Count", StringComparison.Ordinal);
            int restart = walk.IndexOf("RestartEngineEdges(state);", StringComparison.Ordinal);
            int feed = walk.IndexOf("ApplyEngineEdgeEvent(state, evt, trajectoryStartUT);", StringComparison.Ordinal);
            Assert.True(restart > 0 && restart < loop && loop < feed);
            string build = Code("GhostPlaybackLogic.GhostInfo.cs");
            int plumes = build.IndexOf("state.waterfallPlumes = result.waterfallPlumes;", StringComparison.Ordinal);
            Assert.True(plumes > 0 && build.IndexOf("BindEngineEdges(state, traj);", StringComparison.Ordinal) > plumes);
            string handover = Code("GhostPlaybackLogic.SeamHandover.cs");
            Assert.True(handover.IndexOf("BindEngineEdges(state, traj);", StringComparison.Ordinal)
                > handover.IndexOf("ResetHandedOverNumbers(state);", StringComparison.Ordinal));
            Assert.Contains("BindEngineEdges(state, traj, RecordingChainQueries.GetChainPredecessor, GetNozzleGlowSplitParent);",
                Code("GhostPlaybackLogic.EngineEdges.cs"));
            string preview = Code(System.IO.Path.Combine("..", "Controllers", "ParsekFlightPlaybackHost.cs"));
            int ut = preview.IndexOf("previewGhostState.drawnUT = recordingTime;", StringComparison.Ordinal);
            Assert.True(ut > 0 && preview.IndexOf("UpdateWaterfallPlumes(previewGhostState);", StringComparison.Ordinal) > ut);
        }

        private static string Code(string file)
            => SourceScanText.ReadCode(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost", file));
    }
}
