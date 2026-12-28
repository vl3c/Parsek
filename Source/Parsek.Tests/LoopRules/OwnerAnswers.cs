using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Reaim;

namespace Parsek.Tests.LoopRules
{
    /// <summary>The answers of 2026-12-24 in <c>docs/dev/route-and-loop-rules.md</c> that a launch list can be held to.</summary>
    internal enum OwnerAnswer
    {
        /// <summary>"The flight time stays within 20% of the flown one": round the Sun, from planet to planet, but for the whole turns left out. Per cent.</summary>
        FlightTime,
        /// <summary>"No wait at the edge of a planet's space on either side": here the side it leaves. Seconds.</summary>
        LeavingEdge,
        /// <summary>"One ship at a time" of a route, but on a trip from one planet to another. Ships.</summary>
        OneShip,
        /// <summary>"At most 20 ships of one flight are under way." Ships.</summary>
        TwentyShips,
        /// <summary>One ship "for each window" of a trip from one planet to another, however long it takes. Windows from one launch to the next.</summary>
        EveryWindow,
    }

    /// <summary>
    /// Holds the launches of a flight to the owner's answers of 2026-12-24, beside the rules of <see cref="Situations.Judge"/>.
    /// The answers are newer than the builds: <see cref="OwnerAnswersToday"/> has the flights that still break one.
    /// </summary>
    internal static class OwnerAnswers
    {
        internal const double FlightTimeShare = 0.20;
        internal const int MostShips = 20;

        /// <param name="everyLaunch">The launches of the whole flight, when the audit holds one ship of several.</param>
        /// <param name="takingTurns">How many ships the whole flight has.</param>
        internal static SortedDictionary<OwnerAnswer, double> Judge(LoopFlight f, AuditResult audit, List<AuditLaunch> everyLaunch = null, int takingTurns = 1)
        {
            bool counted = everyLaunch != null;
            everyLaunch = everyLaunch ?? audit.Launches;
            var broken = new SortedDictionary<OwnerAnswer, double>();
            void Break(OwnerAnswer answer, double size)
            {
                if (!broken.TryGetValue(answer, out double had) || size > had)
                    broken[answer] = size;
            }
            LoopWorld world = f.World;
            bool IsPlanet(string body) => body != null && world.ParentOf(body) == world.Root;

            List<LoopEvent> edges = audit.Events.Where(e => e.Kind == LoopEventKind.Edge).ToList();
            var trips = new List<(string From, string To)>();
            for (int i = 1; i < edges.Count; i++)
            {
                LoopEvent leaves = edges[i - 1], enters = edges[i];
                if (leaves.Entering || !enters.Entering || !IsPlanet(leaves.Body) || !IsPlanet(enters.Body))
                    continue;
                trips.Add((leaves.Body, enters.Body));
                foreach (AuditLaunch l in audit.Launches)
                {
                    double Live(LoopEvent e) => audit.Rows.First(r => r.Launch == l.Cycle && ReferenceEquals(r.Event, e)).LiveUT;
                    // Whole turns round the Sun are left out and no part of the time (section 15, a long wait). The other cuts
                    // of a launch may be how it flies a shorter way, so they do not count.
                    double flown = enters.UT - leaves.UT - (f.Unit.ReaimPlan?.KeptLeg?.Cuts ?? new KeptFirstLeg.LeftOutTurns[0])
                        .Sum(c => Math.Max(0.0, Math.Min(enters.UT, c.EndUT) - Math.Max(leaves.UT, c.StartUT)));
                    double longer = Live(enters) - Live(leaves) - flown, off = Math.Abs(longer) / flown;
                    if (off > FlightTimeShare && !IsTheWindowsPath(f, audit, l.Cycle, leaves.Body, enters.Body, longer))
                        Break(OwnerAnswer.FlightTime, 100.0 * off);
                }
            }
            foreach (AuditWait w in audit.Launches.SelectMany(l => l.Waits))
                if (w.Leaving && (w.Where == WaitWhere.Edge || w.Where == WaitWhere.FlyingOn) && w.Seconds > Situations.StopSeconds)
                    Break(OwnerAnswer.LeavingEdge, w.Seconds);

            // Of one trip alone the windows are its two planets'; two trips, or a pass on the way, have clocks of their own.
            double window = trips.Count == 1
                ? TransferWindowMath.SynodicPeriodSeconds(world.Bodies.OrbitPeriod(trips[0].From), world.Bodies.OrbitPeriod(trips[0].To)) : double.NaN;
            // Ships that wait near home, docked where a station of the moon and one of the planet are in place together, may leave the
            // first one together: their windows are those they go on at, one each in turn.
            double apart = f.Unit.MoonLaunch?.Climb?.Moon != null ? f.Unit.CadenceSeconds / takingTurns : double.NaN;
            for (int i = 1; i < everyLaunch.Count; i++)
            {
                AuditLaunch a = everyLaunch[i - 1];
                double spacing = everyLaunch[i].LaunchUT - a.LaunchUT, takes = a.EndUT - a.LaunchUT;
                // Several ships leave at uneven gaps where every second or third window is flown, so they are counted one by one.
                double ships = counted ? everyLaunch.Take(i).Count(b => b.EndUT - 1.0 > a.LaunchUT) : Math.Ceiling((takes - 1.0) / spacing);
                if (f.Route != null && trips.Count == 0 && ships > 1.0)
                    Break(OwnerAnswer.OneShip, ships);
                if (ships > MostShips)
                    Break(OwnerAnswer.TwentyShips, ships);
                // A launch may stand up to a few days from its window, so the count is the nearest whole one. Beyond 20 ships fewer windows are flown.
                double windows = Math.Round((double.IsNaN(apart) ? spacing : apart) / window);
                if (windows > 1.0 && Math.Ceiling(takes / window) <= MostShips)
                    Break(OwnerAnswer.EveryWindow, windows);
            }
            return broken;
        }

