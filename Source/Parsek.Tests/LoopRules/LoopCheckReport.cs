using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Parsek.Tests.LoopRules
{
    /// <summary>What a check says of one thing it looked at, the worse one last: that is the order they are added up in.</summary>
    internal enum CheckVerdict { Ok, Accepted, NotMeasured, Fault }

    /// <summary>One answer of <see cref="LoopCheck"/>.</summary>
    internal sealed class CheckFinding
    {
        /// <summary>A1 to A10 of docs/dev/plans/plan-career-loop-check.md, section 2.</summary>
        internal string Check;
        internal CheckVerdict Verdict;
        /// <summary>The launch, from 1, counted over all ships of the flight that are under way at once.</summary>
        internal int Launch;
        /// <summary>The first recording of the ship it is about, null for the whole flight.</summary>
        internal string Ship;
        internal string ShipName;
        internal double Value = double.NaN, Limit = double.NaN;
        internal string Unit = "";
        internal double RecordedUT = double.NaN, LiveUT = double.NaN;
        internal string What = "";
        /// <summary>The rule that accepts it, or why it was not measured.</summary>
        internal string Why = "";
    }

    /// <summary>A moment of the flight and when one launch shows it. The game lanes take their stops from these.</summary>
    internal sealed class CheckEvent
    {
        internal int Launch;
        internal long Cycle;
        internal string Kind, Body, Ship, ShipName, RecordingId;
        internal uint VesselPid, StationPid;
        internal double RecordedUT, LiveUT = double.NaN, LastLiveUT = double.NaN;
        internal double MissMeters = double.NaN, CornerDeg = double.NaN, SpeedStep = double.NaN, SphereFraction = double.NaN;
    }

    /// <summary>What of one recording the loop plays.</summary>
    internal sealed class CheckPart
    {
        internal string RecordingId, VesselName, EndsAs;
        internal double RecordedFrom, RecordedTo, PlayedFrom, PlayedTo, DrawnTo = double.NaN;
        internal bool Predicted;
    }

    internal sealed class CheckLaunch
    {
        internal int Launch;
        internal int ShipOfFlight;
        internal long Cycle;
        internal double LaunchUT, EndUT;
        /// <summary>The recorded stretches this launch leaves out.</summary>
        internal List<(double From, double To)> Cuts = new List<(double, double)>();
    }

    /// <summary>One ship or kerbal of the flight and how much of it was looked at, over all launches.</summary>
    internal sealed class CheckShip
    {
        internal string Head, Name, EndsAs;
        internal uint Pid;
        internal bool IsKerbal, IsDroppedStage;
        internal double RecordedFrom, RecordedTo;
        internal List<string> Recordings = new List<string>();
        /// <summary>The seconds of its recordings a launch plays, and those between two moments at which the ship had a place in
        /// the flight view and on the map.</summary>
        internal double Seconds, MeasuredSeconds;
        /// <summary>Its recorded stretches (track sections and orbits), and those with such a moment inside.</summary>
        internal int Stretches, MeasuredStretches;

        internal double Measured => Seconds > 0.0 ? Math.Min(1.0, MeasuredSeconds / Seconds) : 0.0;
    }

    internal sealed class LoopCheckReport
    {
        internal static readonly string[] Checks = { "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "A9", "A10" };

        internal string Name = "", Refusal, ClockKind = "";
        internal readonly List<CheckFinding> Findings = new List<CheckFinding>();
        internal readonly List<CheckEvent> Events = new List<CheckEvent>();
        internal readonly List<CheckLaunch> Launches = new List<CheckLaunch>();
        internal readonly List<CheckShip> Ships = new List<CheckShip>();
        internal readonly List<CheckPart> Parts = new List<CheckPart>();
        internal int Moments;

        internal IEnumerable<CheckFinding> Of(string check) => Findings.Where(f => f.Check == check);

        /// <summary>The worst answer of a check. One that said nothing measured nothing.</summary>
        internal CheckVerdict Verdict(string check)
            => Of(check).Select(f => f.Verdict).DefaultIfEmpty(CheckVerdict.NotMeasured).Max();

        internal IEnumerable<string> Faults => Checks.Where(c => Verdict(c) == CheckVerdict.Fault);

        internal static string Short(CheckVerdict v)
            => v == CheckVerdict.Ok ? "ok" : v == CheckVerdict.Accepted ? "acc" : v == CheckVerdict.NotMeasured ? "n.m." : "FAULT";

        internal string Row(string key)
            => string.Format(CultureInfo.InvariantCulture, "{0,-4}{1,-32}", key, Name.Length > 31 ? Name.Substring(0, 31) : Name)
                + string.Concat(Checks.Select(c => string.Format("{0,-7}", Refusal != null ? "-" : Short(Verdict(c)))))
                + (Refusal != null ? "no loop: " + Refusal : string.Format(CultureInfo.InvariantCulture, "ships {0}, stages {1}, moments {2}, least measured {3:F1}%",
                    Ships.Count(s => !s.IsDroppedStage), Ships.Count(s => s.IsDroppedStage), Moments,
                    100.0 * Ships.Where(s => !s.IsDroppedStage).Select(s => s.Measured).DefaultIfEmpty(0.0).Min()));

        internal static string Header => string.Format("{0,-4}{1,-32}", "no", "mission") + string.Concat(Checks.Select(c => string.Format("{0,-7}", c)));

        /// <summary>Everything but the plain ok answers, the worst first.</summary>
        internal string Details()
        {
            var sb = new StringBuilder();
            foreach (var same in Findings.Where(f => f.Verdict != CheckVerdict.Ok)
                         .GroupBy(f => (f.Check, f.Verdict, f.Ship, What: Regular(f.What), f.Why))
                         .OrderByDescending(g => g.Key.Verdict).ThenBy(g => Array.IndexOf(Checks, g.Key.Check)))
            {
                CheckFinding worst = same.OrderByDescending(f => double.IsNaN(f.Value) ? 0.0 : f.Value).First();
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "    {0,-4}{1,-6}launch {2,-8}{3}: {4}{5}{6}{7}", worst.Check, Short(worst.Verdict),
                    string.Join(",", same.Select(f => f.Launch).Distinct().OrderBy(n => n)), Ship(worst), worst.What,
                    double.IsNaN(worst.Value) ? "" : string.Format(CultureInfo.InvariantCulture, " [{0:G6} {1}, limit {2:G4}]", worst.Value, worst.Unit, worst.Limit),
                    double.IsNaN(worst.RecordedUT) ? "" : string.Format(CultureInfo.InvariantCulture, " recorded {0:F1} live {1:F1}", worst.RecordedUT, worst.LiveUT),
                    worst.Why.Length > 0 ? " -- " + worst.Why : ""));
            }
            return sb.ToString();
        }

        private static string Ship(CheckFinding f) => f.Ship == null ? "flight" : f.ShipName + " (" + f.Ship.Substring(0, Math.Min(8, f.Ship.Length)) + ")";

        // Findings that differ only in their figures are one line of the readable table.
        private static string Regular(string what) => System.Text.RegularExpressions.Regex.Replace(what, "-?[0-9]+([.][0-9]+)?", "#");

        // ------------------------------------------------------------------ JSON lines

        internal void WriteJson(TextWriter w, int mission)
        {
            void Line(string kind, params (string Key, object Value)[] rest) => WriteLine(w, mission, kind, rest);
            Line("mission", new (string, object)[] { ("refusal", Refusal), ("clock", ClockKind), ("moments", Moments) }
                .Concat(Checks.Select(c => (c, (object)Verdict(c).ToString()))).ToArray());
            foreach (CheckLaunch l in Launches)
                Line("launch", ("launch", l.Launch), ("shipOfFlight", l.ShipOfFlight), ("cycle", l.Cycle), ("launchUT", l.LaunchUT), ("endUT", l.EndUT),
                    ("cuts", l.Cuts.Select(c => string.Format(CultureInfo.InvariantCulture, "{0:R} {1:R}", c.From, c.To))));
            foreach (CheckPart p in Parts)
                Line("part", ("recording", p.RecordingId), ("vessel", p.VesselName), ("endsAs", p.EndsAs), ("recordedFrom", p.RecordedFrom), ("recordedTo", p.RecordedTo),
                    ("playedFrom", p.PlayedFrom), ("playedTo", p.PlayedTo), ("drawnTo", p.DrawnTo), ("endPredicted", p.Predicted));
            WriteShips(w, mission);
            foreach (CheckEvent e in Events)
                Line("event", ("launch", e.Launch), ("cycle", e.Cycle), ("event", e.Kind), ("body", e.Body), ("ship", e.Ship), ("shipName", e.ShipName),
                    ("recording", e.RecordingId), ("pid", e.VesselPid), ("stationPid", e.StationPid), ("recordedUT", e.RecordedUT), ("liveUT", e.LiveUT),
                    ("lastLiveUT", e.LastLiveUT), ("missMeters", e.MissMeters), ("cornerDeg", e.CornerDeg), ("speedStep", e.SpeedStep), ("sphereFraction", e.SphereFraction));
            foreach (CheckFinding f in Findings)
                Line("finding", ("check", f.Check), ("verdict", f.Verdict.ToString()), ("launch", f.Launch), ("ship", f.Ship), ("shipName", f.ShipName),
                    ("value", f.Value), ("limit", f.Limit), ("unit", f.Unit), ("recordedUT", f.RecordedUT), ("liveUT", f.LiveUT), ("what", f.What), ("why", f.Why));
        }

        /// <summary>The ships alone: which recordings are one ship.</summary>
        internal void WriteShips(TextWriter w, int mission)
        {
            foreach (CheckShip s in Ships)
                WriteLine(w, mission, "ship", ("ship", s.Head), ("shipName", s.Name), ("pid", s.Pid), ("kerbal", s.IsKerbal), ("droppedStage", s.IsDroppedStage), ("endsAs", s.EndsAs),
                    ("recordedFrom", s.RecordedFrom), ("recordedTo", s.RecordedTo), ("seconds", s.Seconds), ("measuredSeconds", s.MeasuredSeconds),
                    ("stretches", s.Stretches), ("measuredStretches", s.MeasuredStretches), ("recordings", s.Recordings));
        }

        private void WriteLine(TextWriter w, int mission, string kind, params (string Key, object Value)[] rest)
            => w.WriteLine("{" + string.Join(",", new (string Key, object Value)[] { ("kind", kind), ("mission", mission), ("name", Name) }.Concat(rest)
                .Select(p => "\"" + p.Key + "\":" + Json(p.Value))) + "}");

        private static string Json(object v)
        {
            switch (v)
            {
                case null: return "null";
                case bool b: return b ? "true" : "false";
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture);
                case string s: return Quoted(s);
                case IEnumerable<string> many: return "[" + string.Join(",", many.Select(Quoted)) + "]";
                default: return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }

        private static string Quoted(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
                sb.Append(c == '"' || c == '\\' ? "\\" + c : c < ' ' || c > '~' ? "\\u" + ((int)c).ToString("x4") : c.ToString());
            return sb.Append('"').ToString();
        }
    }
}
