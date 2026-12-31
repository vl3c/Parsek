using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>A second wait of the clock of a flight to another planet, docked at the station its arrival is timed to
    /// (<see cref="GhostPlaybackLogic.SecondWaitAtTarget"/>): for a moon or a second station
    /// (<see cref="OrbitWaitArrivalAim"/>), or for the planet's own ground (<see cref="GroundWaitArrivalAim"/>).</summary>
    internal interface IDockedWait
    {
        /// <summary>The recorded instant the ship leaves the station at.</summary>
        double LeaveUT { get; }
        /// <summary>The recording of the docked pair then.</summary>
        string ShipRecordingId { get; }
        /// <summary>The orbit of a stay that was recorded in samples alone; else null.</summary>
        OrbitSegment? StayOrbit { get; }
        /// <summary>How fast the pair's orbit is read while the clock waits, as a share of its own speed.</summary>
        double ReadShare { get; }
        /// <summary>The most any window waits.</summary>
        double LongestWaitSeconds { get; }
        /// <summary>The wait of a window that comes in turned by <paramref name="pathDeg"/>; 0 for one that is not turned.</summary>
        double WaitSeconds(double arrivalShiftSeconds, double pathDeg);
        /// <summary>The window does not have in place what else it waits for.</summary>
        bool MissesThePlace(double arrivalShiftSeconds, double pathDeg);
    }

    /// <summary>What a flight that waits docked at a station does at the end of its stay there. Pure.</summary>
    internal sealed class DockedStay
    {
        /// <summary>The docked pair.</summary>
        internal uint Ship;
        internal string RecordingId;
        /// <summary>The orbit the pair is on when it leaves, up to that instant.</summary>
        internal OrbitSegment Last;
        /// <summary>The same for the whole stay, when it was recorded in samples alone; else null.</summary>
        internal OrbitSegment? StayOrbit;

        internal double LeaveUT => Last.endUT;

        // Longer than the clock stands before the end of the stay, with the station's last approach behind it.
        private const double ShortestStaySeconds = 5.0;

        /// <summary>The instant the clock stands at when a ship leaves its orbit at <paramref name="leaveUT"/>.</summary>
        internal static double StandAt(double leaveUT) => leaveUT - GhostPlaybackLogic.AimedArrivalStandSeconds;

        /// <summary>
        /// The end of the stay round <paramref name="planet"/> between the two instants. A stay with no orbit of its own is
        /// flown on the station's, <paramref name="stationOrbit"/> at the recorded times. Null with
        /// <paramref name="reason"/> when another part of the flight is drawn round that planet, or on
        /// <paramref name="goesOnTo"/> (null for none), when the ship leaves: it would have to go on with a wait of its own
        /// behind it. <paramref name="isThereToo"/>: the other bodies that holds for, null for none. Pure.
        /// </summary>
        internal static DockedStay TryRead(
            IReadOnlyList<MoonTrip.Piece> pieces, double dockUT, double undockUT, in OrbitSegment stationOrbit,
            string planet, string goesOnTo, out string reason, Func<string, bool> isThereToo = null)
        {
            double leaveUT = double.NaN;
            uint ship = 0;
            OrbitSegment last = default;
            foreach (MoonTrip.Piece piece in pieces)
                foreach (OrbitSegment o in piece.Recording?.OrbitSegments ?? new List<OrbitSegment>())
                {
                    double endUT = Math.Min(Math.Min(o.endUT, piece.ToUT), undockUT);
                    if (piece.Recording.IsDebris || o.isPredicted || !string.Equals(o.bodyName, planet, StringComparison.Ordinal)
                        || !(endUT - Math.Max(Math.Max(o.startUT, piece.FromUT), dockUT) > ShortestStaySeconds) || endUT <= leaveUT)
                        continue;
                    leaveUT = endUT;
                    ship = piece.Recording.VesselPersistentId;
                    last = o;
                }
            OrbitSegment? stay = null;
            if (double.IsNaN(leaveUT))
            {
                leaveUT = undockUT;
                last = stationOrbit;
                Recording pair = null;
                foreach (MoonTrip.Piece piece in pieces)
                    if (piece.Recording is Recording r && !r.IsDebris && Math.Max(piece.FromUT, r.StartUT) < StandAt(leaveUT)
                        && Math.Min(piece.ToUT, r.EndUT) > StandAt(leaveUT))
                        pair = pair ?? r;
                ship = pair?.VesselPersistentId ?? 0u;
                if (pair != null && undockUT - Math.Max(dockUT, pair.StartUT) > ShortestStaySeconds)
                {
                    last.startUT = Math.Max(dockUT, pair.StartUT);
                    last.endUT = undockUT;
                    stay = last;
                }
            }
            last.endUT = leaveUT;
            // What is round another planet or the Sun then stands with the clock, as it does through a wait at the edge.
            Recording there = OnlyOneThere(
                pieces.Where(p => !(StructureLocationFormatter.BodyAtUT(p.Recording, StandAt(leaveUT)) is string at) || at == planet || at == goesOnTo || isThereToo?.Invoke(at) == true).ToList(),
                ship, true, leaveUT, out reason);
            if (reason == null && (there == null || (stay == null && !GhostPlaybackLogic.MemberFliesOrbitAt(there, StandAt(leaveUT)))))
                reason = "the docked ship is not on an orbit before it leaves the station";
            return reason != null ? null : new DockedStay { Ship = ship, RecordingId = there.RecordingId, Last = last, StayOrbit = stay };
        }

        /// <summary>The recording of <paramref name="ship"/> that is drawn from the instant the clock stands up to where the
        /// ship leaves, null for none. A <paramref name="reason"/> when something else is drawn then.</summary>
        internal static Recording OnlyOneThere(
            IReadOnlyList<MoonTrip.Piece> pieces, uint ship, bool undocks, double leaveUT, out string reason)
        {
            reason = null;
            double standUT = StandAt(leaveUT);
            Recording there = null;
            foreach (MoonTrip.Piece piece in pieces)
            {
                Recording rec = piece.Recording;
                if (rec == null || !(Math.Max(piece.FromUT, rec.StartUT) <= leaveUT)
                    || !(Math.Min(piece.ToUT, rec.EndUT) > standUT) || ReferenceEquals(rec, there))
                    continue;
                // The next recording of the ship itself starts where it leaves; of a docked pair, that of both.
                if ((undocks || rec.VesselPersistentId == ship) && Math.Max(piece.FromUT, rec.StartUT) > standUT)
                    continue;
                if (there != null || rec.VesselPersistentId != ship || !(Math.Max(piece.FromUT, rec.StartUT) < standUT))
                {
                    reason = "something else of the flight is in that orbit too";
                    return null;
                }
                there = rec;
            }
            return there;
        }
    }

    // A window's answer is looked up for every drawn ghost on every frame, so the pair (how late it arrives, how far it is
    // turned) hashes without a box.
    internal sealed class WindowTurnComparer : IEqualityComparer<KeyValuePair<double, double>>
    {
        public bool Equals(KeyValuePair<double, double> a, KeyValuePair<double, double> b)
            => a.Key.Equals(b.Key) && a.Value.Equals(b.Value);

        public int GetHashCode(KeyValuePair<double, double> p)
            => unchecked(p.Key.GetHashCode() * 397 ^ p.Value.GetHashCode());
    }
}
