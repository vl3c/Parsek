using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.InGameTests;
using Parsek.MapRender;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The LP lanes, and the FFL lanes that loop a made-up flight, flown dry: each spec's own steps are walked against the
    /// unit the real builder makes of its fixture (<see cref="ReplayLaneModel"/>), the orbits the map draws go past the real crossing census at every stop,
    /// and every log pattern runs over the lines the code writes. The stops are seconds after the launch
    /// <c>StartLoopPlayback</c> warps to, so a new launch time does not move them; when something in the flight itself
    /// moves, the failure prints where every edge and row now is.
    /// </summary>
    [Collection("Sequential")]
    public class ReplayLaneSpecTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Num = @"[0-9]+(?:\.[0-9]+)?";
        private readonly List<string> lines = new List<string>();

        // Lines only the running game writes. A lane may pin one only as a lane that has flown green pins it.
        private static readonly string[] FlightOnly =
        {
            "missionconfig applied:", "SetLoopEnabled:", "FastForwardToEventUT:", "launchfromeditor ", "loadgame ",
            "ParsekTrackingStation initialized", "phase=GhostCreated", "Ghost map vessels put back",
            "Load classified:", "TryActivate:", "LoopRoute:", "Delivery write:",
            "\\[FarWatch\\] ghost deviation", "\\[GhostSamples\\] sampling",
        };
        // Lines only the running game writes and no flown lane pins yet: the game's own source must hold the words.
        private static readonly Dictionary<string, string> NewFlightLines = new Dictionary<string, string>
        {
            { @"Anchor leg: rec=\S+ leg=\S+ body=Eve anchored=true basis=flown ", "Display/GhostTrajectoryPolylineRenderer.Anchoring.cs" },
            { @"Anchor leg: rec=\S+ leg=\S+ body=Duna anchored=true basis=flown ", "Display/GhostTrajectoryPolylineRenderer.Anchoring.cs" },
            { @"farwatch vkey state=[A-Za-z]+ modeBefore=Free modeAfter=HorizonLocked", "TestCommands/ParsekTestCommandAddon.FarWatch.cs" },
            { @"Watch camera horizon is the ghost's, not the ship's: rec=#[0-9]+ turnDeg=", "Controllers/WatchModeController.GhostHorizon.cs" },
            { @"Watch camera horizon check: rec=#[0-9]+ level=True leanDeg=[0-9.]+ mode=[A-Za-z]+ farWatch=False", "Controllers/WatchModeController.GhostHorizon.cs" },
            { @"Watch camera horizon check: rec=#[0-9]+ level=True leanDeg=[0-9.]+ mode=[A-Za-z]+ farWatch=True", "Controllers/WatchModeController.GhostHorizon.cs" },
            { @"ghost low over the ground distToShipKm=[0-9.]+ heightM=", "Controllers/FarWatchController.cs" },
            { "Map orbit reseed forced by a head at the start of its next conic: ", "Ghost/GhostMapPresence.FlightMapLifecycle.cs" },
            { @"Orbit of another launch kept for the leg: cache=\S+ body=Moho [^\r\n]*orbitsOfLeg=2", "Controllers/ParsekFlightGhostPositioner.Orbit.cs" },
            { @"Older launches drawn again: #\S+ [^\r\n]* added=1 oldest=0 newest=1 ", "Ghost/GhostPlaybackEngine.LoopFalls.cs" },
            { @"warptout rate requested=[5-7] applied=[4-7] [\s\S]*Older launches drawn again: #[\s\S]*exec id=[0-9]+ cmd=LoadGame start[\s\S]*Older launches drawn again: #", "TestCommands/ParsekTestCommandAddon.WarpToUT.cs" },
            { @"Older launches on the map: rec=#\S+ [^\r\n]* newest=1 underWay=1 live=1 created=1 [\s\S]*warptout rate requested=[5-7] ", "Ghost/GhostMapPresence.OlderLaunches.cs" },
            { @"Older launches on the map: rec=#[\s\S]*ParsekTrackingStation initialized[\s\S]*Older launches on the map: rec=#\S+ [^\r\n]* newest=1 underWay=1 live=1 created=1 ", "Ghost/GhostMapPresence.OlderLaunches.cs" },
            { @"coast from the station: rec=[0-9a-f]{32} launch=[0-9.]+ undock=[0-9.]+ stationPid=2710513000 gap=2[0-9]{4}m no coast joins its own path, slides over to it until ut=164[45][0-9]{2}\.[0-9], 4[0-9]\.[0-9]m/s at most, on in its next recordings", "Ghost/BesideStationPaths.Leaves.cs" },
            { @"circling ends: scene=[f]light rec=8796f12a37d79e1e3413a2040d1a2971[\s\S]*?MISSIONMARK label=ffl196-round-l0 [\s\S]*?MISSIONMARK label=ffl196-before-l1 [\s\S]*?circling ends: scene=flight rec=8796f12a37d79e1e3413a2040d1a2971[\s\S]*?MISSIONMARK label=ffl196-round-l1 ", "Ghost/LoopCircling.cs" },
            { @"circling starts: scene=[\s\S]*?MISSIONMARK label=ffl158-out0 (?:(?!MISSIONMARK label=ffl158-out0b )[\s\S])*?Chain map vessel re-pointed: pid=([0-9]+) #4 [^\r\n]* -> #5 [^\r\n]* mode=conic (?:(?!MISSIONMARK label=ffl158-out0b )[\s\S])*?Orbit line decision: pid=\1 reason=director-stockconic-visible lineActive=True drawIcons=OBJ iconSuppressed=False ", "Ghost/LoopCircling.cs" },
            { @"circling starts: scene=[\s\S]*?MISSIONMARK label=ffl158-out1 (?:(?!MISSIONMARK label=ffl158-out1b )[\s\S])*?Chain map vessel re-pointed: pid=([0-9]+) #4 [^\r\n]* -> #5 [^\r\n]* mode=conic (?:(?!MISSIONMARK label=ffl158-out1b )[\s\S])*?Orbit line decision: pid=\1 reason=director-stockconic-visible lineActive=True drawIcons=OBJ iconSuppressed=False ", "Ghost/LoopCircling.cs" },
        };
        private static readonly string[] FlownLanes =
        {
            "V20M-jool-kerbin-player-loop.toml", "V20T-jool-kerbin-ts-arrival.toml", "V3S-duna-sun-burn-landing-loop.toml",
            "V49G-minmus-ground-duna-player-loop.toml", "IR-5-mun-route-dispatch-delivery.toml",
            "IR-6T-route-warp-in-tracking-station.toml", "V20K-jool-kerbin-ksc-arrival.toml", "CLG-5-stage-over-a-short-hole-followed.toml",
        };

        public ReplayLaneSpecTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            // The lanes' patterns read these lines, and other test classes leave the builder silenced.
            MissionLoopUnitBuilder.SuppressLogging = false;
            // Two lanes of one flight share its worked-out launches, and only the first would write them.
            MissionLoopUnitBuilder.ForgetToursForTesting();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        internal sealed class Step { internal string Cmd, Label; internal Dictionary<string, string> Args; }

        internal static List<Step> Steps(string spec)
        {
            string body = Regex.Match(spec, @"\nsteps = \[\n(.*?)\n\]", RegexOptions.Singleline).Groups[1].Value;
            return Regex.Matches(body, @"(?m)^  \{ cmd = ""(\w+)""(.*)$").Cast<Match>().Select(m => new Step
            {
                Cmd = m.Groups[1].Value,
                Label = Regex.Match(m.Groups[2].Value, @"label = ""(\w+)""").Groups[1].Value,
                Args = Regex.Matches(Regex.Match(m.Groups[2].Value, @"args = \{(.*?) \}").Groups[1].Value, @"(\w+) = ""([^""]*)""")
                    .Cast<Match>().ToDictionary(a => a.Groups[1].Value, a => a.Groups[2].Value),
            }).ToList();
        }

        /// <summary>One lane's steps over one loop.</summary>
        private sealed class DryFlight
        {
            private readonly ReplayLaneModel m;
            private readonly SeamCrossingTracker census;
            private readonly LoopWorldBody[] bodies;
            private List<SeamCrossingTracker> shipCensus;
            private readonly List<string> log;
            private readonly Dictionary<string, double> labels, saves = new Dictionary<string, double>();
            private readonly Dictionary<string, ConfigNode> savedRuns = new Dictionary<string, ConfigNode>(); // after a push
            private bool pushedOnTheWay;
            internal readonly List<(string Label, double At, long Cycle)> Launches = new List<(string, double, long)>();
            private double now;
            private bool watching, watchingNear; // a far watch, and a watch from the ship the player is on
            private bool farForGround; // the far watch took over for the ground round a low ship, within the near watch's range
            private uint seat; // the station the player sits on
            private int watched = -1;
            private ReplayLaneModel watchedShip;
            private bool atSpaceCenter;
            private readonly HashSet<int> shownThere = new HashSet<int>();
            private string watchedId; // the recording a watch names, else the ship that flies the most edges
            private string followBody, watchedGuid;
            private bool flightCensus; // the game writes it only while ghostRenderTracing is on
            // A ship that waits in its low orbit, as the flight scene and the map draw it, and the station the player sits on.
            private readonly LoopFlight drawn;
            private readonly LoopCirclingLog flightWaits = new LoopCirclingLog("flight"), mapWaits = new LoopCirclingLog("map");
            private readonly List<AuditRow> docks = new List<AuditRow>();
            // Of a loop's other ships that were on their way at a push, each with the time it is said at.
            private readonly List<(double SaidUT, string Line)> docksOfOtherShips = new List<(double, string)>();
            private readonly List<AuditRow> docksElsewhere = new List<AuditRow>(); // measured in the game while a far watch is there
            private readonly List<AuditRow> leaves = new List<AuditRow>();
            private bool looping;
            private bool besideItsStation;
            private AuditResult seen;
            private int audited; // the launches it holds
            private List<string> coasts;
            private double nearLines; // [GhostNearVessel] lines of this flight scene so far: one a frame at 60 frames a second

            private void CountNearLines(double seconds, int ghosts)
            {
                Assert.True(ghosts == 0 || nearLines < GhostNearVesselTrace.MaxLinesPerFlight,
                    "[GhostNearVessel] is out of lines at " + now.ToString("R", IC) + ": " + nearLines.ToString("F0", IC));
                nearLines += 60.0 * seconds * ghosts;
            }

            /// <param name="labels">The launches named so far, shared by the loops of one lane.</param>
            /// <param name="bodies">The bodies of the lane's install.</param>
            internal DryFlight(ReplayLaneModel model, List<string> log, Dictionary<string, double> labels, LoopWorldBody[] bodies)
            {
                this.bodies = bodies;
                m = model;
                this.labels = labels;
                this.log = log;
                now = model.SwitchOnUT;
                census = model.NewCensus();
                shipCensus = model.FurtherShips.Select(s => s.NewCensus()).ToList();
                drawn = LoopFlight.FromStore(model.World, "lane", model.Tree.Id);
                drawn.SetUnit(model.Unit, model.Units); // with the ways to and from its stations
            }

            private IEnumerable<ReplayLaneModel> EveryShip => new[] { m }.Concat(m.FurtherShips);

            // What is drawn of one ship of the flight.
            private ReplayProbe ProbeOf(ReplayLaneModel ship) => new ReplayProbe(m.World, m.Units, ship.Committed, ship.Unit);

            // The player sits on this station from the load on: what is drawn of the first launches, and of the one under way,
            // up to its dock.
            private void SitOn(uint station)
            {
                seat = station;
                docks.Clear();
                docksOfOtherShips.Clear();
                docksElsewhere.Clear();
                leaves.Clear();
                // A loop that leaves a station and meets none after it has no approach plan: its launches still leave from there.
                besideItsStation = Approaches().Any(p => p.StationPid == station) || drawn.Trip()?.StartFocus.StationPid == station;
                if (!besideItsStation) return;
                int launches = GhostPlaybackLogic.TryComputeUnitLoopUT(m.Unit, now, out _, out long underWay) ? Math.Max(m.FinishesARun ? 1 : 3, (int)underWay + 1) : 3;
                if (audited != launches)
                    Audit(launches);
                log.AddRange(coasts);
                ReaimPlaybackResolver.Shared.ResetForTesting(); // the windows it solved are solved again on the lane's steps
                ParsekLog.ResetRateLimitsForTesting(); // and what it said of a launch is said again as the lane flies it
                Assert.True(seen.Launches.All(l => l.WorstJumpMeters < 5.0), seen.Table());
                foreach (AuditRow d in seen.Of(LoopEventKind.Dock).Where(d => m.Unit.StationApproachOf(d.Event.Member)?.StationPid == d.Event.StationPid))
                    (d.Event.StationPid == station ? docks : docksElsewhere).Add(d);
                leaves.AddRange(seen.Of(LoopEventKind.Undock).Where(u => u.Event.StationPid == station));
                if (pushedOnTheWay) DockTheOtherShips(station);
            }

            // The real station's distance to each of them as it docks: drawn, not worked out.
            private void DockTheOtherShips(uint station)
            {
                foreach (ReplayLaneModel ship in m.FurtherShips)
                    for (LoopStationApproachPlan p = ship.Unit.StationApproach; p != null; p = p.Next)
                    {
                        if (p.StationPid != station || p.IsStartDock || !GhostPlaybackLogic.TryComputeUnitLoopUT(ship.Unit, now, out _, out long launch))
                            continue;
                        double at = ship.LiveAt(launch, p.DockUT);
                        foreach (ProbeGhost g in ProbeOf(ship).Flight(at).Where(g => g.Member == p.CarrierIndex && g.Reason == null))
                            docksOfOtherShips.Add((at, RouteLaneDryFlight.DockLine(new AuditRow
                            {
                                Launch = launch, Event = new LoopEvent { Kind = LoopEventKind.Dock, UT = p.DockUT, Member = g.Member, StationPid = station },
                                LiveUT = at, MissMeters = (g.Pos - m.World.StationPos(station, at)).magnitude,
                            }, ship.Unit, 0.0)));
                    }
            }

            // What is drawn of the first launches does not change until the loop is built again: a lane that sits on several stations
            // in turn plays them once.
            private void Audit(int launches)
            {
                int said = log.Count;
                seen = RuleAudit.Run(drawn, launches);
                audited = launches;
                // The coasts it draws are the ones the player sees, and the launches it searched are found for the lane too; the audit's
                // other lines are not the lane's.
                coasts = log.Skip(said).Where(l => l.Contains("[StationApproach] coast to the station") || l.Contains("[StationApproach] way in to the station: ") || l.Contains("launch worked out: ") || l.Contains("] way down after the wait: rec=")).ToList();
                log.RemoveRange(said, log.Count - said);
            }

            // The game says a dock as the launch's clock gets there: a ship that is early stands at the port by then, and one that is
            // late is some seconds of its recorded approach away.
            private double SaidAt(AuditRow dock) => m.LiveAt(dock.Launch, dock.Event.UT);

            private string DockLine(AuditRow dock)
            {
                LoopStationApproachPlan plan = m.Unit.StationApproachOf(dock.Event.Member);
                double at = GhostPlaybackLogic.DockedHoldUT(m.Unit, dock.Event.Member, plan, SaidAt(dock), plan.DockUT);
                double away = at < plan.DockUT && GhostPlaybackLogic.TryGetDockOffset(plan, m.Committed[dock.Event.Member], out Vector3d offset, out _, at)
                    ? offset.magnitude : dock.Event.StationDistance;
                return RouteLaneDryFlight.DockLine(dock, m.Unit, away);
            }

            // What the game writes at 1x as the ship leaves the station the player sits on: the end of its docked hold, and
            // the code's own line of where it puts the ship beside the station.
            private IEnumerable<string> LeaveLines(AuditRow leave)
            {
                LoopStationApproachPlan held = Approaches().FirstOrDefault(p => !p.IsStartDock && p.StationPid == leave.Event.StationPid
                    && Math.Abs(p.DockedHoldEndUT - leave.Event.UT) < 0.5);
                if (held != null)
                    yield return RouteLaneDryFlight.HoldEndLine(leave, held);
                int said = log.Count;
                ParsekLog.ResetRateLimitsForTesting();
                ProbeOf(m).Flight(leave.LiveUT + 0.1).ToList();
                List<string> written = log.Skip(said).Where(l => l.Contains("] leaving a station: ")).ToList();
                log.RemoveRange(said, log.Count - said);
                foreach (string l in written)
                    yield return l;
            }

            // The stations the loop follows; one it starts at comes first.
            private IEnumerable<LoopStationApproachPlan> Approaches()
            {
                for (LoopStationApproachPlan p = m.Unit.StationApproach; p != null; p = p.Next)
                    yield return p;
            }

            private void NoteWaits(double ut)
            {
                if (!looping) return;
                foreach (ReplayLaneModel ship in EveryShip)
                {
                    if (!GhostPlaybackLogic.TryComputeUnitLoopUT(ship.Unit, ut, out double head, out _)) continue;
                    foreach (int i in ship.Unit.MemberIndices)
                    {
                        Recording r = ship.Committed[i];
                        if (r.StartUT <= head && head < r.EndUT)
                            flightWaits.Note(r.RecordingId, GhostPlaybackLogic.TryGetCirclingOrbit(i, r, ut, head, m.Units, out LoopCircling flown, CoastLeadClock.Flight) ? flown : null);
                        mapWaits.Note(r.RecordingId, GhostMapPresence.TryResolveCirclingSegments(i, ut, m.Units, out _, out LoopCircling onMap, out _) ? onMap : null);
                    }
                }
            }

            private double At(string ut)
            {
                if (double.TryParse(ut, NumberStyles.Float, IC, out double plain))
                    return plain;
                Match x = Regex.Match(ut, @"^\$\{(\w+)\.(relaunchUt|phaseAnchorUt)\+(" + Num + @")\}$");
                Assert.True(x.Success, "a stop is written after a launch: " + ut);
                return labels[x.Groups[1].Value] + double.Parse(x.Groups[3].Value, IC);
            }

            // The game measures no edge that a jump in time leaves far behind: it never drew the ship on the leg before it (FFL-102's
            // first flight, 2026-12-26_0050, whose dry run read such an edge as clean).
            private bool IsMeasured(SeamCrossingTracker.Crossing c) => c.Verdict != SeamCrossingTracker.VerdictClean
                || now - (c.RecordedUT + c.Shift) <= SeamCrossingTracker.MaxReadPastLegSeconds;

            private void DrawAnew()
            {
                drawn.SetUnit(m.Unit, m.LastBuild);
                audited = 0;
                if (seat != 0) SitOn(seat);
            }

            private void MoveTo(double ut, string why)
            {
                Assert.True(ut > now, why + " goes back: " + ut.ToString("R", IC) + " from " + now.ToString("R", IC));
                now = ut;
                if (m.FollowBuild(now)) DrawAnew(); // the run a push let it finish is over
                NoteWaits(now);
                foreach (SeamCrossingTracker.Crossing c in m.ObserveAt(census, now).Where(IsMeasured))
                    log.Add("[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatCrossing(c));
                for (int i = 0; i < shipCensus.Count; i++)
                    foreach (SeamCrossingTracker.Crossing c in m.FurtherShips[i].ObserveAt(shipCensus[i], now).Where(IsMeasured))
                        log.Add("[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatCrossing(c));
                foreach (ReplayLaneModel ship in atSpaceCenter ? EveryShip : Enumerable.Empty<ReplayLaneModel>())
                {
                    int row = ship.WatchedRowAt(now, out string body, out double head);
                    if (row < 0 || body != "Kerbin" || !shownThere.Add(row)) continue;
                    GhostPlaybackLogic.TryComputeUnitLoopUT(ship.Unit, now, out _, out long cycle);
                    log.Add("[Parsek][VERBOSE][KSCGhost] " + ParsekKSC.FormatEnteredRange(row, ship.Committed[row], head, cycle));
                }
                if (!flightCensus) return;
                List<FlightGhostCensusRow> rows = m.RowsAt(now).Concat(m.FurtherShips.SelectMany(s => s.RowsAt(now))).ToList();
                log.Add("[Parsek][VERBOSE][" + FlightGhostCensus.LogTag + "] "
                    + FlightGhostCensus.FormatLine(now, 1f, rows, FlightGhostCensus.FormatRows(rows), false));
            }

            // The far watch hands back to the near one when the ship is near the player's on its body, and takes over from it when
            // the ship is far away (FFL-43's first flight, 2026-12-25_1012: 85 km from its station).
            private void CheckWatchRange()
            {
                if (!(watching || watchingNear) || watched < 0 || !m.World.StationPids.Contains(seat)) return;
                ProbeGhost ship = ProbeOf(watchedShip).Flight(now)
                    .FirstOrDefault(g => g.Placed && g.Member == watched);
                if (ship.Body == null || ship.Body != m.World.StationBody(seat)) return;
                double away = (ship.Pos - m.World.StationPos(seat, now)).magnitude;
                string where = " at " + now.ToString("F1", IC) + ", " + (away / 1000.0).ToString("F1", IC) + " km from the player's ship";
                // A ship low over the ground is with the camera drone from 40 km on (design-far-watch.md 8.4). The heights
                // here are over the body's radius, as the recorded ones are.
                double height = (ship.Pos - m.World.BodyPos(ship.Body, now)).magnitude - m.World.Row(ship.Body).Radius;
                if (watching && FarWatchDecisions.ShouldHandBackForDistance(FarWatchState.Following, true, away)
                    && !FarWatchGroundView.Keeps(height, away))
                {
                    Assert.True(farForGround, "the far watch hands back" + where);
                    (watchingNear, watching, farForGround) = (true, false, false);
                    log.Add("[Parsek][INFO][FarWatch] ghost came near the ship distToShipKm=" + (away / 1000.0).ToString("F1", IC)
                        + " rec=#" + watched.ToString(IC) + "; handing back to the near watch");
                }
                bool ground = FarWatchGroundView.Needs(true, height, away);
                if (watchingNear && (away >= FarWatchDecisions.TakeoverDistanceMeters || ground))
                {
                    (watchingNear, watching, farForGround) = (false, true, ground);
                    log.Add("[Parsek][INFO][FarWatch] takeover requested rec=#" + watched.ToString(IC) + " id=" + watchedShip.Committed[watched].RecordingId
                        + " distToShipKm=" + (away / 1000.0).ToString("F1", IC) + (ground ? " for=ground" : ""));
                }
            }

            private void Follow()
            {
                int at = watchedShip.WatchedRowAt(now, out string body, out double head, watchedId);
                string via = "same-vessel";
                bool Live(int i) => watchedShip.Unit.MemberIndices.Contains(i) && watchedShip.Committed[i].StartUT <= head
                    && head < watchedShip.Unit.MemberEndUT(i, watchedShip.Committed[i].EndUT) && Shown(i);
                // A row the real station hides is no row to go on with: the game ends the watch there.
                bool Shown(int i) => !GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                    watchedShip.Unit, i, now, head, GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting);
                // Past the last recorded orbit the clock of the launch stands at its end, and the ship is on the predicted ones.
                if ((at < 0 || head >= watchedShip.Unit.SpanEndUT) && watchedId != null && looping)
                {
                    ProbeGhost on = new ReplayProbe(m.World, m.Units, watchedShip.Committed, watchedShip.Unit) { FollowsPredictedEndings = true }
                        .Flight(now).LastOrDefault(g => g.Placed && watchedShip.Committed[g.Member].RecordingId == watchedId);
                    if (on.Body != null) (at, body) = (on.Member, on.Body);
                }
                if (at < 0 && watched < 0 && watchedId == null && looping) // the far watch starts on the lowest recording drawn
                    at = watchedShip.Unit.MemberIndices.OrderBy(i => i).Where(Live).DefaultIfEmpty(-1).First();
                else if (watched >= 0 && (watchedId == null || at < 0) && looping && !Live(watched) && watchedShip.Unit.StationApproachOf(watched) == null)
                {
                    // At a dock and an undock the game itself says which recording the ship goes on in.
                    LoopStationApproachPlan leaves = GhostPlaybackEngine.StationTheWatchedShipLeaves(watchedShip.Unit, watchedShip.Committed, watched,
                        guid => VesselLaunchIdentity.GuidsPositivelySameIdentity(guid, watchedGuid));
                    int branch = leaves != null && head >= leaves.DockedHoldEndUT && Live(leaves.DockedHoldNextIndex) ? leaves.DockedHoldNextIndex : GhostPlaybackLogic.FindUnitBranchWatchTarget(watchedShip.Committed[watched], watchedShip.Committed,
                        RecordingStore.CommittedTrees, Live, null, watchedGuid);
                    if (branch >= 0)
                        (at, via) = (branch, "branch");
                    else if (at < 0 && watchedShip.NextOf(watchedShip.Committed[watched]) is Recording next)
                        at = watchedShip.Committed.IndexOf(next);
                }
                if (at >= 0 && at != watched && !Shown(at)) return;
                if (at >= 0 && body == null)
                    body = watchedShip.BodyAt(watchedShip.Committed[at], Math.Max(head, watchedShip.Committed[at].StartUT));
                if (at < 0) return;
                if (watched < 0) watchedGuid = VesselLaunchIdentity.NormalizeGuid(watchedShip.Committed[at].RecordedVesselGuid);
                if (watched >= 0 && at != watched)
                {
                    log.Add("[Parsek][INFO][CameraFollow] unit watch retarget owner=" + watchedShip.Unit.OwnerIndex.ToString(IC) + " member #"
                        + watched.ToString(IC) + "->#" + at.ToString(IC) + " at loopUT=" + head.ToString("F2", IC) + " via=" + via);
                    if (watching) log.Add("[Parsek][INFO][FarWatch] follow re-keyed to the watched recording from=#" + watched.ToString(IC)
                        + " id=" + watchedShip.Committed[watched].RecordingId + " to=#" + at.ToString(IC) + " id=" + watchedShip.Committed[at].RecordingId);
                }
                watched = at;
                // The game names the body once a watch and again when it changes, not at every row.
                if (body == followBody || !watching) return;
                followBody = body;
                log.Add("[Parsek][INFO][FarWatch] follow body=" + body + " recordingBody=" + body + " match=True rec=#" + at.ToString(IC) + " ");
            }

            internal void Fly(IEnumerable<Step> steps)
            {
                foreach (Step s in steps)
                {
                    s.Args.TryGetValue("name", out string name);
                    Assert.True(!watching || Parsek.TestCommands.TestCommandFarWatch.IsAllowedDuringFarWatch(s.Cmd, name),
                        "the far watch refuses " + s.Cmd + " " + name);
                    switch (s.Cmd)
                    {
                        case "MissionConfig":
                            if (s.Args["tree"] != m.Tree.Id) break;
                            labels[s.Label] = m.Unit.PhaseAnchorUT;
                            looping = true;
                            break;
                        case "SetSetting":
                            if (s.Args["name"] == "ghostRenderTracing") flightCensus = s.Args["value"] == "true";
                            break;
                        case "StartLoopPlayback":
                            if (s.Args["tree"] != m.Tree.Id) break;
                            double launch = MissionsWindowUI.ComputeNextRelaunchUT(m.Unit, now);
                            labels[s.Label] = launch;
                            log.Add("[Parsek][INFO][TestCommands] startloopplayback initiated: mission='" + m.Mission.Name + "' tree=" + m.Tree.Id
                                + " relaunchUt=" + launch.ToString("R", IC) + " nowUt=" + now.ToString("R", IC));
                            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(m.Unit, launch + 1.0, out _, out long cycle));
                            Launches.Add((s.Label, launch, cycle));
                            MoveTo(TimeJumpManager.ApplyJumpLead(launch, now), "the warp to " + s.Label);
                            break;
                        case "TimeJump":
                            // TimeJumpManager.ExecuteJump: a loaded ship in orbit keeps its place and its orbit is told anew.
                            Assert.False(besideItsStation, "a jump beside a station the loop meets moves it on its orbit: " + s.Args["ut"]);
                            MoveTo(At(s.Args["ut"]), "a jump");
                            break;
                        case "SetVesselOrbit": // a push while the loop runs: the game builds it again
                            Assert.Equal("shift", s.Args["op"]);
                            uint pushed = uint.Parse(s.Args["pid"], IC);
                            Assert.True(looping && pushed != seat, "a push is written for a station the player is not on, with the loop on");
                            double metres = RouteLaneDryFlight.Number(s, "dSma"), degrees = RouteLaneDryFlight.Number(s, "dInc");
                            OrbitSegment was = m.World.StationOrbit(pushed);
                            // The build the scene has drawn the ship by until now: from there it goes over to a path that moves.
                            int said = log.Count;
                            m.BuildAgain(now);
                            drawn.SetUnit(m.Unit, m.LastBuild);
                            new ReplayProbe(drawn).Flight(now); // its paths are made as they are drawn: before the station moves
                            log.RemoveRange(said, log.Count - said);
                            ParsekLog.ResetRateLimitsForTesting();
                            m.World.ShiftStation(pushed, now, metres, degrees);
                            log.Add("[Parsek][INFO][TestCommands] " + RouteLaneDryFlight.PushLine(m.World, pushed, "Station", now, was, metres, degrees));
                            m.BuildAgain(now);
                            pushedOnTheWay = true;
                            shipCensus = m.FurtherShips.Select(x => x.NewCensus()).ToList();
                            DrawAnew();
                            break;
                        case "WarpToUT":
                            double to = At(s.Args["ut"]);
                            if (!looping && to == now) break; // the wait the loop is switched on after
                            for (int i = 1; i < 200; i++) // every row the watched ship flies on the way, and its waits
                            {
                                double from = now;
                                now = from + (to - from) * i / 200.0;
                                NoteWaits(now);
                                if (watching || watchingNear) Follow();
                                if (i % 10 == 0) CheckWatchRange();
                                now = from;
                            }
                            log.AddRange(docks.Where(d => SaidAt(d) > now && SaidAt(d) <= to).Select(d => DockLine(d)));
                            log.AddRange(docksOfOtherShips.Where(d => d.SaidUT > now && d.SaidUT <= to).Select(d => d.Line));
                            bool atOne = s.Args.TryGetValue("maxRate", out string most) && most == "1";
                            if (watching && atOne)
                                log.AddRange(docksElsewhere.Where(d => SaidAt(d) > now && SaidAt(d) <= to)
                                    .Select(d => DockLine(d)));
                            if (atOne)
                                foreach (AuditRow leave in leaves.Where(u => u.LiveUT > now && u.LiveUT <= to))
                                    log.AddRange(LeaveLines(leave).ToList());
                            if (flightCensus)
                            {
                                var probes = EveryShip.Select(x => (Ship: x, Probe: ProbeOf(x))).ToList();
                                double rate = s.Args.TryGetValue("maxRate", out string max) ? double.Parse(max, IC) : 1.0;
                                for (double at = now; at < to; at += 1.0)
                                {
                                    List<string> near = probes.SelectMany(x => x.Ship.NearVesselLines(x.Probe, at)).ToList();
                                    CountNearLines(1.0 / rate, near.Count);
                                    log.AddRange(near);
                                }
                            }
                            // At 1x the game draws the ship all the way, so an edge inside the stretch is read as it is crossed.
                            for (double ut = now + 1.0; s.Args["maxRate"] == "1" && ut < to; ut += 1.0)
                                MoveTo(ut, "a warp");
                            MoveTo(to, "a warp");
                            break;
                        case "MissionMark":
                            log.Add("[Parsek][INFO][TestCommands] " + Parsek.TestCommands.TestCommandMissionMark.FormatMarkMessage(s.Args["label"], now));
                            break;
                        case "RunTests":
                            if (s.Args["category"] == "SystemBodies")
                            {
                                log.AddRange(BodyLines(bodies, "SystemBodies"));
                                log.Add("[Parsek][INFO][TestRunner] SystemBodies (FLIGHT) PASS: bodies=" + bodies.Length.ToString(IC) + " splitRulesOfNewRecordings=" + SplitRuleV4.VersionOwnBodies.ToString(IC));
                                log.Add("[Parsek][INFO][TestRunner] " + InGameTestRunner.FormatBatchCompleteLine(1, 1, 0, 0, s.Args["category"], "FLIGHT"));
                                break;
                            }
                            Assert.Equal("OuterPlanetsReplay", s.Args["category"]);
                            log.AddRange(BodyLines(bodies));
                            log.Add("[Parsek][INFO][TestRunner] OuterPlanetsReplay (FLIGHT) bodies PASS: bodies=" + bodies.Length.ToString(IC) + " checked=3");
                            log.Add("[Parsek][INFO][TestRunner] " + InGameTestRunner.FormatBatchCompleteLine(2, 1, 0, 1, s.Args["category"], "FLIGHT"));
                            break;
                        case "FarWatch" when s.Args["op"] == "vkey": // only the camera's mode
                            Assert.True(watching || watchingNear, "V with no ghost watched at " + now.ToString("R", IC));
                            break;
                        case "FarWatch":
                            Assert.True(watching != (s.Args["op"] == "start"), "far watch " + s.Args["op"] + " at " + now.ToString("R", IC)
                                + (watching ? " while one runs" : " with none running"));
                            watching = s.Args["op"] != "stop";
                            watchingNear = false;
                            if (s.Args["op"] == "start")
                            {
                                watched = -1;
                                watchedShip = s.Args.TryGetValue("index", out string row)
                                    ? EveryShip.Single(x => x.Unit.MemberIndices.Contains(int.Parse(row, IC))) : m;
                                watchedId = s.Args.TryGetValue("rec", out string rec) ? rec : null;
                                if (watchedId != null)
                                    watchedShip = EveryShip.FirstOrDefault(x => x.Unit.MemberIndices.Any(i => x.Committed[i].RecordingId == rec)) ?? m;
                                followBody = null;
                            }
                            if (watching) Follow();
                            CheckWatchRange();
                            if (flightCensus && s.Args["op"] == "start") // up to 20 s until the drone flies
                                CountNearLines(20.0, m.NearVesselLines(ProbeOf(m), now).Count());
                            break;
                        case "EnterWatchMode":
                            (watchingNear, watched, watchedShip, followBody) = (true, -1, m, null);
                            watchedId = s.Args.TryGetValue("rec", out string named) ? named : null;
                            Follow();
                            CheckWatchRange();
                            Assert.True(watchingNear || farForGround, "the ship is too far away for a near watch at " + now.ToString("R", IC));
                            break;
                        case "SaveGame":
                            saves[s.Args["name"]] = now;
                            if (!pushedOnTheWay) break;
                            MissionLoopUnitBuilder.SaveRuns(savedRuns[s.Args["name"]] = new ConfigNode("PARSEK"), now);
                            break;
                        case "LoadGame":
                            if (savedRuns.TryGetValue(s.Args["name"], out ConfigNode runs))
                            {
                                now = saves[s.Args["name"]];
                                m.LoadAgain(runs, now);
                                shipCensus = m.FurtherShips.Select(x => x.NewCensus()).ToList();
                                audited = 0;
                                drawn.SetUnit(m.Unit, m.LastBuild);
                            }
                            if (s.Args.TryGetValue("focusPid", out string focus)) SitOn(uint.Parse(focus, IC));
                            log.Add("[Parsek][INFO][TestCommands] loadgame complete scene="
                                + (s.Args.TryGetValue("scene", out string scene) ? scene.ToUpperInvariant() : "FLIGHT") + " ");
                            atSpaceCenter = scene == "spacecenter";
                            shownThere.Clear();
                            if (saves.TryGetValue(s.Args["name"], out double saved)) now = saved;
                            nearLines = 0.0; // the flight scene is a new one
                            break;
                    }
                }
                log.Add("[Parsek][VERBOSE][MapRender] " + census.FormatCensus());
            }

            internal string Where()
            {
                var o = new StringBuilder("switched on " + m.SwitchOnUT.ToString("R", IC) + ", launches"
                    + string.Concat(Launches.Select(l => " " + l.Label + "=" + l.At.ToString("F1", IC) + "/u" + l.Cycle)));
                if (Launches.Count == 0) // a lane that never warps to a launch counts from the switch-on
                    foreach (ReplayLaneModel.Edge e in m.Edges().Take(1))
                        for (double launch = m.Unit.PhaseAnchorUT; launch < m.Unit.PhaseAnchorUT + 2.5e7;
                            launch = MissionsWindowUI.ComputeNextRelaunchUT(m.Unit, launch + 1.0))
                        {
                            GhostPlaybackLogic.TryComputeUnitLoopUT(m.Unit, launch + 1.0, out _, out long c);
                            double at = m.LiveAt(c, e.UT);
                            o.Append("\n  u").Append(c).Append(' ').Append(e.From).Append('>').Append(e.To).Append(" +")
                                .Append((at - m.Unit.PhaseAnchorUT).ToString("F1", IC)).Append(" = ").Append(at.ToString("F1", IC))
                                .Append(' ').Append(m.Cross(e, c).Verdict).Append(' ').Append(m.Cross(e, c).Ratio.ToString("F4", IC));
                        }
                for (long c = 0; m.Unit.RelaunchSchedule?.LadderGrid is LowOrbitMeeting low && low.LowOrbit != null && c < 3
                    && m.Unit.RelaunchSchedule.TryGetLadderLaunch(c, out LadderLaunch l); c++)
                {
                    double hold = l.LaunchUT + low.LowOrbit.LeaveUT - m.Unit.SpanStartUT, wait = l.Circling?.Seconds ?? 0.0;
                    o.Append("\n  u").Append(c).Append(" launch ").Append(l.LaunchUT.ToString("F2", IC)).Append(", in its low orbit from +").Append((hold - l.LaunchUT).ToString("F1", IC))
                        .Append(" to +").Append((hold + wait - l.LaunchUT).ToString("F1", IC));
                    LoopStationApproachPlan plan = Approaches().FirstOrDefault(p => !p.IsStartDock);
                    if (plan != null)
                        o.Append(", at the station from +").Append((m.LiveAt(c, plan.MeetingUT) - l.LaunchUT).ToString("F1", IC)).Append(", dock +")
                            .Append((m.LiveAt(c, plan.DockUT) - l.LaunchUT).ToString("F1", IC));
                }
                foreach ((string label, double at, long cycle) in Launches)
                {
                    foreach (AuditRow d in docks?.Where(d => d.Launch == cycle) ?? Enumerable.Empty<AuditRow>())
                        o.Append("\n  ").Append(label).Append(" dock +").Append((d.LiveUT - at).ToString("F1", IC)).Append(" recorded ")
                            .Append(d.Event.UT.ToString("F2", IC));
                    foreach (ReplayLaneModel.Edge e in m.Edges())
                    {
                        SeamCrossingTracker.Crossing c = m.Cross(e, cycle);
                        o.Append("\n  ").Append(label).Append(' ').Append(e.From).Append('>').Append(e.To).Append(" +")
                            .Append((m.LiveAt(cycle, e.UT) - at).ToString("F1", IC)).Append(' ').Append(c.Verdict).Append(' ')
                            .Append(c.Ratio.ToString("F4", IC));
                    }
                    // The other ships' launches until this one's next.
                    for (int i = 0; i < m.FurtherShips.Count; i++)
                    {
                        ReplayLaneModel s = m.FurtherShips[i];
                        double leaves = MissionsWindowUI.ComputeNextRelaunchUT(s.Unit, at);
                        GhostPlaybackLogic.TryComputeUnitLoopUT(s.Unit, leaves + 1.0, out _, out long own);
                        o.Append("\n  ").Append(label).Append(" ship ").Append(i + 1).Append(" leaves +").Append((leaves - at).ToString("F1", IC)).Append("/u").Append(own);
                        foreach (ReplayLaneModel.Edge e in s.Edges())
                            o.Append(", ").Append(e.From).Append('>').Append(e.To).Append(" +").Append((s.LiveAt(own, e.UT) - at).ToString("F1", IC)).Append(' ').Append(s.Cross(e, own).Verdict);
                    }
                    if (m.Unit.Launches.TryGetActiveTiming(at + 1.0, out _, out LaunchTimingEntry timing))
                        foreach (LoopInsert wait in timing.Inserts ?? new LoopInsert[0])
                            if (wait.Circling)
                                o.Append("\n  ").Append(label).Append(" circles at ").Append(wait.AtUT.ToString("F1", IC)).Append(" from +")
                                    .Append((m.LiveAt(cycle, wait.AtUT - 0.1) - at).ToString("F1", IC)).Append(" for ").Append(wait.Seconds.ToString("F1", IC));
                    foreach (KeptFirstLeg.LeftOutTurns cut in m.Unit.ReaimPlan?.KeptLeg?.Cuts ?? Array.Empty<KeptFirstLeg.LeftOutTurns>())
                        o.Append("\n  ").Append(label).Append(" turns left out +").Append((m.LiveAt(cycle, cut.StartUT - 0.1) - at).ToString("F1", IC))
                            .Append(" of ").Append(cut.LengthSeconds.ToString("F1", IC));
                    // A window that lifts off early is a launch of its own on this clock until the ship leaves the planet.
                    double from = m.Unit.FliesAimedOrbits && m.Edges().Any() ? m.Edges()[0].UT : double.NegativeInfinity;
                    foreach (int i in m.ShipRows().Where(r => m.Committed[r].EndUT > from))
                        o.Append("\n  ").Append(label).Append(" row #").Append(i).Append(' ').Append(m.Committed[i].RecordingId).Append(" ends +")
                            .Append((m.LiveAt(cycle, m.Committed[i].EndUT - 0.1) - at).ToString("F1", IC)).Append(" after ")
                            .Append((m.Committed[i].EndUT - m.Committed[i].StartUT).ToString("F1", IC));
                    foreach (int i in m.Unit.MemberIndices.Except(m.ShipRows()).Where(r => !m.Committed[r].IsDebris && m.Committed[r].EndUT > from))
                        o.Append("\n  ").Append(label).Append(" beside it ").Append(m.Committed[i].RecordingId).Append(" from +")
                            .Append((m.LiveAt(cycle, Math.Max(from, m.Committed[i].StartUT) + 0.1) - at).ToString("F1", IC)).Append(" to +")
                            .Append((m.LiveAt(cycle, m.Committed[i].EndUT - 0.1) - at).ToString("F1", IC));
                }
                return o.ToString();
            }
        }

        /// <summary>Every LP, FFL and OPM lane, V8, and every lane in a rescaled system or JNSQ, that switches a loop on. Read from the specs, so a new lane is flown here with
        /// no list to add it to; two branches that each add one would write the same line of such a list.</summary>
        public static IEnumerable<object[]> LoopLanes() => Directory.GetFiles(Path.Combine(FixtureCorpus.RepoRoot(), "harness", "scenarios"), "*.toml")
            .Where(f => Regex.IsMatch(Path.GetFileName(f), "^(LP|FFL|OPM|V8)-|^PP-.*(rescaled|jnsq)") && Steps(SourceTextCache.ReadAllText(f).Replace("\r\n", "\n")).Any(s => s.Cmd == "MissionConfig"))
            .Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).Select(f => new object[] { f });

        [Theory]
        [MemberData(nameof(LoopLanes))]
        public void ALaneFliesItsRecordedFlight_AndItsPatternsReadTheCodesOwnLines(string lane)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(lane);
            string fixture = Regex.Match(spec, @"saveTemplate\s*=\s*""fixtures/saves/([^""]+)""").Groups[1].Value;
            List<Step> steps = Steps(spec);
            List<string> want = DepartureTurnLaneSyncTests.Patterns(spec, "required"),
                forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
            Assert.NotEmpty(want);
            Assert.NotEmpty(forbidden);
            var where = new StringBuilder();
            var missing = new List<string>();
            var labels = new Dictionary<string, double>();
            foreach (Step loop in steps.Where(s => s.Cmd == "MissionConfig").GroupBy(s => s.Args["tree"]).Select(g => g.First()))
                using (var m = new ReplayLaneModel(fixture, loop.Args["tree"], SwitchedOnUT(steps), Forged(spec), Interval(loop)))
                {
                    Assert.True(m.Built, "no loop unit for " + loop.Args["tree"]);
                    // A load at the space center commits the open copy of the flight a save made in flight holds, and
                    // the seconds the ship flew in it become one row more (LP-7's first flight, 2026-12-24_0522).
                    int rows = m.Committed.Count + (steps[0].Args.TryGetValue("scene", out string scene) && scene == "spacecenter"
                        && FixtureCorpus.ScenarioNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture)).GetNodes("RECORDING_TREE")
                            .Any(t => t.GetValue("isActive") == "True") ? 1 : 0);
                    if (!spec.Contains("count = { min = " + rows.ToString(IC) + ", max = " + rows.ToString(IC) + " }"))
                        missing.Add("the save loads as " + rows + " rows");
                    var dry = new DryFlight(m, lines, labels, Table(Forged(spec)));
                    try { dry.Fly(steps); }
                    catch (Xunit.Sdk.XunitException e) { missing.Add(e.Message); }
                    try { where.AppendLine(dry.Where()); }
                    catch (Xunit.Sdk.XunitException e) { where.AppendLine(e.Message); }
                }

            string proven = string.Concat(FlownLanes.Select(DepartureTurnLaneSyncTests.ReadSpec).Select(AnyTree));
            string all = string.Join("\n", lines);
            foreach (string p in want)
                if (NewFlightLines.TryGetValue(p, out string source))
                {
                    if (!SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine("..", "..", "..", "..", "Parsek", source))).Contains(p.Split('\\', '[')[0]))
                        missing.Add("the game does not write " + p);
                }
                else if (FlightOnly.Any(p.StartsWith) && !p.Contains("seam-crossing"))
                {
                    string raw = AnyTree(p.Replace("\\", "\\\\"));
                    if (!proven.Contains("\"" + raw + "\"")) missing.Add("no flown lane pins " + p);
                }
                else if (!Regex.IsMatch(all, p)) missing.Add("no line for " + p);
            missing.AddRange(forbidden.Where(p => Regex.IsMatch(all, p)).Select(p => "a good run writes " + p));
            foreach (string bad in BadLines)
                if (!forbidden.Any(p => Regex.IsMatch(bad, p))) missing.Add("nothing forbids " + bad);
            // Every crossing a lane requires clean must red the lane by name when it is missed or not measured.
            foreach (string l in lines.Where(l => l.Contains(" verdict=clean ")).Where(l => want.Any(p => p.Contains("verdict=clean") && Regex.IsMatch(l, p))))
            {
                foreach (string verdict in new[] { "jump", "unmeasured" })
                    if (!forbidden.Any(p => Regex.IsMatch(l.Replace(" verdict=clean ", " verdict=" + verdict + " "), p)))
                        missing.Add("nothing forbids " + verdict + " for " + l);
            }
            Assert.True(missing.Count == 0, string.Join("\n", missing) + "\n" + where
                + string.Join("\n", lines.Where(l => l.Contains("seam-crossing") || l.Contains("launch worked out") || l.Contains(" tour=") || l.Contains("[StationApproach]") || l.Contains("station approach plan") || l.Contains("follow body") || l.Contains("retarget") || l.Contains("may change only"))));
        }

        /// <summary>The made-up flight a lane injects, or null.</summary>
        internal static string Forged(string spec)
        {
            Match m = Regex.Match(spec, @"(?m)^injectedRecordings\s*=\s*""(forged-[^""]+)""");
            return m.Success ? m.Groups[1].Value : null;
        }

        // When the lane switches its first loop on: at the instant it warps to just before, or soon after the load (NaN).
        private static double SwitchedOnUT(List<Step> steps)
        {
            Step warp = steps.TakeWhile(s => s.Cmd != "MissionConfig").LastOrDefault(s => s.Cmd == "WarpToUT");
            return warp == null ? double.NaN : double.Parse(warp.Args["ut"], IC);
        }

        private static double Interval(Step config)
        {
            if (!config.Args.TryGetValue("intervalSeconds", out string seconds)) return double.NaN;
            Assert.Equal("sec", config.Args["unit"]);
            return double.Parse(seconds, IC);
        }

        private static LoopWorldBody[] Table(string preset) => preset != null && ForgedSave.IsJnsq(preset) ? JnsqTable.InGameOrder()
            : preset != null && ForgedSave.IsRescaled(preset) ? RescaledTable.Stock(RescaledTable.TwoAndAHalf) : preset != null && ForgedSave.IsMinorPlanets(preset)
            ? MinorPlanetsTable.StockOuterAndMinorPlanets() : OuterPlanetsTable.StockAndOuterPlanets();

        // The game's own format is read out of the cell that prints it.
        private static IEnumerable<string> BodyLines(LoopWorldBody[] bodies, string category = "OuterPlanetsReplay")
        {
            string cell = SourceTextCache.ReadAllText(Path.Combine(SyntheticRecordingTests.ProjectRoot, "Source", "Parsek", "InGameTests", "OuterPlanetsInGameTests.cs"));
            string format = Regex.Match(cell, @"""(body: name=\{0\} [^""]*)""").Groups[1].Value;
            Assert.Contains("sma={8:R} ecc={9:R} inc={10:R} lan={11:R} argPe={12:R} mna={13:R} epoch={14:R}", format);
            return bodies.Select((b, i) => "[Parsek][INFO][TestRunner] " + category + " (FLIGHT) " + string.Format(IC, format, b.Name, i,
                b.Parent ?? "(none)", b.Radius, b.AtmosphereDepth, b.Soi, b.Mu, b.RotationPeriod, b.Sma,
                b.Ecc, b.IncDeg, b.LanDeg, b.ArgPeDeg, b.MeanAnomalyAtEpoch, b.Epoch));
        }

        // The first lane of a planet pack holds the install to the table every made-up flight there is computed with. A number that
        // is off by one part in a hundred thousand moves a crossing by hundreds of metres: it has to red.
        [Theory]
        [InlineData(ForgedSave.OuterPlanetsPrefix)]
        [InlineData(ForgedSave.MinorPlanetsPrefix)]
        [InlineData(ForgedSave.RescaledPrefix)]
        [InlineData(ForgedSave.JnsqPrefix)]
        public void TheNumbersOfEveryBodyTheLanesFlyTo_AreHeldToTheTable(string pack)
        {
            LoopWorldBody[] table = Table(pack);
            string category = ForgedSave.IsRescaled(pack) ? "SystemBodies" : "OuterPlanetsReplay";
            var touched = new HashSet<string>(StringComparer.Ordinal);
            string[] lanes = Directory.GetFiles(Path.Combine(FixtureCorpus.RepoRoot(), "harness", "scenarios"), "*.toml")
                .Select(f => SourceTextCache.ReadAllText(f).Replace("\r\n", "\n")).Where(s => Forged(s) != null && Forged(s).StartsWith(pack, StringComparison.Ordinal)).ToArray();
            Assert.NotEmpty(lanes);
            using (LoopWorld world = ForgedSave.World(pack))
                foreach (string lane in lanes)
                {
                    foreach (Recording r in ForgedSave.Flight(Forged(lane), world).Committed)
                        touched.UnionWith(r.Points.Select(p => p.bodyName).Concat(r.OrbitSegments.Select(o => o.bodyName)));
                    LoopFlight.ResetStores();
                }
            // A pack leaves stock's own bodies as they are; a rescale and JNSQ change every one (the Sun has no orbit to be off, and the
            // lane that reads its line is held to it with all its patterns).
            if (ForgedSave.IsRescaled(pack)) touched.Remove("Sun");
            else touched.IntersectWith(OuterPlanetsTable.Names.Concat(MinorPlanetsTable.Names));
            string[] pins = lanes.SelectMany(s => DepartureTurnLaneSyncTests.Patterns(s, "required")).Where(p => p.Contains("body: name=")).ToArray();
            var wrong = new List<string>();
            foreach (string name in touched)
            {
                string pin = pins.SingleOrDefault(p => p.Contains("name=" + name + " "));
                if (pin == null)
                {
                    wrong.Add("no lane reads the numbers of " + name);
                    continue;
                }
                bool Fits(Action<LoopWorldBody> change)
                {
                    LoopWorldBody[] bodies = Table(pack);
                    change(bodies.Single(b => b.Name == name));
                    return Regex.IsMatch(string.Join("\n", BodyLines(bodies, category)), pin);
                }
                string line = BodyLines(table, category).Single(l => l.Contains("name=" + name + " "));
                if (!Fits(b => { })) wrong.Add(pin + " does not read " + line);
                foreach (double off in new[] { 1.0 - 1e-5, 1.0 + 1e-5 })
                    foreach ((string what, Action<LoopWorldBody> change) in new (string, Action<LoopWorldBody>)[]
                    {
                        ("radius", b => b.Radius *= off), ("mu", b => b.Mu *= off), ("sphere", b => b.Soi *= off),
                        ("orbit", b => b.Sma *= off), ("spin", b => b.RotationPeriod *= off), ("air", b => b.AtmosphereDepth = b.AtmosphereDepth * off + (off - 1.0)),
                        ("parent", b => b.Parent = "Tylo"),
                    })
                        if (Fits(change)) wrong.Add("a wrong " + what + " passes for " + name + ": " + line);
            }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        }

        // The lanes whose mission holds three moments of launch 0 (the edge it leaves, the edge it arrives at, the end)
        // work each out as the unit's anchor, the recorded offset without the cut laps, and the window's own seconds.
        // The two edges are held as far from the edge as the recorded moment is, also where the clock stands at one.
        // The third is after the wait at the target, whose seconds are in its number too.
        // catches: seconds of another window, or of a loop on its even step.
        [Theory]
        [InlineData("V2-loop-arrival-dwell.toml")]
        [InlineData("V3R-flight-arrival-reaim.toml")]
        [InlineData("V24W-duna-one-warp-stair.toml")]
        public void TheDwellLanes_HoldEachMomentWhereTheLoopShowsIt(string lane)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(lane);
            string Text(string key) => Regex.Match(spec, @"(?m)^" + key + @"\s*=\s*""?([\w./-]+)").Groups[1].Value;
            double Param(string key) => Text(key) == "" ? 0.0 : double.Parse(Text(key), IC);
            double interval = Param("loopIntervalSeconds");
            using (var m = new ReplayLaneModel(Text("saveTemplate").Substring("fixtures/saves/".Length), Text("treeId"),
                interval: interval > 0.0 ? interval : double.NaN, gameSun: true))
            {
                Assert.True(m.Unit.IsReaim);
                var wrong = new StringBuilder();
                foreach ((string key, double at) in new[] { ("depart", m.Unit.RecordedSoiExitUT + 1.0), // it stands at the edge before it leaves
                     ("arrive", m.Unit.AimedArrivalUT), ("park", double.NaN) })
                {
                    double recorded = m.Unit.SpanStartUT + Param(key + "OffsetSeconds");
                    double even = m.Unit.PhaseAnchorUT + GhostPlaybackLogic.CompressSpanUT(recorded, m.Unit.LoiterCuts) - m.Unit.SpanStartUT;
                    double shown = double.IsNaN(at) ? m.LiveAt(0, recorded) : m.LiveAt(0, at) - (at - recorded);
                    double off = shown - even - Param(key + "sLaterSeconds");
                    if (Math.Abs(off) > 0.01)
                        wrong.Append("\n" + key + "sLaterSeconds is " + (shown - even).ToString("F3", IC));
                }
                Assert.True(wrong.Length == 0, wrong + "\nown paths " + (m.Unit.PathClock != null));
            }
        }

        // LP-8's route waits 519 s and 1391 s in its low orbit on the first two launches.
        [Fact]
        public void TheMunRouteOfLp8DeliversTwiceBeforeTheLoopIsLookedAt()
        {
            using (var m = new ReplayLaneModel("interbody-route-recorded", "400394def77b42d39596a86e325d8d75"))
            {
                GhostPlaybackLogic.LoopUnit route = m.RouteUnit("8f644e71b1164df3bb735330127d2ee7", m.SwitchOnUT, out Parsek.Logistics.Route r);
                Assert.True(route.RelaunchSchedule.TryGetLaunchUT(0, out double first));
                Assert.True(route.RelaunchSchedule.TryGetLaunchUT(1, out double second));
                double Dock(double launch)
                {
                    double lo = launch, hi = launch + 90000.0; // before the next launch
                    for (int i = 0; i < 60; i++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (GhostPlaybackLogic.TryComputeUnitLoopUT(route, mid, out double head, out _) && head < r.RecordedDockUT) lo = mid;
                        else hi = mid;
                    }
                    return hi;
                }
                Assert.True(Math.Abs(first - 87628487.31) < 0.01 && Math.Abs(Dock(first) - 87715966.41) < 0.5
                    && Math.Abs(second - 87719621.55) < 0.01 && Math.Abs(Dock(second) - 87805824.82) < 0.5,
                    "launches " + first.ToString("F2", IC) + " " + second.ToString("F2", IC) + ", docks " + Dock(first).ToString("F2", IC)
                    + " " + Dock(second).ToString("F2", IC));
            }
        }

        private static readonly string[] BadLines =
        {
            "[Parsek][ERROR][Mission] x", "timejump refused reason=not-forward",
        };

        private static string AnyTree(string s) => Regex.Replace(Regex.Replace(s, "[0-9a-f]{32}", "TREE"), "cycle=cycle-[0-9]", "cycle=N");
    }
}
