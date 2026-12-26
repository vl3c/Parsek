using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // The pre-flight model of lane LH-3's second half: the flight that parks round the Sun before it leaves for
    // Duna (duna-park-recorded), looped now. LaunchAfterSwitchOnLaneSpecTests holds the lane's first half.
    public partial class ReaimKeptFirstLegLaneSpecTests
    {
        internal const int SwitchOnPatterns = 7; // the lane's first required patterns, held by the other class

        [Fact]
        public void LH3_StopsAtTheEdges_TheBurnRoundTheSun_AndTheDescent()
        {
            const string tree = "ced7848157674b8ea19311377c0f6fbc";
            const double air = 2570542381.031, down = 2570542643.0; // the row of the descent starts; the landed rows start
            string spec = DepartureTurnLaneSyncTests.ReadSpec("LH-3-reaim-switched-on-after-launch.toml");
            double switchOnUT = double.Parse(Regex.Match(spec, @"\n  \{ cmd = ""TimeJump"", args = \{ ut = ""([0-9.]+)""").Groups[1].Value, IC);
            using (var stock = new StockReaimBodies())
            {
                GhostPlaybackLogic.LoopUnit unit = DepartureTurnLaneSyncTests.Unit("duna-park-recorded", switchOnUT, out Recording rec);
                ReaimMissionPlan plan = unit.ReaimPlan.Value;
                Assert.False(plan.DepartedFromHeliocentricPark);
                Assert.NotNull(plan.KeptLeg);
                var jumps = new List<double>(); var untils = new List<double>();
                var onMap = new List<(double At, string Body, long Cycle)>();
                void Stop(long w, double recordedUT, double by, double until, string body)
                {
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, unit.LaunchUTForCycle(w) + 1.0, recordedUT, out double live));
                    double at = Math.Round(live - unit.PhaseAnchorUT);
                    // Duna's edge is where the ship gets there, not where the recording's clock stands for it.
                    if (recordedUT == plan.RecordedArrivalUT - 1.0) at = Math.Round(at + unit.ArrivalTurnSource.ArrivesLaterSeconds(w));
                    jumps.Add(at + by); untils.Add(at + until);
                    if (body == null) return; // beside the ship, off the map
                    onMap.Add((at + by, body, w)); onMap.Add((at + until, body, w));
                }
                for (long w = 0; w <= 1; w++)
                {
                    Stop(w, plan.RecordedSoiExitUT, -60.0, -48.0, "Kerbin");
                    Stop(w, plan.RecordedSoiExitUT, 180.0, 192.0, "Sun");
                    if (w == 0) Stop(w, plan.KeptLeg.Cuts.Single().StartUT - 1.0, -5.0, 11.0, "Sun"); // the clock leaves a whole turn out
                    Stop(w, plan.RecordedDepartureUT, -200.0, -188.0, "Sun"); // the engine burns from -136 to 0
                    if (w == 0) Stop(w, plan.RecordedDepartureUT, -150.0, 30.0, null);
                    Stop(w, plan.RecordedDepartureUT, 120.0, 132.0, "Sun");
                    Stop(w, plan.RecordedArrivalUT - 1.0, -59.0, -47.0, "Sun");
                    Stop(w, plan.RecordedArrivalUT - 1.0, 181.0, 193.0, "Duna");
                    // Laps round Duna are left out: the ship there and the probe round Kerbin both stay where they are.
                    if (w == 0) Stop(w, unit.LoiterCuts.Single(c => c.StartUT > plan.RecordedArrivalUT).StartUT - 1.0, -5.0, 11.0, null); // it comes off its capture burn
                    if (w == 0) Stop(w, air, -20.0, 290.0, null);
                }
                output.WriteLine("anchor " + unit.PhaseAnchorUT.ToString("R", IC) + "\n" + string.Join("\n", jumps.Zip(untils, (a, b) => a.ToString("F0", IC) + " " + b.ToString("F0", IC))));
                foreach (string l in lines.Where(l => l.Contains("kept first leg") || l.Contains("MissionLoopUnit") || l.Contains("departure turn"))) output.WriteLine(l);
                Fly(unit, rec, n => stock[n], onMap);
                foreach (string l in lines.Where(l => l.Contains("seam-"))) output.WriteLine(l);

                // The descent starts over the ground it was flown over: Duna has turned as far as the ship's way in.
                double duna = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true).RotationPeriod("Duna");
                foreach (long w in new[] { 0L, 1L })
                {
                    Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, unit.LaunchUTForCycle(w) + 1.0, air, out double live));
                    double psi = unit.ArrivalTurnSource.TurnDegrees(w), off = OrbitArrivalTurn.Wrap180((live - air) / duna * 360.0 - psi);
                    output.WriteLine("w" + w + " turned " + psi.ToString("F3", IC) + ", Duna is " + off.ToString("F6", IC) + " degrees off that at the descent");
                    Assert.NotEqual(0.0, psi);
                    Assert.InRange(Math.Abs(off), 0.0, 0.006); // 1 s of its day
                    // Down to the ground at the recorded pace, read off the clock (the live time above is found to 1 ms).
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double fromAir, out _));
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live + (down - air), out double landed, out _));
                    Assert.InRange(fromAir - air, 0.0, 1e-3);
                    Assert.Equal(down - air, landed - fromAir, 3);
                }

                IPlaybackTrajectory flown = ReaimPlaybackResolver.Shared.ResolveForFrame(unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments),
                    rec, plan, unit.ReaimSchedule.Value, 0, out _);
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
                GhostCoastAttitudePlan attitude = GhostCoastAttitudePlan.Build(flown, UnityEngine.Vector3.up, b => stock[b].Radius, b => bodies.RotationPeriod(b));
                foreach (double at in new[] { plan.RecordedDepartureUT - 150.0, plan.RecordedDepartureUT + 30.0 })
                    output.WriteLine(GhostAttitudeSeams.FormatCoastLine(rec.RecordingId, attitude.Resolve(at, flown.OrbitSegments.First(s => at < s.endUT))));

                Assert.Equal(jumps, Stops(spec, "TimeJump"));
                Assert.Equal(untils, Stops(spec, "WarpToUT"));
                Assert.Contains("saveTemplate       = \"fixtures/saves/duna-park-recorded\"", spec);
                Assert.Equal(2, Regex.Matches(spec, Regex.Escape("{ cmd = \"FarWatch\", args = { op = \"start\", rec = \"aa48920e43fb4bf483940e0d8191a1ce\", mode = \"follow\" }")).Count);
                List<string> want = DepartureTurnLaneSyncTests.Patterns(spec, "required").Skip(SwitchOnPatterns).Where(p => !FlightOnly.Any(p.StartsWith)).ToList(),
                    forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
                Assert.Equal(14, want.Count);
                foreach (string p in want)
                    Assert.True(lines.Any(l => Regex.IsMatch(l, p)), "no line for " + p + "\n" + string.Join("\n", lines.Where(l => l.Contains("landing place"))));
                foreach (string p in forbidden)
                    Assert.False(lines.Any(l => Regex.IsMatch(l, p)), "a good run writes " + p);
                foreach (string b in new[]
                {
                    "kept first leg: member=x window=1 verdict=refused reason=burn-turn psi=1.000",
                    "kept first leg: mission='x' member=y loop=refused reason=launch-moon exitUT=1",
                    "seam-crossing pid=1 recId=0a cycle=u1 from=Kerbin to=Sun verdict=jump ratio=1.0",
                    "seam-crossing pid=1 recId=0a cycle=u0 from=Sun to=Duna verdict=jump ratio=1.000 ",
                    "landing place: member=x window=1 way=edge-wait psi=1.000",
                    "seam-join pid=1 recId=0a cycle=u0 body=Sun verdict=gap gap=5000m",
                    "drone follow target jumped kind=SameBody",
                })
                    Assert.True(forbidden.Any(p => Regex.IsMatch(b, p)), "nothing forbids " + b);
            }
        }
    }
}
