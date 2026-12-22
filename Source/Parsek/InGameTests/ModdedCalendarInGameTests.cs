using System;
using System.Collections;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live check that Parsek counts time as a calendar mod does (todo PLANET-MOD-SUPPORT-PRIORITY,
    /// calendar mods). Consumer: lane <c>OPM-1-outer-planets-replays</c> on the
    /// <c>modded-planets</c> install, which carries Kronometer. Both cells skip on stock's calendar.
    /// </summary>
    public class ModdedCalendarInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string KronometerAddonType = "Kronometer.Kronometer";
        private const string KronometerConfigNode = "Kronometer";

        // Frames a freshly added addon gets for Unity to call its Start.
        private const int StartFrames = 5;

        [InGameTest(Category = "ModdedCalendar",
            Description = "With a calendar mod installed Parsek reads the mod's lengths, and its date, duration and Warp to time parts equal what the game prints (lane OPM-1)")]
        public void InstalledCalendar_AgreesWithTheGamesDates()
        {
            IDateTimeFormatter formatter = KSPUtil.dateTimeFormatter;
            if (formatter == null || formatter is KSPUtil.DefaultDateTimeFormatter)
                InGameAssert.Skip("needs a calendar mod (the game's own formatter is stock's)");
            CheckAgainstTheGame("installed", durations: true);
        }

        [InGameTest(Category = "ModdedCalendar",
            Description = "Kronometer started by its own addon on a config with other day and year lengths: Parsek follows them at once, and follows the installed ones again after (lane OPM-1)")]
        public IEnumerator KronometerWithOtherLengths_IsFollowed()
        {
            Type addon = FindType(KronometerAddonType);
            if (addon == null)
            {
                InGameAssert.Skip("needs Kronometer");
                yield break;
            }
            UrlDir.UrlConfig[] configs = GameDatabase.Instance.GetConfigs(KronometerConfigNode);
            InGameAssert.IsTrue(configs != null && configs.Length > 0, "no Kronometer config node");

            // The addon reads the first config node when it starts. Its shipped config names no day
            // or year length, so the lengths under test go in and the whole node comes back after.
            UrlDir.UrlConfig config = configs[0];
            ConfigNode shipped = config.config;
            IDateTimeFormatter installed = KSPUtil.dateTimeFormatter;
            GameCalendar before = ParsekTimeFormat.Calendar;
            try
            {
                // Ten-hour days, 300 of them a year.
                config.config = WithLengths(shipped, 36000.0, 10800000.0);
                yield return StartAddon(addon);
                AssertLengths(installed, 36000, 10800000);
                CheckAgainstTheGame("ten-hour days", durations: true);

                // A planet pack counts by its home body's rotation and orbit: fractions of a
                // second, and a year that is not a whole number of days. Durations are left out:
                // the game keeps the fractions the interface does not hand out.
                config.config = WithLengths(shipped, 36000.4, 10818123.7);
                yield return StartAddon(addon);
                AssertLengths(installed, 36000, 10818123);
                CheckAgainstTheGame("fractional", durations: false);
            }
            finally
            {
                config.config = shipped;
                KSPUtil.dateTimeFormatter = installed;
            }
            InGameAssert.IsTrue(ParsekTimeFormat.Calendar.Equals(before),
                "the calendar did not go back to the installed one");
        }

        private static IEnumerator StartAddon(Type addon)
        {
            var host = new GameObject("ParsekTestKronometer");
            host.AddComponent(addon);
            for (int i = 0; i < StartFrames; i++)
                yield return null;
            UnityEngine.Object.Destroy(host);
        }

        private static void AssertLengths(IDateTimeFormatter installed, int day, int year)
        {
            InGameAssert.IsTrue(!ReferenceEquals(KSPUtil.dateTimeFormatter, installed),
                "Kronometer installed no new formatter");
            GameCalendar cal = ParsekTimeFormat.Calendar;
            InGameAssert.IsTrue(cal.FromMod && cal.Day == day && cal.Year == year, string.Format(IC,
                "Parsek counts day={0} year={1} fromMod={2}, the config says {3} / {4}",
                cal.Day, cal.Year, cal.FromMod, day, year));
        }

        private static ConfigNode WithLengths(ConfigNode shipped, double day, double year)
        {
            ConfigNode copy = shipped.CreateCopy();
            ConfigNode custom = copy.GetNode("CustomTime") ?? copy.AddNode("CustomTime");
            SetLength(custom, "Day", day);
            SetLength(custom, "Year", year);
            return copy;
        }

        private static void SetLength(ConfigNode custom, string unit, double seconds)
        {
            ConfigNode node = custom.GetNode(unit) ?? custom.AddNode(unit);
            node.SetValue("value", seconds.ToString("R", IC), true);
        }

        /// <summary>
        /// Parsek's readings of the current calendar against the game's own printed text: the date
        /// Warp to time aims at, and (whole lengths only) a jump length.
        /// </summary>
        private static void CheckAgainstTheGame(string label, bool durations)
        {
            GameCalendar cal = ParsekTimeFormat.Calendar;
            InGameAssert.IsTrue(cal.FromMod, label + ": Parsek reads a stock calendar");
            // Year, day, hour, minute as a player types them; the last is the year's last day.
            var dates = new[]
            {
                new[] { 1, 1, 0, 7 }, new[] { 2, 41, 3, 5 }, new[] { 4, cal.Year / cal.Day, 5, 59 },
            };
            foreach (int[] d in dates)
            {
                double ut = WarpToTimeMath.ComputeTargetUT(d[0], d[1], d[2], d[3]);
                string game = KSPUtil.dateTimeFormatter.PrintDateCompact(ut, true, false);
                bool read = WarpToTimeMath.TryReadPrintedDate(game,
                    out int year, out int day, out int hour, out int minute);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ModdedCalendar date: calendar='{0}' typed=Y{1} D{2} {3}:{4:00} ut={5:R} game='{6}'",
                    label, d[0], d[1], d[2], d[3], ut, game));
                InGameAssert.IsTrue(read && year == d[0] && day == d[1] && hour == d[2] && minute == d[3],
                    string.Format(IC, "{0}: typed Y{1} D{2} {3}:{4:00}, the game prints '{5}' for UT {6:R}",
                        label, d[0], d[1], d[2], d[3], game, ut));
            }
            if (durations)
            {
                double span = 2.0 * cal.Year + 3.0 * cal.Day + 4.0 * cal.Hour + 5.0 * cal.Minute;
                string parsek = ParsekTimeFormat.FormatSpanShort(span);
                string game = KSPUtil.dateTimeFormatter.PrintDateDeltaCompact(span, true, false, true)
                    .Replace(",", "");
                InGameAssert.AreEqual(game, parsek, label + ": a duration differs from the game's");
            }
            ParsekLog.Info("TestRunner", string.Format(IC,
                "ModdedCalendar PASS: calendar='{0}' formatter={1} minute={2} hour={3} day={4} year={5}",
                label, KSPUtil.dateTimeFormatter.GetType().FullName, cal.Minute, cal.Hour, cal.Day, cal.Year));
        }

        private static Type FindType(string fullName)
        {
            foreach (AssemblyLoader.LoadedAssembly loaded in AssemblyLoader.loadedAssemblies)
            {
                Type type = loaded.assembly != null ? loaded.assembly.GetType(fullName, false) : null;
                if (type != null)
                    return type;
            }
            return null;
        }
    }
}
