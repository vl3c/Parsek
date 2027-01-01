using System;
using System.Collections.Generic;
using Parsek.Tests.Generators;

namespace Parsek.Tests
{
    /// <summary>
    /// The replayed ships of the Warp to Real stress lanes (RSC-9 to RSC-17); all but the last are authored against
    /// <c>eva2-lko-crewed</c>'s focused Kerbal X at UT 421.19. Every ship is a ghost chain: per flight one
    /// committed tree with a Destroyed root ended before the save and a parentless background recording of the
    /// ship, as the <c>chain-station</c> preset has them.
    /// </summary>
    internal static class WarpToRealStressFixture
    {
        internal const double DaySeconds = 21600.0;
        internal const double YearSeconds = 426.0 * DaySeconds;

        /// <summary>One flight of a ship: its coasts, with a two-second burn between each two.</summary>
        internal sealed class Flight
        {
            internal string Id;
            internal OrbitSegment[] Coasts;
        }

        internal sealed class Ship
        {
            internal string Name;
            internal double Mu;
            internal int BodyIndex;
            /// <summary>Carries a docking port that faces back along the orbit where the ship becomes real.</summary>
            internal bool Port;
            internal string Type = "Station";
            internal List<Flight> Flights = new List<Flight>();
            internal uint Pid => ScenarioWriter.DeriveVesselPersistentId(Flights[0].Id);
            internal string Guid => ScenarioWriter.DeriveVesselLaunchGuid(Flights[0].Id);
            internal Flight Last => Flights[Flights.Count - 1];
            internal double RealUT => Last.Coasts[Last.Coasts.Length - 1].endUT;
        }

        private static OrbitSegment From(OrbitSegment orbit, double startUT, double endUT)
        {
            orbit.startUT = startUT;
            orbit.endUT = endUT;
            return orbit;
        }

        /// <summary>A ship on the Kerbal X's orbit, this many metres ahead of it (negative: behind).</summary>
        private static OrbitSegment BesideKerbalX(double baseUT, double metersAhead)
        {
            OrbitSegment orbit = SyntheticRecordingTests.LeavesDepartureCoast(baseUT);
            orbit.meanAnomalyAtEpoch = SyntheticRecordingTests.ChainTipDockKerbalXMna
                + metersAhead / SyntheticRecordingTests.ChainTipDockKerbalXSma;
            return orbit;
        }

        // ---------- station-long-life: RSC-9, RSC-15 ----------

        internal const double LongLifeDays = 40.0;
        /// <summary>The pushes of the station (m/s); together under the limit of 5.</summary>
        internal static readonly double[] LongLifePushes = { 1.5, 1.5, 1.0 };
        internal const double LongLifeTugPush = 6.0;

        /// <summary>
        /// A station about 80 m ahead, used by six later flights up to day 40, three of which push it; and a tug
        /// 95 m behind that one later flight pushes over the limit after a day.
        /// </summary>
        internal static List<Ship> LongLife(double baseUT)
        {
            // A Lander, not a Station: stock's dominant ship of a docking is the higher type, and RSC-15's docked
            // pair is to stay the Kerbal X (Vessel.GetDominantVessel).
            var station = new Ship
            {
                Name = "Old Station", Mu = SyntheticRecordingTests.KerbinGravParameter, BodyIndex = 1, Port = true, Type = "Lander",
            };
            OrbitSegment orbit = BesideKerbalX(baseUT, 78.0);
            station.Flights.Add(new Flight { Id = "rsc9-station-0", Coasts = new[] { From(orbit, baseUT, baseUT + 30.0) } });
            double[] startDays = { 45.0 / DaySeconds, 1.0, 5.0, 12.0, 25.0, LongLifeDays - 600.0 / DaySeconds };
            for (int i = 0; i < startDays.Length; i++)
            {
                double start = baseUT + startDays[i] * DaySeconds;
                OrbitSegment before = From(orbit, start, start + 300.0);
                if (i < LongLifePushes.Length)
                {
                    orbit = SyntheticRecordingTests.AfterBurn(before, LongLifePushes[i], start + 600.0);
                    station.Flights.Add(new Flight { Id = "rsc9-station-" + (i + 1), Coasts = new[] { before, orbit } });
                }
                else
                {
                    station.Flights.Add(new Flight { Id = "rsc9-station-" + (i + 1), Coasts = new[] { From(orbit, start, start + 600.0) } });
                }
            }

            var tug = new Ship { Name = "Old Tug", Mu = station.Mu, BodyIndex = 1 };
            OrbitSegment behind = BesideKerbalX(baseUT, -95.0);
            OrbitSegment tugBefore = From(behind, baseUT + DaySeconds, baseUT + DaySeconds + 300.0);
            tug.Flights.Add(new Flight { Id = "rsc9-tug-0", Coasts = new[] { From(behind, baseUT, baseUT + 30.0) } });
            tug.Flights.Add(new Flight
            {
                Id = "rsc9-tug-1",
                Coasts = new[] { tugBefore, SyntheticRecordingTests.AfterBurn(tugBefore, LongLifeTugPush, baseUT + 60.0 * DaySeconds) },
            });
            return new List<Ship> { station, tug };
        }

