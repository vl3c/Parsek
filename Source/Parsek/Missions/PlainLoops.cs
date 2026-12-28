using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One recording of a <see cref="PlainLoop"/> and the part of it each launch shows, in recorded dates.</summary>
    internal struct PlainLoopShip
    {
        internal string RecordingId;
        internal double StartUT;
        internal double EndUT;
        /// <summary>Up to when it is drawn on where the recording left it (<see cref="LoopTails"/>); else <see cref="EndUT"/>.</summary>
        internal double DrawnUntilUT;
    }

    /// <summary>
    /// A looped mission that is the flown flight again, moved in time and nothing else: launch n leaves at
    /// <see cref="FirstUT"/> + n x <see cref="EverySeconds"/> and shows the flight from <see cref="StartUT"/> on. Who
    /// knows these few numbers and the recordings draws the loop with none of the loop code. Nothing in it moves
    /// with the clock.
    /// </summary>
    internal sealed class PlainLoop
    {
        internal string TreeId;
        internal double FirstUT;
        internal double EverySeconds;
        internal double StartUT;
        internal readonly List<PlainLoopShip> Ships = new List<PlainLoopShip>();
    }

    /// <summary>
    /// Tells which missions of a scene's loop units are <see cref="PlainLoop"/>s: round one planet, no dock, one
    /// ship at a time, and on whole turns of the planet or with no orbit in them. Every other loop aims, waits,
    /// turns or leaves out something at each launch, and is refused with its reason. Pure over its arguments.
    /// </summary>
    internal static class PlainLoops
    {
        internal const string NoUnit = "no-unit";
        internal const string Waits = "waits-for-a-launch";
        internal const string FliesToAStation = "station";
        internal const string Docks = "docks";
        internal const string OtherMission = "ship-of-another-mission";
        internal const string Timed = "launches-not-even";
        internal const string Trimmed = "waits-trimmed";
        internal const string SeveralShips = "several-ships";
        internal const string Overlaps = "shorter-than-the-flight";
        internal const string OtherBody = "another-body";
        internal const string NotWholeTurns = "not-whole-turns";
        internal const string HidesParts = "hides-parts";
        internal const string FinishesEarlier = "finishes-an-earlier-run";
        /// <summary>Followed by the recording: how it goes on after its end is not one orbit or one place.</summary>
        internal const string TailPrefix = "end-unclear:";

        /// <summary>
        /// How far a launch may be from a whole turn of the planet, in seconds: under the ground of Kerbin that is less
        /// than a metre. The builder counts in whole periods, so a loop that is on them is far closer.
        /// </summary>
        internal const double TurnToleranceSeconds = 1e-3;

        /// <param name="rows">What <paramref name="unit"/>'s indices name.</param>
        /// <param name="drawnOn">A recording drawn on until a date, where the next one takes over (<see cref="LoopTails.Of"/>).
        /// Null: a loop with a ship drawn on is refused.</param>
        internal static bool TryRead(Mission mission, RecordingTree tree, in GhostPlaybackLogic.LoopUnit unit,
            IReadOnlyList<Recording> rows, IBodyInfo bodies, double nowUT, Func<Recording, double, Recording, Recording> drawnOn,
            out PlainLoop loop, out string why)
        {
            loop = null;
            why = WhyTimed(mission, unit, nowUT);
            if (why != null)
                return false;
            var plain = new PlainLoop { TreeId = tree.Id, FirstUT = unit.PhaseAnchorUT, EverySeconds = unit.CadenceSeconds, StartUT = unit.SpanStartUT };
            var shown = new HashSet<string>(StringComparer.Ordinal);
            var trip = new Trip();
            foreach (int index in unit.MemberIndices)
            {
                Recording rec = index >= 0 && index < rows.Count ? rows[index] : null;
                if (rec == null || rec.TreeId != tree.Id)
                    return Refuse(OtherMission, out why);
                if (rec.TerminalStateValue == TerminalState.Docked)
                    return Refuse(Docks, out why);
                if (unit.TryGetMemberHiddenPartPids(index, out _))
                    return Refuse(HidesParts, out why);
                var ship = new PlainLoopShip
                {
                    RecordingId = rec.RecordingId, StartUT = unit.MemberStartUT(index, rec.StartUT), EndUT = unit.MemberEndUT(index, rec.EndUT),
                };
                // The mission leaves it out.
                if (!(ship.EndUT > ship.StartUT))
                    continue;
                ship.DrawnUntilUT = ship.EndUT;
                double drawnUntil;
                string next;
                if (unit.TryGetDrawnTail(index, out drawnUntil, out next))
                {
                    ship.EndUT = rec.EndUT;
                    ship.DrawnUntilUT = drawnUntil;
                    if (!IsSimpleTail(rec, drawnUntil, drawnOn?.Invoke(rec, drawnUntil, RowOf(rows, next)), bodies, ref trip))
                        return Refuse(TailPrefix + rec.RecordingId, out why);
                }
                trip.Add(rec, ship.StartUT, ship.EndUT);
                plain.Ships.Add(ship);
                shown.Add(rec.RecordingId);
            }
            if (plain.Ships.Count == 0)
                return Refuse(NoUnit, out why);
            AddRiders(plain, unit, rows, shown, ref trip);
            foreach (BranchPoint point in tree.BranchPoints)
            {
                if (point.Type == BranchPointType.Dock && (point.ParentRecordingIds.Exists(shown.Contains) || point.ChildRecordingIds.Exists(shown.Contains)))
                    return Refuse(Docks, out why);
            }
            if (trip.SeveralBodies)
                return Refuse(OtherBody, out why);
            if (trip.HasOrbit && !(IsWholeTurns(plain.FirstUT - plain.StartUT, bodies, trip.Body) && IsWholeTurns(plain.EverySeconds, bodies, trip.Body)))
                return Refuse(NotWholeTurns, out why);
            plain.Ships.Sort((a, b) => string.CompareOrdinal(a.RecordingId, b.RecordingId));
            loop = plain;
            return true;
        }

        // What the unit's own clock says, whatever the recordings are.
        private static string WhyTimed(Mission mission, in GhostPlaybackLogic.LoopUnit unit, double nowUT)
        {
            if (mission.WaitsForLaunch || mission.HeldLaunchUTs != null || !double.IsNaN(mission.HeldFromUT))
                return Waits;
            if (mission.IncludedForeignDockLinkIds.Count > 0)
                return OtherMission;
            if (unit.StationApproach != null || FliesToOneAsRecorded(unit) || unit.LeavesOutBases)
                return FliesToAStation;
            if (unit.EarlierRun != null && nowUT < unit.EarlierRun.UntilUT)
                return FinishesEarlier;
            if (unit.Ships != null || unit.Parted.Count > 0)
                return SeveralShips;
            if (!(unit.Launches is EvenLaunches) || unit.IsReaim || unit.MoonLaunch != null || unit.PathClock != null
                || unit.LaunchCutVariesByCycle || unit.LaunchHoldEngaged || unit.ArrivalTurnSource != null || unit.ArrivalHoldSeconds != 0.0)
                return Timed;
            if (unit.LoiterCuts?.Count > 0 || unit.LaunchCut != null)
                return Trimmed;
            return GhostPlaybackLogic.UnitMemberOverlaps(unit) || !(unit.CadenceSeconds > 0.0)
                || unit.RenderSpanEndUT - unit.SpanStartUT > unit.CadenceSeconds + LoopTiming.BoundaryEpsilon ? Overlaps : null;
        }

        // The ships of the flight itself are always as recorded, and are no stations.
        private static bool FliesToOneAsRecorded(in GhostPlaybackLogic.LoopUnit unit)
        {
            if (unit.StationsAsRecorded == null)
                return false;
            HashSet<uint> own = unit.OwnShips?.Pids();
            return Array.Exists(unit.StationsAsRecorded, pid => own?.Contains(pid) != true);
        }

        /// <summary>The bodies and orbits of what is shown.</summary>
        private struct Trip
        {
            internal string Body;
            internal bool SeveralBodies;
            internal bool HasOrbit;

            internal void Add(Recording rec, double fromUT, double untilUT)
            {
                foreach (TrajectoryPoint point in rec.Points)
                {
                    if (point.ut >= fromUT && point.ut <= untilUT)
                        AddBody(point.bodyName);
                }
                AddOrbits(rec.OrbitSegments, fromUT, untilUT);
                foreach (TrackSection section in rec.TrackSections)
                    AddOrbits(section.checkpoints, fromUT, untilUT);
            }

            private void AddOrbits(List<OrbitSegment> orbits, double fromUT, double untilUT)
            {
                if (orbits == null)
                    return;
                foreach (OrbitSegment orbit in orbits)
                {
                    if (orbit.endUT <= fromUT || orbit.startUT >= untilUT)
                        continue;
                    HasOrbit = true;
                    AddBody(orbit.bodyName);
                }
            }

            internal void AddBody(string name)
            {
                if (string.IsNullOrEmpty(name))
                    return;
                SeveralBodies |= Body != null && Body != name;
                Body = name;
            }
        }

        /// <summary>
        /// Whether the ship goes on past its recording as anybody can draw it who has the recording's last orbit or
        /// place: standing, or on that one orbit all the way. One that comes down, leaves for another body or waits
        /// for its next recording at a place nobody recorded is refused, not drawn somewhere else.
        /// </summary>
        private static bool IsSimpleTail(Recording rec, double untilUT, Recording drawn, IBodyInfo bodies, ref Trip trip)
        {
            if (drawn?.Tail == null)
                return false;
            if (drawn.Tail.Orbits.Count == 0)
                return rec.TerminalStateValue == TerminalState.Landed || rec.TerminalStateValue == TerminalState.Splashed;
            OrbitSegment orbit = drawn.Tail.Orbits[0];
            // Another craft may be told by one of these alone.
            if (drawn.Tail.Orbits.Count > 1 || orbit.endUT < untilUT || rec.TerminalStateValue != TerminalState.Orbiting
                || rec.TerminalOrbitBody != orbit.bodyName)
                return false;
            trip.HasOrbit = true;
            trip.AddBody(orbit.bodyName);
            var last = new OrbitSegment
            {
                startUT = orbit.startUT, endUT = orbit.endUT, bodyName = rec.TerminalOrbitBody, semiMajorAxis = rec.TerminalOrbitSemiMajorAxis,
                eccentricity = rec.TerminalOrbitEccentricity, inclination = rec.TerminalOrbitInclination, longitudeOfAscendingNode = rec.TerminalOrbitLAN,
                argumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis, meanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch, epoch = rec.TerminalOrbitEpoch,
            };
            return RecordedEndOrbit.IsSameOrbitAt(last, orbit, bodies.GravParameter(orbit.bodyName), orbit.startUT);
        }

        /// <summary>
        /// The dropped stages of the shown flight, which are no members of the unit: each launch drops them again
        /// (<c>GhostPlaybackEngine.TryUpdateLoopSyncedDebris</c>). One that still falls when the next ship leaves is
        /// shown until then.
        /// </summary>
        private static void AddRiders(PlainLoop plain, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> rows,
            HashSet<string> shown, ref Trip trip)
        {
            var members = new HashSet<int>(unit.MemberIndices);
            for (int i = 0; i < rows.Count; i++)
            {
                Recording rider = rows[i];
                if (rider == null || rider.TreeId != plain.TreeId || members.Contains(i) || !members.Contains(rider.LoopSyncParentIdx))
                    continue;
                Recording parent = rows[rider.LoopSyncParentIdx];
                double from = unit.MemberStartUT(rider.LoopSyncParentIdx, parent.StartUT), until = unit.MemberEndUT(rider.LoopSyncParentIdx, parent.EndUT);
                if (!shown.Contains(parent.RecordingId) || rider.StartUT < Math.Max(from - LoopTiming.BoundaryEpsilon, plain.StartUT)
                    || rider.StartUT > until + LoopTiming.BoundaryEpsilon)
                    continue;
                double end = Math.Min(rider.EndUT, GhostPlaybackLogic.DebrisHasLoopFall(unit, rider) ? plain.StartUT + plain.EverySeconds : unit.SpanEndUT);
                if (!(end > rider.StartUT) || !shown.Add(rider.RecordingId))
                    continue;
                trip.Add(rider, rider.StartUT, end);
                plain.Ships.Add(new PlainLoopShip { RecordingId = rider.RecordingId, StartUT = rider.StartUT, EndUT = end, DrawnUntilUT = end });
            }
        }

        private static bool IsWholeTurns(double seconds, IBodyInfo bodies, string body)
        {
            double turn = body != null && bodies != null ? bodies.RotationPeriod(body) : 0.0;
            return turn > 0.0 && Math.Abs(seconds - Math.Round(seconds / turn) * turn) <= TurnToleranceSeconds;
        }

        internal static Recording RowOf(IReadOnlyList<Recording> rows, string id)
        {
            for (int i = 0; id != null && i < rows.Count; i++)
            {
                if (rows[i]?.RecordingId == id)
                    return rows[i];
            }
            return null;
        }

        private static bool Refuse(string reason, out string why)
        {
            why = reason;
            return false;
        }

        internal static string Describe(PlainLoop loop)
        {
            return string.Format(CultureInfo.InvariantCulture, "tree={0} first={1:R} every={2:R} start={3:R} ships={4}",
                loop.TreeId, loop.FirstUT, loop.EverySeconds, loop.StartUT, loop.Ships.Count);
        }
    }

    /// <summary>
    /// The loop units of the scene that runs, for whoever tells others about them. A scene notes its set every
    /// frame and takes it back when it ends, so in a scene that draws no loop there is none: not knowing what
    /// flies is not the same as nothing flying.
    /// </summary>
    internal static class PlannedLoops
    {
        private static GhostPlaybackLogic.LoopUnitSet units;
        private static IBodyInfo bodies;
        private static double nowUT;
        private static IReadOnlyList<Mission> missions;

        internal static void Note(GhostPlaybackLogic.LoopUnitSet built, IBodyInfo bodyInfo, double currentUT, IReadOnlyList<Mission> madeOf = null)
        {
            missions = madeOf;
            units = built;
            bodies = bodyInfo;
            nowUT = currentUT;
        }

        internal static void Clear()
        {
            units = null;
            bodies = null;
            missions = null;
        }

        /// <summary>The set the scene plays now, before its live view: a loop whose first launch is to come is in it. Null
        /// for none known.</summary>
        internal static GhostPlaybackLogic.LoopUnitSet Units => units;
        internal static IBodyInfo Bodies => bodies;
        /// <summary>What <see cref="Units"/> was made of, the missions that the supply routes fly among them; null when nobody said.</summary>
        internal static IReadOnlyList<Mission> Missions => missions;
        /// <summary>The date of the last <see cref="Note"/>.</summary>
        internal static double NowUT => nowUT;
    }

    /// <summary>
    /// The loops of the running scene that another game can draw, read once for each plan it makes: the
    /// <see cref="PlainLoop"/>s, and the <see cref="LaunchList"/>s of those that are not plain and whose launches can be
    /// said. With one line for each loop when what is told of it changes: that it is shared, or why it is not.
    /// </summary>
    internal sealed class PlainLoopReader
    {
        private const string Tag = "RaceExport";

        /// <summary>As <see cref="PlainLoops.TryRead"/> takes it.</summary>
        internal Func<Recording, double, Recording, Recording> DrawnOn;

        private GhostPlaybackLogic.LoopUnitSet of, listsOf;
        private int atVersion;
        private List<PlainLoop> loops;
        // By mission and ship, those of the plan before too until this one is read.
        private Dictionary<string, LaunchList> lists = new Dictionary<string, LaunchList>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> said = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The loops told launch by launch, as of the last <see cref="Read"/>. Whoever asks has them read on.</summary>
        internal IEnumerable<LaunchList> Lists => lists.Values;

        /// <summary>
        /// Null while nothing is known: in a scene that plans no loops, and while a rewind has not set the clock back
        /// yet. The same list for as long as nothing changed.
        /// </summary>
        internal IReadOnlyList<PlainLoop> Read(out double nowUT)
        {
            GhostPlaybackLogic.LoopUnitSet units = PlannedLoops.Units;
            nowUT = PlannedLoops.NowUT;
            if (units == null || RecordingStore.RewindUTAdjustmentPending)
                return null;
            if (loops != null && ReferenceEquals(units, of) && atVersion == RecordingStore.StateVersion)
                return loops;
            // A list that is half read goes on being read while only an earlier run of some loop ends.
            Dictionary<string, LaunchList> before = ReferenceEquals(units, listsOf) && atVersion == RecordingStore.StateVersion
                ? lists : new Dictionary<string, LaunchList>();
            of = listsOf = units;
            atVersion = RecordingStore.StateVersion;
            loops = new List<PlainLoop>();
            lists = new Dictionary<string, LaunchList>(StringComparer.Ordinal);
            var there = new HashSet<string>(StringComparer.Ordinal);
            var flown = new HashSet<string>(StringComparer.Ordinal);
            foreach (Mission mission in Flown())
            {
                PlainLoop loop = null;
                string why = PlainLoops.NoUnit;
                // The game lets a flight be a loop or a route and never both; should it be both, the loop has its ships.
                RecordingTree tree = !mission.IsRouteOwned || !flown.Contains(mission.TreeId) ? TreeOf(mission) : null;
                if (tree != null && units.TryGetOwnerOfMission(mission.Id, out int owner)
                    && units.UnitsByOwner.TryGetValue(owner, out GhostPlaybackLogic.LoopUnit unit))
                {
                    LaunchList list;
                    List<LaunchList> made;
                    flown.Add(mission.TreeId);
                    // A launch of a route may stay home, so each is told by itself.
                    if (!mission.IsRouteOwned && PlainLoops.TryRead(mission, tree, unit, PlaybackRows.WithoutTails, PlannedLoops.Bodies, nowUT, DrawnOn, out loop, out why))
                        loops.Add(loop);
                    else if (why != PlainLoops.Waits && before.TryGetValue(mission.Id, out list))
                    {
                        for (int s = 0; before.TryGetValue(ShipRowId.Of(mission.Id, s), out list); s++)
                            Keep(list);
                        continue;
                    }
                    else if (why != PlainLoops.Waits && LaunchList.TryMake(mission, tree, unit, units, PlannedLoops.Bodies, nowUT, DrawnOn, out made, out why))
                    {
                        made.ForEach(Keep);
                        continue;
                    }
                }
                // That run ends by itself, with no new plan.
                if (why == PlainLoops.FinishesEarlier)
                    of = null;
                there.Add(mission.Id);
                Say(mission.Id, loop != null ? "loop shared: " + PlainLoops.Describe(loop)
                    : "loop not shared: tree=" + mission.TreeId + " reason=" + why);
            }
            foreach (string gone in new List<string>(said.Keys))
            {
                if (!there.Contains(gone))
                    said.Remove(gone);
            }
            return loops;

            void Keep(LaunchList list)
            {
                lists[list.Key] = list;
                there.Add(list.Key);
            }
        }

        private static IEnumerable<Mission> Flown()
        {
            foreach (Mission mission in MissionStore.Missions)
            {
                if (mission != null && mission.LoopPlayback && !mission.IsRouteOwned)
                    yield return mission;
            }
            foreach (Mission mission in PlannedLoops.Missions ?? new Mission[0])
            {
                if (mission != null && mission.LoopPlayback && mission.IsRouteOwned)
                    yield return mission;
            }
        }

        /// <summary>Notes what came of a list that has been read as far as it is wanted.</summary>
        internal void SayRead(LaunchList list)
        {
            Say(list.Key, list.Launches.Count > 0 ? "loop shared: tree=" + list.TreeId + " by its launches ships=" + list.Launches[0].Ships.Count.ToString(CultureInfo.InvariantCulture)
                    + (list.Ship > 0 ? " number=" + list.Ship.ToString(CultureInfo.InvariantCulture) : "")
                : "loop not shared: tree=" + list.TreeId + " reason=" + (list.Why ?? LaunchStretchReader.NoLaunch));
        }

        private static RecordingTree TreeOf(Mission mission)
        {
            foreach (RecordingTree tree in RecordingStore.CommittedTrees)
            {
                if (tree.Id == mission.TreeId)
                    return tree;
            }
            return null;
        }

        private void Say(string mission, string line)
        {
            if (said.TryGetValue(mission, out string before) && before == line)
                return;
            said[mission] = line;
            ParsekLog.Info(Tag, line);
        }
    }
}
