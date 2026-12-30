using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>What an <c>Alarms</c> step does.</summary>
    internal enum AlarmsOp
    {
        Add = 0,
        Delete,
        List,
    }

    /// <summary>
    /// Pure half of the automation-only <c>Alarms</c> verb: alarms put into the stock Alarm
    /// Clock, deleted from it and read back (lanes RF-34 to RF-36: a rewind keeps every alarm),
    /// or with <c>clock=kac</c> into the list of the mod Kerbal Alarm Clock (lane KAC-2).
    /// Single-phase, in the scenes that hold the vessel list.
    /// <para><b>Grammar.</b> <c>cmd=Alarms op=add title=&lt;text&gt; dt=&lt;seconds&gt;
    /// [type=raw|maneuver] [ship=active|none]</c>, <c>op=delete title=&lt;text&gt;</c>,
    /// <c>op=list [title=&lt;text&gt;]</c>, each with <c>[clock=stock|kac]</c>. A title names one alarm: <c>add</c> refuses one that
    /// is taken.</para>
    /// <para><c>op=add</c> rings <c>dt</c> seconds from now, with no message, no warp stop and no
    /// sound, and stays in the list after it rang. <c>type=maneuver</c> puts a maneuver node of
    /// zero delta-v on the active ship <c>dt</c> seconds plus a minute ahead and sets stock's
    /// maneuver alarm on it, a minute before the node; it is always the active ship's.
    /// <c>type=raw</c> (the default) belongs to no ship, or with <c>ship=active</c> to the active
    /// one. The mod's alarms are of <c>type=raw</c>.</para>
    /// <para><b>Answer.</b> OK payload <c>op= count=</c>, and for the alarm named by
    /// <c>title=</c> also <c>alarmId= type= ut= pid= ship= node= triggered=</c>
    /// (<c>ship=none</c>: the alarm names no ship; <c>missing</c>: no such ship is in the world;
    /// else <c>here</c>; <c>node=true</c>: stock's maneuver alarm holds its node). Each step logs
    /// one <c>alarms entry</c> line per alarm of the list, then <c>alarms complete:</c> with the
    /// payload.</para>
    /// </summary>
    internal static class TestCommandAlarms
    {
        internal const string Verb = "Alarms";
        internal const string OpKey = "op";
        internal const string TitleKey = "title";
        internal const string DtKey = "dt";
        internal const string TypeKey = "type";
        internal const string ShipKey = "ship";
        internal const string ClockKey = "clock";

        internal const string TypeRaw = "raw";
        internal const string TypeManeuver = "maneuver";
        internal const string ShipActive = "active";
        internal const string ShipNone = "none";
        internal const string ClockStock = "stock";
        internal const string ClockKac = "kac";

        /// <summary>Stock's maneuver alarm rings this long before its node
        /// (<c>AlarmTypeManeuver.marginEntry</c>, set by the applier).</summary>
        internal const double ManeuverMarginSeconds = 60.0;

        internal const string OpArgMissingReason = "alarms-op-arg-missing";
        internal const string OpArgInvalidReason = "alarms-op-arg-invalid";
        internal const string TitleArgMissingReason = "alarms-title-arg-missing";
        internal const string DtArgInvalidReason = "alarms-dt-arg-invalid";
        internal const string TypeArgInvalidReason = "alarms-type-arg-invalid";
        internal const string ShipArgInvalidReason = "alarms-ship-arg-invalid";
        internal const string ClockArgInvalidReason = "alarms-clock-arg-invalid";
        internal const string NoAlarmClockReason = "alarms-no-alarm-clock";
        internal const string TitleTakenReason = "alarms-title-taken";
        internal const string TitleNotFoundReason = "alarms-title-not-found";
        internal const string NoActiveShipReason = "alarms-no-active-ship";
        internal const string NoNodeSolverReason = "alarms-no-node-solver";

        // Literal, in order: hlib's ALARMS_REASONS mirrors this array (AlarmsSourceSyncTests).
        internal static readonly string[] Reasons =
        {
            "alarms-op-arg-missing", "alarms-op-arg-invalid", "alarms-title-arg-missing",
            "alarms-dt-arg-invalid", "alarms-type-arg-invalid", "alarms-ship-arg-invalid",
            "alarms-no-alarm-clock", "alarms-title-taken", "alarms-title-not-found",
            "alarms-no-active-ship", "alarms-no-node-solver", "alarms-clock-arg-invalid",
        };

        internal const string AddFailedReason = "alarms-add-failed";

        // Literal: hlib's ALARMS_ERROR_REASONS mirrors this array.
        internal static readonly string[] ErrorReasons = { "alarms-add-failed" };

        /// <summary>One parsed step.</summary>
        internal struct Request
        {
            internal AlarmsOp Op;
            internal string Title;
            internal double Dt;
            internal bool Maneuver;
            internal bool OnActiveShip;
            /// <summary>The mod Kerbal Alarm Clock's list in place of stock's.</summary>
            internal bool Kac;
        }

        /// <summary>Parses the args; null on success or the refusal reason.</summary>
        internal static string Parse(
            string rawOp, string rawTitle, string rawDt, string rawType, string rawShip, string rawClock,
            out Request request)
        {
            request = default(Request);
            if (string.IsNullOrEmpty(rawOp)) return OpArgMissingReason;
            switch (rawOp)
            {
                case "add": request.Op = AlarmsOp.Add; break;
                case "delete": request.Op = AlarmsOp.Delete; break;
                case "list": request.Op = AlarmsOp.List; break;
                default: return OpArgInvalidReason;
            }
            switch (rawClock)
            {
                case null: case "": case ClockStock: break;
                case ClockKac: request.Kac = true; break;
                default: return ClockArgInvalidReason;
            }
            request.Title = string.IsNullOrEmpty(rawTitle) ? null : rawTitle;
            if (request.Title == null && request.Op != AlarmsOp.List) return TitleArgMissingReason;
            if (request.Op != AlarmsOp.Add) return null;

            if (!double.TryParse(rawDt, NumberStyles.Float, CultureInfo.InvariantCulture, out request.Dt)
                || double.IsNaN(request.Dt) || double.IsInfinity(request.Dt) || request.Dt <= 0.0)
                return DtArgInvalidReason;
            switch (rawType)
            {
                case null: case "": case TypeRaw: break;
                case TypeManeuver: if (request.Kac) return TypeArgInvalidReason; request.Maneuver = true; break;
                default: return TypeArgInvalidReason;
            }
            switch (rawShip)
            {
                case null: case "": request.OnActiveShip = request.Maneuver; break;
                case ShipActive: request.OnActiveShip = true; break;
                // A maneuver alarm is its ship's: stock finds the node by it.
                case ShipNone: if (request.Maneuver) return ShipArgInvalidReason; break;
                default: return ShipArgInvalidReason;
            }
            return null;
        }

        /// <summary>The <c>ship=</c> token of one alarm.</summary>
        internal static string ShipToken(bool named, bool inTheWorld)
        {
            return !named ? "none" : inTheWorld ? "here" : "missing";
        }

        /// <summary>What one alarm of the list reads as, in wire order.</summary>
        internal static List<KeyValuePair<string, string>> Entry(
            string alarmId, string type, double ut, uint vesselId, string ship, bool node, bool triggered)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("alarmId", alarmId),
                new KeyValuePair<string, string>("type", type ?? "(none)"),
                new KeyValuePair<string, string>("ut", ut.ToString("F1", ic)),
                new KeyValuePair<string, string>("pid", vesselId.ToString(ic)),
                new KeyValuePair<string, string>("ship", ship),
                new KeyValuePair<string, string>("node", node ? "true" : "false"),
                new KeyValuePair<string, string>("triggered", triggered ? "true" : "false"),
            };
        }

        /// <summary><c>key=value key=value</c>, for the log.</summary>
        internal static string Format(List<KeyValuePair<string, string>> pairs)
        {
            var parts = new string[pairs.Count];
            for (int i = 0; i < pairs.Count; i++)
                parts[i] = pairs[i].Key + "=" + pairs[i].Value;
            return string.Join(" ", parts);
        }
    }
}