        // ---------- stations-in-a-row: RSC-10 ----------

        /// <summary>When each of the three becomes real, after the save: minutes, days, years.</summary>
        internal static readonly double[] InARowRealSeconds = { 300.0, 20.0 * DaySeconds, 5.0 * YearSeconds };

        /// <summary>Three ships on the Kerbal X's orbit; the nearest becomes real first.</summary>
        internal static List<Ship> InARow(double baseUT)
        {
            double[] ahead = { 60.0, -78.0, 92.0 };
            var ships = new List<Ship>();
            for (int i = 0; i < ahead.Length; i++)
            {
                var ship = new Ship { Name = "Row Ship " + (i + 1), Mu = SyntheticRecordingTests.KerbinGravParameter, BodyIndex = 1 };
                ship.Flights.Add(new Flight
                {
                    Id = "rsc10-ship-" + (i + 1),
                    Coasts = new[] { From(BesideKerbalX(baseUT, ahead[i]), baseUT, baseUT + InARowRealSeconds[i]) },
                });
                ships.Add(ship);
            }
            return ships;
        }

        // ---------- group-around-the-player: RSC-13 ----------

        /// <summary>Real five seconds after the save, so a lane has it as a ship of the world.</summary>
        internal const double WorldShipRealSeconds = 5.0;

        /// <summary>
        /// Two ships to warp to, real after ten minutes and after a day; a spent stage 150 m behind the Kerbal X
        /// that goes along with it; and a ship 230 m ahead, out of the group's reach of 200 m, that must not.
        /// </summary>
        internal static List<Ship> GroupAroundThePlayer(double baseUT)
        {
            Ship Build(string name, string id, string type, double ahead, double realSeconds)
            {
                var ship = new Ship { Name = name, Mu = SyntheticRecordingTests.KerbinGravParameter, BodyIndex = 1, Type = type };
                ship.Flights.Add(new Flight
                {
                    Id = id, Coasts = new[] { From(BesideKerbalX(baseUT, ahead), baseUT, baseUT + realSeconds) },
                });
                return ship;
            }
            return new List<Ship>
            {
                Build("Group First", "rsc13-first", "Station", 65.0, 600.0),
                Build("Group Second", "rsc13-second", "Station", -85.0, DaySeconds),
                Build("Spent Stage", "rsc13-stage", "Debris", -150.0, WorldShipRealSeconds),
                Build("Far Ship", "rsc13-far", "Ship", 230.0, WorldShipRealSeconds),
            };
        }

        // ---------- stations-at-the-limits: RSC-14 ----------

        internal const double LimitShipRealSeconds = 3600.0;
        internal const double LimitSoftPush = 4.0, LimitHardPush = 6.0;

