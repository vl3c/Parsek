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

    /// <summary>One station stop of a trip: every dock in a row with one station.</summary>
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
        public int Docks = 1;
        public bool OnGround;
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
        /// <summary>The recorded undock from the start station, NaN when it never undocks.</summary>
        public double StartUndockUT = double.NaN;
        public readonly List<MissionTripStop> Stops = new List<MissionTripStop>();
        /// <summary>Why part of the trip could not be read, null when all of it was. A trip with a
        /// problem may miss a station and must not decide a launch.</summary>
        public string Problem;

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

        /// <summary>The first dock back at the start station after the destination, NaN without
        /// one.</summary>
        public double ReturnDockUT
        {
            get
            {
                int d = DestinationIndex;
                if (d < 0 || StartStation == null)
                    return double.NaN;
                for (int i = d + 1; i < Stops.Count; i++)
                    if (!Stops[i].OnGround && ReferenceEquals(Stops[i].Station, StartStation))
                        return Stops[i].DockUT;
                return double.NaN;
            }
        }

        private int NextInSpace(int from, MissionTripStation not)
        {
            for (int i = from; i < Stops.Count; i++)
                if (!Stops[i].OnGround && !ReferenceEquals(Stops[i].Station, StartStation)
                    && !ReferenceEquals(Stops[i].Station, not))
                    return i;
            return -1;
        }

        /// <summary>
        /// How this trip differs from the stations a supply route filled in on its backing mission,
        /// null when they agree. A route knows its stops from the cargo it moved, a trip from the
        /// recorded docks alone. The next station is compared only when the route names one.
        /// </summary>
        internal string DifferenceFromRoute(Mission mission)
        {
            var ic = CultureInfo.InvariantCulture;
            bool routeStart = StationOriginLock.HasOriginStation(mission);
            bool tripStart = StartStation != null && !StartOnGround;
            if (routeStart != tripStart
                || (routeStart && (!StartStation.Is(mission.RouteOriginStationPid, mission.RouteOriginStationGuid)
                    || !SameUT(StartUndockUT, mission.RouteOriginUndockUT))))
                return $"start route={mission.RouteOriginStationPid.ToString(ic)}@{mission.RouteOriginUndockUT.ToString("F2", ic)}";
            StationLockFocus focus = StationPhaseLock.RouteFocusFor(mission);
            MissionTripStop destination = DestinationIndex >= 0 ? Stops[DestinationIndex] : null;
            if (focus.IsSet != (destination != null) || (focus.IsSet && !SameStop(destination, focus)))
                return $"destination route={focus.StationPid.ToString(ic)}@{focus.DockUT.ToString("F2", ic)}";
            if (!SameUT(ReturnDockUT, mission.RouteReturnDockUT))
                return $"return dock route={mission.RouteReturnDockUT.ToString("F2", ic)}";
            StationLockFocus next = mission.RouteNextStation;
            if (next.IsSet && (NextStationIndex < 0 || !SameStop(Stops[NextStationIndex], next)))
                return $"next station route={next.StationPid.ToString(ic)}@{next.DockUT.ToString("F2", ic)}";
            return null;
        }

        private static bool SameStop(MissionTripStop stop, in StationLockFocus focus)
        {
            return stop.Station.Is(focus.StationPid, focus.StationGuid) && SameUT(stop.DockUT, focus.DockUT);
        }

        private static bool SameUT(double a, double b)
        {
            return (double.IsNaN(a) && double.IsNaN(b)) || Math.Abs(a - b) <= StationOriginLock.UndockMatchSeconds;
        }

        /// <summary>The one line a loop-unit build writes about its trip.</summary>
        internal static string FormatLine(Mission mission, MissionTrip trip)
        {
            string line = $"Mission trip: mission='{mission.Name}' tree={mission.TreeId} " + (trip?.ToString() ?? "none");
            if (trip == null || !StationLoopCancel.IsRouteBackingMissionId(mission.Id))
                return line;
            string difference = trip.DifferenceFromRoute(mission);
            return line + (difference == null ? " route=same" : " route=differs: " + difference);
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
