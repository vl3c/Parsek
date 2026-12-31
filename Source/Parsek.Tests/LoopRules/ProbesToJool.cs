using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    using Piece = FlightForge.Piece;
    using PieceKind = FlightForge.PieceKind;

    /// <summary>
    /// One carrier that lets probes go round the Sun, each to a close pass by another moon of Jool: the orbits, the times and
    /// the holes in the record are those of a flight a player flew, the ships are made up. The carrier goes from the pad past
    /// Kerbin's edge and burns 2.5 km/s round the Sun there; the probes come off it within ten months, burn a little at once
    /// and again near the top of their orbit, and reach Jool one and a half turns later. Only the burns are solved
    /// anew, so that every part meets the next.
    /// </summary>
    internal sealed class ProbesToJool
    {
        internal const string All = "carrier-four-probes-jool-moons";

        /// <summary>The numbers of one probe, as flown. Orbits are semi-major axis, eccentricity, inclination, longitude of the
        /// node, argument of the lowest point (degrees), mean anomaly (radians) and its time.</summary>
        private sealed class Probe
        {
            internal string Name, Moon;
            internal double ReleaseUT, FirstBurnUT;
            internal double[] AfterFirstBurn;
            /// <summary>When it is lowest over the moon, and its way past Jool until then.</summary>
            internal double PassUT;
            internal double[] PastJool;
            /// <summary>When it corrects its way in Jool's space, for how low a pass and on what tilt; 0 when it does not.</summary>
            internal double JoolBurnUT, PassRadius, PassIncDeg;
            internal double[] Rows;
        }

        private static readonly double[] KerbinOrbit = { 81539241.827073708, 0.99163970303658777, 0.66531258516871994, 322.26597364765081, 252.44207372460536, 0.00023952432738721247, 149690724.93752891 };
        private static readonly double[] CarrierOrbit = { 39798512843.100014, 0.65875506047466081, 0.39666629974728024, 284.45129444054277, 0.67880728418811864, 6.2828331901613206, 149934451.62280694 };
        private const double CarrierBurnUT = 149934350.0, SecondBurnUT = 158257100.0;
        // After the pass the record goes on for a while in Jool's space.
        private const double AfterThePass = 60000.0;

        // The rows are start and end by turns; the last one ends after the pass.
        private static readonly double[] CarrierRows = { 150135123.774, 150421998.564, 150422143.404, 150423676.094, 150423699.674 };

        private static readonly Probe[] Probes =
        {
            new Probe
            {
                Name = "Laythe Probe", Moon = "Laythe", ReleaseUT = 150135113.874, FirstBurnUT = 150423500.0,
                AfterFirstBurn = new[] { 40474772734.516968, 0.66439713458106, 0.3973237226396456, 284.46910058335334, 0.78272145737977472, 0.064059741581354426, 150421998.50395942 },
                PassUT = 223082200.0, JoolBurnUT = 222173440.0, PassRadius = 552000.0, PassIncDeg = 147.133,
                PastJool = new[] { -84560329.857246667, 1.320452122440446, 176.24934913266543, 196.96691072109823, 153.76461325881851, -26.197787190127006, 221870159.0162859 },
                Rows = new[] { 150421998.524, 150425106.087, 158254985.643, 158254985.683 },
            },
            new Probe
            {
                Name = "Pol Probe", Moon = "Pol", ReleaseUT = 150422017.664, FirstBurnUT = 150422080.0,
                AfterFirstBurn = new[] { 40467852670.0885, 0.66434366632674957, 0.39721591212448043, 284.49186775588362, 0.75693703616803076, 0.064098064326413393, 150422120.06402463 },
                PassUT = 223047488.752,
                PastJool = new[] { -84489681.469176859, 1.0076315164029142, 27.560858476657362, 3.9471563968511418, 350.87540785951455, -5.6684259663893695, 222851200.87132868 },
                Rows = new[] { 150422132.264, 158256119.106, 158256968.968, 221902615.859 },
            },
            new Probe
            {
                Name = "Bop Probe", Moon = "Bop", ReleaseUT = 150422130.764, FirstBurnUT = 150423600.0,
                AfterFirstBurn = new[] { 40477372808.278267, 0.66442018310860329, 0.39708406787520489, 284.48318596809128, 0.76894152057535459, 0.0642665963027855, 150423635.89428526 },
                PassUT = 223103396.011,
                PastJool = new[] { -84153644.760464236, 1.579790161908522, 163.53548965066545, 185.49110521202002, 132.47555997461112, 0.757962663183428, 223102968.97031912 },
                Rows = new[] { 150422133.544, 150422133.604, 150423635.894, 158255305.704, 158255995.066, 221902491.259 },
            },
            new Probe
            {
                Name = "Vall Probe", Moon = "Vall", ReleaseUT = 150423689.794, FirstBurnUT = 150425005.0,
                AfterFirstBurn = new[] { 40469789631.859291, 0.66435612296672941, 0.3969099866531568, 284.47184213673881, 0.78081047151495808, 0.064469210435156354, 150425026.02723429 },
                PassUT = 223072872.618,
                PastJool = new[] { -84254362.991327673, 1.2244915466939577, 179.03088482177498, 283.83635498171179, 246.27427632966689, -0.24393433156495925, 223071501.43739504 },
                Rows = new[] { 150425026.027, 158254985.683, 158254986.683, 221915761.022 },
            },
        };

        /// <summary>The flights: one probe and the carrier, or all four.</summary>
        internal static readonly string[] Names = Probes.Select(p => NameOf(p)).Concat(new[] { All }).ToArray();

        private static string NameOf(Probe p) => "carrier-probe-" + p.Moon.ToLowerInvariant();

        internal readonly ForgedFlight Flight;
        internal readonly ForgedShip Carrier;
        /// <summary>The probes in the order they are let go.</summary>
        internal readonly List<ForgedShip> LetGo = new List<ForgedShip>();
        /// <summary>Which moon each goes to and when it is lowest there.</summary>
        internal readonly Dictionary<ForgedShip, (string Moon, double UT)> Passes = new Dictionary<ForgedShip, (string, double)>();
        internal readonly ForgeSky Sky;

        internal static string TreeId(string name) => ForgeIds.Id("probes-to-jool|" + name, 0);

        internal static ForgedFlight Make(LoopWorld world, string name) => new ProbesToJool(world, name).Flight;

        internal ProbesToJool(LoopWorld world, string name)
        {
            Sky = new ForgeSky(world);
            var events = new List<ForgedEvent>();
            Carrier = new ForgedShip { Name = "Probe Carrier", Pid = ForgeWriter.ShipPid };
            Fly(events);
            foreach (Probe p in Probes.Where(p => name == All || name == NameOf(p)))
                LetGo.Add(Fly(p));
            if (LetGo.Count == 0) throw new ArgumentException("no such flight: " + name);
            Carrier.Rows = Spans(Carrier.Pieces[0].StartUT, CarrierRows);
            Flight = ForgeWriter.WriteShips(world, Sky, name, "probes-to-jool|" + name, Carrier, LetGo, events);
        }

        /// <summary>A carrier on its own last half turn to Vall that lets the Pol probe go there, at <paramref name="releaseUT"/>: soon after, a
        /// launch that takes longer has its clock wait. The probe burns so long after it left.</summary>
        internal static ForgedFlight LetGoLate(LoopWorld world, double releaseUT, double burnsAfterSeconds)
        {
            ProbesToJool vall = new ProbesToJool(world, "carrier-probe-vall"), pol = new ProbesToJool(world, "carrier-probe-pol");
            List<Piece> way = vall.WayOf(vall.LetGo[0]).Pieces.ToList(), to = pol.LetGo[0].Pieces;
            var carrier = new ForgedShip { Name = "Carrier", Pid = ForgeWriter.ShipPid };
            carrier.Pieces.AddRange(way);
            carrier.Rows = new[] { (way[0].StartUT, releaseUT + 0.5), (releaseUT + 0.5, way[way.Count - 1].EndUT) };
            ForgeConic on = way.Last(x => x.StartUT <= releaseUT).Conic;
            int jool = to.FindIndex(x => x.Body == "Jool");
            double edge = to[jool].StartUT, burn = releaseUT + burnsAfterSeconds;
            if (!ForgeSky.TryAim(on.Mu, on.Pos(burn), on.Vel(burn), burn, to[jool - 1].Conic.Pos(edge), edge, 40, true, out ForgeConic aimed))
                throw new InvalidOperationException("the burn does not lead to Jool");
            var probe = new ForgedShip { Name = "Probe", Pid = ForgeWriter.ShipPid + 1 };
            probe.Pieces.Add(Coast("Sun", on, releaseUT, burn));
            probe.Pieces.Add(Coast("Sun", aimed, burn, edge, (aimed.Vel(burn) - on.Vel(burn)).magnitude));
            probe.Pieces.AddRange(to.Skip(jool));
            probe.Rows = new[] { (releaseUT, to[to.Count - 1].EndUT) };
            return ForgeWriter.WriteShips(world, pol.Sky, "let-go-late", "let-go-late|" + releaseUT, carrier, new List<ForgedShip> { probe }, new List<ForgedEvent>());
        }

        /// <summary>A carrier that lets the Pol probe go on the way to Jool and stays round the Sun. The probe burns so long after it left, each
        /// time so much of what still misses Jool. The carrier's last orbit is flown with <paramref name="speed"/> of the speed that leads there.</summary>
        internal static ForgedFlight LetGoOnTheWay(LoopWorld world, double releaseUT, double speed, params (double After, double Share)[] burns)
        {
            ProbesToJool vall = new ProbesToJool(world, "carrier-probe-vall"), pol = new ProbesToJool(world, "carrier-probe-pol");
            List<Piece> way = vall.WayOf(vall.LetGo[0]).Pieces.Where(x => x.StartUT < releaseUT).ToList(), to = pol.LetGo[0].Pieces;
            Piece last = way[way.Count - 1];
            Vector3d leads = last.Conic.Vel(last.StartUT);
            last.Conic = ForgeConic.FromState(last.Conic.Mu, last.Conic.Pos(last.StartUT), leads * speed, last.StartUT);
            last.BurnAtStart += leads.magnitude * Math.Abs(1.0 - speed);
            last.EndUT = releaseUT + 10.0;
            var carrier = new ForgedShip { Name = "Carrier", Pid = ForgeWriter.ShipPid, Rows = new[] { (way[0].StartUT, last.EndUT) } };
            carrier.Pieces.AddRange(way);
            var probe = new ForgedShip { Name = "Probe", Pid = ForgeWriter.ShipPid + 1, Rows = new[] { (releaseUT, to[to.Count - 1].EndUT) } };
            ForgeConic on = last.Conic;
            int jool = to.FindIndex(x => x.Body == "Jool");
            double edge = to[jool].StartUT, since = releaseUT, burned = 0.0;
            foreach ((double after, double share) in burns)
            {
                double burn = releaseUT + after;
                if (!ForgeSky.TryAim(on.Mu, on.Pos(burn), on.Vel(burn), burn, to[jool - 1].Conic.Pos(edge), edge, 60, true, out ForgeConic aimed))
                    throw new InvalidOperationException("the burn does not lead to Jool");
                Vector3d gains = share * (aimed.Vel(burn) - on.Vel(burn));
                probe.Pieces.Add(Coast("Sun", on, since, burn, burned));
                on = ForgeConic.FromState(on.Mu, on.Pos(burn), on.Vel(burn) + gains, burn);
                since = burn;
                burned = gains.magnitude;
            }
            probe.Pieces.Add(Coast("Sun", on, since, edge, burned));
            probe.Pieces.AddRange(to.Skip(jool));
            return ForgeWriter.WriteShips(world, pol.Sky, "let-go-on-the-way", "let-go-on-the-way|" + releaseUT + "|" + burns.Length, carrier, new List<ForgedShip> { probe }, new List<ForgedEvent>());
        }

        /// <summary>What a probe flew from the pad on: with the carrier, then by itself.</summary>
        internal ForgedFlight WayOf(ForgedShip probe)
        {
            var way = new List<Piece>();
            foreach (Piece p in Carrier.Pieces.Where(x => x.StartUT < probe.ReleaseUT)) way.Add(Until(p, probe.ReleaseUT));
            way.AddRange(probe.Pieces);
            var ids = new HashSet<string>(RowsOf(probe).Select(r => r.RecordingId));
            return new ForgedFlight(Flight.Tree, Flight.Committed.Where(r => ids.Contains(r.RecordingId)).ToList(), Flight.Stations, Flight.Itinerary, way, Sky) { Name = probe.Name };
        }

        internal IEnumerable<Recording> RowsOf(ForgedShip ship) => Flight.Committed.Where(r => r.VesselPersistentId == ship.Pid);

        private static Piece Until(Piece p, double ut) => new Piece
        {
            Kind = p.Kind, Body = p.Body, StartUT = p.StartUT, EndUT = Math.Min(p.EndUT, ut), Conic = p.Conic, Path = p.Path,
            Lat = p.Lat, Lon = p.Lon, Alt = p.Alt, BurnAtStart = p.BurnAtStart,
        };

        private static (double, double)[] Spans(double from, IReadOnlyList<double> turns)
        {
            var all = new List<double> { from };
            all.AddRange(turns);
            return Enumerable.Range(0, all.Count / 2).Select(i => (all[2 * i], all[2 * i + 1])).ToArray();
        }

        private ForgeConic Orbit(string body, double[] e) => ForgeConic.FromElements(Sky.Mu(body), e[0], e[1], e[2], e[3], e[4], e[5], e[6]);

        private static Piece Coast(string body, ForgeConic conic, double from, double to, double burn = 0.0)
            => new Piece { Kind = PieceKind.Coast, Body = body, Conic = conic, StartUT = from, EndUT = to, BurnAtStart = burn };

        // The way out of or into a sphere, in the space of the body round which that one goes.
        private ForgeConic Around(string body, ForgeConic inside, double ut)
        {
            Sky.OrbitOf(body).State(ut, out Vector3d p, out Vector3d v);
            inside.State(ut, out Vector3d r, out Vector3d w);
            return ForgeConic.FromState(Sky.Mu(Sky.Parent(body)), p + r, v + w, ut);
        }

        private void Fly(List<ForgedEvent> events)
        {
            ForgeConic away = Orbit("Kerbin", KerbinOrbit);
            double burn = away.PeriapsisUT, edge = burn + away.SecondsToRadius(Sky.Soi("Kerbin"));
            ForgeConic low = ForgeConic.Circle(away.Mu, away.PeR, away.P, away.W, burn);
            FlightForge.ClimbTo(Sky, Stop.Ground("Kerbin", -0.0972, -74.5577), low, Carrier.Pieces, events);
            Carrier.Pieces.Add(Coast("Kerbin", away, burn, edge, (away.Vel(burn) - low.Vel(burn)).magnitude));
            ForgeConic beside = Around("Kerbin", away, edge);
            Carrier.Pieces.Add(Coast("Sun", beside, edge, CarrierBurnUT));
            AddBurn(Carrier, CarrierBurnUT, Orbit("Sun", CarrierOrbit).Vel(CarrierBurnUT), CarrierRows[CarrierRows.Length - 1]);
        }

        private static void AddBurn(ForgedShip ship, double ut, Vector3d speed, double until)
        {
            Piece last = ship.Pieces[ship.Pieces.Count - 1];
            last.EndUT = ut;
            last.Conic.State(ut, out Vector3d r, out Vector3d v);
            ship.Pieces.Add(Coast(last.Body, ForgeConic.FromState(last.Conic.Mu, r, speed, ut), ut, until, (speed - v).magnitude));
        }

        private ForgedShip Fly(Probe n)
        {
            var ship = new ForgedShip { Name = n.Name, Pid = ForgeWriter.ShipPid + 1u + (uint)Array.IndexOf(Probes, n) };
            ForgeConic by = Orbit("Jool", n.PastJool);
            double edge = by.PeriapsisUT - by.SecondsToRadius(Sky.Soi("Jool"));
            // The way to Jool's edge is the recorded one; the first burn is aimed at where that begins.
            ForgeConic to = Around("Jool", by, edge), off = Carrier.Pieces[Carrier.Pieces.Count - 1].Conic;
            ship.Pieces.Add(Coast("Sun", off, n.ReleaseUT, n.FirstBurnUT));
            if (!ForgeSky.TryAim(to.Mu, off.Pos(n.FirstBurnUT), Orbit("Sun", n.AfterFirstBurn).Vel(n.FirstBurnUT), n.FirstBurnUT, to.Pos(SecondBurnUT), SecondBurnUT, 40, true, out ForgeConic aimed))
                throw new InvalidOperationException(n.Name + ": the first burn does not lead to the second");
            AddBurn(ship, n.FirstBurnUT, aimed.Vel(n.FirstBurnUT), SecondBurnUT);
            AddBurn(ship, SecondBurnUT, to.Vel(SecondBurnUT), edge);
            ship.Pieces.Add(Coast("Jool", by, edge, n.PassUT));
            if (n.JoolBurnUT > 0.0) CorrectAtJool(ship, n);

            Piece last = ship.Pieces[ship.Pieces.Count - 1];
            double lo = n.PassUT - 5000.0, hi = n.PassUT;
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi);
                if ((last.Conic.Pos(mid) - Sky.OrbitOf(n.Moon).Pos(mid)).magnitude > Sky.Soi(n.Moon)) lo = mid; else hi = mid;
            }
            last.EndUT = hi;
            last.Conic.State(hi, out Vector3d r, out Vector3d v);
            Sky.OrbitOf(n.Moon).State(hi, out Vector3d p, out Vector3d w);
            ForgeConic over = ForgeConic.FromState(Sky.Mu(n.Moon), r - p, v - w, hi);
            Piece pass = Coast(n.Moon, over, hi, over.PeriapsisUT + over.SecondsToRadius(Sky.Soi(n.Moon)));
            ship.Pieces.Add(pass);
            double end = pass.EndUT + AfterThePass;
            ship.Pieces.Add(Coast("Jool", Around(n.Moon, pass.Conic, pass.EndUT), pass.EndUT, end));
            ship.Rows = Spans(n.ReleaseUT, n.Rows.Concat(new[] { end }).ToArray());
            Passes[ship] = (n.Moon, over.PeriapsisUT);
            return ship;
        }

        // The recorded pass was 3 km into the thin top of the air; this one is just above it.
        // The recorded corrections led to the pass from a place the ship was not at; this one leads there from where it is.
        private void CorrectAtJool(ForgedShip ship, Probe n)
        {
            ForgeConic by = ship.Pieces[ship.Pieces.Count - 1].Conic;
            var way = new ForgeTransfer(Sky, new List<ForgeTransfer.Node>
            {
                new ForgeTransfer.Node
                {
                    Kind = ForgeTransfer.NodeKind.Start, Body = "Jool", UT = n.JoolBurnUT, NearSpeed = by.Vel(n.JoolBurnUT),
                    Start = new ForgeTransfer.StartOrbit { Conic = by, Body = "Jool" },
                },
                new ForgeTransfer.Node { Kind = ForgeTransfer.NodeKind.End, Body = n.Moon, UT = n.PassUT, Rp = n.PassRadius, IncDeg = n.PassIncDeg, Lands = true },
            });
            var arcs = new List<ForgeTransfer.Arc>();
            if (!way.Solve(arcs)) throw new InvalidOperationException(n.Name + ": " + way.Why);
            AddBurn(ship, n.JoolBurnUT, arcs[0].Conic.Vel(n.JoolBurnUT), n.PassUT);
        }
    }
}
