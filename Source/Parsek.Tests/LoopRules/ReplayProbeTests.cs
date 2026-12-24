using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The probe and the audit are not vacuous: with no shift in time they give the recorded flight back, the probe asks the
    /// product in the engine's own order, and a flight that is a little wrong is seen to be.
    /// </summary>
    [Collection("Sequential")]
    public class ReplayProbeTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public ReplayProbeTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the recorded flight back

        // A loop whose first launch is the recorded one, at its recorded time, with no re-aiming. The reference is the
        // recorded samples and orbits read straight off the recording, by none of the code that places the ghost.
        // catches: a frame, a body or a clock of the probe that is off, which every audit row would then carry.
        [Theory]
        [InlineData("mun-landing-recorded")]
        [InlineData("duna-direct-landing-recorded")]
        [InlineData("minmus-ground-duna-recorded")]
        [InlineData("jool-tylo-recorded")]
        public void LaunchedAtItsRecordedTime_TheLoopIsTheRecordedFlight(string fixture)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).Loop();
            GhostPlaybackLogic.LoopUnit u = f.Unit;
            var windows = u.MemberIndices.ToDictionary(i => i, i => new GhostPlaybackLogic.LoopUnit.MemberWindow(
                u.MemberStartUT(i, f.Committed[i].StartUT), u.MemberEndUT(i, f.Committed[i].EndUT)));
            double cadence = u.SpanEndUT - u.SpanStartUT + 100.0;
            var plain = new GhostPlaybackLogic.LoopUnit(u.OwnerIndex, u.MemberIndices, u.SpanStartUT, u.SpanEndUT, cadence, u.SpanStartUT,
                cadence, windows);
            f.SetUnit(plain);
            var probe = new ReplayProbe(f);
            int samples = 0, orbits = 0;
            foreach ((int m, double from, double to) in RuleAudit.ShipLine(f))
            {
                Recording rec = f.Committed[m];
                foreach (TrackSection s in rec.TrackSections.Where(s => s.referenceFrame == ReferenceFrame.Absolute && s.frames != null))
                    foreach (TrajectoryPoint p in s.frames.Where(p => p.ut > Math.Max(from, s.startUT) + 0.01 && p.ut < Math.Min(to, s.endUT) - 0.01))
                    {
                        Same(m, p.ut, p.bodyName, world.SurfaceOffset(p.bodyName, p.latitude, p.longitude, p.altitude, p.ut), "sample");
                        samples++;
                    }
                foreach (OrbitSegment o in rec.OrbitSegments.Where(o => !o.isPredicted && o.endUT - o.startUT > 60.0 && o.startUT > from && o.endUT < to))
                {
                    double ut = 0.5 * (o.startUT + o.endUT);
                    if (rec.OrbitSegments.Count(x => ut >= x.startUT && ut <= x.endUT) > 1)
                        continue; // recorded twice, by two slightly different fits
                    Same(m, ut, o.bodyName, world.OrbitPos(o, ut), "orbit");
                    orbits++;
                }
            }
            output.WriteLine(samples + " samples, " + orbits + " orbits");
            Assert.True(samples > 50 && orbits > 3, samples + " samples, " + orbits + " orbits");

            void Same(int m, double ut, string body, Vector3d recorded, string what)
            {
                ProbeGhost g = probe.Flight(ut).Single(x => x.Member == m);
                Assert.True(g.Placed, what + " at " + ut + ": " + g.Reason);
                Assert.Equal(ut, g.ReplayUT, 6);
                Assert.Equal(body, g.Body);
                double off = (g.Pos - world.BodyPos(body, ut) - recorded).magnitude;
                Assert.True(off < 1.0, what + " of " + m + " at " + ut + " is " + off + " m off");
            }
        }

        // ------------------------------------------------------------------ a wrong flight is seen

        private static List<LoopRule> Broken(LoopFlight f, out AuditResult audit)
        {
            audit = RuleAudit.Run(f, 2);
            return Situations.Judge(f, audit).Select(b => b.Rule).ToList();
        }

        // The route is planned for a station that is then moved along its orbit. The approach blends onto the live one, as it is
        // meant to, so the dock itself stays exact; the ship then no longer comes from where its path is.
        // catches: a station taken from the plan or the recording, not from the world.
        [Fact]
        public void AStationMovedByFiveKilometres_IsRed()
        {
            LoopFlight f = LoopFlight.Fixture(world, "station-phasing-recorded").AsRoute();
            Assert.Null(f.Refusal);
            Assert.Empty(Broken(f, out AuditResult planned));
            uint pid = f.Trip().StartStationPid;
            double undock = planned.Of(LoopEventKind.Undock).First().LiveUT;
            Vector3d was = world.StationPos(pid, undock);
            OrbitSegment o = world.StationOrbit(pid);
            o.meanAnomalyAtEpoch += 5000.0 / o.semiMajorAxis;
            world.AddStation(pid, f.Trip().StartStationGuid, "moved", o);
            Assert.InRange((world.StationPos(pid, undock) - was).magnitude, 4800.0, 5200.0);
            List<LoopRule> broken = Broken(f, out AuditResult audit);
            output.WriteLine(string.Join(", ", broken) + "\n" + audit.Table());
            Assert.Contains(LoopRule.Jump, broken);
            Assert.InRange(audit.WorstJump, 4000.0, 6000.0);
        }

        // Planned on one ground and flown over another: half a degree on, the climb no longer meets its orbit.
        // catches: a ground that is taken for the recorded one, or a seam inside a recording that nobody looks at.
        [Fact]
        public void ARotatedGround_IsRed()
        {
            LoopFlight f = LoopFlight.Fixture(world, "duna-direct-recorded").Loop();
            Assert.Null(f.Refusal);
            Assert.Empty(Broken(f, out _));
            CelestialBody kerbin = world["Kerbin"];
            double recorded = f.Unit.SpanStartUT, live = LaunchTable.First(f.Unit, 1)[0].UT;
            // A day that is shorter by so much that the ground stands as recorded then and half a degree on at the first launch.
            double turns = (live - recorded) / kerbin.rotationPeriod;
            double period = kerbin.rotationPeriod * turns / (turns + 0.5 / 360.0);
            kerbin.initialRotation += 360.0 * (recorded / kerbin.rotationPeriod - recorded / period);
            kerbin.rotationPeriod = period;
            List<LoopRule> broken = Broken(f, out AuditResult audit);
            output.WriteLine(string.Join(", ", broken) + "\n" + audit.Table());
            Assert.Contains(LoopRule.Jump, broken);
            Assert.InRange(audit.Launches[0].WorstJumpMeters, 3000.0, 9000.0); // half a degree at 600 to 900 km
        }

        [Theory]
        [InlineData("duna-direct-recorded", 3600.0, LoopRule.EdgeJump)]
        [InlineData("mun-duna-recorded", 3600.0, LoopRule.EdgeJump)]
        [InlineData("laythe-orbit-recorded", 600.0, LoopRule.EdgeJump)]
        public void ALaunchShiftedInTime_IsRed(string fixture, double seconds, object rule)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).Loop();
            Assert.Empty(Broken(f, out _));
            object boxed = f.Unit;
            string field = f.Unit.RelaunchSchedule == null ? "<PhaseAnchorUT>k__BackingField" : null;
            Assert.NotNull(field);
            typeof(GhostPlaybackLogic.LoopUnit).GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SetValue(boxed, f.Unit.PhaseAnchorUT + seconds);
            f.SetUnit((GhostPlaybackLogic.LoopUnit)boxed);
            List<LoopRule> broken = Broken(f, out AuditResult audit);
            output.WriteLine(string.Join(", ", broken) + "\n" + audit.Table());
            Assert.Contains((LoopRule)rule, broken);
        }

        // ------------------------------------------------------------------ the map

        // Both scenes read the one clock, so they show one ship in one place.
        [Theory]
        [InlineData("mun-landing-recorded")]
        [InlineData("duna-direct-recorded")]
        [InlineData("duna-direct-landing-recorded")]
        [InlineData("mun-duna-recorded")]
        public void TheMap_ShowsTheShipWhereTheFlightSceneDoes(string fixture)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).Loop();
            var probe = new ReplayProbe(f);
            var at = LaunchTable.First(f.Unit, 2);
            int both = 0;
            double worst = 0.0;
            string where = "";
            for (int n = 0; n < 400; n++)
            {
                double live = at[0].UT + (at[1].UT - at[0].UT) * (n + 0.37) / 400.0;
                if (n % 2 == 0)
                    live = at[0].UT + (f.Unit.SpanEndUT - f.Unit.SpanStartUT) * (n + 0.37) / 400.0;
                foreach (ProbeGhost g in probe.Flight(live).Where(g => !g.NextCopy && g.Placed))
                {
                    if (!probe.Map(g.Member, live, out ProbeGhost m) || !m.Placed)
                        continue;
                    both++;
                    double off = (m.Pos - g.Pos).magnitude;
                    if (off > worst) { worst = off; where = "m" + g.Member + " live " + live + " replay " + g.ReplayUT + " map " + m.ReplayUT + " " + g.Body + "/" + m.Body; }
                }
            }
            output.WriteLine(both + " places, worst " + worst + " m " + where);
            Assert.True(both > 100, both + " places");
            Assert.True(worst < 5.0, "worst " + worst + " m " + where);
        }

        // ------------------------------------------------------------------ the order

        // The engine's own method cannot run here, so the probe asks the same questions in the same order. This holds the
        // engine to that order: a step added to it, or moved, has to be looked at in ReplayProbe.Member too.
        [Fact]
        public void TheEngine_AsksInTheOrderTheProbeFollows()
        {
            string body = Method("GhostPlaybackEngine.LoopUnits.cs", "private void UpdateUnitMemberPlayback(");
            AssertInOrder(body, "UnitMemberOverlaps(", "DecideUnitMemberRender(", "ApplyDescentMemberRenderOverride(", "ApplyDescentHandoffHide(",
                "ClampTransferMemberHeadToLoiterGap(", "DecideUnitMemberBoundarySecondary(", "ApplyStationApproachBeforeHide(",
                "HideUnitMemberOutsideWindow(", "SetCirclingScope(", "TryResolveActiveLaunch(", "LaunchRetimesCoast(", "ComputeScheduledBodyFixedShiftSeconds(",
                "LaunchCutShift(", "approachFrame.BodyFixedShiftSeconds");
        }

        private static void AssertInOrder(string body, params string[] calls)
        {
            int at = -1;
            foreach (string call in calls)
            {
                int next = body.IndexOf(call, at + 1, StringComparison.Ordinal);
                Assert.True(next > at, call + " is not where the probe expects it");
                at = next;
            }
        }

        private static string Method(string file, string signature)
        {
            string root = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..", "Source", "Parsek");
            string text = SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(root, "Ghost", file)));
            int from = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(from >= 0, signature);
            int end = text.IndexOf("\n        }", from, StringComparison.Ordinal);
            return string.Join("\n", text.Substring(from, end - from).Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        }

        // ------------------------------------------------------------------ places the game reads other than it draws

        // Open bug FAR-WATCH-READS-ANOTHER-PLACE-IN-A-WAIT, pinned as it is. A loop that waits at the edge of its target holds the recorded time on the joint
        // of two orbits. The draw takes the later orbit (TrajectoryMath.FindOrbitSegmentIndex, half open); the world position
        // that the far watch, the zone distance and the near-ghost rule read takes the earlier one, the way round the Sun
        // (ParsekFlightGhostPositioner.TryResolveOrbitWorldPosition, closed), which leaves the planet behind.
        // When it is mended the distance is 0 and this cell is turned round.
        [Fact]
        public void HeldAtTheEdge_TheReadPlaceDriftsFromTheDrawnOne()
        {
            LoopFlight f = LoopFlight.Fixture(world, "duna-direct-landing-recorded").Loop();
            AuditWait w = RuleAudit.Run(f, 5).Launches.SelectMany(l => l.Waits).Where(x => x.Where == WaitWhere.Edge && x.Body == "Duna")
                .OrderByDescending(x => x.Seconds).First();
            var probe = new ReplayProbe(f);
            double Off(double after)
            {
                ProbeGhost g = probe.Flight(w.LiveUT + after).Single(x => !x.NextCopy);
                Assert.True(probe.ReadAtJoint(g.Member, w.LiveUT + after, g.ReplayUT, out Vector3d read));
                return (read - g.Pos).magnitude / world.Row("Duna").Soi;
            }
            double late = Off(w.Seconds - 60.0);
            output.WriteLine(w.Seconds + " s: " + Off(60.0) + " to " + late + " spheres");
            Assert.True(late > 5.0, late + " spheres");
        }

        // Open bug FAR-WATCH-READS-ANOTHER-PLACE-IN-A-WAIT, pinned as it is. A ship that circles inside the stretch of its approach to a station is drawn
        // carried round the orbit (GhostPlaybackEngine.SetCirclingScope), but the read asks HasCircledAwayFromStation first
        // (ResolveQueryCircling), which is false from the start of that stretch on, so it reads the ship as standing still.
        [Fact]
        public void CirclingDuringAnApproach_IsReadAsNotCircling()
        {
            LoopFlight f = LoopFlight.Fixture(world, "station-trio-recorded").AsRoute();
            AuditWait w = RuleAudit.Run(f, 5).Launches.SelectMany(l => l.Waits).Where(x => x.Where == WaitWhere.Circling)
                .OrderByDescending(x => x.Seconds).First();
            double live = w.LiveUT + 0.4 * w.Seconds;
            ProbeGhost g = new ReplayProbe(f).Flight(live).First(x => Math.Abs(x.ReplayUT - w.ReplayUT) < 1.0);
            Assert.True(GhostPlaybackLogic.TryGetCirclingOrbit(g.Member, f.Committed[g.Member], live, g.ReplayUT, f.Units, out _));
            Assert.False(GhostPlaybackLogic.HasCircledAwayFromStation(g.Member, f.Committed[g.Member], live, g.ReplayUT, f.Units));
        }

        // Open bug ROUTE-RETURN-TO-START-STATION-OLD-PHASE, pinned as it is. Station A, B and back to A: the undock from A changed
        // A's orbit, so A's phase then
        // (StartStationPhase.BiasSeconds) is 3 s off at the return. In the fifth launch the live A stands where it was
        // recorded, and the ship is drawn 6.8 km beside it from the start of its approach until the blend takes over.
        [Fact]
        public void BackAtStationA_TheShipIsDrawnBesideAPlaceTheStationIsNotAt()
        {
            LoopFlight f = LoopFlight.Fixture(world, "station-stay-recorded").AsRoute();
            AuditRow dock = RuleAudit.Run(f, 5).Rows.Last(r => r.Event.Kind == LoopEventKind.Dock);
            Assert.Equal(f.Trip().StartStationPid, dock.Event.StationPid);
            Recording a = f.Tree.Recordings.Values.Single(r => r.VesselPersistentId == dock.Event.StationPid
                && r.StartUT < dock.Event.UT - 200.0 && r.EndUT > dock.Event.UT - 1.0);
            var probe = new ReplayProbe(f);
            const double Before = 170.0;
            Assert.True(probe.Recorded(f.Committed.IndexOf(a), dock.Event.UT - Before, out ProbeGhost then));
            Vector3d recorded = then.Pos - world.BodyPos("Kerbin", then.ReplayUT);
            double live = dock.LiveUT - Before;
            Vector3d now = world.StationPos(dock.Event.StationPid, live) - world.BodyPos("Kerbin", live);
            Assert.True((now - recorded).magnitude < 500.0, "the live station is " + (now - recorded).magnitude + " m from its recorded place");
            ProbeGhost ship = probe.Flight(live).Single();
            double off = (ship.Pos - world.StationPos(dock.Event.StationPid, live)).magnitude;
            Assert.InRange(off, 5000.0, 8000.0); // recorded there: 110 m
        }
    }
}
