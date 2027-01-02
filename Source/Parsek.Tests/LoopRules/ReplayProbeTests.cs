using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using Xunit.Abstractions;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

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

        // The route is planned for a station that is then moved along its orbit. The ship leaves from beside it where it is now
        // and goes over to its own path during the wait that follows, so nothing steps.
        // catches: a station taken from the plan or the recording, not from the world.
        [Fact]
        public void AStationMovedByFiveKilometres_IsLeftFromWhereItIs()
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
            Assert.Empty(broken);
            Assert.InRange(audit.WorstJump, 0.0, 1.0);
            double wait = undock + 75.0; // it circles from there on
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            foreach (double at in new[] { wait - 30.0, wait - 0.1, wait + 0.1 })
            {
                f.SetUnit(built.At(at));
                Vector3d ship = new ReplayProbe(f).Flight(at).Single(g => g.Placed).Pos;
                f.SetUnit(built);
                Assert.InRange((ship - world.StationPos(pid, at)).magnitude, 0.0, 100.0);
            }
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
            // The one to Laythe has an even row of launches, which is what is shifted, only with an interval set by hand.
            LoopFlight f = LoopFlight.Fixture(world, fixture).Loop(m => { if (fixture == "laythe-orbit-recorded") OneShipAtATimeTests.Every(m, 30.0); });
            Assert.Empty(Broken(f, out _));
            object boxed = f.Unit;
            string field = f.Unit.RelaunchSchedule == null ? "<PhaseAnchorUT>k__BackingField" : null;
            Assert.NotNull(field);
            typeof(GhostPlaybackLogic.LoopUnit).GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SetValue(boxed, f.Unit.PhaseAnchorUT + seconds);
            var shifted = (GhostPlaybackLogic.LoopUnit)boxed;
            (shifted.Launches as SteppedLaunches)?.Bind(shifted);
            f.SetUnit(shifted);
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

        // Nothing was recorded for 0.7 laps round the Mun, as in mission 32. The straight way between the two samples goes through
        // the Mun; both scenes draw the coast that bridges the hole.
        [Fact]
        public void TheMap_FollowsTheCoastThatBridgesAHole()
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Mun"), Stop.Orbit("Mun", 30e3, 1.0));
            made.Name = "a hole round the Mun";
            Recording rec = made.Committed.Single(r => r.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.endUT - s.startUT > 2000.0));
            (OrbitSegment flown, double from, double to) = LeaveAHole(rec);
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(CoastBridgePlayback.TryGetBridgeAtUT(rec, 0.5 * (from + to), world.BridgeBodyOf, out _, out _), "no bridge");
            int member = f.Committed.IndexOf(rec), both = 0;
            var probe = new ReplayProbe(f);
            foreach (var at in LaunchTable.First(f.Unit, 2))
            {
                for (double live = at.UT; live < at.UT + f.Unit.SpanEndUT - f.Unit.SpanStartUT; live += 20.0)
                {
                    foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Member == member && !g.NextCopy && g.Placed && g.ReplayUT > from && g.ReplayUT < to))
                    {
                        string where = "live " + live + " replay " + g.ReplayUT;
                        Assert.True(probe.Map(member, live, out ProbeGhost m) && m.Placed, "the map hides it, " + where);
                        both++;
                        Assert.True((m.Pos - g.Pos).magnitude < 5.0, (m.Pos - g.Pos).magnitude + " m apart, " + where);
                        double height = (m.Pos - world.BodyPos("Mun", live)).magnitude, was = world.OrbitPos(flown, g.ReplayUT).magnitude;
                        Assert.True(Math.Abs(height - was) < 200.0, height + " m from the middle of the Mun, flown " + was + ", " + where);
                    }
                }
            }
            Assert.True(both > 100, both + " places");
        }

        // The same hole in a replay: the comparison of a run had the ship on the straight way through the Mun there, and called the
        // game's coast 176 km off (mission 32, 2026-12-29).
        [Fact]
        public void TheRecordedPlaceOfAReplay_FollowsTheCoastThatBridgesAHole()
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Mun"), Stop.Orbit("Mun", 30e3, 1.0));
            made.Name = "a hole round the Mun";
            Recording rec = made.Committed.Single(r => r.TrackSections.Exists(s => s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.endUT - s.startUT > 2000.0));
            (OrbitSegment flown, double from, double to) = LeaveAHole(rec);
            LoopFlight f = ForgedFlights.Play(world, made, false);
            rec.CoastBridgeCache = null; // a save that has just been read has none
            double ut = 0.5 * (from + to);
            var rows = new List<Dictionary<string, object>>
            {
                new Dictionary<string, object> { ["k"] = "meta" },
                new Dictionary<string, object> { ["k"] = "tree", ["id"] = f.Tree.Id, ["ut"] = ut },
                new Dictionary<string, object> { ["k"] = "f", ["n"] = 1.0, ["ut"] = ut, ["all"] = 1.0, ["rewatch"] = 1.0 },
            };
            var said = new System.IO.StringWriter();
            GhostExpectations.WriteFromStore(world, rows, f.Tree.Id, said);
            Dictionary<string, object> of = said.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => (Dictionary<string, object>)TestCommands.PartParityJsonReader.Parse(l))
                .Single(r => r.TryGetValue("k", out object k) && (string)k == "x" && (string)r["id"] == rec.RecordingId);
            double height = (double)of["ralt"] + world["Mun"].Radius, was = world.OrbitPos(flown, ut).magnitude;
            Assert.True(Math.Abs(height - was) < 200.0, height + " m from the middle of the Mun, flown " + was);
        }

        // The coast after the climb is kept as samples of 4 s on both sides of the hole, and as an orbit only after them.
        private (OrbitSegment Flown, double From, double To) LeaveAHole(Recording rec)
        {
            int at = rec.TrackSections.FindIndex(s => s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.endUT - s.startUT > 2000.0);
            TrackSection coast = rec.TrackSections[at];
            OrbitSegment flown = coast.checkpoints.Single();
            TrajectoryMath.BoundaryFrame.BodyRotation mun = world.BridgeBodyOf("Mun").Value.Rotation;
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(flown, mun.GravParameter, out TwoBodyOrbit orbit));
            TrackSection Samples(double start)
            {
                var s = new TrackSection
                {
                    environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute, source = TrackSectionSource.Active,
                    startUT = start, endUT = start + 4.0, frames = new List<TrajectoryPoint>(), minAltitude = float.NaN, maxAltitude = float.NaN,
                };
                for (int n = 0; n <= 4; n++)
                {
                    orbit.GetStateAtUT(start + n, out Vector3d pos, out Vector3d vel);
                    Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(pos, mun, start + n, out double lat, out double lon, out double alt));
                    s.frames.Add(new TrajectoryPoint
                    {
                        ut = start + n, bodyName = "Mun", latitude = lat, longitude = lon, altitude = alt, velocity = (UnityEngine.Vector3)vel.xzy,
                        rotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f), recordedGroundClearance = double.NaN,
                    });
                }
                return s;
            }
            double hole = coast.startUT + 4.0, back = hole + 0.7 * 2.0 * Math.PI * Math.Sqrt(Math.Pow(flown.semiMajorAxis, 3.0) / mun.GravParameter);
            Assert.True(back + 4.0 < coast.endUT - 60.0, "the coast is too short");
            OrbitSegment rest = flown;
            rest.startUT = coast.startUT = back + 4.0;
            coast.checkpoints = new List<OrbitSegment> { rest };
            rec.TrackSections[at] = coast;
            rec.TrackSections.InsertRange(at, new[] { Samples(hole - 4.0), Samples(back) });
            Assert.True(TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(rec, allowRelativeSections: true));
            return (flown, hole, back);
        }

        // ------------------------------------------------------------------ the order

        // The engine's own method cannot run here, so the probe asks the same questions in the same order. This holds the
        // engine to that order: a step added to it, or moved, has to be looked at in ReplayProbe.Member too.
        [Fact]
        public void TheEngine_AsksInTheOrderTheProbeFollows()
        {
            string body = Method("GhostPlaybackEngine.LoopUnits.cs", "private void UpdateUnitMemberPlayback(");
            AssertInOrder(body, "UnitMemberOverlaps(", "DecideUnitMemberRenderAt(", "ApplyDescentMemberRenderOverride(", "ApplyDescentHandoffHide(",
                "ClampTransferMemberHeadToLoiterGap(", "DecideUnitMemberBoundarySecondary(", "ApplyStationApproachBeforeHide(",
                "IsUnitMemberTakenOverNow(", "HideUnitMemberOutsideWindow(", "TryHideUnitMemberBeforeActivation(", "SetCirclingScope(", "Launches.PlanetTurnSeconds(",
                "LaunchCutShift(", "ResolveApproachShiftSeconds(");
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

        private static string Method(string file, string signature, string folder = "Ghost")
        {
            string root = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "..", "Source", "Parsek");
            string text = SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(root, folder, file)));
            int from = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(from >= 0, signature);
            int end = text.IndexOf("\n        }", from, StringComparison.Ordinal);
            return string.Join("\n", text.Substring(from, end - from).Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        }

        // ------------------------------------------------------------------ places the game reads other than it draws

        // A loop that waits at the edge of its target holds the recorded time on the joint of two orbits. The draw takes the
        // later orbit (TrajectoryMath.FindOrbitSegmentIndex, half open), and so does the world position that the far watch, the
        // zone distance and the near-ghost rule read: the earlier one, the way round the Sun, leaves the planet behind.
        [Fact]
        public void HeldAtTheEdge_TheReadPlaceIsTheDrawnOne()
        {
            LoopFlight f = LoopFlight.Fixture(world, "duna-one-recorded").Loop();
            // As a run of 1.0.6 that is under way at the update is finished: today this landing past Ike turns and waits for nothing.
            f.Mission.LoopRules107FromUT = f.Mission.LoopAnchorUT + 2e9;
            f.Build();
            f.SetUnit(f.Unit.EarlierRun.LoopOf106.Value);
            // Every launch: one that arrives before the recorded time has left the way round the Sun by then and has no joint.
            var probe = new ReplayProbe(f);
            List<AuditWait> waits = RuleAudit.Run(f, 5).Launches.SelectMany(l => l.Waits)
                .Where(x => x.Where == WaitWhere.Edge && x.Body == "Duna").ToList();
            Assert.NotEmpty(waits);
            foreach (AuditWait w in waits)
                foreach (double after in new[] { 60.0, w.Seconds - 60.0 })
                {
                    int ship = RuleAudit.ShipLine(f).First(l => w.ReplayUT >= l.From && w.ReplayUT <= l.To).Member;
                    ProbeGhost g = probe.Flight(w.LiveUT + after).Single(x => !x.NextCopy && x.Member == ship);
                    Assert.True(probe.ReadAtJoint(g.Member, w.LiveUT + after, g.ReplayUT, out Vector3d read));
                    Assert.InRange((read - world.BodyPos("Duna", w.LiveUT + after)).magnitude, 0.0, 1.01 * world.Row("Duna").Soi);
                    double off = (read - g.Pos).magnitude;
                    output.WriteLine("launch " + w.Launch + ", " + after + " of " + w.Seconds + " s: " + off + " m");
                    Assert.True(off < 1.0, off + " m");
                }
        }

        // A ship that circles inside the stretch of its approach to a station is drawn carried round the orbit
        // (GhostPlaybackEngine.SetCirclingScope). It has not circled away from a station there, so the read must not make that
        // its condition. The read takes the game's clock, which no test has: the one line that decides is held to its source.
        [Fact]
        public void CirclingDuringAnApproach_IsReadAsCircling()
        {
            LoopFlight f = LoopFlight.Fixture(world, "station-trio-recorded").AsRoute();
            AuditWait w = RuleAudit.Run(f, 5).Launches.SelectMany(l => l.Waits).Where(x => x.Where == WaitWhere.Circling)
                .OrderByDescending(x => x.Seconds).First();
            double live = w.LiveUT + 0.4 * w.Seconds;
            ProbeGhost g = new ReplayProbe(f).Flight(live).First(x => Math.Abs(x.ReplayUT - w.ReplayUT) < 1.0);
            Assert.True(GhostPlaybackLogic.TryGetCirclingOrbit(g.Member, f.Committed[g.Member], live, g.ReplayUT, f.Units, out _));
            Assert.False(GhostPlaybackLogic.DrawsFromOwnSamples(g.Member, f.Committed[g.Member], live, g.ReplayUT, f.Units));
            string read = Method("ParsekFlightGhostPositioner.Circling.cs", "private LoopCircling ResolveQueryCircling(", "Controllers");
            Assert.Contains("return GhostPlaybackLogic.TryGetCirclingOrbit(", read);
        }

        // Station A, B and back to A: the undock from A changed A's orbit, so A's phase at the undock (StartStationPhase.BiasSeconds)
        // is 3 s off at the return. The way back reads A as it was at the return dock.
        [Fact]
        public void BackAtStationA_TheShipIsDrawnBesideTheStation()
        {
            LoopFlight f = LoopFlight.Fixture(world, "station-stay-recorded").AsRoute();
            AuditRow dock = RuleAudit.Run(f, 1).Rows.Last(r => r.Event.Kind == LoopEventKind.Dock);
            Assert.Equal(f.Trip().StartStationPid, dock.Event.StationPid);
            Assert.True(dock.MissMeters < 5.0, "the dock misses by " + dock.MissMeters + " m");
            var probe = new ReplayProbe(f);
            double live = dock.LiveUT - 170.0;
            ProbeGhost ship = probe.Flight(live).Single();
            double off = (ship.Pos - world.StationPos(dock.Event.StationPid, live)).magnitude;
            output.WriteLine(off + " m from Station A");
            Assert.InRange(off, 60.0, 200.0); // recorded there: 110 m; read at the undock: 6.5 km
            Assert.True(f.Unit.Launches.TryGetStartStation(out uint pid, out double undock, out double lap));
            Assert.True(f.Unit.Launches.TryGetStartStation(out uint again, out double back, out double lapBack, dock.Event.UT));
            output.WriteLine("bias " + undock + " then " + back + ", lap " + lap + " then " + lapBack);
            Assert.Equal(pid, again);
            Assert.InRange(Math.Abs(back - undock), 2.0, 4.0);
        }

        // ------------------------------------------------------------------ beside a station

        // The ship leaves a station beside the live one and has gone over to its own path before the recorder's stretch beside
        // it ends, the given seconds after the undock. Launches that circle there are drawn on their own path from before that.
        // catches: the anchor let go of in one step (0.3, 8.4 and 5.8 km before the hand-over).
        [Theory]
        [InlineData("station-direct-recorded", 3, 0, 107.5)]
        [InlineData("station-trio-recorded", 0, 1, 84.1)]
        [InlineData("station-stay-recorded", 0, 1, 81.6)]
        public void LeavingAStation_TheShipComesOntoItsOwnPath(string fixture, int launch, int nth, double endsAfter)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).AsRoute();
            AuditRow undock = RuleAudit.Run(f, launch + 1).Rows.Where(r => r.Launch == launch && r.Event.Kind == LoopEventKind.Undock)
                .ElementAt(nth);
            var probe = new ReplayProbe(f);
            const double D = 0.1;
            double worst = 0.0, worstAt = 0.0, beside = 0.0;
            Vector3d Away(double after)
            {
                double live = undock.LiveUT + after;
                ProbeGhost ship = probe.Flight(live).Single(g => !g.NextCopy && g.Placed && g.Member == ShipAt(f, g.ReplayUT));
                Assert.Equal(after < endsAfter - 0.5 || (after < endsAfter + 0.5 && ship.Beside != 0u), ship.Beside != 0u);
                return ship.Pos - world.StationPos(undock.Event.StationPid, live);
            }
            for (double after = endsAfter - 25.0; after < endsAfter + 5.0; after += D)
            {
                double uneven = (Away(after + D) - Away(after) * 2.0 + Away(after - D)).magnitude;
                if (uneven > worst) { worst = uneven; worstAt = after; }
                if (after < endsAfter - 24.0)
                    beside = Away(after).magnitude;
            }
            output.WriteLine("beside it " + beside + " m, on its own path " + Away(endsAfter + 1.0).magnitude
                + " m, worst unevenness " + worst + " m at " + worstAt + " s after the undock");
            Assert.InRange(beside, 20.0, 200.0);
            Assert.True(worst < 5.0, worst + " m at " + worstAt);
        }

        // catches: LOOP-SHIP-BLINKS-BESIDE-A-STATION, the one or two frames the recorder put on the ship's own path some
        // seconds after an undock, drawn there while the live station is 0.3 to 13 km off.
        [Theory]
        [InlineData("station-direct-recorded")]
        [InlineData("station-trio-recorded")]
        [InlineData("station-stay-recorded")]
        public void AFrameOnItsOwnPathBesideAStation_IsDrawnBesideTheStation(string fixture)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).AsRoute();
            var probe = new ReplayProbe(f);
            double launch = LaunchTable.First(f.Unit, 1)[0].UT;
            int read = 0;
            double worst = 0.0;
            foreach (Recording rec in f.Unit.MemberIndices.Select(i => f.Committed[i]))
                for (int k = 1; k + 1 < (rec.TrackSections?.Count ?? 0); k++)
                {
                    double from = rec.TrackSections[k].startUT, to = rec.TrackSections[k].endUT, mid = 0.5 * (from + to);
                    if (GhostPlaybackEngine.DrawnSectionIndex(rec, mid, false) == k)
                        continue;
                    Assert.True(to - from < 0.05);
                    double live = double.NaN;
                    for (double at = launch; double.IsNaN(live) && at < launch + 2.0 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT); at += 5.0)
                        foreach (ProbeGhost g in probe.Flight(at))
                            if (f.Committed[g.Member] == rec && Math.Abs(g.ReplayUT - mid) < 5.0)
                                live = at + mid - g.ReplayUT;
                    if (double.IsNaN(live))
                        continue; // this launch flies another part
                    Vector3d? Off(double at)
                    {
                        ProbeGhost ship = probe.Flight(at).FirstOrDefault(g => f.Committed[g.Member] == rec && g.Placed);
                        if (ship.Beside == 0u)
                            return null;
                        return ship.Pos - world.StationPos(ship.Beside, at);
                    }
                    Vector3d? before = Off(live - 0.1), there = Off(live), after = Off(live + 0.1);
                    Assert.True(before.HasValue == there.HasValue && there.HasValue == after.HasValue, fixture + " " + mid);
                    if (!there.HasValue)
                        continue;
                    read++;
                    worst = Math.Max(worst, (after.Value - there.Value * 2.0 + before.Value).magnitude);
                }
            output.WriteLine(read + " read, worst unevenness " + worst + " m");
            Assert.True(read > 0);
            Assert.True(worst < 1.0, worst + " m");
        }

        private static int ShipAt(LoopFlight f, double ut)
            => RuleAudit.ShipLine(f).First(l => ut >= l.From - 1e-3 && ut <= l.To + 1e-3).Member;

        // The marker beside a station of the flight's own tree stands where the ghost does.
        // catches: a station known by its pid alone, whose sections then stay over the ground (up to 1,400 km off).
        [Theory]
        [InlineData("station-direct-recorded")]
        [InlineData("station-trio-recorded")]
        [InlineData("station-stay-recorded")]
        public void BesideAStationOfTheSameFlight_TheMarkerStandsWithTheGhost(string fixture)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture).AsRoute();
            var probe = new ReplayProbe(f);
            double launch = LaunchTable.First(f.Unit, 1)[0].UT, span = f.Unit.SpanEndUT - f.Unit.SpanStartUT, worst = 0.0;
            int beside = 0;
            for (int n = 0; n < 1500; n++)
            {
                double live = launch + span * (n + 0.5) / 1500.0;
                foreach (ProbeGhost g in probe.Flight(live).Where(g => !g.NextCopy && g.Placed && g.Beside != 0u))
                {
                    if (!probe.Map(g.Member, live, out ProbeGhost m) || !m.Placed)
                        continue;
                    beside++;
                    worst = Math.Max(worst, (m.Pos - g.Pos).magnitude);
                }
            }
            output.WriteLine(beside + " places beside a station, worst " + worst + " m");
            Assert.True(beside > 5, beside + " places");
            Assert.True(worst < 500.0, worst + " m"); // was 18 km while the ship is led over to the live station
        }

        // The Mun trip's loop docks with a station of its own flight: lined up with the live one, like the route's dock. Its
        // approach was recorded with the station beside the ship and is turned round (StationApproachInversion).
        [Fact]
        public void ADockWithAStationOfTheSameFlight_IsMadeAtTheLiveStation()
        {
            LoopFlight f = LoopFlight.Fixture(world, "interbody-route-recorded", "02382fcd").Loop();
            AuditResult audit = RuleAudit.Run(f, 3);
            output.WriteLine((f.Unit.StationApproach?.Describe() ?? "no approach") + "\n" + audit.Table());
            Assert.NotNull(f.Unit.StationApproach);
            foreach (AuditRow dock in audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Dock))
                Assert.True(dock.MissMeters < 1.0, "the dock misses by " + dock.MissMeters + " m"); // was up to 1.2 km
            // The ship flies on for 25 s after its undock, less than one step of the audit's grid.
            Assert.All(audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Undock), r => Assert.False(double.IsNaN(r.MissMeters), r.Reason));
        }
    }
}
