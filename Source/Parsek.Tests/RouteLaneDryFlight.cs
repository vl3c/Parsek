using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Parsek.InGameTests;
using Parsek.Logistics;
using Parsek.TestCommands;
using Xunit;
using Parsek.Tests.LoopRules;
using F = Parsek.Tests.RouteDestinationLockTests;
using W = Parsek.Tests.RouteWarpLaneFixtureTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The steps of a supply route lane over its own fixture, with no game: the production create, activation, tick,
    /// rewind reconcile and Re-Fly bundle, a clock the warps set, and the stations' tanks. The log it leaves is the
    /// production code's own, plus the lines only a live vessel makes, typed after the source they come from.
    /// </summary>
    internal sealed class RouteLaneDryFlight
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Game seconds the steps between the load and the activation take (LSD-17's flight).</summary>
        internal double BootSeconds = 59.6;
        /// <summary>Game seconds from the editor to the launch, and of a scene load at 1x.</summary>
        internal double SceneSeconds = 4.0;
        internal readonly RouteLaneCargo Env = new RouteLaneCargo { Resource = "Ore" };
        internal readonly Dictionary<uint, string> Names = new Dictionary<uint, string>();
        internal readonly Dictionary<uint, double> Capacity = new Dictionary<uint, double>();
        /// <summary>What a vessel held of every other resource when it was first read.</summary>
        internal readonly Dictionary<(uint, string), double> Others = new Dictionary<(uint, string), double>();
        internal double Now;
        /// <summary>A go-back that forgets the routes: only the clock and the tanks are the save's.</summary>
        internal bool RoutesKeepTheirFuture;

        /// <summary>With <c>ghostRenderTracing</c> on: the ghosts near the loaded vessel at an instant, a line each.</summary>
        internal Func<double, IEnumerable<string>> Near;

        /// <summary>With the same setting: the flight ghost census at the end of a step.</summary>
        internal Func<double, string> Census;

        /// <summary>The docks between two instants that the player sees from the station: the <see cref="DockLine"/> of each.</summary>
        internal Func<double, double, IEnumerable<string>> Docked;

        /// <summary>What the scenes draw of the routes, for a lane that reads it.</summary>
        internal RouteShipsLaneScene Drawn;

        /// <summary>In the map with <c>mapRenderTracing</c> on: what the crossing census writes at an instant the lane stops at.
        /// <see cref="Drawn"/> writes it for a flight with several ships.</summary>
        internal Func<double, IEnumerable<string>> Crossed;

        /// <summary>What the flight scene does with the route's launches on a frame: it says when the first one leaves
        /// (<c>MissionLoopUnitBuilder.ResolveLiveUnits</c>).</summary>
        internal Action<double> Frame;

        /// <summary>The vessel the player is in, 0 for none.</summary>
        internal uint Loaded => loaded;

        /// <summary>The world of a flight made from one save, whose stations SetVesselOrbit moves.</summary>
        internal LoopWorld World;

        /// <summary>A station was pushed, or a save with a ship on its way loaded, while the route runs: what is drawn is built again.</summary>
        internal Action<double> Anew;

        /// <summary>The flight a lane makes its route of when its save is no committed fixture.</summary>
        internal RecordingTree Source;
        /// <summary>The part of it the lane's <c>create</c> asks for; null is all of it.</summary>
        internal RouteTrimChoice Trim;

        /// <summary>What a step <c>Do</c> with that name does: a test's own moment, which no lane has a command for.</summary>
        internal Dictionary<string, Action<RouteLaneDryFlight>> Moments;

        private readonly F.Loaded f;
        private readonly ConfigNode savedRoutes;
        private readonly List<string> log;
        private readonly double saveUT;
        private Save launch, split, quick;
        private uint loaded;
        // A far watch has handed back to the loaded ship, so Parsek waits there for the player's first change.
        private bool waitsForAChange;
        private bool tracing, mapTracing, inMap, pushedOnTheWay;
        private string scene = "Flight";

        /// <summary>A save: its routes and route rows, and what the stations held.</summary>
        internal sealed class Save
        {
            internal double UT;
            internal readonly ConfigNode Node = new ConfigNode("PARSEK");
            internal Dictionary<uint, double> Tanks;
        }

        internal RouteLaneDryFlight(F.Loaded f, double saveUT, List<string> log)
        {
            this.f = f;
            this.saveUT = saveUT;
            this.log = log;
            Env.Moved = OnCargoMoved;
        }

        /// <summary>A lane on the routes its save holds.</summary>
        internal RouteLaneDryFlight(ConfigNode held, double saveUT, List<string> log) : this((F.Loaded)null, saveUT, log) { savedRoutes = held; }

        internal static Save Write(double ut, RouteLaneCargo env)
        {
            var s = new Save { UT = ut, Tanks = new Dictionary<uint, double>(env.Amount) };
            RouteStore.SaveRoutesTo(s.Node);
            MissionLoopUnitBuilder.SaveRuns(s.Node, ut);
            return s;
        }

        // What every load does to the session's own launch pins and station readings, and to the world.
        private static void NewScene(Save s, RouteLaneCargo env)
        {
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            foreach (KeyValuePair<uint, double> t in s.Tanks)
                env.Hold(t.Key, t.Value);
        }

        /// <summary>Returns the clock the player lands on: 15 s before the launch.</summary>
        internal static double RewindToLaunch(Save s, RouteLaneCargo env)
        {
            double clock = s.UT - 15.0;
            RouteLoadReconcile.ReconcileAtGoBackRewind(clock, RouteStore.ReadSavedCommittedRoutes(s.Node), s.UT, s.UT,
                RouteEventLog.ReadSavedEvents(s.Node));
            NewScene(s, env);
            return clock;
        }

        /// <summary>Returns the clock the player lands on: the split's own instant.</summary>
        internal static double ReFly(Save s, RouteLaneCargo env)
        {
            ReconciliationBundle bundle = ReconciliationBundle.Capture();
            ReconciliationBundle.Restore(bundle, s.UT, RouteStore.ReadSavedCommittedRoutes(s.Node), s.UT);
            NewScene(s, env);
            return s.UT;
        }

        private double Forgetful(Save s, double lead)
        {
            NewScene(s, Env);
            return s.UT - lead;
        }

        // A line of the running game: every fixed piece of it must stand in the file that writes it.
        private void Typed(string source, string tag, string line, params string[] pieces) => log.Add(TypedLine(source, tag, line, pieces));

        private static string TypedLine(string source, string tag, string line, params string[] pieces)
        {
            string text = SourceTextCache.ReadAllText(Path.Combine(SyntheticRecordingTests.ProjectRoot, "Source", "Parsek", source));
            foreach (string p in pieces)
            {
                Assert.Contains(p, text);
                Assert.Contains(Regex.Replace(p, @"\{[^}]*\}.*$", ""), line);
            }
            return "[Parsek][INFO][" + tag + "] " + line;
        }

        /// <summary>What <c>GhostPlaybackEngine.LogStationDockReached</c> writes of a dock the player sees from the station.</summary>
        /// <param name="away">The recorded distance to the station the ship is at by then: a late one is still on its way.</param>
        internal static string DockLine(LoopRules.AuditRow dock, in GhostPlaybackLogic.LoopUnit unit, double away)
            => TypedLine("Ghost/GhostPlaybackEngine.StationApproach.cs", "StationApproach", "dock reached: member=#" + dock.Event.Member.ToString(IC)
                + " \"ship\" cycle=" + dock.Launch.ToString(IC) + " mode=" + unit.StationApproachOf(dock.Event.Member).Mode + " origin=window-end dockUT="
                + dock.Event.UT.ToString("F2", IC) + " positionUT=0 ghostToStation=" + (dock.MissMeters + away).ToString("F2", IC)
                + "m recorded=" + away.ToString("F2", IC) + "m delta=" + dock.MissMeters.ToString("F2", IC) + "m ",
                "dock reached: member=#", " cycle=", " mode=", " origin=", " dockUT=", " positionUT=", " ghostToStation=", " recorded=", " delta=");

        /// <summary>What <c>GhostPlaybackEngine.LogDockedHold</c> writes when the ship leaves the station it was held on.</summary>
        internal static string HoldEndLine(LoopRules.AuditRow leave, LoopStationApproachPlan held)
            => TypedLine("Ghost/GhostPlaybackEngine.StationDockedHold.cs", "StationApproach", "docked hold end: member=#" + held.CarrierIndex.ToString(IC)
                + " \"ship\" cycle=" + leave.Launch.ToString(IC) + " from=" + held.DockUT.ToString("F2", IC) + " to=" + held.DockedHoldEndUT.ToString("F2", IC)
                + " loopUT=" + leave.Event.UT.ToString("F2", IC) + " station pid=" + held.StationPid.ToString(IC) + " offset=0m next=#" + held.DockedHoldNextIndex.ToString(IC),
                "docked hold ", ": member=#", " cycle=", " from=", " to=", " loopUT=", " station pid=", " offset=", " next=#");

        private void OnCargoMoved(uint pid, string resource, double amount, double before)
        {
            if (resource != Env.Resource)
            {
                if (!Others.TryGetValue((pid, resource), out double first)) return;
                before += first;
            }
            string id = RouteStore.CommittedRoutes.Single(r => r.Stops.Any(s => Env.Pid(s.Endpoint) == pid) || Env.Pid(r.Origin) == pid).Id,
                name = Names[pid], path = " path=" + (pid == loaded ? "loaded" : "unloaded") + " parts=all";
            string Tank(double v) => v.ToString("R", IC);
            if (waitsForAChange && pid == loaded)
                Typed("Controllers/ParsekFlightPostSwitchAutoRecord.cs", "Flight", "Post-switch baseline took route cargo: pid=" + pid.ToString(IC)
                    + " resource=" + resource + " amount=" + Tank(amount) + " - a supply route moved it, not the player",
                    "Post-switch baseline took route cargo: pid=", " resource=", " amount=", " - a supply route moved it, not the player");
            if (amount > 0.0)
                Typed("Logistics/LiveDeliveryWriters.cs", "Route", "Delivery write: route=" + id + " dest=" + name + " pid=" + pid.ToString(IC)
                    + " resource=" + resource + " requested=" + Tank(amount) + " written=" + Tank(amount) + " tankBefore=" + Tank(before)
                    + " tankAfter=" + Tank(before + amount) + " capacity=" + Tank(Capacity[pid]) + path,
                    "Delivery write: route=", " dest=", "pid=", "resource=", " requested=", "written=", "tankBefore=", " tankAfter=", "capacity=", " path=");
            else
                Typed("Logistics/LiveOriginDebitWriters.cs", "Route", "Origin debit: route=" + id + " origin=" + name + " pid=" + pid.ToString(IC)
                    + " resource=" + resource + " requested=" + Tank(-amount) + " debited=" + Tank(-amount) + " tankBefore=" + Tank(before)
                    + " tankAfter=" + Tank(before + amount) + path,
                    "Origin debit: route=", " origin=", "debited=", "tankBefore=", " tankAfter=", "path=");
        }

        private void Info(string message) => log.Add("[Parsek][INFO][TestCommands] " + message);

        private void To(double ut, double rate)
        {
            Assert.True(ut > Now, "a warp back: " + ut.ToString("R", IC) + " from " + Now.ToString("R", IC));
            if (RouteStore.CommittedRoutes.Count > 0 && Drawn != null && rate <= 1.0)
                for (double at = Now; at < ut; at += 1.0)
                {
                    W.TickTo(at, Math.Min(ut, at + 1.0), 1.0, rate, Env);
                    Drawn.Look(Math.Min(ut, at + 1.0), scene);
                }
            else if (RouteStore.CommittedRoutes.Count > 0)
                W.TickTo(Now, ut, Math.Max(1.0, rate * (rate > 50000.0 ? 0.2 : 0.02)), rate, Env); // a slow frame at the top rate, for the test's own time
            for (double at = Now; tracing && Near != null && at < ut; at += 2.0)
                foreach (string line in Near(at))
                    log.Add("[Parsek][VERBOSE][GhostNearVessel] " + line);
            if (Frame != null)
                for (double at = Now; at < ut; at += Math.Max(0.5, (ut - Now) / 200.0))
                    Frame(at);
            if (tracing && Census != null)
                log.Add("[Parsek][VERBOSE][" + FlightGhostCensus.LogTag + "] " + Census(ut));
            foreach (string line in Docked?.Invoke(Now, ut) ?? Enumerable.Empty<string>())
                log.Add(line);
            Now = ut;
            Drawn?.Look(Now, scene);
            if (inMap && mapTracing && Drawn == null && Crossed != null)
                foreach (string line in Crossed(ut))
                    log.Add("[Parsek][VERBOSE][MapRender] " + line);
        }

        // An in-session load: into the scene the step asks for.
        private void SceneLoaded(string into)
        {
            if (Drawn == null) return;
            Drawn.NewScene();
            scene = into == null ? "Flight" : into == "trackstation" ? "TrackingStation" : throw new ArgumentException(into);
            Drawn.Look(Now, scene);
            if (into != null)
                Typed("Controllers/ParsekTrackingStation.cs", "TrackingStation", "ParsekTrackingStation initialized: created " + Drawn.OnTheMap(Now).ToString(IC)
                    + " ghost vessel(s), fixed 0 orbit renderer(s), ", "ParsekTrackingStation initialized: created ", " ghost vessel(s), ");
            Typed("TestCommands/ParsekTestCommandAddon.cs", "TestCommands", "loadgame complete scene=" + (into == null ? "FLIGHT" : "TRACKSTATION")
                + " save=s game-loaded=true expected=" + scene, "loadgame complete scene=", " game-loaded=true expected=");
        }

        // TimeJumpManager.ExecuteJump: the clock is set, the route tick is told, and the next one flies what the skipped time
        // owes. A loaded ship in orbit keeps its place meanwhile and its orbit is told anew, so a station jumped beside
        // is no longer where its route meets it; every other ship flies on.
        private void Jump(string ut)
        {
            double target = TestCommandTimeJump.ResolveTargetUt(Now, ut, null, out string error);
            Assert.True(error == null && TestCommandTimeJump.IsForwardJump(Now, target), "a jump refused: " + ut + " from " + Now.ToString("R", IC) + " " + error);
            Assert.False(loaded != 0u && RouteStore.CommittedRoutes.Any(r => Env.Pid(r.Origin) == loaded || r.Stops.Any(x => Env.Pid(x.Endpoint) == loaded)),
                "a jump beside a station of the route moves it on its orbit: " + ut);
            ParsekLog.ResetRateLimitsForTesting(); // the stop before a jump lasts longer than any of them
            RouteOrchestrator.NoteTimeJump("epoch-shift", Now, target);
            Now = target;
            RouteOrchestrator.Tick(Now, Env);
            Frame?.Invoke(Now);
            Drawn?.Look(Now, scene);
            Typed("TestCommands/ParsekTestCommandAddon.TimeJumpKscAction.cs", "TestCommands", "timejump complete reachedUT=" + Now.ToString("R", IC),
                "timejump complete reachedUT=");
        }

        private void Relocated(double clock)
        {
            Now = clock;
            ParsekLog.ResetRateLimitsForTesting();
            W.BuildDrawnUnit(f, RouteStore.CommittedRoutes.Single(), Now);
        }

        internal void Fly(IEnumerable<ReplayLaneSpecTests.Step> steps)
        {
            foreach (ReplayLaneSpecTests.Step s in steps)
            {
                string Arg(string name) => s.Args.TryGetValue(name, out string v) ? v : null;
                switch (s.Cmd)
                {
                    case "EnterMapView":
                        inMap = true;
                        break;
                    case "LoadGame":
                        inMap = false;
                        loaded = Arg("focusPid") == null ? 0u : uint.Parse(Arg("focusPid"), IC);
                        waitsForAChange = false;
                        if (quick != null)
                        {
                            RouteStore.LoadRoutesFrom(quick.Node);
                            NewScene(quick, Env);
                            Now = quick.UT;
                            if (pushedOnTheWay)
                            {
                                LoopFlight.ForgetBuilds();
                                MissionLoopUnitBuilder.LoadRuns(quick.Node);
                                Anew(Now);
                            }
                            SceneLoaded(Arg("scene"));
                            To(Now + SceneSeconds, 1.0);
                            break;
                        }
                        Assert.Equal("persistent", Arg("name"));
                        Now = saveUT;
                        if (savedRoutes == null) break;
                        RouteStore.LoadRoutesFrom(savedRoutes);
                        // The cold load: a run under way in the save is finished on the timing it was started with.
                        RouteLoadReconcile.CountTodaysTimingFrom(RouteStore.CommittedRoutes, saveUT);
                        To(Now + BootSeconds, 1.0);
                        break;
                    case "FarWatch":
                        waitsForAChange |= Arg("op") == "stop";
                        break;
                    case "SaveGame":
                        quick = Write(Now, Env);
                        break;
                    case "SetSetting":
                        if (Arg("name") == "ghostRenderTracing") tracing = Arg("value") == "true";
                        if (Arg("name") == "mapRenderTracing") mapTracing = Arg("value") == "true";
                        break;
                    case "MissionMark":
                        Info(TestCommandMissionMark.FormatMarkMessage(Arg("label"), Now));
                        break;
                    case "ListHandles":
                        if (Arg("kind") != "routes") break;
                        var rows = (List<RouteRow>)typeof(ParsekTestCommandAddon).GetMethod(
                            "GatherRouteRows", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
                        foreach (string l in TestCommandListHandles.RouteLogLines(
                                     TestCommandListHandles.BuildRoutesPayload(rows, RouteStore.DormantRoutes.Count), ListHandlesKind.Routes))
                            Info(l);
                        break;
                    case "ReadVesselResources":
                        string[] want = Arg("expect").Split(':');
                        double expected = double.Parse(want[1], IC), held;
                        var tank = (uint.Parse(Arg("pid"), IC), want[0]);
                        if (want[0] == Env.Resource) held = Env.Amount[tank.Item1];
                        else
                        {
                            if (!Others.ContainsKey(tank)) Others[tank] = expected; // the first read is the fixture's
                            held = Others[tank] + (Env.Others.TryGetValue(tank, out double net) ? net : 0.0);
                        }
                        Info(TestCommandReadVesselResources.FormatExpectLine(new ResourceComparison
                        {
                            Resource = want[0], Expected = expected, Actual = held,
                            Match = Math.Abs(held - expected) <= double.Parse(Arg("tolerance"), IC),
                        }, double.Parse(Arg("tolerance"), IC)));
                        break;
                    case "RouteCommand":
                        Command(Arg("action"), Arg("name") ?? Arg("route"), Arg("partner"), Arg("cadence"));
                        break;
                    case "WarpToUT":
                        To(double.Parse(Arg("ut"), IC), double.Parse(Arg("maxRate"), IC));
                        break;
                    case "TimeJump":
                        Jump(Arg("ut"));
                        break;
                    case "Do":
                        Moments[Arg("name")](this);
                        break;
                    case "SetVesselOrbit":
                        if (Arg("op") == "shift")
                            Pushed(uint.Parse(Arg("pid"), IC), Number(s, "dSma"), Number(s, "dInc"));
                        else
                            MoveStation(uint.Parse(Arg("pid"), IC), Arg("op"), Arg("dDeg"));
                        break;
                    case "LaunchFromEditor":
                    case "ExitToSpaceCenter":
                        loaded = 0u;
                        inMap = false;
                        To(Now + SceneSeconds, 1.0);
                        break;
                    case "StartRecording":
                        To(Now + 1.0, 1.0);
                        launch = Write(Now, Env);
                        Typed("Recording/FlightRecorder.StartRecording.cs", "Recorder", "Captured rewind save at UT " + Now.ToString(IC)
                            + ": vessel \"" + "V" + "\" in PRELAUNCH (save: parsek_rw_1)", "Captured rewind save at UT ");
                        break;
                    case "PartAction":
                        To(Now + 1.0, 1.0);
                        split = Write(Now, Env);
                        break;
                    case "InvokeRewindToLaunch":
                        Relocated(RoutesKeepTheirFuture ? Forgetful(launch, 15.0) : RewindToLaunch(launch, Env));
                        Typed("TestCommands/ParsekTestCommandAddon.InvokeRewindToLaunch.cs", "TestCommands",
                            "invokerewindtolaunch complete rec=r tree=t adjustedUT=" + Now.ToString("F1", IC) + " elapsed=3.0s",
                            "invokerewindtolaunch complete rec=", "adjustedUT=", "elapsed=");
                        To(Now + 1.0, 1.0);
                        break;
                    case "InvokeRewind":
                        Relocated(RoutesKeepTheirFuture ? Forgetful(split, 0.0) : ReFly(split, Env));
                        To(Now + 1.0, 1.0);
                        break;
                }
            }
        }

        // The seam's create, on the flight the game holds committed.
        private static Route CreatePaused(RecordingTree tree, double ut, RouteTrimChoice trim)
        {
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(tree, trim == null ? RouteAnalysisLogMode.Quiet : RouteAnalysisLogMode.Diagnostic, trim);
            Assert.True(whole.IsEligible, whole.Status + " " + whole.RejectDetail);
            Route route = RouteCreationService.CreatePausedFromCandidate(new RouteCandidate { Tree = tree, Analysis = whole }, "Lane",
                RouteCreationDialog.ComputeRootToUndockSpan(whole, tree), Game.Modes.SANDBOX, ut, trim).Route;
            Assert.NotNull(route);
            return route;
        }

        // A push from before the route is made (RouteTimelineLaneTests.FlyFromCreate): the world has the station there already.
        private void Pushed(uint pid, double metres, double degrees)
        {
            Assert.True(World != null && pid != loaded);
            if (RouteStore.CommittedRoutes.Count > 0)
            {
                OrbitSegment before = World.StationOrbit(pid);
                World.ShiftStation(pid, Now, metres, degrees);
                Info(PushLine(World, pid, Names[pid], Now, before, metres, degrees));
                pushedOnTheWay = true;
                Anew(Now);
                return;
            }
            OrbitSegment was = World.StationOrbit(pid);
            was.semiMajorAxis -= metres;
            was.inclination -= degrees;
            Info(PushLine(World, pid, Names[pid], Now, was, metres, degrees));
        }

        internal static double Number(ReplayLaneSpecTests.Step step, string name)
            => step.Args.TryGetValue(name, out string v) ? double.Parse(v, IC) : 0.0;

        /// <summary>What the seam's op=shift writes of a station it raised and tilted from <paramref name="was"/>.</summary>
        internal static string PushLine(LoopWorld world, uint pid, string name, double ut, OrbitSegment was, double metres, double degrees)
        {
            var before = new TestCommandSetVesselOrbit.OrbitElements { SemiMajorAxis = was.semiMajorAxis, Eccentricity = was.eccentricity, Inclination = was.inclination };
            TestCommandSetVesselOrbit.OrbitElements after = before;
            after.SemiMajorAxis += metres;
            after.Inclination += degrees;
            return TestCommandSetVesselOrbit.FormatAppliedLine("shift", pid, name, was.bodyName, ut, false, true, metres, degrees, before, after,
                world[was.bodyName].Radius, Math.Abs(metres), "new");
        }

        private void MoveStation(uint pid, string op, string dDeg)
        {
            Assert.Equal("phase", op);
            StationLiveOrbit o = World != null ? ((IStationGeometrySource)World.Bodies).ReadStationOrbit(pid, null) : f.Source.Live[pid];
            double degrees = double.Parse(dDeg, IC), a = o.Elements.semiMajorAxis,
                ahead = TestCommandSetVesselOrbit.PhaseAheadSeconds(degrees, 2.0 * Math.PI * Math.Sqrt(a * a * a / o.BodyGravParameter));
            if (World != null)
                World.PutStationAhead(pid, ahead);
            else
                RouteStationLadderFixtureTests.ShiftStationPhase(f, pid, ahead);
            string body = World != null ? World.StationBody(pid) : "Kerbin";
            var e = new TestCommandSetVesselOrbit.OrbitElements { SemiMajorAxis = a, Eccentricity = o.Elements.eccentricity, Inclination = o.Elements.inclination };
            Info(TestCommandSetVesselOrbit.FormatAppliedLine(op, pid, Names[pid], body, Now, false, true, 0.0, 0.0, e, e,
                World != null ? World[body].Radius : 600000.0, 1.0,
                "new", degrees, ahead));
        }

        private void Command(string action, string name, string partner, string cadence)
        {
            const string source = "TestCommands/ParsekTestCommandAddon.RouteCommand.cs";
            if (action == "create")
            {
                Now = Math.Max(Now, saveUT) + BootSeconds; // from the wait a lane begins with, if it has one
                Route made = Source != null ? CreatePaused(Source, Now, Trim) : W.CreateAndActivate(f, Now, 0);
                made.Name = name;
                Typed(source, "TestCommands", "routecommand complete action=create tree=" + (Source ?? f.Tree).Id + " route=" + made.Id + " name='" + name
                    + "' status=Paused intervalSeconds=1 transitSeconds=1 cadence=1 stops=1 manualLoopsCleared=0",
                    "routecommand complete action=create tree={0} route={1} name='{2}' ", "status={3} intervalSeconds={4}");
                return;
            }
            Route route = RouteStore.CommittedRoutes.Single(r => r.Name == name || r.Id == name);
            RouteStatus was = savedRoutes == null && Source == null ? RouteStatus.Paused : route.Status;
            if (action == "link")
            {
                Route other = RouteStore.CommittedRoutes.Single(r => r.Id == partner);
                Assert.True(RouteStore.LinkRoutes(route.Id, other.Id));
                Typed(source, "TestCommands", "routecommand complete action=link route=" + route.Id + " partner=" + other.Id + " partnerMatch=id linkedBefore=<none> linked="
                    + route.LinkedRouteId + " partnerLinked=" + other.LinkedRouteId, "routecommand complete action=link route={0} partner={1} partnerMatch={2} ",
                    "linkedBefore={3} linked={4} partnerLinked={5}");
                return;
            }
            if (action == "set-cadence")
            {
                int before = route.CadenceMultiplier;
                double interval = route.DispatchInterval;
                Assert.True(TestCommandRouteCommand.TryParseCadenceArg(cadence, out int n, out string refused), refused);
                Assert.True(RouteCadence.ApplyMultiplier(route, n, Now));
                Typed(source, "TestCommands", "routecommand complete action=set-cadence route=" + route.Id + " cadenceBefore=" + before.ToString(IC) + " cadence="
                    + route.CadenceMultiplier.ToString(IC) + " intervalBefore=" + interval.ToString("R", IC) + " intervalSeconds=" + route.DispatchInterval.ToString("R", IC),
                    "routecommand complete action=set-cadence route={0} cadenceBefore={1} ", "cadence={2} intervalBefore={3} intervalSeconds={4}");
                return;
            }
            if (savedRoutes != null || Source != null)
                Assert.True(action == "pause" ? RouteOrchestrator.TryPause(route, Now) : RouteOrchestrator.TryActivate(route, Now));
            Assert.Equal(action == "pause" ? RouteStatus.Paused : RouteStatus.Active, route.Status);
            Typed(source, "TestCommands", "routecommand complete action=" + action + " route=" + route.Id + " name='" + route.Name
                + "' match=" + (name == route.Id ? "id" : "name") + " statusBefore=" + was + " status=" + route.Status,
                "routecommand complete action={0} route={1} name='{2}' match={3} ",
                "statusBefore={4} status={5}");
        }
    }
}
