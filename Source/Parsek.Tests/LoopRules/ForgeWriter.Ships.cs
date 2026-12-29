using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    using Piece = FlightForge.Piece;

    /// <summary>One ship of a forged flight of several: what it flies, and the stretches of it that are on record.</summary>
    internal sealed class ForgedShip
    {
        internal string Name;
        internal uint Pid;
        /// <summary>From where the ship comes off the one before it, for the first ship from the ground.</summary>
        internal readonly List<Piece> Pieces = new List<Piece>();
        /// <summary>A new row begins wherever the player went to another ship and came back; between two rows nothing is on
        /// record.</summary>
        internal (double From, double To)[] Rows;
        /// <summary>The id of its first row.</summary>
        internal string HeadId;

        internal double ReleaseUT => Pieces[0].StartUT;
    }

    internal sealed partial class ForgeWriter
    {
        internal const uint ProbePid = 2710513000u;
        // The probes of one flight are numbered up from that one.
        internal static bool IsProbe(Recording r) => r.VesselPersistentId >= ProbePid && r.VesselPersistentId < ProbePid + 100u;
        // Two ships that undock in orbit are sampled while they are near each other, then on rails.
        private const double NearSeconds = 60.0;
        private int probes;

        // The coasts the ship undocks a probe in, cut there.
        private static List<Piece> CutAt(List<Piece> pieces, List<double> probesAt)
        {
            if (probesAt == null || probesAt.Count == 0) return pieces;
            var cut = new List<Piece>(pieces);
            foreach (double ut in probesAt)
            {
                int i = cut.FindIndex(p => p.Kind == FlightForge.PieceKind.Coast && p.StartUT < ut && ut + NearSeconds < p.EndUT);
                if (i < 0) throw new System.InvalidOperationException("no coast to leave a probe in");
                Piece p = cut[i];
                cut[i] = new Piece { Kind = p.Kind, Body = p.Body, Conic = p.Conic, StartUT = p.StartUT, EndUT = ut, BurnAtStart = p.BurnAtStart };
                cut.Insert(i + 1, new Piece { Kind = p.Kind, Body = p.Body, Conic = p.Conic, StartUT = ut, EndUT = p.EndUT });
            }
            return cut;
        }

        /// <summary>The ship undocks a probe at the start of a coast, as the recorder writes it: the row of the two ends, and one
        /// for each begins. The probe goes on along the orbit until the flight ends. Gives the ship's new row.</summary>
        private Recording LeaveAProbe(Recording both, Piece coast, double endUT)
        {
            BranchPoint undock = Branch(BranchPointType.Undock, coast.StartUT);
            undock.SplitCause = "UNDOCK";
            both.EndpointPhase = RecordingEndpointPhase.OrbitSegment;
            both.EndpointBodyName = coast.Body;
            Recording ship = Row(both.VesselName, both.VesselPersistentId, both.RecordedVesselGuid, coast);
            Join(undock, both, ship);
            Recording probe = Row("Probe", ProbePid + (uint)probes, Id(id, 3000 + probes), coast);
            probes++;
            Join(undock, null, probe);
            double apart = coast.StartUT + NearSeconds;
            // The ship is written against the ship it undocked from, as after a station.
            Beside(ship, probe.RecordingId, 0u, new ForgedStation { Body = coast.Body, Conic = coast.Conic, At = coast.Conic.Pos }, coast.StartUT, apart, coast.Conic.Pos);
            Samples(probe, coast.Body, coast.StartUT, apart, coast.Conic.Pos, false);
            Coast(probe, coast, apart, endUT);
            EndInOrbit(probe, new Piece { Body = coast.Body, Conic = coast.Conic, EndUT = endUT });
            return ship;
        }

        /// <summary>
        /// Writes ships that one carrier lets go, as the recorder writes a player who goes from one to the next: a joint break
        /// that the carrier flies on past, a launch id of its own for every ship, and a row that ends when the player leaves and
        /// goes on in a new one, joined by a vessel switch, when they are back.
        /// </summary>
        internal static ForgedFlight WriteShips(LoopWorld world, ForgeSky sky, string name, string key, ForgedShip carrier,
            List<ForgedShip> letGo, List<ForgedEvent> events)
        {
            var w = new ForgeWriter(world, sky, Id(key, 0));
            w.tree.TreeName = name;
            List<Recording> main = w.ShipRows(carrier, 0);
            w.tree.RootRecordingId = carrier.HeadId;
            main[0].StartSituation = "Prelaunch";
            main[0].LaunchSiteName = "Launch Pad";
            for (int k = 0; k < letGo.Count; k++)
            {
                ForgedShip ship = letGo[k];
                int at = Enumerable.Range(0, main.Count).Last(i => carrier.Rows[i].From <= ship.ReleaseUT);
                List<Recording> rows = w.ShipRows(ship, k + 1);
                BranchPoint off = w.Branch(BranchPointType.JointBreak, ship.ReleaseUT);
                off.SplitCause = "DECOUPLE";
                off.DecouplerPartId = carrier.Pid + 200u + (uint)k;
                off.CoalesceWindow = 0.5;
                off.ParentContinues = true;
                off.ParentRecordingIds.Add(main[at].RecordingId);
                off.ChildRecordingIds.Add(rows[0].RecordingId);
                rows[0].ParentBranchPointId = off.Id;
                rows[0].ParentAnchorRecordingId = main[at].RecordingId;
                if (at == main.Count - 1) main[at].ChildBranchPointId = off.Id;
            }
            return new ForgedFlight(w.tree, w.Commit(), new List<ForgedStation>(), events, carrier.Pieces, sky)
                { Name = name, OtherShipsEndUT = letGo.Max(s => s.Rows[s.Rows.Length - 1].To) };
        }

        private List<Recording> ShipRows(ForgedShip ship, int salt)
        {
            var made = new List<Recording>();
            foreach ((double from, double to) in ship.Rows)
            {
                var pieces = new List<Piece>();
                foreach (Piece p in ship.Pieces.Where(x => x.EndUT > from && x.StartUT < to))
                    pieces.Add(new Piece
                    {
                        Kind = p.Kind, Body = p.Body, Conic = p.Conic, Path = p.Path, Lat = p.Lat, Lon = p.Lon, Alt = p.Alt,
                        StartUT = System.Math.Max(from, p.StartUT), EndUT = System.Math.Min(to, p.EndUT),
                        BurnAtStart = p.StartUT > from ? p.BurnAtStart : 0.0,
                    });
                Recording r = Row(ship.Name, ship.Pid, Id(id, 1000 + salt), pieces[0]);
                for (int i = 0; i < pieces.Count; i++) Write(r, pieces, i);
                EndInOrbit(r, pieces[pieces.Count - 1]);
                if (made.Count > 0) Join(Branch(BranchPointType.VesselSwitchContinuation, from), made[made.Count - 1], r);
                made.Add(r);
            }
            ship.HeadId = made[0].RecordingId;
            return made;
        }
    }
}
