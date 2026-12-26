using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>What a tour flies beside a station that goes round the Sun: which orbits belong to it, and how a launch
    /// draws them where the station has come to (<see cref="TourStationVisit"/>).</summary>
    public class TourStationVisitTests
    {
        private const double Mu = 1.1723328e18, Dock = 1e7, Undock = Dock + 5000.0, Hours = 10800.0, Later = 3.3e7;
        private const uint Pid = 7u;
        private readonly TwoBodyOrbit goes;
        private readonly TourStation station;

        public TourStationVisitTests()
        {
            Vector3d at = new Vector3d(16e9, 0.0, 0.0);
            TwoBodyOrbit.TryCreate(at, new Vector3d(0.0, Math.Sqrt(Mu / 16e9), 300.0), Mu, 0.0, out goes);
            goes.GetStateAtUT(Dock, out Vector3d place, out _);
            station = TourStation.RoundTheRoot(Pid, "Sun", goes, 0.0, Dock, place);
        }

        // An orbit on which the ship is at an offset from the station at a time, and this much faster in space.
        private OrbitSegment Beside(double ut, Vector3d offset, Vector3d faster, double from, double until)
        {
            goes.GetStateAtUT(ut, out Vector3d place, out Vector3d velocity);
            TwoBodyOrbit.TryCreate(place + offset, velocity + faster, Mu, ut, out TwoBodyOrbit orbit);
            return BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Sun", from, until);
        }

        private Vector3d OffsetOn(in OrbitSegment s, double ut, double later = 0.0)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, Mu, out TwoBodyOrbit ship));
            ship.GetStateAtUT(ut, out Vector3d at, out _);
            goes.GetStateAtUT(ut + later, out Vector3d place, out _);
            return at - place;
        }

        private static OrbitSegment Near(string body, double from, double until)
            => new OrbitSegment { bodyName = body, startUT = from, endUT = until, semiMajorAxis = 1e6, eccentricity = 0.1 };

        private TourTie Tie(double ut, bool undocks, TourStation of = null)
            => new TourTie { Body = "Sun", RecordedUT = ut, Undocks = undocks, Station = of ?? station };

        // The way there, 540 km closed in at 50 m/s over three hours, 3 km at 5 m/s, docked, off at 20 m/s, the way on.
        private List<OrbitSegment> ThereAndOn()
        {
            Vector3d drift = new Vector3d(50.0, 0.0, 0.0), slow = new Vector3d(5.0, 0.0, 0.0), last = new Vector3d(-3000.0, 0.0, 0.0);
            OrbitSegment closing = Beside(Dock - 600.0, last, drift, Dock - Hours, Dock - 600.0);
            Vector3d begins = OffsetOn(closing, Dock - Hours);
            OrbitSegment leaving = Beside(Undock, Vector3d.zero, new Vector3d(0.0, 20.0, 0.0), Undock, Undock + Hours);
            return new List<OrbitSegment>
            {
                Near("Kerbin", 0.0, 1e5),
                Beside(Dock - Hours, begins, new Vector3d(700.0, 300.0, 0.0), 1e5, Dock - Hours),
                closing,
                Beside(Dock - 600.0, last, slow, Dock - 600.0, Dock),
                leaving,
                Beside(Undock + Hours, OffsetOn(leaving, Undock + Hours), new Vector3d(-400.0, 600.0, 0.0), Undock + Hours, 2e7),
                Near("Duna", 2e7, 2.1e7),
            };
        }

        // catches: the hours of closing in taken for a part of the way there, which a launch flies through empty space; and the
        // way there taken for a part of the visit.
        [Fact]
        public void TheSlowOrbits_BelongToTheVisit()
        {
            List<OrbitSegment> segments = ThereAndOn();
            TourStationVisit visit = Assert.Single(TourStationVisit.TakeOut(
                segments, new[] { Tie(Undock, true), Tie(Dock, false) }, "Sun", Mu, out string reason));
            Assert.Null(reason);
            Assert.Equal(Dock - Hours, visit.FromUT, 3);
            Assert.Equal(Undock + Hours, visit.UntilUT, 3);
            Assert.Equal(3, visit.Coasts.Count);
            Assert.Equal(new[] { "Kerbin", "Sun", "station-7", "Sun", "Duna" }, segments.Select(s => s.bodyName));
            Assert.InRange(visit.EntryVel.magnitude, 700.0, 900.0);
            Assert.InRange(visit.ExitVel.magnitude, 600.0, 800.0);
            KeyValuePair<double, double> docked = Assert.Single(visit.Docked);
            Assert.Equal(Dock, docked.Key);
            Assert.Equal(Undock, docked.Value);
            TourStay stay = visit.LongestDocked((from, until, quiet) => true);
            Assert.True(stay.IsBesideAStation && !stay.IsLaps);
            Assert.InRange(stay.FromUT, Dock, Dock + 2.0);
            Assert.InRange(stay.UntilUT, Undock - 2.0, Undock);
            Assert.Null(visit.LongestDocked((from, until, quiet) => false));
        }

        // catches: a ship drawn beside where the station was, a gap between two of its orbits, one that is not at the station when it docks.
        [Fact]
        public void ALaunch_DrawsThemWhereTheStationIsThen()
        {
            List<OrbitSegment> segments = ThereAndOn();
            TourStationVisit visit = TourStationVisit.TakeOut(segments, new[] { Tie(Dock, false), Tie(Undock, true) }, "Sun", Mu, out _)[0];
            var drawn = new List<OrbitSegment>();
            visit.AddOrbits(drawn, visit.Coasts, null, true, visit.FromUT, visit.UntilUT, Later, "Sun");
            Assert.Equal(visit.FromUT, drawn[0].startUT, 3);
            Assert.Equal(visit.UntilUT, drawn[drawn.Count - 1].endUT, 3);
            for (int i = 1; i < drawn.Count; i++)
            {
                double at = drawn[i].startUT;
                Assert.Equal(drawn[i - 1].endUT, at, 3);
                double gap = (OffsetOn(drawn[i], at, Later) - OffsetOn(drawn[i - 1], at, Later)).magnitude;
                Assert.True(gap < 10.0, "a gap of " + gap.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " m at " + at);
            }
            Assert.InRange(OffsetOn(drawn.Last(s => s.startUT < Dock), Dock, Later).magnitude, 0.0, 10.0);
            Assert.InRange(OffsetOn(drawn.Single(s => s.startUT == Dock), Undock, Later).magnitude, 0.0, 10.0);
            // As far from it as it was, and turned along with its orbit.
            Assert.InRange(OffsetOn(drawn[0], visit.FromUT, Later).magnitude, 0.99 * visit.EntryPos.magnitude, 1.01 * visit.EntryPos.magnitude);
            Assert.InRange((OffsetOn(drawn[0], visit.FromUT, Later) - visit.AsThen(visit.EntryPos, visit.FromUT, visit.FromUT + Later)).magnitude, 0.0, 1.0);
        }

        // The way from the station as its samples have it: ten minutes adrift, a burn of a minute, and off.
        private double Away(double ut)
        {
            double t = ut - Undock, drift = 0.5 * Math.Min(t, 600.0), burn = Math.Min(Math.Max(t - 600.0, 0.0), 60.0);
            return drift + 0.5 * 15.0 * burn * burn + 900.0 * Math.Max(t - 660.0, 0.0);
        }

        private TourShipPlaces Samples(double from, double until, params double[] cuts) => new TourShipPlaces((double ut, out double readUT, out Vector3d place) =>
        {
            readUT = ut;
            goes.GetStateAtUT(ut, out place, out Vector3d velocity);
            place += Away(ut) * velocity.normalized;
            return ut >= from && ut <= until;
        }, cuts.Concat(new[] { until }).Select((end, i) => new KeyValuePair<double, double>(i == 0 ? from : cuts[i - 1], end)).ToList());

        // catches: a ship that leaves the station in one straight line at the average speed, its engines dark.
        [Fact]
        public void WhatWasSampledBesideIt_IsFlownAsItWas()
        {
            List<OrbitSegment> segments = ThereAndOn();
            segments.RemoveAll(s => s.startUT >= Undock && s.startUT < 2e7);
            goes.GetStateAtUT(Undock + 720.0, out _, out Vector3d velocity);
            segments.Insert(4, Beside(Undock + 720.0, Away(Undock + 720.0) * velocity.normalized, 900.0 * velocity.normalized, Undock + 720.0, 2e7));
            TourStationVisit visit = TourStationVisit.TakeOut(
                segments, new[] { Tie(Dock, false), Tie(Undock, true) }, "Sun", Mu, out _, Samples(Undock, Undock + 720.0))[0];
            var drawn = new List<OrbitSegment>();
            visit.AddOrbits(drawn, visit.Coasts, visit.Own, true, visit.FromUT, visit.UntilUT, Later, "Sun");
            Assert.InRange(drawn.Count, 5, 80);
            for (double ut = Undock + 5.0; ut < Undock + 715.0; ut += 10.0)
                Assert.InRange(OffsetOn(drawn.First(s => s.endUT >= ut), ut, Later).magnitude - Away(ut), -10.0 - 0.01 * Away(ut), 10.0 + 0.01 * Away(ut));
        }

        // A craft towed home from there: docked, ten minutes later the pair burns, and no undock was flown.
        // The burn is a section of its own.
        // catches: a pair that hangs still through its burn and then jumps; one that undocks at Kerbin taken for a stay of years; one
        // that undocks on another orbit round the Sun, and with it all that was flown before left out.
        [Theory]
        [InlineData()]
        [InlineData(Undock + 600.0, Undock + 660.0)]
        public void AStationTakenAlong_GoesAsThePairWent(params double[] cuts)
        {
            List<OrbitSegment> Flown()
            {
                List<OrbitSegment> segments = ThereAndOn();
                segments.RemoveAll(s => s.startUT >= Undock && s.startUT < 2e7);
                goes.GetStateAtUT(Undock + 720.0, out _, out Vector3d velocity);
                segments.Insert(4, Beside(Undock + 720.0, Away(Undock + 720.0) * velocity.normalized, 900.0 * velocity.normalized, Undock + 720.0, 2e7));
                return segments;
            }
            TourStationVisit visit = TourStationVisit.TakeOut(
                Flown(), new[] { Tie(Dock, false) }, "Sun", Mu, out _, Samples(Undock, Undock + 720.0, cuts))[0];
            var drawn = new List<OrbitSegment>();
            visit.AddOrbits(drawn, visit.Coasts, visit.Own, true, visit.FromUT, visit.UntilUT, Later, "Sun");
            for (double ut = Undock + 5.0; ut < Undock + 715.0; ut += 10.0)
                Assert.InRange(OffsetOn(drawn.First(s => s.endUT >= ut), ut, Later).magnitude - Away(ut), -10.0 - 0.01 * Away(ut), 10.0 + 0.01 * Away(ut));
            Assert.Equal(visit.ExitPos.magnitude, OffsetOn(drawn[drawn.Count - 1], visit.UntilUT, Later).magnitude, 0);

            foreach (double undocked in new[] { 2.05e7, 1.5e7 })
            {
                List<OrbitSegment> segments = Flown();
                int cut = segments.FindIndex(s => s.startUT < undocked && s.endUT > undocked && s.bodyName == "Sun");
                if (cut >= 0)
                {
                    // An undock ends a recording, and with it the orbit.
                    OrbitSegment rest = segments[cut], before = rest;
                    before.endUT = rest.startUT = undocked;
                    segments[cut] = before;
                    segments.Insert(cut + 1, rest);
                }
                Assert.Null(TourStationVisit.TakeOut(
                    segments, new[] { Tie(Dock, false), Tie(undocked, true) }, "Sun", Mu, out string reason, Samples(Undock, Undock + 720.0)));
                Assert.Equal(TourPlan.ReasonStationAndMore, reason);
            }
        }

        // A stage left 20 km out has nothing but its samples, and before and after them it is not there.
        // catches: such a stage drawn in the middle of the station, for as long as the ship is near it.
        [Fact]
        public void AnotherShip_IsDrawnWhereItWas_AndNowhereElse()
        {
            TourStationVisit visit = TourStationVisit.TakeOut(ThereAndOn(), new[] { Tie(Dock, false), Tie(Undock, true) }, "Sun", Mu, out _)[0];
            var drawn = new List<OrbitSegment>();
            visit.AddOrbits(drawn, new List<OrbitSegment>(), null, false, Dock - 300.0, Undock + 100.0, Later, "Sun");
            Assert.Empty(drawn);
            visit.AddOrbits(drawn, new List<OrbitSegment>(), Samples(Undock + 610.0, Undock + 700.0), false, Dock - 300.0, visit.UntilUT, Later, "Sun");
            Assert.Equal(Undock + 610.0, drawn[0].startUT, 3);
            Assert.Equal(Undock + 700.0, drawn[drawn.Count - 1].endUT, 3);
            Assert.InRange(OffsetOn(drawn[drawn.Count - 1], Undock + 700.0, Later).magnitude, 0.99 * Away(Undock + 700.0), 1.01 * Away(Undock + 700.0));
        }

        // Between two visits of one station the ship was away.
        // catches: the whole flight in between taken for one long stay beside it.
        [Fact]
        public void AStationVisitedTwice_IsTwoVisits()
        {
            double back = 3e7;
            List<OrbitSegment> segments = ThereAndOn();
            segments.Add(Beside(back, Vector3d.zero, new Vector3d(500.0, 0.0, 0.0), 2.1e7, back));
            List<TourStationVisit> visits = TourStationVisit.TakeOut(
                segments, new[] { Tie(Dock, false), Tie(Undock, true), Tie(back, false) }, "Sun", Mu, out _);
            Assert.Equal(2, visits.Count);
            Assert.Equal(back, visits[1].FromUT, 3);
            Assert.False(visits[1].HasExit);
            Assert.True(visits[1].IsAt(back + 1.0) && !visits[0].IsAt(back + 1.0));
            Assert.Equal(new[] { "Kerbin", "Sun", "station-7", "Sun", "Duna", "Sun", "station-7" }, segments.Select(s => s.bodyName));
        }

        [Fact]
        public void TwoStationsAtOnePlace_AreRefused()
        {
            goes.GetStateAtUT(Dock, out Vector3d place, out _);
            TourStation other = TourStation.RoundTheRoot(8u, "Sun", goes, 0.0, Dock, place);
            Assert.Null(TourStationVisit.TakeOut(
                ThereAndOn(), new[] { Tie(Dock, false), Tie(Undock, true, other) }, "Sun", Mu, out string reason));
            Assert.Equal(TourPlan.ReasonStationAndMore, reason);
        }

        // catches: a loaded station whose orbit trembles searched for anew each time; one that was pushed not noticed.
        [Fact]
        public void TwoReadings_AreTheSameWhileTheStationStandsWhereItDid()
        {
            goes.GetStateAtUT(Dock, out Vector3d place, out Vector3d velocity);
            TourStation Read(double faster)
            {
                TwoBodyOrbit.TryCreate(place, velocity * (1.0 + faster), Mu, Dock, out TwoBodyOrbit orbit);
                return TourStation.RoundTheRoot(Pid, "Sun", orbit, 0.0, Dock, place);
            }
            Assert.True(station.SameAs(Read(1e-7), Dock + 1000.0, 1e5));
            Assert.False(station.SameAs(Read(1e-3), Dock + 1e6, 1e5));
            // A thousandth of a metre per second, read back over ten years.
            Assert.True(TourStation.RoundTheRoot(Pid, "Sun", goes, 0.0, Dock - 9.2e7, place).SameAs(
                TourStation.RoundTheRoot(Pid, "Sun", Read(1e-7).Body.Orbit, 5.0, Dock - 9.2e7, place), Dock + 1000.0, 1000.0));
            Assert.NotEqual(station.Mix(1UL), Read(1e-3).Mix(1UL));
        }
    }
}