        /// <summary>Whether the launch flies the path its window chose, and that path is one the answer allows (G7): within 20%,
        /// or the nearest to it that is not too dear. On top of the path a ship that lands comes up to one day of the
        /// target later, so that the place it lands on has turned to where it was, and one that goes on to a moon of the target up
        /// to one lap of that moon. One timed to a real station there comes up to the time later that brings the station, or the
        /// station and the landing place together, round again.</summary>
        private static bool IsTheWindowsPath(LoopFlight f, AuditResult audit, long launch, string from, string to, double longer)
        {
            ReaimMissionPlan? plan = f.Unit.ReaimPlan;
            WindowPaths paths = f.Unit.ReaimSchedule?.Paths;
            if (paths == null || !plan.HasValue || plan.Value.LaunchBody != from || plan.Value.TargetBody != to)
                return false;
            WindowPath path = paths.At(launch);
            double turn = longer - path.FlightTimeChangeSeconds, most = Math.Abs(f.World[to].rotationPeriod);
            foreach (LoopEvent e in audit.Events.Where(e => e.Kind == LoopEventKind.Edge && e.Entering && f.World.ParentOf(e.Body) == to))
                most = Math.Max(most, f.World.Bodies.OrbitPeriod(e.Body));
            if (plan.Value.ArrivalStationPid != 0)
                most = Math.Max(most, f.Unit.ArrivalAlignPeriodSeconds);
            if (turn < -1.0 || turn > most + 1.0)
                return false;
            return path.Kind == WindowPathKind.NearestAffordable ? path.Cost <= path.Allowed
                : path.Kind == WindowPathKind.NearTheRecordedTime
                    && Math.Abs(path.FlightTimeChangeSeconds) <= FlightTimeShare * f.Unit.ReaimSchedule.Value.TofSeconds + 1.0;
        }

        /// <summary>One line of <see cref="OwnerAnswersToday"/>, without the flight.</summary>
        internal static string Line(SortedDictionary<OwnerAnswer, double> broken)
            => string.Join(" ", broken.Select(b => string.Format(CultureInfo.InvariantCulture, "{0}={1:0}", b.Key, b.Value)));
    }

