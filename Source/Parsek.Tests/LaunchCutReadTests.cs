using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Parsek.Reaim;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Past a cut parking orbit the ghost is drawn with the cut's shift (todo
    /// REAIM-CUT-PARKING-BURN-OFF-ORBIT); these pin that every position read answers the same place,
    /// for a ghost with a state and for one with none, and that a re-aim window's launch side goes
    /// through both of its draws with that shift.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchCutReadTests : IDisposable
    {
        private const string Owner = "parsek.tests.launch-cut-read";
        private readonly Harmony harmony = new Harmony(Owner);

        public LaunchCutReadTests() => Reset();

        public void Dispose()
        {
            harmony.UnpatchAll(Owner);
            Reset();
            ParsekFlight.PlaybackBodiesForTesting = null;
            TestBodyRegistry.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void Reset()
        {
            GhostPlaybackLogic.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
        }

        private static CelestialBody InstallKerbin()
        {
            TestBodyRegistry.Install(("Kerbin", 600000.0, 3.5316e12));
            TestBodyRegistry.ResolveBodyByName("Kerbin", out CelestialBody body);
            object frame = new Planetarium.CelestialFrame
            {
                X = new Vector3d(1, 0, 0), Y = new Vector3d(0, 1, 0), Z = new Vector3d(0, 0, 1),
            };
            typeof(CelestialBody).GetField("BodyFrame").SetValue(body, frame);
            // Unity's null test reads an object with no native half as destroyed.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(body, new IntPtr(1));
            body.rotationPeriod = ReaimLaunchPieceTests.Day;
            ParsekFlight.PlaybackBodiesForTesting = new List<CelestialBody> { body };
            return body;
        }

        private static Vector3d Place(CelestialBody body, TrajectoryPoint p, double shift)
            => body.GetWorldSurfacePosition(p.latitude,
                TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(p.longitude, shift, body), p.altitude);

        // ------------------------------------------------------------------ the read, on recorded flights

        // The burns between the cut and the SOI exit, of every member of the loop: read with the state
        // the engine stamped, and as the far watch reads a member that has no ghost.
        [Theory]
        [InlineData("dres-orbit-recorded", 2700)]
        [InlineData("duna-one-recorded", 300)]
        [InlineData("eve3-landing-stock", 300)]
        [InlineData("moho-orbit-recorded", 1200)]
        public void PastTheCut_TheRead_IsWhereTheGhostIsDrawn(string fixture, double unshiftedOffByKm)
        {
            ReaimLaunchPieceTests.Built b = Assert.Single(ReaimLaunchPieceTests.BuildAll(fixture));
            CelestialBody kerbin = InstallKerbin();
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { b.Unit.OwnerIndex, b.Unit } },
                b.Unit.MemberIndices.ToDictionary(i => i, i => b.Unit.OwnerIndex));
            double cutEnd = b.Unit.LoiterCuts[0].EndUT;
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            int read = 0, before = 0;
            double worst = 0.0;
            foreach (int m in b.Unit.MemberIndices)
            {
                Recording rec = b.Committed[m];
                foreach (TrackSection section in rec.TrackSections.Where(s => s.referenceFrame == ReferenceFrame.Absolute))
                    foreach (TrajectoryPoint p in section.frames.Skip(1).Take(section.frames.Count - 2)
                        .Where(p => p.bodyName == "Kerbin" && p.ut < b.Plan.RecordedSoiExitUT))
                    {
                        double shift = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(b.Unit, p.ut, 0);
                        if (p.ut < cutEnd && ++before > 40)
                            continue; // the climb: a sample of it is enough
                        // The tick that crosses the cut still holds the last frame's number.
                        var state = new GhostPlaybackState { launchCut = b.Unit.LaunchCut, bodyFixedShiftSeconds = 0.0 };
                        Assert.True(positioner.TryResolvePlaybackWorldPosition(m, rec, state, p.ut, out Vector3d drawn));
                        Assert.InRange((drawn - Place(kerbin, p, shift)).magnitude, 0.0, 0.05);
                        Assert.True(positioner.TryResolvePlaybackWorldPosition(m, rec, null, p.ut, out Vector3d bare,
                            GhostPlaybackLogic.ResolveLaunchCutOf(m, rec.LoopSyncParentIdx, units, null)));
                        Assert.InRange((bare - drawn).magnitude, 0.0, 0.0);
                        // The real flight, which the CommNet node stands for: the recorded place.
                        Assert.True(positioner.TryResolvePlaybackWorldPosition(m, rec, null, p.ut, out Vector3d real));
                        Assert.InRange((real - Place(kerbin, p, 0.0)).magnitude, 0.0, 0.05);
                        worst = Math.Max(worst, (drawn - real).magnitude);
                        read += p.ut >= cutEnd ? 1 : 0;
                    }
            }
            Assert.True(read > 10 && before > 10 && worst > unshiftedOffByKm * 1000.0,
                "read " + read + " climb " + before + " unshifted off by " + (worst / 1000.0) + " km");
        }

        // ------------------------------------------------------------------ the read, every kind of section

        private static TrajectoryPoint At(double ut, double lon)
            => new TrajectoryPoint { ut = ut, bodyName = "Kerbin", latitude = 5.0, longitude = lon, altitude = 90000.0 };

        private static List<TrajectoryPoint> Samples() => new List<TrajectoryPoint> { At(300, 10), At(340, 12), At(400, 15) };

        private static Recording Drawn(string kind)
        {
            var rec = new Recording { RecordingId = "piece", ExplicitStartUT = 300, ExplicitEndUT = 400 };
            var section = new TrackSection { startUT = 300, endUT = 400, environment = SegmentEnvironment.ExoPropulsive };
            switch (kind)
            {
                case "flat":
                    rec.Points.AddRange(Samples());
                    return rec;
                case "absolute":
                    section.referenceFrame = ReferenceFrame.Absolute;
                    section.frames = Samples();
                    break;
                case "checkpoint-frames":
                    section.referenceFrame = ReferenceFrame.OrbitalCheckpoint;
                    section.frames = Samples();
                    break;
                default: // a dropped stage beside its ship, or a ship beside another recording
                    section.referenceFrame = ReferenceFrame.Relative;
                    section.anchorRecordingId = "ship";
                    section.frames = new List<TrajectoryPoint>();
                    section.bodyFixedFrames = Samples();
                    if (kind == "parent-anchored")
                        rec.ParentAnchorRecordingId = "ship";
                    break;
            }
            rec.TrackSections.Add(section);
            return rec;
        }

        private static readonly LoopTurnBackBodies Loop =
            new LoopTurnBackBodies(new HashSet<string> { "Kerbin" }, new[] { "piece", "ship" }, null);

        [Theory]
        [InlineData("absolute")]
        [InlineData("checkpoint-frames")]
        [InlineData("flat")]
        [InlineData("parent-anchored")]
        [InlineData("beside-an-anchor")]
        public void EveryBodyFixedRead_TakesTheCutsShift_AndTheKnobsWhereTheDrawDoes(string kind)
        {
            CelestialBody kerbin = InstallKerbin();
            Recording rec = Drawn(kind);
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            var cut = new LaunchCutClock(new[] { 100.0, 330.0 }, new[] { 2000.0, 500.0 }, 390.0);
            void Reads(double ut, GhostPlaybackState state, LaunchCutClock named, double shift, string tag)
            {
                Assert.True(positioner.TryResolvePlaybackWorldPosition(0, rec, state, ut, out Vector3d world, named), tag);
                double off = (world - Place(kerbin, Samples().Single(p => p.ut == ut), shift)).magnitude;
                Assert.True(off < 0.01, kind + " " + tag + " off by " + off + " m");
            }
            GhostPlaybackState Stamped(LaunchCutClock clock, double shift) => new GhostPlaybackState
            {
                launchCut = clock, bodyFixedShiftSeconds = shift, loopTurnBackBodies = Loop, loopTurnBackLiveUT = 90000.0,
            };

            // Between the two cuts, past both, and past the exit, each with another time's stamp.
            Reads(300, Stamped(cut, 7.0), null, -2000.0, "after the first cut");
            Reads(340, Stamped(cut, -2000.0), null, -2500.0, "a tick after the second cut");
            Reads(400, Stamped(cut, -2500.0), null, 0.0, "past the exit");
            // No ghost: the cut the caller names, else the recorded place.
            Reads(340, null, cut, -2500.0, "no state");
            Reads(340, null, null, 0.0, "the real flight");
            // The phasing knob of a scheduled loop, on every kind of section.
            Reads(340, Stamped(null, -900.0), null, -900.0, "knob");
            Reads(340, Stamped(null, 0.0), null, 0.0, "nothing stamped");
        }

        // An orbit-only planet is turned by the whole replay offset, never by the two added.
        [Fact]
        public void TheLoopTurnBack_ReplacesTheCutsShift()
        {
            CelestialBody kerbin = InstallKerbin();
            var state = new GhostPlaybackState
            {
                launchCut = new LaunchCutClock(new[] { 100.0 }, new[] { 2000.0 }, 390.0),
                loopTurnBackBodies = new LoopTurnBackBodies(new HashSet<string>(), new[] { "piece" }, null),
                loopTurnBackLiveUT = 5340.0,
            };
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            Assert.True(positioner.TryResolvePlaybackWorldPosition(
                0, Drawn("absolute"), state, 340.0, out Vector3d world));
            Assert.InRange((world - Place(kerbin, Samples()[1], 5000.0)).magnitude, 0.0, 0.01);
        }

        // A launch turned to its window's Sun leg (todo REAIM-MOON-LAUNCH): the zone distance and the far
        // watch read the ship where it is drawn, not a quarter turn behind it. From
        // Minmus the turn is about its tilted orbit, a dropped stage's and a docked ship's samples included.
        [Theory]
        [InlineData("absolute", false)]
        [InlineData("absolute", true)]
        [InlineData("checkpoint-frames", false)]
        [InlineData("checkpoint-frames", true)]
        [InlineData("flat", false)]
        [InlineData("flat", true)]
        [InlineData("parent-anchored", false)]
        [InlineData("parent-anchored", true)]
        [InlineData("beside-an-anchor", false)]
        [InlineData("beside-an-anchor", true)]
        public void EveryBodyFixedRead_TakesTheWindowsLaunchTurn(string kind, bool fromMinmus)
        {
            CelestialBody kerbin = InstallKerbin();
            var axis = new LaunchTurnAxis(TrajectoryMath.AxisTurn.OrbitNormal(6.0, 78.0), 90.0, 230.0);
            var state = new GhostPlaybackState
            {
                launchCut = new LaunchCutClock(new[] { 100.0 }, new[] { 2000.0 }, 390.0)
                {
                    Turn = fromMinmus
                        ? new LaunchSideTurn(90.0, 390.0, "Kerbin", ReaimLaunchPieceTests.Day, "Minmus", 40400.0, axis)
                        : new LaunchSideTurn(90.0, 390.0, "Kerbin", ReaimLaunchPieceTests.Day, "Mun", 138984.0),
                },
                loopTurnBackBodies = new LoopTurnBackBodies(new HashSet<string>(), new[] { "piece", "ship" }, null),
                loopTurnBackLiveUT = 5340.0,
            };
            BodyFixedTurn drawn = GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, 340.0).BodyFixedShiftFor("Kerbin");
            Assert.Equal(fromMinmus ? 5000.0 : 5000.0 - ReaimLaunchPieceTests.Day / 4.0, drawn.Seconds, 6);
            Assert.Equal(fromMinmus, drawn.Tilts);
            TrajectoryPoint p = Samples()[1];
            Assert.True(new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own)).TryResolvePlaybackWorldPosition(
                0, Drawn(kind), state, 340.0, out Vector3d world));
            Assert.InRange((world - drawn.WorldPosition(kerbin, p.latitude, p.longitude, p.altitude)).magnitude, 0.0, 0.01);
            Assert.True(!fromMinmus || (world - Place(kerbin, p, 5000.0)).magnitude > 10000.0);
        }

        // A pose built from recorded samples moves with the ship placed beside it, once, whichever
        // recording it came from; the read works the cut out for its own time, with a ghost or without.
        [Fact]
        public void AnAnchorPose_TurnsWithItsShip()
        {
            var cut = new LaunchCutClock(new[] { 100.0 }, new[] { 2000.0 }, 390.0);
            var state = new GhostPlaybackState
            {
                launchCut = cut, bodyFixedShiftSeconds = -2000.0,
                loopTurnBackBodies = Loop, loopTurnBackLiveUT = 90000.0,
            };
            double Turn(LoopTurnBack turn, string id, string body = "Kerbin")
                => ParsekFlightGhostPositioner.RecordedAnchorTurnSeconds(turn,
                    new AnchorPose(Vector3d.zero, Quaternion.identity, 0, id, id, body)).Seconds;
            LoopTurnBack drawn = GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, 340.0);
            LoopTurnBack read = ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, 340.0);
            foreach (LoopTurnBack turn in new[] { drawn, read })
            {
                Assert.Equal(-2000.0, Turn(turn, "ship"));
                Assert.Equal(-2000.0, Turn(turn, "a-recorded-station"));
                Assert.Equal(90000.0 - 340.0, Turn(turn, "ship", "Mun")); // the turn-back wins, alone
                Assert.Equal(0.0, Turn(turn, null)); // a live or inertial pose
            }
            Assert.Equal(0.0, Turn(ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, 395.0), "ship"));
            Assert.Equal(-2000.0, Turn(ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(null, 340.0, unstampedCut: cut), "ship"));
            Assert.Equal(0.0, Turn(ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(null, 340.0), "ship"));
        }

        [Fact]
        public void TheRelativeDraw_TurnsTheAnchorPose_AndOpensTheCutForItsFallback()
        {
            CelestialBody kerbin = InstallKerbin();
            harmony.Patch(AccessTools.Method(typeof(ParsekFlightGhostPositioner), "InterpolateAndPositionRecordedRelative"),
                prefix: new HarmonyMethod(typeof(Seen), nameof(Seen.Relative)));
            var state = new GhostPlaybackState
            {
                ghost = GhostSeamHandoverTests.Uninitialized<GameObject>(),
                launchCut = new LaunchCutClock(new[] { 100.0 }, new[] { 2000.0 }, 390.0), bodyFixedShiftSeconds = -2000.0,
                loopTurnBackBodies = Loop, loopTurnBackLiveUT = 90000.0,
            };
            Recording rec = Drawn("beside-an-anchor");
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            Seen.Shift = double.NaN;
            ((IGhostPositioner)positioner).InterpolateAndPositionRelative(
                0, rec, state, 340.0, true, new RelativeSectionPlaybackTarget("piece", 0, rec.TrackSections[0]));
            Assert.Equal(-2000.0, Seen.Shift);
            Assert.Equal(0.0, (double)Seen.Field.GetValue(positioner));

            Vector3d recorded = Place(kerbin, Samples()[1], 0.0);
            object[] args =
            {
                GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, 340.0),
                new AnchorPose(recorded, Quaternion.identity, 0, "ship", "ship", "Kerbin"), "piece",
                recorded, Quaternion.identity,
            };
            AccessTools.Method(typeof(ParsekFlightGhostPositioner), "TurnRecordedAnchorPoseBack").Invoke(positioner, args);
            Assert.InRange(((Vector3d)args[3] - Place(kerbin, Samples()[1], -2000.0)).magnitude, 0.0, 0.01);
        }

        [Fact]
        public void AFrameOutsideTheLoop_KeepsNoCut()
        {
            var state = new GhostPlaybackState { launchCut = new LaunchCutClock(new[] { 1.0 }, new[] { 2.0 }, 3.0) };
            GhostPlaybackLogic.StampLoopTurnBack(state, null, double.NaN);
            Assert.Null(state.launchCut);
        }

        // ------------------------------------------------------------------ the far watch's bare reads

        [Fact]
        public void TheFarWatch_NamesTheCutOfAShipOrDroppedStage_WithNoGhost()
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, 0, 1000, 1000, 5000, 1000, null, null, null, null,
                loiterCuts: new[] { new GhostPlaybackLogic.LoopCut { StartUT = 100, LengthSeconds = 200 } }, launchCutShiftEndUT: 600);
            ParsekFlight flight = GhostSeamHandoverTests.Uninitialized<ParsekFlight>();
            flight.Lane.cachedLoopUnits = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } }, new Dictionary<int, int> { { 0, 0 } });
            Assert.NotNull(unit.LaunchCut);
            Assert.Same(unit.LaunchCut, flight.LaunchCutForFarWatch(0, new Recording()));
            Assert.Same(unit.LaunchCut, flight.LaunchCutForFarWatch(4, new Recording { LoopSyncParentIdx = 0 }));
            Assert.Null(flight.LaunchCutForFarWatch(4, new Recording()));
            Assert.Null(flight.LaunchCutForFarWatch(4, null));

            // The two reads sit in a live-scene method: every bare one there names the cut.
            string code = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "FarWatchController.Gaps.cs"))));
            string[] bare = code.Split('\n').Where(l => l.Contains("TryResolvePlaybackWorldPosition(") && l.Contains(", null, ")).ToArray();
            Assert.Equal(2, bare.Length);
            Assert.All(bare, l => Assert.Matches(@", null, \w+, out \w+, host\.LaunchCutForFarWatch\(\w+, rec\)\)", l));
        }

        // ------------------------------------------------------------------ the second ghost's map marker

        [Fact]
        public void TheEarlySecondGhostsMarker_IsWhereItsGhostIsDrawn_InFlightAndInTheTrackingStation()
        {
            CelestialBody kerbin = InstallKerbin();
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0 }, 0, 1000, 1000, 5000, 1000, null, null, null, null,
                loiterCuts: new[] { new GhostPlaybackLogic.LoopCut { StartUT = 100, LengthSeconds = 220 } }, launchCutShiftEndUT: 390);
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } }, new Dictionary<int, int> { { 0, 0 } });
            var committed = new List<Recording> { Drawn("absolute") };
            committed[0].Points.AddRange(Samples());
            var resolver = new GhostMapPlacementResolver("GhostMap", "Map marker", "launch-cut-test-", null, name => kerbin);
            foreach ((double head, double shift) in new[] { (300.0, 0.0), (340.0, -220.0) })
            {
                int cached = -1;
                Assert.True(ParsekFlightMapMarkers.TryResolveOverlapInstanceHead(
                    resolver, committed, 0, head, 9000.0, units, null, ref cached,
                    out GhostMapPlacementResolver.GhostMapPlacement placement, GhostPlaybackLogic.PrimaryCopyCycle), "refused: " + placement.Refusal);
                Vector3d at = Place(kerbin, Samples().Single(p => p.ut == head), shift);
                Assert.InRange((placement.WorldPos - at).magnitude, 0.0, 0.01);
            }

            // The Tracking Station's twin is a method of the live scene.
            string ts = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Controllers", "ParsekTrackingStation.cs"))));
            Assert.Contains("ResolveCopyMarkerShiftSeconds(recordingIndex, headUT, cachedLoopUnits, currentUT),", ts);
        }

        // ------------------------------------------------------------------ a window's launch side is drawn

        private static ReaimedTrajectory Window(SegmentEnvironment environment = SegmentEnvironment.ExoPropulsive)
        {
            Recording rec = Drawn("absolute");
            TrackSection section = rec.TrackSections[0];
            section.environment = environment;
            rec.TrackSections[0] = section;
            rec.Points.AddRange(Samples());
            var orbit = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 500, endUT = 800, bodyName = "Kerbin", semiMajorAxis = 7e5 },
            };
            return new ReaimedTrajectory(rec, orbit, null, 0.0, null, null, double.NaN, 450.0, 0.0);
        }

        private static class Seen
        {
            public static IPlaybackTrajectory Source;
            public static double Shift;

            public static bool Core(ParsekFlightGhostPositioner __instance, IPlaybackTrajectory traj)
            {
                Source = traj;
                Shift = (double)Field.GetValue(__instance);
                return false;
            }

            public static bool Relative(ParsekFlightGhostPositioner __instance, IPlaybackTrajectory traj)
                => Core(__instance, traj);

            public static readonly FieldInfo Field = typeof(ParsekFlightGhostPositioner).GetField(
                "activeBodyFixedShiftSeconds", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        }

        [Fact]
        public void TheFlightDraw_OfTheRecordedLaunch_HasTheStampedShift()
        {
            harmony.Patch(AccessTools.Method(typeof(ParsekFlightGhostPositioner), "InterpolateAndPositionEntryCore"),
                prefix: new HarmonyMethod(typeof(Seen), nameof(Seen.Core)));
            Seen.Source = null;
            Seen.Shift = double.NaN;
            ReaimedTrajectory window = Window();
            var state = new GhostPlaybackState
            {
                ghost = GhostSeamHandoverTests.Uninitialized<GameObject>(), bodyFixedShiftSeconds = -1234.5,
            };
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            // The engine's own call: no orbit of the window covers this time.
            ((IGhostPositioner)positioner).PositionFromOrbit(0, window, state, 340.0);
            Assert.Same(window.Inner, Seen.Source);
            Assert.Equal(-1234.5, Seen.Shift);
            Assert.Equal(0.0, (double)Seen.Field.GetValue(positioner)); // closed after the call
        }

        private sealed class HandedTo : IGhostPositioner
        {
            public readonly List<IPlaybackTrajectory> Placed = new List<IPlaybackTrajectory>();
            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Placed.Add(traj);
            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx, RelativeSectionPlaybackTarget target) => Placed.Add(traj);
            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target, out double a, out double b) { a = b = double.NaN; return false; }
            public void PositionAtPoint(int index, IPlaybackTrajectory traj, GhostPlaybackState state, TrajectoryPoint point) => Placed.Add(traj);
            public void PositionAtSurface(int index, IPlaybackTrajectory traj, GhostPlaybackState state) => Placed.Add(traj);
            public void PositionFromOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut) => Placed.Add(traj);
            public void PositionLoop(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut, bool suppressFx) => Placed.Add(traj);
            public bool TryResolveExplosionAnchorPosition(int index, IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 world) { world = default(Vector3); return false; }
            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state, IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex) => default(ZoneRenderingResult);
        }

        // The early second ghost's placement. PositionLoop reads points, sections and orbits, so handed
        // the window itself it would find none on the launch side.
        [Theory]
        [InlineData(340.0, true)]
        [InlineData(600.0, false)]
        public void TheLoopDraw_IsHandedTheRecordingOnTheLaunchSideOnly(double ut, bool recorded)
        {
            var to = new HandedTo();
            var engine = new GhostPlaybackEngine(to);
            ReaimedTrajectory window = Window();
            typeof(GhostPlaybackEngine).GetMethod("PositionLoopAtPlaybackUT", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(engine, new object[] { 0, window, new GhostPlaybackState(), ut, true, "test" });
            Assert.Same(recorded ? window.Inner : window, Assert.Single(to.Placed));
        }

        // A loop that opens on the pad: warp must not hide the standing ship, and its speed and body
        // before it is first placed come from the recording.
        [Fact]
        public void TheWarpRuleAndThePendingSpeed_ReadTheRecordingOnTheLaunchSide()
        {
            InstallKerbin();
            ReaimedTrajectory pad = Window(SegmentEnvironment.SurfaceStationary);
            Assert.True(GhostPlaybackLogic.IsSurfaceStationaryAtPlaybackUT(pad, 340.0));
            Assert.False(GhostPlaybackLogic.IsSurfaceStationaryAtPlaybackUT(pad, 600.0));
            Assert.False(GhostPlaybackLogic.IsSurfaceStationaryAtPlaybackUT(Window(), 340.0));

            Assert.True(GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(pad, 340.0, out InterpolationResult pending));
            Assert.Equal("Kerbin", pending.bodyName);
            Assert.Equal(90000.0, pending.altitude, 3);
        }
    }
}
