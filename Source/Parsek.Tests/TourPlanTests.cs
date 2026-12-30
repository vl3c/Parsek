using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Reading a recorded flight as pieces and arcs (<see cref="TourPlan"/>).</summary>
    public class TourPlanTests
    {
        private const double Day = TourForge.Day;
        private readonly StockTourBodies bodies = new StockTourBodies();

        private TourPlan Read(IReadOnlyList<OrbitSegment> segments, out string reason, params KeyValuePair<string, double>[] grounds)
            => TourPlan.Read(segments, grounds, bodies, double.NegativeInfinity, double.PositiveInfinity, out reason);

        private static KeyValuePair<string, double> Ground(string body, double ut) => new KeyValuePair<string, double>(body, ut);

        private static OrbitSegment Orbit(string body, double sma, double ecc, double from, double until, double inc = 0.0)
            => new OrbitSegment
            {
                bodyName = body, semiMajorAxis = sma, eccentricity = ecc, inclination = inc, startUT = from, endUT = until, epoch = from,
            };

        [Fact]
        public void ASlingshot_IsThreePiecesAndTwoArcs()
        {
            List<OrbitSegment> flown = TourForge.EveThenDuna(bodies);
            TourPlan plan = Read(flown, out string reason, Ground("Kerbin", flown[0].startUT));

            Assert.Null(reason);
            Assert.Equal("Sun", plan.Root);
            Assert.Equal(new[] { "Kerbin", "Eve", "Duna" }, plan.Pieces.Select(p => p.Planet));
            Assert.Equal(2, plan.Arcs.Count);
            Assert.True(plan.PassesOthers);
            Assert.Empty(plan.FreeEnd);

            TourPiece kerbin = plan.Pieces[0], eve = plan.Pieces[1], duna = plan.Pieces[2];
            Assert.False(kerbin.HasEntry);
            Assert.True(kerbin.HasExit);
            Assert.False(duna.HasExit);
            Assert.Equal(plan.Arcs[0].EndUT, eve.EntryUT);
            Assert.Equal(plan.Arcs[1].StartUT, eve.ExitUT);
            Assert.Equal(eve.ExitUT - eve.EntryUT, eve.StaySeconds, 6);
            Assert.InRange(eve.EntryPos.magnitude / bodies.Find("Eve").SoiRadius, 0.999, 1.001);

            // Only the pass that touches nothing may be tipped.
            Assert.True(eve.TurnsFreely);
            Assert.False(kerbin.TurnsFreely);
            Assert.False(duna.TurnsFreely);
        }

        [Fact]
        public void TwoPlanetsOnly_PassNoOther()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            TourPlan plan = Read(flown, out _);
            Assert.False(plan.PassesOthers);
            Assert.Single(plan.Arcs);
        }

        [Fact]
        public void AnArcOfMoreThanOneTurn_IsLookedForAsItsLastPart()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            int sun = flown.FindIndex(s => s.bodyName == "Sun");
            double lap = ReaimLoiterCompressor.OrbitalPeriod(flown[sun].semiMajorAxis, bodies.Find("Sun").Mu);
            double recorded = flown[sun].endUT - flown[sun].startUT;
            for (int i = sun; i < flown.Count; i++)
            {
                OrbitSegment s = flown[i];
                s.startUT += i == sun ? 0.0 : lap;
                s.endUT += lap;
                s.epoch += i == sun ? 0.0 : lap;
                flown[i] = s;
            }
            TourPlan plan = Read(flown, out _);
            Assert.Equal(recorded + lap, plan.Arcs[0].Seconds, 3);
            Assert.Equal(recorded, plan.Arcs[0].PartTurnSeconds, 3);
        }

        [Fact]
        public void AFlightThatNeverStops_EndsFree()
        {
            List<OrbitSegment> flown = TourForge.EveThenDuna(bodies);
            int lastArc = flown.FindLastIndex(s => s.bodyName == "Sun");
            flown.RemoveRange(lastArc + 1, flown.Count - lastArc - 1);
            TourPlan plan = Read(flown, out _);
            Assert.Equal(new[] { "Kerbin", "Eve" }, plan.Pieces.Select(p => p.Planet));
            Assert.Single(plan.Arcs);
            Assert.Single(plan.FreeEnd);
            Assert.True(plan.PassesOthers);
        }

        [Fact]
        public void AMoonOnTheWayIn_TiesThePieceAndHasToFit()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            OrbitSegment stay = flown[flown.Count - 1];
            flown[flown.Count - 1] = Until(stay, stay.startUT + Day);
            flown.Add(Orbit("Ike", 3e5, 1.5, stay.startUT + Day, stay.startUT + 1.2 * Day));
            flown.Add(From(stay, stay.startUT + 1.2 * Day));

            TourPlan plan = Read(flown, out _, Ground("Duna", stay.endUT));
            Assert.Equal(2, plan.Pieces.Count);
            Assert.True(plan.PassesOthers);
            TourPiece duna = plan.Pieces[1];
            Assert.Equal(new[] { "Ike", "Duna" }, duna.Ties.Select(t => t.Body));
            Assert.Equal(new[] { false, true }, duna.Ties.Select(t => t.Ground));
        }

        // The Mun says when the ship leaves its low orbit, and the ground when it launches: a low, round, level orbit between the two is
        // left at any point of a lap, any other low one after whole laps.
        [Theory]
        [InlineData(7e5, 0.01, 0.5, true)]
        [InlineData(7e5, 0.01, 0.5, false, true)]
        [InlineData(7.5e5, 0.05, 0.5, true, false, true)]
        [InlineData(7e5, 0.01, 5.0, true, false, true)]
        [InlineData(7e5, 0.01, 5.0, false, true)]
        [InlineData(7e5, 0.2, 0.5, false)]
        [InlineData(3.453e6, 0.0, 0.0, false)]
        // From the ground straight to the Mun: the way there is no orbit to wait in.
        [InlineData(6.85e6, 0.89, 0.5, false)]
        public void AMoonAtHome_IsMetOutOfItsLowOrbit(double radius, double eccentricity, double inclination, bool waits,
            bool somethingStands = false, bool wholeLaps = false)
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            OrbitSegment way = flown[0];
            double leaves = way.startUT + 1000.0;
            flown[0] = Orbit("Kerbin", radius, eccentricity, way.startUT, leaves, inclination);
            flown.Insert(1, Orbit("Mun", 3e5, 1.5, leaves, leaves + 5000.0));
            flown.Insert(2, From(way, leaves + 5000.0));

            TourPlan plan = TourPlan.Read(flown, new[] { Ground("Kerbin", way.startUT - 500.0) }, bodies, double.NegativeInfinity,
                double.PositiveInfinity, out string reason, alone: (from, until, maySomethingStand) => !somethingStands || maySomethingStand);
            Assert.Null(reason);
            Assert.True(plan.PassesAMoonAtHome);
            // It has a launch at every window like any other flight to one planet.
            Assert.False(plan.PassesOthers);
            Assert.Equal(waits, plan.LowOrbit != null);
            Assert.Equal(waits ? new[] { false } : new[] { true, false }, plan.Pieces[0].Ties.Select(t => t.Ground));
            if (!waits)
                return;
            Assert.Equal(leaves, plan.LowOrbit.LeaveUT);
            Assert.Equal(wholeLaps, plan.LowOrbit.WholeLaps);

            // Every launch has the site and the Mun in place and is clean.
            var search = new TourSearch(plan, bodies);
            for (double from = 3e7; from < 1.2e8; from += 2e7)
            {
                TourAim aim = search.Next(from, 20.0 * 426.0 * Day);
                Assert.True(TourSearch.Fits(aim), aim.CornerDeg + " degrees");
                double wait = aim.LowOrbit?.Seconds ?? 0.0;
                Assert.InRange(wait, 0.0, search.Aimer.MostInLowOrbitSeconds);
                if (wholeLaps)
                    Assert.Equal(Math.Round(wait / plan.LowOrbit.LapSeconds), wait / plan.LowOrbit.LapSeconds, 9);
                Assert.InRange(Math.Abs(search.Aimer.MoonLagDeg(0, plan.Pieces[0].Ties[0], aim.AnchorUT[0], aim.TurnDeg[0])), 0.0, 1e-4);
                Assert.InRange(Math.Abs(search.Aimer.ExactLagDeg(0, plan.LaunchGround.Value, aim.AnchorUT[0] - wait, aim.TurnDeg[0] - aim.LowOrbitDeg)), 0.0, 2e-4);
            }
        }

        // The ship leaves at the end of its laps in the low orbit, also when they are read as two orbits a little apart; where it waits
        // in the first of the two, no launch leaves that time out.
        [Theory]
        [InlineData(1.0003, true)]
        [InlineData(1.02, false)]
        public void TheClockStands_WhereNoLapIsLeftOut(double wider, bool atTheEnd)
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            OrbitSegment way = flown[0];
            double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(7.5e5, 3) / bodies.Find("Kerbin").Mu);
            double leaves = way.startUT + 1000.0, nudge = leaves - 7.0 * lap, starts = nudge - 3.0 * lap;
            flown[0] = Orbit("Kerbin", 7.5e5, 0.01, starts, nudge, 5.0);
            flown.Insert(1, Orbit("Kerbin", 7.5e5 * wider, 0.01, nudge, leaves, 5.0));
            flown.Insert(2, Orbit("Mun", 3e5, 1.5, leaves, leaves + 5000.0));
            flown.Insert(3, From(way, leaves + 5000.0));

            TourPlan plan = TourPlan.Read(flown, new[] { Ground("Kerbin", starts - 500.0) }, bodies, double.NegativeInfinity,
                double.PositiveInfinity, out string reason, alone: (from, until, maySomethingStand) => true);
            Assert.Null(reason);
            Assert.True(plan.LowOrbit.WholeLaps);
            Assert.Equal(atTheEnd ? leaves : nudge, plan.LowOrbit.LeaveUT);
            Assert.Equal(atTheEnd, plan.Pieces[0].Cuts.Count > 0);
            Assert.DoesNotContain(plan.Pieces[0].Cuts, cut => plan.LowOrbit.LeaveUT > cut.StartUT && plan.LowOrbit.LeaveUT <= cut.StartUT + cut.LengthSeconds);
        }

        [Fact]
        public void ALapBetweenTwoThingsThatHaveToBeInPlace_IsKept()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies, 6.0 * Day);
            OrbitSegment stay = flown[flown.Count - 1];
            TourPlan free = Read(flown, out _);
            Assert.NotEmpty(free.Pieces[1].Cuts);
            TourPlan landed = Read(flown, out _, Ground("Duna", stay.endUT));
            Assert.NotEmpty(landed.Pieces[1].Cuts);
            TourPlan twice = Read(flown, out _, Ground("Duna", stay.startUT), Ground("Duna", stay.endUT));
            Assert.Empty(twice.Pieces[1].Cuts);
        }

        [Fact]
        public void WhatIsNotATour_IsRefusedWithItsReason()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            OrbitSegment stay = flown[flown.Count - 1];

            Assert.Null(Read(new List<OrbitSegment>(), out string reason));
            Assert.Equal(TourPlan.ReasonNoOrbits, reason);

            Assert.Null(Read(flown.Where(s => s.bodyName != "Kerbin").ToList(), out reason));
            Assert.Equal(TourPlan.ReasonStartsRoundTheSun, reason);

            Assert.Null(Read(flown.Where(s => s.bodyName == "Kerbin").ToList(), out reason));
            Assert.Equal(TourPlan.ReasonStartsRoundTheSun, reason);

            Assert.Null(Read(flown.Where(s => s.bodyName != "Sun").ToList(), out reason));
            Assert.Equal(TourPlan.ReasonNoCommonParent, reason);

            // Kerbin's own space, Mun and back: Kerbin is the parent, and the flight starts round it.
            Assert.Null(Read(new List<OrbitSegment> { Orbit("Kerbin", 7e5, 0, 0, 100), Orbit("Mun", 3e5, 0, 100, 200) }, out reason));
            Assert.Equal(TourPlan.ReasonStartsRoundTheSun, reason);

            Assert.Null(Read(flown, out reason, Ground("Duna", stay.startUT), Ground("Ike", stay.endUT)));
            Assert.Equal(TourPlan.ReasonTwoGrounds, reason);

            // Ground that never turns comes to no other place, so there is nothing to wait for.
            bodies.Find("Duna").DaySeconds = 0.0;
            Assert.Null(Read(flown, out reason, Ground("Duna", stay.endUT)));
            Assert.Equal(TourPlan.ReasonStillGround, reason);
            Assert.NotNull(Read(flown, out _));

            // A hole in the recording: the first orbit after it is far inside the planet's space.
            var hole = new List<OrbitSegment>(flown);
            hole.RemoveAt(hole.Count - 2);
            Assert.Null(Read(hole, out reason));
            Assert.Equal(TourPlan.ReasonEdge, reason);
        }

        [Fact]
        public void PredictedOrbits_AreNotPartOfTheFlight()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            OrbitSegment guess = Orbit("Sun", 2e10, 0.1, flown[flown.Count - 1].endUT, flown[flown.Count - 1].endUT + Day);
            guess.isPredicted = true;
            flown.Add(guess);
            Assert.Empty(Read(flown, out _).FreeEnd);
        }

        // Out to Duna, some laps there and home.
        private List<OrbitSegment> ThereAndBack(double lapsSeconds, out int round, double eccentricity = 0.05)
        {
            double leave = 5.0e6, there = leave + 6.5e6, back = there + lapsSeconds + 6.0e6;
            Assert.True(bodies.Find("Duna") != null);
            List<OrbitSegment> flown = TourForge.Fly(bodies, new[] { "Kerbin", "Duna", "Kerbin" }, new[] { leave, there, back });
            int enters = flown.FindIndex(s => s.bodyName == "Duna");
            OrbitSegment pass = flown[enters];
            double mid = 0.5 * (pass.startUT + pass.endUT);
            for (int i = enters + 1; i < flown.Count; i++)
                flown[i] = Later(flown[i], lapsSeconds);
            OrbitSegment leaves = Later(From(pass, mid), lapsSeconds);
            flown[enters] = Until(pass, mid);
            flown.Insert(enters + 1, Orbit("Duna", 400000.0, eccentricity, mid, mid + lapsSeconds));
            flown.Insert(enters + 2, leaves);
            round = enters + 1;
            return flown;
        }

        private static OrbitSegment Later(OrbitSegment s, double by) { s.startUT += by; s.endUT += by; s.epoch += by; return s; }

        private TourPlan Read(IReadOnlyList<OrbitSegment> flown, Func<double, double, bool, bool> alone,
            GhostPlaybackLogic.LoopUnit.MemberWindow[] stands, params KeyValuePair<string, double>[] grounds)
        {
            TourPlan plan = TourPlan.Read(flown, grounds, bodies, double.NegativeInfinity, double.PositiveInfinity, out string reason, null, stands, alone);
            Assert.Null(reason);
            return plan;
        }

        [Fact]
        public void LapsAtAPlanetItLeavesAgain_AreAStayOfWholeLaps()
        {
            List<OrbitSegment> flown = ThereAndBack(10 * Day, out int round);
            double lap = ReaimLoiterCompressor.OrbitalPeriod(400000.0, bodies.Find("Duna").Mu);
            TourPlan plan = Read(flown, (from, until, standing) => true, null);

            Assert.Equal(new[] { "Kerbin", "Duna", "Duna", "Kerbin" }, plan.Pieces.Select(p => p.Planet));
            Assert.Equal(new[] { "Kerbin", "Duna", "Kerbin" }, plan.Planets);
            Assert.True(plan.TurnAsOne(1));
            TourStay stay = plan.Arcs[1].Stay;
            Assert.Equal(lap, stay.LapSeconds, 6);
            Assert.Equal(flown[round].startUT, stay.AtUT);
            // One lap is always flown, and the laps are the launch's to leave out, not the piece's.
            Assert.Equal(System.Math.Floor(10 * Day / lap) - 1.0, stay.MostCutSeconds / lap, 6);
            Assert.Empty(plan.Pieces[1].Cuts);
            Assert.Empty(plan.Pieces[2].Cuts);
            Assert.Equal(plan.RecordedGap(1) - stay.MostCutSeconds, plan.LeastGap(1), 6);
            Assert.Equal(plan.Pieces[2].ExitUT - plan.Pieces[1].EntryUT, plan.RecordedGap(1), 3);
            // The two halves turn as one, and nothing holds them to the pole.
            Assert.All(new[] { plan.Pieces[1], plan.Pieces[2] }, p => Assert.True(p.ComesIn && p.GoesOut && p.TurnsFreely));
        }

        // catches: laps left out on a tour counted with an orbit the ship was on for a second, 5 m off after each of them.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LapsOfATour_AreCountedOnTheOrbitTheyWereFlownOn(bool asFlown)
        {
            List<OrbitSegment> flown = ThereAndBack(10 * Day, out int round);
            OrbitSegment stayed = flown[round], left = Until(stayed, stayed.startUT + 0.76);
            left.semiMajorAxis += 0.5;
            flown[round] = From(stayed, left.endUT);
            flown.Insert(round, left);
            // The same wait at home, before it leaves: laps of the first piece and of no stay.
            double mu = bodies.Find("Kerbin").Mu, lapAtHome = ReaimLoiterCompressor.OrbitalPeriod(700000.0, mu), leaves = flown[0].startUT;
            flown.Insert(0, Orbit("Kerbin", 700000.0, 0.0, leaves - 300.4 * lapAtHome + 0.76, leaves));
            flown.Insert(0, Orbit("Kerbin", 700000.5, 0.0, leaves - 300.4 * lapAtHome, leaves - 300.4 * lapAtHome + 0.76));

            TourPlan plan = TourPlan.Read(flown, new KeyValuePair<string, double>[0], bodies, double.NegativeInfinity, double.PositiveInfinity,
                out string reason, alone: (from, until, standing) => true, lapsAsFlown: asFlown);

            Assert.Null(reason);
            // What tells a loop that ran before that it finishes the run under way by the laps it left with.
            Assert.Equal(asFlown, plan.CountsLapsAnew);
            double lap = ReaimLoiterCompressor.OrbitalPeriod(asFlown ? 400000.0 : 400000.5, bodies.Find("Duna").Mu);
            Assert.InRange(plan.Arcs[1].Stay.LapSeconds - lap, -1e-4, 1e-4);
            double home = ReaimLoiterCompressor.OrbitalPeriod(asFlown ? 700000.0 : 700000.5, mu);
            Assert.InRange(Assert.Single(plan.Pieces[0].Cuts).LengthSeconds - 299.0 * home, -0.01, 0.01);
        }

        [Fact]
        public void GroundBeforeTheLaps_TurnsBothHalvesWithIt()
        {
            List<OrbitSegment> flown = ThereAndBack(10 * Day, out int round);
            TourPlan plan = Read(flown, (from, until, standing) => true, null, Ground("Duna", flown[round].startUT - 60.0));
            Assert.True(plan.TurnAsOne(1));
            Assert.Single(plan.Pieces[1].Ties);
            Assert.False(plan.Pieces[1].TurnsFreely);
            Assert.False(plan.Pieces[2].TurnsFreely);
        }

        // A round orbit is left at any point of a lap, so its two halves are turned apart, unless both have something to meet.
        [Theory]
        [InlineData(0.0, false, false, true)]
        [InlineData(0.019, false, false, true)]
        [InlineData(0.021, false, false, false)]
        [InlineData(0.0, true, false, true)]
        [InlineData(0.0, false, true, true)]
        public void ARoundOrbit_IsLeftAtAnyPointOfALap(double eccentricity, bool groundBefore, bool groundAfter, bool any)
        {
            List<OrbitSegment> flown = ThereAndBack(10 * Day, out int round, eccentricity);
            var grounds = new List<KeyValuePair<string, double>>();
            if (groundBefore)
                grounds.Add(Ground("Duna", flown[round].startUT - 60.0));
            if (groundAfter)
                grounds.Add(Ground("Duna", flown[round].endUT + 60.0));
            TourPlan plan = Read(flown, (from, until, standing) => true, null, grounds.ToArray());
            TourStay stay = plan.Arcs[1].Stay;
            Assert.True(plan.IsInOrbit(1));
            Assert.Equal(any, stay.Round.HasValue);
            Assert.Equal(!any, plan.TurnAsOne(1));
            Assert.Equal(!groundBefore && !groundAfter, plan.Pieces[1].TurnsFreely && plan.Pieces[2].TurnsFreely);
            // Without the part of a lap each half keeps the speeds of its own edge.
            Assert.Equal(any, plan.Pieces[1].ExitVel == Vector3d.zero);
            if (!any)
                return;
            double mu = bodies.Find("Duna").Mu;
            BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(flown[round], mu, out BallisticExtrapolator.TwoBodyOrbit orbit);
            BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(stay.Round.Value, mu, out BallisticExtrapolator.TwoBodyOrbit circle);
            Assert.InRange((orbit.GetPositionAtUT(stay.AtUT) - circle.GetPositionAtUT(stay.AtUT)).magnitude, 0.0, 0.1);
            var aim = new TourAim(new double[plan.Pieces.Count]);
            aim.FurtherRoundDeg[1] = 90.0;
            Assert.Equal(90.0 / 360.0 * circle.Period, plan.PartOfALapSeconds(1, aim), 3);
            Assert.Equal(orbit.GetPositionAtUT(stay.AtUT).magnitude, circle.GetPositionAtUT(stay.AtUT + 0.3 * circle.Period).magnitude, 1);
        }

        // Less than 5 degrees is left out; a burn on the way past is a reason to have been there.
        [Theory]
        [InlineData(4.9, 1.0, true)]
        [InlineData(5.1, 1.0, false)]
        [InlineData(1.0, 1.05, true)]
        [InlineData(1.0, 0.85, false)]
        [InlineData(1.0, 1.2, false)]
        public void APass_IsWeak_WhenItHardlyTurnedThePath(double degrees, double faster, bool weak)
        {
            var entry = new Vector3d(800.0, 300.0, 40.0);
            Assert.Equal(weak, TourPlan.IsWeak(entry, TourAimer.RotateZ(entry, degrees) * faster));
        }

        // On the ground no orbit is recorded: down off the way in and up onto the way out it only looks like a pass.
        [Theory]
        [InlineData(null)]
        [InlineData("Dres")]
        [InlineData("Kerbin")]
        public void AWeakPass_IsLeftOut_UnlessTheShipLanded(string on)
        {
            var bodies = new StockTourBodies();
            List<OrbitSegment> flown = TourForge.Fly(
                bodies, new[] { "Kerbin", "Dres", "Kerbin" }, new[] { 43198092.0, 61016660.0, 70800015.0 });
            int at = flown.FindIndex(s => s.bodyName == "Dres");
            double low = flown[at].endUT;
            flown[at] = Until(flown[at], low - 3000.0);
            flown[at + 1] = From(flown[at + 1], low + 3000.0);
            var ground = new List<KeyValuePair<string, double>>();
            if (on != null)
                ground.Add(new KeyValuePair<string, double>(on, low));

            TourPlan plan = TourPlan.Read(
                flown, ground, bodies, double.NegativeInfinity, double.PositiveInfinity, out string reason);

            Assert.True(plan != null, reason);
            Assert.Equal(on == "Dres" ? 0 : 1, plan.LeftOut.Count);
        }

        [Theory]
        [InlineData("another ship is flown then")]
        [InlineData("ground on both sides")]
        [InlineData("a pass")]
        public void AStayThatHasToBeAsRecorded_IsNone(string why)
        {
            int round = 0;
            List<OrbitSegment> flown = why == "a pass" ? TourForge.EveThenDuna(bodies) : ThereAndBack(10 * Day, out round);
            OrbitSegment at = flown[round];
            var grounds = why == "ground on both sides"
                ? new[] { Ground("Duna", at.startUT - 60.0), Ground("Duna", at.endUT + 60.0) } : new KeyValuePair<string, double>[0];
            TourPlan plan = Read(flown, (from, until, standing) => why != "another ship is flown then", null, grounds);
            Assert.All(plan.Arcs, arc => Assert.Null(arc.Stay));
            Assert.Equal(3, plan.Pieces.Count);
        }

        [Theory]
        [InlineData(5.0, false)]
        [InlineData(9000.0, true)]
        public void AStandOnTheGround_IsAStayWhenItIsLongerThanWhatIsAlwaysShown(double seconds, bool isStay)
        {
            List<OrbitSegment> flown = ThereAndBack(10 * Day, out int round);
            double from = flown[round].startUT + 100.0;
            TourPlan plan = Read(flown, null, new[] { new GhostPlaybackLogic.LoopUnit.MemberWindow(from, from + seconds) },
                Ground("Duna", from), Ground("Duna", from + seconds));
            Assert.Equal(isStay ? 4 : 3, plan.Pieces.Count);
            if (!isStay)
                return;
            TourStay stay = plan.Arcs[1].Stay;
            Assert.True(stay.OnTheGround);
            Assert.False(plan.TurnAsOne(1));
            Assert.Equal(from + 0.5 * seconds, stay.AtUT, 6);
            Assert.Equal(seconds - TourStay.KeptOnTheGroundSeconds, stay.MostCutSeconds, 6);
            // Each half has the ground on its own side.
            Assert.All(new[] { plan.Pieces[1], plan.Pieces[2] }, p => Assert.True(Assert.Single(p.Ties).Ground));
        }

        private static OrbitSegment Until(OrbitSegment s, double ut) { s.endUT = ut; return s; }
        private static OrbitSegment From(OrbitSegment s, double ut) { s.startUT = ut; return s; }
    }
}
