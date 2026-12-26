using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Lane LSD-12 (harness/scenarios/LSD-12-route-direct-hop-laps.toml) with no game: the route
    /// over the flown direct hop `station-direct-recorded` (lane PHC-1), whose coast is under one
    /// lap, with Station B moved back along its orbit so that the first run flies one extra lap.
    /// Every number the lane pins is computed here from the fixture.
    /// </summary>
    [Collection("Sequential")]
    public class RouteStationLadderDirectLaneTests : IDisposable
    {
        internal const string Fixture = "station-direct-recorded";
        internal const string TugToB = "7cf9ba6a4a054634b29fddbb67cf2490";
        internal const uint StationAPid = 2710512000u, StationBPid = 2710513000u;
        // The lane's drive: Station B's move, the activation and the save inside the extra lap.
        private const double DDeg = -54.0, ActivateUT = 7355.0, SaveUT = 10380.0;
        private readonly List<string> lines = new List<string>();

        public RouteStationLadderDirectLaneTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        /// <summary>What the lane pins, read or computed from one flown direct hop.</summary>
        private sealed class Numbers
        {
            public double UndockAUT, DockBUT, SpanS, CoastStartUT, CoastEndUT, HoldUT, LapS, MeetingUT;
            public double PeriodA, PeriodB, AheadS, LaunchUT, ErrorS, NextLaunchUT, HoldFromUT, HoldToUT, DockUT;
            public double DockWithoutLapsUT, LeadAtSaveS, AltMinM, AltMaxM, DockAfterLoadUT;
            public long Laps, NextLaps, LapsAfterLoad;
            public byte Rung, NextRung;
            public StationApproachMode Mode;
            public string OneLapDegrees;
        }

        internal static F.Loaded LoadLane()
        {
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), Fixture);
            Assert.True(Directory.Exists(dir), "fixture missing: " + dir);
            ConfigNode tree = Assert.Single(FixtureCorpus.ScenarioNode(dir).GetNodes("RECORDING_TREE"));
            return F.Load(Fixture, tree.GetValue("id"));
        }

        private static double DockAtB(F.Loaded f, string tug) => f.Tree.BranchPoints.Single(
            b => b.Type == BranchPointType.Dock && b.ParentRecordingIds.Contains(tug)).UT;

        internal static Route DirectRoute(F.Loaded f, string tug)
        {
            double undock = f.Committed[F.IndexOf(f, tug)].StartUT, dock = DockAtB(f, tug);
            return new Route
            {
                Id = "route-direct", Name = "LSD12 Ore Run", Status = RouteStatus.Active,
                Origin = new RouteEndpoint { VesselPersistentId = StationAPid },
                BackingMissionTreeId = f.Tree.Id,
                RecordedOriginUndockUT = undock, RecordedDockUT = dock, SpanStartFloorUT = undock,
                LoopAnchorUT = ActivateUT, DockMemberRecordingId = tug,
                ExcludedIntervalKeys = RouteBackingMission.ComputeExcludedIntervalKeys(f.Tree, dock, undock),
                DispatchInterval = dock - undock, TransitDuration = dock - undock, CadenceMultiplier = 1,
                Stops = new List<RouteStop>
                {
                    new RouteStop { Endpoint = new RouteEndpoint { VesselPersistentId = StationBPid } },
                },
            };
        }

        private static GhostPlaybackLogic.LoopUnit Build(F.Loaded f, Route route, double ut)
            => Assert.Single(MissionLoopUnitBuilder.Build(
                new List<Mission> { RouteBackingMission.BuildMission(route, ut) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner.Values);

        private static void MoveB(F.Loaded f, double dDeg)
        {
            StationLiveOrbit o = f.Source.Live[StationBPid];
            o.Elements.meanAnomalyAtEpoch += dDeg * Math.PI / 180.0;
            f.Source.Live[StationBPid] = o;
        }

        private static double Period(double sma)
            => 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / StationMeetingPointTests.KerbinMu);

        private static LadderLaunch Launch(GhostPlaybackLogic.LoopUnit u, long cycle)
        {
            Assert.True(u.RelaunchSchedule.TryGetLadderLaunch(cycle, out LadderLaunch l), "no launch " + cycle);
            return l;
        }

        private static Numbers Compute(Func<F.Loaded> load, string tug, double dDeg)
        {
            // The window of moves whose first run flies exactly one extra lap: the lane's move
            // belongs in its middle.
            var oneLap = new List<string>();
            bool suppressed = ParsekLog.SuppressLogging;
            ParsekLog.SuppressLogging = true;
            F.Loaded f = load();
            StationLiveOrbit saved = f.Source.Live[StationBPid];
            for (double d = -90.0; d <= 0.0; d += 1.0)
            {
                StationLockMemo.ResetForTesting();
                StationLaunchCommitment.ResetForTesting();
                f.Source.Live[StationBPid] = saved;
                MoveB(f, d);
                LadderLaunch first = Launch(Build(f, DirectRoute(f, tug), ActivateUT), 0);
                if (first.Laps == 1)
                    oneLap.Add(d.ToString("F0", CultureInfo.InvariantCulture) + "@"
                        + first.LaunchUT.ToString("F2", CultureInfo.InvariantCulture));
            }
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.SuppressLogging = suppressed;

            f.Source.Live[StationBPid] = saved;
            MoveB(f, dDeg);
            Route route = DirectRoute(f, tug);
            GhostPlaybackLogic.LoopUnit unit = Build(f, route, ActivateUT);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            LadderLaunch run = Launch(unit, 0), next = Launch(unit, 1);
            Recording ship = f.Committed[F.IndexOf(f, tug)];
            var n = new Numbers
            {
                UndockAUT = route.RecordedOriginUndockUT, DockBUT = route.RecordedDockUT,
                SpanS = unit.SpanEndUT - unit.SpanStartUT,
                PeriodA = Period(f.Source.Live[StationAPid].Elements.semiMajorAxis),
                PeriodB = Period(f.Source.Live[StationBPid].Elements.semiMajorAxis),
                LaunchUT = run.LaunchUT, Laps = run.Laps, Rung = run.Rung, ErrorS = run.DestinationErrorSeconds,
                NextLaunchUT = next.LaunchUT, NextLaps = next.Laps, NextRung = next.Rung,
                MeetingUT = unit.StationApproach.MeetingUT, Mode = unit.StationApproach.Mode,
                OneLapDegrees = string.Join(" ", oneLap),
            };
            n.AheadS = dDeg / 360.0 * n.PeriodB;
            Assert.True(s.TryGetLaunchTiming(0, out LaunchTimingEntry timing), "the first run has no extra lap");
            n.HoldUT = timing.Inserts[0].AtUT;
            OrbitSegment coast = ship.OrbitSegments.Single(o => o.startUT < timing.Inserts[0].AtUT && timing.Inserts[0].AtUT < o.endUT);
            Assert.False(coast.isPredicted);
            n.CoastStartUT = coast.startUT;
            n.CoastEndUT = coast.endUT;
            n.LapS = Period(coast.semiMajorAxis);
            n.AltMinM = coast.semiMajorAxis * (1.0 - coast.eccentricity) - 600000.0;
            n.AltMaxM = coast.semiMajorAxis * (1.0 + coast.eccentricity) - 600000.0;
            n.HoldFromUT = run.LaunchUT + (n.HoldUT - unit.SpanStartUT);
            n.HoldToUT = n.HoldFromUT + s.LadderExtraSeconds(0);
            n.DockWithoutLapsUT = run.LaunchUT + (n.DockBUT - unit.SpanStartUT);
            Assert.True(RouteLoopClock.TryGetDockInstant(unit, n.DockBUT, 0, run.LaunchUT, n.HoldToUT + 5000.0,
                out n.DockUT, out _, out _));
            double mid = 0.5 * (n.HoldFromUT + n.HoldToUT);
            double saveUT = SaveUT > n.HoldFromUT && SaveUT < n.HoldToUT ? SaveUT : mid;
            n.LeadAtSaveS = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, saveUT, n.HoldUT, ship);

            // The save and the player's load inside the extra lap.
            RouteOrchestrator.ReconcileCursorClock(route, unit, saveUT);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);
            // The running coast's lap is saved with the run, and reaches the build after the load.
            Mission backing = RouteBackingMission.BuildMission(loaded, saveUT + 1.0);
            Assert.Equal(n.LapS, backing.RouteLadderBase.CoastLapSeconds, 3);
            Assert.Equal(next.Laps == 0 ? 0.0 : n.LapS, backing.RouteLadderNext.CoastLapSeconds, 3);
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            GhostPlaybackLogic.LoopUnit again = Build(f, loaded, saveUT + 1.0);
            n.LapsAfterLoad = Launch(again, 0).Laps;
            Assert.True(RouteLoopClock.TryGetDockInstant(again, n.DockBUT, 0, saveUT + 1.0, n.HoldToUT + 5000.0,
                out n.DockAfterLoadUT, out _, out _));
            return n;
        }

        // PARSEK_LANE_LINE_DUMP=<folder> writes the numbers and every log line of the drive, to
        // pin the lane from.
        private void Dump(Numbers n)
        {
            string dir = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            if (string.IsNullOrEmpty(dir))
                return;
            var text = typeof(Numbers).GetFields().OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => x.Name + " = "
                + Convert.ToString(x.GetValue(n), CultureInfo.InvariantCulture)).ToList();
            text.Add("");
            text.AddRange(lines);
            File.WriteAllLines(Path.Combine(dir, "lsd12.txt"), text);
        }

        [Fact]
        public void LaneLsd12_StationMovedBack_FirstRunOfADirectHopFliesOneExtraLap()
        {
            Numbers n = Compute(LoadLane, TugToB, DDeg);
            Dump(n);
            // The flown hop.
            Assert.Equal(1044.95, n.UndockAUT, 2);
            Assert.Equal(2674.77, n.DockBUT, 2);
            Assert.Equal(n.DockBUT - n.UndockAUT, n.SpanS, 6);
            Assert.Equal(1152.47, n.CoastStartUT, 2);
            Assert.Equal(2022.99, n.CoastEndUT, 2);
            Assert.Equal(1587.73, n.HoldUT, 2);
            Assert.Equal(1925.44, n.LapS, 1);
            Assert.True(n.CoastEndUT - n.CoastStartUT < n.LapS);
            Assert.Equal(2178.13, n.MeetingUT, 2);
            Assert.Equal(StationApproachMode.LiveApproach, n.Mode);
            // The run. Every bound below holds the digits the spec pins.
            Assert.Equal((byte)2, n.Rung);
            Assert.Equal(1L, n.Laps);
            Assert.InRange(n.LaunchUT, 8871.0, 8877.0);
            Assert.InRange(n.ErrorS, -4.0, 4.0);
            Assert.Equal(n.LaunchUT + n.SpanS + n.LapS, n.DockUT, 1);
            Assert.InRange(n.DockUT, 12426.0, 12432.0);
            Assert.Equal(n.DockUT, n.DockAfterLoadUT, 6);
            Assert.Equal(1L, n.LapsAfterLoad);
            // The move stands at least a degree inside its window, and the run after it is pinned too.
            Assert.Contains(" -55@8874.01 -54@8874.01 -53@8874.01 ", n.OneLapDegrees);
            Assert.Equal((byte)3, n.NextRung);
            Assert.Equal(0L, n.NextLaps);
            Assert.Equal(12788.53, n.NextLaunchUT, 1);
            // The save falls inside the extra lap, about half way round.
            Assert.InRange(SaveUT, n.HoldFromUT + 300.0, n.HoldToUT - 300.0);
            Assert.InRange(n.LeadAtSaveS, 950.0, 975.0);
            Assert.True(n.NextLaunchUT > n.DockUT + 1.0);
        }
    }
}
