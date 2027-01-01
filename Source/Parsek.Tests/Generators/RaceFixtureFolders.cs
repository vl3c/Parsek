using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The committed shared folders under <c>harness/fixtures/race/</c> (multiplayer T-17), each from one
    /// call here. The players have the sites and looks a race gives them, the creator the stock space center
    /// (0), and every flight takes off from its player's own pad. A lane's own player joins as the next one.
    /// </summary>
    internal static class RaceFixtureFolders
    {
        /// <summary>By folder name.</summary>
        internal static readonly SortedDictionary<string, Func<RaceFolderBuilder>> All =
            new SortedDictionary<string, Func<RaceFolderBuilder>>(StringComparer.Ordinal)
        {
            { "campaign-noretakes", CampaignNoRetakes },
            { "campaign-rival", CampaignRival },
            { "campaign-rival-goes-on", CampaignRivalGoesOn },
            { "campaign-start", CampaignStart },
            { "enddate-between", EndDateBetween },
            { "friend-loops", FriendLoops },
            { "friend-mun-loop", FriendMunLoop },
            { "friend-nearby", FriendNearby },
            { "holder-gen1", () => Holder(1) },
            { "holder-gen2", () => Holder(2) },
            { "holder-gen3", () => Holder(3) },
            { "noretakes-seen-first", NoRetakesSeenFirst },
            { "rival-pauses", RivalPauses },
            { "rival-station", RivalStation },
            { "science-start", ScienceStart },
            { "scoring-marks", ScoringMarks },
            { "thirty-loops", ThirtyLoops },
            { "three-fleets", ThreeFleets },
            { "three-rivals", ThreeRivals },
            { "three-rivals-faults", ThreeRivalsWithFaults },
            { "weeks-away", WeeksAway },
        };

        private static RaceFolderBuilder Race()
        {
            return new RaceFolderBuilder().TestGame();
        }

        // ------------------------------------------------------------------ the flights

        private static SiteRow Site(int slot)
        {
            return SiteTable.Get(RaceFormat.SiteTableKerbinEquator1)[slot];
        }

        /// <summary>A climb over 70 km and down again beside the pad, 400 s.</summary>
        private static RecordingBuilder Hop(int site, string id, double startUT, string vessel)
        {
            SiteRow from = Site(site);
            var flight = new RecordingBuilder(vessel).WithRecordingId(id).WithGhostVisualSnapshot(VesselSnapshotBuilder.ProbeShip(vessel, 7));
            for (int i = 0; i <= 20; i++)
                flight.AddPoint(startUT + i * 20, from.PadLatitude, from.PadLongitude + i * 0.0625, from.GroundHeightMeters + 10 + 800.0 * i * (20 - i));
            return flight;
        }

        /// <summary>Where the climb to an orbit ends: 5 degrees east of the space center, over the equator.</summary>
        private static double AscentEnd(int site)
        {
            return Math.Round(Site(site).CentreLongitude + 5, 2);
        }

        /// <summary>200 s from the pad to <see cref="AscentEnd"/> at that height.</summary>
        private static RecordingBuilder Ascent(int site, string id, double startUT, double top, string vessel, VesselSnapshotBuilder ship)
        {
            SiteRow from = Site(site);
            double ground = from.GroundHeightMeters + 10;
            var flight = new RecordingBuilder(vessel).WithRecordingId(id).WithGhostVisualSnapshot(ship);
            for (int i = 0; i <= 10; i++)
                flight.AddPoint(startUT + i * 20, from.PadLatitude * (10 - i) / 10, from.PadLongitude + (AscentEnd(site) - from.PadLongitude) * i / 10,
                    ground + (top - ground) * i / 10);
            return flight;
        }

        /// <summary>
        /// The argument of a periapsis at that longitude and date over the equator: the longitude plus the
        /// planet's turn, 90 degrees at the start of the game.
        /// </summary>
        private static double PeriapsisOver(double longitude, double ut)
        {
            return Math.Round((longitude + 90 + 360 * ut / 21549.425183089825) % 360, 4);
        }

        /// <summary>To an orbit, of 99.3 by 100.7 km unless said, where it still is at the end.</summary>
        /// <param name="ecc">Next to nothing for one that a ship on a round orbit of that height stays beside.</param>
        private static RecordingBuilder ToOrbit(int site, string id, double startUT, double endUT, string vessel, VesselSnapshotBuilder ship = null,
            double sma = 700000, double ecc = 0.001)
        {
            double inOrbit = startUT + 200;
            return IntoOrbit(site, id, startUT, endUT, vessel, ship ?? VesselSnapshotBuilder.ProbeShip(vessel, 7), sma, ecc)
                .WithTerminalState((int)TerminalState.Orbiting)
                .WithTerminalOrbit("Kerbin", sma, ecc, 0, 0, PeriapsisOver(AscentEnd(site), inOrbit), 0, inOrbit);
        }

        // The same flight, which does not say how it ended.
        private static RecordingBuilder IntoOrbit(int site, string id, double startUT, double endUT, string vessel, VesselSnapshotBuilder ship, double sma, double ecc)
        {
            double inOrbit = startUT + 200;
            return Ascent(site, id, startUT, sma * (1 - ecc) - 600000, vessel, ship)
                .AddOrbitSegment(inOrbit, endUT, ecc: ecc, sma: sma, argPe: PeriapsisOver(AscentEnd(site), inOrbit), epoch: inOrbit);
        }

        private const double MunFlightStartUT = 22000, MunArrivalUT = 38513;

        /// <summary>
        /// From the stock pad to the Mun, in its sphere of influence from <see cref="MunArrivalUT"/>, 870 km over the ground at
        /// the least and on its way out at the end. The two pieces fit: the second was computed from the
        /// first and the Mun's own orbit.
        /// </summary>
        private static RecordingBuilder PastTheMun(string id, string vessel)
        {
            const double sma = -1074179.681, ecc = 1.998380765, periapsis = 66.132407, periapsisUT = 45079.814;
            return Ascent(0, id, MunFlightStartUT, 100000, vessel, VesselSnapshotBuilder.FlatProbeLander(vessel, 7))
                .AddOrbitSegment(MunFlightStartUT + 200, MunArrivalUT, ecc: 0.875, sma: 5600000,
                    argPe: PeriapsisOver(AscentEnd(0), MunFlightStartUT + 200), epoch: MunFlightStartUT + 200)
                .AddOrbitSegment(MunArrivalUT, 50000, ecc: ecc, sma: sma, argPe: periapsis, epoch: periapsisUT, body: "Mun")
                .WithTerminalState((int)TerminalState.Orbiting)
                .WithTerminalOrbit("Mun", sma, ecc, 0, 0, periapsis, 0, periapsisUT);
        }

        /// <summary>
        /// Down to the Mun, where the lander stays and its pilot plants a flag 7 m away. The spot is the one
        /// the flight of <c>mun-landing-recorded</c> stands on, so the height of the ground is the real one.
        /// </summary>
        private static RecordingBuilder OntoTheMun(string id, double startUT, string vessel, string pilot, double lon = -124.6879)
        {
            const double lat = 0.7746, ground = 3850.03, alt = ground + 0.6;
            var flight = new RecordingBuilder(vessel).WithRecordingId(id)
                .WithGhostVisualSnapshot(VesselSnapshotBuilder.CrewedShip(vessel, pilot, 7))
                .WithVesselSnapshot(VesselSnapshotBuilder.CrewedShip(vessel, pilot, 7).AsLanded(lat, lon, alt));
            for (int i = 0; i <= 10; i++)
                flight.AddPoint(startUT + i * 20, lat, lon - (10 - i) * 0.05, alt + 100.0 * (10 - i) * (10 - i), "Mun");
            return flight.AddPoint(startUT + 400, lat, lon, alt, "Mun")
                .AddFlagEvent(startUT + 300, "First Steps", pilot, "We came by the long way round.", "Squad/Flags/orbs", lat, lon + 0.002, ground,
                    body: "Mun")
                .WithTerminalState((int)TerminalState.Landed).WithTerminalPosition("Mun", lat, lon, alt).WithTerrainHeightAtEnd(ground);
        }

        // ------------------------------------------------------------------ the folders

        /// <summary>
        /// The race campaign (T-50) before anybody flew: Ana, the creator, at the stock space center and Bob at
        /// site 2. The overlays <c>cs-career</c> are their saves. It names no content table, so an install is not
        /// compared with one.
        /// </summary>
        internal static RaceFolderBuilder CampaignStart()
        {
            RaceFolderBuilder race = Race();
            race.Player("Ana");
            race.Player("Bob", site: 2);
            return race;
        }

        /// <summary>
        /// The same race with "No retakes" (T-56): Ana reached space and the orbit on day 3, about when she did in
        /// <c>flown-orbit</c>, and Bob, who has not flown, can still be earlier.
        /// </summary>
        internal static RaceFolderBuilder CampaignNoRetakes()
        {
            RaceFolderBuilder race = CampaignStart().NoRetakes();
            race.Players[0].Fly(ToOrbit(0, "ana-orbit", 43560, 49560, "Ana Orbiter")).Reaches("ReachedSpace", 43720, "ana-orbit")
                .Reaches("Kerbin/Orbit", 43760, "ana-orbit").Share("2026-12-22T18:30:00Z");
            return race;
        }

        /// <summary>
        /// The same race for the integration lanes (T-55): Ana has not flown, Bob has a station in orbit, a lander
        /// with a flag on the Mun and a hop that is in the air from 185900 to 186300 s, while the lanes laid
        /// over <c>cs-career-mun4</c> stand on their last pad.
        /// </summary>
        private static RaceFolderBuilder CampaignRival()
        {
            RaceFolderBuilder race = CampaignStart();
            race.Players[1]
                .Fly(ToOrbit(2, "bob-station", 1000, 9000, "Bob Station", VesselSnapshotBuilder.RelaySatellite("Bob Station", 7)))
                .Reaches("Kerbin/Orbit", 1200, "bob-station").Share("2026-12-22T18:30:00Z")
                .Fly(OntoTheMun("bob-lander", 70000, "Bob Lander", "Bob Kerman")).Reaches("Mun/Landing", 70200, "bob-lander")
                .Reaches("Mun/FlagPlant", 70300, "bob-lander").Share("2026-12-22T19:00:00Z")
                .Fly(Hop(2, "bob-hop", 185900, "Bob Hopper")).Share("2026-12-22T19:30:00Z");
            return race;
        }

        /// <summary>
        /// The same race for the end of a stage (RACE-57, which ends the game at 19:00 of that day): Bob has a station in orbit
        /// from before the end. After it he chose another stage, whose last day is long past when Ana comes.
        /// </summary>
        private static RaceFolderBuilder CampaignRivalGoesOn()
        {
            RaceFolderBuilder race = CampaignStart();
            race.Players[1]
                .Fly(ToOrbit(2, "bob-station", 1000, 9000, "Bob Station", VesselSnapshotBuilder.RelaySatellite("Bob Station", 7)))
                .Reaches("Kerbin/Orbit", 1200, "bob-station").Share("2026-12-22T18:30:00Z")
                .Chooses("2026-12-22T19:00:00Z", "2026-12-30T20:00:00Z").Share("2026-12-22T19:30:00Z");
            return race;
        }

        /// <summary>A game without a content table that is no career. The overlays <c>plain-sandbox</c> and <c>plain-science</c> are Ana's saves of it.</summary>
        private static RaceFolderBuilder Plain(string mode)
        {
            RaceFolderBuilder race = Race();
            race.Manifest.GameMode = mode;
            race.Player("Ana");
            return race;
        }

        /// <summary>
        /// A sandbox game in which Bob's ships are where Ana's are (RACE-36, RACE-37): a station on a round orbit 250 km
        /// over Kerbin from <c>1200</c> on, and a lander that comes down 30 m west of the ship of <c>mun-landing-recorded</c>
        /// from <c>24000</c> to <c>24200</c>, with a flag beside it a hundred seconds later.
        /// </summary>
        internal static RaceFolderBuilder FriendNearby()
        {
            RaceFolderBuilder race = Plain("SANDBOX");
            race.Player("Bob")
                .Fly(ToOrbit(1, "bob-station", 1000, 9000, "Bob Station", VesselSnapshotBuilder.RelaySatellite("Bob Station", 7), 850000, 0.00001))
                .Reaches("Kerbin/Orbit", 1200, "bob-station").Share("2026-12-22T18:30:00Z")
                .Fly(OntoTheMun("bob-lander", 24000, "Bob Lander", "Bob Kerman", -124.6965)).Reaches("Mun/Landing", 24200, "bob-lander")
                .Reaches("Mun/FlagPlant", 24300, "bob-lander").Share("2026-12-22T19:00:00Z");
            return race;
        }

        /// <summary>
        /// The same sandbox game, in which two of Bob's flights each have a pause that nobody recorded (RACE-60): a ship on the round
        /// orbit of <see cref="FriendNearby"/>, recorded to 2000 s and again 1.34 s later, and one that stands south of the stock
        /// launch pad, recorded to 1400 s and again 1.76 s later. As in flown saves of that shape, the first piece says nothing about
        /// how it ended: one that says it is in orbit or landed is shared as a ship left behind, and drawn through any pause as that.
        /// </summary>
        private static RaceFolderBuilder RivalPauses()
        {
            const double sma = 850000, ecc = 0.00001, inOrbit = 1200, goesOn = 2001.34, end = 9000;
            double periapsis = PeriapsisOver(AscentEnd(1), inOrbit);
            RaceFolderBuilder race = Plain("SANDBOX");
            race.Player("Bob")
                .Fly(IntoOrbit(1, "bob-tug-1", 1000, 2000, "Bob Tug", VesselSnapshotBuilder.RelaySatellite("Bob Tug", 7), sma, ecc).WithChainId("bob-tug").WithChainIndex(0),
                    InOrbit(new RecordingBuilder("Bob Tug").WithRecordingId("bob-tug-2").WithGhostVisualSnapshot(VesselSnapshotBuilder.RelaySatellite("Bob Tug", 7)),
                        goesOn, end, sma, ecc, periapsis, inOrbit).WithChainId("bob-tug").WithChainIndex(1))
                .Reaches("Kerbin/Orbit", inOrbit, "bob-tug-1")
                .Fly(OnTheGround("bob-camp-1", 50, 1400).WithChainId("bob-camp").WithChainIndex(0),
                    OnTheGround("bob-camp-2", 1401.76, 1460, landed: true).WithChainId("bob-camp").WithChainIndex(1))
                .Share("2026-12-22T18:30:00Z");
            return race;
        }

        // On an orbit over the equator from its first moment to its last, with a sample at both.
        private static RecordingBuilder InOrbit(RecordingBuilder flight, double startUT, double endUT, double sma, double ecc, double periapsis, double periapsisUT)
        {
            foreach (double ut in new[] { startUT, endUT })
            {
                var orbit = new OrbitSegment { startUT = startUT, endUT = endUT, bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = ecc, argumentOfPeriapsis = periapsis, epoch = periapsisUT };
                TrajectoryMath.BoundaryFrame.BodyRotation kerbin = RivalFlightFlattenTests.Body("Kerbin").Value.Rotation;
                kerbin.InitialRotationDeg = LoopRules.LoopWorld.StockInitialRotationDeg("Kerbin");
                if (!TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(new List<OrbitSegment> { orbit }, ut, name => kerbin, out _, out _, out double longitude, out double altitude))
                    throw new InvalidOperationException("no place on the orbit at " + ut);
                // To a decimetre: the last digits depend on the machine's maths library.
                flight.AddPoint(ut, 0, Math.Round(longitude, 6), Math.Round(altitude, 1));
            }
            return flight.AddOrbitSegment(startUT, endUT, ecc: ecc, sma: sma, argPe: periapsis, epoch: periapsisUT)
                .WithTerminalState((int)TerminalState.Orbiting).WithTerminalOrbit("Kerbin", sma, ecc, 0, 0, periapsis, 0, periapsisUT);
        }

        /// <summary>South of the launch pad of the stock space center, and outside the area that is kept free around it.</summary>
        internal const double CampSouthOfPadDegrees = 0.05;

        /// <param name="landed">It says that it ended there.</param>
        private static RecordingBuilder OnTheGround(string id, double startUT, double endUT, bool landed = false)
        {
            double latitude = Math.Round(Site(0).PadLatitude - CampSouthOfPadDegrees, 6), longitude = Math.Round(Site(0).PadLongitude, 6), altitude = Site(0).GroundHeightMeters + 1;
            RecordingBuilder camp = new RecordingBuilder("Bob Camp").WithRecordingId(id).WithGhostVisualSnapshot(VesselSnapshotBuilder.FlatProbeLander("Bob Camp", 7))
                .AddPoint(startUT, latitude, longitude, altitude).AddPoint(endUT, latitude, longitude, altitude)
                .AddTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, TrackSectionSource.Active, startUT, endUT,
                    new List<TrajectoryPoint> { At(startUT), At(endUT) }, sampleRateHz: (float)(1.0 / (endUT - startUT)));
            return landed ? camp.WithTerminalState((int)TerminalState.Landed).WithTerminalPosition("Kerbin", latitude, longitude, altitude) : camp;

            TrajectoryPoint At(double ut) => new TrajectoryPoint
            {
                ut = ut, bodyName = "Kerbin", latitude = latitude, longitude = longitude, altitude = altitude,
                rotation = UnityEngine.Quaternion.identity, recordedGroundClearance = double.NaN,
            };
        }

        /// <summary>A science game before anybody shared: Ana's, whose save has a flight and its science already (RACE-40).</summary>
        internal static RaceFolderBuilder ScienceStart()
        {
            return Plain("SCIENCE_SANDBOX");
        }

        /// <summary>
        /// The race campaign after Ana was away for weeks (RACE-38): Bob, Cora and Dan have flown ten missions each on
        /// days 2 to 41, half of them hops and the rest to an orbit where the ship still is, and Dan's last one to the Mun.
        /// </summary>
        private static RaceFolderBuilder WeeksAway()
        {
            RaceFolderBuilder race = CampaignStart();
            race.Player("Cora", site: 1);
            race.Player("Dan");
            for (int p = 1; p <= 3; p++)
            {
                RacePlayerBuilder player = race.Players[p];
                string who = player.Look.DisplayName, id = who.ToLowerInvariant() + "-";
                int site = player.Look.SiteSlot;
                for (int k = 0; k < 10; k++)
                {
                    double start = 21600.0 * (1 + 4 * k) + 3000.0 * p;
                    if (k % 2 == 0)
                        player.Fly(Hop(site, id + k, start, who + " Hopper " + k));
                    else if (p == 3 && k == 9)
                        player.Fly(OntoTheMun(id + k, start, who + " Lander", who + " Kerman"));
                    else
                        player.Fly(ToOrbit(site, id + k, start, start + 6000, who + " Orbiter " + k));
                    if (k == 0)
                        player.Reaches("ReachedSpace", start + 160, id + k);
                    else if (k == 1)
                        player.Reaches("Kerbin/Orbit", start + 200, id + k);
                    else if (p == 3 && k == 9)
                        player.Reaches("Mun/Landing", start + 200, id + k).Reaches("Mun/FlagPlant", start + 300, id + k);
                    player.Share("2026-12-" + (10 + k) + "T18:0" + p + ":00Z");
                }
            }
            return race;
        }

        /// <summary>Three rivals with eight flights; Bela and Cora reach space in the same second.</summary>
        private static RaceFolderBuilder ThreeRivals()
        {
            RaceFolderBuilder race = Race();
            race.Player("Ada")
                .Fly(ToOrbit(0, "ada-orbit", 1000, 5000, "Ada One")).Reaches("ReachedSpace", 1160, "ada-orbit")
                .Reaches("Kerbin/Orbit", 1200, "ada-orbit").Share("2026-12-22T18:40:00Z")
                .Fly(PastTheMun("ada-mun", "Ada Two")).Reaches("Mun/Flyby", MunArrivalUT, "ada-mun").Share("2026-12-22T19:20:00Z");
            race.Player("Bela")
                .Fly(Hop(1, "bela-hop", 60, "Bela Hopper")).Reaches("ReachedSpace", 220, "bela-hop").Share("2026-12-22T18:30:00Z")
                .Fly(ToOrbit(1, "bela-orbit", 3000, 9000, "Bela Orbiter")).Reaches("Kerbin/Orbit", 3200, "bela-orbit").Share("2026-12-22T19:00:00Z");
            race.Player("Cora")
                .Fly(Hop(2, "cora-hop", 60, "Cora Hopper")).Reaches("ReachedSpace", 220, "cora-hop").Share("2026-12-22T18:45:00Z")
                .Fly(Hop(2, "cora-second", 700, "Cora Hopper II"), Hop(2, "cora-stage", 740, "Cora Booster")).Share("2026-12-22T18:55:00Z")
                .Fly(ToOrbit(2, "cora-orbit", 20000, 26000, "Cora Orbiter")).Reaches("Kerbin/Orbit", 20200, "cora-orbit").Share("2026-12-22T19:30:00Z");
            return race;
        }

        /// <summary>
        /// The same race: Ada's sync program made conflict copies, Bela's newest standing is half there, and
        /// Cora changed an older standing by hand and then went on with a newer Parsek.
        /// </summary>
        private static RaceFolderBuilder ThreeRivalsWithFaults()
        {
            RaceFolderBuilder race = ThreeRivals();
            race.Players[0].With(RaceFault.ConflictCopies);
            race.Players[1].With(RaceFault.HalfSynced);
            race.Players[2].With(RaceFault.EditedOlder).With(RaceFault.NewerRaceFormat);
            return race;
        }

        /// <summary>One race at two moments: Ada holds the first orbit, then Bela shares an earlier one.</summary>
        private static RaceFolderBuilder Holder(int belaShares)
        {
            RaceFolderBuilder race = Race();
            race.Player("Ada").Fly(ToOrbit(0, "ada-orbit", 3000, 9000, "Ada Orbiter")).Reaches("Kerbin/Orbit", 3200, "ada-orbit")
                .Share("2026-12-22T18:30:00Z");
            RacePlayerBuilder bela = race.Player("Bela").Fly(Hop(1, "bela-hop", 60, "Bela Hopper")).Reaches("ReachedSpace", 220, "bela-hop")
                .Share("2026-12-22T18:40:00Z");
            if (belaShares > 1)
                bela.Fly(ToOrbit(1, "bela-orbit", 1000, 5000, "Bela One")).Reaches("Kerbin/Orbit", 1200, "bela-orbit").Share("2026-12-22T19:10:00Z");
            if (belaShares > 2)
                bela.Fly(OntoTheMun("bela-lander", 70000, "Bela Lander", "Bela Kerman")).Reaches("Mun/Landing", 70200, "bela-lander").Share("2026-12-22T19:40:00Z");
            return race;
        }

        /// <summary>The race ended between Bela's two standings, so only the first counts.</summary>
        private static RaceFolderBuilder EndDateBetween()
        {
            RaceFolderBuilder race = Holder(2);
            return race.EndsAt("2026-12-22T19:00:00Z");
        }

        /// <summary>No retakes: Bela's game had Ada's orbit when Bela shared an earlier one, so Bela's does not count.</summary>
        private static RaceFolderBuilder NoRetakesSeenFirst()
        {
            RaceFolderBuilder race = Holder(2).NoRetakes();
            race.Players[1].Saw(race.Players[0]);
            return race;
        }

        private static StandingMark Mark(string kind, string detail, double ut)
        {
            return new StandingMark { MarkKind = kind, Detail = detail, UT = ut };
        }

        /// <summary>
        /// Every mark that a date can carry in the stock system, in a normal game with "No retakes" whose end has passed
        /// (multiplayer T-40). Ada's debug menu was used before the landing, Bela launched with parts that do not count and
        /// took a first that was known to be Ada's, and Cora has another tech tree and a newer Parsek, and lost the first share.
        /// </summary>
        private static RaceFolderBuilder ScoringMarks()
        {
            RaceFolderBuilder race = new RaceFolderBuilder().NoRetakes().EndsAt("2026-12-22T20:00:00Z");
            RacePlayerBuilder ada = race.Player("Ada")
                .Fly(ToOrbit(0, "ada-orbit", 3000, 9000, "Ada Orbiter")).Reaches("ReachedSpace", 3160, "ada-orbit")
                .Reaches("Kerbin/Orbit", 3200, "ada-orbit").Share("2026-12-22T18:30:00Z")
                .Fly(PastTheMun("ada-mun", "Ada Scout")).Reaches("Mun/Flyby", MunArrivalUT, "ada-mun")
                .Fly(OntoTheMun("ada-lander", 70000, "Ada Lander", "Ada Kerman")).Reaches("Mun/Landing", 70200, "ada-lander")
                .Reaches("Mun/FlagPlant", 70300, "ada-lander").Share("2026-12-22T19:30:00Z")
                .Says(s =>
                {
                    s.Game.TestTooling = true;
                    s.Recordings.Single(r => r.Id == "ada-mun").Tools.Add(Mark(nameof(ToolKind.TestTooling), "seam", MunFlightStartUT));
                    s.SaveMarks.Add(Mark(FactCapture.DebugProgression, "technology", 60000));
                    s.DebugCompletions.Add(new StandingDebugCompletion { MilestoneId = "Minmus/Flyby", UT = 60000 });
                });
            // Every share says it again, as the real one does.
            Action<Standing> hopHasParts = s => s.Recordings.Single(r => r.Id == "bela-hop").Uncounted.AddRange(new[]
            {
                Mark(UncountedPathWalk.WhyOutside, "mod.engine", 60), Mark(UncountedPathWalk.WhyChanged, "probeCoreOcto.v2", 60),
            });
            Action<Standing> notShown = s => s.Milestones.AddRange(new[]
            {
                new StandingMilestone { MilestoneId = "Mun/Flyby", UT = 2000, RecordingId = "bela-lost", Since = 2 },
                new StandingMilestone { MilestoneId = "Mun/Orbit", UT = -1, RecordingId = "bela-orbit", Since = 2 },
            });
            race.Player("Bela")
                .Fly(Hop(1, "bela-hop", 60, "Bela Hopper")).Reaches("ReachedSpace", 220, "bela-hop").Share("2026-12-22T18:40:00Z").Says(hopHasParts)
                .Fly(ToOrbit(1, "bela-orbit", 1000, 5000, "Bela One")).Reaches("Kerbin/Orbit", 1200, "bela-orbit").Share("2026-12-22T19:40:00Z")
                .Saw(ada).Says(hopHasParts).Says(notShown)
                .Fly(Hop(1, "bela-again", 6000, "Bela Hopper II")).Reaches("ReachedSpace", 6160, "bela-again").Share("2026-12-22T20:30:00Z")
                .Saw(ada).Says(hopHasParts).Says(notShown);
            race.Player("Cora")
                .Fly(Hop(2, "cora-hop", 600, "Cora Hopper")).Reaches("ReachedSpace", 760, "cora-hop").Share("2026-12-22T18:45:00Z")
                .Fly(ToOrbit(2, "cora-orbit", 20000, 26000, "Cora Orbiter")).Reaches("Kerbin/Orbit", 20200, "cora-orbit").Share("2026-12-22T19:50:00Z")
                .Says(s =>
                {
                    s.Game.ContentDiffers = RaceDisclosure.DiffersInTree;
                    s.Recordings.Single(r => r.Id == "cora-orbit").Tools.Add(Mark(nameof(ToolKind.ContentDiffers), RaceDisclosure.DiffersInTree, 20000));
                })
                .With(RaceFault.PrunedMiddle);
            return race;
        }

        private const double KerbinTurn = 21549.425183089825;

        /// <summary>
        /// The mission of one flight looped, as every share after it says: the first launch at that date, a ship that ends in orbit drawn on
        /// until the next one leaves.
        /// </summary>
        private static Action<Standing> Loops(string recordingId, double firstUT, double everySeconds, double startUT, double endUT, bool staysInOrbit,
            double? untilUT = null)
        {
            return s =>
            {
                var loop = new StandingLoop
                {
                    TreeId = s.Recordings.Single(r => r.Id == recordingId).TreeId, FirstUT = firstUT, EverySeconds = everySeconds, StartUT = startUT,
                    FromUT = firstUT, UntilUT = untilUT,
                };
                loop.Ships.Add(new StandingLoopShip
                {
                    RecordingId = recordingId, StartUT = startUT, EndUT = endUT, DrawnUntilUT = staysInOrbit ? startUT + everySeconds : endUT,
                });
                s.Loops.Add(loop);
                s.Loops.Sort(StandingLoop.Compare);
            };
        }

        /// <summary>
        /// Two loops of Ada's (RACE-43). Her hop of 400 s leaves again every 600 s from <c>2000</c> on, until she turned the
        /// loop off at <c>3500</c>, 300 s into its third launch; her ship to an orbit leaves again once a turn of Kerbin, from two turns
        /// after its own launch at <c>1000</c>, and stays there until the next one leaves.
        /// </summary>
        private static RaceFolderBuilder FriendLoops()
        {
            RaceFolderBuilder race = Race();
            race.Player("Ada")
                .Fly(Hop(0, "ada-hop", 300, "Ada Hopper")).Reaches("ReachedSpace", 460, "ada-hop").Share("2026-12-22T18:30:00Z")
                .Fly(ToOrbit(0, "ada-ferry", 1000, 5000, "Ada Ferry")).Reaches("Kerbin/Orbit", 1200, "ada-ferry").Share("2026-12-22T19:00:00Z")
                .Says(Loops("ada-hop", 2000, 600, 300, 700, false, 3500))
                .Says(Loops("ada-ferry", 1000 + 2 * KerbinTurn, KerbinTurn, 1000, 5000, true));
            return race;
        }

        // Kerbin's turns and the Mun's way round it come out even about every 25503.6 s, so after this the pad is under the Mun
        // again. A launch each time would leave before the one before it is over.
        private const double MunLoopEvery = 51007.2;

        /// <summary>
        /// The mission of a flight past the Mun looped, told launch by launch as the export does: that many, each the flight turned in
        /// space by as much as the pad has turned since, in three parts, of which the coast is an orbit of the launch's own.
        /// </summary>
        private static Action<Standing> LoopsToTheMun(string recordingId, int launches)
        {
            return s =>
            {
                const double inOrbit = MunFlightStartUT + 200;
                var ship = new StandingLoopWayShip { RecordingId = recordingId };
                ship.Parts.Add(new StandingLoopPart { RecordedUT = MunFlightStartUT, Seconds = 200, Orbit = -1 });
                ship.Parts.Add(new StandingLoopPart { AfterSeconds = 200, RecordedUT = inOrbit, Seconds = MunArrivalUT - inOrbit, Orbit = 0 });
                ship.Parts.Add(new StandingLoopPart
                {
                    AfterSeconds = MunArrivalUT - MunFlightStartUT, RecordedUT = MunArrivalUT, Seconds = 50000 - MunArrivalUT, Orbit = -1,
                });
                var way = new StandingLoopWay();
                way.Ships.Add(ship);
                var loop = new StandingLoop { TreeId = s.Recordings.Single(r => r.Id == recordingId).TreeId, FromUT = MunFlightStartUT + MunLoopEvery };
                loop.LoopWays.Add(way);
                for (int i = 1; i <= launches; i++)
                {
                    var launch = new StandingLoopLaunch
                    {
                        UT = Math.Round(MunFlightStartUT + i * MunLoopEvery, 3), TurnDegrees = Math.Round(360 * i * MunLoopEvery / KerbinTurn % 360, 4),
                    };
                    launch.Orbits.Add(new OrbitSegment
                    {
                        bodyName = "Kerbin", semiMajorAxis = 5600000, eccentricity = 0.875, epoch = inOrbit,
                        argumentOfPeriapsis = PeriapsisOver(AscentEnd(0), inOrbit),
                    });
                    loop.Launches.Add(launch);
                }
                s.Loops.Add(loop);
                s.Loops.Sort(StandingLoop.Compare);
            };
        }

        /// <summary>A loop of Ada's to the Mun (RACE-44): fifteen launches, the first at 73007.2 s, the last at 787108.</summary>
        private static RaceFolderBuilder FriendMunLoop()
        {
            RaceFolderBuilder race = Race();
            race.Player("Ada")
                .Fly(PastTheMun("ada-mun", "Ada Scout")).Reaches("Mun/Flyby", MunArrivalUT, "ada-mun").Share("2026-12-22T18:30:00Z")
                .Says(LoopsToTheMun("ada-mun", 15));
            return race;
        }

        /// <summary>
        /// A game with the communication network in which Ada has one ship in orbit, Bela two and Cora three, each on a circle of its own, all
        /// left there by 8000 s (RACE-65): a probe, a relay and a lander, so that the map's type filters tell them apart.
        /// </summary>
        private static RaceFolderBuilder ThreeFleets()
        {
            RaceFolderBuilder race = Race().WithCommNet();
            int ships = 0;
            foreach (string who in new[] { "Ada", "Bela", "Cora" })
            {
                RacePlayerBuilder player = race.Player(who);
                string id = who.ToLowerInvariant() + "-";
                double first = 1000 + 200 * ships;
                for (int k = 0; k <= player.Look.SiteSlot; k++, ships++)
                {
                    string vessel = who + " " + new[] { "Probe", "Relay", "Lander" }[k];
                    double start = 1000 + 200 * ships;
                    player.Fly(ToOrbit(player.Look.SiteSlot, id + k, start, start + 5000, vessel,
                        VesselSnapshotBuilder.ProbeShip(vessel, 7).WithType(new[] { "Probe", "Relay", "Lander" }[k]), 700000 + 150000 * ships, 0.01));
                }
                player.Reaches("Kerbin/Orbit", first + 200, id + "0").Share("2026-12-22T18:3" + race.Players.Count + ":00Z");
            }
            return race;
        }

        /// <summary>
        /// Three friends with ten loops each (RACE-45): Ada six past the Mun, two hops and two ships to an orbit, Bela and Cora five hops and
        /// five to an orbit. At 99900 and at 999900 s a ship of each is under way.
        /// </summary>
        private static RaceFolderBuilder ThirtyLoops()
        {
            RaceFolderBuilder race = Race();
            int hops = 0;
            foreach (string who in new[] { "Ada", "Bela", "Cora" })
            {
                RacePlayerBuilder player = race.Player(who);
                int site = player.Look.SiteSlot;
                var loops = new List<Action<Standing>>();
                for (int k = 0; k < 10; k++)
                {
                    string id = who.ToLowerInvariant() + "-" + k;
                    double start = 300 + 700 * k;
                    if (who == "Ada" && k >= 4)
                    {
                        player.Fly(PastTheMun(id, who + " Scout " + k));
                        loops.Add(LoopsToTheMun(id, 20));
                    }
                    else if (k % 2 == 0)
                    {
                        player.Fly(Hop(site, id, start, who + " Hopper " + k));
                        loops.Add(Loops(id, 60000 + 20 * hops++, 600, start, start + 400, false));
                    }
                    else
                    {
                        player.Fly(ToOrbit(site, id, start, start + 6000, who + " Orbiter " + k));
                        loops.Add(Loops(id, start + 2 * KerbinTurn, KerbinTurn, start, start + 6000, true));
                    }
                }
                player.Reaches("ReachedSpace", 460, who.ToLowerInvariant() + "-0").Share("2026-12-22T18:3" + race.Players.Count + ":00Z");
                loops.ForEach(loop => player.Says(loop));
            }
            return race;
        }

        /// <summary>
        /// A station in orbit of Kerbin, a flight into the Mun's sphere of influence, and a lander with a flag beside it. The station's
        /// mission is looped, a launch each turn of Kerbin.
        /// </summary>
        private static RaceFolderBuilder RivalStation()
        {
            RaceFolderBuilder race = Race();
            race.Player("Ada")
                .Fly(ToOrbit(0, "ada-station", 1000, 9000, "Ada Station", VesselSnapshotBuilder.RelaySatellite("Ada Station", 7)))
                .Reaches("Kerbin/Orbit", 1200, "ada-station").Share("2026-12-22T18:30:00Z")
                .Fly(PastTheMun("ada-mun", "Ada Scout")).Reaches("Mun/Flyby", MunArrivalUT, "ada-mun").Share("2026-12-22T19:00:00Z")
                .Fly(OntoTheMun("ada-lander", 70000, "Ada Lander", "Ada Kerman")).Reaches("Mun/Landing", 70200, "ada-lander")
                .Reaches("Mun/FlagPlant", 70300, "ada-lander").Share("2026-12-22T19:30:00Z")
                .Says(Loops("ada-station", 1000 + KerbinTurn, KerbinTurn, 1000, 9000, true));
            return race;
        }
    }
}
