using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A looped replay of an abandoned stage whose predicted path changes body, over the three such
    /// tails in the committed fixtures: Duna, Ike, Duna crash (duna3-landing-stock), Kerbin, Mun
    /// crash (mun-landing-recorded-v4) and Moho, Sun in orbit (moho2-landing-stock). Each cell loops
    /// the stage's mission with the real builder and measures the gap between the two legs where the
    /// path changes body, with the moon where it is at that instant.
    /// </summary>
    [Collection("Sequential")]
    public class MultiSoiLoopTailTests : IDisposable
    {
        private const double IkeSoiMeters = 1049598.9;

        // Stock elements about the planet: sma, ecc, inc deg, mean anomaly at UT 0, planet mu, own mu.
        private struct Moon
        {
            public double Sma, Ecc, IncDeg, M0, PlanetMu, Mu;
        }

        private static readonly Moon Ike = new Moon
        { Sma = 3200000.0, Ecc = 0.03, IncDeg = 0.2, M0 = 1.7, PlanetMu = 3.0136321e11, Mu = 1.8568369e10 };
        private static readonly Moon Mun = new Moon
        { Sma = 12000000.0, Ecc = 0.0, IncDeg = 0.0, M0 = 1.7, PlanetMu = 3.5316e12, Mu = 6.5138398e10 };

        private static readonly Dictionary<string, double> Day = new Dictionary<string, double>
        { { "Duna", 65517.859 }, { "Ike", 65517.862 }, { "Kerbin", 21549.425183 }, { "Mun", 138984.38 } };

        public MultiSoiLoopTailTests()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => Day[b.bodyName];
            GhostPlaybackLogic.MoonStandsOverGroundForTesting = (moon, planet)
                => GhostPlaybackLogic.IsStandingMoon(Day[planet], Day[moon], Day[moon]);
        }

        public void Dispose()
        {
            Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            OptimizerRepeatPassSweepTests.Reset();
            TrajectoryMath.FrameTransform.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private sealed class LoopedTail
        {
            public Recording Stage;
            public List<OrbitSegment> Legs;
            public GhostPlaybackLogic.LoopUnit Unit;
            public LoopTurnBackBodies Bodies;

            /// <summary>Live UT minus recorded UT in launch <paramref name="cycle"/> of a loop with
            /// one period.</summary>
            public double Offset(int cycle)
                => Unit.PhaseAnchorUT + cycle * Unit.CadenceSeconds - Unit.SpanStartUT;
        }

        private static LoopedTail Load(string fixture, string idPrefix)
        {
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            int index = committed.FindIndex(r => r.RecordingId.StartsWith(idPrefix, StringComparison.Ordinal));
            Assert.True(index >= 0, "stage not loaded");
            RecordingTree tree = trees.Single(t => t.Recordings.ContainsKey(committed[index].RecordingId));
            var mission = new Mission("m", tree.Id, fixture)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0,
            };
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit));
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
            // The stage rides its parent's loop, as the game links it on load.
            committed[index].LoopSyncParentIdx = committed.FindIndex(
                r => r.RecordingId == committed[index].ParentAnchorRecordingId);
            return new LoopedTail
            {
                Stage = committed[index],
                Legs = committed[index].OrbitSegments.Where(s => s.isPredicted).ToList(),
                Unit = unit,
                Bodies = GhostPlaybackLogic.ResolveLoopTurnBackBodies(new LoopTurnBackBodiesCache(), index,
                    committed.Cast<IPlaybackTrajectory>().ToList(), units),
            };
        }

        private static CelestialBody Body(string name)
        {
            var body = (CelestialBody)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(CelestialBody));
            body.bodyName = name;
            return body;
        }

        /// <summary>The leg as the map draws it <paramref name="offset"/> seconds late, after checking
        /// that the flight ghost turns it by the same seconds.</summary>
        private static OrbitSegment Drawn(LoopedTail tail, OrbitSegment leg, double offset)
        {
            var turnBack = new LoopTurnBack(offset, tail.Bodies);
            OrbitSegment drawn = GhostPlaybackLogic.TurnMapTailSegment(tail.Stage, leg, offset,
                Body(leg.bodyName), "test", out double mapSeconds, turnBack);
            Assert.Equal(GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(tail.Stage, leg, isReplay: true,
                playbackUT: leg.startUT, currentUT: leg.startUT + offset), mapSeconds, 6);
            return drawn;
        }

        private static Vector3d Position(double sma, double ecc, double incDeg, double lanDeg, double argPeDeg,
            double m0, double epoch, double mu, double ut)
        {
            double m = m0 + Math.Sqrt(mu / Math.Abs(sma * sma * sma)) * (ut - epoch);
            double x, y;
            if (ecc < 1.0)
            {
                double e = m;
                for (int k = 0; k < 60; k++)
                    e -= (e - ecc * Math.Sin(e) - m) / (1.0 - ecc * Math.Cos(e));
                x = sma * (Math.Cos(e) - ecc);
                y = sma * Math.Sqrt(1.0 - ecc * ecc) * Math.Sin(e);
            }
            else
            {
                double h = Math.Log(2.0 * Math.Abs(m) / ecc + 1.8) * Math.Sign(m);
                for (int k = 0; k < 60; k++)
                    h -= (ecc * Math.Sinh(h) - h - m) / (ecc * Math.Cosh(h) - 1.0);
                x = sma * (Math.Cosh(h) - ecc);
                y = -sma * Math.Sqrt(ecc * ecc - 1.0) * Math.Sinh(h);
            }
            double w = argPeDeg * Math.PI / 180.0, i = incDeg * Math.PI / 180.0, l = lanDeg * Math.PI / 180.0;
            double u = x * Math.Cos(w) - y * Math.Sin(w), v = x * Math.Sin(w) + y * Math.Cos(w);
            return new Vector3d(u * Math.Cos(l) - v * Math.Cos(i) * Math.Sin(l),
                u * Math.Sin(l) + v * Math.Cos(i) * Math.Cos(l), v * Math.Sin(i));
        }

        private static Vector3d LegPosition(OrbitSegment s, double mu, double ut)
            => Position(s.semiMajorAxis, s.eccentricity, s.inclination, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, mu, ut);

        /// <summary>The gap (m) between a leg around the planet and a leg around its moon at the UT they
        /// share, drawn <paramref name="offset"/> seconds late with the moon where it is then.</summary>
        private static double Gap(OrbitSegment planetLeg, OrbitSegment moonLeg, Moon moon, double ut, double offset)
        {
            Vector3d moonNow = Position(moon.Sma, moon.Ecc, moon.IncDeg, 0.0, 0.0, moon.M0, 0.0,
                moon.PlanetMu, ut + offset);
            return (LegPosition(planetLeg, moon.PlanetMu, ut)
                - (moonNow + LegPosition(moonLeg, moon.Mu, ut))).magnitude;
        }

        [Fact]
        public void StagePassingIke_OnItsWayDownToDuna_StaysOnePathInEveryLoop()
        {
            LoopedTail tail = Load("duna3-landing-stock", "27c66011");
            Assert.Equal(new[] { "Duna", "Ike", "Duna" }, tail.Legs.Select(l => l.bodyName));
            Assert.False(tail.Bodies.IsOrbitOnly("Duna"));
            Assert.True(tail.Bodies.IsOrbitOnly("Ike"));
            double enter = tail.Legs[1].startUT, leave = tail.Legs[1].endUT;
            // As flown the legs meet: the moon's elements and the frame are right.
            Assert.InRange(Gap(tail.Legs[0], tail.Legs[1], Ike, enter, 0.0), 0.0, 3000.0);
            Assert.InRange(Gap(tail.Legs[2], tail.Legs[1], Ike, leave, 0.0), 0.0, 3000.0);

            // The loop is not timed to Duna's day: the first launch finds Duna turned by 172 degrees.
            double turned = tail.Offset(0) / Day["Duna"];
            Assert.InRange(Math.Abs(turned - Math.Round(turned)) * 360.0, 170.0, 175.0);
            for (int cycle = 0; cycle < 6; cycle++)
            {
                double offset = tail.Offset(cycle);
                OrbitSegment[] drawn = tail.Legs.Select(l => Drawn(tail, l, offset)).ToArray();
                // What is left is Ike's own uneven speed on its slightly oval orbit: it runs up to
                // 3.4 degrees ahead of or behind the ground, at the recorded instant and now.
                Assert.InRange(Gap(drawn[0], drawn[1], Ike, enter, offset), 0.0, 0.4 * IkeSoiMeters);
                Assert.InRange(Gap(drawn[2], drawn[1], Ike, leave, offset), 0.0, 0.4 * IkeSoiMeters);
            }
            // The leg round Ike left as recorded would start and end on the far side of its sphere.
            OrbitSegment first = Drawn(tail, tail.Legs[0], tail.Offset(0));
            Assert.True(Gap(first, tail.Legs[1], Ike, enter, tail.Offset(0)) > 1.8 * IkeSoiMeters);
        }

        [Fact]
        public void StageLeftOnAMunImpact_MeetsTheMunWhereTheLoopIsTimedForIt()
        {
            LoopedTail tail = Load("mun-landing-recorded-v4", "308510df");
            Assert.Equal(new[] { "Kerbin", "Mun" }, tail.Legs.Select(l => l.bodyName));
            // The crash site's body stays with its ground, whatever the ship does there.
            Assert.False(tail.Bodies.IsOrbitOnly("Mun"));
            double seam = tail.Legs[1].startUT;
            Assert.InRange(Gap(tail.Legs[0], tail.Legs[1], Mun, seam, 0.0), 0.0, 3000.0);

            double offset = tail.Offset(0);
            OrbitSegment coast = Drawn(tail, tail.Legs[0], offset), fall = Drawn(tail, tail.Legs[1], offset);
            Assert.Equal(tail.Legs[0].longitudeOfAscendingNode, coast.longitudeOfAscendingNode);
            Assert.NotEqual(tail.Legs[1].longitudeOfAscendingNode, fall.longitudeOfAscendingNode);
            // The loop waits for the Mun to within its own tolerance for a body the flight travels to:
            // 5 degrees of the Mun's turn, which is 5 degrees of its orbit (MissionPeriodicity,
            // TransitedBodyLooseRotationDegrees). The ship that dropped the stage meets the Mun by the
            // same miss.
            Assert.InRange(Gap(coast, fall, Mun, seam, offset), 0.0, 5.0 * Math.PI / 180.0 * Mun.Sma);
        }

        [Fact]
        public void StageEscapingMohoIntoSolarOrbit_IsDrawnAsRecorded()
        {
            LoopedTail tail = Load("moho2-landing-stock", "b3f026e6");
            Assert.Equal(new[] { "Moho", "Sun" }, tail.Legs.Select(l => l.bodyName));
            Assert.Equal(TerminalState.Orbiting, tail.Stage.TerminalStateValue);
            foreach (OrbitSegment leg in tail.Legs)
                Assert.Equal(leg.longitudeOfAscendingNode,
                    Drawn(tail, leg, tail.Offset(0)).longitudeOfAscendingNode);
        }

        private static Recording Crash(params string[] bodies)
        {
            var rec = new Recording { RecordingId = "crash", TerminalStateValue = TerminalState.Destroyed };
            for (int i = 0; i < bodies.Length; i++)
                rec.OrbitSegments.Add(new OrbitSegment
                { startUT = 100.0 * i, endUT = 100.0 * (i + 1), bodyName = bodies[i], isPredicted = true });
            return rec;
        }

        [Theory]
        [InlineData("Duna,Ike,Duna", 1, "Duna")]
        [InlineData("Duna,Ike,Duna", 0, "Duna")]
        [InlineData("Ike,Duna", 0, null)] // it continues the flight recorded round Ike
        [InlineData("Duna,Ike", 0, null)] // the crash is on Ike
        [InlineData("Duna,Ike", 1, "Ike")]
        [InlineData("Kerbin,Mun,Kerbin", 1, null)] // the Mun moves over Kerbin's ground
        public void TheLegAroundAMoonTurns_OnlyBetweenTwoTurnedLegs_AndOnlyForAMoonThatStandsStill(
            string path, int leg, string expected)
        {
            Recording rec = Crash(path.Split(','));
            Assert.Equal(expected, GhostPlaybackLogic.ResolveTailTurnBody(rec, rec.OrbitSegments[leg]));
        }

        [Theory]
        [InlineData(65517.859, 65517.862, 65517.862, true)]
        [InlineData(21549.425183, 138984.38, 138984.38, false)]
        [InlineData(65517.859, 65517.862, 40000.0, false)]
        [InlineData(double.NaN, 1.0, 1.0, false)]
        [InlineData(0.0, 0.0, 0.0, false)]
        public void IsStandingMoon_TakesOneTurnAndOneOrbitInThePlanetsDay(
            double planetDay, double moonOrbit, double moonDay, bool expected)
            => Assert.Equal(expected, GhostPlaybackLogic.IsStandingMoon(planetDay, moonOrbit, moonDay));
    }
}
