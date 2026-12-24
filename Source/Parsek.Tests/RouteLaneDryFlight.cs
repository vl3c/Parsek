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
        /// <summary>What Station A held of every other resource when it was first read.</summary>
        internal readonly Dictionary<string, double> Others = new Dictionary<string, double>();
        internal double Now;
        /// <summary>A go-back that forgets the routes: only the clock and the tanks are the save's.</summary>
        internal bool RoutesKeepTheirFuture;

        private readonly F.Loaded f;
        private readonly List<string> log;
        private readonly double saveUT;
        private Save launch, split;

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

        internal static Save Write(double ut, RouteLaneCargo env)
        {
            var s = new Save { UT = ut, Tanks = new Dictionary<uint, double>(env.Amount) };
            RouteStore.SaveRoutesTo(s.Node);
            return s;
        }

        // What every load does to the session's own launch pins and station readings, and to the world.
        private static void NewScene(Save s, RouteLaneCargo env)
        {
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            foreach (KeyValuePair<uint, double> t in s.Tanks)
                env.Amount[t.Key] = t.Value;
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
        private void Typed(string source, string tag, string line, params string[] pieces)
        {
            string text = SourceTextCache.ReadAllText(Path.Combine(SyntheticRecordingTests.ProjectRoot, "Source", "Parsek", source));
            foreach (string p in pieces)
            {
                Assert.Contains(p, text);
                Assert.Contains(Regex.Replace(p, @"\{[^}]*\}.*$", ""), line);
            }
            log.Add("[Parsek][INFO][" + tag + "] " + line);
        }

        private void OnCargoMoved(uint pid, string resource, double amount, double before)
        {
            string id = RouteStore.CommittedRoutes.Single().Id, name = Names[pid];
            string Tank(double v) => v.ToString("R", IC);
            if (amount > 0.0)
                Typed("Logistics/LiveDeliveryWriters.cs", "Route", "Delivery write: route=" + id + " dest=" + name + " pid=" + pid.ToString(IC)
                    + " resource=" + resource + " requested=" + Tank(amount) + " written=" + Tank(amount) + " tankBefore=" + Tank(before)
                    + " tankAfter=" + Tank(before + amount) + " capacity=" + Tank(Capacity[pid]) + " path=unloaded parts=all",
                    "Delivery write: route=", " dest=", "pid=", "resource=", " requested=", "written=", "tankBefore=", " tankAfter=", "capacity=", " path=");
            else
                Typed("Logistics/LiveOriginDebitWriters.cs", "Route", "Origin debit: route=" + id + " origin=" + name + " pid=" + pid.ToString(IC)
                    + " resource=" + resource + " requested=" + Tank(-amount) + " debited=" + Tank(-amount) + " tankBefore=" + Tank(before)
                    + " tankAfter=" + Tank(before + amount) + " path=unloaded parts=all",
                    "Origin debit: route=", " origin=", "debited=", "tankBefore=", " tankAfter=", "path=");
        }

        private void Info(string message) => log.Add("[Parsek][INFO][TestCommands] " + message);

        private void To(double ut, double rate)
        {
            Assert.True(ut > Now, "a warp back: " + ut.ToString("R", IC) + " from " + Now.ToString("R", IC));
            if (RouteStore.CommittedRoutes.Count > 0)
                W.TickTo(Now, ut, Math.Max(1.0, rate * 0.02), rate, Env);
            Now = ut;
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
                    case "LoadGame":
                        Assert.Equal("persistent", Arg("name"));
                        Now = saveUT;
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
                        if (want[0] == Env.Resource) held = Env.Amount[uint.Parse(Arg("pid"), IC)];
                        else
                        {
                            if (!Others.ContainsKey(want[0])) Others[want[0]] = expected; // the first read is the fixture's
                            held = Others[want[0]] + (Env.Others.TryGetValue(want[0], out double net) ? net : 0.0);
                        }
                        Info(TestCommandReadVesselResources.FormatExpectLine(new ResourceComparison
                        {
                            Resource = want[0], Expected = expected, Actual = held,
                            Match = Math.Abs(held - expected) <= double.Parse(Arg("tolerance"), IC),
                        }, double.Parse(Arg("tolerance"), IC)));
                        break;
                    case "RouteCommand":
                        Command(Arg("action"), Arg("name") ?? Arg("route"));
                        break;
                    case "WarpToUT":
                        To(double.Parse(Arg("ut"), IC), double.Parse(Arg("maxRate"), IC));
                        break;
                    case "SetVesselOrbit":
                        MoveStation(uint.Parse(Arg("pid"), IC), Arg("op"), Arg("dDeg"));
                        break;
                    case "LaunchFromEditor":
                    case "ExitToSpaceCenter":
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

        private void MoveStation(uint pid, string op, string dDeg)
        {
            Assert.Equal("phase", op);
            StationLiveOrbit o = f.Source.Live[pid];
            double degrees = double.Parse(dDeg, IC), a = o.Elements.semiMajorAxis,
                ahead = TestCommandSetVesselOrbit.PhaseAheadSeconds(degrees, 2.0 * Math.PI * Math.Sqrt(a * a * a / o.BodyGravParameter));
            RouteStationLadderFixtureTests.ShiftStationPhase(f, pid, ahead);
            // The body's radius is stock Kerbin's, as every fixture test here has it.
            var e = new TestCommandSetVesselOrbit.OrbitElements { SemiMajorAxis = a, Eccentricity = o.Elements.eccentricity, Inclination = o.Elements.inclination };
            Info(TestCommandSetVesselOrbit.FormatAppliedLine(op, pid, Names[pid], "Kerbin", Now, false, true, 0.0, 0.0, e, e, 600000.0, 1.0,
                "new", degrees, ahead));
        }

        private void Command(string action, string name)
        {
            const string source = "TestCommands/ParsekTestCommandAddon.RouteCommand.cs";
            if (action == "create")
            {
                Now = saveUT + BootSeconds;
                Route made = W.CreateAndActivate(f, Now, 0);
                made.Name = name;
                Typed(source, "TestCommands", "routecommand complete action=create tree=" + f.Tree.Id + " route=" + made.Id + " name='" + name
                    + "' status=Paused intervalSeconds=1 transitSeconds=1 cadence=1 stops=1 manualLoopsCleared=0",
                    "routecommand complete action=create tree={0} route={1} name='{2}' ", "status={3} intervalSeconds={4}");
                return;
            }
            Assert.Equal("activate", action);
            Route route = RouteStore.CommittedRoutes.Single();
            Assert.Equal(name, route.Name);
            Assert.Equal(RouteStatus.Active, route.Status);
            Typed(source, "TestCommands", "routecommand complete action=activate route=" + route.Id + " name='" + name
                + "' match=name statusBefore=Paused status=Active", "routecommand complete action={0} route={1} name='{2}' match={3} ",
                "statusBefore={4} status={5}");
        }
    }
}
