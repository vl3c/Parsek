using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Dropped stages that no launch draws: let go on the climb of a flight whose route begins at a station weeks later,
    /// or after the part the mission flies. The launches are those of the same flight without them (todo
    /// ROUTE-STAGE-OF-THE-CLIMB-HOLDS-THE-LAUNCHES).
    /// </summary>
    [Collection("Sequential")]
    public class StagesNotDrawnTests : IDisposable
    {
        private const double Day = 21600.0;
        private LoopWorld world;
        private readonly List<string> lines = new List<string>();

        public StagesNotDrawnTests()
        {
            NewWorld();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private void NewWorld()
        {
            world?.Dispose();
            LoopFlight.ResetProduct();
            world = LoopWorld.StockAsTheGameReadsIt();
            lines.Clear();
            ParsekLog.TestSinkForTesting = lines.Add;
        }

        private LoopFlight Play(ForgedFlight made, bool route)
        {
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private static double[] Launches(LoopFlight f, int count)
            => Enumerable.Range(0, count).Select(k => f.Unit.Launches.LaunchUT(k)).ToArray();

        private string Method()
        {
            string plan = lines.Last(l => l.Contains("Launch plan:"));
            return plan.Substring(plan.IndexOf("method=", StringComparison.Ordinal) + 7).Split(' ')[0];
        }

        // catches: a route home from a station round Minmus that no method times since three stages fell off on the climb from
        // Kerbin 27 days before it begins (launches every 12 days, each dock up to 1,500 km beside its station); and the same flight
        // timed on the hour it coasts before its big burn, so that it waits 210 days and more for Minmus.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void HomeFromAStationOfMinmus_IsMetAtEveryLaunch_WhateverFellOffOnTheClimb(bool route)
        {
            LoopFlight f = Play(HomeFromMinmus.Make(world), route);

            Assert.Equal("moon-station", Method());
            AuditResult r = RuleAudit.Run(f, 8);
            Assert.Equal(8, r.Launches.Count);
            Assert.InRange(r.Worst(LoopEventKind.Dock), 0.0, 1.0);
            Assert.InRange(r.Worst(LoopEventKind.Undock), 0.0, 1.0);
            Assert.InRange(r.WorstEdgeFraction, 0.0, 0.01);
            Assert.InRange(r.WorstJump, 0.0, 1.0);
            Assert.InRange(r.Launches[0].LaunchUT - f.NowUT, 0.0, 60.0 * Day);
            Assert.InRange((r.Launches[7].LaunchUT - r.Launches[0].LaunchUT) / 7.0, 0.0, 30.0 * Day);
        }

        public static IEnumerable<object[]> Flights()
        {
            foreach (string name in new[]
            {
                "mun-station-kerbin-station", "minmus-station-kerbin-station-and-back", "kerbin-station-minmus-station",
                "minmus-station-kerbin-base", "minmus-base-kerbin-station", "kerbin-station-duna-station", "mun-station-duna-station",
            })
                foreach (bool after in new[] { false, true })
                    yield return new object[] { name, after };
        }

        // catches: a stage of a part the mission does not fly that changes the launches, in any of the readings of a flight: two
        // stations of a planet and its moon, a base, another planet (whose ship then stepped one radius at the edge of Kerbin).
        [Theory]
        [MemberData(nameof(Flights))]
        public void AStageNoLaunchDraws_ChangesNoLaunch(string name, bool after)
        {
            // A later stage is part of the recording, and no launch leaves before that is over.
            double later = after ? Day + 60.0 : 0.0;
            LoopFlight without = ForgedFlights.Play(world, ForgedFlights.Make(world, name), true, later / Situations.YearSeconds);
            Assert.True(without.Refusal == null, without.Refusal);
            double[] clean = Launches(without, 5);
            string method = Method();
            NewWorld();
            ForgedFlight made = ForgedFlights.Make(world, name);
            HomeFromMinmus.AddStage(world, made, after ? made.Committed.Max(r => r.EndUT) + Day : made.Committed.Min(r => r.StartUT) - 27.0 * Day);

            LoopFlight f = Play(made, true);

            Assert.Equal(method, Method());
            Assert.Equal(clean, Launches(f, 5), new WithinASecond());
            Assert.InRange(RuleAudit.Run(f, 2).WorstEdgeFraction, 0.0, 0.01);
        }

        // catches: the ship under way at the update moved to the new launches in the middle of its flight.
        [Theory]
        [InlineData(0.2)]
        [InlineData(0.9)]
        public void TheShipUnderWayAtTheUpdate_FinishesAsItLeft(double updatedAt)
        {
            LoopFlight l = Play(HomeFromMinmus.Make(world), false);
            double onUT = l.Mission.LoopAnchorUT, span = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                l.Mission.LoopTimeUnit = LoopTimeUnit.Sec; // 1.0.6 sent copies for an interval nobody set
                l.Mission.LoopIntervalSeconds = span;
                return l.Reload(loadUT, savedByThisBuild: false);
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), updatedUT = leftUT + updatedAt * span;
            // The launches of 1.0.6: one behind the other, Minmus wherever it is.
            Assert.InRange(GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, leftUT + 1.0) - leftUT, span - 1.0, span + 1.0);
            List<Vector3d> was = Places(before, leftUT, updatedUT, span), now = Places(At(updatedUT, updatedUT), leftUT, updatedUT, span);
            Assert.NotEmpty(was);
            Assert.Equal(was.Count, now.Count);
            for (int i = 0; i < was.Count; i++)
                Assert.InRange((was[i] - now[i]).magnitude, 0.0, 1.0);
            AuditResult r = RuleAudit.Run(l, 2);
            Assert.InRange(r.Worst(LoopEventKind.Dock), 0.0, 1.0);
            Assert.True(r.Launches[0].LaunchUT >= leftUT + span - 1.0);
        }

        // Where the one ship is drawn from the update to its end.
        private static List<Vector3d> Places(LoopFlight f, double leftUT, double fromUT, double span)
        {
            var places = new List<Vector3d>();
            GhostPlaybackLogic.LoopUnit u = f.Unit;
            for (double ut = fromUT + 1.0; ut < leftUT + span - 30.0; ut += span / 30.0)
            {
                f.SetUnit(u.At(ut));
                places.Add(Assert.Single(new ReplayProbe(f).Flight(ut), g => g.Placed).Pos);
            }
            f.SetUnit(u);
            return places;
        }

        // catches: a stage the engine draws that is not read any more, among them one let go near the end that falls on past it, or
        // one it does not draw that still is.
        [Theory]
        [InlineData(1, 150.0, 160.0, true)]
        [InlineData(1, 199.0, 5000.0, true)]
        [InlineData(1, 100.0, 110.0, true)]
        [InlineData(1, 99.0, 150.0, false)] // let go in the part before the trim
        [InlineData(1, 201.0, 260.0, false)]
        [InlineData(0, 150.0, 160.0, false)] // by a ship that is left out
        [InlineData(-1, 150.0, 160.0, true)] // not linked yet
        [InlineData(-1, 50.0, 90.0, false)]
        [InlineData(-1, 250.0, 260.0, false)]
        public void ARider_IsAStageTheEngineDraws(int linkedTo, double fromUT, double untilUT, bool rides)
        {
            Recording Of(string id, bool debris, double from, double until) => new Recording
                { RecordingId = id, TreeId = "t", IsDebris = debris, ExplicitStartUT = from, ExplicitEndUT = until };
            var committed = new List<Recording> { Of("other", false, 0.0, 300.0), Of("ship", false, 0.0, 300.0), Of("stage", true, fromUT, untilUT) };
            committed[2].LoopSyncParentIdx = linkedTo;
            var tree = new RecordingTree { Id = "t" };
            foreach (Recording r in committed)
                tree.Recordings[r.RecordingId] = r;
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
                { [1] = new GhostPlaybackLogic.LoopUnit.MemberWindow(100.0, 200.0) };

            Assert.Equal(rides, MissionLoopUnitBuilder.CollectLoopRiders(committed, new[] { 1 }, tree, windows).Count == 1);
            Assert.Single(MissionLoopUnitBuilder.CollectLoopRiders(committed, new[] { 1 }, tree));
        }

        private sealed class WithinASecond : IEqualityComparer<double>
        {
            public bool Equals(double a, double b) => Math.Abs(a - b) < 1.0;
            public int GetHashCode(double a) => 0;
        }
    }
}
