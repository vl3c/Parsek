using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Makes a forged flight of one ship one of two: it lets a lander go in the orbit before a stop, waits there, and docks with
    /// it in the same orbit after the stop. The lander flies what the one ship flew; what comes after the dock the two fly
    /// together. A tug is the same thing with another moon for the ground.
    /// </summary>
    internal static class MotherShip
    {
        internal const uint LanderPid = 77001;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>When the two part and meet, and between which times the lander is off the orbit they share.</summary>
        internal struct Meeting
        {
            internal double ReleaseUT, LeavesUT, BackUT, DockUT, ParkStartUT, LapSeconds;
            /// <summary>How far one is ahead of the other at the dock, metres along the orbit: the stay on the ground is chosen for
            /// it. Beside it is how far apart they are in all: the lander lifts off due east, not into the plane of its ship.</summary>
            internal double Along, Apart;
        }

        /// <summary>The ship waits in the last orbit of its body before <paramref name="stop"/> (an index of
        /// <paramref name="stops"/>), and is let go <paramref name="releaseShare"/> of the way through it.</summary>
        internal static Meeting Part(ForgedFlight f, Stop[] stops, int stop, double releaseShare)
        {
            Orbits(f, stops, stop, out FlightForge.Piece park, out FlightForge.Piece back);
            var m = new Meeting
            {
                ReleaseUT = park.StartUT + releaseShare * (park.EndUT - park.StartUT), LeavesUT = park.EndUT, BackUT = back.StartUT,
                ParkStartUT = park.StartUT, LapSeconds = park.Conic.Period,
                DockUT = 0.5 * (back.StartUT + back.EndUT),
            };
            m.Along = Math.Abs(Ahead(park, back, m.DockUT)) * park.Conic.Pos(m.DockUT).magnitude;
            m.Apart = (park.Conic.Pos(m.DockUT) - back.Conic.Pos(m.DockUT)).magnitude;
            List<Recording> ship = LandingCompanionTests.ShipRows(f);
            List<Recording> lander = LandingCompanionTests.LetGo(f, m.ReleaseUT);
            LandingCompanionTests.StayInOrbit(f, ship, park.EndUT - 60.0);
            Recording waiting = ship.Last(r => f.Tree.Recordings.ContainsKey(r.RecordingId));
            LandingCompanionTests.Until(waiting, m.DockUT);
            DockAndFlyOn(f, waiting, lander, m.DockUT);
            Settle(f);
            f.WaitingRowId = waiting.RecordingId;
            return m;
        }

        /// <summary>How long the stay on the ground at <paramref name="stop"/> has to be, <paramref name="atLeast"/> or up to a
        /// lap more, for the ship to be there when the lander is back in its orbit.</summary>
        internal static double StayToMeet(Func<double, Stop[]> stops, int stop, double atLeast, Func<Stop[], ForgedFlight> forge)
        {
            double stay = atLeast;
            for (int n = 0; n < 6; n++)
            {
                Stop[] asked = stops(stay);
                Orbits(forge(asked), asked, stop, out FlightForge.Piece park, out FlightForge.Piece back);
                double ut = 0.5 * (back.StartUT + back.EndUT);
                double ahead = Ahead(park, back, ut) / (2 * Math.PI);
                if (Math.Abs(ahead) < 1e-6) break;
                // A lander that lifts off later is further behind.
                stay += (ahead < -0.01 && n == 0 ? ahead + 1.0 : ahead) * back.Conic.Period;
            }
            return stay;
        }

        // The angle the lander is ahead of the ship, seen in the plane of the ship's orbit, -180 to 180 degrees in radians.
        private static double Ahead(FlightForge.Piece park, FlightForge.Piece back, double ut)
        {
            Vector3d ship = park.Conic.Pos(ut), lander = back.Conic.Pos(ut), onwards = Vector3d.Cross(park.Conic.W, ship);
            return Math.Atan2(Vector3d.Dot(lander, onwards) / onwards.magnitude, Vector3d.Dot(lander, ship) / ship.magnitude);
        }

        // The orbit the lander leaves for the stop and the one it is in when it is back, a lap long at least.
        private static void Orbits(ForgedFlight f, Stop[] stops, int stop, out FlightForge.Piece park, out FlightForge.Piece back)
        {
            string body = stops[stop - 1].Body;
            List<FlightForge.Piece> all = f.Pieces.ToList();
            bool IsLap(FlightForge.Piece p) => p.Body == body && p.Kind == FlightForge.PieceKind.Coast && p.Conic.Period > 0.0
                && p.EndUT - p.StartUT > 0.99 * p.Conic.Period;
            int away = stops[stop].Kind == StopKind.Ground
                ? all.FindLastIndex(p => p.Kind == FlightForge.PieceKind.Ground && p.Body == body)
                : all.FindIndex(all.FindIndex(IsLap), p => p.Body == stops[stop].Body);
            park = all.Take(away).Last(IsLap);
            back = all.Skip(away).First(IsLap);
        }

        // What the lander flies after the dock the two fly together, in rows that go on from the dock.
        private static void DockAndFlyOn(ForgedFlight f, Recording ship, List<Recording> lander, double ut)
        {
            var dock = new BranchPoint { Id = "bp-dock", UT = ut, Type = BranchPointType.Dock };
            int n = 0;
            foreach (Recording r in lander.Where(r => r.EndUT > ut + 0.5).ToList())
            {
                Recording both = LandingCompanionTests.From(r, ut, "both-" + n.ToString(IC));
                both.VesselName = ship.VesselName;
                both.VesselPersistentId = ship.VesselPersistentId;
                both.RecordedVesselGuid = ship.RecordedVesselGuid;
                both.ChainId = "both-chain";
                both.ChainIndex = n;
                both.ParentBranchPointId = both.ChildBranchPointId = null;
                if (n++ == 0)
                {
                    dock.ChildRecordingIds.Add(both.RecordingId);
                    both.ParentBranchPointId = dock.Id;
                }
                f.Tree.AddOrReplaceRecording(both);
                f.Committed.Add(both);
            }
            foreach (Recording r in lander.Where(r => r.StartUT >= ut).ToList())
                LandingCompanionTests.Drop(f, r);
            Recording last = lander.Last(r => r.StartUT < ut);
            LandingCompanionTests.Until(last, ut);
            last.TerminalStateValue = ship.TerminalStateValue = TerminalState.Docked;
            last.TerminalPosition = ship.TerminalPosition = null;
            dock.ParentRecordingIds.Add(ship.RecordingId);
            dock.ParentRecordingIds.Add(last.RecordingId);
            f.Tree.BranchPoints.Add(dock);
            ship.ChildBranchPointId = last.ChildBranchPointId = dock.Id;
        }

        // Ids a save can hold, the same in every run.
        private static void Settle(ForgedFlight f)
        {
            var to = new Dictionary<string, string>();
            string New(string id) => id != null && to.TryGetValue(id, out string n) ? n : id;
            foreach (Recording r in f.Committed)
            {
                if (r.RecordingId.StartsWith("mate-", StringComparison.Ordinal) || r.RecordingId.StartsWith("both-", StringComparison.Ordinal))
                    to[r.RecordingId] = ForgeIds.Id(f.Tree.Id, 7000 + to.Count);
                if (r.VesselPersistentId == LandingCompanionTests.MatePid)
                {
                    r.VesselPersistentId = LanderPid;
                    r.VesselName = "Lander";
                    r.RecordedVesselGuid = ForgeIds.Id(f.Tree.Id, 7100);
                }
            }
            to["mate-chain"] = ForgeIds.Id(f.Tree.Id, 7101);
            to["both-chain"] = ForgeIds.Id(f.Tree.Id, 7102);
            foreach (Recording r in f.Committed)
            {
                r.RecordingId = New(r.RecordingId);
                r.ChainId = New(r.ChainId);
            }
            foreach (BranchPoint b in f.Tree.BranchPoints)
            {
                b.ParentRecordingIds = b.ParentRecordingIds.Select(New).ToList();
                b.ChildRecordingIds = b.ChildRecordingIds.Select(New).ToList();
            }
            f.Tree.Recordings.Clear();
            foreach (Recording r in f.Committed) f.Tree.Recordings.Add(r.RecordingId, r);
            f.Tree.RebuildBackgroundMap();
        }
    }
}