    /// <summary>
    /// The flights of the matrix classes that break an answer today, one line each in <c>OwnerAnswersToday.txt</c>. A flight
    /// that breaks another answer fails, and so does one that has stopped breaking one, or breaks it by a quarter more. A build that
    /// closes gaps rewrites the file: run the three classes with <c>PARSEK_OWNER_ANSWERS_WRITE=1</c>.
    /// </summary>
    internal static class OwnerAnswersToday
    {
        private const string WriteEnv = "PARSEK_OWNER_ANSWERS_WRITE";
        private const double Slack = 1.25;
        private static readonly string Header = string.Join("\n",
            "# Flights that break an answer of 2026-12-24 today (OwnerAnswers.cs), and by how much. Who builds what is missing:",
            "# FlightTime   plan-one-launch-planner.md step 6, flights past other planets: per cent off the flown time on a leg between two",
            "#              planets. A flight to one planet picks its path at every window (route-and-loop-rules.md G7) and is",
            "#              here only when its next launch leaves no room for one (step 7)",
            "# LeavingEdge  plan-one-launch-planner.md step 5.1: seconds a ship waits at the edge of the planet it leaves",
            "# EveryWindow  plan-one-launch-planner.md step 7: windows from one launch to the next, when the trip is longer than one") + "\n";

        internal static string FilePath => Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..", "Source", "Parsek.Tests", "LoopRules", "OwnerAnswersToday.txt");

        internal static SortedDictionary<string, string> Read()
        {
            var today = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in File.ReadAllLines(FilePath).Where(l => l.Length > 0 && l[0] != '#'))
                today.Add(line.Substring(0, line.IndexOf(": ", StringComparison.Ordinal)), line.Substring(line.IndexOf(": ", StringComparison.Ordinal) + 2));
            return today;
        }

        /// <summary>What the file and the game disagree about, or null. <paramref name="rowGoesOn"/>: these are not the row's last launches,
        /// so a gap the file names may be missing here, and the file is written by the test that has the last ones.</summary>
        internal static string Against(string flight, SortedDictionary<OwnerAnswer, double> broken, bool rowGoesOn = false)
        {
            SortedDictionary<string, string> today = Read();
            if (Environment.GetEnvironmentVariable(WriteEnv) == "1")
            {
                if (rowGoesOn)
                    return null;
                if (broken.Count == 0)
                    today.Remove(flight);
                else
                    today[flight] = OwnerAnswers.Line(broken);
                File.WriteAllText(FilePath, Header + string.Join("", today.Select(t => t.Key + ": " + t.Value + "\n")));
                return null;
            }
            today.TryGetValue(flight, out string line);
            SortedDictionary<OwnerAnswer, double> known = Parse(line);
            if (rowGoesOn)
                foreach (OwnerAnswer notHere in known.Keys.Except(broken.Keys).ToList())
                    known.Remove(notHere);
            return Against(known, broken);
        }

        internal static SortedDictionary<OwnerAnswer, double> Parse(string line)
        {
            var parsed = new SortedDictionary<OwnerAnswer, double>();
            foreach (string[] part in (line ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')))
                parsed.Add((OwnerAnswer)Enum.Parse(typeof(OwnerAnswer), part[0]), double.Parse(part[1], CultureInfo.InvariantCulture));
            return parsed;
        }

        internal static string Against(SortedDictionary<OwnerAnswer, double> known, SortedDictionary<OwnerAnswer, double> broken)
        {
            if (!known.Keys.SequenceEqual(broken.Keys))
                return "OwnerAnswersToday.txt has [" + OwnerAnswers.Line(known) + "], the game breaks [" + OwnerAnswers.Line(broken) + "]";
            return broken.Any(b => b.Value > Slack * known[b.Key])
                ? "a known gap has grown: [" + OwnerAnswers.Line(broken) + "], the file has [" + OwnerAnswers.Line(known) + "]" : null;
        }
    }
}
