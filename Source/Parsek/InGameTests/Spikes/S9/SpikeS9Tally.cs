using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.InGameTests.Spikes
{
    // R0 spike branch only. The counting of S9 (pure): lines seen against lines expected.

    /// <summary>One line the observer wrote, kept in memory for the count.</summary>
    internal struct SpikeS9Line
    {
        internal string Kind;
        internal string Tool;
        internal string Entry;
        internal string Scope;
        internal string Detail;
        internal string Ut;
        internal double Realtime;

        /// <summary>What a want names: the tool of an entry point, the key of a poll, else the event.</summary>
        internal string Name => Kind == SpikeS9Format.KindObserved || Kind == SpikeS9Format.KindPoll ? Tool : Entry;
    }

    /// <summary>One press: how it was made and the lines it left (its own window only).</summary>
    internal sealed class SpikeS9Press
    {
        internal const string Click = "click";
        internal const string Value = "value";
        internal const string Method = "method";
        internal const string Failed = "failed";

        internal string Route = Failed;
        /// <summary>Null when the game's own raycast at the control's centre finds the control, else what it finds.</summary>
        internal string Blocked;
        internal string Note;
        /// <summary>Seconds until the poll reported it; NaN when it never did or no poll is expected.</summary>
        internal double PollDelay = double.NaN;
        internal readonly List<SpikeS9Line> Lines = new List<SpikeS9Line>();
    }

    internal struct SpikeS9Result
    {
        internal SpikeVerdict Verdict;
        /// <summary>The report's class: entry point, polling only, not observed, not measured.</summary>
        internal string Class;
        internal string Measured;
        internal string Limit;
        internal string Note;
    }

    internal static class SpikeS9Tally
    {
        internal const string ClassEntry = "entry point";
        internal const string ClassPoll = "polling only";
        internal const string ClassNone = "not observed";
        internal const string ClassNotMeasured = "not measured";

        internal static int[] Counts(IEnumerable<SpikeS9Press> presses, SpikeS9Want want)
            => presses.Select(p => p.Lines.Count(l => l.Kind == want.Kind && l.Name == want.Name)).ToArray();

        /// <summary>Entry point lines that no want of the tool names: a press of one tool read as another.</summary>
        internal static List<string> Strays(SpikeS9Tool tool, IEnumerable<SpikeS9Press> presses)
            => presses.SelectMany(p => p.Lines)
                .Where(l => l.Kind == SpikeS9Format.KindObserved
                    && !tool.Wants.Any(w => w.Kind == SpikeS9Format.KindObserved && w.Name == l.Tool))
                .Select(l => l.Tool).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();

        internal static SpikeS9Result Judge(SpikeS9Tool tool, IList<SpikeS9Press> presses)
        {
            var made = presses.Where(p => p.Route != SpikeS9Press.Failed).ToList();
            var parts = new List<string>();
            var limits = new List<string>();
            bool ok = true, entryOk = false, entrySeen = false, pollWanted = false, pollOk = true;
            bool first = true;
            foreach (SpikeS9Want w in tool.Wants)
            {
                int[] n = Counts(made, w);
                parts.Add(w.Name + "=" + string.Join(",", n.Select(i => i.ToString(CultureInfo.InvariantCulture))));
                if (w.PerPress == SpikeS9Want.Any) continue;
                limits.Add(w.Name + "=" + w.PerPress.ToString(CultureInfo.InvariantCulture));
                bool hit = n.All(i => i == w.PerPress);
                ok &= hit;
                if (w.Kind == SpikeS9Format.KindPoll)
                {
                    pollWanted = true;
                    pollOk &= hit;
                }
                else if (w.Kind == SpikeS9Format.KindObserved && first)
                {
                    entryOk = hit;
                    entrySeen = n.Any(i => i > 0);
                    first = false;
                }
            }
            List<string> strays = Strays(tool, made);
            ok &= strays.Count == 0;

            var r = new SpikeS9Result
            {
                Measured = "presses=" + made.Count.ToString(CultureInfo.InvariantCulture) + " route="
                    + Join(made.Select(p => p.Route)) + " " + string.Join(" ", parts)
                    + (strays.Count == 0 ? "" : " strays=" + string.Join("+", strays)),
                Limit = "per press: " + string.Join(" ", limits),
            };
            var notes = new List<string>();
            var delays = made.Select(p => p.PollDelay).Where(d => !double.IsNaN(d)).ToList();
            if (delays.Count > 0)
                notes.Add("poll delay mean " + SpikeCheck.N(SpikeCheck.Mean(delays), "0.00") + " s max " + SpikeCheck.N(delays.Max(), "0.00") + " s");
            string blocked = Join(made.Where(p => p.Blocked != null).Select(p => p.Blocked));
            notes.Add(blocked == "" ? "mouse reaches it" : "mouse at its centre: " + blocked);
            string more = Join(presses.Where(p => !string.IsNullOrEmpty(p.Note)).Select(p => p.Note));
            if (more != "") notes.Add(more);
            r.Note = string.Join("; ", notes);

            if (made.Count == 0 || made.Count < presses.Count)
            {
                r.Verdict = SpikeVerdict.NotMeasured;
                r.Class = ClassNotMeasured;
                return r;
            }
            r.Verdict = ok ? SpikeVerdict.Pass : SpikeVerdict.Fail;
            r.Class = entryOk || entrySeen ? ClassEntry + (entryOk ? "" : ", wrong count")
                : pollWanted && pollOk ? ClassPoll : ClassNone;
            return r;
        }

        /// <summary>Distinct values joined by '+', in first-seen order.</summary>
        private static string Join(IEnumerable<string> values) => string.Join("+", values.Distinct());

        // ---- the control session ----

        /// <summary>What the control must contain for its zero to mean something: label, event, detail substring.</summary>
        internal static readonly string[][] ControlSteps =
        {
            new[] { "launch", "onLaunch", "" },
            new[] { "milestone", "OnProgressComplete", "" },
            new[] { "contract-accept", "Contract.onAccepted", "" },
            new[] { "contract-complete", "Contract.onCompleted", "" },
            new[] { "transmit", "OnScienceChanged", "reason=ScienceTransmission" },
            new[] { "facility", "OnKSCFacilityUpgraded", "" },
            new[] { "tech", "OnTechnologyResearched", "result=Successful" },
            new[] { "recovery", "OnFundsChanged", "reason=VesselRecovery" },
            new[] { "quickload", "onGameStatePostLoad", "" },
        };

        /// <summary>The control flies in two lanes: no start-node craft of the first has an antenna that sends science.</summary>
        internal static readonly string[] ControlA =
            { "launch", "milestone", "contract-accept", "contract-complete", "facility", "tech", "recovery", "quickload" };
        internal static readonly string[] ControlB = { "launch", "transmit", "recovery" };

        internal static List<string> MissingControlSteps(IList<SpikeS9Line> lines, string[] wanted)
            => ControlSteps.Where(s => wanted.Contains(s[0]) && !lines.Any(l => l.Kind == SpikeS9Format.KindEvent && l.Entry == s[1]
                    && (l.Detail ?? "").IndexOf(s[2], StringComparison.Ordinal) >= 0))
                .Select(s => s[0]).ToList();

        /// <summary>Lines of a debug tool in a session without one, by kind and name. Empty on a clean control.</summary>
        internal static List<string> FalsePositives(IList<SpikeS9Line> lines)
        {
            var hits = new List<string>();
            foreach (SpikeS9Line l in lines)
            {
                if (l.Kind == SpikeS9Format.KindObserved || l.Kind == SpikeS9Format.KindPoll)
                    hits.Add(l.Kind + ":" + l.Name);
                else if (l.Kind == SpikeS9Format.KindEvent && l.Scope != SpikeS9Format.NoScope)
                    hits.Add("scoped:" + l.Entry);
                else if (l.Kind == SpikeS9Format.KindEvent
                    && (l.Detail ?? "").IndexOf("reason=" + TransactionReasons.Cheating, StringComparison.Ordinal) >= 0)
                    hits.Add("cheating:" + l.Entry);
            }
            return hits;
        }

        /// <summary>The kinds of progress event seen, in the order a report names them ("Reached+Achieved+Complete").</summary>
        internal static string ProgressEvents(IEnumerable<SpikeS9Line> lines)
        {
            var seen = new HashSet<string>(lines.Where(l => l.Kind == SpikeS9Format.KindEvent).Select(l => l.Entry));
            string s = string.Join("+", new[] { "Reached", "Achieved", "Complete" }.Where(k => seen.Contains("OnProgress" + k)));
            return s == "" ? "none" : s;
        }

        /// <summary>The value of "key=" in a detail text, up to the next space; null when absent.</summary>
        internal static string Field(string detail, string key)
        {
            foreach (string part in (detail ?? "").Split(' '))
                if (part.StartsWith(key + "=", StringComparison.Ordinal)) return part.Substring(key.Length + 1);
            return null;
        }
    }
}
