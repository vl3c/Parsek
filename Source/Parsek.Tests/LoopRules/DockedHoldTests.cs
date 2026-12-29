using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The docked time of a loop or route whose station lives: the docking ship stands on the live station's port from its dock
    /// to its undock (<c>GhostPlaybackLogic.TryGetStationDockedHold</c>), the merged recording of ship and station stays hidden,
    /// and the ship's own next piece takes over in the same instant. Over the committed fixtures and the forged flights; the
    /// engine's side is in <c>StationApproachPlanTests.DockedHold.cs</c>.
    /// </summary>
    [Collection("Sequential")]
    public class DockedHoldTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public DockedHoldTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private LoopFlight Load(string name, bool route)
        {
            if (!name.EndsWith("-recorded", StringComparison.Ordinal))
                return ForgedFlights.Play(world, name, route);
            LoopFlight f = LoopFlight.Fixture(world, name);
            return route ? f.AsRoute() : f.Loop();
        }

        /// <summary>What the scene draws of the ship and the docked pair: the carrier, the pieces its station hides, the next one.</summary>
        private static List<ProbeGhost> Drawn(ReplayProbe probe, LoopStationApproachPlan plan, double live)
            => probe.Flight(live).Where(g => !g.NextCopy
                && (g.Member == plan.CarrierIndex || g.Member == plan.DockedHoldNextIndex || plan.IsHiddenAfterDock(g.Member))).ToList();

        // catches: the ship gone for the docked time, the station drawn twice, a step at the dock, a gap or a double ship at the
        // undock, and a hold read off another clock than the loop's (a stay that is cut short, or one that waits docked).
        [Theory]
        [InlineData("station-stay-recorded", true, 0, 1969)]            // 9,799 s when recorded
        [InlineData("station-trio-recorded", true, 1, 1970)]            // 5,884 s
        [InlineData("kerbin-ground-two-stations", true, 0, 600)]
        [InlineData("kerbin-ground-two-stations", true, 1, 7115)]       // 600 s, then docked until the next station lines up
        [InlineData("kerbin-three-stations", true, 0, 1901)]
        [InlineData("kerbin-station-and-back", true, 1, 600)]
        [InlineData("kerbin-station-long-stay", true, 1, 5363)]         // 60 hours
        [InlineData("kerbin-ground-mun-station-base", true, 0, 600)]
        [InlineData("minmus-station-recorded", false, 0, 40)]
        [InlineData("bdock-relative-recorded", false, 0, 3)]
        [InlineData("kerbin-ground-station", false, 1, 600)]
        public void WhileDocked_TheShipStandsOnTheLiveStation(string name, bool route, int launch, double seconds)
        {
            LoopFlight f = Load(name, route);
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            output.WriteLine(plan.Describe());
            double dock = RuleAudit.Run(f, launch + 1).Rows.First(r => r.Launch == launch && r.Event.Kind == LoopEventKind.Dock
                && Math.Abs(r.Event.UT - plan.DockUT) < 1.0).LiveUT;
            Assert.True(GhostPlaybackLogic.TryGetDockOffset(plan, f.Committed[plan.CarrierIndex], out Vector3d offset, out _));
            Assert.True(world.TryFindStation(plan.StationPid, plan.StationGuid, out uint station));
            var probe = new ReplayProbe(f);

            double held = 0.0, off = double.NaN, step = 0.0;
            bool next = false;
            const double Tick = 0.05, After = 3.0;
            for (double live = dock - 2.0; !next || live < dock + held + After; live += held > 5.0 && held < seconds - 5.0 ? 1.0 : Tick)
            {
                List<ProbeGhost> drawn = Drawn(probe, plan, live);
                bool over = live > dock + 1.0 && !drawn.Any(g => g.Held);
                if (next && live - dock - held > f.Committed[plan.DockedHoldNextIndex].EndUT - plan.DockedHoldEndUT - Tick)
                    break; // the flight ends a second after its undock
                ProbeGhost ship = Assert.Single(drawn);
                Assert.Equal(station, ship.Beside);
                double away = (ship.Pos - world.StationPos(station, live)).magnitude;
                if (!double.IsNaN(off) && !next) // past its undock the ship flies away
                    step = Math.Max(step, Math.Abs(away - off));
                off = away;
                if (ship.Held)
                {
                    Assert.False(next, "held again at " + live);
                    Assert.Equal(plan.CarrierIndex, ship.Member);
                    Assert.Equal(plan.DockUT, ship.ReplayUT);
                    Assert.InRange(away, offset.magnitude - 1e-3, offset.magnitude + 1e-3);
                    held = live - dock;
                }
                else if (over)
                {
                    Assert.Equal(plan.DockedHoldNextIndex, ship.Member);
                    next = true;
                }
            }
            output.WriteLine("held " + held + " s at " + offset.magnitude + " m, worst step " + step + " m");
            Assert.InRange(held, seconds - 2.0, seconds + 2.0);
            Assert.InRange(step, 0.0, 1.0);
        }

        // The merged recording stands alone where it was recorded, as before.
        [Theory]
        [InlineData("station-stay-recorded", true)]
        [InlineData("kerbin-ground-station", false)]
        public void WithTheStationGone_TheDockedPairIsDrawnAsRecorded(string name, bool route)
        {
            LoopFlight f = Load(name, route);
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock).LiveUT;
            var probe = new ReplayProbe(f);
            Assert.True(Assert.Single(Drawn(probe, plan, dock + 100.0)).Held);
            world.RemoveStation(plan.StationPid);
            ProbeGhost pair = Assert.Single(Drawn(probe, plan, dock + 100.0));
            Assert.False(pair.Held);
            Assert.Contains(pair.Member, plan.HiddenAfterDockMembers);
        }

        // An old recording has no place beside the station: nothing is guessed, and the ship is gone while docked.
        [Theory]
        [InlineData("bdock-recorded", false)]
        public void WithNoRecordedPlace_NothingIsHeld(string name, bool route)
        {
            LoopFlight f = Load(name, route);
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            Assert.Equal(StationApproachMode.TimingOnly, plan.Mode);
            Assert.NotEmpty(plan.HiddenAfterDockMembers);
            Assert.True(double.IsNaN(plan.DockedHoldEndUT));
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock).LiveUT;
            Assert.Empty(Drawn(new ReplayProbe(f), plan, dock + 1.0));
        }

        // Lanes LSD-24 and LSD-28 flown dry: its last, slow stretch holds the approach, the whole hold and the whole way out of the ship
        // that left at the lane's launch, in the game loaded again shortly before the dock, and its patterns fit the lines the
        // code writes. LSD-28 is the same drive to a station whose port was turned: see StandsOnTheTurnedPort.
        [Theory]
        [InlineData("LSD-24-looped-ship-docked-and-leaving")]
        [InlineData("LSD-28-looped-ship-at-a-turned-port")]
        public void Lane_SeesTheHoldAndTheLeave(string lane)
        {
            string spec = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), "..", "..", "scenarios", lane + ".toml")));
            double[] stops = Regex.Matches(spec, @"\$\{slp\.relaunchUt\+([0-9.]+)\}").Cast<Match>()
                .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
            string[] patterns = Regex.Matches(spec, "(?m)^  \"(.*)\",\r?$").Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\")).ToArray();

            LoopFlight f = LoopFlight.Fixture(world, "minmus-station-recorded").Loop();
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            double launch = MissionsWindowUI.ComputeNextRelaunchUT(f.Unit, f.NowUT + 5.0);
            // The loop is built again from the save, with the ship on its way.
            Assert.DoesNotContain("cmd = \"TimeJump\"", spec);
            double loaded = launch + stops[1], from = stops[2], to = stops[stops.Length - 1];
            f = f.Reload(loaded);
            Assert.Null(f.Refusal);
            plan = f.Unit.StationApproach;
            var probe = new ReplayProbe(f);
            Recording carrier = f.Committed[plan.CarrierIndex], next = f.Committed[plan.DockedHoldNextIndex];
            var seen = new List<double>();
            double held = 0.0, left = 0.0;
            for (double at = from; at <= to; at += 0.1)
            {
                List<ProbeGhost> drawn = Drawn(probe, plan, launch + at);
                if (drawn.Count == 0) continue;
                seen.Add(at);
                Assert.True(drawn[0].Beside != 0u || at < from + 45.0, "on its own path at +" + at.ToString("F1", CultureInfo.InvariantCulture));
                held += drawn[0].Held ? 0.1 : 0.0;
                left += drawn[0].Member == plan.DockedHoldNextIndex ? 0.1 : 0.0;
            }
            output.WriteLine("drawn +" + seen.First() + " .. +" + seen.Last() + ", held " + held + " s, leaving " + left + " s");
            Assert.InRange(seen.First() - from, 30.0, 60.0);
            Assert.InRange(to - seen.Last(), 5.0, 20.0);
            Assert.InRange(held, 38.0, 41.0);
            Assert.InRange(left, 14.0, 16.0);

            Assert.True(GhostPlaybackLogic.TryGetDockOffset(plan, carrier, out Vector3d offset, out _));
            if (spec.Contains("[[fixture.partPose]]"))
            {
                StandsOnTheTurnedPort(spec, plan.Port, offset, patterns);
                return;
            }
            StationLeaveStretch turned = StationLeaveInversion.Derive(f.Tree, next, out string refusal);
            Assert.Contains(patterns, p => Regex.IsMatch("[StationApproach] " + StationLeaveInversion.Describe(next, turned, refusal), p));
            Assert.Contains(patterns, p => Regex.IsMatch("[StationApproach] MissionLoopUnit: mission='m' tree=" + f.Tree.Id
                + " station approach plan: " + plan.Describe() + " ", p));
            Assert.Contains(patterns, p => p.Contains("docked hold start") && p.Contains("offset=2\\.9") && offset.magnitude >= 2.9 && offset.magnitude < 3.0);
        }

        // Where the ship stands on the port the lane's save puts on the station, and that the lane's patterns want that place and
        // refuse the recorded one.
        private void StandsOnTheTurnedPort(string spec, StationDockPort port, Vector3d offset, string[] patterns)
        {
            float[] Numbers(string key) => Regex.Match(spec, "(?m)^" + key + @"\s*= \[([^\]]+)\]").Groups[1].Value.Split(',')
                .Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            float[] p = Numbers("position"), r = Numbers("rotation");
            Vector3 livePos = new Vector3(p[0], p[1], p[2]);
            Quaternion liveRot = new Quaternion(r[0], r[1], r[2], r[3]);
            const uint hub = 2710032000u;
            Assert.Equal(2710032001u, port.PartPid);
            Assert.True(port.TryRecordedPose(hub, out Vector3 recordedPos, out Quaternion recordedRot));
            Vector3d stationPos = Vector3d.zero;
            Quaternion stationRot = Quaternion.identity;
            StationPortTurn.Apply(recordedPos, livePos, StationPortTurn.WayRound(recordedRot, liveRot, default(Quaternion)), 1.0, ref stationPos, ref stationRot);
            Vector3d ship = stationPos + (Vector3d)TrajectoryMath.PureRotateVector(stationRot, offset);
            output.WriteLine("on the turned port: " + ship.x + ", " + ship.y + ", " + ship.z);
            // Straight out of the port, as far from it as recorded.
            Assert.InRange((ship - (Vector3d)livePos).magnitude - (offset - (Vector3d)recordedPos).magnitude, -0.001, 0.001);
            Assert.InRange(ship.y, -0.1, 0.1);
            string dock = Assert.Single(patterns.Where(x => x.Contains("ghostToStation=")));
            string want = dock.Substring(dock.IndexOf("ghostToStation=", StringComparison.Ordinal));
            string Said(double metres) => "ghostToStation=" + metres.ToString("F2", CultureInfo.InvariantCulture) + "m ";
            Assert.Matches(want, Said(ship.magnitude));
            Assert.DoesNotMatch(want, Said(offset.magnitude));
            string line = "station port turned since the recording: port pid=1 station pid=1 moved="
                + (livePos - recordedPos).magnitude.ToString("F2", CultureInfo.InvariantCulture) + "m turned="
                + TrajectoryMath.ComputeQuaternionAngleDegrees(recordedRot, liveRot).ToString("F1", CultureInfo.InvariantCulture) + "deg weight=1.00 ";
            Assert.Equal(2, patterns.Count(x => x.Contains("station port turned")
                && Regex.IsMatch(line, x.Substring(x.LastIndexOf("station port turned", StringComparison.Ordinal)))));
        }

        // Lane LSD-1's map check flown dry: while the ship is docked the map keeps the icon of the probe it left in orbit, and
        // no other.
        [Fact]
        public void Lane_Lsd1_TheMapKeepsOnlyTheProbeLeftInOrbit()
        {
            LoopFlight f = LoopFlight.Fixture(world, "bdock-relative-recorded", "55111233").Loop();
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock).LiveUT;
            var probe = new ReplayProbe(f);
            Assert.True(probe.Map(plan.CarrierIndex, dock - 1.0, out _));
            for (double after = 0.2; after < 3.0; after += 0.4)
                Assert.Equal("58843aab", Assert.Single(f.Unit.MemberIndices.Where(i => probe.Map(i, dock + after, out _))
                    .Select(i => f.Committed[i].RecordingId.Substring(0, 8))));
        }

        // On the map the ship is not drawn while docked: the live station has its own icon there.
        [Fact]
        public void TheMap_ShowsNoDockedShip()
        {
            LoopFlight f = Load("station-stay-recorded", true);
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock).LiveUT;
            var probe = new ReplayProbe(f);
            Assert.True(probe.Map(plan.CarrierIndex, dock - 1.0, out _));
            for (double after = 1.0; after < 1900.0; after += 100.0)
            {
                Assert.False(probe.Map(plan.CarrierIndex, dock + after, out _));
                Assert.False(probe.Map(plan.HiddenAfterDockMembers[0], dock + after, out _));
            }
        }
    }
}
