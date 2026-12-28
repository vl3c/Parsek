using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;
using static Parsek.Tests.LoopRules.LandingCompanionTests;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A landing on another planet whose way in passes a moon of it (docs/dev/route-and-loop-rules.md, "A turned way in"; todo
    /// LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET), held to the ten checks of <see cref="LoopCheck"/>.
    /// </summary>
    [Collection("Sequential")]
    public class PastAMoonLandingTests : IDisposable
    {
        private const string Duna3 = "duna3-landing-stock", PastIke = "kerbin-past-ike-duna-landing";

        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public PastAMoonLandingTests()
        {
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private void Listen()
        {
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        private LoopFlight Flown(string name, bool onToday = true)
        {
            LoopFlight f = name.Contains("-past-") ? ForgedFlights.Play(world, name, false) : LoopFlight.Fixture(world, name).Loop();
            if (onToday)
            {
                f.Mission.LoopRules107FromUT = f.Mission.LoopAnchorUT;
                f.Build();
            }
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: the way in drawn through the planet (A10), the moon stepped into or out of (A4, A5), a landing beside its
        // place (A3), a wait at the edge or a jump there, and parts not drawn. Duna and Ike turn together; the Mun and Minmus
        // have laps of their own, so those windows arrive later.
        [Theory]
        [InlineData(PastIke, "Ike", false)]
        [InlineData(Duna3, "Ike", false)]
        [InlineData("duna-past-mun-kerbin-landing", "Mun", true)]
        [InlineData("duna-past-minmus-kerbin-landing", "Minmus", true)]
        public void ItLandsAsRecorded_AndMeetsTheMoon(string name, string moon, bool arrivesLater)
        {
            LoopFlight f = Flown(name);
            ReaimMissionPlan plan = f.Unit.ReaimPlan.Value;
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Equal(new[] { moon }, plan.PassedMoons);
            Assert.NotNull(plan.MoonAim);
            Assert.Equal(arrivesLater, plan.LandingHold.LandsEverySeconds > 0.0);
            LoopCheckReport report = LoopCheck.Run(f, 3);
            Assert.True(!report.Faults.Any(), report.Details());
            Assert.Contains(report.Events, e => e.Kind == "Landing" && e.Body == plan.TargetBody);
        }

        private static FlightForge.Piece FromIkeDown(ForgedFlight f)
            => f.Pieces.Last(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Duna");

        // A piece of the ship that lasts a second, on the ship's own path: it is no member of the loop.
        private static void Drop(LoopWorld world, ForgedFlight f, Recording from, double ut)
        {
            OrbitSegment way = from.OrbitSegments.Last(s => s.bodyName == "Duna" && s.startUT <= ut && s.endUT > ut + 1.0);
            Add(f, Debris(world, f, from, "bit", way, ut), ut + 1.0, TerminalState.Destroyed, "Duna");
        }

        // A stage that leaves the ship on its way to Ike and goes on into Ike's space as the ship does. No member of the loop either.
        internal static void DropBeforeIke(LoopWorld world, ForgedFlight f, double ut)
        {
            List<OrbitSegment> flown = ShipRows(f).SelectMany(r => r.OrbitSegments).OrderBy(s => s.startUT).ToList();
            OrbitSegment way = flown.Single(s => s.bodyName == "Duna" && s.startUT <= ut && s.endUT > ut + 1.0), ike = flown.First(s => s.bodyName == "Ike");
            Recording stage = Debris(world, f, ShipRows(f)[0], "stage", way, ut);
            way.startUT = ut + 1.0;
            ike.endUT -= 100.0;
            stage.OrbitSegments = new List<OrbitSegment> { way, ike };
            Add(f, stage, ike.endUT, TerminalState.Orbiting, "Ike");
        }

        private static void Add(ForgedFlight f, Recording r, double endUT, TerminalState end, string at)
        {
            r.ExplicitEndUT = endUT;
            r.TerminalStateValue = end;
            r.EndpointBodyName = at;
            f.Tree.AddOrReplaceRecording(r);
            f.Committed.Add(r);
        }

        // Its samples of the first second, on the orbit the ship is on.
        private static Recording Debris(LoopWorld world, ForgedFlight f, Recording from, string id, in OrbitSegment way, double ut)
        {
            List<TrajectoryPoint> samples = OnOrbit(world, way, ut, ut + 1.0, 0.25);
            var debris = new Recording
            {
                RecordingId = id, TreeId = from.TreeId, VesselName = id, VesselPersistentId = id == "bit" ? 992u : 993u, RecordedVesselGuid = id + "-launch", IsDebris = true,
                ParentAnchorRecordingId = ShipRows(f)[0].RecordingId, ExplicitStartUT = ut, Points = samples,
            };
            debris.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute, startUT = ut, endUT = ut + 1.0,
                frames = new List<TrajectoryPoint>(samples), checkpoints = new List<OrbitSegment>(),
            });
            return debris;
        }

        // The probe names the first recording of the ship, which ended long before the moon.
        internal static ForgedFlight WithAProbeLetGoAfterIke(LoopWorld world, out double parts)
        {
            ForgedFlight f = ForgedFlights.Make(world, PastIke);
            FlightForge.Piece way = FromIkeDown(f);
            double at = parts = way.StartUT + 0.1 * (way.EndUT - way.StartUT);
            Recording ship = ShipRows(f).Last(r => r.StartUT <= at);
            LetGo(f, at)[0].ParentAnchorRecordingId = ShipRows(f)[0].RecordingId;
            Drop(world, f, ship, at);
            return f;
        }

        /// <summary>The flight past Ike with a stage let go on the way there ("before-the-moon") or on the way from it, and in the last
        /// case by a ship that was flown there: it has samples for some seconds and no orbit ("from-a-ship-on-no-orbit").</summary>
        internal static ForgedFlight LettingGo(LoopWorld world, string where, out double parts)
        {
            if (where == "before-the-moon")
            {
                ForgedFlight before = ForgedFlights.Make(world, PastIke);
                FlightForge.Piece toIke = before.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Duna");
                parts = 0.5 * (toIke.StartUT + toIke.EndUT);
                DropBeforeIke(world, before, parts);
                return before;
            }
            ForgedFlight f = WithAProbeLetGoAfterIke(world, out parts);
            if (where == "from-a-ship-on-no-orbit")
                HasSamplesAlone(world, f, parts - 4.0, parts + 4.0);
            return f;
        }

        private static void HasSamplesAlone(LoopWorld world, ForgedFlight f, double fromUT, double untilUT)
        {
            Recording ship = ShipRows(f).Last(r => r.StartUT <= fromUT && r.OrbitSegments.Exists(s => s.startUT < fromUT && s.endUT > untilUT));
            OrbitSegment way = ship.OrbitSegments.Last(s => s.startUT < fromUT && s.endUT > untilUT);
            List<TrajectoryPoint> samples = OnOrbit(world, way, fromUT, untilUT, 0.5);
            ship.OrbitSegments = Without(ship.OrbitSegments);
            ship.TrackSections = ship.TrackSections.SelectMany(s =>
            {
                if (!(s.startUT < fromUT && s.endUT > untilUT))
                    return new[] { s };
                TrackSection before = s, after = s;
                before.endUT = fromUT;
                after.startUT = untilUT;
                before.checkpoints = Without(s.checkpoints).FindAll(o => o.endUT <= fromUT);
                after.checkpoints = Without(s.checkpoints).FindAll(o => o.startUT >= untilUT);
                return new[] { before, new TrackSection
                {
                    environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute, startUT = fromUT, endUT = untilUT,
                    frames = samples, checkpoints = new List<OrbitSegment>(),
                }, after };
            }).ToList();
            ship.Points = ship.Points.Concat(samples).OrderBy(p => p.ut).ToList();

            List<OrbitSegment> Without(List<OrbitSegment> orbits) => (orbits ?? new List<OrbitSegment>()).SelectMany(s =>
            {
                if (!(s.startUT < fromUT && s.endUT > untilUT))
                    return new[] { s };
                OrbitSegment before = s, after = s;
                before.endUT = fromUT;
                after.startUT = untilUT;
                return new[] { before, after };
            }).ToList();
        }

        private static List<TrajectoryPoint> OnOrbit(LoopWorld world, in OrbitSegment way, double fromUT, double untilUT, double step)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation body = ((IStationGeometrySource)world.Bodies).BodyRotationOf(way.bodyName).Value;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(way, body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            var samples = new List<TrajectoryPoint>();
            for (int i = 0; fromUT + step * i <= untilUT + 1e-6; i++)
            {
                double at = fromUT + step * i;
                Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(orbit.GetPositionAtUT(at), body, at, out double lat, out double lon, out double alt));
                samples.Add(new TrajectoryPoint { ut = at, bodyName = way.bodyName, latitude = lat, longitude = lon, altitude = alt, rotation = UnityEngine.Quaternion.identity });
            }
            return samples;
        }

        // catches: a moon missed because a probe let go on the way from it holds the ship to its recorded path; a probe, or a piece that is no
        // member of the loop, left on the recorded path while the ship is on its new one; a landing beside its place.
        [Fact]
        public void WhatIsLetGoAfterTheMoon_GoesAlong_AndEachLandsAsRecorded()
        {
            Listen();
            ForgedFlight f = WithAProbeLetGoAfterIke(world, out double parts);
            FlightForge.Piece way = FromIkeDown(f);
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            l.Mission.LoopRules107FromUT = l.Mission.LoopAnchorUT;
            l.Build();
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.NotNull(l.Unit.ReaimPlan.Value.MoonAim);
            Assert.Contains(log, s => s.Contains("lands on Duna past Ike") && s.Contains("letGoBy="));

            LoopCheckReport report = LoopCheck.Run(l, 4);
            Assert.True(!report.Faults.Any(), report.Details());
            Assert.InRange(Apart(l, Over(parts, way.EndUT - 60.0), 4), 0.0, 1.0);
            Assert.InRange(OffTheGround(l, 4, out int landed), 0.0, 1.0);
            Assert.Equal(2, landed);

            var view = new ReplayProbe(l);
            int bit = l.Committed.FindIndex(r => r.RecordingId == "bit");
            Assert.DoesNotContain(bit, l.Unit.MemberIndices);
            for (long k = 0; k < 4; k++)
            {
                double live = LiveAt(l, k, parts + 0.5);
                var shown = new List<ProbeGhost>();
                view.Member(bit, live, shown);
                ProbeGhost piece = Assert.Single(shown);
                Assert.True(piece.Placed, piece.Reason);
                Assert.InRange((piece.Pos - Drawn(l, view, live, false).Pos).magnitude, 0.0, 5.0);
            }
        }

        // catches: a stage let go on the way to the moon put beside its ship twice, as the piece of the landing it is and as one that is
        // no member of the loop, so that it is off by the whole step to the new coast; and its path worked out anew in every frame.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStageLetGoBeforeTheMoon_IsBesideItsShip(bool route)
        {
            ForgedFlight f = ForgedFlights.Make(world, PastIke);
            FlightForge.Piece toIke = f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Duna");
            double parts = 0.5 * (toIke.StartUT + toIke.EndUT);
            DropBeforeIke(world, f, parts);
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            l.Mission.LoopRules107FromUT = l.Mission.LoopAnchorUT;
            l.Mission.IsRouteOwned = route;
            l.Build();
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.NotNull(l.Unit.ReaimPlan.Value.MoonAim);
            int stage = l.Committed.FindIndex(r => r.RecordingId == "stage");
            Assert.DoesNotContain(stage, l.Unit.MemberIndices);
            Assert.True(l.Unit.ReaimPlan.Value.TryGetSubstitutedPiece("stage", out _, out _, out _));

            var view = new ReplayProbe(l);
            for (long k = 0; k < 4; k++)
            {
                // The ship of a route burns for the moon as soon as they have parted, by up to 10 m/s here.
                double live = LiveAt(l, k, parts + (route ? 0.1 : 0.5));
                var shown = new List<ProbeGhost>();
                view.Member(stage, live, shown);
                ProbeGhost piece = Assert.Single(shown);
                Assert.True(piece.Placed, piece.Reason);
                Assert.InRange((piece.Pos - Drawn(l, view, live, false).Pos).magnitude, 0.0, 1.0);
                Assert.Same(Points(live), Points(live + 0.02));
            }

            List<TrajectoryPoint> Points(double live)
            {
                var rows = new List<IPlaybackTrajectory>(l.Committed);
                ParsekFlightPlaybackHost.SubstituteLaterPieces(l.Unit, live, rows);
                return rows[stage].Points;
            }
        }

        // catches: a supply route whose ship is on another path than before, until routes take the rules of 1.0.7 together.
        [Fact]
        public void ARoute_IsBackOnItsRecordedPathBeforeItLetsAnythingGo()
        {
            Listen();
            ForgedFlight f = WithAProbeLetGoAfterIke(world, out double parts);
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            l.Mission.LoopRules107FromUT = l.Mission.LoopAnchorUT;
            l.Mission.IsRouteOwned = true;
            log.Clear();
            l.Build();
            Assert.NotNull(l.Unit.ReaimPlan.Value.MoonAim);
            string aimed = log.Single(s => s.Contains("lands on Duna past Ike") && s.Contains("aimed=["));
            Assert.DoesNotContain("letGoBy=", aimed);
            MatchCollection back = Regex.Matches(aimed, @"from ship=\d+ burnUT=([0-9.]+)");
            Assert.NotEmpty(back);
            Assert.All(back.Cast<Match>(), m => Assert.True(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) <= parts, aimed));
        }

        // Two moons are not aimed at together with the landing place: the landing is turned for its place, and the moons are
        // passed where they are not.
        // catches: such a landing left waiting at the edge and drawn through the planet.
        [Fact]
        public void PastTwoMoons_ItStillLandsAsRecorded_AndNotThroughThePlanet()
        {
            Listen();
            LoopFlight f = Flown("duna-past-minmus-mun-kerbin-landing");
            ReaimMissionPlan plan = f.Unit.ReaimPlan.Value;
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Null(plan.MoonAim);
            Assert.Contains(log, l => l.Contains("lands on Kerbin past Minmus,Mun: turned for the landing place alone") && l.Contains("reason=several-moons"));
            LoopCheckReport report = LoopCheck.Run(f, 3);
            Assert.True(report.Faults.All(c => c == "A4" || c == "A5"), report.Details());
            Assert.Equal(CheckVerdict.Ok, report.Verdict("A10"));
            Assert.Equal(CheckVerdict.Ok, report.Verdict("A3"));
        }

        // catches: a loop of 1.0.6 whose ship is moved to another path, or lands at another time, at the update; and one that
        // never takes the new path.
        [Theory]
        [InlineData(PastIke)]
        [InlineData(Duna3)]
        public void ALoopUnderWay_FinishesItsRunOnTheOldPath_ThenTurns(string name)
        {
            LoopFlight f = Flown(name);
            Assert.Null(f.Unit.EarlierRun);
            Mission m = f.Mission;
            // As 1.0.6 flies it: today's rules begin long after the time looked at.
            m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            f.Build();
            GhostPlaybackLogic.LoopUnit old = f.Unit.EarlierRun.Unit;
            Assert.False(old.ReaimPlan.Value.LandingTurnEligible);
            Assert.Equal(OrbitArrivalTurn.ReasonMoonPass, old.ReaimPlan.Value.LandingTurnDecline);
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, f.NowUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, launchUT + 1.0, out _, out double endUT));

            double loadUT = launchUT + 0.6 * (endUT - launchUT);
            m.LoopRules107FromUT = loadUT;
            f.Build();
            Assert.Equal(endUT, f.Unit.EarlierRun.UntilUT, 2);
            Assert.False(f.Unit.At(loadUT).ReaimPlan.Value.LandingTurnEligible);
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(f.Unit.At(loadUT), loadUT), 1);
            Assert.True(f.Unit.At(endUT + 1.0).ReaimPlan.Value.LandingTurnEligible);
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(f.Unit, endUT) >= endUT);

            // Loaded again later it says the same.
            LoopFlight again = f.Reload(loadUT + 60.0);
            Assert.Equal(endUT, again.Unit.EarlierRun.UntilUT, 2);
        }

        // catches: a loop of 1.0.5 updated to 1.0.6 and then to today within one run, whose ship jumps to a launch that never
        // was at the second update, or whose next launches move because the first update is forgotten.
        [Theory]
        [InlineData("duna-one-recorded")]
        [InlineData(PastIke)]
        public void ARunOf105_StillInTheAirAtTheSecondUpdate_IsFinishedAsItWas(string name)
        {
            LoopFlight f = Flown(name);
            Mission m = f.Mission;
            m.LoopTrueWindowsFromUT = m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            f.Build();
            GhostPlaybackLogic.LoopUnit of105 = f.Unit.EarlierRun.Unit;
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(of105, f.NowUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(of105, launchUT + 1.0, out _, out double endUT));

            m.LoopTrueWindowsFromUT = launchUT + 0.3 * (endUT - launchUT);
            m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            f.Build();
            double updateUT = launchUT + 0.6 * (endUT - launchUT);
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(f.Unit.At(updateUT), updateUT), 1);

            m.LoopRules107FromUT = updateUT;
            f.Build();
            foreach (double part in new[] { 0.6, 0.8, 0.99 })
            {
                double ut = launchUT + part * (endUT - launchUT);
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(f.Unit.At(ut), ut, out double flownUT, out double overUT));
                Assert.Equal(launchUT, flownUT, 1);
                Assert.Equal(endUT, overUT, 1);
            }
            Assert.Equal(endUT, f.Unit.EarlierRun.UntilUT, 1);
            Assert.True(f.Unit.At(endUT + 1.0).ReaimPlan.Value.LandingTurnEligible);
        }

        // catches: the launches after a run of 1.0.5 that was over before the second update counted as if 1.0.6 had always run.
        // Several ships of the Duna fixture were in the air at once until 1.0.6.
        [Theory]
        [InlineData(PastIke)]
        [InlineData(Duna3)]
        public void ARunOf105_OverBeforeTheSecondUpdate_LeavesTheNextLaunchWhereItWas(string name)
        {
            LoopFlight f = Flown(name);
            Mission m = f.Mission;
            m.LoopTrueWindowsFromUT = m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            f.Build();
            m.LoopTrueWindowsFromUT = GhostPlaybackLogic.NextLoopLaunchUT(f.Unit.EarlierRun.Unit, f.NowUT) + 3e6;
            f.Build();
            GhostPlaybackLogic.LoopUnit of106 = f.Unit.EarlierRun.Unit;
            double overUT = Math.Max(m.LoopTrueWindowsFromUT, of106.EarlierRun.UntilUT) + 1.0;
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(of106, overUT);

            m.LoopRules107FromUT = overUT;
            f.Build();
            Assert.InRange(GhostPlaybackLogic.NextLoopLaunchUT(f.Unit, overUT), nextUT - Day, nextUT + Day);
        }

        // The recorded time each ship of the loop is at, the recorded flight's and the further ones' alike.
        private static List<double> ShipsAt(LoopFlight f, double ut)
        {
            var all = new List<LoopFlight> { f };
            all.AddRange(Enumerable.Range(1, f.Ships - 1).Select(f.FurtherShip));
            return all.SelectMany(l => FirstPassLandingTests.ShipsAt(l, ut).Values.Take(1)).ToList();
        }

        // 1.0.6 sent two ships in turn: the first at 83025211, 122315611, 161606011, the second at 102681211, 141971611. The
        // numbers are that version's own, read off its code: a loop imitated by today's would lack what is lost today.
        // catches: the second ship gone at the update, or sent on another launch; one launch flown by two ships after it.
        [Theory]
        [InlineData(102682211.0, 102681211.0)] // the recorded flight lands soon after: it must not take the same launch
        [InlineData(103681211.0, 102681211.0)]
        [InlineData(107673389.0, 102681211.0)]
        [InlineData(142988347.0, 141971611.0)]
        [InlineData(84025211.0, 83025211.0)]
        public void TheSecondShipOfALoopOf106_FliesToItsEnd(double updateUT, double launchUT)
        {
            LoopFlight f = Flown(Duna3);
            Assert.True(f.Ships > 1);
            Mission m = f.Mission;
            m.LoopTrueWindowsFromUT = m.LoopAnchorUT;
            m.LoopRules107FromUT = updateUT;
            f = f.Reload(updateUT);
            double recordedUT = Assert.Single(ShipsAt(f, updateUT));
            // Whole laps round Duna are left out of the replay: early in the flight there are none yet.
            if (updateUT - launchUT < 2e6)
                Assert.Equal(f.Unit.EarlierRun.LoopOf106.Value.SpanStartUT + updateUT - launchUT, recordedUT, 0);
            Assert.Single(ShipsAt(f, updateUT + 1e6));
            foreach (double later in new[] { 1.3e7, 3.3e7, 5.3e7, 7.3e7 })
                for (double ut = updateUT + later; ut < updateUT + later + 2e7; ut += 2e6)
                {
                    List<double> ships = ShipsAt(f, ut);
                    Assert.True(ships.Count == ships.Select(x => Math.Round(x / 1e5)).Distinct().Count(), ut + ": " + string.Join(", ", ships));
                }
            Assert.Equal(ShipsAt(f, updateUT + 1e6), ShipsAt(f.Reload(updateUT + 60.0), updateUT + 1e6));
        }

        // catches: the launch the recorded flight finishes from 1.0.5 flown by the further ship as well.
        [Fact]
        public void AfterTwoUpdates_NoLaunchIsFlownByTwoShips()
        {
            LoopFlight f = Flown(Duna3);
            Mission m = f.Mission;
            m.LoopTrueWindowsFromUT = m.LoopAnchorUT + 0.3 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
            foreach (double updateUT in new[] { 182378108.0, 185321021.0, 220635979.0, 226521805.0 })
            {
                m.LoopRules107FromUT = updateUT;
                f = f.Reload(updateUT);
                Assert.Single(ShipsAt(f, updateUT));
                Assert.True(ShipsAt(f, updateUT + 1e6).Count <= 1);
            }
        }

        private const double Day = 21549.425, MunLap = 138984.4;

        // catches: a wait for the wrong clock, a turn the moon is not in place at, or time cut after the moon left out of it.
        [Theory]
        [InlineData(0.0)]
        [InlineData(7714.6)]
        public void TheClock_HasTheGroundInPlaceAtEveryTurn_AndTheMoonAtItsOwn(double cutSeconds)
        {
            var clock = new PassedMoonClock(Day, cutSeconds, MunLap, MunLap, psi => psi, moon => moon);
            for (int w = 0; w < 5; w++)
            {
                double shift = 1.9e7 * (w + 1) + 1234.5;
                foreach (double psi in new[] { -120.0, -1.0, 37.0, 179.0 })
                {
                    double wait = clock.WaitSeconds(shift, psi);
                    Assert.InRange(wait, 0.0, Day + 1.0);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180((shift + wait - cutSeconds) / Day * 360.0 - psi)), 0.0, 1e-3);
                }
                IReadOnlyList<double> turns = clock.Turns(shift);
                Assert.NotEmpty(turns);
                foreach (double psi in turns)
                {
                    double wait = clock.WaitSeconds(shift, psi);
                    Assert.InRange(wait, 0.0, MunLap);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180((shift + wait - cutSeconds) / Day * 360.0 - psi)), 0.0, 1e-3);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180((shift + wait) / MunLap * 360.0 - psi)), 0.0, 1e-3);
                }
            }
            Assert.Empty(new PassedMoonClock(Day, cutSeconds).Turns(1.9e7));
        }
    }
}
