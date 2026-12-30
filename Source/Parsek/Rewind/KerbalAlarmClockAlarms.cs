using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Contracts;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The alarms of the mod Kerbal Alarm Clock (read from version 3.14.2.7), which keeps a list
    /// of its own in its own scenario module. They follow the rules of the stock alarms: a Parsek
    /// clock jump stops at one that stops warp or pauses the game (<c>JumpAlarmStop</c>, flight
    /// recorder design 14.6.1), and a Rewind, a Warp back or a Re-Fly keeps them all
    /// (<c>AlarmCarry</c>, design 14.1).
    ///
    /// <para>
    /// Three things differ from stock. An alarm names its ship by launch guid
    /// (<c>Vessel.id</c>), never by a number another launch shares, so no ship rows are needed: a
    /// ship that came back under a new guid is found through the spawns that join the two
    /// (<see cref="SpawnIdentityMap"/>). The mod deletes the alarm of a contract that is not in
    /// the game, also of one that returns later in the timeline, so such an alarm is a plain one
    /// until its contract is there. And a repeating alarm makes its next copy when it rings, so a
    /// copy whose original will ring again is left out or rings without making another.
    /// </para>
    ///
    /// <para>All of the mod is reached by name (<c>SupportedMods</c> lists the names). A mod of
    /// another shape gets one warning and keeps its own behaviour.</para>
    /// </summary>
    internal static class KerbalAlarmClockAlarms
    {
        internal const string Tag = "Alarms";
        internal const string ModName = "Kerbal Alarm Clock";
        internal const string ClockTypeName = "KerbalAlarmClock.KerbalAlarmClock";
        internal const string AlarmTypeName = "KerbalAlarmClock.KACAlarm";
        internal const string ModuleName = "KerbalAlarmClockScenario";
        internal const string ModuleTypeName = "KerbalAlarmClock.KerbalAlarmClockScenario";
        internal const string StorageNode = "KACAlarmListStorage";
        internal const string ListNode = "list";

        internal const string TypeRaw = "Raw";
        internal const string TypeContract = "Contract";
        internal const string TypeContractAuto = "ContractAuto";
        /// <summary>Rings by the clock of the PC: its time is no game time.</summary>
        internal const string TypeEarthTime = "EarthTime";
        private const string TypeApoapsis = "Apoapsis";
        private const string TypePeriapsis = "Periapsis";
        private const string TypeTransferModelled = "TransferModelled";

        internal const string IdKey = "ID";
        internal const string ShipKey = "VesselID";
        internal const string TypeKey = "TypeOfAlarm";
        internal const string TimeKey = "AlarmTimeStorage";
        internal const string ContractKey = "ContractGUIDStorage";
        private const string RepeatKey = "RepeatAlarm";

        internal const float TickSeconds = 1f;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static float lastTickRealtime = float.MinValue;

        /// <summary>The mod's main class; null when it is not installed.</summary>
        internal static readonly Type Clock = AccessTools.TypeByName(ClockTypeName);
        private static readonly Members Live = ResolveLive();

        // ------------------------------------------------------------------ the mod, by name

        /// <summary>What Parsek reads of the mod.</summary>
        internal sealed class Members
        {
            /// <summary>Static, <c>List&lt;KACAlarm&gt;</c>: the one list of every scene.</summary>
            internal FieldInfo Alarms;
            /// <summary>Of the clock addon, <c>List&lt;Contract&gt;</c>: the contracts whose
            /// alarms the mod keeps, renewed on each of its worker runs.</summary>
            internal FieldInfo Contracts;
            internal FieldInfo Id;
            internal FieldInfo Name;
            internal FieldInfo Ship;
            internal FieldInfo Enabled;
            internal FieldInfo Triggered;
            internal FieldInfo Type;
            internal FieldInfo ContractGuid;
            internal PropertyInfo Time;
            internal PropertyInfo HaltWarp;
            internal PropertyInfo PauseGame;

            internal bool Complete => Alarms != null && Contracts != null && Id != null && Name != null && Ship != null
                && Enabled != null && Triggered != null && Type != null && ContractGuid != null && Time != null
                && HaltWarp != null && PauseGame != null;
        }

        private static Members ResolveLive()
        {
            if (Clock == null)
                return null;
            Members m = Resolve(Clock, Clock.Assembly.GetType(AlarmTypeName, false));
            if (m == null)
                ParsekLog.Warn(Tag, ModName + " has another shape than the version read: its alarms do not stop " +
                    "a time jump, and after a rewind they are those of the save");
            return m;
        }

        /// <summary>The members by name; null when one is missing or of another kind.</summary>
        internal static Members Resolve(Type clock, Type alarm)
        {
            if (clock == null || alarm == null)
                return null;
            FieldInfo alarms = Field(clock, "alarms", null);
            var m = new Members
            {
                Alarms = alarms != null && alarms.IsStatic && typeof(IList).IsAssignableFrom(alarms.FieldType) ? alarms : null,
                Contracts = Field(clock, "lstContracts", typeof(List<Contract>)),
                Id = Field(alarm, "ID", typeof(string)),
                Name = Field(alarm, "Name", typeof(string)),
                Ship = Field(alarm, "VesselID", typeof(string)),
                Enabled = Field(alarm, "Enabled", typeof(bool)),
                Triggered = Field(alarm, "Triggered", typeof(bool)),
                Type = Field(alarm, "TypeOfAlarm", null),
                ContractGuid = Field(alarm, "ContractGUID", typeof(Guid)),
                Time = Property(alarm, "AlarmTimeUT", typeof(double)),
                HaltWarp = Property(alarm, "HaltWarp", typeof(bool)),
                PauseGame = Property(alarm, "PauseGame", typeof(bool)),
            };
            if (m.Type != null && !m.Type.FieldType.IsEnum)
                m.Type = null;
            return m.Complete ? m : null;
        }

        private static FieldInfo Field(Type type, string name, Type valueType)
        {
            FieldInfo field = AccessTools.DeclaredField(type, name);
            return field != null && (valueType == null || field.FieldType == valueType) ? field : null;
        }

        private static PropertyInfo Property(Type type, string name, Type valueType)
        {
            PropertyInfo property = AccessTools.DeclaredProperty(type, name);
            return property != null && property.PropertyType == valueType && property.CanRead ? property : null;
        }

        // ------------------------------------------------------------------ the jump

        /// <summary>Hands every alarm that rings by game time to <paramref name="add"/>: id, name,
        /// time, has rung, stops warp or pauses the game. Nothing without the mod.</summary>
        internal static void ReadForJump(Action<string, string, double, bool, bool> add)
        {
            if (Live != null)
                ReadForJump(Live, add);
        }

        internal static void ReadForJump(Members m, Action<string, string, double, bool, bool> add)
        {
            var alarms = (IList)m.Alarms.GetValue(null);
            for (int i = 0; alarms != null && i < alarms.Count; i++)
            {
                object a = alarms[i];
                if (a == null || TypeOf(m, a) == TypeEarthTime)
                    continue;
                // The mod itself slows the warp for an enabled alarm of these two kinds.
                bool stops = (bool)m.Enabled.GetValue(a)
                    && ((bool)m.HaltWarp.GetValue(a, null) || (bool)m.PauseGame.GetValue(a, null));
                add((string)m.Id.GetValue(a), (string)m.Name.GetValue(a), (double)m.Time.GetValue(a, null),
                    (bool)m.Triggered.GetValue(a), stops);
            }
        }

        private static string TypeOf(Members m, object alarm) => m.Type.GetValue(alarm).ToString();

        // ------------------------------------------------------------------ capture

        /// <summary>
        /// The mod's live list as its own scenario module writes it, an alarm on a replay ship put
        /// on the ship it replays; null without the mod or without a list to read. Called before
        /// <c>LoadGame</c>. Never fails the load. <paramref name="flownShipOf"/>: the launch guid
        /// of the ship a map ghost replays, by the ghost's number, or null.
        /// </summary>
        internal static ConfigNode CaptureLive(string label, Func<uint, bool> isReplay, Func<uint, string> flownShipOf)
        {
            if (Live == null)
                return null;
            try
            {
                ConfigNode storage = SaveLiveModule();
                if (storage == null)
                {
                    ParsekLog.Info(Tag, label + ": no live " + ModName + " list to keep across the load");
                    return null;
                }
                int moved = PutReplayAlarmsOnTheirShips(storage, ReadReplayShips(isReplay, flownShipOf));
                ParsekLog.Info(Tag, string.Format(IC, "{0}: live {1} alarms captured: alarms={2} fromReplayShips={3}",
                    label, ModName, Items(storage).Length, moved));
                return storage;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"{label}: capturing the live {ModName} alarms failed ({ex.GetType().Name}: " +
                    $"{ex.Message}); the load keeps the save's own");
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ConfigNode SaveLiveModule()
        {
            List<ScenarioModule> modules = ScenarioRunner.Instance != null ? ScenarioRunner.GetLoadedModules() : null;
            for (int i = 0; modules != null && i < modules.Count; i++)
                if (modules[i] != null && modules[i].GetType().FullName == ModuleTypeName)
                {
                    var node = new ConfigNode("SCENARIO");
                    modules[i].Save(node);
                    return node.GetNode(StorageNode);
                }
            return null;
        }

        /// <summary>The guid of each replay ship on the map, with that of the ship it replays.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Dictionary<string, string> ReadReplayShips(
            Func<uint, bool> isReplay, Func<uint, string> flownShipOf)
        {
            var ships = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (FlightGlobals.fetch == null || FlightGlobals.Vessels == null)
                return ships;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || !isReplay(v.persistentId))
                    continue;
                string flown = flownShipOf(v.persistentId);
                if (flown != null)
                    ships[VesselLaunchIdentity.LaunchGuidToText(v.id)] = flown;
            }
            return ships;
        }

        /// <summary>Pure over the nodes: how many alarms named a replay ship.</summary>
        internal static int PutReplayAlarmsOnTheirShips(ConfigNode storage, IDictionary<string, string> flownByReplay)
        {
            int moved = 0;
            foreach (ConfigNode alarm in Items(storage))
            {
                string ship = VesselLaunchIdentity.KnownGuidOrNull(ShipGuid(alarm));
                if (ship == null || !flownByReplay.TryGetValue(ship, out string flown))
                    continue;
                alarm.SetValue(ShipKey, ToModGuid(flown), true);
                moved++;
            }
            return moved;
        }

        // ------------------------------------------------------------------ merge

        /// <summary>The counts of one merge, for its log line.</summary>
        internal struct MergeResult
        {
            internal int FromSave;
            internal int Both;
            internal int FromNow;
            internal int ArmedAgain;
            /// <summary>Names its ship by the guid that ship has in the landed world.</summary>
            internal int ShipChanged;
            /// <summary>Contract alarms made plain until their contract is in the game.</summary>
            internal int OnContract;
            /// <summary>Copies of a repeating alarm that rings again and makes them again.</summary>
            internal int RepeatsLeftOut;
            /// <summary>Ap and Pe alarms that ring again but leave the next one to a later alarm.</summary>
            internal int RepeatsHandedOn;
            internal int Total;
        }

        /// <summary>Merges the captured list into <paramref name="module"/>, the loaded game's node
        /// of the mod's scenario module (null when it has none). The caller guards it.</summary>
        internal static void ApplyTo(ConfigNode module, ConfigNode liveStorage, string label, AlarmWorld landed, double landingUT)
        {
            if (module == null)
            {
                ParsekLog.Warn(Tag, $"{label}: the loaded game has no {ModName}, its live alarms are not kept");
                return;
            }
            MergeResult r = Merge(module, liveStorage, landed, landingUT);
            ParsekLog.Info(Tag, string.Format(IC,
                "{0}: {1} alarms merged: total={2} saveOnly={3} both={4} nowOnly={5} armedAgain={6} shipChanged={7} " +
                "onContract={8} repeatsLeftOut={9} repeatsHandedOn={10} landingUT={11:F1}",
                label, ModName, r.Total, r.FromSave, r.Both, r.FromNow, r.ArmedAgain, r.ShipChanged, r.OnContract,
                r.RepeatsLeftOut, r.RepeatsHandedOn, landingUT));
        }

        /// <summary>
        /// Pure over the nodes: <paramref name="module"/> (the loaded save's module, changed in
        /// place) gets the save's alarms and the live ones at once. One in both is taken as it is
        /// now, one whose time is ahead of the landing is armed again.
        /// </summary>
        internal static MergeResult Merge(ConfigNode module, ConfigNode live, AlarmWorld landed, double landingUT)
        {
            var result = new MergeResult();
            var now = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            foreach (ConfigNode alarm in Items(live))
                if (!string.IsNullOrEmpty(alarm.GetValue(IdKey)))
                    now[alarm.GetValue(IdKey)] = alarm;

            var merged = new List<ConfigNode>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode alarm in Items(module.GetNode(StorageNode)))
            {
                string id = alarm.GetValue(IdKey) ?? string.Empty;
                if (id.Length > 0 && !seen.Add(id))
                    continue;
                bool both = now.TryGetValue(id, out ConfigNode current);
                if (both) result.Both++;
                else result.FromSave++;
                merged.Add((both ? current : alarm).CreateCopy());
            }
            foreach (ConfigNode alarm in Items(live))
            {
                string id = alarm.GetValue(IdKey) ?? string.Empty;
                if (id.Length > 0 && !seen.Add(id))
                    continue;
                result.FromNow++;
                merged.Add(alarm.CreateCopy());
            }

            result.RepeatsLeftOut = LeaveOutRepeats(merged, landingUT);
            result.RepeatsHandedOn = HandOnOrbitRepeats(merged, landingUT);
            foreach (ConfigNode alarm in merged)
                Place(alarm, landed, landingUT, ref result);
            result.Total = merged.Count;

            // The live storage node is the frame: a save older than the mod's first alarm has none.
            ConfigNode storage = live.CreateCopy();
            storage.name = StorageNode;
            storage.RemoveNodes(ListNode);
            if (merged.Count > 0)
            {
                ConfigNode list = storage.AddNode(ListNode);
                foreach (ConfigNode alarm in merged)
                    list.AddNode(alarm);
            }
            module.RemoveNodes(StorageNode);
            module.AddNode(storage);
            return result;
        }

        private static void Place(ConfigNode alarm, AlarmWorld landed, double landingUT, ref MergeResult result)
        {
            string type = alarm.GetValue(TypeKey);
            if (type != TypeEarthTime && TimeOf(alarm) > landingUT
                && (IsTrue(alarm, "Triggered") || IsTrue(alarm, "Actioned")))
            {
                alarm.SetValue("Triggered", "False", true);
                alarm.SetValue("Actioned", "False", true);
                alarm.SetValue("AlarmWindowClosed", "False", true);
                result.ArmedAgain++;
            }
            string ship = FindShip(ShipGuid(alarm), () => landed);
            if (ship != null)
            {
                alarm.SetValue(ShipKey, ToModGuid(ship), true);
                result.ShipChanged++;
            }
            if ((type == TypeContract || type == TypeContractAuto)
                && VesselLaunchIdentity.KnownGuidOrNull(alarm.GetValue(ContractKey)) != null)
            {
                alarm.SetValue(TypeKey, TypeRaw, true);
                result.OnContract++;
            }
        }

        /// <summary>
        /// Pure: of the alarms ahead of the landing that repeat one another, only the first stays.
        /// The mod copies a repeating alarm to its next time when it rings, so after a rewind the
        /// first one and its later copy would both go on, and double with each rewind. The mod's
        /// own look for a transfer alarm of the same window finds none that has a margin.
        /// </summary>
        private static int LeaveOutRepeats(List<ConfigNode> alarms, double landingUT)
        {
            var first = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            foreach (ConfigNode alarm in alarms)
            {
                string series = SeriesOf(alarm, landingUT);
                if (series != null && !IsOrbitRepeat(alarm)
                    && (!first.TryGetValue(series, out ConfigNode earliest) || TimeOf(alarm) < TimeOf(earliest)))
                    first[series] = alarm;
            }
            return alarms.RemoveAll(alarm =>
            {
                string series = SeriesOf(alarm, landingUT);
                return series != null && first.TryGetValue(series, out ConfigNode earliest)
                    && !ReferenceEquals(earliest, alarm) && IsCopyOf(alarm, earliest);
            });
        }

        /// <summary>
        /// Pure: of the Ap or Pe alarms of one ship ahead of the landing only the last goes on
        /// repeating; the others stay and ring once. The mod makes the next one only while the
        /// ship is in the world when it rings, and after a rewind that ship may be away until its
        /// flight has replayed: with the copies left out the row would end there, with all of them
        /// repeating it would multiply once the ship is back.
        /// </summary>
        private static int HandOnOrbitRepeats(List<ConfigNode> alarms, double landingUT)
        {
            var last = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
            int handedOn = 0;
            foreach (ConfigNode alarm in alarms)
            {
                string series = IsOrbitRepeat(alarm) ? SeriesOf(alarm, landingUT) : null;
                if (series == null)
                    continue;
                if (last.TryGetValue(series, out ConfigNode latest))
                {
                    bool later = TimeOf(alarm) > TimeOf(latest);
                    (later ? latest : alarm).SetValue(RepeatKey, "False", true);
                    handedOn++;
                    if (!later)
                        continue;
                }
                last[series] = alarm;
            }
            return handedOn;
        }

        private static bool IsOrbitRepeat(ConfigNode alarm)
        {
            string type = alarm.GetValue(TypeKey);
            return type == TypeApoapsis || type == TypePeriapsis;
        }

        /// <summary>What a copy shares with its original (<c>KACAlarm.Duplicate</c>); null for an
        /// alarm that makes no copy (<c>CreateAlarmRepeats</c>), is switched off or is behind the
        /// landing.</summary>
        private static string SeriesOf(ConfigNode alarm, double landingUT)
        {
            if (!IsTrue(alarm, RepeatKey) || !IsTrue(alarm, "Enabled") || !(TimeOf(alarm) > landingUT)
                || !(IsOrbitRepeat(alarm) || alarm.GetValue(TypeKey) == TypeTransferModelled || PeriodOf(alarm) > 0.0))
                return null;
            return string.Join("\n", new[]
            {
                alarm.GetValue(TypeKey), alarm.GetValue(ShipKey), alarm.GetValue("Name"), alarm.GetValue("NotesStorage"),
                alarm.GetValue("AlarmMarginSecs"), alarm.GetValue("RepeatAlarmPeriodStorage"),
                alarm.GetValue("XferOriginBodyName"), alarm.GetValue("XferTargetBodyName"),
            });
        }

        private static bool IsCopyOf(ConfigNode alarm, ConfigNode first)
        {
            if (first.GetValue(TypeKey) == TypeTransferModelled)
                return true; // the next window of the same two bodies, whenever that is
            double period = PeriodOf(first);
            double periods = (TimeOf(alarm) - TimeOf(first)) / period;
            return periods > 0.5 && Math.Abs(periods - Math.Round(periods)) * period < 1.0;
        }

        /// <summary>The guid <paramref name="ship"/> goes by in the world, when that is another
        /// than its own; null when it is there itself, not there at all, or no ship's guid.</summary>
        private static string FindShip(string ship, Func<AlarmWorld> world)
        {
            string known = VesselLaunchIdentity.KnownGuidOrNull(ship);
            if (known == null)
                return null;
            List<string> same = SpawnIdentityMap.SameVesselGuids(known);
            if (same.Count == 0 || world().PidByGuid.ContainsKey(known))
                return null;
            for (int i = 0; i < same.Count; i++)
                if (world().PidByGuid.ContainsKey(same[i]))
                    return same[i];
            return null;
        }

        // ------------------------------------------------------------------ live

        /// <summary>
        /// Once a second in the flight, Space Center and Tracking Station hosts: an alarm whose
        /// ship is back under another guid names it again, and the alarm of a contract that is in
        /// the game again is a contract alarm again. Never throws.
        /// </summary>
        internal static void Tick(float realtime, Func<uint, bool> isReplay)
        {
            if (Live == null || (realtime >= lastTickRealtime && realtime - lastTickRealtime < TickSeconds))
                return;
            lastTickRealtime = realtime;
            try
            {
                AlarmWorld world = null;
                HashSet<Guid> contracts = null;
                TickOver(Live, () => world ?? (world = AlarmShipLinks.ReadWorld(isReplay)),
                    () => contracts ?? (contracts = ReadModContracts()));
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "kac-tick",
                    ModName + " alarms not checked: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>One look at the live list. The world and the contracts are read only when an
        /// alarm asks for them.</summary>
        internal static void TickOver(Members m, Func<AlarmWorld> world, Func<HashSet<Guid>> contracts)
        {
            var alarms = (IList)m.Alarms.GetValue(null);
            for (int i = 0; alarms != null && i < alarms.Count; i++)
            {
                object a = alarms[i];
                if (a == null)
                    continue;
                string named = (string)m.Ship.GetValue(a);
                string ship = FindShip(named, world);
                if (ship != null)
                {
                    m.Ship.SetValue(a, ToModGuid(ship));
                    ParsekLog.Info(Tag, $"{ModName} alarm points at its ship again: alarmId={m.Id.GetValue(a)} guid {named} -> {ToModGuid(ship)}");
                }
                var contract = (Guid)m.ContractGuid.GetValue(a);
                if (contract == Guid.Empty || TypeOf(m, a) != TypeRaw || !contracts().Contains(contract))
                    continue;
                m.Type.SetValue(a, Enum.Parse(m.Type.FieldType, TypeContract));
                ParsekLog.Info(Tag, $"{ModName} alarm is on its contract again: alarmId={m.Id.GetValue(a)} contract={contract}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static HashSet<Guid> ReadModContracts()
        {
            var guids = new HashSet<Guid>();
            UnityEngine.Object clock = UnityEngine.Object.FindObjectOfType(Clock);
            if (clock == null || !(Live.Contracts.GetValue(clock) is List<Contract> contracts))
                return guids;
            for (int i = 0; i < contracts.Count; i++)
                if (contracts[i] != null)
                    guids.Add(contracts[i].ContractGuid);
            return guids;
        }

        // ------------------------------------------------------------------ the nodes

        private static ConfigNode[] Items(ConfigNode storage)
        {
            ConfigNode list = storage?.GetNode(ListNode);
            return list != null ? list.GetNodes() : new ConfigNode[0];
        }

        /// <summary>The ship an alarm names; a crew alarm keeps the kerbal's name in that field.</summary>
        private static string ShipGuid(ConfigNode alarm) => alarm.GetValue(ShipKey);

        /// <summary>A guid as the mod writes and compares it (<c>Vessel.id.ToString()</c>).</summary>
        private static string ToModGuid(string guid) => new Guid(guid).ToString();

        private static double TimeOf(ConfigNode alarm) => Number(alarm, TimeKey);

        private static double PeriodOf(ConfigNode alarm) => Number(alarm, "RepeatAlarmPeriodStorage");

        private static double Number(ConfigNode alarm, string key)
        {
            return double.TryParse(alarm.GetValue(key), NumberStyles.Float, IC, out double value) ? value : double.NaN;
        }

        private static bool IsTrue(ConfigNode alarm, string key)
        {
            return bool.TryParse(alarm.GetValue(key), out bool value) && value;
        }
    }
}
