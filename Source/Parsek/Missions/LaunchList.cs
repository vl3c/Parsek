using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The next launches of one looped mission as the game draws them, read one after the other from the one that is under way
    /// on. One takes a few milliseconds, so whoever wants them asks for one at a time. It never waits for a launch that is not
    /// found yet, and it leaves the later ones to the game's own time once finding one took long.
    /// </summary>
    internal sealed class LaunchList
    {
        /// <summary>So many launches ahead of the clock are read.</summary>
        internal const int MostAhead = 12;
        /// <summary>So many that have left are kept; behind by more than that it begins anew.</summary>
        internal const int MostPast = 40;
        /// <summary>A launch that took longer than this was searched for.</summary>
        internal const double LongMs = 100.0;
        private const string Tag = "RaceExport";

        private readonly Mission mission;
        private readonly RecordingTree tree;
        private readonly GhostPlaybackLogic.LoopUnit unit;
        private readonly GhostPlaybackLogic.LoopUnitSet units;
        private readonly IReadOnlyList<Recording> rows;
        private readonly IBodyInfo bodies;

        // The dates looked at, those of launches that cannot be said among them.
        private readonly List<double> looked = new List<double>();
        private long newest = -1L;
        private double restsUntilUT = double.NegativeInfinity;
        private double totalMs, longestMs;

        private LaunchList(Mission mission, RecordingTree tree, in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.LoopUnitSet units,
            IReadOnlyList<Recording> rows, IBodyInfo bodies)
        {
            this.mission = mission;
            this.tree = tree;
            this.unit = unit;
            this.units = units;
            this.rows = rows;
            this.bodies = bodies;
        }

        internal string MissionId => mission.Id;
        internal string TreeId => tree.Id;
        internal List<DrawnLaunch> Launches { get; } = new List<DrawnLaunch>();
        /// <summary>Another number when <see cref="Launches"/> changed.</summary>
        internal int Version { get; private set; }
        /// <summary>As many are read as are wanted, or as there are for now.</summary>
        internal bool IsRead { get; private set; }
        /// <summary>Why the last launch that is left out cannot be said; null for none.</summary>
        internal string Why { get; private set; }

        /// <summary>False, with the reason, for a loop none of whose launches can be said; it is asked for none.</summary>
        /// <param name="drawnOn">As <see cref="PlainLoops.TryRead"/> takes it. The scenes draw a ship on past its recording only
        /// from its loop's first launch on, and a list is the same whenever it is read.</param>
        internal static bool TryMake(Mission mission, RecordingTree tree, in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.LoopUnitSet units,
            IBodyInfo bodies, double nowUT, Func<Recording, double, Recording, Recording> drawnOn, out LaunchList list, out string why)
        {
            list = null;
            why = LaunchStretchReader.WhyNoLaunchIsSaid(mission, unit, PlaybackRows.WithoutTails, nowUT);
            if (why == null)
                list = new LaunchList(mission, tree, unit, units, new DrawnRows(unit, drawnOn), bodies);
            return why == null;
        }

        /// <summary><see cref="PlaybackRows.WithoutTails"/>, with the members of one loop drawn on as its launches draw them.</summary>
        private sealed class DrawnRows : IReadOnlyList<Recording>
        {
            private readonly Dictionary<int, Recording> tails = new Dictionary<int, Recording>();

            internal DrawnRows(in GhostPlaybackLogic.LoopUnit unit, Func<Recording, double, Recording, Recording> drawnOn)
            {
                IReadOnlyList<Recording> rows = PlaybackRows.WithoutTails;
                foreach (int index in unit.MemberIndices)
                {
                    double until;
                    string next;
                    if (!unit.TryGetDrawnTail(index, out until, out next))
                        continue;
                    Recording drawn = drawnOn?.Invoke(rows[index], until, PlainLoops.RowOf(rows, next));
                    if (drawn != null)
                        tails[index] = drawn;
                }
            }

            public int Count => PlaybackRows.WithoutTails.Count;

            public Recording this[int index]
            {
                get
                {
                    Recording drawn;
                    return tails.TryGetValue(index, out drawn) ? drawn : PlaybackRows.WithoutTails[index];
                }
            }

            public IEnumerator<Recording> GetEnumerator()
            {
                for (int i = 0; i < Count; i++)
                    yield return this[i];
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        internal int Ahead(double nowUT) => looked.FindAll(ut => ut > nowUT).Count;

        /// <summary>Asks for as many launches ahead as there may be. Nothing to do while there are, and until the next one has
        /// left when no more were found.</summary>
        internal void FillUp(double nowUT)
        {
            if (!IsRead || Ahead(nowUT) >= MostAhead || nowUT < restsUntilUT)
                return;
            IsRead = false;
            totalMs = longestMs = 0.0;
            long active;
            if (unit.Launches.TryGetActive(nowUT, out active) && active > newest + MostPast)
            {
                looked.Clear();
                Launches.Clear();
                newest = -1L;
            }
            int over = looked.Count - Ahead(nowUT) - MostPast;
            if (over > 0)
            {
                double from = looked[over];
                looked.RemoveRange(0, over);
                Launches.RemoveAll(l => l.LaunchUT < from);
            }
        }

        /// <summary>Reads one launch more.</summary>
        internal void ReadOne(double nowUT)
        {
            if (IsRead)
                return;
            var watch = Stopwatch.StartNew();
            bool any = TryNext(nowUT, out long launch, out double launchUT);
            if (any)
            {
                newest = launch;
                looked.Add(launchUT);
                DrawnLaunch drawn;
                string why;
                bool said = LaunchStretchReader.TryRead(mission, unit, units, rows, bodies, launch, nowUT, out drawn, out why);
                if (said && drawn.Ships.Exists(s => !tree.Recordings.ContainsKey(s.RecordingId)))
                {
                    said = false;
                    why = LaunchStretchReader.OtherMission;
                }
                if (said)
                    Launches.Add(drawn);
                else if (why != LaunchStretchReader.LeftOut)
                {
                    if (Why == null)
                        ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "launch left out: tree={0} at={1:F0} reason={2}", TreeId, launchUT, why));
                    Why = why;
                }
            }
            Version++;
            double ms = watch.Elapsed.TotalMilliseconds;
            totalMs += ms;
            longestMs = Math.Max(longestMs, ms);
            int ahead = Ahead(nowUT);
            if (any && ahead < MostAhead && ms <= LongMs)
                return;
            IsRead = true;
            restsUntilUT = ahead > 0 && ahead < MostAhead ? looked[looked.Count - ahead] : double.NegativeInfinity;
            ParsekLog.VerboseOnChange(Tag, "loop-launches." + MissionId, newest.ToString(CultureInfo.InvariantCulture), string.Format(CultureInfo.InvariantCulture,
                "loop launches read: tree={0} launches={1} ahead={2} last={3:F0} ms={4:F1} longestMs={5:F1}",
                TreeId, Launches.Count, ahead, looked.Count > 0 ? looked[looked.Count - 1] : double.NaN, totalMs, longestMs));
        }

        private bool TryNext(double nowUT, out long launch, out double launchUT)
        {
            if (looked.Count == 0 && unit.Launches.TryGetActive(nowUT, out launch))
            {
                launchUT = unit.Launches.LaunchUT(launch);
                return !double.IsNaN(launchUT);
            }
            launch = -1L;
            launchUT = unit.Launches.NextLaunchUT(looked.Count == 0 ? nowUT : looked[looked.Count - 1] + 1.0);
            // Who flies a moment after it left: the list names a launch by no other means.
            return !double.IsNaN(launchUT) && !double.IsInfinity(launchUT) && unit.Launches.TryGetActive(launchUT + 1e-3, out launch) && launch > newest;
        }
    }
}
