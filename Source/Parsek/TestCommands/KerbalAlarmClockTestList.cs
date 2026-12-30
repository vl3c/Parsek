using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The alarm list of the mod Kerbal Alarm Clock for the automation: the <c>Alarms</c> step
    /// with <c>clock=kac</c> (<see cref="TestCommandAlarms"/>) and the in-game cell of a jump that
    /// stops at the mod's alarm. An alarm goes into the mod's own list; the mod rings it.
    /// </summary>
    internal static class KerbalAlarmClockTestList
    {
        /// <summary>The mod's own names of what an alarm does (<c>KACAlarm.AlarmActionEnum</c>):
        /// nothing at all, or stop the warp without a message.</summary>
        internal const string DoNothing = "DoNothing";
        internal const string StopWarp = "KillWarpOnly";

        private static readonly Type AlarmType = KerbalAlarmClockAlarms.Clock?.Assembly.GetType(KerbalAlarmClockAlarms.AlarmTypeName, false);
        private static readonly KerbalAlarmClockAlarms.Members Members = KerbalAlarmClockAlarms.Resolve(KerbalAlarmClockAlarms.Clock, AlarmType);

        /// <summary>The live list; null when the mod is not installed or has another shape.</summary>
        internal static IList Alarms => Members != null ? (IList)Members.Alarms.GetValue(null) : null;

        internal static object Add(string name, double ut, Guid? ship, string action)
        {
            object alarm = Activator.CreateInstance(AlarmType);
            Members.Name.SetValue(alarm, name);
            Members.Time.SetValue(alarm, ut, null);
            if (ship.HasValue)
                Members.Ship.SetValue(alarm, ship.Value.ToString());
            PropertyInfo actions = AlarmType.GetProperty("AlarmActionConvert");
            actions.SetValue(alarm, Enum.Parse(actions.PropertyType, action), null);
            Alarms.Add(alarm);
            return alarm;
        }

        internal static object Find(string name)
        {
            foreach (object alarm in Alarms)
                if (alarm != null && string.Equals(NameOf(alarm), name, StringComparison.Ordinal))
                    return alarm;
            return null;
        }

        internal static string NameOf(object alarm) => (string)Members.Name.GetValue(alarm);
        internal static double TimeOf(object alarm) => (double)Members.Time.GetValue(alarm, null);
        internal static bool HasRung(object alarm) => (bool)Members.Triggered.GetValue(alarm);

        /// <summary>One alarm as the step answers it; its ship is told by launch guid.</summary>
        internal static List<KeyValuePair<string, string>> Describe(object alarm)
        {
            string ship = VesselLaunchIdentity.KnownGuidOrNull((string)Members.Ship.GetValue(alarm));
            uint pid = 0u;
            bool here = ship != null && AlarmShipLinks.ReadWorld(GhostMapPresence.IsGhostOrDroneVessel)
                .PidByGuid.TryGetValue(ship, out pid);
            return TestCommandAlarms.Entry((string)Members.Id.GetValue(alarm), Members.Type.GetValue(alarm).ToString(),
                TimeOf(alarm), pid, TestCommandAlarms.ShipToken(ship != null, here), false, HasRung(alarm));
        }
    }
}
