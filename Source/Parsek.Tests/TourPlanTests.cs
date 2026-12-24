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

        private static OrbitSegment Until(OrbitSegment s, double ut) { s.endUT = ut; return s; }
        private static OrbitSegment From(OrbitSegment s, double ut) { s.startUT = ut; return s; }
    }
}
