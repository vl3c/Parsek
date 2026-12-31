using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// The next launches of one looped mission as the game draws them, read one after the other from the one that is under way
    /// on. One takes a few milliseconds, so whoever wants them asks for one at a time. It never waits for a launch that is not
    /// found yet, and it leaves the later ones to the game's own time once finding one took long. What it has to work out for a
    /// flight between planets it works out beside the game (<see cref="ReaimPlaybackResolver.Ask"/>), which draws the loop as if
    /// nobody had asked.
    /// </summary>
    internal sealed class LaunchList
    {
        /// <summary>So many launches ahead of the clock are read.</summary>
        internal const int MostAhead = 12;
        /// <summary>The same between planets, where each has an arc of its own to be worked out.</summary>
        internal const int MostAheadBetweenPlanets = 12;
        /// <summary>Of a loop between planets, where these are enough (<see cref="FewAreEnough"/>).</summary>
        internal const int FewAheadBetweenPlanets = 2;
        /// <summary>So many that have left are kept; behind by more than that it begins anew.</summary>
        internal const int MostPast = 40;
        /// <summary>In place of it: a launch between planets takes a test long. Null in the game.</summary>
        internal static int? BetweenPlanetsForTesting;
        /// <summary>Two launches one after the other that took longer than this are slow: the list is cut short, to be told as it is,
        /// and goes on in no hurry (<see cref="LooksForALongOne"/>). One alone may be the first that this run of KSP works out, or a pause
        /// of the game.</summary>
        internal const double LongMs = 150.0;
        /// <summary>Two such are too much of a stop: no more until the next one has left.</summary>
        internal const double TooLongMs = 500.0;
        /// <summary>After a launch that took long the next one is read so many looks later, once the loop is told.</summary>
        internal const int LooksForALongOne = 5;
        /// <summary>The time a launch takes: what a test finds must not hang on the machine. Null in the game.</summary>
        internal static Func<double> MsForTesting;
        private const string Tag = "RaceExport";

        private readonly Mission mission;
        private readonly RecordingTree tree;
        private readonly GhostPlaybackLogic.LoopUnit unit;
        private readonly GhostPlaybackLogic.LoopUnitSet units;
        private readonly IReadOnlyList<Recording> rows;
        private readonly IBodyInfo bodies;
        private readonly ReaimPlaybackResolver beside = ReaimPlaybackResolver.Beside();
        // The run that a loop finishes on the path and by the dates it left with, when its launches became others: a station of it was
        // pushed (LoopUnit.EarlierRun). Its ship is told first, then the launches of the loop as it is now.
        private readonly GhostPlaybackLogic.EarlierLoopRun finishes;
        private readonly IReadOnlyList<Recording> finishingRows;
        private bool readsFinishing;

        // The dates looked at, those of launches that cannot be said among them.
        private readonly List<double> looked = new List<double>();
        private long newest = -1L;
        private double restsUntilUT = double.NegativeInfinity;
        private double totalMs, longestMs;
        private int longOnes, tooLongOnes;

        private LaunchList(Mission mission, RecordingTree tree, int ship, in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.LoopUnitSet units,
            Func<Recording, double, Recording, Recording> drawnOn, IBodyInfo bodies, GhostPlaybackLogic.EarlierLoopRun finishes)
        {
            this.mission = mission;
            this.tree = tree;
            Ship = ship;
            this.unit = unit;
            this.units = units;
            rows = new DrawnRows(unit, drawnOn);
            this.bodies = bodies;
            this.finishes = finishes;
            readsFinishing = finishes != null;
            if (readsFinishing)
                finishingRows = new DrawnRows(finishes.Unit, drawnOn);
        }

        /// <summary>Which of the flight's ships it is of: one that takes longer than the time to the next window has several under
        /// way (<see cref="GhostPlaybackLogic.FlightShips"/>), and each launches by itself. 0 for the first or only one.</summary>
        internal int Ship { get; }
        /// <summary>The mission and the ship.</summary>
        internal string Key => ShipRowId.Of(mission.Id, Ship);
        internal string TreeId => tree.Id;
        internal List<DrawnLaunch> Launches { get; } = new List<DrawnLaunch>();
        /// <summary>Another number when <see cref="Launches"/> changed.</summary>
        internal int Version { get; private set; }
        /// <summary>As many are read as are wanted, or as there are for now.</summary>
        internal bool IsRead { get; private set; }
        /// <summary>It is read as far as it is told first: its launches are slow, and there are more.</summary>
        internal bool IsCutShort { get; private set; }
        /// <summary>Some of its launches ahead are told already, so nobody waits for the others.</summary>
        internal bool GoesOn { get; private set; }
        internal bool LastTookLong { get; private set; }
        /// <summary>Why the last launch that is left out cannot be said; null for none.</summary>
        internal string Why { get; private set; }

        /// <summary>One list for each ship. False, with the reason, for a loop none of whose launches can be said; it is asked for
        /// none.</summary>
        /// <param name="drawnOn">As <see cref="PlainLoops.TryRead"/> takes it. The scenes draw a ship on past its recording only
        /// from its loop's first launch on, and a list is the same whenever it is read.</param>
        internal static bool TryMake(Mission mission, RecordingTree tree, in GhostPlaybackLogic.LoopUnit unit, GhostPlaybackLogic.LoopUnitSet units,
            IBodyInfo bodies, double nowUT, Func<Recording, double, Recording, Recording> drawnOn, out List<LaunchList> lists, out string why)
        {
            lists = new List<LaunchList>();
            why = null;
            GhostPlaybackLogic.FlightShips ships = null;
            units.Ships?.TryGet(unit.OwnerIndex, out ships);
            for (int s = 0; s < (ships?.Count ?? 1) && why == null; s++)
            {
                GhostPlaybackLogic.LoopUnit of = ships != null ? ships[s] : unit;
                // A route tells which of its launches stay home by their numbers, and those of the two runs are not of one count.
                GhostPlaybackLogic.EarlierLoopRun finishes = mission.IsRouteOwned || of.EarlierRun == null || !ReferenceEquals(of.EarlierRunAt(nowUT), of.EarlierRun)
                    ? null : of.EarlierRun;
                why = LaunchStretchReader.WhyNoLaunchIsSaid(mission, of, PlaybackRows.WithoutTails, finishes?.UntilUT ?? nowUT);
                // That ends by itself, and then the loop is asked for again.
                if (why == null && finishes != null && !IsOverByItself(mission, finishes, nowUT))
                    why = LaunchStretchReader.FinishesEarlier;
                lists.Add(new LaunchList(mission, tree, s, of, units, drawnOn, bodies, finishes));
            }
            return why == null;
        }

        // A loop on the clock of 1.0.6 may hand a ship over on its way, to a launch of the clock of today: that ship is of both.
        private static bool IsOverByItself(Mission mission, GhostPlaybackLogic.EarlierLoopRun run, double nowUT)
            => LaunchStretchReader.WhyNoLaunchIsSaid(mission, run.Unit, PlaybackRows.WithoutTails, nowUT) == null
                && !(run.Unit.Launches.TryGetActive(run.UntilUT - 1e-3, out long last) && run.Unit.Launches.EndUT(last) > run.UntilUT + 1.0);

        internal bool IsBetweenPlanets => unit.FliesAimedOrbits;
        /// <summary>A supply route flies it, and a launch may stay home.</summary>
        internal bool IsOfARoute => mission.IsRouteOwned;

        /// <summary>The launches ahead are shared already, and those read so far are among them, or no ship is sent now. A list is made anew
        /// in every scene, and an arc between planets takes long to work out: no more of them are then.</summary>
        internal bool FewAreEnough { get; set; }

        private int Wanted => !IsBetweenPlanets ? MostAhead : BetweenPlanetsForTesting ?? (FewAreEnough ? FewAheadBetweenPlanets : MostAheadBetweenPlanets);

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

        /// <summary>The parts of each recording that its launches do not show: those of a station it is docked at on its way.</summary>
        internal IEnumerable<KeyValuePair<string, HashSet<uint>>> HiddenParts()
        {
            foreach (int index in unit.MemberIndices)
                if (unit.TryGetMemberHiddenPartPids(index, out HashSet<uint> pids) && pids.Count > 0)
                    yield return new KeyValuePair<string, HashSet<uint>>(ShipRowId.Recorded(rows[index].RecordingId), pids);
        }

        internal int Ahead(double nowUT) => looked.FindAll(ut => ut > nowUT).Count;

        /// <summary>Asks for as many launches ahead as there may be. Nothing to do while there are, and until the next one has
        /// left when no more were found.</summary>
        internal void FillUp(double nowUT, bool isTold)
        {
            if (!IsRead || Ahead(nowUT) >= Wanted || nowUT < restsUntilUT)
                return;
            IsRead = IsCutShort = false;
            totalMs = longestMs = 0.0;
            longOnes = tooLongOnes = 0;
            long active;
            bool flies;
            using (ReaimPlaybackResolver.Ask(beside))
                flies = unit.Launches.TryGetActive(nowUT, out active);
            if (flies && active > newest + MostPast)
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
            GoesOn = isTold && Ahead(nowUT) > 0;
        }

        /// <summary>Reads one launch more. False when there is nothing to read for now: which launch flies, or leaves next, is still
        /// being searched for. The list is not read until then, so nothing is said of the loop.</summary>
        internal bool ReadOne(double nowUT)
        {
            if (IsRead)
                return true;
            if (IsSearchedFor(nowUT))
            {
                ParsekLog.VerboseOnChange(Tag, "loop-launches." + Key, "searched", "loop launches wait for the search: tree=" + TreeId);
                return false;
            }
            var watch = Stopwatch.StartNew();
            bool any, said = false;
            double launchUT;
            DrawnLaunch drawn = null;
            string why = null;
            // The game writes a line for each window it works out, when it does. The launches of a tour are found once, for both.
            using (unit.IsReaim ? ParsekLog.SuppressScope() : null)
            using (ReaimPlaybackResolver.Ask(beside))
            {
                any = TryNext(nowUT, out long launch, out launchUT);
                if (any)
                {
                    newest = launch;
                    said = readsFinishing
                        ? LaunchStretchReader.TryRead(mission, finishes.Unit, units.TimedAt(nowUT), finishingRows, bodies, launch, nowUT, out drawn, out why, tree, finishes: true)
                        : LaunchStretchReader.TryRead(mission, unit, units, rows, bodies, launch, Math.Max(nowUT, finishes?.UntilUT ?? nowUT), out drawn, out why, tree);
                }
            }
            if (any)
            {
                looked.Add(launchUT);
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
            double ms = MsForTesting?.Invoke() ?? watch.Elapsed.TotalMilliseconds;
            totalMs += ms;
            longestMs = Math.Max(longestMs, ms);
            LastTookLong = ms > LongMs;
            longOnes = LastTookLong ? longOnes + 1 : 0;
            tooLongOnes = ms > TooLongMs ? tooLongOnes + 1 : 0;
            int ahead = Ahead(nowUT);
            bool goesOn = any && ahead < Wanted && tooLongOnes < 2;
            // Only with one to tell ahead: with none ahead it would be filled up at once, and those that cannot be said tell nothing.
            IsCutShort = goesOn && !GoesOn && longOnes >= 2 && Launches.Exists(l => l.LaunchUT > nowUT);
            if (goesOn && !IsCutShort)
                return true;
            IsRead = true;
            restsUntilUT = ahead > 0 && ahead < Wanted && !IsCutShort ? looked[looked.Count - ahead] : double.NegativeInfinity;
            ParsekLog.VerboseOnChange(Tag, "loop-launches." + Key, newest.ToString(CultureInfo.InvariantCulture), string.Format(CultureInfo.InvariantCulture,
                "loop launches read: tree={0} launches={1} ahead={2} last={3:F0} ms={4:F1} longestMs={5:F1}" + (Ship > 0 ? " ship={6}" : ""),
                TreeId, Launches.Count, ahead, looked.Count > 0 ? looked[looked.Count - 1] : double.NaN, totalMs, longestMs, Ship));
            return true;
        }

        // The launches of a tour are found one after the other, anew each time KSP runs. Until the search is past the clock the
        // last one found may have left long ago, and none is not that none flies. Asking does a share of the work.
        private bool IsSearchedFor(double nowUT)
        {
            LaunchTimings launches = readsFinishing ? finishes.Unit.Launches : unit.Launches;
            if (!launches.IsBeingWorkedOut(nowUT))
                return false;
            launches.TryGetActive(nowUT, out _);
            return launches.IsBeingWorkedOut(nowUT);
        }

        private bool TryNext(double nowUT, out long launch, out double launchUT)
        {
            if (readsFinishing)
            {
                if (TryNextOf(finishes.Unit.Launches, nowUT, out launch, out launchUT) && launchUT < finishes.UntilUT)
                    return true;
                readsFinishing = false;
                // The loop as it is now counts its launches anew.
                newest = -1L;
            }
            return TryNextOf(unit.Launches, nowUT, out launch, out launchUT);
        }

        private bool TryNextOf(LaunchTimings launches, double nowUT, out long launch, out double launchUT)
        {
            if (looked.Count == 0 && launches.TryGetActive(nowUT, out launch))
            {
                launchUT = launches.LaunchUT(launch);
                return !double.IsNaN(launchUT);
            }
            launch = -1L;
            launchUT = launches.NextLaunchUT(looked.Count == 0 ? nowUT : looked[looked.Count - 1] + 1.0);
            // Who flies a moment after it left: the list names a launch by no other means.
            return !double.IsNaN(launchUT) && !double.IsInfinity(launchUT) && launches.TryGetActive(launchUT + 1e-3, out launch) && launch > newest;
        }
    }
}
