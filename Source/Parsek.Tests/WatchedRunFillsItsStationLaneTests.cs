using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Parsek.TestCommands;
using Parsek.Tests.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Lane RVR-38 with no game: a route that launches back to back, whose watched run fills its station. Every step of the
    /// spec goes through the production route (create, trim, cargo, activate, tick), the flight scene's loop units and the watch's
    /// own decisions, frame by frame, and the spec's patterns are read against the log (todo WATCH-CUT-AT-A-HELD-LAUNCH).
    /// </summary>
    [Collection("Sequential")]
    public class WatchedRunFillsItsStationLaneTests : IDisposable
    {
        private const string Lane = "RVR-38-watched-run-fills-its-station.toml";
        private const string Ship = "5c8476924adb4a1d8bf0215034b69e78";
        private const uint RoverB = 90564594u, RoverA = 4280917262u;
        private const double SaveUT = 410.4, Run = 61.64;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly List<string> lines = new List<string>();

        public WatchedRunFillsItsStationLaneTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            RouteWarpLaneFixtureTests.ResetAll();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
        }

        public void Dispose()
        {
            RouteWarpLaneFixtureTests.ResetAll();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // catches: a pattern no line of the mod matches, a stop of the lane that no longer holds the dock or the end of the
        // countdown, a staging that lets launch 2 leave, and the watch cut at the held launch. The route tick runs once a second,
        // so `phase` moves it against the dock; the game does not say which of the two updates first in a frame.
        [Theory]
        [InlineData(0.0, true)]
        [InlineData(0.0, false)]
        [InlineData(0.35, true)]
        [InlineData(0.7, false)]
        public void TheLane_KeepsTheEndOfTheWatchedRun(double phase, bool routeFirst)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(Lane);
            var flight = new Flight(lines, phase, routeFirst, keep: true);
            flight.Fly(ReplayLaneSpecTests.Steps(spec));

            Assert.Equal(-1, flight.Watched);
            // The next launch after the held one is not reached.
            Assert.InRange(flight.EndedUT - flight.Pressed, Run, Run + 0.5);
            Assert.InRange(flight.LeftUT - flight.Pressed, Run + 5.0, 75.0);
            Assert.True(flight.Now - flight.Pressed < 2.0 * Run - 30.0);
            Assert.Equal(1, flight.Route.CompletedCycles);

            string log = string.Join("\n", lines);
            List<string> required = DepartureTurnLaneSyncTests.Patterns(spec, "required"), forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
            Assert.True(required.Count >= 9 && forbidden.Count >= 9);
            foreach (string p in required)
                Assert.True(Regex.IsMatch(log, p), "no line for " + p + "\n" + Tail());
            foreach (string p in forbidden)
                Assert.False(Regex.IsMatch(log, p), "a green run writes " + p + "\n" + Tail());
        }

        // The same flight with the set the scene published before the fix: the lane is red on its first forbidden watch line.
        [Fact]
        public void WithoutTheKeptRun_TheLaneIsRed()
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(Lane);
            var flight = new Flight(lines, 0.0, true, keep: false);
            flight.Fly(ReplayLaneSpecTests.Steps(spec));
            string log = string.Join("\n", lines);
            Assert.Contains("left the loop unit", DepartureTurnLaneSyncTests.Patterns(spec, "forbidden"));
            Assert.Contains("left the loop unit (its mission flies no copy now)", log);
            Assert.Equal(3, DepartureTurnLaneSyncTests.Patterns(spec, "required").Count(p => !Regex.IsMatch(log, p)));
        }

        // Rover A at 200 of 400 has room for the watched run and for some of the next one: the staging is what holds launch 2.
        [Fact]
        public void WithRoomForTwoRuns_TheNextShipLeaves()
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(Lane);
            var flight = new Flight(lines, 0.0, true, keep: true) { RoomAtA = 200.0 };
            flight.Fly(ReplayLaneSpecTests.Steps(spec));
            Assert.DoesNotContain(lines, l => l.Contains("ended run kept for the watch") || l.Contains(" loopCycle=1 HELD "));
        }

        private string Tail() => string.Join("\n", lines.Where(l => l.Contains("CameraFollow") || l.Contains("WatchEnd")
            || l.Contains("LaunchCheck") || l.Contains("MissionLoopFirstRun") || l.Contains("MISSIONMARK") || l.Contains("readvessel")));

        /// <summary>The steps of the spec over the fixture, a frame of the flight scene at a time.</summary>
        private sealed class Flight
        {
            private const double FrameSeconds = 1.0 / 50.0;
            private readonly List<string> log;
            private readonly double phase;
            private readonly bool routeFirst, keep;
            private readonly F.Loaded f = F.Load("rover-relay-c-recorded", RoverRelayCOracleTests.TreeId);
            private readonly RouteLaneCargo env = new RouteLaneCargo
            {
                Resource = "LiquidFuel", FillsUp = true, Vessels = new RouteFillUntilFullTests.World()
            };
            private readonly GhostPlaybackEngine engine = new GhostPlaybackEngine(positioner: null);
            private readonly WatchedRunEnd runEnd = new WatchedRunEnd();
            private GhostPlaybackLogic.LoopUnitSet published, built;
            private string signature;
            private double lastTickUT = -1.0;
            // The watch: the launch it is on, or -2 while it holds at the end of `holds`, and the real seconds of that hold.
            private long watchedLaunch = -1, holds = -1;
            private double heldSeconds;
            private int shown, framesWithNoTarget;
            private bool warps;

            internal double Now = SaveUT, Pressed, EndedUT = double.NaN, LeftUT = double.NaN, RoomAtA = 100.0;
            internal int Watched = -1;
            internal Route Route;

            internal Flight(List<string> log, double phase, bool routeFirst, bool keep)
            {
                this.log = log;
                this.phase = phase;
                this.routeFirst = routeFirst;
                this.keep = keep;
            }

            internal void Fly(List<ReplayLaneSpecTests.Step> steps)
            {
                Stage();
                foreach (ReplayLaneSpecTests.Step s in steps)
                {
                    string Arg(string name) => s.Args.TryGetValue(name, out string v) ? v : null;
                    if (s.Args.ContainsKey("tree")) Assert.Equal(f.Tree.Id, Arg("tree"));
                    switch (s.Cmd)
                    {
                        case "LoadGame":
                            Typed("TestCommands/ParsekTestCommandAddon.cs", "TestCommands",
                                "loadgame complete scene=FLIGHT save=RVR-38 game-loaded=true expected=Flight",
                                "loadgame complete scene=", " game-loaded=true expected=");
                            break;
                        case "RouteCommand":
                            Command(s, Arg);
                            break;
                        case "MissionMark":
                            log.Add("[Parsek][INFO][TestCommands] " + TestCommandMissionMark.FormatMarkMessage(Arg("label"), Now));
                            if (s.Label == "act") Assert.Equal(Pressed, Now);
                            break;
                        case "WarpToUT":
                            Match to = Regex.Match(Arg("ut"), @"^\$\{act\.ut\+([0-9]+)\}$");
                            Assert.True(to.Success, Arg("ut"));
                            To(Pressed + double.Parse(to.Groups[1].Value, IC), double.Parse(Arg("maxRate"), IC));
                            break;
                        case "EnterWatchMode":
                            Watch();
                            break;
                        case "CaptureScreenshot":
                            // Beside the camera's hold, not after it.
                            if (keep && !double.IsNaN(EndedUT)) Assert.Equal(GhostPlaybackEngine.WatchHoldCycleIndex, watchedLaunch);
                            Typed("TestCommands/ParsekTestCommandAddon.CaptureScreenshot.cs", "TestCommands",
                                "capturescreenshot ok label=" + Arg("label"), "capturescreenshot ok label=");
                            break;
                        case "ReadVesselResources":
                            double want = double.Parse(Arg("expect").Split(':')[1], IC), held = env.Amount[RecordedPid(uint.Parse(Arg("pid"), IC))];
                            log.Add("[Parsek][INFO][TestCommands] " + TestCommandReadVesselResources.FormatExpectLine(new ResourceComparison
                            {
                                Resource = "LiquidFuel", Expected = want, Actual = held, Match = Math.Abs(held - want) <= 0.01,
                            }, double.Parse(Arg("tolerance"), IC)));
                            break;
                    }
                }
            }

            private void Stage()
            {
                env.Stage(RoverB, 400.0, 400.0);
                env.Stage(RecordedPid(RoverA), 400.0 - RoomAtA, 400.0);
                env.Install();
                foreach (Recording rec in f.Tree.Recordings.Values)
                    RecordingStore.AddCommittedInternal(rec);
                RecordingStore.CommittedTrees.Add(f.Tree);
                RouteOrchestrator.LoopUnitBodyInfoForTesting = f.Source;
            }

            // The route knows rover A by the number it had when it was flown; the game finds it by its place.
            private static uint RecordedPid(uint pid) => pid == RoverA ? RoverRelayCOracleTests.LanderAPid : pid;

            private IReadOnlyList<Recording> Rows => RecordingStore.CommittedRecordings;

            private void Command(ReplayLaneSpecTests.Step s, Func<string, string> arg)
            {
                switch (arg("action"))
                {
                    case "create":
                        RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(f.Tree, RouteAnalysisLogMode.Quiet);
                        Route = RouteCreationService.CreatePausedFromCandidate(new RouteCandidate { Tree = f.Tree, Analysis = whole },
                            arg("name"), RouteCreationDialog.ComputeRootToUndockSpan(whole, f.Tree), Game.Modes.SANDBOX, Now, null).Route;
                        Assert.NotNull(Route);
                        return;
                    case "trim":
                        Assert.True(TestCommandRouteCommand.TryParseTrimArgs(arg("start"), arg("end"), true, out TestCommandRouteCommand.RouteTrimArgs trim));
                        Assert.True(TestCommandRouteCommand.TryResolveTrimChoice(trim,
                            RouteTrimService.CargoWindowIds(f.Tree, RouteAnalysisEngine.AnalyzeTree(f.Tree, RouteAnalysisLogMode.Quiet)), out RouteTrimChoice choice));
                        RouteTrimApplyOutcome trimmed = RouteTrimService.Apply(Route, choice, Now, Game.Modes.SANDBOX, e => "pid " + e.VesselPersistentId.ToString(IC));
                        Assert.True(trimmed.Applied, trimmed.Refusal + " " + trimmed.RefusalDetail);
                        Assert.Equal(Run, Route.RunSeconds, 3);
                        return;
                    case "cargo":
                        Assert.True(TestCommandRouteCommand.TryParseCargoArgs(Route, arg("item"), arg("stop"), arg("deliver"), arg("spaces"),
                            out TestCommandRouteCommand.RouteCargoArgs cargo, out string refused), refused);
                        Assert.True(RouteCargoConfig.SetDelivers(Route, cargo.StopIndex, cargo.Item, cargo.IsPart, cargo.Deliver.Value));
                        return;
                    case "activate":
                        Now += 5.0;
                        Assert.True(RouteOrchestrator.TryActivate(Route, Now));
                        Pressed = Now;
                        lastTickUT = Now - 1.0 + phase;
                        Scene();
                        GhostPlaybackLogic.LoopUnit unit = Assert.Single(built.UnitsByOwner).Value;
                        // Back to back: the next ship is due as this one docks.
                        Assert.Equal(Pressed, unit.PhaseAnchorUT, 6);
                        Assert.Equal(Run, unit.SpanEndUT - unit.SpanStartUT, 3);
                        Assert.Equal(unit.SpanEndUT - unit.SpanStartUT, unit.CadenceSeconds, 6);
                        return;
                    default:
                        throw new ArgumentException(arg("action"));
                }
            }

            private void To(double ut, double rate)
            {
                Assert.True(ut > Now, "goes back to " + ut.ToString("R", IC));
                while (Now < ut)
                {
                    // The ladder of WarpToUT: 5x while half a real second of it is left.
                    warps = TestCommandWarpToUT.SelectRateIndex(ut - Now, new[] { 1f, 5f, 10f, 50f, 100f }, 4, rate, warps ? 1 : 0) > 0;
                    Now += FrameSeconds * (warps ? 5.0 : 1.0);
                    if (routeFirst) Tick();
                    Scene();
                    if (!routeFirst) Tick();
                }
                warps = false;
            }

            private void Tick()
            {
                if (RouteTickClock.Advance(ref lastTickUT, Now, RouteOrchestrator.CurrentTickIntervalSec) == RouteTickClockStep.Tick)
                    RouteOrchestrator.Tick(Now, env);
            }

            // ParsekFlightPlaybackHost.DriveMissionLoopUnits, and the engine's and the watch's half of the frame.
            private void Scene()
            {
                IReadOnlyList<Mission> missions = RouteGhostDriverSelector.SelectGhostDrivingBackingMissions(RouteStore.CommittedRoutes, Now);
                string now = MissionLoopUnitBuilder.BuildSignature(missions, RecordingStore.CommittedTrees, Rows, 30.0, f.Source);
                if (now != signature)
                    built = MissionLoopUnitBuilder.Build(missions, RecordingStore.CommittedTrees, Rows, 30.0, f.Source).WithFallCopies();
                signature = now;
                GhostPlaybackLogic.LoopUnitSet live = MissionLoopUnitBuilder.ResolveLiveUnits("Flight", built, runEnd.Live ?? published, Now, Rows, missions);
                published = !keep ? live : runEnd.Publish(built, live, published,
                    Watched < 0 ? null : MissionLoopUnitBuilder.WaitingOwners(built, missions, Now),
                    Watched < 0 ? -1 : engine.LoopClockOwnerOf(Watched, Rows),
                    Watched < 0 ? -1L : watchedLaunch >= 0 ? watchedLaunch : watchedLaunch == GhostPlaybackEngine.WatchHoldCycleIndex ? holds : -1L, Now);
                engine.SetLoopUnits(published);
                if (Watched < 0)
                    return;
                if (watchedLaunch >= 0 && !published.IsMember(Watched))
                {
                    Typed("Controllers/ParsekFlightPlaybackHost.cs", "CameraFollow", "Watched mission member #" + Watched.ToString(IC)
                        + " left the loop unit (its mission flies no copy now) - exiting watch before its ghost is torn down",
                        "Watched mission member #", " left the loop unit ", "(its mission flies no copy now)", " - exiting watch before its ghost is torn down");
                    Watched = -1;
                    return;
                }
                if (watchedLaunch >= 0) AskForTheHold();
                else if (watchedLaunch == GhostPlaybackEngine.WatchHoldCycleIndex) Hold();
                else if (++framesWithNoTarget == 3)
                {
                    Watched = -1;
                    LeftUT = Now;
                }
            }

            // The first row of the mission with a ghost, as the verb picks it.
            private void Watch()
            {
                for (int i = 0; i < Rows.Count && Watched < 0; i++)
                    if (Flies(i, Now, out watchedLaunch))
                        Watched = i;
                Assert.Equal(Ship, Rows[Watched].RecordingId);
                Assert.Equal(0L, watchedLaunch);
                Typed("TestCommands/ParsekTestCommandAddon.EnterWatchMode.cs", "TestCommands",
                    "enterwatchmode complete: index=" + Watched.ToString(IC) + " recId=" + Ship, "enterwatchmode complete: index={0} recId=");
            }

            private bool Flies(int row, double ut, out long launch)
                => engine.TryReadUnitMemberFlight(row, ut, Rows[row].StartUT, Rows[row].EndUT, out launch, out bool flies) && flies;

            private void AskForTheHold()
            {
                Recording rec = Rows[Watched];
                Assert.True(published.TryGetUnitForMember(Watched, out GhostPlaybackLogic.LoopUnit unit));
                double end = unit.MemberEndUT(Watched, rec.EndUT);
                GhostPlaybackLogic.UnitMemberRenderDecision decision = GhostPlaybackLogic.DecideUnitMemberRenderAt(
                    unit, Now, unit.MemberStartUT(Watched, rec.StartUT), end, out double loopUT, out long launch, out _);
                if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render)
                {
                    watchedLaunch = launch;
                    return;
                }
                Assert.Equal(WatchedLineEndStep.AskHold, engine.DecideWatchedLineEndStep(Watched, rec,
                    new FrameContext { currentUT = Now, protectedIndex = Watched, protectedLoopCycleIndex = watchedLaunch },
                    unit, decision, loopUT, end, false, launch, Rows));
                Assert.Equal(0L, launch);
                EndedUT = Now;
                log.Add("[Parsek][INFO][CameraFollow] " + GhostPlaybackLogic.FormatWatchedLineEndLine(unit.OwnerIndex, Watched, Ship, launch,
                    rec.TerminalStateValue, loopUT, end, decision == GhostPlaybackLogic.UnitMemberRenderDecision.HiddenInterCycleTail, false));
                watchedLaunch = GhostPlaybackEngine.WatchHoldCycleIndex;
                holds = launch;
                heldSeconds = 0.0;

                // WatchModeController.StartLoopEndCountdownIfTheWatchEnds.
                Assert.True(engine.TryGetUnitThroughLineRoot(Watched, out int root));
                double over = Now + WatchModeController.LineEndHoldRealSeconds * (warps ? 5.0 : 1.0);
                bool fliesNow = Flies(root, Now, out _), fliesThen = Flies(root, over, out long then);
                Assert.True(WatchEndCountdown.CountsAtLoopEnd(true, fliesNow, fliesThen, then, holds));
                if (warps)
                    Typed("Controllers/ParsekPlaybackPolicy.WatchedEndSpawnWarp.cs", "Policy", "Watch end countdown: time warp dropped to 1x: #"
                        + Watched.ToString(IC) + " \"" + rec.VesselName + "\" id=" + Ship + " fromRate=5 fromIndex=1 rails",
                        "Watch end countdown: time warp dropped to 1x: #{0} \\\"{1}\\\" id={2} fromRate={3} fromIndex={4} {5}");
                warps = false;
                WatchLine(WatchEndCountdown.FormatStartLine(WatchEndCountdown.ReasonLoopEnded, Watched, Ship, "C", 0u));
            }

            private void Hold()
            {
                heldSeconds += FrameSeconds;
                Assert.False(Flies(Watched, Now, out long launch));
                Assert.Equal(holds, launch);
                int left = WatchEndCountdown.SecondsLeft(0f, (float)heldSeconds);
                if (left > 0 && left != shown)
                    WatchLine(WatchEndCountdown.FormatTickLine(shown = left, WatchEndCountdown.ReasonLoopEnded, Watched));
                if (left > 0) return;
                WatchLine(WatchEndCountdown.FormatEndLine(WatchEndCountdown.ReasonLoopEnded, Watched, (float)heldSeconds));
                Typed("Controllers/WatchModeController.StationHold.cs", "CameraFollow", "line end hold over: #" + Watched.ToString(IC) + " shownS="
                    + heldSeconds.ToString("F1", IC) + " pastDueS=0.0 station=0", "line end hold over: #{0} shownS={1:F1} pastDueS={2:F1} station={3}");
                watchedLaunch = -1;
            }

            private void WatchLine(string line) => log.Add("[Parsek][INFO][" + WatchEndCountdown.Tag + "] " + line);

            // A line only the game writes: every piece of it must stand in the file that writes it.
            private void Typed(string source, string tag, string line, params string[] pieces)
            {
                string text = SourceTextCache.ReadAllText(Path.Combine(SyntheticRecordingTests.ProjectRoot, "Source", "Parsek", source));
                foreach (string p in pieces)
                {
                    Assert.Contains(p, text);
                    Assert.Matches(Regex.Replace(Regex.Escape(p.Replace("\\\"", "\"")), @"\\\{[^}]*}", ".*"), line);
                }
                log.Add("[Parsek][INFO][" + tag + "] " + line);
            }
        }
    }
}
