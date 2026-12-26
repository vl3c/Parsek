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
            if (f.Stations.Count > 0)
            {
                f.WaitingRowId = PartBetweenStations(f, m, park.EndUT - 60.0);
                return m;
            }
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

        /// <summary>A kerbal who leaves the ship between two stations at <paramref name="ut"/> and is back in it
        /// <paramref name="seconds"/> later, beside it all the while.</summary>
        internal static Meeting Walk(ForgedFlight f, double ut, double seconds)
        {
            var m = new Meeting { ReleaseUT = ut, LeavesUT = ut, BackUT = ut + seconds, DockUT = ut + seconds, ParkStartUT = ut, LapSeconds = seconds };
            f.WaitingRowId = PartBetweenStations(f, m, m.DockUT);
            foreach (BranchPoint b in f.Tree.BranchPoints)
                if (b.Id == "bp-mate") b.Type = BranchPointType.EVA;
                else if (b.Id == "bp-dock") b.Type = BranchPointType.Board;
            foreach (Recording r in f.Committed.Where(r => r.VesselPersistentId == LanderPid && r.TerminalStateValue == TerminalState.Docked))
                r.TerminalStateValue = TerminalState.Boarded;
            return m;
        }

        /// <summary>How long the stay on the ground at <paramref name="stop"/> has to be, <paramref name="atLeast"/> or up to a
        /// lap more, for the ship to be there when the lander is back in its orbit.</summary>
        internal static double StayToMeet(Func<double, Stop[]> stops, int stop, double atLeast, Func<Stop[], ForgedFlight> forge)
        {
            double stay = atLeast;
            // In another orbit the lander goes on round the body meanwhile, so each step takes off only a part of what is left.
            int steps = stops(stay)[stop].Kind == StopKind.Ground ? 6 : 60;
            for (int n = 0; n < steps; n++)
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
            // To another orbit of the same body.
            bool stays = stops[stop].Kind == StopKind.Orbit && stops[stop].Body == body;
            if (stays)
                away = all.FindLastIndex(p => IsLap(p) && Math.Abs(p.Conic.PeR - all.Where(IsLap).Max(q => q.Body == body && q.Station == null ? q.Conic.PeR : 0.0)) < 1.0);
            park = all.Take(away).Last(IsLap);
            back = all.Skip(stays ? away + 1 : away).First(IsLap);
        }

        // The same in a flight that docks with stations too: only the ship's own rows change, from the release to the dock.
        private static string PartBetweenStations(ForgedFlight f, in Meeting m, double inOrbitUT)
        {
            double release = m.ReleaseUT, ut = m.DockUT;
            List<Recording> all = LandingCompanionTests.ShipRows(f);
            string launch = all.Last(r => r.StartUT <= release).RecordedVesselGuid;
            List<Recording> ship = all.Where(r => r.RecordedVesselGuid == launch).ToList();
            List<Recording> both = ship.Where(r => r.EndUT > ut + 0.5)
                .Select(r => LandingCompanionTests.From(r, ut, r.StartUT < release ? ForgeIds.Id(f.Tree.Id, 7300) : r.RecordingId)).ToList();
            // The row the ship leaves in and docks again in is cut in two: what comes at its end comes at the end of the second.
            Recording after = both.Find(r => !f.Tree.Recordings.ContainsKey(r.RecordingId));
            if (after != null)
                foreach (BranchPoint b in f.Tree.BranchPoints.Where(b => b.Id == after.ChildBranchPointId))
                    b.ParentRecordingIds[b.ParentRecordingIds.IndexOf(ship.Last(r => r.StartUT < release).RecordingId)] = after.RecordingId;
            var lander = new List<Recording>();
            foreach (Recording row in ship.Where(r => r.EndUT > release + 1.0 && r.StartUT < ut))
            {
                Recording r = LandingCompanionTests.From(row, release, ForgeIds.Id(f.Tree.Id, 7000 + lander.Count));
                if (r.EndUT > ut) LandingCompanionTests.Until(r, ut);
                r.VesselName = "Lander";
                r.VesselPersistentId = LanderPid;
                r.RecordedVesselGuid = ForgeIds.Id(f.Tree.Id, 7100);
                r.ChainId = ForgeIds.Id(f.Tree.Id, 7101);
                r.ChainIndex = lander.Count;
                r.ParentBranchPointId = r.ChildBranchPointId = null;
                lander.Add(r);
            }
            LandingCompanionTests.StayInOrbit(f, ship, inOrbitUT);
            Recording waiting = ship.Last(r => f.Tree.Recordings.ContainsKey(r.RecordingId));
            // Letting go ends the row of the two and starts one for each. A decoupler: with no parts on record an undock would not
            // say which half docked with the station before.
            Recording together = waiting;
            waiting = LandingCompanionTests.From(together, release, ForgeIds.Id(f.Tree.Id, 7200));
            waiting.ChainId = null;
            LandingCompanionTests.Until(together, release);
            LandingCompanionTests.Until(waiting, ut);
            Recording last = lander[lander.Count - 1];
            var parts = new BranchPoint { Id = "bp-mate", UT = release, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE" };
            parts.ParentRecordingIds.Add(together.RecordingId);
            parts.ChildRecordingIds.Add(waiting.RecordingId);
            parts.ChildRecordingIds.Add(lander[0].RecordingId);
            together.ChildBranchPointId = waiting.ParentBranchPointId = lander[0].ParentBranchPointId = parts.Id;
            var dock = new BranchPoint { Id = "bp-dock", UT = ut, Type = BranchPointType.Dock };
            dock.ParentRecordingIds.Add(waiting.RecordingId);
            dock.ParentRecordingIds.Add(last.RecordingId);
            dock.ChildRecordingIds.Add(both[0].RecordingId);
            last.TerminalStateValue = waiting.TerminalStateValue = TerminalState.Docked;
            last.TerminalPosition = waiting.TerminalPosition = null;
            waiting.ChildBranchPointId = last.ChildBranchPointId = both[0].ParentBranchPointId = dock.Id;
            for (int i = 0; i < both.Count; i++)
            {
                both[i].ChainId = ForgeIds.Id(f.Tree.Id, 7102);
                both[i].ChainIndex = i;
            }
            f.Tree.BranchPoints.Add(parts);
            f.Tree.BranchPoints.Add(dock);
            foreach (Recording r in lander.Prepend(waiting).Concat(both))
            {
                f.Tree.AddOrReplaceRecording(r);
                f.Committed.Add(r);
            }
            f.Tree.RebuildBackgroundMap();
            return waiting.RecordingId;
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
