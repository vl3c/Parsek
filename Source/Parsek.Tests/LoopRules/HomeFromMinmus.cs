using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A supply run from a station round Minmus to one round Kerbin, as players fly it: it leaves the tilted station on a long
    /// oval, is out of Minmus' space on a high orbit round Kerbin, burns for home an hour later and docks with the lower
    /// station a few laps after that. Three stages fell off on the climb from Kerbin 27 days before; nothing else of that is on
    /// record. In the game: preset <c>forged-home-from-minmus</c> (<see cref="ForgedSave"/>).
    /// </summary>
    internal static class HomeFromMinmus
    {
        internal const string Name = "home-from-minmus";
        internal static string TreeId => ForgeIds.Id(Name, 0);

        internal const double FirstDockUT = 291652969.5, UndockUT = 291653126.75, EdgeUT = 291716592.525, BigBurnUT = 291720380.0;
        private const double LastDockUT = 291911133.72;

        private const double HomeUT = 291905609.0;

        /// <summary><paramref name="burnAfter"/>: how long after the edge of Minmus' space it burns for home, as far as the same
        /// place at the same time; not a number for the hour it took. <paramref name="endsInOrbit"/>: it ends in a round low orbit
        /// of Kerbin, docks with nothing there and <paramref name="stays"/> that many seconds longer.</summary>
        internal static ForgedFlight Make(LoopWorld world, double burnAfter = double.NaN, bool endsInOrbit = false, double stays = 0.0)
        {
            ForgeConic Orbit(string body, double inc, double ecc, double sma, double lan, double argPe, double mna, double epoch)
                => ForgeConic.FromElements(world.Row(body).Mu, sma, ecc, inc, lan, argPe, mna, epoch);
            ForgeConic depotOrbit = Orbit("Minmus", 4.0965675345388526, 0.0041583617342988381, 109460.65470457722, 76.406197077601689, 342.30739440717088, 1.359365984241762, 291653129.81048977),
                leaving = Orbit("Minmus", 4.1024170001428928, 0.022896816419368717, 109284.24216412446, 76.523306560075071, 328.3587971321395, 1.6740154687277284, 291653225.29039872),
                outOfMinmus = Orbit("Minmus", 4.1025293795166293, 0.92084453457385784, 1389884.9139932825, 76.530841607054867, 75.331118707509447, 0.0010283153486069559, 291653404.92309022),
                high = Orbit("Kerbin", 6.1437790527754048, 0.1538777583227886, 39835278.9144098, 77.441630641823451, 173.99884370206303, 3.5047174322049259, 291716592.00841391),
                wayHome = Orbit("Kerbin", 6.1441469294312281, 0.96536185282033993, 23210102.131715465, 77.442281423633744, 190.61826230611518, 3.1697807628435815, 291720410.89473987),
                low = Orbit("Kerbin", 0.33151775803422007, 0.11511537355509111, 851648.6788091074, 216.6651672874174, 112.18959154270762, 5.542585481369553, 291905739.28156155),
                lower = Orbit("Kerbin", 0.33157159201239261, 0.0692410250115765, 742499.13298063667, 216.65960928141266, 24.133275544250719, 2.1107417115493297, 291908908.76906592),
                labOrbit = Orbit("Kerbin", 0.30983915056130062, 0.00092127080380967265, 750317.33693882509, 219.00062812165316, 80.232856504632977, 2.4182808426695539, 291911463.07374561);
            double burnUT = double.IsNaN(burnAfter) ? BigBurnUT : EdgeUT + burnAfter;
            if (!double.IsNaN(burnAfter))
            {
                double mu = world.Row("Kerbin").Mu;
                Vector3d from = high.Pos(burnUT);
                if (!UvLambert.Solve(mu, from, wayHome.Pos(HomeUT), HomeUT - burnUT, true, Vector3d.Cross(wayHome.Pos(BigBurnUT), wayHome.Vel(BigBurnUT)),
                        out Vector3d leaves, out _))
                    throw new ArgumentException("no way home " + burnAfter + " s after the edge");
                wayHome = ForgeConic.FromState(mu, from, leaves, burnUT);
            }
            if (endsInOrbit)
            {
                double mu = world.Row("Kerbin").Mu;
                Vector3d at = wayHome.Pos(HomeUT);
                low = lower = ForgeConic.FromState(mu, at, Vector3d.Cross(new Vector3d(0.0, 0.0, 1.0), at).normalized * Math.Sqrt(mu / at.magnitude), HomeUT);
            }
            ForgedStation StationAt(string name, string body, uint number, ForgeConic orbit) => new ForgedStation
            {
                Name = name, Body = body, Pid = 2710512000u + number, At = orbit.Pos, Conic = orbit,
                LaunchGuid = new Guid(0x5a7a0000 + (int)number, 0x10, 0x4e, 1, 2, 3, 4, 5, 6, 7, 8).ToString("N"),
            };
            ForgedStation depot = StationAt("Depot", "Minmus", 0, depotOrbit), lab = StationAt("Lab", "Kerbin", 1, labOrbit);

            var pieces = new List<FlightForge.Piece>();
            void Coast(string body, ForgeConic orbit, double fromUT, double untilUT, double burn = 0.0)
                => pieces.Add(new FlightForge.Piece { Kind = FlightForge.PieceKind.Coast, Body = body, StartUT = fromUT, EndUT = untilUT, Conic = orbit, BurnAtStart = burn });
            void Docked(ForgedStation at, double fromUT, double untilUT)
                => pieces.Add(new FlightForge.Piece { Kind = FlightForge.PieceKind.Docked, Body = at.Body, StartUT = fromUT, EndUT = untilUT, Conic = at.Conic, Station = at });
            // From where the ship is on its own orbit to the station, as fast as the station at the end.
            void Approach(ForgedStation to, ForgeConic ship, double fromUT, double untilUT)
            {
                ForgeConic goal = to.Conic;
                double all = untilUT - fromUT;
                Vector3d off = ship.Pos(fromUT) - goal.Pos(fromUT), rate = ship.Vel(fromUT) - goal.Vel(fromUT);
                pieces.Add(new FlightForge.Piece
                {
                    Kind = FlightForge.PieceKind.Approach, Body = to.Body, StartUT = fromUT, EndUT = untilUT, Station = to, Conic = ship,
                    Path = ut =>
                    {
                        double x = (ut - fromUT) / all, left = (1.0 - x) * (1.0 - x);
                        return goal.Pos(ut) + (1.0 + 2.0 * x) * left * off + x * left * all * rate;
                    },
                });
            }
            ForgeConic behind = depotOrbit;
            behind.PeriapsisUT += 5.0;
            Approach(depot, behind, FirstDockUT - 150.0, FirstDockUT);
            Docked(depot, FirstDockUT, UndockUT);
            Coast("Minmus", depotOrbit, UndockUT, 291653200.0);
            Coast("Minmus", leaving, 291653200.0, 291653394.9, 2.0);
            Coast("Minmus", outOfMinmus, 291653394.9, EdgeUT, 100.0);
            Coast("Kerbin", high, EdgeUT, burnUT);
            Coast("Kerbin", wayHome, burnUT, HomeUT, 250.0);
            Coast("Kerbin", low, HomeUT, 291908883.0, 800.0);
            if (endsInOrbit)
                Coast("Kerbin", lower, 291908883.0, LastDockUT + 170.0 + stays);
            else
            {
                Coast("Kerbin", lower, 291908883.0, 291910880.4, 50.0);
                Approach(lab, lower, 291910880.4, LastDockUT);
                Docked(lab, LastDockUT, LastDockUT + 110.0);
                Coast("Kerbin", labOrbit, LastDockUT + 110.0, LastDockUT + 170.0);
            }

            ForgedEvent At(ForgedEventKind kind, double ut, ForgedStation station)
                => new ForgedEvent { Kind = kind, UT = ut, Body = station.Body, StationPid = station.Pid, Place = station.Conic.Pos(ut) };
            var events = new List<ForgedEvent> { At(ForgedEventKind.Dock, FirstDockUT, depot), At(ForgedEventKind.Undock, UndockUT, depot) };
            var stations = new List<ForgedStation> { depot };
            if (!endsInOrbit)
            {
                events.Add(At(ForgedEventKind.Dock, LastDockUT, lab));
                stations.Add(lab);
            }
            ForgedFlight made = ForgeWriter.Write(world, new ForgeSky(world), pieces, events, stations, Name);
            made.Name = Name;
            foreach (double before in new[] { 2381921.0, 2381921.0, 2381730.0 })
                AddStage(world, made, FirstDockUT - before);
            return made;
        }

        /// <summary>A stage that the ship lets go in flight at <paramref name="atUT"/>: on the ship's own orbit, with a minute on
        /// record, and linked to nothing yet.</summary>
        internal static Recording LetGo(ForgedFlight by, double atUT)
        {
            OrbitSegment on = by.Committed.Where(r => !r.IsDebris).SelectMany(r => r.OrbitSegments).First(s => s.startUT <= atUT && s.endUT > atUT);
            string id = ForgeIds.Id(by.Tree.Id, 7900);
            on.startUT = atUT;
            on.endUT = atUT + 60.0;
            var stage = new Recording
            {
                RecordingId = id, TreeId = by.Tree.Id, VesselName = "Stage", VesselPersistentId = 880001u, RecordedVesselGuid = ForgeIds.Id(id, 1),
                IsDebris = true, StartBodyName = on.bodyName, StartSituation = "Orbiting", TreeOrder = 190,
                ExplicitStartUT = atUT, ExplicitEndUT = on.endUT, TrackSections = new List<TrackSection>(),
            };
            stage.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint, source = TrackSectionSource.Checkpoint,
                startUT = on.startUT, endUT = on.endUT, checkpoints = new List<OrbitSegment> { on }, frames = new List<TrajectoryPoint>(),
            });
            stage.OrbitSegments.Add(on);
            ForgeWriter.EndInOrbit(stage, on);
            by.Tree.AddOrReplaceRecording(stage);
            by.Committed.Add(stage);
            return stage;
        }

        /// <summary>A stage let go in a low orbit of Kerbin at <paramref name="atUT"/> by a ship the mission does not fly: half a
        /// minute under thrust, half a minute of coast, and no more on record.</summary>
        internal static void AddStage(LoopWorld world, ForgedFlight to, double atUT)
        {
            const double Burn = 32.0, Seen = 60.0;
            var sky = new ForgeSky(world);
            ForgeConic orbit = ForgeConic.FromElements(world.Row("Kerbin").Mu, 698844.0, 0.0947, 0.385, 42.3, 153.9, 1.186, atUT + Burn);
            TrajectoryPoint At(double ut)
            {
                Vector3d g = sky.ToGround("Kerbin", orbit.Pos(ut), ut);
                return new TrajectoryPoint
                {
                    ut = ut, bodyName = "Kerbin", latitude = ForgeConic.Deg(Math.Asin(g.z / g.magnitude)),
                    longitude = ForgeConic.Deg(Math.Atan2(g.y, g.x)), altitude = g.magnitude - 600000.0, rotation = UnityEngine.Quaternion.identity,
                    recordedGroundClearance = double.NaN,
                };
            }
            string id = ForgeIds.Id(to.Tree.Id, 7400 + to.Committed.Count);
            var stage = new Recording
            {
                RecordingId = id, TreeId = to.Tree.Id, VesselName = "Stage", VesselPersistentId = 870000u + (uint)to.Committed.Count, RecordedVesselGuid = ForgeIds.Id(id, 1),
                IsDebris = true, StartBodyName = "Kerbin", StartSituation = "Orbiting", TreeOrder = 90 + to.Committed.Count,
                ExplicitStartUT = atUT, ExplicitEndUT = atUT + Seen, TrackSections = new List<TrackSection>(),
            };
            List<TrajectoryPoint> frames = Enumerable.Range(0, 9).Select(i => At(atUT + Burn * i / 8.0)).ToList();
            stage.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoPropulsive, referenceFrame = ReferenceFrame.Absolute, source = TrackSectionSource.Background,
                startUT = atUT, endUT = atUT + Burn, frames = frames, checkpoints = new List<OrbitSegment>(),
            });
            stage.Points.AddRange(frames);
            OrbitSegment coast = orbit.ToSegment("Kerbin", atUT + Burn, atUT + Seen);
            stage.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint, source = TrackSectionSource.Checkpoint,
                startUT = coast.startUT, endUT = coast.endUT, checkpoints = new List<OrbitSegment> { coast }, frames = new List<TrajectoryPoint>(),
            });
            stage.OrbitSegments.Add(coast);
            ForgeWriter.EndInOrbit(stage, coast);
            to.Tree.AddOrReplaceRecording(stage);
            to.Committed.Add(stage);
        }
    }
}
