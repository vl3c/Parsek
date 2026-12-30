using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What the player's alarm list was when a rewind was clicked.</summary>
    internal sealed class AlarmCapture
    {
        /// <summary>Stock's alarm clock was there to read. False: only the mod's was.</summary>
        internal bool HasStock = true;
        /// <summary>Stock's own ALARM nodes, in the list's order.</summary>
        internal readonly List<ConfigNode> Alarms = new List<ConfigNode>();
        /// <summary>The ship of each alarm that has one, by alarm id.</summary>
        internal readonly Dictionary<uint, AlarmShip> Ships = new Dictionary<uint, AlarmShip>();
        /// <summary>The list of the mod Kerbal Alarm Clock (<see cref="KerbalAlarmClockAlarms"/>),
        /// null without it.</summary>
        internal ConfigNode KerbalAlarmClock;
    }

    /// <summary>
    /// A rewind keeps every alarm (owner ruling 2026-12-29, "Keep all my alarms"; flight recorder
    /// design 14.1). After a Rewind to Launch, a Warp back, a Warp to game start, a Re-Fly start
    /// or a Discard Re-fly, stock's alarm list holds the alarms of the save it lands in and those
    /// the player has now, at once. Each of those loads captures the live list before
    /// <c>GamePersistence.LoadGame</c> and merges it into the loaded game before anything starts
    /// that game or writes it to persistent.sfs. F9, the Load menu and a stock revert keep the
    /// save's own list, as stock does. A Mission Rewatch goes back to its career afterwards and
    /// holds the alarms meanwhile, so its start merges nothing.
    ///
    /// <para>
    /// An alarm in both lists is taken as it is now. One the player deleted after the save was
    /// written comes back with the save. An alarm whose time is ahead of the landing is armed
    /// again: stock never rings an alarm twice (<c>AlarmTypeBase.triggered</c>), and its moment is
    /// still to come. An alarm for a ship the landed world lacks waits for it
    /// (<see cref="AlarmShipLinks"/>).
    /// </para>
    ///
    /// <para>The list of the mod Kerbal Alarm Clock is captured and merged beside stock's, each on
    /// its own: what fails in one costs the other nothing (<see cref="KerbalAlarmClockAlarms"/>).</para>
    /// </summary>
    internal static class AlarmCarry
    {
        internal const string Tag = "Alarms";
        internal const string StockModuleName = "AlarmClockScenario";
        internal const string ParsekModuleName = "ParsekScenario";
        internal const string ListNode = "ALARMS";
        internal const string AlarmNode = "ALARM";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>The counts of one merge, for its log line.</summary>
        internal sealed class MergeResult
        {
            /// <summary>In the save only.</summary>
            internal int FromSave;
            /// <summary>In both, taken as it is now.</summary>
            internal int Both;
            /// <summary>In the live list only.</summary>
            internal int FromNow;
            internal int OnShip;
            internal int Waiting;
            internal int ArmedAgain;
            internal readonly List<AlarmShip> Ships = new List<AlarmShip>();
        }

        // ------------------------------------------------------------------ capture

        /// <summary>The live alarm lists, or null when there is none to read. Never fails the
        /// load. Called before <c>LoadGame</c>, which empties the vessel tables.
        /// <paramref name="isReplay"/> and <paramref name="recordingOfGhost"/> read the map ghosts
        /// (<c>GhostMapPresence</c>), <paramref name="recordings"/> the effective recordings.</summary>
        internal static AlarmCapture CaptureLive(string label, Func<uint, bool> isReplay,
            Func<uint, string> recordingOfGhost, Func<IEnumerable<Recording>> recordings)
        {
            AlarmCapture capture = CaptureStock(label, isReplay, recordingOfGhost, recordings);
            ConfigNode mod = KerbalAlarmClockAlarms.CaptureLive(label, isReplay, pid =>
            {
                string recordingId = recordingOfGhost(pid);
                return recordingId != null ? RecordedShipGuid(pid, recordingId, recordings()) : null;
            });
            if (mod == null)
                return capture;
            capture = capture ?? new AlarmCapture { HasStock = false };
            capture.KerbalAlarmClock = mod;
            return capture;
        }

        private static AlarmCapture CaptureStock(string label, Func<uint, bool> isReplay,
            Func<uint, string> recordingOfGhost, Func<IEnumerable<Recording>> recordings)
        {
            try
            {
                AlarmCapture capture = CaptureLiveCore(isReplay, recordingOfGhost, recordings);
                ParsekLog.Info(Tag, capture == null
                    ? label + ": no live alarm clock to keep across the load"
                    : string.Format(IC, "{0}: live alarms captured: alarms={1} withShip={2}",
                        label, capture.Alarms.Count, capture.Ships.Count));
                return capture;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"{label}: capturing the live alarms failed ({ex.GetType().Name}: {ex.Message}); " +
                    "the load keeps the save's own");
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static AlarmCapture CaptureLiveCore(Func<uint, bool> isReplay,
            Func<uint, string> recordingOfGhost, Func<IEnumerable<Recording>> recordings)
        {
            AlarmClockScenario clock = AlarmClockScenario.Instance;
            if (clock == null || clock.alarms == null)
                return null;
            var nodes = new List<ConfigNode>();
            foreach (AlarmTypeBase alarm in clock.alarms.Values)
            {
                if (alarm == null)
                    continue;
                var node = new ConfigNode(AlarmNode);
                alarm.Save(node);
                nodes.Add(node);
            }
            return Capture(nodes, AlarmShipLinks.ReadWorld(isReplay),
                pid => RecordedShipGuid(pid, recordingOfGhost(pid), recordings()));
        }

        /// <summary>
        /// Pure: the live alarms with the ship of each. A ship is known by the alarm's row, else
        /// by the live vessel under its number, else by what the recordings say of that number
        /// (<paramref name="recordedGuid"/>).
        /// </summary>
        internal static AlarmCapture Capture(
            IEnumerable<ConfigNode> alarms, AlarmWorld world, Func<uint, string> recordedGuid)
        {
            var capture = new AlarmCapture();
            foreach (ConfigNode node in alarms)
            {
                if (!TryReadId(node, out uint id))
                    continue;
                capture.Alarms.Add(node);
                if (AlarmShipLinks.TryGet(id, out AlarmShip row))
                {
                    capture.Ships[id] = row;
                    continue;
                }
                uint pid = ReadPid(node);
                if (pid == 0u)
                    continue;
                if (!world.GuidByPid.TryGetValue(pid, out string guid) || guid == null)
                    guid = VesselLaunchIdentity.KnownGuidOrNull(recordedGuid?.Invoke(pid));
                capture.Ships[id] = new AlarmShip { AlarmId = id, Guid = guid, Pid = pid };
            }
            return capture;
        }

        /// <summary>
        /// Pure: the launch guid of a ship no longer in the world, from the recordings: that of
        /// the recording a map ghost replays, else the one guid every recording under that number
        /// carries. Null when they carry several (one craft launched more than once) or none.
        /// </summary>
        internal static string RecordedShipGuid(uint pid, string ghostRecordingId, IEnumerable<Recording> recordings)
        {
            string only = null;
            foreach (Recording rec in recordings)
            {
                if (rec == null)
                    continue;
                string guid = VesselLaunchIdentity.KnownGuidOrNull(rec.RecordedVesselGuid);
                if (guid == null)
                    continue;
                if (ghostRecordingId != null)
                {
                    if (string.Equals(rec.RecordingId, ghostRecordingId, StringComparison.Ordinal))
                        return guid;
                    continue;
                }
                if (rec.VesselPersistentId != pid && rec.SpawnedVesselPersistentId != pid)
                    continue;
                if (only != null && !string.Equals(only, guid, StringComparison.OrdinalIgnoreCase))
                    return null;
                only = guid;
            }
            return only;
        }

        // ------------------------------------------------------------------ merge

        /// <summary>
        /// Merges the captured lists into the loaded game's and writes the ships of the stock
        /// alarms into the game's PARSEK node. Called after the load and before the game is
        /// written, started or made the current one. Never fails the load.
        /// <paramref name="strippedShips"/>: the ships (persistentId, launch guid) the save itself
        /// held, for a plain rewind, which takes its own ship and the ones that come back later
        /// out of the file before it is parsed.
        /// </summary>
        internal static void ApplyTo(Game game, AlarmCapture live, string label,
            IEnumerable<(uint pid, string guid)> strippedShips = null)
        {
            if (game == null || live == null)
                return;
            try
            {
                if (RewatchHooks.CallVisitStampTicks() != 0)
                {
                    ParsekLog.Info(Tag, label + ": a Mission Rewatch holds the alarms, none merged");
                    return;
                }
                if (live.HasStock)
                    ApplyToCore(game, live, label, strippedShips);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"{label}: keeping the live alarms failed ({ex.GetType().Name}: {ex.Message}); " +
                    "the load keeps the save's own");
            }
            if (live.KerbalAlarmClock == null)
                return;
            try
            {
                KerbalAlarmClockAlarms.ApplyTo(FindModule(game, KerbalAlarmClockAlarms.ModuleName),
                    live.KerbalAlarmClock, label, ReadLanded(game, null), LandingUT(game));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"{label}: keeping the live alarms of {KerbalAlarmClockAlarms.ModName} failed " +
                    $"({ex.GetType().Name}: {ex.Message}); the load keeps the save's own");
            }
        }

        /// <summary>The ships of the loaded game; each is also put into
        /// <paramref name="guidByPid"/> when one is given.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static AlarmWorld ReadLanded(Game game, IDictionary<uint, string> guidByPid)
        {
            var landed = new AlarmWorld();
            if (game.flightState?.protoVessels != null)
                foreach (ProtoVessel pv in game.flightState.protoVessels)
                    if (pv != null)
                    {
                        string guid = VesselLaunchIdentity.ReadLaunchGuid(pv);
                        landed.Add(pv.persistentId, guid);
                        if (guidByPid != null)
                            guidByPid[pv.persistentId] = guid;
                    }
            return landed;
        }

        private static double LandingUT(Game game)
        {
            return game.flightState != null ? game.flightState.universalTime : double.NaN;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ApplyToCore(Game game, AlarmCapture live, string label,
            IEnumerable<(uint pid, string guid)> strippedShips)
        {
            ConfigNode clock = FindModule(game, StockModuleName);
            if (clock == null)
            {
                ParsekLog.Warn(Tag, label + ": the loaded game has no alarm clock, the live alarms are not kept");
                return;
            }

            var saved = new Dictionary<uint, string>();
            if (strippedShips != null)
                foreach ((uint pid, string guid) in strippedShips)
                    saved[pid] = guid;
            AlarmWorld landed = ReadLanded(game, saved);

            ConfigNode parsek = FindModule(game, ParsekModuleName);
            double landingUT = LandingUT(game);
            MergeResult r = Merge(clock, live, AlarmShipLinks.LoadFrom(parsek), saved, landed, landingUT);
            if (parsek != null)
                AlarmShipLinks.Write(parsek, r.Ships);
            else if (r.Ships.Count > 0)
                ParsekLog.Warn(Tag, label + ": the loaded game has no Parsek node, a waiting alarm will not find its ship");
            ParsekLog.Info(Tag, string.Format(IC,
                "{0}: alarms merged: total={1} saveOnly={2} both={3} nowOnly={4} onShip={5} waiting={6} armedAgain={7} landingUT={8:F1}",
                label, r.FromSave + r.Both + r.FromNow, r.FromSave, r.Both, r.FromNow, r.OnShip, r.Waiting,
                r.ArmedAgain, landingUT));
        }

        private static ConfigNode FindModule(Game game, string moduleName)
        {
            for (int i = 0; game.scenarios != null && i < game.scenarios.Count; i++)
                if (game.scenarios[i] != null && game.scenarios[i].moduleName == moduleName)
                    return game.scenarios[i].GetData();
            return null;
        }

        /// <summary>
        /// Pure over the nodes: the rule above. <paramref name="clock"/> is the loaded save's
        /// alarm clock node, changed in place (its settings stay the save's);
        /// <paramref name="savedRows"/> and <paramref name="savedShips"/> (persistentId to launch
        /// guid) say which ship an alarm of the save names; <paramref name="landed"/> is the
        /// world the load lands in.
        /// </summary>
        internal static MergeResult Merge(
            ConfigNode clock, AlarmCapture live, IReadOnlyList<AlarmShip> savedRows,
            IDictionary<uint, string> savedShips, AlarmWorld landed, double landingUT)
        {
            var result = new MergeResult();
            ConfigNode list = clock.GetNode(ListNode) ?? clock.AddNode(ListNode);
            ConfigNode[] saved = list.GetNodes(AlarmNode);
            var now = new Dictionary<uint, ConfigNode>();
            for (int i = 0; i < live.Alarms.Count; i++)
                if (TryReadId(live.Alarms[i], out uint id))
                    now[id] = live.Alarms[i];
            var rowById = new Dictionary<uint, AlarmShip>();
            for (int i = 0; savedRows != null && i < savedRows.Count; i++)
                rowById[savedRows[i].AlarmId] = savedRows[i];

            list.RemoveNodes(AlarmNode);
            var written = new HashSet<uint>();
            for (int i = 0; i < saved.Length; i++)
            {
                if (!TryReadId(saved[i], out uint id))
                {
                    list.AddNode(saved[i]);
                    result.FromSave++;
                    continue;
                }
                if (!written.Add(id))
                    continue;
                if (now.TryGetValue(id, out ConfigNode current))
                {
                    result.Both++;
                    Place(list, current.CreateCopy(), id, live.Ships, landed, landingUT, result);
                    continue;
                }
                result.FromSave++;
                uint pid = ReadPid(saved[i]);
                if (pid != 0u && !rowById.ContainsKey(id))
                {
                    string guid = null;
                    savedShips?.TryGetValue(pid, out guid);
                    rowById[id] = new AlarmShip { AlarmId = id, Guid = VesselLaunchIdentity.KnownGuidOrNull(guid), Pid = pid };
                }
                Place(list, saved[i], id, rowById, landed, landingUT, result);
            }
            for (int i = 0; i < live.Alarms.Count; i++)
                if (TryReadId(live.Alarms[i], out uint id) && written.Add(id))
                {
                    result.FromNow++;
                    Place(list, live.Alarms[i].CreateCopy(), id, live.Ships, landed, landingUT, result);
                }
            return result;
        }

        private static void Place(
            ConfigNode list, ConfigNode alarm, uint id, IDictionary<uint, AlarmShip> ships,
            AlarmWorld landed, double landingUT, MergeResult result)
        {
            if (ships.TryGetValue(id, out AlarmShip ship))
            {
                uint pid = AlarmShipLinks.FindShip(ship, ReadPid(alarm), landed);
                alarm.SetValue("vesselId", pid.ToString(IC), true);
                result.Ships.Add(ship);
                if (pid != 0u) result.OnShip++;
                else result.Waiting++;
            }
            if (double.TryParse(alarm.GetValue("ut"), NumberStyles.Float, IC, out double ut) && ut > landingUT
                && (IsTrue(alarm, "triggered") || IsTrue(alarm, "actioned")))
            {
                alarm.SetValue("triggered", "False", true);
                alarm.SetValue("actioned", "False", true);
                result.ArmedAgain++;
            }
            list.AddNode(alarm);
        }

        private static bool IsTrue(ConfigNode node, string key)
        {
            return bool.TryParse(node.GetValue(key), out bool value) && value;
        }

        private static bool TryReadId(ConfigNode node, out uint id)
        {
            id = 0u;
            return node != null && uint.TryParse(node.GetValue("id"), NumberStyles.None, IC, out id);
        }

        private static uint ReadPid(ConfigNode node)
        {
            return uint.TryParse(node.GetValue("vesselId"), NumberStyles.None, IC, out uint pid) ? pid : 0u;
        }
    }
}
