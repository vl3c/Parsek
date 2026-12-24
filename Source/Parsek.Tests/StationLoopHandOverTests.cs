using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// A loop that flew before its stations timed it: the run under way at the first load is finished on the
    /// launches it was started with, the ship drawn at the same place of the flight under the same cycle
    /// number, and the stations' launches follow it. <see cref="LoopTimingHandOverTests"/> is the same for
    /// flights between planets.
    /// </summary>
    [Collection("Sequential")]
    public class StationLoopHandOverTests : IDisposable
    {
        private const string Pad = "pad", Stations = "stations";
        private const string DepotTree = "c9ef80ee91b34de2b3717a4fb8bd1226";

        public StationLoopHandOverTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            Forget();
            MissionStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // What a new session starts without.
        private static void Forget()
        {
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
        }

        private static F.Loaded Load(string flight)
            => flight == Pad ? F.Load("depot-route-recorded", DepotTree) : RouteStationLadderDirectLaneTests.LoadLane();

        /// <summary>The flight looped every <paramref name="interval"/> s since <paramref name="since"/>: from the pad to the Depot, or from
        /// Station A (its own row taken out) to Station B.</summary>
        private static Mission Loop(F.Loaded f, string flight, double interval, double timedFromUT, double since = 0.0)
        {
            var m = new Mission("m", f.Tree.Id, "Loop")
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = interval,
                LoopAnchorUT = since > 0.0 ? since : flight == Pad ? 18000.0 : 7440.0, LoopTrueWindowsFromUT = timedFromUT,
            };
            if (flight == Stations)
                MissionVesselRowBuilder.ApplyVesselInclusion(
                    MissionVesselRowBuilder.Build(MissionCompositionBuilder.Build(MissionStructureBuilder.Build(f.Tree)))
                        .Single(r => r.OwnerHeadId == "e6c11e6cd03545399e7608354c127c08"), false, m.ExcludedIntervalKeys);
            return m;
        }

        private static GhostPlaybackLogic.LoopUnitSet Build(F.Loaded f, Mission m)
            => MissionLoopUnitBuilder.Build(new List<Mission> { m }, new[] { f.Tree }, f.Committed, 30.0, f.Source);

        private static GhostPlaybackLogic.LoopUnit Unit(F.Loaded f, Mission m) => Assert.Single(Build(f, m).UnitsByOwner.Values);

        private static GhostPlaybackLogic.LoopUnit Earlier(F.Loaded f, Mission m)
        {
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                m, new[] { f.Tree }, f.Committed, 30.0, f.Source, TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit));
            Assert.False(unit.RelaunchSchedule?.IsLoopChain ?? false);
            return unit;
        }

        private static void Clock(F.Loaded f, double now)
        {
            foreach (uint pid in f.Source.Live.Keys.ToList())
            {
                StationLiveOrbit o = f.Source.Live[pid];
                o.ReadUT = now;
                f.Source.Live[pid] = o;
            }
        }

        private static (bool Shown, double UT, long Cycle) Drawn(GhostPlaybackLogic.LoopUnitSet units, int member, double ut)
        {
            if (!units.LiveAt(ut).TryGetUnitForMember(member, out GhostPlaybackLogic.LoopUnit unit))
                return (false, 0.0, 0);
            bool shown = GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double at, out long cycle);
            return (shown, shown ? at : 0.0, shown ? cycle : 0);
        }

        private static GhostPlaybackLogic.LoopUnitSet SetOf(GhostPlaybackLogic.LoopUnit unit)
            => new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { unit.OwnerIndex, unit } },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));

        // catches: a loop whose ship jumps to another place of its flight, or starts over, when the stations' timing
        // arrives in the middle of a run; a new launch before that run is over; and a first new launch that is not the
        // one the stations give a loop switched on then.
        [Theory]
        [InlineData(Pad, 20000.0, 0.02)]
        [InlineData(Pad, 20000.0, 0.5)]
        [InlineData(Pad, 20000.0, 0.98)]
        [InlineData(Stations, 20000.0, 0.02)]
        [InlineData(Stations, 20000.0, 0.5)]
        [InlineData(Stations, 20000.0, 0.98)]
        public void ARunUnderWay_IsFinishedAsStarted_ThenTheStationsTimeIt(string flight, double interval, double share)
        {
            F.Loaded f = Load(flight);
            GhostPlaybackLogic.LoopUnit old = Earlier(f, Loop(f, flight, interval, double.NaN));
            double launch = GhostPlaybackLogic.NextLoopLaunchUT(old, 40000.0), run = old.SpanEndUT - old.SpanStartUT;
            double from = launch + share * run;
            Forget();
            Clock(f, from);
            Mission m = Loop(f, flight, interval, from);
            GhostPlaybackLogic.LoopUnitSet units = Build(f, m), was = SetOf(old);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(units.UnitsByOwner.Values);
            Assert.True(unit.RelaunchSchedule.IsLoopChain);
            Assert.NotNull(unit.EarlierRun);
            double until = unit.EarlierRun.UntilUT;
            Assert.InRange(until, launch + 0.99 * run, launch + interval + 30000.0);
            for (int i = 0; i <= 40; i++)
            {
                double ut = from + (until - from - 0.01) * i / 40.0;
                Assert.Equal(Drawn(was, old.OwnerIndex, ut), Drawn(units, unit.OwnerIndex, ut));
            }
            double first = GhostPlaybackLogic.NextLoopLaunchUT(unit, from);
            Assert.InRange(first, Math.Max(until, unit.EarlierRun.LaunchesFromUT) - 0.01, double.MaxValue);
            Assert.InRange(Drawn(units, unit.OwnerIndex, first + 1.0).UT, unit.SpanStartUT, unit.SpanStartUT + 60.0);

            // Only launches of the stations' timing are kept for the next build.
            Assert.All(StationLaunchCommitment.LaunchesForTesting("m"), l => Assert.InRange(l.LaunchUT, unit.EarlierRun.LaunchesFromUT - 0.01, double.MaxValue));
            Forget();
            GhostPlaybackLogic.LoopUnit fresh = Unit(f, Loop(f, flight, interval, double.NaN, unit.EarlierRun.LaunchesFromUT));
            Assert.Null(fresh.EarlierRun);
            Assert.Equal(first, GhostPlaybackLogic.NextLoopLaunchUT(fresh, unit.EarlierRun.LaunchesFromUT - 1.0), 3);
        }

        // catches: a run that moves when a scene builds again during it, or after another load, with the stations
        // read a little off what the build before read.
        [Theory]
        [InlineData(Pad)]
        [InlineData(Stations)]
        public void TheRunBeingFinished_StaysPut_ThroughRebuildsAndLoads(string flight)
        {
            F.Loaded f = Load(flight);
            GhostPlaybackLogic.LoopUnit old = Earlier(f, Loop(f, flight, 20000.0, double.NaN));
            double launch = GhostPlaybackLogic.NextLoopLaunchUT(old, 40000.0), run = old.SpanEndUT - old.SpanStartUT;
            double from = launch + 0.3 * run, now = launch + 0.6 * run;
            Forget();
            Clock(f, from);
            Mission m = Loop(f, flight, 20000.0, from);
            var said = Drawn(Build(f, m), old.OwnerIndex, now);
            Assert.True(said.Shown);
            Clock(f, now);
            Assert.Equal(said, Drawn(Build(f, m), old.OwnerIndex, now));
            foreach (uint pid in f.Source.Live.Keys.ToList())
            {
                StationLiveOrbit o = f.Source.Live[pid];
                o.Elements.meanAnomalyAtEpoch += 1e-4;
                f.Source.Live[pid] = o;
            }
            var node = new ConfigNode("MISSION");
            m.Save(node);
            var moved = Drawn(Build(f, m), old.OwnerIndex, now);
            Assert.Equal(said.Cycle, moved.Cycle);
            Assert.Equal(said.UT, moved.UT, 0);
            // A load: the date is in the save, what the session kept is gone.
            Forget();
            Mission loaded = Mission.Load(node);
            Assert.Equal(from, loaded.LoopTrueWindowsFromUT);
            var again = Drawn(Build(f, loaded), old.OwnerIndex, now);
            Assert.Equal(said.Cycle, again.Cycle);
            Assert.Equal(said.UT, again.UT, 0);
        }

        // Station A leaves its orbit in the middle of a run, and is on it again in the middle of a later one:
        // each run is finished as it was started, the ship at the same place of the flight at every instant, and
        // only then does the other timing launch. A rebuild for another reason moves nothing.
        [Theory]
        [InlineData(0.02, false)]
        [InlineData(0.6, false)]
        [InlineData(0.6, true)]
        public void TheStartStationGoesAndComesBack_EveryRunIsFinishedAsStarted(double share, bool untouched)
        {
            const uint A = 2710512000u;
            F.Loaded f = Load(Stations);
            Mission m = Loop(f, Stations, 20000.0, double.NaN);
            if (untouched)
                m.ExcludedIntervalKeys.Clear();
            GhostPlaybackLogic.LoopUnitSet units = Build(f, m);
            StationLiveOrbit a = f.Source.Live[A];
            int member = Assert.Single(units.UnitsByOwner.Values).OwnerIndex;
            double at = 40000.0;
            foreach (bool there in new[] { false, true })
            {
                GhostPlaybackLogic.LoopUnitSet was = units;
                double launch = GhostPlaybackLogic.NextLoopLaunchUT(Assert.Single(was.UnitsByOwner.Values), at);
                GhostPlaybackLogic.LoopUnit flown = was.UnitsByOwner.Values.Single().At(launch + 1.0);
                double run = flown.SpanEndUT - flown.SpanStartUT, now = launch + share * run;
                Clock(f, now);
                if (there)
                {
                    a.ReadUT = now;
                    f.Source.Live[A] = a;
                }
                else
                    f.Source.Live.Remove(A);
                units = Build(f, m);
                GhostPlaybackLogic.LoopUnit unit = Assert.Single(units.UnitsByOwner.Values);
                Assert.Equal(there, unit.RelaunchSchedule.IsLoopChain);
                double until = unit.EarlierRun.UntilUT;
                Assert.InRange(until, launch + 0.99 * run, launch + 1.01 * run);
                for (int i = 0; i <= 40; i++)
                {
                    double ut = now + (until - now - 0.01) * i / 40.0;
                    Assert.Equal(Drawn(was, member, ut), Drawn(units, member, ut));
                }
                double next = GhostPlaybackLogic.NextLoopLaunchUT(unit, now);
                Assert.InRange(next, until - 0.01, double.MaxValue);
                Assert.False(Drawn(units, member, 0.5 * (until + next)).Shown);
                // A warp with no frame in the pause is told that the next launch is another run.
                Assert.Contains(member, GhostPlaybackLogic.MembersHandedOver(units.LiveAt(until - 1.0), units.LiveAt(next + 1.0)));
                foreach (double later in new[] { now + 0.1 * run, next + 0.3 * run })
                {
                    Clock(f, later);
                    GhostPlaybackLogic.LoopUnitSet again = Build(f, m);
                    foreach (double ut in new[] { later, later + 0.05 * run })
                        Assert.Equal(Drawn(units, member, ut), Drawn(again, member, ut));
                    units = again;
                }
                at = next + run;
            }
        }

        // Between two runs nothing is finished, and the other timing puts no ship into the middle of its flight.
        // A loop switched on again, and one after a load, start from the clock they are given.
        [Fact]
        public void TheStartStationGoesBetweenTwoRuns_OrTheLoopIsSwitchedOnAgain_NothingIsFinished()
        {
            F.Loaded f = Load(Stations);
            Mission m = Loop(f, Stations, 20000.0, double.NaN);
            GhostPlaybackLogic.LoopUnit unit = Unit(f, m);
            double launch = GhostPlaybackLogic.NextLoopLaunchUT(unit, 40000.0), now = launch + 2.0 * (unit.SpanEndUT - unit.SpanStartUT);
            Assert.InRange(now, launch, GhostPlaybackLogic.NextLoopLaunchUT(unit, launch + 1.0));
            Clock(f, now);
            f.Source.Live.Remove(2710512000u);
            GhostPlaybackLogic.LoopUnitSet units = Build(f, m);
            unit = Assert.Single(units.UnitsByOwner.Values);
            Assert.Equal(now, unit.EarlierRun.UntilUT);
            Assert.False(Drawn(units, unit.OwnerIndex, now).Shown);
            Assert.InRange(GhostPlaybackLogic.NextLoopLaunchUT(unit, launch), now, now + 1.0e6);

            f = Load(Stations);
            Clock(f, now);
            m.LoopAnchorUT = now;
            unit = Unit(f, m);
            Assert.True(unit.RelaunchSchedule.IsLoopChain);
            Assert.Null(unit.EarlierRun);
        }

        // catches: a loop out of a 1.0 save, which has no such date, losing the run it is loaded in the middle of.
        [Theory]
        [InlineData(Pad)]
        [InlineData(Stations)]
        public void ASaveOfAnOlderVersion_IsLoadedInMidRun_AndTheRunGoesOn(string flight)
        {
            F.Loaded f = Load(flight);
            GhostPlaybackLogic.LoopUnit old = Earlier(f, Loop(f, flight, 20000.0, double.NaN));
            double launch = GhostPlaybackLogic.NextLoopLaunchUT(old, 40000.0);
            double loadUT = launch + 0.4 * (old.SpanEndUT - old.SpanStartUT);
            var node = new ConfigNode("MISSION");
            Loop(f, flight, 20000.0, double.NaN).Save(node);
            Assert.False(node.HasValue("loopTrueWindowsFromUT"));
            Forget();
            Mission loaded = Mission.Load(node);
            MissionTrueWindowsTests.Store(loaded);
            MissionStore.RestampLoopsAheadOfClock(loadUT, false, "test");
            Assert.Equal(loadUT, loaded.LoopTrueWindowsFromUT);
            Clock(f, loadUT);
            GhostPlaybackLogic.LoopUnitSet units = Build(f, loaded), was = SetOf(old);
            Assert.NotNull(Assert.Single(units.UnitsByOwner.Values).EarlierRun);
            foreach (double after in new[] { 0.0, 1.0, 500.0 })
                Assert.Equal(Drawn(was, old.OwnerIndex, loadUT + after), Drawn(units, old.OwnerIndex, loadUT + after));
        }

        // Between two runs: the launch the player saw counted down either still flies, or one of the stations'
        // launches comes in its place no more than half a spacing later.
        [Theory]
        [InlineData(Pad)]
        [InlineData(Stations)]
        public void BetweenTwoRuns_NoLaunchIsLost(string flight)
        {
            F.Loaded f = Load(flight);
            GhostPlaybackLogic.LoopUnit old = Earlier(f, Loop(f, flight, 40000.0, double.NaN));
            double launch = GhostPlaybackLogic.NextLoopLaunchUT(old, 60000.0), run = old.SpanEndUT - old.SpanStartUT;
            double from = launch + run + 500.0, announced = GhostPlaybackLogic.NextLoopLaunchUT(old, from);
            Assert.True(announced > from + 500.0, "no gap between the runs");
            Forget();
            Clock(f, from);
            GhostPlaybackLogic.LoopUnit unit = Unit(f, Loop(f, flight, 40000.0, from));
            double next = GhostPlaybackLogic.NextLoopLaunchUT(unit, from);
            Assert.True(next == announced || next <= announced + 0.5 * Math.Max(old.CadenceSeconds, unit.CadenceSeconds),
                string.Format(CultureInfo.InvariantCulture, "announced {0:F0}, flies {1:F0}", announced, next));
        }

        // An interval nobody set: the old loop flew ships side by side, so there is no one run to finish and the
        // stations' timing begins at the date.
        [Fact]
        public void ALoopThatOverlappedItself_TakesTheNewTimingAtOnce()
        {
            F.Loaded f = Load(Stations);
            GhostPlaybackLogic.LoopUnit old = Earlier(f, Loop(f, Stations, 10.0, double.NaN));
            Assert.True(GhostPlaybackLogic.OverlapsItself(old));
            Forget();
            Clock(f, 40000.0);
            GhostPlaybackLogic.LoopUnit unit = Unit(f, Loop(f, Stations, 10.0, 40000.0));
            Assert.True(unit.RelaunchSchedule.IsLoopChain);
            Assert.InRange(GhostPlaybackLogic.NextLoopLaunchUT(unit, 40000.0), 40000.0, 40000.0 + 30.0 * 86400.0);
            Assert.True(unit.EarlierRun == null || unit.EarlierRun.UntilUT <= 40000.0 + 0.01);
        }
    }
}