        /// <summary>
        /// Three ships kilometres apart, so only one is ever near the player, whom the in-game test
        /// <c>WarpToRealLimits</c> puts beside each. The first becomes real after an hour; the other two are pushed
        /// after a day, one under the limit of 5 m/s and one over it. One flight each, so its replay has one key.
        /// </summary>
        internal static List<Ship> AtTheLimits(double baseUT)
        {
            Ship Build(string name, string id, double ahead, double push)
            {
                var ship = new Ship { Name = name, Mu = SyntheticRecordingTests.KerbinGravParameter, BodyIndex = 1 };
                OrbitSegment orbit = From(BesideKerbalX(baseUT, ahead), baseUT, baseUT + LimitShipRealSeconds);
                OrbitSegment[] coasts = { orbit };
                if (push > 0.0)
                {
                    orbit.endUT = baseUT + DaySeconds;
                    coasts = new[] { orbit, SyntheticRecordingTests.AfterBurn(orbit, push, baseUT + 2.0 * DaySeconds) };
                }
                ship.Flights.Add(new Flight { Id = id, Coasts = coasts });
                return ship;
            }
            return new List<Ship>
            {
                Build("Limit Ship", "rsc14-limit", 2000.0, 0.0),
                Build("Soft Push", "rsc14-soft", 5000.0, LimitSoftPush),
                Build("Hard Push", "rsc14-hard", -3000.0, LimitHardPush),
            };
        }

        // ---------- stations-other-orbits: RSC-11; stations-other-bodies: RSC-12 ----------

        /// <summary>A place to warp from: a station, and a buoy on its orbit that is real from 5 s after the save
        /// on, so that a lane can put the player there with <c>PlaceBeside</c>.</summary>
        internal struct Place
        {
            internal string Key;
            internal string Body;
            internal int BodyIndex;
            internal double Mu, Sma, Ecc, Inc, ArgPe;
            /// <summary>When the player is put there, and the mean anomaly the station has then.</summary>
            internal double ArriveSeconds, MeanAnomaly;
            internal double RealSeconds;
            /// <summary>A push on the way (m/s), or 0.</summary>
            internal double Push;
        }

        /// <summary>How far the buoy is behind its station when the player arrives.</summary>
        internal const double BuoyBehindMeters = 140.0;

        internal static readonly Place[] OtherOrbits =
        {
            // Lowest point at 75 km, highest at 2,100 km: pressed 15 s past the lowest, real near the highest.
            new Place { Key = "ellipse", Body = "Kerbin", BodyIndex = 1, Mu = 3.5316e12, Sma = 1687500.0, Ecc = 0.6,
                Inc = 5.0, ArgPe = 40.0, ArriveSeconds = 60.0, MeanAnomaly = 0.0, RealSeconds = 3600.0 },
            new Place { Key = "polar", Body = "Kerbin", BodyIndex = 1, Mu = 3.5316e12, Sma = 700000.0, Ecc = 0.0,
                Inc = 90.0, ArriveSeconds = 3630.0, MeanAnomaly = 1.0, RealSeconds = 10800.0 },
            // One kilometre above the air.
            new Place { Key = "low", Body = "Kerbin", BodyIndex = 1, Mu = 3.5316e12, Sma = 671000.0, Ecc = 0.0,
                Inc = 0.5, ArriveSeconds = 10830.0, MeanAnomaly = 2.0, RealSeconds = 97200.0 },
        };

        internal static readonly Place[] OtherBodies =
        {
            new Place { Key = "mun", Body = "Mun", BodyIndex = 2, Mu = 6.5138398e10, Sma = 215000.0, Ecc = 0.0,
                Inc = 3.0, ArriveSeconds = 60.0, MeanAnomaly = 1.0, RealSeconds = 36000.0 },
            // 19 m/s round Gilly, so the limit is under 1 m/s; the push stays under it. The low point is above the
            // 8,150 m of the highest ground: a flight of a player lower than that is checked against the ground at
            // its end (Recording.GroundScanEndOrbit), which a written recording is not.
            new Place { Key = "gilly", Body = "Gilly", BodyIndex = 13, Mu = 8289449.8, Sma = 24000.0, Ecc = 0.01,
                Inc = 2.0, ArriveSeconds = 36030.0, MeanAnomaly = 0.5, RealSeconds = 72000.0, Push = 0.5 },
            new Place { Key = "sun", Body = "Sun", BodyIndex = 0, Mu = 1.1723327948324905e18, Sma = 1.63e10, Ecc = 0.05,
                Inc = 1.0, ArgPe = 20.0, ArriveSeconds = 72030.0, MeanAnomaly = 2.5, RealSeconds = 72000.0 + 30.0 * DaySeconds },
        };

