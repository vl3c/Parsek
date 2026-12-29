using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>The ships of a world as the alarm links read them: persistentId and launch guid.</summary>
    internal sealed class AlarmWorld
    {
        internal readonly Dictionary<uint, string> GuidByPid = new Dictionary<uint, string>();
        internal readonly Dictionary<string, uint> PidByGuid =
            new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        internal void Add(uint pid, string guid)
        {
            if (pid == 0u)
                return;
            string known = VesselLaunchIdentity.KnownGuidOrNull(guid);
            GuidByPid[pid] = known;
            if (known != null)
                PidByGuid[known] = pid;
        }
    }

    /// <summary>The ship one stock alarm belongs to.</summary>
    internal sealed class AlarmShip
    {
        internal uint AlarmId;
        /// <summary>The ship's launch guid, null when it is not known.</summary>
        internal string Guid;
        /// <summary>The persistentId the alarm named the ship by.</summary>
        internal uint Pid;
    }

    /// <summary>
    /// Which ship each stock alarm belongs to, for the alarms that went through a Rewind, a Warp
    /// back or a Re-Fly (owner ruling 2026-12-29, "Keep all my alarms"; <see cref="AlarmCarry"/>
    /// makes the rows). Stock names an alarm's ship by <c>persistentId</c> alone
    /// (<c>AlarmTypeBase.vesselId</c>, KSP 1.12.5), which every launch of one craft shares, and
    /// drops any key it does not know from an ALARM node on its next save, so the launch guid is
    /// kept here, in the PARSEK node (<see cref="NodeName"/>, an additive child).
    ///
    /// <para>
    /// While the ship is not in the world its alarm names no ship (<c>vesselId</c> 0): left on
    /// the old number it would take the next launch of the same craft for its ship, and an Ap, Pe
    /// or SOI alarm recomputes its time from the ship it names. When the ship is back, under
    /// whatever number, the alarm names it again: at the spawn (<see cref="OnVesselSpawned"/>,
    /// before the ship's flight plan loads, so a maneuver alarm finds its node) or at the next
    /// <see cref="Tick"/>. An alarm with no row is stock's own and is never touched.
    /// </para>
    ///
    /// <para>
    /// The rows describe the alarm list of the save that carries them, so every load takes the
    /// loaded save's copy (<see cref="LoadStateCategory.AlarmShips"/>); a plain rewind's and a
    /// Discard Re-fly's persistent.sfs splice keeps the landed file's
    /// (<c>RevertInterceptor.SpliceLiveParsekScenarioNode</c>).
    /// </para>
    /// </summary>
    internal static class AlarmShipLinks
    {
        internal const string Tag = "Alarms";
        internal const string NodeName = "ALARM_SHIPS";
        internal const string RowName = "ALARM_SHIP";
        internal const float TickSeconds = 1f;
        /// <summary>A ship must be missing from this many ticks in a row before its alarm lets
        /// go of it: a scene start fills the vessel list over more than one frame.</summary>
        internal const int MissingTicksToWait = 2;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly List<AlarmShip> rows = new List<AlarmShip>();
        private static readonly Dictionary<uint, int> missingTicks = new Dictionary<uint, int>();
        private static float lastTickRealtime = float.MinValue;

        internal static IReadOnlyList<AlarmShip> Rows => rows;
        internal static int Count => rows.Count;

        internal static void ResetForTesting()
        {
            rows.Clear();
            missingTicks.Clear();
            lastTickRealtime = float.MinValue;
        }

        internal static bool TryGet(uint alarmId, out AlarmShip row)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].AlarmId == alarmId)
                {
                    row = rows[i];
                    return true;
                }
            row = null;
            return false;
        }

        // ------------------------------------------------------------------ the rule (pure)

        /// <summary>
        /// Pure: the persistentId <paramref name="ship"/> has in <paramref name="world"/>, 0 when
        /// it is not there. By launch guid, or a guid a Parsek spawn joins to it. With no guid
        /// known, the number the alarm names now is believed while it is in the world
        /// (<paramref name="currentPid"/>), else only a number a Parsek spawn joins to it: a
        /// ship that merely turns up with the old number may be another launch of the craft.
        /// </summary>
        internal static uint FindShip(AlarmShip ship, uint currentPid, AlarmWorld world)
        {
            string known = VesselLaunchIdentity.KnownGuidOrNull(ship.Guid);
            if (known != null)
            {
                if (world.PidByGuid.TryGetValue(known, out uint pid))
                    return pid;
                List<string> same = SpawnIdentityMap.SameVesselGuids(known);
                for (int i = 0; i < same.Count; i++)
                    if (world.PidByGuid.TryGetValue(same[i], out pid))
                        return pid;
                return 0u;
            }
            if (currentPid != 0u && world.GuidByPid.ContainsKey(currentPid))
                return currentPid;
            List<uint> samePids = SpawnIdentityMap.SameVesselPids(ship.Pid);
            for (int i = 0; i < samePids.Count; i++)
                if (world.GuidByPid.ContainsKey(samePids[i]))
                    return samePids[i];
            return 0u;
        }

        // ------------------------------------------------------------------ save and load

        /// <summary>Installs <paramref name="loaded"/> (a load's copy) in place of the rows.</summary>
        internal static void Replace(List<AlarmShip> loaded, string reason)
        {
            int before = rows.Count;
            rows.Clear();
            missingTicks.Clear();
            lastTickRealtime = float.MinValue;
            if (loaded != null)
                rows.AddRange(loaded);
            string line = string.Format(IC, "Alarm ships installed ({0}): rows={1} (was {2})",
                reason ?? "unspecified", rows.Count, before);
            if (rows.Count > 0 || before > 0)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Verbose(Tag, line);
        }

        internal static int SaveInto(ConfigNode parsekNode)
        {
            return Write(parsekNode, rows);
        }

        /// <summary>Pure: writes <paramref name="ships"/> into a PARSEK node in place of any
        /// earlier copy; no rows write nothing. Returns how many it wrote.</summary>
        internal static int Write(ConfigNode parsekNode, IReadOnlyList<AlarmShip> ships)
        {
            if (parsekNode == null)
                return 0;
            parsekNode.RemoveNodes(NodeName);
            if (ships == null || ships.Count == 0)
                return 0;
            ConfigNode root = parsekNode.AddNode(NodeName);
            for (int i = 0; i < ships.Count; i++)
            {
                ConfigNode n = root.AddNode(RowName);
                n.AddValue("alarmId", ships[i].AlarmId.ToString(IC));
                n.AddValue("shipPid", ships[i].Pid.ToString(IC));
                if (ships[i].Guid != null)
                    n.AddValue("shipGuid", ships[i].Guid);
            }
            return ships.Count;
        }

        /// <summary>Pure: reads what <see cref="Write"/> wrote; a row with no readable alarm id,
        /// or a second row of one alarm, is skipped.</summary>
        internal static List<AlarmShip> LoadFrom(ConfigNode parsekNode)
        {
            var result = new List<AlarmShip>();
            ConfigNode root = parsekNode != null ? parsekNode.GetNode(NodeName) : null;
            if (root == null)
                return result;
            var seen = new HashSet<uint>();
            int skipped = 0;
            foreach (ConfigNode n in root.GetNodes(RowName))
            {
                if (!uint.TryParse(n.GetValue("alarmId"), NumberStyles.None, IC, out uint alarmId) || !seen.Add(alarmId))
                {
                    skipped++;
                    continue;
                }
                uint.TryParse(n.GetValue("shipPid"), NumberStyles.None, IC, out uint pid);
                result.Add(new AlarmShip
                {
                    AlarmId = alarmId,
                    Pid = pid,
                    Guid = VesselLaunchIdentity.KnownGuidOrNull(n.GetValue("shipGuid")),
                });
            }
            if (skipped > 0)
                ParsekLog.Warn(Tag, string.Format(IC, "Alarm ships: skipped {0} unreadable row(s)", skipped));
            return result;
        }

        // ------------------------------------------------------------------ live

        /// <summary>A vessel Parsek spawned is in the world: an alarm that waits for it names it
        /// again. Called before the ship's flight plan loads. Never throws.
        /// <paramref name="isReplay"/> tells map ghosts and the camera drone from ships.</summary>
        internal static void OnVesselSpawned(
            string vesselGuid, uint vesselPid, string context, Func<uint, bool> isReplay)
        {
            if (rows.Count == 0)
                return;
            try
            {
                RelinkCore(vesselGuid, vesselPid, "spawn " + (context ?? "(none)"), false, isReplay);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Alarms not checked after a spawn (" + (context ?? "(none)") + "): "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>Once a second in the flight, Space Center and Tracking Station hosts, and
        /// only while there are rows. Never throws.</summary>
        internal static void Tick(float realtime, Func<uint, bool> isReplay)
        {
            if (rows.Count == 0 || (realtime >= lastTickRealtime && realtime - lastTickRealtime < TickSeconds))
                return;
            lastTickRealtime = realtime;
            try
            {
                RelinkCore(null, 0u, "tick", true, isReplay);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "alarm-ship-tick",
                    "Alarm ships not checked: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RelinkCore(
            string spawnedGuid, uint spawnedPid, string context, bool letGo, Func<uint, bool> isReplay)
        {
            AlarmClockScenario clock = AlarmClockScenario.Instance;
            if (clock == null || clock.alarms == null || FlightGlobals.fetch == null)
                return;
            var alarms = new Dictionary<uint, uint>();
            foreach (AlarmTypeBase a in clock.alarms.Values)
                if (a != null)
                    alarms[a.Id] = a.vesselId;
            AlarmWorld world = ReadWorld(isReplay);
            world.Add(spawnedPid, spawnedGuid);
            foreach (KeyValuePair<uint, uint> change in Relink(alarms, world, context, letGo))
                if (AlarmClockScenario.TryGetAlarm(change.Key, out AlarmTypeBase alarm) && alarm != null)
                    alarm.vesselId = change.Value;
        }

        /// <summary>
        /// Drops the rows of alarms that are gone and returns the alarms to point at another ship
        /// number (alarm id to persistentId, 0 for no ship). <paramref name="alarms"/> is the
        /// live list (alarm id to the number it names now). With <paramref name="letGo"/> false
        /// only links are made, none taken away. No live reads.
        /// </summary>
        internal static Dictionary<uint, uint> Relink(
            Dictionary<uint, uint> alarms, AlarmWorld world, string context, bool letGo)
        {
            var changes = new Dictionary<uint, uint>();
            int dropped = 0;
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                AlarmShip row = rows[i];
                if (!alarms.TryGetValue(row.AlarmId, out uint current))
                {
                    if (!letGo)
                        continue;
                    rows.RemoveAt(i);
                    missingTicks.Remove(row.AlarmId);
                    dropped++;
                    continue;
                }
                uint found = FindShip(row, current, world);
                if (found != 0u)
                    missingTicks.Remove(row.AlarmId);
                if (found == current)
                    continue;
                if (found == 0u)
                {
                    if (!letGo)
                        continue;
                    // Another launch under the old number is let go of at once: an Ap or Pe alarm
                    // follows the ship it names from its first frame.
                    if (!world.GuidByPid.ContainsKey(current))
                    {
                        missingTicks.TryGetValue(row.AlarmId, out int missing);
                        missingTicks[row.AlarmId] = ++missing;
                        if (missing < MissingTicksToWait)
                            continue;
                    }
                    missingTicks.Remove(row.AlarmId);
                }
                changes[row.AlarmId] = found;
                ParsekLog.Info(Tag, string.Format(IC,
                    "Alarm {0}: alarmId={1} ship pid {2} -> {3} guid={4} at={5}",
                    found != 0u ? "points at its ship again" : "waits for its ship",
                    row.AlarmId, current, found, row.Guid ?? "(unknown)", context ?? "(none)"));
            }
            if (dropped > 0)
                ParsekLog.Info(Tag, string.Format(IC,
                    "Alarm ships dropped with their alarms: dropped={0} rows={1}", dropped, rows.Count));
            return changes;
        }

        /// <summary>The ships in the world, dead ones and those <paramref name="isReplay"/> names
        /// (map ghosts, the camera drone) left out.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static AlarmWorld ReadWorld(Func<uint, bool> isReplay)
        {
            var world = new AlarmWorld();
            if (FlightGlobals.fetch == null || FlightGlobals.Vessels == null)
                return world;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v.state == Vessel.State.DEAD || isReplay(v.persistentId))
                    continue;
                world.Add(v.persistentId, VesselLaunchIdentity.LaunchGuidToText(v.id));
            }
            return world;
        }
    }
}
