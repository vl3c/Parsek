using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Parsek.Tests.LoopRules;
using Xunit;
using Step = Parsek.Tests.ReplayLaneSpecTests.Step;

namespace Parsek.Tests
{
    /// <summary>
    /// The lanes that load a flight 1.0.6 was looping (<see cref="ForgedSave.OldLoop"/>), flown dry: the save is written as the lane
    /// injects it and loaded as the game loads it, every ship that is under way then and every one that leaves later goes past the
    /// real crossing census at the lane's own stops, and every log pattern runs over the lines the code writes.
    /// <see cref="ReplayLaneSpecTests"/> flies the lanes that switch their loop on themselves.
    /// </summary>
    [Collection("Sequential")]
    public class OldLoopLaneTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> lines = new List<string>();

        // Lines only the running game writes, and the source that holds their words.
        private static readonly Dictionary<string, string> FlightOnly = new Dictionary<string, string>
        {
            { @"\[FarWatch\] ghost deviation over the watch samples=", "Controllers/FarWatch" },
        };

        public OldLoopLaneTests()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static string Injected(string spec) => Regex.Match(spec, @"(?m)^injectedRecordings\s*=\s*""([^""]+)""").Groups[1].Value;

        public static IEnumerable<object[]> Lanes() => Directory.GetFiles(Path.Combine(FixtureCorpus.RepoRoot(), "harness", "scenarios"), "*.toml")
            .Where(f => ForgedSave.IsOldLoop(Injected(SourceTextCache.ReadAllText(f))))
            .Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).Select(f => new object[] { f });

        /// <summary>One ship of the loop, from when it is on the clock it has here until it is on another or over.</summary>
        private sealed class Ship
        {
            internal ReplayLaneModel Model;
            internal double FromUT, UntilUT;
        }

        // Those under way at the load on the clock of 1.0.6, and those of today from when that run is over.
        private static List<Ship> ShipsOf(ReplayLaneModel m, double fromUT)
        {
            GhostPlaybackLogic.LoopUnitSet all = m.LastBuild ?? m.Units;
            GhostPlaybackLogic.LoopUnit built = all.UnitsByOwner.Values.First(u => u.OwnerIndex < m.Committed.Count);
            if (built.EarlierRun == null)
            {
                // One list of launches, those of 1.0.6 first.
                Assert.True(built.RelaunchSchedule?.HandsOverItself == true && all.UnitsByOwner.Count == 1, "no run of 1.0.6 is finished");
                return new List<Ship> { new Ship { Model = m.PlayedBy(built.OwnerIndex, built), FromUT = fromUT, UntilUT = double.PositiveInfinity } };
            }
            double untilUT = built.EarlierRun.UntilUT;
            var ships = new List<Ship>();
            foreach (GhostPlaybackLogic.LoopUnit unit in all.TimedAt(fromUT).UnitsByOwner.Values)
            {
                double endUT = untilUT;
                // A further ship has rows of its own, and leaves no more.
                if (unit.OwnerIndex >= m.Committed.Count)
                    Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(unit, fromUT, out _, out endUT), "a further ship with no run");
                ships.Add(new Ship { Model = m.PlayedBy(unit.OwnerIndex, unit), FromUT = fromUT, UntilUT = endUT });
            }
            foreach (GhostPlaybackLogic.LoopUnit unit in all.TimedAt(untilUT + 1.0).UnitsByOwner.Values.Where(u => u.OwnerIndex < m.Committed.Count))
                ships.Add(new Ship { Model = m.PlayedBy(unit.OwnerIndex, unit), FromUT = untilUT, UntilUT = double.PositiveInfinity });
            return ships;
        }

        [Theory]
        [MemberData(nameof(Lanes))]
        public void ALaneFliesTheLoopThatRanAtTheUpdate_AndItsPatternsReadTheCodesOwnLines(string lane)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(lane);
            List<string> want = DepartureTurnLaneSyncTests.Patterns(spec, "required"), forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
            Assert.NotEmpty(want);
            Assert.NotEmpty(forbidden);
            var missing = new List<string>();
            var where = new StringBuilder();
            string fixture = Regex.Match(spec, @"saveTemplate\s*=\s*""fixtures/saves/([^""]+)""").Groups[1].Value;
            using (var m = new ReplayLaneModel(fixture, forged: Injected(spec)))
            {
                Assert.True(m.Built);
                Assert.Contains("count = { min = " + m.Committed.Count.ToString(IC) + ", max = " + m.Committed.Count.ToString(IC) + " }", spec);
                // Right after a load the game has not found the launches of 1.0.6 yet, and says so first.
                int built = lines.Count;
                MissionRelaunchSchedule.SearchesAtOnceForTesting = false;
                LoopFlight.ForgetSearches();
                MissionLoopUnitBuilder.Build(new List<Mission> { Mission.Load(Saved(m.Mission)) }, RecordingStore.CommittedTrees.ToList(), m.Committed, 30.0, m.World.Bodies,
                    ParsekSettings.LandingBodyAlignmentMode, false);
                MissionRelaunchSchedule.SearchesAtOnceForTesting = true;
                List<string> waits = lines.Skip(built).Where(l => l.Contains(" waits: ")).ToList();
                lines.RemoveRange(built, lines.Count - built);
                lines.InsertRange(0, waits);

                List<Ship> ships = ShipsOf(m, m.SwitchOnUT);
                foreach (Ship s in ships)
                    where.AppendLine(Said(s));
                try { Fly(ReplayLaneSpecTests.Steps(spec), m, ships); }
                catch (Xunit.Sdk.XunitException e) { missing.Add(e.Message); }
            }

            string all = string.Join("\n", lines);
            foreach (string p in want)
            {
                KeyValuePair<string, string> game = FlightOnly.FirstOrDefault(f => p.StartsWith(f.Key, StringComparison.Ordinal));
                if (game.Key != null)
                {
                    if (!SourceHolds(game.Value, "ghost deviation over the watch samples=")) missing.Add("the game does not write " + p);
                }
                else if (!Regex.IsMatch(all, p)) missing.Add("no line for " + p);
            }
            missing.AddRange(forbidden.Where(p => Regex.IsMatch(all, p)).Select(p => "a good run writes " + p));
            // Every crossing a lane requires clean must red the lane by name when it is missed or not measured.
            foreach (string p in want.Where(p => p.Contains("verdict=clean")))
            {
                Match clean = Regex.Match(all, p);
                int at = clean.Success ? all.LastIndexOf(" verdict=clean ", clean.Index + clean.Length, StringComparison.Ordinal) : -1;
                foreach (string verdict in at < 0 ? new string[0] : new[] { "jump", "unmeasured" })
                {
                    string bad = all.Remove(at, " verdict=clean ".Length).Insert(at, " verdict=" + verdict + " ");
                    if (!forbidden.Any(f => Regex.IsMatch(bad, f)))
                        missing.Add("nothing forbids " + verdict + " for " + p);
                }
            }
            Assert.True(missing.Count == 0, string.Join("\n", missing) + "\n" + where + string.Join("\n", lines.Where(l => l.Contains("seam-crossing") || l.Contains("hand-over")
                || l.Contains("finish") || l.Contains("MISSIONMARK") || l.Contains("follow body") || l.Contains("units live") || l.Contains("timing rules hold") || l.Contains("startloop"))));
        }

        private static ConfigNode Saved(Mission mission)
        {
            var node = new ConfigNode("MISSION");
            mission.Save(node);
            return node;
        }

        private static bool SourceHolds(string at, string words)
        {
            string file = Path.GetFullPath(Path.Combine("..", "..", "..", "..", "Parsek", at));
            return Directory.GetFiles(Path.GetDirectoryName(file), Path.GetFileName(file) + "*.cs").Any(f => SourceTextCache.ReadAllText(f).Contains(words));
        }

        private void Fly(List<Step> steps, ReplayLaneModel m, List<Ship> ships)
        {
            var census = m.NewCensus();
            var labels = new Dictionary<string, double>();
            GhostPlaybackLogic.LoopUnitSet live = null;
            double now = m.SwitchOnUT;
            Ship watched = null;
            string watchedId = null;
            var saves = new Dictionary<string, (double ut, ConfigNode runs)>();
            void BuiltAgain()
            {
                ships = ShipsOf(m, now);
                live = null;
                census = m.NewCensus();
            }

            double At(string ut)
            {
                Match x = Regex.Match(ut, @"^\$\{(\w+)\.relaunchUt\+([0-9.]+)\}$");
                return x.Success ? labels[x.Groups[1].Value] + double.Parse(x.Groups[2].Value, IC) : double.Parse(ut, IC);
            }
            void MoveTo(double ut, string why)
            {
                Assert.True(ut > now, why + " goes back: " + ut.ToString("R", IC) + " from " + now.ToString("R", IC));
                now = ut;
                live = MissionLoopUnitBuilder.ResolveLiveUnits("FLIGHT", m.Units, live, now);
                foreach (Ship s in ships.Where(s => s.FromUT <= now && now < s.UntilUT))
                    foreach (SeamCrossingTracker.Crossing c in s.Model.ObserveAt(census, now))
                        if (c.Verdict != SeamCrossingTracker.VerdictClean || now - (c.RecordedUT + c.Shift) <= SeamCrossingTracker.MaxReadPastLegSeconds)
                            lines.Add("[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatCrossing(c));
                if (watched != null)
                    Assert.True(watched.UntilUT > now && watched.Model.WatchedRowAt(now, out _, out _, watchedId) >= 0, "the watched ship is gone at " + now.ToString("R", IC));
            }

            foreach (Step s in steps)
            {
                s.Args.TryGetValue("name", out string name);
                Assert.True(watched == null || Parsek.TestCommands.TestCommandFarWatch.IsAllowedDuringFarWatch(s.Cmd, name), "the far watch refuses " + s.Cmd);
                switch (s.Cmd)
                {
                    case "StopRecording": case "DiscardTree": case "SetSetting": case "EnterMapView": case "ExitMapView":
                    case "CaptureScreenshot": case "FlushAndQuit":
                        break;
                    case "MissionMark":
                        lines.Add("[Parsek][INFO][TestCommands] " + Parsek.TestCommands.TestCommandMissionMark.FormatMarkMessage(s.Args["label"], now));
                        break;
                    case "SetVesselOrbit": // a push while the ship is on its way: the game builds the loop again
                        uint pushed = uint.Parse(s.Args["pid"], IC);
                        OrbitSegment was = m.World.StationOrbit(pushed);
                        double metres = RouteLaneDryFlight.Number(s, "dSma"), degrees = RouteLaneDryFlight.Number(s, "dInc");
                        m.World.ShiftStation(pushed, now, metres, degrees);
                        lines.Add("[Parsek][INFO][TestCommands] " + RouteLaneDryFlight.PushLine(m.World, pushed, "Station", now, was, metres, degrees));
                        ParsekLog.ResetRateLimitsForTesting();
                        m.BuildAgain(now);
                        BuiltAgain();
                        break;
                    case "SaveGame":
                        var runs = new ConfigNode("PARSEK");
                        MissionLoopUnitBuilder.SaveRuns(runs, now);
                        saves[s.Args["name"]] = (now, runs);
                        break;
                    case "LoadGame":
                        if (!saves.TryGetValue(s.Args["name"], out (double ut, ConfigNode runs) saved))
                            break; // the lane's first step
                        now = saved.ut;
                        ParsekLog.ResetRateLimitsForTesting();
                        // Nothing stays in memory: as after the player quit the game.
                        LoopFlight.ForgetSearches();
                        m.LoadAgain(saved.runs, now);
                        BuiltAgain();
                        break;
                    case "TimeJump":
                        MoveTo(At(s.Args["ut"]), "a jump");
                        break;
                    case "WarpToUT":
                        double to = At(s.Args["ut"]);
                        double step = s.Args["maxRate"] == "1" ? 1.0 : Math.Max(1.0, (to - now) / 20.0);
                        while (now + step < to) MoveTo(now + step, "a warp");
                        MoveTo(to, "a warp");
                        break;
                    case "StartLoopPlayback":
                        Assert.Equal(m.Tree.Id, s.Args["tree"]);
                        double launch = labels[s.Label] = MissionsWindowUI.ComputeNextRelaunchUT(m.Unit, now);
                        lines.Add("[Parsek][INFO][TestCommands] startloopplayback initiated: mission='" + m.Mission.Name + "' tree=" + m.Tree.Id
                            + " relaunchUt=" + launch.ToString("R", IC) + " nowUt=" + now.ToString("R", IC));
                        MoveTo(TimeJumpManager.ApplyJumpLead(launch, now), "the warp to " + s.Label);
                        break;
                    case "FarWatch" when s.Args["op"] == "start":
                        watchedId = s.Args["rec"];
                        string body = null;
                        watched = ships.FirstOrDefault(x => x.FromUT <= now && now < x.UntilUT && x.Model.WatchedRowAt(now, out body, out _, watchedId) >= 0);
                        Assert.True(watched != null, watchedId + " is not drawn at " + now.ToString("R", IC));
                        lines.Add("[Parsek][INFO][FarWatch] follow body=" + body + " recordingBody=" + body + " match=True rec=#"
                            + watched.Model.Committed.FindIndex(r => r.RecordingId == watchedId).ToString(IC) + " ");
                        break;
                    case "FarWatch" when s.Args["op"] == "stop":
                        watched = null;
                        break;
                    default:
                        Assert.True(false, "not written for " + s.Cmd);
                        break;
                }
            }
        }

        // Where a lane's stops go: every edge of the ship, live and after its launch.
        private static string Said(Ship s)
        {
            string S(double ut) => ut.ToString("F1", IC);
            GhostPlaybackLogic.LoopUnit unit = s.Model.Unit;
            double at = s.FromUT + 1.0;
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, at, out double head, out long cycle))
            {
                at = GhostPlaybackLogic.NextLoopLaunchUT(unit, at) + 1.0;
                if (double.IsNaN(at) || !GhostPlaybackLogic.TryComputeUnitLoopUT(unit, at, out head, out cycle)) return "ship " + unit.OwnerIndex + ": no launch";
            }
            var sb = new StringBuilder("ship " + unit.OwnerIndex.ToString(IC) + " " + S(s.FromUT) + ".." + S(s.UntilUT) + ": launch " + cycle.ToString(IC) + " at "
                + S(s.Model.LaunchUT(cycle)) + ", recorded " + S(head) + ", rows " + string.Join(" ", unit.MemberIndices.Select(i => s.Model.Committed[i].RecordingId + "@" + S(s.Model.Committed[i].StartUT))));
            foreach (ReplayLaneModel.Edge e in s.Model.Edges())
            {
                double live = s.Model.LiveAt(cycle, e.UT);
                sb.Append("\n  " + e.From + " to " + e.To + " at " + S(live) + " (+" + S(live - s.Model.LaunchUT(cycle)) + ") " + s.Model.Cross(e, cycle).Verdict);
            }
            return sb.ToString();
        }
    }
}