        private static double Speed(Place p)
        {
            double r = OrbitRadius(p);
            return Math.Sqrt(p.Mu * (2.0 / r - 1.0 / p.Sma));
        }

        private static double OrbitRadius(Place p)
        {
            double e = p.MeanAnomaly;
            for (int i = 0; i < 50; i++)
                e = p.MeanAnomaly + p.Ecc * Math.Sin(e);
            return p.Sma * (1.0 - p.Ecc * Math.Cos(e));
        }

        internal static List<Ship> Places(Place[] places, double baseUT)
        {
            var ships = new List<Ship>();
            foreach (Place p in places)
            {
                var orbit = new OrbitSegment
                {
                    bodyName = p.Body, semiMajorAxis = p.Sma, eccentricity = p.Ecc, inclination = p.Inc,
                    longitudeOfAscendingNode = 30.0, argumentOfPeriapsis = p.ArgPe,
                    meanAnomalyAtEpoch = p.MeanAnomaly, epoch = baseUT + p.ArriveSeconds,
                };
                double real = baseUT + p.RealSeconds;
                var station = new Ship { Name = "Station " + p.Key, Mu = p.Mu, BodyIndex = p.BodyIndex };
                OrbitSegment[] coasts = { From(orbit, baseUT, real) };
                if (p.Push != 0.0)
                {
                    OrbitSegment before = From(orbit, baseUT, baseUT + (p.ArriveSeconds + p.RealSeconds) / 2.0);
                    coasts = new[] { before, SyntheticRecordingTests.AfterBurn(before, p.Push, real, p.Mu) };
                }
                station.Flights.Add(new Flight { Id = "rsc-" + p.Key + "-station", Coasts = coasts });

                OrbitSegment behind = orbit;
                behind.meanAnomalyAtEpoch -= Math.Sqrt(p.Mu / (p.Sma * p.Sma * p.Sma)) * BuoyBehindMeters / Speed(p);
                var buoy = new Ship { Name = "Buoy " + p.Key, Mu = p.Mu, BodyIndex = p.BodyIndex };
                buoy.Flights.Add(new Flight { Id = "rsc-" + p.Key + "-buoy", Coasts = new[] { From(behind, baseUT, baseUT + 5.0) } });
                ships.Add(station);
                ships.Add(buoy);
            }
            return ships;
        }

        // ---------- parked-for-years: RSC-17 ----------

        internal struct ParkedShip
        {
            internal string Id, Name;
            internal double Lat, RealSeconds;
        }

        /// <summary>
        /// Two probes parked beside the launch pad: one real between the two purchases of RSC-17, one after
        /// the deadline of its contract (UT 9,201,960).
        /// A Warp measures to where the replay stands, which is 8 m farther out than its end.
        /// </summary>
        internal static readonly ParkedShip[] ParkedShips =
        {
            new ParkedShip { Id = "rsc17-first", Name = "Parked First", Lat = -0.0952, RealSeconds = 490.44 },
            new ParkedShip { Id = "rsc17-second", Name = "Parked Second", Lat = -0.1003, RealSeconds = 9500000.0 },
        };

