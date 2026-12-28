using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Parsek.Tests
{
    /// <summary>Trips written by hand, and a tree whose trip cannot be read, so that a route's own
    /// stations (<see cref="Mission.KnownTrip"/>) time it.</summary>
    internal static class MissionTripTestSupport
    {
        /// <summary>A trip from an orbital station (<paramref name="startPid"/> 0 = from elsewhere).
        /// A stop with the start's pid is a return to it; every other stop is a station of its
        /// own.</summary>
        internal static MissionTrip Trip(uint startPid, double undockUT, params (uint Pid, double DockUT)[] stops)
        {
            var trip = new MissionTrip();
            if (startPid != 0)
            {
                trip.Start = MissionTripStart.Station;
                trip.StartStation = new MissionTripStation(startPid, null);
                trip.StartStationPid = startPid;
                trip.StartUndockUT = undockUT;
            }
            foreach (var (pid, dockUT) in stops)
                trip.Stops.Add(new MissionTripStop
                {
                    Station = startPid != 0 && pid == startPid ? trip.StartStation : new MissionTripStation(pid, null),
                    StationPid = pid,
                    DockUT = dockUT,
                });
            return trip;
        }

        /// <summary>The station the mission's launch is timed to while its recording cannot be
        /// read.</summary>
        internal static StationLockFocus KnownDestination(Mission mission)
            => TripTiming.Deciding(mission, null)?.DestinationFocus ?? StationLockFocus.None;

        /// <summary>Adds a dock with an unnamed vessel long after the flight: it changes no timing,
        /// and the reader cannot say what was docked with
        /// (<see cref="MissionTripReader.ProblemDockPartner"/>).</summary>
        internal static void MakeUnreadable(RecordingTree tree)
        {
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "unreadable-dock",
                Type = BranchPointType.Dock,
                UT = 1e12,
                ParentRecordingIds = new List<string> { tree.Recordings.Values.First(r => !r.IsDebris).RecordingId },
                ChildRecordingIds = new List<string>(),
            });
        }

        /// <summary>Every field of a value, to compare two loop units bit for bit. A recording, a tree
        /// and a live source are named, not walked. <paramref name="except"/>: fields and auto-properties left out.</summary>
        internal static string Describe(object value, params string[] except)
        {
            var sb = new StringBuilder();
            Append(sb, value, new HashSet<object>(), except.Concat(except.Select(e => "<" + e + ">k__BackingField")).ToArray());
            return sb.ToString();
        }

        private static void Append(StringBuilder sb, object o, HashSet<object> open, string[] except)
        {
            Type t = o?.GetType();
            if (o == null || t.IsPrimitive || t.IsEnum || o is string)
                sb.Append(o is double d ? d.ToString("R", CultureInfo.InvariantCulture)
                    : o is float f ? f.ToString("R", CultureInfo.InvariantCulture)
                    : Convert.ToString(o, CultureInfo.InvariantCulture));
            else if (o is Recording rec)
                sb.Append(rec.RecordingId);
            else if (o is Delegate || o is Mission || o is RecordingTree || o is IStationGeometrySource)
                sb.Append(t.Name);
            else if (!t.IsValueType && !open.Add(o))
                sb.Append('^');
            else
            {
                sb.Append(t.Name).Append('(');
                if (o is IEnumerable items)
                    foreach (object item in items)
                    {
                        Append(sb, item, open, except);
                        sb.Append(',');
                    }
                else
                    for (Type b = t; b != null && b != typeof(object); b = b.BaseType)
                        // By name: .NET may list the same type's fields in another order the next time it is asked.
                        foreach (FieldInfo field in b.GetFields(BindingFlags.Instance | BindingFlags.Public
                                     | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(x => x.Name, StringComparer.Ordinal))
                        {
                            if (except.Contains(field.Name))
                                continue;
                            sb.Append(field.Name).Append('=');
                            Append(sb, field.GetValue(o), open, except);
                            sb.Append(';');
                        }
                sb.Append(')');
                if (!t.IsValueType)
                    open.Remove(o);
            }
        }
    }
}
