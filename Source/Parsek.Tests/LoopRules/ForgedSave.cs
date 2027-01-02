using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Parsek.Tests.Generators;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Puts a forged flight in a save the game can load: the injection preset family <c>forged-NAME</c>
    /// (<see cref="ForgedFlights"/>, the stock system), <c>forged-opm-NAME</c> (<see cref="OuterPlanetsFlights"/>, the
    /// <c>modded-planets</c> install) and <c>forged-mpe-NAME</c> (<see cref="MinorPlanetsFlights"/>, the
    /// <c>modded-minor-planets</c> install), <c>forged-x25-NAME</c> (a flight of <see cref="ForgedFlights"/> in stock's planets 2.5
    /// times larger, <see cref="RescaledFlights"/>, the <c>modded-rescale</c> install), <c>forged-jnsq-NAME</c> (the same list in
    /// JNSQ's planets, and its flights between bodies stock does not have, the <c>modded-jnsq</c> install), the flights of
    /// <see cref="ProbesToJool"/>, those of <see cref="RetouchedFlights"/> and <see cref="HomeFromMinmus"/>.
    /// A new flight in any list is a preset by its name alone.
    ///
    /// <para>The host save gets the flight's tree, its sidecars and its mission entry (loop off), all written by the product;
    /// its clock is set past the flight's end; and every station the flight docks with stands in FLIGHTSTATE with the pid,
    /// the launch guid, the root part and the orbit the flight has it on. A base stands LANDED at the flight's own place, whose
    /// height is not the ground's: do not load it (keep the focus elsewhere). The host's own vessels stay; it may have none.</para>
    /// </summary>
    internal static class ForgedSave
    {
        internal const string Prefix = "forged-", OuterPlanetsPrefix = "forged-opm-", MinorPlanetsPrefix = "forged-mpe-", RescaledPrefix = "forged-x25-",
            JnsqPrefix = "forged-jnsq-";
        /// <summary><c>forged-old-route-NAME</c>: the save holds a supply route of that flight as 1.0.6 wrote it, its first ship
        /// <see cref="UnderWay"/> of the way along, or with all of its ships under way.</summary>
        internal const string OldRoute = "old-route-";
        /// <summary><c>forged-old-loop-NAME</c>: the save holds that flight looped since its end by 1.0.6, with every ship 1.0.6 has under way
        /// at once.</summary>
        internal const string OldLoop = "old-loop-";
        private const double SecondsAfterTheEnd = 100.0, UnderWay = 0.6;
        // The second part of VesselSnapshotBuilder.FlatProbeLander.
        private const string FlatProbeLanderEngine = "liquidEngineMini.v2";
        private const uint FlatProbeLanderEnginePid = 101111;
        /// <summary>The parts of the ship every flight is drawn as.</summary>
        internal static readonly uint[] ShipParts = { 100000u, FlatProbeLanderEnginePid };
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // Three stock parts a committed save holds as the game wrote them: an X200-16 tank as root, a docking port, a probe core.
        private const string StationDonorSave = "duna-second-station", StationDonor = "Duna Station II";
        // Modules of that save's other mods.
        private static readonly string[] ForeignModules = { "KOSNameTag", "MechJebCore" };

        internal static bool IsOuterPlanets(string preset) => preset.StartsWith(OuterPlanetsPrefix, StringComparison.Ordinal);

        internal static bool IsMinorPlanets(string preset) => preset.StartsWith(MinorPlanetsPrefix, StringComparison.Ordinal);

        internal static bool IsJnsq(string preset) => preset.StartsWith(JnsqPrefix, StringComparison.Ordinal);

        /// <summary>A flight of <see cref="RescaledFlights"/>.</summary>
        internal static bool IsRescaled(string preset) => IsJnsq(preset) || preset.StartsWith(RescaledPrefix, StringComparison.Ordinal);

        private static string RescaledName(string preset) => IsJnsq(preset) ? RescaledFlights.Jnsq + ":" + preset.Substring(JnsqPrefix.Length)
            : RescaledFlights.TwoAndAHalf + ":" + preset.Substring(RescaledPrefix.Length);

        private static int GameNumber(string preset, string body) => IsMinorPlanets(preset) ? MinorPlanetsTable.GameNumber(body)
            : IsJnsq(preset) ? JnsqTable.GameNumber(body) : OuterPlanetsTable.GameNumber(body);

        /// <summary>The flights of <see cref="ProbesToJool"/>: several ships, so not made from a list of stops.</summary>
        internal static bool IsProbesToJool(string preset) => preset.StartsWith(Prefix, StringComparison.Ordinal)
            && ProbesToJool.Names.Contains(preset.Substring(Prefix.Length));

        /// <summary>The flights of <see cref="RetouchedFlights"/>: a forged one whose record holds one thing more.</summary>
        internal static bool IsRetouched(string preset) => preset.StartsWith(Prefix, StringComparison.Ordinal)
            && RetouchedFlights.Names.Contains(preset.Substring(Prefix.Length));

        internal static bool IsOldRoute(string preset) => preset.StartsWith(Prefix + OldRoute, StringComparison.Ordinal);

        internal static bool IsOldLoop(string preset) => preset.StartsWith(Prefix + OldLoop, StringComparison.Ordinal);

        // The preset of the flight itself.
        private static string FlightOf(string preset) => IsOldLoop(preset) ? Prefix + preset.Substring(Prefix.Length + OldLoop.Length) : preset;

        internal static LoopWorld World(string preset) => IsRescaled(preset) ? RescaledFlights.World(RescaledFlights.SystemOf(RescaledName(preset)))
            : IsMinorPlanets(preset) ? MinorPlanetsTable.World() : IsOuterPlanets(preset) ? OuterPlanetsTable.World() : LoopWorld.Stock();

        /// <summary>Forges the flight a preset names, in the world given.</summary>
        internal static ForgedFlight Flight(string preset, LoopWorld world)
        {
            preset = FlightOf(preset);
            if (IsRescaled(preset))
                return RescaledFlights.Make(world, RescaledName(preset));
            if (IsMinorPlanets(preset))
                return MinorPlanetsFlights.Make(world, preset.Substring(MinorPlanetsPrefix.Length));
            if (IsOuterPlanets(preset))
                return OuterPlanetsFlights.Make(world, preset.Substring(OuterPlanetsPrefix.Length));
            if (IsProbesToJool(preset))
                return ProbesToJool.Make(world, preset.Substring(Prefix.Length));
            if (preset == Prefix + HomeFromMinmus.Name)
                return HomeFromMinmus.Make(world);
            if (IsRetouched(preset))
                return RetouchedFlights.Make(world, preset.Substring(Prefix.Length));
            if (preset.StartsWith(Prefix, StringComparison.Ordinal))
                return ForgedFlights.Make(world, preset.Substring(Prefix.Length));
            throw new ArgumentException("not a forged preset: " + preset);
        }

        /// <summary>The id of the preset's tree, without making the flight.</summary>
        internal static string TreeId(string preset) => IsOldLoop(preset) ? TreeId(FlightOf(preset)) : IsProbesToJool(preset) ? ProbesToJool.TreeId(preset.Substring(Prefix.Length))
            : preset == Prefix + HomeFromMinmus.Name ? HomeFromMinmus.TreeId : ForgeIds.TreeId(ForgedFlights.FromUT, (IsRescaled(preset) ? RescaledFlights.Get(RescaledName(preset)) : IsMinorPlanets(preset)
            ? MinorPlanetsFlights.Get(preset.Substring(MinorPlanetsPrefix.Length)) : IsOuterPlanets(preset)
            ? OuterPlanetsFlights.Get(preset.Substring(OuterPlanetsPrefix.Length)) : IsRetouched(preset)
            ? RetouchedFlights.Get(preset.Substring(Prefix.Length)) : ForgedFlights.Get(preset.Substring(Prefix.Length))).Stops());

        /// <summary>The save's clock: whole seconds, so it is the same on every machine.</summary>
        internal static double ClockUT(ForgedFlight f) => Math.Ceiling(f.EndUT) + SecondsAfterTheEnd;

        /// <summary>Writes the flight into <paramref name="saveDir"/>: the sidecars once, the tree, the mission, the stations and
        /// the clock into each of <paramref name="files"/> that exists.</summary>
        internal static void Inject(string preset, string saveDir, params string[] files)
        {
            LoopFlight.ResetStores();
            using (ParsekLog.SuppressScope())
            using (LoopWorld world = World(preset))
            {
                ForgedFlight f = Flight(preset, world);
                WriteSidecars(preset, f, Path.Combine(saveDir, "Parsek", "Recordings"));
                var tree = new ConfigNode("RECORDING_TREE");
                f.Tree.Save(tree);
                Mission entry = f.AsLoopMission();
                double clock = ClockUT(f);
                if (IsOldLoop(preset))
                    clock = ShipsOf106UnderWayUT(world, f);
                else
                {
                    entry.LoopPlayback = false;
                    entry.LoopAnchorUT = entry.LoopTrueWindowsFromUT = double.NaN;
                }
                var mission = new ConfigNode("MISSION");
                entry.Save(mission);
                ScenarioWriter writer = new ScenarioWriter().AddTree(tree).AddScenarioNode("MISSION", mission);
                if (IsOldRoute(preset))
                {
                    var routes = new ConfigNode("PARSEK");
                    clock = SaveARunningRouteOf106(world, f, routes);
                    foreach (ConfigNode node in routes.GetNodes())
                        writer.AddScenarioNode(node.name, node);
                }
                foreach (string file in files.Select(n => Path.Combine(saveDir, n)).Where(File.Exists))
                {
                    string host = File.ReadAllText(file);
                    string staged = SetStage(preset, writer.InjectIntoSave(host), f, clock);
                    File.WriteAllText(file, host.Contains("\r\n") ? staged.Replace("\n", "\r\n") : staged);
                }
            }
            LoopFlight.ResetStores();
        }

        /// <summary>When 1.0.6 has all ships of the looped flight under way, <see cref="UnderWay"/> of the time they are: whole seconds. Its
        /// mission is saved with no <c>loopRules107FromUT</c>, as 1.0.6 did.</summary>
        private static double ShipsOf106UnderWayUT(LoopWorld world, ForgedFlight f)
        {
            LoopFlight l = ForgedFlights.Play(world, f, false);
            if (l.Refusal != null) throw new InvalidOperationException(l.Refusal);
            if (!MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, l.Mode, l.Faithful, out GhostPlaybackLogic.LoopUnit old, of106: true))
                throw new InvalidOperationException("1.0.6 has no loop of this flight");
            double fromUT = GhostPlaybackLogic.NextLoopLaunchUT(old, l.NowUT);
            if (!GhostPlaybackLogic.TryGetRunUnderWay(old, fromUT + 1.0, out _, out double untilUT))
                throw new InvalidOperationException("no run of 1.0.6 under way");
            // The further ships leave one window after the other.
            int ships = MissionLoopUnitBuilder.PlannedShips(old, out int windows, out int stride);
            fromUT += (ships - 1) * stride * (old.CadenceSeconds / windows);
            if (!(fromUT < untilUT)) throw new InvalidOperationException("the ships of 1.0.6 are never all under way");
            return Math.Floor(fromUT + UnderWay * (untilUT - fromUT));
        }

        /// <summary>Writes the route the product makes of the flight, running since the flight's end on the timing of 1.0.6 and
        /// saved by it, and gives the clock: whole seconds.</summary>
        private static double SaveARunningRouteOf106(LoopWorld world, ForgedFlight f, ConfigNode into)
        {
            LoopFlight l = ForgedFlights.Play(world, f, true);
            if (l.Refusal != null) throw new InvalidOperationException(l.Refusal);
            Route route = l.Route;
            route.Name = "Route of 1.0.6";
            route.LoopRules107FromUT = double.NaN; // as saved by 1.0.6: no rule of 1.0.7 for any launch
            LoopFlight.ForgetBuilds();
            l.Mission = RouteBackingMission.BuildMission(route, l.NowUT);
            GhostPlaybackLogic.LoopUnit old = l.Build().Unit;
            if (l.EveryShip != null) old = old.OfFlight(l.EveryShip);
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, l.NowUT);
            if (!GhostPlaybackLogic.TryGetRunUnderWay(old.Ships?[0] ?? old, launchUT + 1.0, out _, out double endUT))
                throw new InvalidOperationException("no run of 1.0.6 under way");
            double clock = Math.Floor(launchUT + UnderWay * (endUT - launchUT));
            if (old.Ships != null)
            {
                // The last ship has left and the first is not done.
                double lastUT = launchUT;
                for (int ship = 1; ship < old.Ships.Count; ship++)
                    lastUT = old.Ships.NextLaunchUT(lastUT + 1.0);
                clock = Math.Floor(0.5 * (lastUT + Math.Min(endUT, old.Ships.NextLaunchUT(lastUT + 1.0))));
                if (!(clock > lastUT && clock < endUT))
                    throw new InvalidOperationException("the ships of 1.0.6 are never all under way");
            }
            route.RunsTodaysTiming = true;
            route.BackingCadenceSeconds = old.CadenceSeconds;
            route.BackingPhaseAnchorUT = old.PhaseAnchorUT;
            route.ReaimWindowBasisEngaged = RouteLoopClock.DeriveWindowBasis(old) == RouteWindowBasis.ReaimWindows;
            route.LastObservedLoopCycleIndex = RouteLoopClock.DockCycleIndexAt(old, route.RecordedDockUT, clock);
            // The stops the ship has behind it, and its dispatch at the first of them.
            string run = RouteOrchestrator.NextCycleId(route);
            for (int stop = 0; route.Stops.Count > 1 && stop < route.Stops.Count; stop++)
            {
                long docked = RouteLoopClock.DockCycleIndexAt(old, route.Stops[stop].RecordedDockUT, clock);
                if (docked <= route.LastObservedLoopCycleIndex) break;
                if (stop == 0) RouteOrchestrator.EmitDispatchDebit(route, clock, run, false, 0);
                route.Stops[stop].LastFiredCycleIndex = docked;
            }
            RouteStore.SaveRoutesTo(into);
            return clock;
        }

        /// <summary>Injects the flight into a copy of a host save in a new folder outside the repo, and gives the folder.</summary>
        internal static string InjectIntoCopy(string preset, string host)
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-forged-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.Copy(Path.Combine(host, "persistent.sfs"), Path.Combine(dir, "persistent.sfs"));
            Inject(preset, dir, "persistent.sfs");
            return dir;
        }

        internal static void WriteSidecars(string preset, ForgedFlight f, string dir)
        {
            foreach (Recording r in f.Committed)
            {
                bool station = f.Stations.Any(s => s.Pid == r.VesselPersistentId);
                if (!station) r.PartEvents.Add(EngineOffAtTheStart(r));
                WriteSidecars(r, station ? StationVessel(preset, f.Stations.First(s => s.Pid == r.VesselPersistentId), r.StartUT)
                    : VesselSnapshotBuilder.FlatProbeLander(r.VesselName, r.VesselPersistentId).WithLaunchGuid(r.RecordedVesselGuid).Build(), dir);
            }
        }

        /// <summary>What the recorder writes for an idle engine (<c>PartStateSeeder.EmitEngineShutdownSentinel</c>). A ghost of a
        /// recording with no engine event at all is taken for a dropped booster, and its engines burn.</summary>
        private static PartEvent EngineOffAtTheStart(Recording r) => new PartEvent
        {
            ut = r.StartUT,
            eventType = PartEventType.EngineShutdown,
            partPersistentId = FlatProbeLanderEnginePid,
            partName = FlatProbeLanderEngine,
        };

        /// <summary>One committed row's files, written by the product, with a ghost to look at. No vessel snapshot: the game puts
        /// no real ship at the end of a flight nobody flew.</summary>
        internal static void WriteSidecars(Recording r, ConfigNode ghost, string dir)
        {
            Directory.CreateDirectory(dir);
            r.GhostVisualSnapshot = ghost;
            r.GhostSnapshotMode = RecordingSidecarStore.DetermineGhostSnapshotMode(r);
            r.FilesDirty = true;
            string at = Path.Combine(dir, r.RecordingId);
            if (!RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(r, at + ".prec", at + "_vessel.craft", at + "_ghost.craft", incrementEpoch: false))
                throw new InvalidOperationException("no sidecars written for " + r.RecordingId);
        }

        // ------------------------------------------------------------------ FLIGHTSTATE

        /// <summary>The save with its clock and the live stations set, its lines ended by LF. <paramref name="save"/> may hold
        /// both line ends: on Windows <see cref="ScenarioWriter"/> writes CRLF into a host save that has LF.</summary>
        internal static string SetStage(string preset, string save, ForgedFlight f, double clock)
        {
            save = save.Replace("\r\n", "\n");
            int state = save.IndexOf("\tFLIGHTSTATE", StringComparison.Ordinal);
            Match ut = new Regex(@"(?m)^\t\tUT = [^\r\n]*").Match(save, state);
            if (state < 0 || !ut.Success) throw new InvalidOperationException("the host save has no clock");
            double was = double.Parse(ut.Value.Substring(ut.Value.IndexOf('=') + 1), IC);
            if (was > f.StartUT) throw new InvalidOperationException("the host save's clock is past the flight's start");
            save = save.Remove(ut.Index, ut.Length).Insert(ut.Index, "\t\tUT = " + clock.ToString("R", IC));
            // After the last vessel of the save, or, in one that has none, before FLIGHTSTATE closes.
            int last = save.LastIndexOf("\n\t\tVESSEL\n", StringComparison.Ordinal);
            bool none = last < state;
            string close = none ? "\n\t}\n" : "\n\t\t}\n";
            int end = save.IndexOf(close, none ? state : last, StringComparison.Ordinal) + (none ? 1 : close.Length);
            var nodes = new StringBuilder();
            foreach (ForgedStation s in f.Stations.Where(s => !s.Gone))
                ScenarioWriter.WriteNode(nodes, StationVessel(preset, s, clock), "VESSEL", 2);
            return save.Insert(end, nodes.ToString().Replace("\r\n", "\n"));
        }

        /// <summary>The station as a vessel on rails: the parts of <see cref="StationDonor"/>, the flight's own ids, on the
        /// flight's orbit told at <paramref name="ut"/>.</summary>
        private static ConfigNode StationVessel(string preset, ForgedStation s, double ut)
        {
            ConfigNode v = FixtureCorpus.LoadTextNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), StationDonorSave, "persistent.sfs"))
                .GetNode("GAME").GetNode("FLIGHTSTATE").GetNodes("VESSEL").Single(n => n.GetValue("name") == StationDonor);
            // The orbit the game writes for a craft at rest on the ground has e = 1 and no size.
            OrbitSegment o = s.OnGround ? new OrbitSegment { eccentricity = 1.0, epoch = ut } : s.Conic.ToSegment(s.Body, ut, ut);
            if (s.OnGround)
            {
                v.SetValue("sit", "LANDED");
                v.SetValue("landed", "True");
                v.SetValue("landedAt", s.Body);
                v.SetValue("lat", s.Lat.ToString("R", IC));
                v.SetValue("lon", s.Lon.ToString("R", IC));
                v.SetValue("alt", s.Alt.ToString("R", IC));
            }
            v.SetValue("pid", s.LaunchGuid);
            v.SetValue("persistentId", s.Pid.ToString(IC));
            v.SetValue("name", s.OnGround ? "Forged " + s.Name : "Forged Station " + s.Name);
            v.SetValue("lct", ut.ToString("R", IC));
            v.SetValue("lastUT", ut.ToString("R", IC));
            v.SetValue("ref", (s.Pid + 1u).ToString(IC));
            ConfigNode orbit = v.GetNode("ORBIT");
            orbit.SetValue("SMA", o.semiMajorAxis.ToString("R", IC));
            orbit.SetValue("ECC", o.eccentricity.ToString("R", IC));
            orbit.SetValue("INC", o.inclination.ToString("R", IC));
            orbit.SetValue("LPE", o.argumentOfPeriapsis.ToString("R", IC));
            orbit.SetValue("LAN", o.longitudeOfAscendingNode.ToString("R", IC));
            orbit.SetValue("MNA", o.meanAnomalyAtEpoch.ToString("R", IC));
            orbit.SetValue("EPH", o.epoch.ToString("R", IC));
            orbit.SetValue("REF", GameNumber(preset, s.Body).ToString(IC));
            uint k = 0;
            foreach (ConfigNode part in v.GetNodes("PART"))
            {
                // ForgeWriter names the root by flight id pid + 1 and the parts by persistent id from pid + 100.
                part.SetValue("uid", (s.Pid + 1u + k).ToString(IC));
                part.SetValue("cid", (s.Pid + 500u + k).ToString(IC));
                part.SetValue("mid", (s.Pid + 900u).ToString(IC));
                part.SetValue("launchID", (s.Pid % 1000000u / 1000u).ToString(IC));
                part.SetValue("persistentId", (s.Pid + 100u + k).ToString(IC));
                List<ConfigNode> keep = part.GetNodes("MODULE").Where(m => !ForeignModules.Contains(m.GetValue("name"))).ToList();
                part.RemoveNodes("MODULE");
                foreach (ConfigNode m in keep) part.AddNode(m);
                k++;
            }
            return v;
        }
    }
}