        /// <summary>
        /// Each stands from a second after the save to 20 s before its end and rolls its last 8 m: without the
        /// roll the load would cut the idle flight back to its first minute.
        /// </summary>
        internal static RecordingBuilder[] ParkedForYears(double baseUT)
        {
            const double rollSeconds = 20.0, rollDegrees = 8.0 / 600000.0 * 180.0 / Math.PI;
            var ships = new RecordingBuilder[ParkedShips.Length];
            for (int n = 0; n < ships.Length; n++)
            {
                ParkedShip ship = ParkedShips[n];
                const double lon = SyntheticRecordingTests.SpawnControlTargetLon, alt = SyntheticRecordingTests.SpawnControlTargetAlt;
                var b = new RecordingBuilder(ship.Name)
                    .WithRecordingId(ship.Id)
                    .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(ship.Id))
                    .WithSplitRuleVersion(SplitRuleV4.Version)
                    .WithRecordingGroup("Synthetic");
                void Stretch(SegmentEnvironment environment, double from, double to, double fromLon, double toLon)
                {
                    var frames = new List<TrajectoryPoint>();
                    for (int i = 0; i <= 10; i++)
                    {
                        var p = new TrajectoryPoint
                        {
                            ut = baseUT + from + (to - from) * i / 10.0, latitude = ship.Lat,
                            longitude = fromLon + (toLon - fromLon) * i / 10.0, altitude = alt,
                            rotation = UnityEngine.Quaternion.identity, bodyName = "Kerbin",
                        };
                        frames.Add(p);
                        if (i > 0 || environment == SegmentEnvironment.SurfaceStationary)
                            b.AddPoint(p.ut, p.latitude, p.longitude, p.altitude);
                    }
                    b.AddTrackSection(environment, ReferenceFrame.Absolute, TrackSectionSource.Active,
                        baseUT + from, baseUT + to, frames, sampleRateHz: (float)(10.0 / (to - from)));
                }
                double roll = ship.RealSeconds - rollSeconds;
                Stretch(SegmentEnvironment.SurfaceStationary, 1.0, roll, lon + rollDegrees, lon + rollDegrees);
                Stretch(SegmentEnvironment.SurfaceMobile, roll, ship.RealSeconds, lon + rollDegrees, lon);
                b.WithTerminalState((int)TerminalState.Landed);
                b.WithTerrainHeightAtEnd(alt - 2.0);
                VesselSnapshotBuilder Snapshot(double at) => VesselSnapshotBuilder.FlatProbeLander(
                        ship.Name, pid: ScenarioWriter.DeriveVesselPersistentId(ship.Id))
                    .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(ship.Id))
                    .AsLanded(ship.Lat, at, alt);
                b.WithGhostVisualSnapshot(Snapshot(lon + rollDegrees));
                b.WithVesselSnapshot(Snapshot(lon));
                ships[n] = b;
            }
            return ships;
        }

        // ---------- the trees ----------

        /// <summary>One committed tree per flight, in the order of the ships and their flights.</summary>
        internal static List<RecordingBuilder[]> Trees(IEnumerable<Ship> ships, double baseUT)
        {
            var trees = new List<RecordingBuilder[]>();
            foreach (Ship ship in ships)
                foreach (Flight flight in ship.Flights)
                    trees.Add(new[]
                    {
                        SyntheticRecordingTests.ChainStationCarrier(flight.Id + "-root", baseUT),
                        SyntheticRecordingTests.ChainStationFlight(ship.Name, flight.Id, ship.Pid, ship.Guid, ship.BodyIndex, flight.Coasts,
                            ship.Port ? SyntheticRecordingTests.WestwardPortAttitude(flight.Coasts[flight.Coasts.Length - 1]) : (UnityEngine.Quaternion?)null,
                            ship.Type),
                    });
            return trees;
        }

        /// <summary>Every coast of the ship and the waits between its flights, as the live scan lists them.</summary>
        internal static List<ShipStretch> Coasts(Ship ship)
        {
            var list = new List<ShipStretch>();
            foreach (Flight flight in ship.Flights)
            {
                if (list.Count > 0)
                {
                    ShipStretch wait = list[list.Count - 1];
                    wait.StartUT = wait.EndUT;
                    wait.EndUT = flight.Coasts[0].startUT;
                    list.Add(wait);
                }
                foreach (OrbitSegment c in flight.Coasts)
                    list.Add(new ShipStretch { StartUT = c.startUT, EndUT = c.endUT, Orbit = c });
            }
            return list;
        }
    }
}
