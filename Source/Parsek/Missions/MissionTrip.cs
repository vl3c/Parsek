using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>How a mission's drawn part begins (<see cref="MissionTrip"/>).</summary>
    internal enum MissionTripStart
    {
        Unknown,
        /// <summary>Standing on a body: a launch pad, a runway, a landing place, the sea.</summary>
        Ground,
        /// <summary>Flying free, or in the middle of a flight.</summary>
        Space,
        /// <summary>Docked to, or at the recorded undock from, a vessel that is not the mission's own.</summary>
        Station
    }

    /// <summary>A vessel a mission docks with that is not one of its own ships. One object per
    /// vessel: an undock may give the vessel a new pid and guid, which join <see cref="ids"/>.</summary>
    internal sealed class MissionTripStation
    {
        private readonly List<KeyValuePair<uint, string>> ids = new List<KeyValuePair<uint, string>>();

        internal MissionTripStation(uint pid, string guid)
        {
            ids.Add(new KeyValuePair<uint, string>(pid, guid));
        }

        /// <summary>The identity the station had when the trip first met it.</summary>
        internal uint Pid => ids[0].Key;
        internal string Guid => ids[0].Value;

        internal bool Is(uint pid, string guid)
        {
            for (int i = 0; i < ids.Count; i++)
                if (MissionPeriodicity.IsSameAnchorIdentity(ids[i].Key, ids[i].Value, pid, guid))
                    return true;
            return false;
        }

        internal void AddIdentity(uint pid, string guid)
        {
            if (!Is(pid, guid))
                ids.Add(new KeyValuePair<uint, string>(pid, guid));
        }
    }

    /// <summary>One station stop of a trip: every dock in a row with one station, but for one after a flight to another
    /// body.</summary>
    internal sealed class MissionTripStop
    {
        public MissionTripStation Station;
        /// <summary>The station's pid and guid at the first dock.</summary>
        public uint StationPid;
        public string StationGuid;
        /// <summary>The first dock.</summary>
        public double DockUT;
        /// <summary>The last recorded undock, also when the drawn part ends before it; NaN when the
        /// recording ends docked.</summary>
        public double UndockUT = double.NaN;
        /// <summary>Every recorded undock, in order: a ship that comes back to the station it left last is at one
        /// stop.</summary>
        public List<double> UndockUTs = new List<double>();
        public int Docks = 1;
        /// <summary>Each undock of the stop with the next dock, for a ship that flew off and came back.</summary>
        public readonly List<KeyValuePair<double, double>> Away = new List<KeyValuePair<double, double>>();
        public bool OnGround;
        /// <summary>The ship comes back here from a flight to another body, and docked here last before it
        /// (<see cref="TripTiming.PartsDocksBackAt"/>).</summary>
        public bool ComesBack;
        /// <summary>That body is a moon of the planet the station goes round.</summary>
        public bool ComesBackFromAMoon;
    }

    /// <summary>
    /// What a looped mission's drawn part does, read from the recording alone: where it starts and
    /// each station it stops at, in order (docs/dev/plans/plan-one-launch-planner.md, step 1). A
    /// looped mission and a supply route's backing mission are read the same way, so the launch
    /// planner needs no station a route has to fill in. Nothing here is saved.
    /// </summary>
    internal sealed class MissionTrip
    {
        public MissionTripStart Start;
        /// <summary>The start station (<see cref="MissionTripStart.Station"/> only).</summary>
        public MissionTripStation StartStation;
        public uint StartStationPid;
        public string StartStationGuid;
        /// <summary>The start station stood on the ground.</summary>
        public bool StartOnGround;
        /// <summary>The dock with the start station when the drawn part flies up to it first
        /// (<see cref="FromFirstStation"/>); NaN when it begins there.</summary>
        public double StartDockUT = double.NaN;
        /// <summary>How often it docked there in a row before that undock; 1 when the drawn part begins there.</summary>
        public int StartDocks = 1;
        /// <summary>The recorded undock from the start station, NaN when it never undocks.</summary>
        public double StartUndockUT = double.NaN;
        public readonly List<MissionTripStop> Stops = new List<MissionTripStop>();
        /// <summary>The docks and undocks (branch point ids) whose every side is a ship of the mission with no station
        /// docked to it: a probe let go, a lander taken out of its stage. Say nothing on a trip with a
        /// <see cref="Problem"/> (<see cref="IsBetweenOwnShips"/>).</summary>
        public readonly HashSet<string> OwnShipJoints = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Every vessel of another flight that the tree ties to this one, drawn or not: one a ship docked with or a
        /// kerbal boarded, and one with a recording in the tree.</summary>
        internal readonly List<MissionTripStation> OtherVessels = new List<MissionTripStation>();
        /// <summary>Why part of the trip could not be read, null when all of it was. A trip with a
        /// problem may miss a station and must not decide a launch.</summary>
        public string Problem;

        /// <summary>True when the trip was read whole and only ships of the mission itself part or meet at
        /// <paramref name="bp"/>. Pure.</summary>
        internal bool IsBetweenOwnShips(BranchPoint bp)
            => Problem == null && bp?.Id != null && OwnShipJoints.Contains(bp.Id);

        /// <summary>True when the vessel <paramref name="pid"/> is a ship of the mission that came off another of its ships
        /// (<see cref="IsBetweenOwnShips"/>) by <paramref name="untilUT"/>: the ship's first samples after it are recorded
        /// beside it, as beside a station. Pure.</summary>
        internal bool PartsFromOwnShip(RecordingTree tree, uint pid, double untilUT)
        {
            if (pid == 0 || Problem != null || OwnShipJoints.Count == 0 || tree?.Recordings == null || tree.BranchPoints == null)
                return false;
            foreach (BranchPoint bp in tree.BranchPoints)
                if (bp != null && bp.Type == BranchPointType.Undock && bp.UT <= untilUT && IsBetweenOwnShips(bp))
                    foreach (string id in bp.ChildRecordingIds ?? new List<string>())
                        if (id != null && tree.Recordings.TryGetValue(id, out Recording child) && child?.VesselPersistentId == pid)
                            return true;
            return false;
        }

        /// <summary>The first stop in space that is not the start station, -1 without one: the
        /// station the launch is timed to (the rule of a supply route's destination).</summary>
        public int DestinationIndex => NextInSpace(0, null);

        /// <summary>The first stop in space after the destination at a third station, -1 without
        /// one.</summary>
        public int NextStationIndex
        {
            get
            {
                int d = DestinationIndex;
                return d < 0 ? -1 : NextInSpace(d + 1, Stops[d].Station);
            }
        }

        /// <summary>The stop the ship makes when it comes back to the destination from another body with no other station
        /// between; -1 without one.</summary>
        public int BackAtDestinationIndex
        {
            get
            {
                int d = DestinationIndex;
                return d < 0 || NextStationIndex >= 0 ? -1 : Stops.FindIndex(d + 1, s => !s.OnGround && ReferenceEquals(s.Station, Stops[d].Station));
            }
        }

        /// <summary>The first stop after the destination that is not just the way back a run ends with: a
        /// third station, or the start station when the run docks elsewhere after it. -1 without one, and
        /// when the ship lands or calls at a base there.</summary>
        public int WayOnIndex
        {
            get
            {
                int on = DestinationIndex + 1;
                if (DestinationIndex < 0 || on >= Stops.Count || Stops[on].OnGround)
                    return -1;
                return NextStationIndex >= 0 || Stops.FindIndex(on + 1, s => !s.OnGround) >= 0 ? on : -1;
            }
        }

        /// <summary>The first dock back at the start station after the destination, or on a flight that
        /// docks with no other station in space; NaN without one.</summary>
        public double ReturnDockUT
        {
            get
            {
                int d = DestinationIndex;
                if (StartStation == null)
                    return double.NaN;
                for (int i = d + 1; i < Stops.Count; i++)
                    if (!Stops[i].OnGround && ReferenceEquals(Stops[i].Station, StartStation))
                        return Stops[i].DockUT;
                return double.NaN;
            }
        }

        /// <summary>
        /// This trip as one that starts at its first station: a flight that begins in space and docks with a
        /// station in orbit before anything else is on its way there from the first moment, so what stands for
        /// a flight that begins docked stands for it too (<see cref="StartDockUT"/> tells them apart). Itself
        /// for every other start, for a first station on the ground and for one it never leaves, and for a flight that comes back
        /// to that station from a moon and goes on to a further one: all three docks are timed as those of a flight from the
        /// ground are, which a trip that starts there has no place for. Pure.
        /// </summary>
        internal MissionTrip FromFirstStation() => Start == MissionTripStart.Space && !ComesBackAndGoesOn ? LeavingTheFirstStation() : this;

        private bool ComesBackAndGoesOn
            => NextStationIndex > 1 && !Stops[0].OnGround && !Stops[1].OnGround && Stops[1].ComesBackFromAMoon;

        /// <summary>The same for a flight that goes up from the ground, or from a base it is docked at there, to its first
        /// station: the flight on from there begins at that station. Itself for every other start. Pure.</summary>
        internal MissionTrip FromFirstStationAboveTheGround()
            => Start == MissionTripStart.Ground || (Start == MissionTripStart.Station && StartOnGround) ? LeavingTheFirstStation() : this;

        /// <summary>The same for a flight that goes from its first station to a second one: the flight on from there begins at
        /// that second station. Null without two in orbit in a row that it leaves again. Pure.</summary>
        internal MissionTrip FromSecondStation()
        {
            MissionTrip first = FromFirstStation();
            MissionTrip second = first.Start == MissionTripStart.Station && !first.StartOnGround ? first.LeavingTheFirstStation() : first;
            return ReferenceEquals(second, first) ? null : second;
        }

        private MissionTrip LeavingTheFirstStation()
        {
            if (Stops.Count == 0 || Stops[0].OnGround || double.IsNaN(Stops[0].UndockUT))
                return this;
            MissionTripStop first = Stops[0];
            var trip = new MissionTrip
            {
                Start = MissionTripStart.Station,
                StartStation = first.Station,
                StartStationPid = first.StationPid,
                StartStationGuid = first.StationGuid,
                StartDockUT = first.DockUT,
                StartDocks = first.Docks,
                StartUndockUT = first.UndockUT,
                Problem = Problem,
            };
            trip.Stops.AddRange(Stops.GetRange(1, Stops.Count - 1));
            trip.OwnShipJoints.UnionWith(OwnShipJoints);
            trip.OtherVessels.AddRange(OtherVessels);
            return trip;
        }

        private int NextInSpace(int from, MissionTripStation not)
        {
            for (int i = from; i < Stops.Count; i++)
                if (!Stops[i].OnGround && !ReferenceEquals(Stops[i].Station, StartStation)
                    && !ReferenceEquals(Stops[i].Station, not))
                    return i;
            return -1;
        }

        /// <summary>The start station and, as the focus's time, the recorded undock from it; unset
        /// for a trip that starts elsewhere, on the ground or never undocks.</summary>
        internal StationLockFocus StartFocus => StartStation == null || StartOnGround
            ? StationLockFocus.None : FocusOf(StartStationPid, StartStationGuid, StartUndockUT);

        /// <summary>The start station and the dock with it the drawn part flies up to first; unset for a
        /// trip that begins there.</summary>
        internal StationLockFocus StartDockFocus => StartFocus.IsSet
            ? FocusOf(StartStationPid, StartStationGuid, StartDockUT) : StationLockFocus.None;

        /// <summary>The station the launch is timed to and the first dock with it.</summary>
        internal StationLockFocus DestinationFocus => FocusOfStop(DestinationIndex);

        /// <summary>The third station the ship flies on to and the first dock with it.</summary>
        internal StationLockFocus NextFocus => FocusOfStop(NextStationIndex);

        /// <summary>The stop at <see cref="WayOnIndex"/>.</summary>
        internal StationLockFocus WayOnFocus => FocusOfStop(WayOnIndex);

        /// <summary>The start station again at the return dock; unset when the trip has none.</summary>
        internal StationLockFocus ReturnFocus => StartFocus.IsSet
            ? FocusOf(StartStationPid, StartStationGuid, ReturnDockUT) : StationLockFocus.None;

        /// <summary>The station the reading of the flight is held to: the destination, or on a flight that docks
        /// with no other than the one it left, that one at the return dock.</summary>
        internal StationLockFocus LockFocus => DestinationIndex >= 0 ? DestinationFocus : ReturnFocus;

        /// <summary>The station in space whose stop begins with the dock at
        /// <paramref name="dockUT"/>; unset without one.</summary>
        internal StationLockFocus FocusAt(double dockUT)
        {
            for (int i = 0; i < Stops.Count; i++)
                if (!Stops[i].OnGround && Math.Abs(Stops[i].DockUT - dockUT) <= StationOriginLock.UndockMatchSeconds)
                    return FocusOfStop(i);
            return StationLockFocus.None;
        }

        private StationLockFocus FocusOfStop(int index)
        {
            return index < 0 ? StationLockFocus.None
                : FocusOf(Stops[index].StationPid, Stops[index].StationGuid, Stops[index].DockUT);
        }

        private static StationLockFocus FocusOf(uint pid, string guid, double ut)
        {
            var focus = new StationLockFocus { StationPid = pid, StationGuid = guid, DockUT = ut };
            return focus.IsSet ? focus : StationLockFocus.None;
        }

        /// <summary>Adds a stop of a trip that is known without a recording to read: a dock with a
        /// vessel the trip already names is a stop at that station.</summary>
        internal void AddStop(uint pid, string guid, double dockUT, bool onGround)
        {
            MissionTripStation station = StartStation != null && StartStation.Is(pid, guid) ? StartStation : null;
            for (int i = 0; station == null && i < Stops.Count; i++)
                if (Stops[i].Station.Is(pid, guid))
                    station = Stops[i].Station;
            Stops.Add(new MissionTripStop
            {
                Station = station ?? new MissionTripStation(pid, guid),
                StationPid = pid,
                StationGuid = guid,
                DockUT = dockUT,
                OnGround = onGround,
            });
        }

        /// <summary>
        /// This trip with each station under the pid and guid that <paramref name="known"/> has for
        /// it, itself when they are the same: the reader names a station as it was first met, a
        /// route as it was at its own dock, and after an undock gave the station a new identity
        /// only the route's still finds the live vessel. A start station is matched by its
        /// undock or by who it is; a stop only by its dock, since the identity of another visit may not
        /// be the one this dock recorded. Nothing else of <paramref name="known"/> is taken over.
        /// </summary>
        internal MissionTrip WithIdentitiesOf(MissionTrip known)
        {
            if (known == null || SameIdentities(known))
                return this;
            var trip = new MissionTrip
            {
                Start = Start,
                StartStation = StartStation,
                StartStationPid = StartStationPid,
                StartStationGuid = StartStationGuid,
                StartOnGround = StartOnGround,
                StartDockUT = StartDockUT,
                StartDocks = StartDocks,
                StartUndockUT = StartUndockUT,
                Problem = Problem,
            };
            if (IsStartOf(known))
            {
                trip.StartStationPid = known.StartStationPid;
                trip.StartStationGuid = known.StartStationGuid;
            }
            foreach (MissionTripStop stop in Stops)
            {
                MissionTripStop at = known.StopAt(stop.DockUT) ?? stop;
                var copy = new MissionTripStop
                {
                    Station = stop.Station,
                    StationPid = at.StationPid,
                    StationGuid = at.StationGuid,
                    DockUT = stop.DockUT,
                    UndockUT = stop.UndockUT,
                    UndockUTs = stop.UndockUTs,
                    Docks = stop.Docks,
                    OnGround = stop.OnGround,
                };
                copy.Away.AddRange(stop.Away);
                trip.Stops.Add(copy);
            }
            trip.OwnShipJoints.UnionWith(OwnShipJoints);
            trip.OtherVessels.AddRange(OtherVessels);
            return trip;
        }

        private bool SameIdentities(MissionTrip known)
        {
            if (IsStartOf(known) && !SameIdentity(
                    StartStationPid, StartStationGuid, known.StartStationPid, known.StartStationGuid))
                return false;
            foreach (MissionTripStop stop in Stops)
            {
                MissionTripStop at = known.StopAt(stop.DockUT);
                if (at != null && !SameIdentity(stop.StationPid, stop.StationGuid, at.StationPid, at.StationGuid))
                    return false;
            }
            return true;
        }

        private static bool SameIdentity(uint pid, string guid, uint otherPid, string otherGuid)
        {
            return pid == otherPid && string.Equals(guid, otherGuid, StringComparison.Ordinal);
        }

        private bool IsStartOf(MissionTrip known)
        {
            return StartStation != null && known.StartStation != null
                && ((!double.IsNaN(StartUndockUT) && SameUT(StartUndockUT, known.StartUndockUT))
                    || StartStation.Is(known.StartStationPid, known.StartStationGuid));
        }

        internal MissionTripStop StopAt(double dockUT)
        {
            foreach (MissionTripStop stop in Stops)
                if (SameUT(stop.DockUT, dockUT))
                    return stop;
            return null;
        }

        /// <summary>
        /// The visit that times a launch and is not the same in <paramref name="known"/> (null for a
        /// route that knows none): the undock from the start station or the first dock at the
        /// destination, or the dock at <paramref name="nextDockUT"/> when the launches wait for that
        /// station too (NaN: they do not). Compared by when it was, since a station may have a new
        /// identity. Null when both agree.
        /// </summary>
        internal string OtherVisitThan(MissionTrip known, double nextDockUT)
        {
            StationLockFocus start = known?.StartFocus ?? StationLockFocus.None;
            if (!SameVisit(StartFocus, start))
                return "start " + Describe(start);
            StationLockFocus destination = known?.DestinationFocus ?? StationLockFocus.None;
            if (!SameVisit(DestinationFocus, destination))
                return "destination " + Describe(destination);
            StationLockFocus next = known?.FocusAt(nextDockUT) ?? StationLockFocus.None;
            return SameVisit(FocusAt(nextDockUT), next) ? null : "next station " + Describe(next);
        }

        private static bool SameVisit(in StationLockFocus a, in StationLockFocus b)
        {
            return a.IsSet == b.IsSet && (!a.IsSet || SameUT(a.DockUT, b.DockUT));
        }

        /// <summary>
        /// How this trip differs from the stations a supply route knows (<paramref name="known"/>,
        /// null for none), null when they agree. A route knows its stops from the cargo it moved, a
        /// trip from the recorded docks alone. The next station is compared only when the route
        /// waits for it (<paramref name="nextDockUT"/>, NaN for none).
        /// </summary>
        internal string DifferenceFrom(MissionTrip known, double nextDockUT)
        {
            known = known ?? new MissionTrip();
            if (Differ(StartStation, StartFocus, known.StartFocus))
                return "start " + Describe(known.StartFocus);
            int d = DestinationIndex;
            if (Differ(d >= 0 ? Stops[d].Station : null, DestinationFocus, known.DestinationFocus))
                return "destination " + Describe(known.DestinationFocus);
            if (!SameUT(ReturnDockUT, known.ReturnDockUT))
                return $"return dock route={known.ReturnDockUT.ToString("F2", CultureInfo.InvariantCulture)}";
            StationLockFocus next = known.FocusAt(nextDockUT);
            if (Differ(StopAt(nextDockUT)?.Station, FocusAt(nextDockUT), next))
                return "next station " + Describe(next);
            return null;
        }

        private static bool Differ(MissionTripStation station, in StationLockFocus mine, in StationLockFocus known)
        {
            return mine.IsSet != known.IsSet || (mine.IsSet
                && !(station.Is(known.StationPid, known.StationGuid) && SameUT(mine.DockUT, known.DockUT)));
        }

        private static string Describe(in StationLockFocus known)
        {
            return known.IsSet
                ? $"route={known.StationPid.ToString(CultureInfo.InvariantCulture)}@{known.DockUT.ToString("F2", CultureInfo.InvariantCulture)}"
                : "route=none";
        }

        private static bool SameUT(double a, double b)
        {
            return (double.IsNaN(a) && double.IsNaN(b)) || Math.Abs(a - b) <= StationOriginLock.UndockMatchSeconds;
        }

        /// <summary>Appends every value a launch can be timed by, for a change-detection signature
        /// that is built each frame.</summary>
        internal void AppendDigest(StringBuilder sb)
        {
            var ic = CultureInfo.InvariantCulture;
            if (StartStation != null)
                sb.Append(StartOnGround ? "g" : "s").Append(StartStationPid.ToString(ic)).Append('/')
                    .Append(StartStationGuid).Append('/').Append(StartUndockUT.ToString("R", ic));
            foreach (MissionTripStop stop in Stops)
                sb.Append(stop.OnGround ? ",g" : ",s").Append(stop.StationPid.ToString(ic)).Append('/')
                    .Append(stop.StationGuid).Append('/').Append(stop.DockUT.ToString("R", ic));
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append("start=").Append(Start);
            if (StartStation != null)
                sb.Append('(').Append(StartStationPid.ToString(ic)).Append(" undockUT=")
                    .Append(StartUndockUT.ToString("F2", ic)).Append(')');
            sb.Append(" stops=").Append(Stops.Count.ToString(ic)).Append(" [");
            for (int i = 0; i < Stops.Count; i++)
                sb.Append(i > 0 ? "; " : "").Append(Stops[i].StationPid.ToString(ic))
                    .Append(Stops[i].OnGround ? " ground " : " space ")
                    .Append(Stops[i].DockUT.ToString("F2", ic)).Append("..")
                    .Append(Stops[i].UndockUT.ToString("F2", ic))
                    .Append(" docks=").Append(Stops[i].Docks.ToString(ic));
            sb.Append("] destination=").Append(DestinationIndex.ToString(ic))
                .Append(" next=").Append(NextStationIndex.ToString(ic))
                .Append(" returnDockUT=").Append(ReturnDockUT.ToString("F2", ic))
                .Append(" problem=").Append(Problem ?? "none");
            return sb.ToString();
        }
    }
}
