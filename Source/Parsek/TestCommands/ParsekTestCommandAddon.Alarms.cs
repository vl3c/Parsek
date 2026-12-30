using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the automation-only <c>Alarms</c> verb; the contract is on
    /// <see cref="TestCommandAlarms"/>. The alarms go through stock's own
    /// <c>AlarmClockScenario.AddAlarm</c> / <c>DeleteAlarm</c>, those of Kerbal Alarm Clock into
    /// the mod's own list (<see cref="KerbalAlarmClockTestList"/>).
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private void AlarmsImpl(ParsedCommand cmd)
        {
            string rawOp = ArgOrNull(cmd, TestCommandAlarms.OpKey);
            string reason = TestCommandAlarms.Parse(rawOp, ArgOrNull(cmd, TestCommandAlarms.TitleKey),
                ArgOrNull(cmd, TestCommandAlarms.DtKey), ArgOrNull(cmd, TestCommandAlarms.TypeKey),
                ArgOrNull(cmd, TestCommandAlarms.ShipKey),
                ArgOrNull(cmd, TestCommandAlarms.ClockKey), out TestCommandAlarms.Request request);
            if (reason != null)
            {
                RejectAlarms(reason, "op=" + (rawOp ?? string.Empty));
                return;
            }
            if (request.Kac)
            {
                KacAlarmsImpl(rawOp, request);
                return;
            }
            if (AlarmClockScenario.Instance == null || AlarmClockScenario.Instance.alarms == null)
            {
                RejectAlarms(TestCommandAlarms.NoAlarmClockReason, "scene=" + HighLogic.LoadedScene);
                return;
            }

            AlarmTypeBase named = request.Title != null ? FindAlarmByTitle(request.Title) : null;
            if (request.Op == AlarmsOp.Add)
            {
                if (named != null)
                {
                    RejectAlarms(TestCommandAlarms.TitleTakenReason, "title=" + request.Title);
                    return;
                }
                named = AddSeamAlarm(request);
                if (named == null)
                    return;
            }
            else if (request.Title != null && named == null)
            {
                RejectAlarms(TestCommandAlarms.TitleNotFoundReason, "title=" + request.Title);
                return;
            }

            // A deleted alarm answers with what it was.
            List<KeyValuePair<string, string>> entry = named != null ? DescribeAlarm(named) : null;
            if (request.Op == AlarmsOp.Delete)
                AlarmClockScenario.DeleteAlarm(named);

            foreach (AlarmTypeBase alarm in AlarmClockScenario.Instance.alarms.Values)
                if (alarm != null)
                    ParsekLog.Info(Tag, $"alarms entry title='{alarm.title}' {TestCommandAlarms.Format(DescribeAlarm(alarm))}");
            var payload = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", rawOp),
                new KeyValuePair<string, string>("count",
                    AlarmClockScenario.Instance.alarms.Count.ToString(CultureInfo.InvariantCulture)),
            };
            if (entry != null)
                payload.AddRange(entry);
            ParsekLog.Info(Tag, $"alarms complete: {TestCommandAlarms.Format(payload)} title='{request.Title ?? string.Empty}'");
            SetExecResult("OK", payload, null);
        }

        private void KacAlarmsImpl(string rawOp, TestCommandAlarms.Request request)
        {
            IList alarms = KerbalAlarmClockTestList.Alarms;
            if (alarms == null)
            {
                RejectAlarms(TestCommandAlarms.NoAlarmClockReason, "clock=kac scene=" + HighLogic.LoadedScene);
                return;
            }
            object named = request.Title != null ? KerbalAlarmClockTestList.Find(request.Title) : null;
            if (request.Op == AlarmsOp.Add)
            {
                Vessel ship = request.OnActiveShip && HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
                if (named != null || (request.OnActiveShip && ship == null))
                {
                    RejectAlarms(named != null ? TestCommandAlarms.TitleTakenReason : TestCommandAlarms.NoActiveShipReason,
                        "clock=kac title=" + request.Title + " scene=" + HighLogic.LoadedScene);
                    return;
                }
                named = KerbalAlarmClockTestList.Add(request.Title,
                    Math.Ceiling(Planetarium.GetUniversalTime() + request.Dt), ship != null ? ship.id : (Guid?)null,
                    KerbalAlarmClockTestList.DoNothing);
            }
            else if (request.Title != null && named == null)
            {
                RejectAlarms(TestCommandAlarms.TitleNotFoundReason, "clock=kac title=" + request.Title);
                return;
            }

            List<KeyValuePair<string, string>> entry = named != null ? KerbalAlarmClockTestList.Describe(named) : null;
            if (request.Op == AlarmsOp.Delete)
                alarms.Remove(named);

            foreach (object alarm in alarms)
                if (alarm != null)
                    ParsekLog.Info(Tag, $"alarms entry title='{KerbalAlarmClockTestList.NameOf(alarm)}' " +
                        $"{TestCommandAlarms.Format(KerbalAlarmClockTestList.Describe(alarm))} clock=kac");
            var payload = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("op", rawOp),
                new KeyValuePair<string, string>("count", alarms.Count.ToString(CultureInfo.InvariantCulture)),
            };
            if (entry != null)
                payload.AddRange(entry);
            ParsekLog.Info(Tag, $"alarms complete: {TestCommandAlarms.Format(payload)} title='{request.Title ?? string.Empty}' clock=kac");
            SetExecResult("OK", payload, null);
        }

        /// <summary>The new alarm, or null with the step's answer already set.</summary>
        private AlarmTypeBase AddSeamAlarm(TestCommandAlarms.Request request)
        {
            Vessel ship = null;
            if (request.OnActiveShip)
            {
                ship = HighLogic.LoadedSceneIsFlight ? FlightGlobals.ActiveVessel : null;
                if (ship == null)
                {
                    RejectAlarms(TestCommandAlarms.NoActiveShipReason, "scene=" + HighLogic.LoadedScene);
                    return null;
                }
                if (request.Maneuver && ship.patchedConicSolver == null)
                {
                    RejectAlarms(TestCommandAlarms.NoNodeSolverReason, "pid=" + ship.persistentId);
                    return null;
                }
            }

            // A whole second: stock finds a loaded maneuver alarm's node by exact equality of
            // node.UT and ut + eventOffset, which a fraction can miss by a rounding step.
            double ut = Math.Ceiling(Planetarium.GetUniversalTime() + request.Dt);
            string failure = null;
            AlarmTypeBase alarm = null;
            try
            {
                if (request.Maneuver)
                {
                    ManeuverNode node = ship.patchedConicSolver.AddManeuverNode(
                        ut + TestCommandAlarms.ManeuverMarginSeconds);
                    node.DeltaV = Vector3d.zero;
                    ship.patchedConicSolver.UpdateFlightPlan();
                    alarm = new AlarmTypeManeuver
                    {
                        useBurnTimeMargin = false,
                        marginEntry = TestCommandAlarms.ManeuverMarginSeconds,
                        vesselId = ship.persistentId,
                        // Last: its setter computes the alarm's time and offset from the margin.
                        Maneuver = node,
                    };
                }
                else
                    alarm = new AlarmTypeRaw { ut = ut, vesselId = ship != null ? ship.persistentId : 0u };
                alarm.title = request.Title;
                alarm.description = "Automation-only alarm";
                if (ship != null)
                    alarm.vesselName = ship.vesselName;
                alarm.actions = new AlarmActions(AlarmActions.WarpEnum.DoNothing,
                    AlarmActions.MessageEnum.No, false, false);
                if (!AlarmClockScenario.AddAlarm(alarm))
                    failure = "AddAlarm returned false";
            }
            catch (Exception ex)
            {
                failure = ex.GetType().Name + ": " + ex.Message;
            }
            if (failure == null)
                return alarm;
            ParsekLog.Warn(Tag, $"alarms error reason={TestCommandAlarms.AddFailedReason} title='{request.Title}' {failure}");
            SetExecResult("ERROR", null, TestCommandAlarms.AddFailedReason);
            return null;
        }

        private static AlarmTypeBase FindAlarmByTitle(string title)
        {
            foreach (AlarmTypeBase alarm in AlarmClockScenario.Instance.alarms.Values)
                if (alarm != null && string.Equals(alarm.title, title, StringComparison.Ordinal))
                    return alarm;
            return null;
        }

        private static List<KeyValuePair<string, string>> DescribeAlarm(AlarmTypeBase alarm)
        {
            bool inTheWorld = alarm.vesselId != 0u
                && AlarmShipLinks.ReadWorld(GhostMapPresence.IsGhostOrDroneVessel).GuidByPid.ContainsKey(alarm.vesselId);
            return TestCommandAlarms.Entry(alarm.Id.ToString(CultureInfo.InvariantCulture), alarm.GetType().Name, alarm.ut,
                alarm.vesselId, TestCommandAlarms.ShipToken(alarm.vesselId != 0u, inTheWorld),
                alarm is AlarmTypeManeuver maneuver && maneuver.Maneuver != null, alarm.Triggered);
        }

        private void RejectAlarms(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"alarms rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
