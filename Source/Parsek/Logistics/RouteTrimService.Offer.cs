using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek.Logistics
{
    // Which part of a flight the Create Route window offers when the whole flight cannot be a
    // route (plan-route-loop-start-choice.md 2.1, "Creation"). A part is offered only when the
    // checks a player's own trim passes accept it; nothing here accepts anything by itself.
    internal static partial class RouteTrimService
    {
        /// <summary>The search for one flight, over the stops of its recorded run.</summary>
        internal static TrimOfferSearch SearchOffer(RecordingTree tree, RouteAnalysisResult whole)
        {
            RouteAnalysisResult run = RouteAnalysisEngine.DescribeRecordedRun(tree, whole);
            return new TrimOfferSearch(tree, whole, run == null ? null : CollectCargoWindows(run),
                run != null && run.IsMidTreeDockedOrigin, ProbeRefusal);
        }

        /// <summary>
        /// The search for one flight, resumable so a sweep can bound what it costs. The choices
        /// are tried in a fixed order: the launch start with the latest end first, then every
        /// later start by its time (a stop by its undock, the mining start by the flight's
        /// first harvest window), each with its latest end first. The first one
        /// <see cref="ProbeRefusal"/> passes is the offer. It is handed the stops and the probe
        /// and calls nothing of the service itself, which keeps it and the cache out of the
        /// semantic residue (scripts/arch/test_semantic.py).
        /// </summary>
        internal sealed class TrimOfferSearch
        {
            private struct OfferStart
            {
                public RouteStartChoice Choice;
                public double UT;

                /// <summary>The first and last stop, by index, a run from here can end at.</summary>
                public int FirstEnd;
                public int LastEnd;
            }

            private readonly RecordingTree tree;
            private readonly RouteAnalysisResult whole;
            private readonly Func<RecordingTree, RouteAnalysisResult, RouteTrimChoice, string> probeRefusal;
            private readonly List<string> stopIds = new List<string>();
            private readonly List<OfferStart> starts = new List<OfferStart>();
            private int start;
            private int? end; // null: this start has not been tried yet

            internal bool Done { get; private set; }

            /// <summary>The offer once <see cref="Done"/>; null when no part of the flight works.</summary>
            internal RouteCandidate Offer { get; private set; }

            internal int Tried { get; private set; }
            internal int Builds { get; private set; }
            private double elapsedMs;

            /// <summary>A null <paramref name="windows"/> (no recorded run) has nothing to try.</summary>
            internal TrimOfferSearch(RecordingTree tree, RouteAnalysisResult whole, List<CargoWindow> windows,
                bool midTree, Func<RecordingTree, RouteAnalysisResult, RouteTrimChoice, string> probeRefusal)
            {
                this.tree = tree;
                this.whole = whole;
                this.probeRefusal = probeRefusal;
                if (windows != null)
                    AddStarts(windows, midTree);
            }

            private void AddStarts(List<CargoWindow> windows, bool midTree)
            {
                for (int i = 0; i < windows.Count; i++)
                    stopIds.Add(windows[i].Window.WindowId);
                int last = windows.Count - 1;
                // The launch start to the last stop is the whole flight, which was refused.
                starts.Add(new OfferStart
                {
                    Choice = new RouteStartChoice { Kind = RouteStartKind.Default },
                    UT = double.NegativeInfinity,
                    FirstEnd = midTree ? 1 : 0,
                    LastEnd = last - 1
                });
                for (int i = 0; i < last; i++)
                    starts.Add(new OfferStart
                    {
                        Choice = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = stopIds[i] },
                        UT = (windows[i].LastWindow ?? windows[i].Window).UndockUT,
                        FirstEnd = i + 1,
                        LastEnd = last
                    });
                double minedUT = FirstHarvestUT(tree);
                if (last >= 0)
                    minedUT = Math.Min(minedUT, RouteAnalysisEngine.FirstLostMiningUT(tree, windows[last].LastSource,
                        windows[last].LastWindow, windows.ConvertAll(w => w.Window)));
                int miningEnd = windows.FindIndex(w => w.Window.DockUT >= minedUT);
                if (miningEnd >= 0)
                    starts.Add(new OfferStart
                    {
                        Choice = new RouteStartChoice { Kind = RouteStartKind.Harvest },
                        UT = minedUT,
                        FirstEnd = miningEnd,
                        LastEnd = last
                    });
                // A stop with no recorded undock time cannot start a run, so its place is free.
                starts.Sort((a, b) => a.UT.CompareTo(b.UT));
            }

            private static double FirstHarvestUT(RecordingTree tree)
            {
                double first = double.PositiveInfinity;
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec?.RouteHarvestWindows == null)
                        continue;
                    for (int i = 0; i < rec.RouteHarvestWindows.Count; i++)
                        if (rec.RouteHarvestWindows[i] != null && rec.RouteHarvestWindows[i].StartUT < first)
                            first = rec.RouteHarvestWindows[i].StartUT;
                }
                return first;
            }

            /// <summary>
            /// Goes on until the search is done or a budget is used up; both budgets are reduced
            /// by what it used. The analysis and builder lines are suppressed (a long flight has
            /// some hundred choices); one Info line says what a finished search found.
            /// </summary>
            internal void Step(ref int choiceBudget, ref int buildBudget)
            {
                if (Done)
                    return;
                Stopwatch clock = Stopwatch.StartNew();
                using (ParsekLog.SuppressScope())
                {
                    while (!Done && choiceBudget > 0 && buildBudget > 0)
                        TryNext(ref choiceBudget, ref buildBudget);
                }
                elapsedMs += clock.Elapsed.TotalMilliseconds;
                if (Done && Tried > 0)
                    ParsekLog.Info(Tag, $"Trim offer: tree={RouteIds.Short(tree.Id)} default={whole.Status} " +
                        $"offered={(Offer != null ? "[" + RouteTrimChoice.Describe(Offer.OfferedTrim) + "]" : "none")} " +
                        $"tried={Tried.ToString(CultureInfo.InvariantCulture)} builds={Builds.ToString(CultureInfo.InvariantCulture)} " +
                        $"ms={elapsedMs.ToString("F1", CultureInfo.InvariantCulture)}");
            }

            private void TryNext(ref int choiceBudget, ref int buildBudget)
            {
                while (start < starts.Count)
                {
                    if (end == null)
                        end = starts[start].LastEnd;
                    if (end.Value >= starts[start].FirstEnd)
                        break;
                    start++;
                    end = null;
                }
                if (start >= starts.Count)
                {
                    Done = true;
                    return;
                }

                int k = end.Value;
                end = k - 1;
                var choice = new RouteTrimChoice
                {
                    Start = starts[start].Choice,
                    EndWindowId = k == stopIds.Count - 1 ? null : stopIds[k]
                };
                RouteAnalysisResult probe = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, choice);
                Tried++;
                choiceBudget--;
                if (probe.IsEligible)
                {
                    Builds++;
                    buildBudget--;
                }
                string refusal = probeRefusal(tree, probe, choice);
                if (refusal == null)
                {
                    // A run the clamp ends at an earlier stop is offered with that end.
                    if (probe.EndWindowDerived)
                        choice.EndWindowId = probe.EndWindowId;
                    Offer = new RouteCandidate { Tree = tree, Analysis = probe, OfferedTrim = choice };
                    Done = true;
                }
                else if (RouteAnalysisEngine.TrimRefusal.IsAboutStart(refusal))
                {
                    start++;
                    end = null;
                }
            }
        }

        /// <summary>
        /// The offers of the flights the Logistics window lists, remembered between its sweeps
        /// (about one a second): a flight is searched once and answered from here until its
        /// recording tree, the committed recordings or its refusal changes, the only things the
        /// search reads. Owned by the window, so it ends with the scene.
        /// </summary>
        internal sealed class TrimOfferCache
        {
            /// <summary>The most one sweep tries, over all flights together; a longer search
            /// goes on at the next sweep, and its flight keeps its old answer until then.</summary>
            internal const int ChoicesPerSweep = 60;
            internal const int BuildsPerSweep = 4;

            private sealed class Entry
            {
                public RecordingTree Tree;
                public int StateVersion;
                public RouteAnalysisStatus Status;
                public string Detail;
                public TrimOfferSearch Search;
                public RouteCandidate Answer;
                public int Sweep;
            }

            private readonly Func<RecordingTree, RouteAnalysisResult, TrimOfferSearch> startSearch;
            private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            private int stateVersion;
            private int sweep;
            private int choiceBudget;
            private int buildBudget;

            internal int Count => entries.Count;

            /// <summary>The window hands in <see cref="SearchOffer"/>.</summary>
            internal TrimOfferCache(Func<RecordingTree, RouteAnalysisResult, TrimOfferSearch> startSearch)
            {
                this.startSearch = startSearch;
            }

            internal void BeginSweep(int committedStateVersion)
            {
                stateVersion = committedStateVersion;
                sweep++;
                choiceBudget = ChoicesPerSweep;
                buildBudget = BuildsPerSweep;
            }

            /// <summary>The part of <paramref name="tree"/> to offer, whose whole flight was
            /// refused as <paramref name="whole"/> says; null when there is none or the search
            /// is not that far yet.</summary>
            internal RouteCandidate Offer(RecordingTree tree, RouteAnalysisResult whole)
            {
                if (tree == null || string.IsNullOrEmpty(tree.Id) || whole == null)
                    return null;
                if (!entries.TryGetValue(tree.Id, out Entry e) || !ReferenceEquals(e.Tree, tree))
                    entries[tree.Id] = e = new Entry { Tree = tree };
                e.Sweep = sweep;
                if (e.Search == null || e.StateVersion != stateVersion || e.Status != whole.Status
                    || !string.Equals(e.Detail, whole.RejectDetail, StringComparison.Ordinal))
                {
                    e.StateVersion = stateVersion;
                    e.Status = whole.Status;
                    e.Detail = whole.RejectDetail;
                    e.Search = startSearch(tree, whole);
                }
                if (!e.Search.Done)
                {
                    e.Search.Step(ref choiceBudget, ref buildBudget);
                    if (e.Search.Done)
                        e.Answer = e.Search.Offer;
                }
                return e.Answer;
            }

            /// <summary>Forgets the flights the sweep did not ask about.</summary>
            internal void EndSweep()
            {
                List<string> gone = null;
                foreach (KeyValuePair<string, Entry> kv in entries)
                    if (kv.Value.Sweep != sweep)
                        (gone ?? (gone = new List<string>())).Add(kv.Key);
                for (int i = 0; gone != null && i < gone.Count; i++)
                    entries.Remove(gone[i]);
            }
        }
    }
}
