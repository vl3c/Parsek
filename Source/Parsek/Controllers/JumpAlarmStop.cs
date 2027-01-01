using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What a clock jump needs to know of one alarm of stock's Alarm Clock or of the mod
    /// Kerbal Alarm Clock.</summary>
    internal struct JumpAlarm
    {
        /// <summary>For the log: stock's number, or <c>kac-</c> and the mod's id.</summary>
        internal string Id;
        internal string Title;
        /// <summary>The time it rings; both clocks have already taken the player's margin off it.</summary>
        internal double UT;
        /// <summary>It has rung (or is ringing) and does not ring twice.</summary>
        internal bool Triggered;
        /// <summary>Set to stop warp (stock's default) or to pause the game: the two for which
        /// <c>AlarmClockScenario.Update</c> calls <c>HandleWarpActions</c>, and the mod slows the
        /// warp.</summary>
        internal bool StopsWarp;
    }

    /// <summary>Where a clock jump ends (<see cref="JumpAlarmStop.Resolve"/>).</summary>
    internal struct JumpEnd
    {
        internal double RequestedUT;
        /// <summary>The time the clock is set to. The requested time, or just before the alarm.</summary>
        internal double UT;
        /// <summary>The jump ends early, just before <see cref="AlarmTitle"/> rings.</summary>
        internal bool StopsAtAlarm;
        /// <summary>The alarm on the way rings within the next moment: no jump is made.</summary>
        internal bool AlarmDueNow;
        internal double AlarmUT;
        internal string AlarmId;
        internal string AlarmTitle;

        /// <summary>The jump goes all the way, so what was to happen on arrival happens.</summary>
        internal bool Arrives => !StopsAtAlarm && !AlarmDueNow;
    }

    /// <summary>
    /// A clock jump ends just before the first alarm that would stop a time warp (owner ruling
    /// 2026-12-29, flight recorder design 14.6.1). Every player-facing jump asks here for its end
    /// before it moves the clock, and does what belongs to the arrival (the spawn, the watch) only
    /// when <see cref="JumpEnd.Arrives"/>. The automation-only <c>TimeJump</c> verb does not ask.
    /// </summary>
    internal static class JumpAlarmStop
    {
        private const string Tag = "JumpAlarm";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// How long before the alarm a stopped jump lands. Its clock rings the alarm by itself on
        /// the first update past its time; the second lets a placement jump put the ships down first,
        /// because an alarm set to pause the game stops the physics it needs.
        /// </summary>
        internal const double LeadSeconds = 1.0;

        internal const float MessageSeconds = 5f;

        /// <summary>
        /// Pure: the end of a jump from <paramref name="nowUT"/> to <paramref name="targetUT"/>.
        /// An alarm at the target or after it does not stop the jump, nor does one that has rung
        /// or whose time has come (stock is ringing it).
        /// </summary>
        internal static JumpEnd Resolve(double nowUT, double targetUT, IList<JumpAlarm> alarms)
        {
            var end = new JumpEnd { RequestedUT = targetUT, UT = targetUT, AlarmUT = double.NaN };
            int first = -1;
            for (int i = 0; alarms != null && i < alarms.Count; i++)
            {
                JumpAlarm a = alarms[i];
                if (a.Triggered || !a.StopsWarp || !(a.UT > nowUT) || !(a.UT < targetUT))
                    continue;
                if (first < 0 || a.UT < alarms[first].UT)
                    first = i;
            }
            if (first < 0)
                return end;

            JumpAlarm alarm = alarms[first];
            end.AlarmUT = alarm.UT;
            end.AlarmId = alarm.Id;
            end.AlarmTitle = alarm.Title;
            double stopUT = alarm.UT - LeadSeconds;
            if (stopUT > nowUT)
            {
                end.StopsAtAlarm = true;
                end.UT = stopUT;
            }
            else
            {
                end.AlarmDueNow = true;
                end.UT = nowUT;
            }
            return end;
        }

        /// <summary><see cref="Resolve"/> over the player's alarms, for a jump that is about to be
        /// made; logs what it found. <paramref name="entry"/> names the caller.</summary>
        internal static JumpEnd ForJump(string entry, double nowUT, double targetUT)
        {
            List<JumpAlarm> alarms = AlarmsNow();
            JumpEnd end = Resolve(nowUT, targetUT, alarms);
            string line = FormatLine(entry, nowUT, end, alarms.Count);
            if (end.Arrives)
                ParsekLog.Verbose(Tag, line);
            else
                ParsekLog.Info(Tag, line);
            return end;
        }

        /// <summary>
        /// <see cref="Resolve"/> over the player's alarms for a question or a greyed state, silent.
        /// An alarm due now has rung by the time the player answers, so the one after it counts.
        /// </summary>
        internal static JumpEnd Preview(double nowUT, double targetUT)
        {
            return ResolvePastDue(nowUT, targetUT, AlarmsNow());
        }

        /// <summary><see cref="Resolve"/> over the player's alarms for a warp that is under way, silent: an
        /// alarm due now stops it (<see cref="JumpEnd.AlarmDueNow"/>).</summary>
        internal static JumpEnd OnTheWay(double nowUT, double targetUT)
        {
            return Resolve(nowUT, targetUT, AlarmsNow());
        }

        /// <summary>Pure: <see cref="Resolve"/> as if every alarm due now had rung already.</summary>
        internal static JumpEnd ResolvePastDue(double nowUT, double targetUT, IList<JumpAlarm> alarms)
        {
            JumpEnd end = Resolve(nowUT, targetUT, alarms);
            while (end.AlarmDueNow)
                end = Resolve(end.AlarmUT, targetUT, alarms);
            return end;
        }

        internal static string FormatLine(string entry, double nowUT, JumpEnd end, int alarmCount)
        {
            string head = string.Format(IC, "Jump end ({0}): now={1:F1} requested={2:F1} alarms={3} ",
                entry ?? "?", nowUT, end.RequestedUT, alarmCount);
            if (end.Arrives)
                return head + "stop=none";
            return head + string.Format(IC, "stop={0} end={1:F1} alarmUT={2:F1} alarmId={3} title='{4}'",
                end.StopsAtAlarm ? "alarm" : "alarm-due-now", end.UT, end.AlarmUT, end.AlarmId,
                end.AlarmTitle ?? "");
        }

        /// <summary>The one message of a stopped jump, in place of the arrival's own.</summary>
        internal static string StoppedMessage(string alarmTitle, string jumpedSpan)
        {
            return string.IsNullOrEmpty(alarmTitle)
                ? "Stopped at an alarm (" + jumpedSpan + ")"
                : "Stopped at the alarm \"" + alarmTitle + "\" (" + jumpedSpan + ")";
        }

        /// <summary>Tells the player that the jump just made ended at an alarm.</summary>
        internal static void AnnounceStop(JumpEnd end, double fromUT)
        {
            ParsekLog.ScreenMessage(
                StoppedMessage(end.AlarmTitle, ParsekTimeFormat.FormatSpanShort(end.UT - fromUT)),
                MessageSeconds);
        }

        /// <summary>The sentence of a jump's question that says how far the clock moves.</summary>
        internal static string AdvanceSentence(JumpEnd end, double nowUT)
        {
            return AdvanceSentence(end, ParsekTimeFormat.FormatSpanWords(end.UT - nowUT));
        }

        internal static string AdvanceSentence(JumpEnd end, string spanWords)
        {
            if (!end.StopsAtAlarm)
                return "Time will advance by " + spanWords + ".";
            return "Time will advance by " + spanWords + (string.IsNullOrEmpty(end.AlarmTitle)
                ? ", to an alarm on the way."
                : ", to the alarm \"" + end.AlarmTitle + "\" on the way.");
        }

        private static List<JumpAlarm> AlarmsNow()
        {
            var alarms = new List<JumpAlarm>();
            AddFrom(ReadStockAlarms, "Stock's", "read-failed", alarms);
            AddFrom(ReadKerbalAlarmClock, KerbalAlarmClockAlarms.ModName + "'s", "kac-read-failed", alarms);
            return alarms;
        }

        /// <summary>One clock's alarms. A list that cannot be read stops no jump and costs the
        /// other clock's nothing.</summary>
        internal static void AddFrom(
            Action<List<JumpAlarm>> read, string whose, string warnKey, List<JumpAlarm> into)
        {
            int before = into.Count;
            try
            {
                read(into);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, warnKey,
                    whose + " alarm list could not be read, its alarms do not stop this jump: "
                    + ex.GetType().Name + ": " + ex.Message, 60.0);
                into.RemoveRange(before, into.Count - before);
            }
        }

        private static void ReadKerbalAlarmClock(List<JumpAlarm> into)
        {
            KerbalAlarmClockAlarms.ReadForJump((id, title, ut, triggered, stopsWarp) => into.Add(new JumpAlarm
            {
                Id = "kac-" + id,
                Title = title,
                UT = ut,
                Triggered = triggered,
                StopsWarp = stopsWarp,
            }));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadStockAlarms(List<JumpAlarm> into)
        {
            AlarmClockScenario scenario = AlarmClockScenario.Instance;
            if (scenario == null || scenario.alarms == null)
                return;
            for (int i = 0; i < scenario.alarms.Count; i++)
            {
                AlarmTypeBase a = scenario.alarms.At(i);
                if (a == null)
                    continue;
                into.Add(new JumpAlarm
                {
                    Id = a.Id.ToString(IC),
                    Title = a.title,
                    UT = a.ut,
                    Triggered = a.Triggered,
                    StopsWarp = a.HaltWarp || a.PauseGame,
                });
            }
        }
    }
}
