using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek.Patches;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Map icons step 6: one placement record per ghost map vessel per frame
    /// (<see cref="GhostIconPlacement"/>) decides the stock line, the stock icon and Parsek's plain
    /// marker together. These cells pin the pure halves: every line branch to its mode, the record
    /// the pass builds, the renderer state the Postfix enforces, the marker rule, the Placed
    /// writer's seed and roll-back rules, the approach-mark and zoom-fade decisions, the situation
    /// input, and the Mun 4 two-icons shape (Vlad's report of 2026-12-05).
    /// </summary>
    [Collection("Sequential")]
    public class GhostIconPlacementTests : IDisposable
    {
        private const uint Pid = 81_004u;

        public GhostIconPlacementTests()
        {
            GhostIconPlacement.ResetForTesting();
            GhostIconPlacedWriter.ResetForTesting();
            GhostOrbitLinePatch.ResetPassDecisionsForTesting();
        }

        public void Dispose()
        {
            GhostIconPlacement.ResetForTesting();
            GhostIconPlacedWriter.ResetForTesting();
            GhostOrbitLinePatch.ResetPassDecisionsForTesting();
        }

        // ---- every line branch to a mode ----

        /// <summary>
        /// The shape each classifier branch produces (line on, icon on the conic, terminal), the
        /// mode it gets for each pose the pass can find, and the line / icon the renderer then
        /// draws. Columns of the pose: Recorded, Tail, BeforeStart, PastEnd, Refused.
        /// </summary>
        public static IEnumerable<object[]> Branches()
        {
            // Off the conic: the pose decides.
            foreach (string r in new[]
            {
                "director-traced-path-suppress", "polyline-owns-phase", "below-atmosphere",
                "terminal-below-atmosphere", "past-body-frame-end", "before-body-frame-start",
                "stale-segment-awaiting-reseed", "post-polyline-release-grace",
                "director-terminal-suppress",
            })
                yield return new object[] { r, false, false, false,
                    "Placed", "Placed", "Hidden", "Fallback", "Fallback" };
            // On the conic with the icon the drive placed: Conic whatever the pose.
            foreach (string r in new[] { "director-stockconic-visible", "visible-body-frame", "parking-conic-loiter-hold" })
                yield return new object[] { r, true, true, false,
                    "Conic", "Conic", "Conic", "Conic", "Conic" };
            // A conic branch whose reveal the drive refused: off the conic this frame.
            foreach (string r in new[] { "director-stockconic-visible", "visible-body-frame" })
                yield return new object[] { r, true, false, false,
                    "Placed", "Placed", "Hidden", "Fallback", "Fallback" };
            // The terminal branch: Conic only when no recorded pose is at the head.
            yield return new object[] { "terminal-visible", true, true, true,
                "Placed", "Conic", "Hidden", "Conic", "Conic" };
        }

        [Theory]
        [MemberData(nameof(Branches))]
        public void EveryBranch_MapsToAMode(
            string branch, bool lineActive, bool iconShown, bool terminal,
            string recorded, string tail, string beforeStart, string pastEnd, string refused)
        {
            var poses = new[]
            {
                GhostIconPoseKind.Recorded, GhostIconPoseKind.Tail, GhostIconPoseKind.BeforeStart,
                GhostIconPoseKind.PastEnd, GhostIconPoseKind.Refused,
            };
            var expected = new[] { recorded, tail, beforeStart, pastEnd, refused };
            for (int i = 0; i < poses.Length; i++)
            {
                GhostIconMode mode = GhostIconPlacement.ResolveMode(
                    lineActive, iconShown, terminal, poses[i], writerAccepted: true);
                Assert.True(expected[i] == mode.ToString(),
                    branch + " pose=" + poses[i] + " expected " + expected[i] + " got " + mode);

                // The renderer follows the mode: the line exactly on Conic.
                GhostOrbitLinePatch.ResolveRendererState(true, false, mode, lineActive,
                    iconShown ? OrbitRendererBase.DrawIcons.OBJ : OrbitRendererBase.DrawIcons.NONE,
                    out bool line, out OrbitRendererBase.DrawIcons icons);
                Assert.Equal(mode == GhostIconMode.Conic, line);
                Assert.Equal(mode == GhostIconMode.Conic || mode == GhostIconMode.Placed,
                    icons != OrbitRendererBase.DrawIcons.NONE);
            }
            Assert.Equal(!(lineActive && iconShown && !terminal),
                GhostIconPlacement.NeedsPose(lineActive, iconShown, terminal));
        }

        [Fact]
        public void WriterRefusal_IsFallback_NeverPlaced()
        {
            Assert.Equal(GhostIconMode.Fallback, GhostIconPlacement.ResolveMode(
                false, false, false, GhostIconPoseKind.Recorded, writerAccepted: false));
            Assert.Equal(GhostIconMode.Fallback, GhostIconPlacement.ResolveMode(
                true, true, true, GhostIconPoseKind.Recorded, writerAccepted: false));
        }

        /// <summary>
        /// The branch table above names every reason the classifier can write: a new branch reds
        /// here until it is given a mode row.
        /// </summary>
        [Fact]
        public void BranchTable_CoversEveryClassifierReason()
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Patches", "GhostOrbitLinePatch.cs")));
            int start = src.IndexOf("internal static LineBranchDecision ClassifyLineBranch(", StringComparison.Ordinal);
            int end = src.IndexOf("internal static class GhostOrbitArcCheck", StringComparison.Ordinal);
            Assert.True(start > 0 && end > start);
            string body = src.Substring(start, end - start);
            var reasons = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(body, @"d\.Reason\s*=\s*([^;]+);"))
                foreach (Match lit in Regex.Matches(m.Groups[1].Value, "\"([a-z-]+)\""))
                    reasons.Add(lit.Groups[1].Value);
            var table = new HashSet<string>(StringComparer.Ordinal);
            foreach (object[] row in Branches())
                table.Add((string)row[0]);
            Assert.Equal(13, reasons.Count);
            Assert.True(table.SetEquals(reasons),
                "classifier reasons: " + string.Join(",", reasons) + " / table: " + string.Join(",", table));
        }

        // ---- the renderer without a placement ----

        [Fact]
        public void NoPlacement_TheBranchDrawsAsBefore()
        {
            GhostOrbitLinePatch.ResolveRendererState(false, false, GhostIconMode.Hidden, true,
                OrbitRendererBase.DrawIcons.ALL, out bool line, out OrbitRendererBase.DrawIcons icons);
            Assert.True(line);
            Assert.Equal(OrbitRendererBase.DrawIcons.ALL, icons);
        }

        [Fact]
        public void ConicFrame_KeepsTheBranchIcons_PlacedFrameIsObjOnly()
        {
            GhostOrbitLinePatch.ResolveRendererState(true, false, GhostIconMode.Conic, true,
                OrbitRendererBase.DrawIcons.ALL, out _, out OrbitRendererBase.DrawIcons conic);
            Assert.Equal(OrbitRendererBase.DrawIcons.ALL, conic);
            GhostOrbitLinePatch.ResolveRendererState(true, false, GhostIconMode.Placed, true,
                OrbitRendererBase.DrawIcons.ALL, out bool line, out OrbitRendererBase.DrawIcons placed);
            Assert.False(line);
            Assert.Equal(OrbitRendererBase.DrawIcons.OBJ, placed);
        }

        // ---- the record and the store ----

        [Fact]
        public void Store_ThisFrameAndLatest()
        {
            GhostIconPlacement.Record(new GhostIconPlacement { Pid = Pid, Frame = 10, Mode = GhostIconMode.Placed });
            Assert.True(GhostIconPlacement.TryGetThisFrame(Pid, 10, out GhostIconPlacement p));
            Assert.Equal(GhostIconMode.Placed, p.Mode);
            Assert.False(GhostIconPlacement.TryGetThisFrame(Pid, 11, out _));
            Assert.True(GhostIconPlacement.TryGetLatest(Pid, out _));
            GhostIconPlacement.Forget(Pid);
            Assert.False(GhostIconPlacement.TryGetLatest(Pid, out _));
        }

        [Theory]
        [InlineData(10, 10, true)]
        [InlineData(10, 11, true)]
        [InlineData(10, 12, false)]
        [InlineData(11, 10, false)]
        public void FreshForDrive_IsThisFrameOrTheOneBefore(int recordFrame, int frame, bool fresh)
        {
            Assert.Equal(fresh, GhostIconPlacement.IsFreshForDrive(recordFrame, frame));
        }

        [Fact]
        public void BuildRecord_CarriesThePoseOnlyWhenPlacedOrFallback()
        {
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            var pose = new GhostIconPlacementPass.PoseResolution
            {
                Kind = GhostIconPoseKind.Recorded,
                Body = kerbin,
                BodyRelative = new Vector3d(0, 0, 650000.0),
                SampleUT = 87.5,
            };
            GhostIconPlacement placed = GhostIconPlacementPass.BuildRecord(
                Pid, 7, 100.0, "polyline-owns-phase", false, false, false, pose, writerAccepted: true);
            Assert.Equal(GhostIconMode.Placed, placed.Mode);
            Assert.True(placed.Shown);
            Assert.True(placed.HasPose);
            Assert.Equal(50000.0, placed.Altitude, 6);
            // The recorded-clock instant rides with the pose (the tracer's loop-wrap read).
            Assert.Equal(87.5, placed.SampleUT);

            GhostIconPlacement conic = GhostIconPlacementPass.BuildRecord(
                Pid, 7, 100.0, "visible-body-frame", true, true, false, pose, writerAccepted: true);
            Assert.Equal(GhostIconMode.Conic, conic.Mode);
            Assert.True(conic.Shown);
            Assert.False(conic.HasPose);
            Assert.True(double.IsNaN(conic.SampleUT));
        }

        [Fact]
        public void ModeToken_IsTheLowerCaseModeAndNoneWithoutARecord()
        {
            Assert.Equal("conic", GhostIconPlacement.ModeToken(true, GhostIconMode.Conic));
            Assert.Equal("placed", GhostIconPlacement.ModeToken(true, GhostIconMode.Placed));
            Assert.Equal("fallback", GhostIconPlacement.ModeToken(true, GhostIconMode.Fallback));
            Assert.Equal("hidden", GhostIconPlacement.ModeToken(true, GhostIconMode.Hidden));
            // No record this frame wins over whatever the default mode reads.
            Assert.Equal("none", GhostIconPlacement.ModeToken(false, GhostIconMode.Placed));
            Assert.Equal("none", GhostIconPlacement.ModeToken(true, (GhostIconMode)99));
        }

        [Fact]
        public void ResolverAnswer_ToPoseKind()
        {
            // (A Theory would put the internal enums on a public signature, CS0051.)
            Assert.Equal(GhostIconPoseKind.Recorded, GhostIconPlacementPass.ClassifyResolverAnswer(
                true, GhostMapPlacementResolver.PlacementSource.Samples,
                GhostMapPlacementResolver.PlacementRefusal.None, 50.0, 0.0));
            Assert.Equal(GhostIconPoseKind.Recorded, GhostIconPlacementPass.ClassifyResolverAnswer(
                true, GhostMapPlacementResolver.PlacementSource.PolylineHead,
                GhostMapPlacementResolver.PlacementRefusal.None, 50.0, 0.0));
            Assert.Equal(GhostIconPoseKind.Recorded, GhostIconPlacementPass.ClassifyResolverAnswer(
                true, GhostMapPlacementResolver.PlacementSource.MeshPose,
                GhostMapPlacementResolver.PlacementRefusal.None, 50.0, 0.0));
            Assert.Equal(GhostIconPoseKind.Tail, GhostIconPlacementPass.ClassifyResolverAnswer(
                true, GhostMapPlacementResolver.PlacementSource.OrbitTail,
                GhostMapPlacementResolver.PlacementRefusal.None, 50.0, 0.0));
            Assert.Equal(GhostIconPoseKind.Tail, GhostIconPlacementPass.ClassifyResolverAnswer(
                true, GhostMapPlacementResolver.PlacementSource.TailSlide,
                GhostMapPlacementResolver.PlacementRefusal.None, 50.0, 0.0));
            Assert.Equal(GhostIconPoseKind.BeforeStart, GhostIconPlacementPass.ClassifyResolverAnswer(
                false, GhostMapPlacementResolver.PlacementSource.None,
                GhostMapPlacementResolver.PlacementRefusal.OutsideRecording, 5.0, 10.0));
            Assert.Equal(GhostIconPoseKind.PastEnd, GhostIconPlacementPass.ClassifyResolverAnswer(
                false, GhostMapPlacementResolver.PlacementSource.None,
                GhostMapPlacementResolver.PlacementRefusal.OutsideRecording, 50.0, 10.0));
            Assert.Equal(GhostIconPoseKind.Refused, GhostIconPlacementPass.ClassifyResolverAnswer(
                false, GhostMapPlacementResolver.PlacementSource.None,
                GhostMapPlacementResolver.PlacementRefusal.CheckpointSection, 50.0, 10.0));
        }

        // ---- the plain marker: superset unless placed ----

        [Fact]
        public void PlainMarker_DrawsExactlyOnFallback()
        {
            Assert.True(GhostIconPlacement.ShouldDrawPlainMarker(true, GhostIconMode.Fallback, false));
            Assert.False(GhostIconPlacement.ShouldDrawPlainMarker(true, GhostIconMode.Placed, true));
            Assert.False(GhostIconPlacement.ShouldDrawPlainMarker(true, GhostIconMode.Conic, true));
            Assert.False(GhostIconPlacement.ShouldDrawPlainMarker(true, GhostIconMode.Hidden, true));
            Assert.True(GhostIconPlacement.ShouldDrawPlainMarker(false, GhostIconMode.Conic, true));
            Assert.False(GhostIconPlacement.ShouldDrawPlainMarker(false, GhostIconMode.Fallback, false));
        }

        /// <summary>One icon at most per ghost per frame, whatever the record says.</summary>
        [Fact]
        public void NeverTheStockIconAndThePlainMarkerOnOneFrame()
        {
            foreach (GhostIconMode mode in Enum.GetValues(typeof(GhostIconMode)))
            foreach (bool traced in new[] { false, true })
            foreach (bool poly in new[] { false, true })
            foreach (bool legacy in new[] { false, true })
            {
                GhostOrbitLinePatch.ResolveRendererState(true, false, mode, true,
                    OrbitRendererBase.DrawIcons.OBJ, out _, out OrbitRendererBase.DrawIcons icons);
                bool stockIcon = icons != OrbitRendererBase.DrawIcons.NONE;
                bool marker = GhostMapPresence.ResolveMarkerDrawDecisionWithPlacement(
                    true, mode, traced, poly, legacy);
                Assert.False(stockIcon && marker, mode + " draws both icons");
                // Fallback draws the marker: no gap while the stock icon is off.
                if (mode == GhostIconMode.Fallback)
                    Assert.True(marker);
            }
        }

        // ---- the Mun 4 report ----

        // ---- the flight model rule and the short checkpoint (todo MAP-ICON-STALE-FLIGHT-MESH-POSE) ----

        private static GhostMapPlacementResolver StampedResolver(CelestialBody body, Vector3d model, int stamp)
        {
            return new GhostMapPlacementResolver("GhostIconPlace", "Icon placement", "icon-place-test-",
                (int index, out Vector3d pos, out int positionedFrame) =>
                {
                    pos = model;
                    positionedFrame = stamp;
                    return true;
                },
                bodyLookup: name => name == body.bodyName ? body : null);
        }

        private static Recording EveDescent(double checkpointSeconds)
        {
            double cpStart = 345.84;
            double cpEnd = cpStart + checkpointSeconds;
            var seg = new OrbitSegment
            {
                startUT = cpStart, endUT = cpEnd, bodyName = "Eve",
                semiMajorAxis = -6347493.5, eccentricity = 1.126,
            };
            var b = new RecordingBuilder("Eve descent").WithRecordingId("eve-descent")
                .AddTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute,
                    TrackSectionSource.Active, 281.70, 345.46,
                    frames: new List<TrajectoryPoint>
                    {
                        EvePt(281.70, -7.0, 147.0, 1300000.0), EvePt(345.46, -7.6, 148.0, 1223264.0),
                    })
                .AddOrbitalCheckpointSection(cpStart, cpEnd, seg)
                .AddTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute,
                    TrackSectionSource.Active, cpEnd, cpEnd + 190.0,
                    frames: new List<TrajectoryPoint>
                    {
                        EvePt(cpEnd, -7.67, 148.2, 1215013.0), EvePt(cpEnd + 190.0, -9.0, 152.0, 740000.0),
                    })
                .AddPoint(281.70, -7.0, 147.0, 1300000.0, "Eve")
                .AddPoint(345.46, -7.6, 148.0, 1223264.0, "Eve")
                .AddPoint(cpEnd, -7.67, 148.2, 1215013.0, "Eve")
                .AddPoint(cpEnd + 190.0, -9.0, 152.0, 740000.0, "Eve");
            var rec = new Recording { RecordingId = "eve-descent", VesselName = "Eve descent" };
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(b.BuildTrajectoryNode(), rec);
            return rec;
        }

        private static TrajectoryPoint EvePt(double ut, double lat, double lon, double alt)
        {
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt,
                bodyName = "Eve", rotation = UnityEngine.Quaternion.identity,
            };
        }

        /// <summary>
        /// V3L at Eve (run 2026-12-21_1058): the engine left the re-aimed member's flight model
        /// alone for frames on end while the world frame turned, and the pass took that stale
        /// transform over the recorded pose (dPos 1,851,567 m into Eve, then 219,687,978 m out).
        /// A model stamped on an earlier frame is refused and the recorded pose kept; a model
        /// stamped this frame replaces it exactly as before.
        /// </summary>
        [Fact]
        public void FlightMeshPose_StaleModelKeepsTheRecordedPose_FreshModelStillWins()
        {
            CelestialBody eve = TestBodyRegistry.CreateBody("Eve", 700000.0, 8.1717302e12);
            Recording rec = EveDescent(0.66);
            var model = new Vector3d(-2.19e8, 1.0e7, 3.0e6);
            int cache = -1;
            GhostIconPlacementPass.PoseResolution recorded = GhostIconPlacementPass.ResolveRecordedPose(
                StampedResolver(eve, model, 21389), rec, 3, 300.0, 0.0, ref cache);
            Assert.Equal(GhostIconPoseKind.Recorded, recorded.Kind);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, recorded.Source);

            GhostIconPlacementPass.PoseResolution stale = GhostIconPlacementPass.ApplyFlightMeshPose(
                recorded, StampedResolver(eve, model, 21389), 3, meshPoseAllowed: true, frame: 21390);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, stale.Source);
            Assert.Equal(recorded.BodyRelative.x, stale.BodyRelative.x);
            Assert.Equal(recorded.BodyRelative.y, stale.BodyRelative.y);
            Assert.Equal(recorded.BodyRelative.z, stale.BodyRelative.z);
            GhostIconPlacement staleRecord = GhostIconPlacementPass.BuildRecord(
                Pid, 21390, 300.0, "director-terminal-suppress", false, false, false, stale, writerAccepted: true);
            Assert.Equal("Samples", staleRecord.Source);
            Assert.Equal(GhostIconMode.Placed, staleRecord.Mode);

            GhostIconPlacementPass.PoseResolution fresh = GhostIconPlacementPass.ApplyFlightMeshPose(
                recorded, StampedResolver(eve, model, 21390), 3, meshPoseAllowed: true, frame: 21390);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.MeshPose, fresh.Source);
            Vector3d expected = model - eve.position;
            Assert.Equal(expected.x, fresh.BodyRelative.x);
            Assert.Equal(expected.y, fresh.BodyRelative.y);
            Assert.Equal(expected.z, fresh.BodyRelative.z);
            Assert.Equal(recorded.Kind, fresh.Kind);
            Assert.Equal(recorded.SampleUT, fresh.SampleUT);
            Assert.Equal("Mesh", GhostIconPlacementPass.BuildRecord(
                Pid, 21390, 300.0, "director-terminal-suppress", false, false, false, fresh,
                writerAccepted: true).Source);

            // The polyline phase keeps the model out whatever its stamp.
            GhostIconPlacementPass.PoseResolution polyline = GhostIconPlacementPass.ApplyFlightMeshPose(
                recorded, StampedResolver(eve, model, 21390), 3, meshPoseAllowed: false, frame: 21390);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, polyline.Source);
        }

        /// <summary>
        /// V3L at Eve: a 0.66 s on-rails checkpoint between two point sections refused the pose for
        /// a frame or two at 100x, the icon fell back and then to its conic (the stock line on for
        /// two frames, a line-blink). The samples now bridge such a short checkpoint, so the ghost
        /// stays Placed; a long checkpoint is still a conic phase and falls back as before.
        /// </summary>
        [Fact]
        public void ShortCheckpoint_StaysPlaced_LongCheckpointStillFallsBack()
        {
            CelestialBody eve = TestBodyRegistry.CreateBody("Eve", 700000.0, 8.1717302e12);
            GhostMapPlacementResolver resolver = new GhostMapPlacementResolver(
                "GhostIconPlace", "Icon placement", "icon-place-test-", null,
                bodyLookup: name => name == "Eve" ? eve : null);

            int cache = -1;
            GhostIconPlacementPass.PoseResolution inShort = GhostIconPlacementPass.ResolveRecordedPose(
                resolver, EveDescent(0.66), 3, 346.10, 0.0, ref cache);
            Assert.Equal(GhostIconPoseKind.Recorded, inShort.Kind);
            GhostIconPlacement shortRecord = GhostIconPlacementPass.BuildRecord(
                Pid, 21778, 346.10, "director-terminal-suppress", false, false, false, inShort, writerAccepted: true);
            Assert.Equal(GhostIconMode.Placed, shortRecord.Mode);
            Assert.Equal("Samples", shortRecord.Source);

            cache = -1;
            GhostIconPlacementPass.PoseResolution inLong = GhostIconPlacementPass.ResolveRecordedPose(
                resolver, EveDescent(120.0), 3, 400.0, 0.0, ref cache);
            Assert.Equal(GhostIconPoseKind.Refused, inLong.Kind);
            Assert.Equal(GhostIconMode.Fallback, GhostIconPlacementPass.BuildRecord(
                Pid, 21778, 400.0, "director-terminal-suppress", false, false, false, inLong,
                writerAccepted: false).Mode);
        }

        // "Ghost: Mun 4 - SPL" (TS row "Orbiting Kerbin", MET 2m 26s, flight map view, 2026-12-05)
        // showed two icons: the plain marker with its label on the drawn path, and the stock icon
        // far away, on an orbit the ghost was not on yet. No log of the report exists, so these
        // cells pin the two shapes that give that picture on the code before step 6, run each
        // through the old rule and the new one, and assert one icon, at the recording's own pose.

        private const double Mun4LaunchUT = 100.0;
        private const double Mun4UT = Mun4LaunchUT + 146.0;

        private static Recording LoadMun4(RecordingBuilder builder, string id, TerminalState? terminal)
        {
            var rec = new Recording { RecordingId = id, VesselName = "Mun 4 - SPL" };
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(builder.BuildTrajectoryNode(), rec);
            rec.TerminalStateValue = terminal;
            return rec;
        }

        // The ascent: a point every 20 s from the pad to 70 km, 100 to 400.
        private static RecordingBuilder Mun4Ascent(RecordingBuilder b, double fromUT, double toUT)
        {
            for (double ut = fromUT; ut <= toUT + 1e-9; ut += 20.0)
            {
                double t = (ut - Mun4LaunchUT) / 300.0;
                b.AddPoint(ut, -0.1, -74.6 + 20.0 * t, 70000.0 * t);
            }
            return b;
        }

        private static GhostMapPlacementResolver Mun4Resolver(CelestialBody kerbin)
        {
            return new GhostMapPlacementResolver("GhostIconPlace", "Icon placement", "icon-place-test-",
                null, bodyLookup: name => name == "Kerbin" ? kerbin : null);
        }

        private static int IconsDrawn(OrbitRendererBase.DrawIcons stockIcons, params bool[] markers)
        {
            int n = stockIcons != OrbitRendererBase.DrawIcons.NONE ? 1 : 0;
            foreach (bool m in markers)
                n += m ? 1 : 0;
            return n;
        }

        /// <summary>
        /// Shape 1, a split flight: the ascent piece replays (no ghost vessel of its own, so its plain
        /// marker draws on its line), while the orbit piece that ends Orbiting already has a ghost
        /// vessel seeded on its terminal orbit (no recorded bounds: the terminal-visible branch,
        /// every icon on, stock propagating the seed at the live clock). The old rule draws both.
        /// The pass finds the orbit piece's recording not started at the live clock: Hidden.
        /// </summary>
        [Fact]
        public void Mun4_LaterPieceSeededOnItsTerminalOrbit_WhileTheAscentReplays_OneIcon()
        {
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            GhostMapPlacementResolver resolver = Mun4Resolver(kerbin);
            Recording ascent = LoadMun4(Mun4Ascent(new RecordingBuilder("Mun 4 - SPL")
                .WithRecordingId("mun4-ascent"), 100.0, 400.0), "mun4-ascent", null);
            Recording orbit = LoadMun4(new RecordingBuilder("Mun 4 - SPL")
                .WithRecordingId("mun4-orbit")
                .AddPoint(400.0, -0.1, -54.6, 70000.0)
                .AddPoint(420.0, -0.1, -50.0, 75000.0)
                .AddOrbitSegment(420.0, 3000.0), "mun4-orbit", TerminalState.Orbiting);

            // The old rule: the orbit piece's line branch draws its icons, the ascent's marker draws.
            GhostOrbitLinePatch.ResolveRendererState(false, false, GhostIconMode.Conic, true,
                OrbitRendererBase.DrawIcons.ALL, out bool oldLine, out OrbitRendererBase.DrawIcons oldIcons);
            bool ascentMarker = true; // no ghost vessel: the marker path draws, before and after
            Assert.True(oldLine);
            Assert.Equal(2, IconsDrawn(oldIcons, ascentMarker));

            // The new rule: the pass asks the orbit piece's own recording at the live clock.
            Assert.True(GhostIconPlacement.NeedsPose(true, true, terminalBranch: true));
            int cache = -1;
            GhostIconPlacementPass.PoseResolution pose = GhostIconPlacementPass.ResolveRecordedPose(
                resolver, orbit, 1, Mun4UT, 0.0, ref cache);
            Assert.Equal(GhostIconPoseKind.BeforeStart, pose.Kind);
            GhostIconPlacement record = GhostIconPlacementPass.BuildRecord(
                Pid, 4410, Mun4UT, "terminal-visible", true, true, true, pose, writerAccepted: false);
            Assert.Equal(GhostIconMode.Hidden, record.Mode);
            Assert.False(record.Shown);
            GhostOrbitLinePatch.ResolveRendererState(true, false, record.Mode, true,
                OrbitRendererBase.DrawIcons.ALL, out bool newLine, out OrbitRendererBase.DrawIcons newIcons);
            Assert.False(newLine);
            bool orbitPieceMarker = GhostMapPresence.ResolveMarkerDrawDecisionWithPlacement(
                true, record.Mode, false, false, true);
            Assert.False(orbitPieceMarker);
            Assert.Equal(1, IconsDrawn(newIcons, ascentMarker, orbitPieceMarker));

            // The one icon left is the ascent's, where the ascent recording is.
            cache = -1;
            GhostIconPlacementPass.PoseResolution ascentPose = GhostIconPlacementPass.ResolveRecordedPose(
                resolver, ascent, 0, Mun4UT, 0.0, ref cache);
            Assert.Equal(GhostIconPoseKind.Recorded, ascentPose.Kind);
            Assert.Equal(GhostMapPlacementResolver.PlacementSource.Samples, ascentPose.Source);
        }

        /// <summary>
        /// Shape 2, one recording: the ghost vessel of a flight that ends Orbiting was seeded on its
        /// terminal orbit, and early in the flight (the ascent drawn by Parsek's line) the line
        /// classifier reads the terminal-visible branch: the old rule shows the stock icon wherever
        /// stock propagates the seed. The pass places it at the published polyline head (or the
        /// recorded samples): Placed, the line off, no plain marker, one icon at the recorded pose.
        /// Past the recording's end the same ghost is Conic again, on its terminal orbit.
        /// </summary>
        [Fact]
        public void Mun4_TerminalSeededGhostEarlyInFlight_OneIconAtTheRecordedPose()
        {
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            GhostMapPlacementResolver resolver = Mun4Resolver(kerbin);
            Recording flight = LoadMun4(Mun4Ascent(new RecordingBuilder("Mun 4 - SPL")
                    .WithRecordingId("mun4"), 100.0, 400.0)
                .AddOrbitSegment(400.0, 3000.0), "mun4", TerminalState.Orbiting);

            // The old rule: the terminal-visible branch shows every icon on the seed conic, and no
            // pose was ever written, so the icon is where stock propagates the seed.
            GhostOrbitLinePatch.ResolveRendererState(false, false, GhostIconMode.Conic, true,
                OrbitRendererBase.DrawIcons.ALL, out bool oldLine, out OrbitRendererBase.DrawIcons oldIcons);
            Assert.True(oldLine);
            Assert.Equal(OrbitRendererBase.DrawIcons.ALL, oldIcons);
            Assert.False(GhostIconPlacement.TryGetThisFrame(Pid, 4410, out _));

            // The new rule, from the recorded samples.
            int cache = -1;
            GhostIconPlacementPass.PoseResolution samples = GhostIconPlacementPass.ResolveRecordedPose(
                resolver, flight, 0, Mun4UT, 0.0, ref cache);
            Assert.Equal(GhostIconPoseKind.Recorded, samples.Kind);
            Assert.Equal(Mun4UT, samples.SampleUT);
            GhostIconPlacement fromSamples = GhostIconPlacementPass.BuildRecord(
                Pid, 4410, Mun4UT, "terminal-visible", true, true, true, samples, writerAccepted: true);
            Assert.Equal(GhostIconMode.Placed, fromSamples.Mode);
            Assert.Equal(samples.BodyRelative.x, fromSamples.BodyRelative.x);
            Assert.Equal(samples.BodyRelative.y, fromSamples.BodyRelative.y);
            Assert.Equal(samples.BodyRelative.z, fromSamples.BodyRelative.z);

            // The new rule, from the head of the line Parsek draws (while the line owns the ascent).
            var head = new Parsek.Display.PolylineHeadPoint
            {
                State = Parsek.Display.PolylineHeadState.OnLeg,
                Frame = 4410,
                HeadUT = Mun4UT,
                Body = kerbin,
                BodyName = "Kerbin",
                BodyRelative = new Vector3d(12_000.0, 21_500.0, 628_000.0),
            };
            Assert.True(resolver.TryResolvePolylineHead(flight, 0, 4410,
                Parsek.Display.PolylineHeadRead.Point, head,
                out GhostMapPlacementResolver.GhostMapPlacement fromHead));
            var headPose = new GhostIconPlacementPass.PoseResolution
            {
                Kind = GhostIconPoseKind.Recorded,
                Source = fromHead.Source,
                Body = fromHead.Body,
                BodyRelative = fromHead.BodyRelative,
            };
            GhostIconPlacement record = GhostIconPlacementPass.BuildRecord(
                Pid, 4410, Mun4UT, "terminal-visible", true, true, true, headPose, writerAccepted: true);
            Assert.Equal(GhostIconMode.Placed, record.Mode);
            Assert.True(record.HasPose);
            Assert.Same(kerbin, record.Body);
            Assert.Equal(head.BodyRelative.x, record.BodyRelative.x);
            Assert.Equal(head.BodyRelative.y, record.BodyRelative.y);
            Assert.Equal(head.BodyRelative.z, record.BodyRelative.z);
            Assert.Equal(head.BodyRelative.magnitude - 600000.0, record.Altitude, 6);

            GhostOrbitLinePatch.ResolveRendererState(true, false, record.Mode, true,
                OrbitRendererBase.DrawIcons.ALL, out bool line, out OrbitRendererBase.DrawIcons icons);
            Assert.False(line);
            Assert.Equal(OrbitRendererBase.DrawIcons.OBJ, icons);
            bool marker = GhostMapPresence.ResolveMarkerDrawDecisionWithPlacement(
                true, record.Mode, false, true, false);
            Assert.False(marker);
            Assert.Equal(1, IconsDrawn(icons, marker));

            // Past the recording (the parked terminal ellipse past its tail) it is Conic again.
            var past = new GhostIconPlacementPass.PoseResolution { Kind = GhostIconPoseKind.PastEnd };
            Assert.Equal(GhostIconMode.Conic, GhostIconPlacementPass.BuildRecord(
                Pid, 9000, 5000.0, "terminal-visible", true, true, true, past, true).Mode);
        }

        // ---- the Placed writer ----

        [Fact]
        public void SeedVelocity_SlowOrRadial_GetsTheEastwardNudge()
        {
            var r = new Vector3d(700_000.0, 0, 0);
            var axis = new Vector3d(0, 1, 0);
            Vector3d slow = GhostIconPlacedWriter.ComputeSeedVelocity(r, new Vector3d(0, 0.1, 0), axis, out bool n1);
            Assert.True(n1);
            Assert.Equal(0.5, Math.Abs(slow.z), 9);
            Vector3d radial = GhostIconPlacedWriter.ComputeSeedVelocity(r, new Vector3d(300.0, 0, 0), axis, out bool n2);
            Assert.True(n2);
            Assert.Equal(300.0, radial.x, 9);
            Assert.Equal(0.5, Math.Abs(radial.z), 9);
            Vector3d fine = GhostIconPlacedWriter.ComputeSeedVelocity(r, new Vector3d(10, 0, 2200), axis, out bool n3);
            Assert.False(n3);
            Assert.Equal(2200.0, fine.z);
            // The nudge leaves a velocity with angular momentum: the reseed cannot divide by zero.
            Assert.Null(OrbitReseed.ClassifyDegenerateStateVectorSeed(r, radial));
            Assert.Null(OrbitReseed.ClassifyDegenerateStateVectorSeed(r, slow));
        }

        [Fact]
        public void SeedVelocity_NonFinite_IsTreatedAsZero_AndNudged()
        {
            Vector3d v = GhostIconPlacedWriter.ComputeSeedVelocity(new Vector3d(0, 0, 700_000.0),
                new Vector3d(double.NaN, 0, 0), new Vector3d(0, 1, 0), out bool nudged);
            Assert.True(nudged);
            Assert.False(double.IsNaN(v.x));
            Assert.Equal(0.5, v.magnitude, 9);
        }

        [Fact]
        public void EastUnit_OnTheSpinAxis_IsStillPerpendicular()
        {
            var r = new Vector3d(0, 650_000.0, 0);
            Vector3d east = GhostIconPlacement.EastUnit(r, new Vector3d(0, 1, 0));
            Assert.Equal(1.0, east.magnitude, 9);
            Assert.Equal(0.0, Vector3d.Dot(east, r), 3);
        }

        [Fact]
        public void FiniteDifference_NeedsAnEarlierPoseOnTheSameBodyAndATick()
        {
            var a = new Vector3d(0, 0, 600_000.0);
            var b = new Vector3d(100.0, 0, 600_000.0);
            Assert.Equal(50.0, GhostIconPlacedWriter.FiniteDifferenceVelocity(true, true, a, 10.0, b, 12.0).x, 9);
            Assert.Equal(0.0, GhostIconPlacedWriter.FiniteDifferenceVelocity(false, true, a, 10.0, b, 12.0).magnitude);
            Assert.Equal(0.0, GhostIconPlacedWriter.FiniteDifferenceVelocity(true, false, a, 10.0, b, 12.0).magnitude);
            Assert.Equal(0.0, GhostIconPlacedWriter.FiniteDifferenceVelocity(true, true, a, 12.0, b, 12.0).magnitude);
        }

        // One frame of the writer's velocity decision, headless: what TryWrite does with its state.
        private sealed class WriterMotion
        {
            public bool HasPose;
            public object Body;
            public string Rec;
            public Vector3d Position;
            public Vector3d Velocity;
            public bool Measured;
            public double UT;
            public double SampleUT;

            public Vector3d Step(object body, string rec, Vector3d position, double ut, double sampleUT,
                Vector3d frameVelocity = default(Vector3d))
            {
                GhostIconPlacedWriter.VelocityStep step = GhostIconPlacedWriter.ClassifyVelocityStep(
                    HasPose, ReferenceEquals(Body, body), Rec == rec, ut - UT, sampleUT - SampleUT);
                Velocity = GhostIconPlacedWriter.NextVelocity(step, Position, UT, Velocity, Measured,
                    position, ut, frameVelocity, out bool measured);
                HasPose = true;
                Body = body;
                Rec = rec;
                Position = position;
                Measured = measured;
                UT = ut;
                SampleUT = sampleUT;
                return Velocity;
            }
        }

        /// <summary>
        /// Two drawn frames in one physics tick leave the clock where it was: the ghost keeps the
        /// velocity it had, so its carrier orbit is the same on both and is never nudged (todo
        /// GHOST-MAP-SITUATION-FLIPS-WHILE-ITS-LINE-IS-FADED: at zero velocity every such frame got a
        /// fall to the ground, and the situation went back and forth with it).
        /// </summary>
        [Fact]
        public void PlacedVelocity_KeepsTheLastOne_OnAFrameWithNoPhysicsTick()
        {
            var body = new object();
            var motion = new WriterMotion();
            var axis = new Vector3d(0, 1, 0);
            const double speed = 9500.0;
            motion.Step(body, "rec", new Vector3d(6_100_000.0, 0, 0), 1000.0, 50.0);
            for (int tick = 1; tick <= 5; tick++)
            {
                double t = tick * 0.02;
                var position = new Vector3d(6_100_000.0, 0, speed * t);
                for (int frame = 0; frame < 3; frame++)
                {
                    Vector3d v = motion.Step(body, "rec", position, 1000.0 + t, 50.0 + t);
                    Assert.Equal(speed, v.z, 3);
                    GhostIconPlacedWriter.ComputeSeedVelocity(position, v, axis, out bool nudged);
                    Assert.False(nudged);
                }
            }
        }

        [Fact]
        public void PlacedVelocity_DoesNotSurviveAJumpABodyOrARecording()
        {
            var a = new object();
            var p0 = new Vector3d(700_000.0, 0, 0);
            var p1 = new Vector3d(700_000.0, 0, 44.0);
            WriterMotion Moving()
            {
                var m = new WriterMotion();
                m.Step(a, "rec", p0, 100.0, 40.0);
                Assert.Equal(2200.0, m.Step(a, "rec", p1, 100.02, 40.02).z, 3);
                return m;
            }

            // The clock went back (a rewind), with and without the recorded clock.
            Assert.Equal(0.0, Moving().Step(a, "rec", p0, 90.0, 30.0).magnitude);
            // The loop starts again: the live clock goes on, or stands still, and the recorded one goes back.
            Assert.Equal(0.0, Moving().Step(a, "rec", p0, 100.04, 10.0).magnitude);
            Assert.Equal(0.0, Moving().Step(a, "rec", p0, 100.02, 10.0).magnitude);
            // A cut wait: the recorded clock jumps ahead of the live one.
            Assert.Equal(0.0, Moving().Step(a, "rec", p0, 100.04, 9000.0).magnitude);
            // Another body, another recording, on a frame with no tick and on one with.
            Assert.Equal(0.0, Moving().Step(new object(), "rec", p1, 100.02, 40.02).magnitude);
            Assert.Equal(0.0, Moving().Step(a, "other", p1, 100.02, 40.02).magnitude);
            Assert.Equal(0.0, Moving().Step(a, "other", p1, 100.04, 40.04).magnitude);
            // A dropped velocity is not kept by the next frame either.
            WriterMotion dropped = Moving();
            dropped.Step(a, "rec", p0, 100.04, 10.0);
            Assert.Equal(0.0, dropped.Step(a, "rec", p0, 100.04, 10.0).magnitude);
            // A jump ahead of both clocks (a warp, a time jump) measures anew: what was kept is gone.
            Assert.Equal(1.0, Moving().Step(a, "rec", p1 + new Vector3d(0, 0, 3600.0), 3700.02, 3640.02).z, 6);
        }

        [Fact]
        public void PlacedVelocity_FrameVelocityIsAddedOnce()
        {
            var a = new object();
            var frame = new Vector3d(0, 0, 175.0);
            var m = new WriterMotion();
            Assert.Equal(175.0, m.Step(a, "rec", new Vector3d(600_000.0, 0, 0), 10.0, 1.0, frame).z, 6);
            Assert.Equal(175.0, m.Step(a, "rec", new Vector3d(600_000.0, 0, 0), 10.0, 1.0, frame).z, 6);
            Assert.Equal(675.0, m.Step(a, "rec", new Vector3d(600_000.0, 0, 10.0), 10.02, 1.02, frame).z, 6);
            Assert.Equal(675.0, m.Step(a, "rec", new Vector3d(600_000.0, 0, 10.0), 10.02, 1.02, frame).z, 6);
        }

        [Fact]
        public void TheWriter_StepsItsVelocityThroughTheTwoRules_WithTheRowAndTheRecordedClock()
        {
            string writer = SourceScanText.ReadCode(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Controllers", "GhostIconPlacedWriter.cs"));
            string body = writer.Substring(writer.IndexOf("internal static bool TryWrite(", StringComparison.Ordinal));
            Assert.Contains("ut - state.UT, sampleUT - state.SampleUT", body);
            Assert.Contains("state.VelocityMeasured = measured;", body);
            Assert.Contains("NextVelocity(", body);
            string pass = SourceScanText.ReadCode(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Controllers", "GhostIconPlacementPass.cs"));
            Assert.Equal(2, Regex.Matches(pass, @"pose\.RecordingId = rec\.RecordingId;").Count);
            Assert.Contains("WithPathConic(held.Body, held.SemiMajorAxis, held.Eccentricity)", pass);
        }

        /// <summary>
        /// Held off its line, a ghost still flies the conic put aside: the record carries it, and
        /// only then (on any other Placed frame the conic is one the ghost has left).
        /// </summary>
        [Fact]
        public void HeldLine_TheGhostIsOnTheConicPutAside()
        {
            Assert.True(GhostIconPlacement.IsOnHeldConic(GhostIconMode.Placed, GhostStockLineRule.HeldFadedOut));
            Assert.True(GhostIconPlacement.IsOnHeldConic(GhostIconMode.Placed, GhostStockLineRule.HeldUnderground));
            Assert.False(GhostIconPlacement.IsOnHeldConic(GhostIconMode.Placed, GhostStockLineRule.NotAsked));
            Assert.False(GhostIconPlacement.IsOnHeldConic(GhostIconMode.Placed, GhostStockLineRule.Carrier));
            Assert.False(GhostIconPlacement.IsOnHeldConic(GhostIconMode.Conic, GhostStockLineRule.HeldShortPiece));
            Assert.False(GhostIconPlacement.IsOnHeldConic(GhostIconMode.Fallback, GhostStockLineRule.HeldFadedOut));
        }

        [Fact]
        public void Reseed_NonFiniteElements_RollBackToTheLastGoodOrbit()
        {
            var good = new GhostIconPlacedWriter.Elements
            {
                Inclination = 1, Eccentricity = 0.1, SemiMajorAxis = 700_000, Lan = 2,
                ArgumentOfPeriapsis = 3, MeanAnomalyAtEpoch = 0.4, Epoch = 100,
            };
            GhostIconPlacedWriter.Elements bad = good;
            bad.Inclination = double.NaN;
            Assert.True(GhostIconPlacedWriter.AreElementsFinite(good));
            Assert.False(GhostIconPlacedWriter.AreElementsFinite(bad));
            Assert.True(GhostIconPlacedWriter.ShouldRollBackReseed(bad, true, good));
            Assert.False(GhostIconPlacedWriter.ShouldRollBackReseed(good, true, good));
            Assert.False(GhostIconPlacedWriter.ShouldRollBackReseed(bad, false, good));
            GhostIconPlacedWriter.Elements badEpoch = good;
            badEpoch.Epoch = double.PositiveInfinity;
            Assert.True(GhostIconPlacedWriter.ShouldRollBackReseed(badEpoch, true, good));
        }

        // ---- the drive Prefix never hands a ghost to stock ----

        /// <summary>
        /// Problem 5 of the plan: stock removes the driver of a vessel whose propagation is NaN
        /// ("had a NaN Orbit"). The drive Prefix returns true (stock runs) only before it knows the
        /// vessel is a ghost (no driver / vessel, not a ghost) and for the reverse driver; every
        /// ghost path propagates itself and skips a non-finite result.
        /// </summary>
        [Fact]
        public void DrivePrefix_ReturnsTrueOnlyForNonGhostsAndTheReverseDriver()
        {
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Patches", "GhostOrbitLinePatch.cs")));
            int start = src.IndexOf("static bool Prefix(OrbitDriver __instance", StringComparison.Ordinal);
            int end = src.IndexOf("internal static bool IsFiniteVector(", StringComparison.Ordinal);
            Assert.True(start > 0 && end > start);
            string prefix = src.Substring(start, end - start);
            Assert.Equal(3, Regex.Matches(prefix, @"return\s+true\s*;").Count);
            int reverse = prefix.IndexOf("if (__instance.reverse) return true;", StringComparison.Ordinal);
            int reapply = prefix.IndexOf("GhostIconPlacedWriter.TryReapplyPlaced(", StringComparison.Ordinal);
            Assert.True(reverse > 0 && reapply > reverse);
            Assert.Contains("DriveAtLiveClock(__instance, pid, setPosition, ref ___updateUT, \"traced-suppress\")", prefix);
            Assert.Contains("DriveAtLiveClock(__instance, pid, setPosition, ref ___updateUT, \"degenerate-orbit\")", prefix);
            Assert.Contains("DriveAtLiveClock(__instance, pid, setPosition, ref ___updateUT, \"no-bounds\")", prefix);
        }

        [Fact]
        public void FiniteVector_RejectsNaNAndInfinity()
        {
            Assert.True(GhostOrbitIconDrivePatch.IsFiniteVector(new Vector3d(1, 2, 3)));
            Assert.False(GhostOrbitIconDrivePatch.IsFiniteVector(new Vector3d(double.NaN, 2, 3)));
            Assert.False(GhostOrbitIconDrivePatch.IsFiniteVector(new Vector3d(1, double.PositiveInfinity, 3)));
            Assert.False(GhostOrbitIconDrivePatch.IsFiniteVector(new Vector3d(1, 2, double.NegativeInfinity)));
        }

        // ---- the approach marks ----

        [Fact]
        public void ApproachMarks_DroppedOnlyForAGhostOffItsConic()
        {
            foreach (GhostIconMode mode in Enum.GetValues(typeof(GhostIconMode)))
            {
                Assert.Equal(mode != GhostIconMode.Conic,
                    GhostTargetApproachMarksPatch.ShouldDropApproachMarks(true, true, mode));
                // No fresh record (a stale one, or none): stock's marks stand.
                Assert.False(GhostTargetApproachMarksPatch.ShouldDropApproachMarks(true, false, mode));
                // Not a ghost: never touched.
                Assert.False(GhostTargetApproachMarksPatch.ShouldDropApproachMarks(false, true, mode));
            }
        }

        // ---- the zoom fade ----

        [Fact]
        public void PlacedOpacity_IsStocksStep()
        {
            // Inside the band and under 1: rises 0.25 per second, capped.
            Assert.Equal(0.525f, StockLineOpacity.NextStep(0.5f, 5f, 1f, 10f, 0.1f), 1e-5f);
            Assert.Equal(1f, StockLineOpacity.NextStep(0.99f, 5f, 1f, 10f, 0.1f), 1e-5f);
            // Outside the band: falls, floored.
            Assert.Equal(0.475f, StockLineOpacity.NextStep(0.5f, 20f, 1f, 10f, 0.1f), 1e-5f);
            Assert.Equal(0f, StockLineOpacity.NextStep(0.01f, 0.5f, 1f, 10f, 0.1f), 1e-5f);
            Assert.Equal(0f, StockLineOpacity.NextStep(0f, 0.5f, 1f, 10f, 0.1f), 1e-5f);
            // On the band's edge: outside (stock's strict compare).
            Assert.Equal(0.475f, StockLineOpacity.NextStep(0.5f, 1f, 1f, 10f, 0.1f), 1e-5f);
            // At 1 inside the band stock steps down, and back up the next frame.
            Assert.Equal(0.975f, StockLineOpacity.NextStep(1f, 5f, 1f, 10f, 0.1f), 1e-5f);
        }

        [Fact]
        public void PlacedFade_ReadsThePlanetRadius()
        {
            // Kerbin's radius at the stock scale (1/6000): a camera 1000 scaled units out.
            Assert.Equal(10f, StockLineOpacity.CamVsLengthRatio(1000.0, 600_000.0, 1.0 / 6000.0), 1e-4f);
            Assert.Equal(0f, StockLineOpacity.CamVsLengthRatio(double.NaN, 600_000.0, 1.0 / 6000.0));
            Assert.True(GhostIconPlacedFadePatch.ShouldRefade(true, false, 3f));
            Assert.False(GhostIconPlacedFadePatch.ShouldRefade(true, true, 3f));
            Assert.False(GhostIconPlacedFadePatch.ShouldRefade(true, false, 0f));
            Assert.False(GhostIconPlacedFadePatch.ShouldRefade(false, false, 3f));
        }

        /// <summary>
        /// A line that faded out while its ghost was elsewhere comes back once the camera is where
        /// stock shows that orbit, however many planet radii away it stands, and stays away where
        /// stock hides it. The rule and the fade feed each other (faded out holds the ghost off its
        /// conic, and the ghost's fade decides when it is faded out), so they are run together here.
        /// The first row is FFL-97 `2026-12-25_1825`: a coast past Pol whose low point is inside
        /// Jool, the map 400,000 km from Jool; by the planet's radius the ghost was off its conic
        /// for good. A line that comes back is never held for a first frame (`2026-12-25_1857`: the
        /// opacity of the orbit round Pol, 0, read on the first frame on Jool's took the line and the
        /// icon off the orbit for one frame).
        /// </summary>
        [Theory]
        [InlineData(400e6, -94_275_088.0, 6_000_000.0, true)]
        [InlineData(400e6, 94_275_088.0, 6_000_000.0, true)]
        [InlineData(100e6, -94_275_088.0, 6_000_000.0, true)]
        // Too far away for the orbit itself: it stays faded.
        [InlineData(2500e6, -94_275_088.0, 6_000_000.0, false)]
        // An orbit smaller than the planet: at 12,000 km the planet's radius says shown and the
        // orbit says hidden, so by the radius the line would blink.
        [InlineData(12e6, 400_000.0, 600_000.0, false)]
        [InlineData(8e6, 400_000.0, 600_000.0, true)]
        public void AFadedOutLine_ComesBackWhereStockShowsTheOrbit(
            double cameraMeters, double sma, double radius, bool stockShows)
        {
            const float lower = 0.03f, upper = 25f, frame = 0.02f;
            const double scale = 1.0 / 6000.0;
            float opacity = 0f;
            int changes = 0;
            GhostStockLineRule last = stockShows
                ? GhostStockLineRule.Clipped : GhostStockLineRule.HeldFadedOut;
            for (int i = 0; i < 300; i++)
            {
                float atDraw = StockLineOpacity.PredictOpacityAtDraw(opacity, isFocused: false,
                    renderable: true, cameraMeters * scale, sma, scale, lower, upper, frame);
                GhostStockLineRule rule = GhostIconPlacement.ResolveLineRule(
                    true, lowPointAboveSurface: false, clipThisFrame: true, lineFadedOut: atDraw <= 0f);
                if (rule != last)
                    changes++;
                last = rule;
                double length = rule == GhostStockLineRule.HeldFadedOut
                    ? GhostIconPlacedFadePatch.ResolveFadeLength(rule, true, sma, radius)
                    : sma;
                opacity = StockLineOpacity.NextStep(opacity,
                    StockLineOpacity.CamVsLengthRatio(cameraMeters * scale, length, scale),
                    lower, upper, frame);
            }

            Assert.Equal(stockShows ? GhostStockLineRule.Clipped : GhostStockLineRule.HeldFadedOut, last);
            Assert.Equal(0, changes);
            Assert.True(stockShows ? opacity > 0.9f : opacity == 0f);
        }

        [Fact]
        public void TheOpacityAtTheDraw_IsStocksNextStep()
        {
            const double scale = 1.0 / 6000.0;
            float At(float opacity, bool focused, bool renderable, double cameraMeters, float dt) =>
                StockLineOpacity.PredictOpacityAtDraw(opacity, focused, renderable,
                    cameraMeters * scale, -94_275_088.0, scale, 0.03f, 25f, dt);

            Assert.Equal(0.005f, At(0f, false, true, 400e6, 0.02f), 1e-6f);
            // The last step of a line going out: stock draws nothing on that frame.
            Assert.Equal(0f, At(0.004f, false, true, 2500e6, 0.02f));
            // A map looking at another planet, and a paused game: it stays out.
            Assert.Equal(0f, At(0f, false, false, 400e6, 0.02f));
            Assert.Equal(0f, At(0f, false, true, 400e6, 0f));
            Assert.Equal(1f, At(0f, true, false, 2500e6, 0.02f));
        }

        [Fact]
        public void PlacedFade_KeepsThePlanetRadius_WhenTheLineIsNotWhatHoldsTheGhost()
        {
            foreach (GhostStockLineRule rule in Enum.GetValues(typeof(GhostStockLineRule)))
            {
                double expected = rule == GhostStockLineRule.HeldFadedOut ? -9e7 : 6e6;
                Assert.Equal(expected, GhostIconPlacedFadePatch.ResolveFadeLength(rule, true, -9e7, 6e6));
                Assert.Equal(6e6, GhostIconPlacedFadePatch.ResolveFadeLength(rule, false, -9e7, 6e6));
                Assert.Equal(6e6, GhostIconPlacedFadePatch.ResolveFadeLength(rule, true, double.NaN, 6e6));
                Assert.Equal(6e6, GhostIconPlacedFadePatch.ResolveFadeLength(rule, true, 0.0, 6e6));
            }
        }

        // ---- the situation input ----

        [Theory]
        // A placement answers by its own body and altitude.
        [InlineData(true, true, 30_000.0, 70_000.0, false, true)]
        [InlineData(true, true, 80_000.0, 70_000.0, true, false)]
        [InlineData(true, false, 1_000.0, 0.0, true, false)]
        // No placement, or a non-finite altitude: the orbit's own altitude answers.
        [InlineData(false, true, 30_000.0, 70_000.0, false, false)]
        [InlineData(false, true, 30_000.0, 70_000.0, true, true)]
        [InlineData(true, true, double.NaN, 70_000.0, true, true)]
        [InlineData(true, true, double.PositiveInfinity, 70_000.0, false, false)]
        public void InsideAtmosphere_ReadsThePlacementFirst(
            bool havePose, bool bodyHasAtmosphere, double altitude, double depth, bool orbitInside, bool expected)
        {
            Assert.Equal(expected, GhostIconPlacement.ResolveInsideAtmosphere(
                havePose, bodyHasAtmosphere, altitude, depth, orbitInside));
        }

        [Fact]
        public void SituationPolicy_NoLongerReadsStaticPressure()
        {
            string src = StripComments(File.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Ghost", "GhostMapSituationPolicy.cs")));
            Assert.DoesNotContain("staticPressurekPa", src);
            Assert.Contains("GhostIconPlacement.ResolveInsideAtmosphere(", src);
        }

        // ---- step 7: the stock line rule ----

        [Theory]
        // An ellipse whose low point clears the ground, and one that dips under it (a suborbital
        // coast: periapsis 300 km from Kerbin's centre).
        [InlineData(700000.0, 0.1, 600000.0, true)]
        [InlineData(575000.0, 0.478, 600000.0, false)]
        // Exactly at the surface is not above it.
        [InlineData(600000.0, 0.0, 600000.0, false)]
        // A hyperbola: sma < 0, so sma * (1 - ecc) is the (positive) periapsis radius.
        [InlineData(-1000000.0, 1.7, 600000.0, true)]
        [InlineData(-200000.0, 2.5, 600000.0, false)]
        // Nothing non-finite proves a low point above the ground.
        [InlineData(double.NaN, 0.1, 600000.0, false)]
        [InlineData(700000.0, double.NaN, 600000.0, false)]
        [InlineData(double.PositiveInfinity, 0.1, 600000.0, false)]
        [InlineData(700000.0, 0.1, double.NaN, false)]
        public void IsLowPointAboveSurface_ReadsThePeriapsisRadius(
            double sma, double ecc, double radius, bool expected)
        {
            Assert.Equal(expected, GhostIconPlacement.IsLowPointAboveSurface(sma, ecc, radius));
        }

        [Theory]
        [InlineData(false, true, true, (int)GhostStockLineRule.NotAsked)]
        [InlineData(false, false, false, (int)GhostStockLineRule.NotAsked)]
        [InlineData(true, true, false, (int)GhostStockLineRule.AboveSurface)]
        [InlineData(true, true, true, (int)GhostStockLineRule.AboveSurface)]
        [InlineData(true, false, true, (int)GhostStockLineRule.Clipped)]
        [InlineData(true, false, false, (int)GhostStockLineRule.HeldUnderground)]
        public void ResolveLineRule_ShowsTheLineOnlyAboveTheGroundOrClipped(
            bool conicBranch, bool above, bool clip, int expected)
        {
            Assert.Equal((GhostStockLineRule)expected, GhostIconPlacement.ResolveLineRule(conicBranch, above, clip));
        }

        [Theory]
        [InlineData(true, (int)GhostStockLineRule.AboveSurface, true)]
        [InlineData(true, (int)GhostStockLineRule.Clipped, true)]
        [InlineData(true, (int)GhostStockLineRule.HeldUnderground, false)]
        [InlineData(false, (int)GhostStockLineRule.NotAsked, false)]
        public void IsConicAfterLineRule_HeldLineLeavesTheConic(
            bool conicBranch, int rule, bool expected)
        {
            Assert.Equal(expected, GhostIconPlacement.IsConicAfterLineRule(conicBranch, (GhostStockLineRule)rule));
        }

        [Theory]
        // No record this frame: the Postfix decides from the branch, read as shown (today's).
        [InlineData(false, (int)GhostIconMode.Placed, true)]
        [InlineData(true, (int)GhostIconMode.Conic, true)]
        [InlineData(true, (int)GhostIconMode.Placed, false)]
        [InlineData(true, (int)GhostIconMode.Fallback, false)]
        [InlineData(true, (int)GhostIconMode.Hidden, false)]
        public void IsStockLineShownByPlacement_OnlyOnAConicFrame(bool hasRecord, int mode, bool expected)
        {
            Assert.Equal(expected, GhostIconPlacement.IsStockLineShownByPlacement(hasRecord, (GhostIconMode)mode));
        }

        [Theory]
        [InlineData(true, false, false, true)]
        [InlineData(true, false, true, false)]
        [InlineData(true, true, false, false)]
        [InlineData(false, false, false, false)]
        public void ShouldHoldLineAtDraw_HoldsAnUnclippedUndergroundLine(
            bool lineActive, bool above, bool clipped, bool expected)
        {
            Assert.Equal(expected, GhostIconPlacement.ShouldHoldLineAtDraw(lineActive, above, clipped));
        }

        [Fact]
        public void LineRuleToken_IsTheLoggedSpelling()
        {
            Assert.Equal("-", GhostIconPlacement.LineRuleToken(GhostStockLineRule.NotAsked));
            Assert.Equal("above", GhostIconPlacement.LineRuleToken(GhostStockLineRule.AboveSurface));
            Assert.Equal("clipped", GhostIconPlacement.LineRuleToken(GhostStockLineRule.Clipped));
            Assert.Equal("held-underground", GhostIconPlacement.LineRuleToken(GhostStockLineRule.HeldUnderground));
        }

        /// <summary>
        /// A conic branch held by the rule takes a pose like any frame off the conic: the terminal
        /// branch on its orbit tail (step 6 kept it Conic, the stock line through the planet) is
        /// Placed at the tail pose; a Director conic with no pose is Fallback; a clipped or
        /// above-ground conic stays Conic.
        /// </summary>
        [Fact]
        public void BuildRecord_HeldLineTakesAPose()
        {
            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12);
            var tail = new GhostIconPlacementPass.PoseResolution
            {
                Kind = GhostIconPoseKind.Tail,
                Body = kerbin,
                BodyRelative = new Vector3d(0, 0, 850000.0),
                SampleUT = 1200.0,
            };
            GhostIconPlacement stepSix = GhostIconPlacementPass.BuildRecord(
                Pid, 9, 1200.0, "terminal-visible", true, true, true, tail, writerAccepted: true,
                lineRule: GhostStockLineRule.AboveSurface);
            Assert.Equal(GhostIconMode.Conic, stepSix.Mode);

            GhostIconPlacement held = GhostIconPlacementPass.BuildRecord(
                Pid, 9, 1200.0, "terminal-visible", true, true, true, tail, writerAccepted: true,
                lineRule: GhostStockLineRule.HeldUnderground);
            Assert.Equal(GhostIconMode.Placed, held.Mode);
            Assert.Equal(GhostStockLineRule.HeldUnderground, held.LineRule);
            Assert.True(held.Shown);
            Assert.True(held.HasPose);
            Assert.Equal(250000.0, held.Altitude, 6);

            GhostIconPlacement heldNoPose = GhostIconPlacementPass.BuildRecord(
                Pid, 9, 1200.0, "director-stockconic-visible", true, true, false,
                new GhostIconPlacementPass.PoseResolution { Kind = GhostIconPoseKind.Refused },
                writerAccepted: false, lineRule: GhostStockLineRule.HeldUnderground);
            Assert.Equal(GhostIconMode.Fallback, heldNoPose.Mode);
            Assert.False(heldNoPose.Shown);

            GhostIconPlacement clipped = GhostIconPlacementPass.BuildRecord(
                Pid, 9, 1200.0, "director-stockconic-visible", true, true, false,
                default(GhostIconPlacementPass.PoseResolution), writerAccepted: false,
                lineRule: GhostStockLineRule.Clipped);
            Assert.Equal(GhostIconMode.Conic, clipped.Mode);
            Assert.Equal(GhostStockLineRule.Clipped, clipped.LineRule);

            // The old overload reads a conic branch as above the ground (step 6's answer).
            GhostIconPlacement legacy = GhostIconPlacementPass.BuildRecord(
                Pid, 9, 1200.0, "visible-body-frame", true, true, false, tail, writerAccepted: true);
            Assert.Equal(GhostStockLineRule.AboveSurface, legacy.LineRule);
            GhostIconPlacement offConic = GhostIconPlacementPass.BuildRecord(
                Pid, 9, 1200.0, "polyline-owns-phase", false, false, false, tail, writerAccepted: true);
            Assert.Equal(GhostStockLineRule.NotAsked, offConic.LineRule);
        }

        /// <summary>
        /// GS-13 (`2026-12-25_1911`): the orbit piece [27401.5, 27407.5] between two flown legs at
        /// 180x lasted three frames, and the stock line went on and off with it. A line that was off
        /// is lit only when the conic lasts more than eight frames at the clock's step.
        /// </summary>
        [Theory]
        // previous line shown, previous held, previous frame / UT, frame / UT, end, held
        [InlineData(false, false, 16305, 27397.8, 16306, 27401.6, 27407.5, true)]
        // The next frames of the same piece stay held.
        [InlineData(false, true, 16306, 27401.6, 16307, 27404.0, 27407.5, true)]
        // The long orbit after the next leg lights on its first frame.
        [InlineData(false, false, 16319, 27466.2, 16320, 27471.0, 30395.5, false)]
        // At 1x the same six seconds light at once.
        [InlineData(false, false, 100, 27401.48, 101, 27401.5, 27407.5, false)]
        // A line already lit is never taken off before its end.
        [InlineData(true, false, 100, 27400.0, 101, 27405.0, 27407.5, false)]
        // Held, then the warp drops: twice the frames left lets it on.
        [InlineData(false, true, 100, 27402.0, 101, 27402.2, 27407.5, false)]
        // Held, and a step half the last one: 12 frames left, still held.
        [InlineData(false, true, 100, 27402.0, 101, 27402.4, 27407.2, true)]
        // Not held yet with 12 frames left: lit.
        [InlineData(false, false, 100, 27402.0, 101, 27402.4, 27407.2, false)]
        // A frame the clock stood still keeps the last answer.
        [InlineData(false, true, 100, 27402.0, 101, 27402.0, 27407.5, true)]
        [InlineData(false, false, 100, 27402.0, 101, 27402.0, 27407.5, false)]
        // The step is per frame: ten frames of 4 s each with 60 s left light it.
        [InlineData(false, false, 100, 1000.0, 110, 1040.0, 1100.0, false)]
        // The conic's end is already past.
        [InlineData(false, false, 100, 1000.0, 101, 1001.0, 1000.5, false)]
        // No usable step or bound.
        [InlineData(false, false, 100, 1000.0, 101, 900.0, 901.0, false)]
        [InlineData(false, false, 101, 1000.0, 101, 1001.0, 1002.0, false)]
        [InlineData(false, false, 100, 1000.0, 101, 1001.0, double.PositiveInfinity, false)]
        [InlineData(false, false, 100, double.NaN, 101, 1001.0, 1002.0, false)]
        public void IsConicTooShortToLight_HoldsALineThatWouldOnlyFlash(
            bool shown, bool held, int previousFrame, double previousUT, int frame, double ut, double endUT,
            bool expected)
        {
            Assert.Equal(expected, GhostIconPlacement.IsConicTooShortToLight(
                shown, held, previousFrame, previousUT, frame, ut, endUT));
        }

        /// <summary>
        /// A held short piece stays on its conic: the icon is on the orbit from its first frame
        /// (todo GHOST-ICON-OUT-ONE-FRAME-AT-BURN-END), only the stock line is off.
        /// </summary>
        [Fact]
        public void HoldShortPiece_KeepsTheIconOnTheConicAndTheLineOff()
        {
            var burn = new GhostIconPlacement
            {
                Pid = Pid, Frame = 16305, UT = 27397.8, Mode = GhostIconMode.Placed,
            };
            GhostStockLineRule Hold(GhostStockLineRule rule, bool bounded, bool had, double end)
                => GhostIconPlacementPass.HoldShortPiece(rule, bounded, end, had, burn, 16306, 27401.6);

            Assert.Equal(GhostStockLineRule.HeldShortPiece, Hold(GhostStockLineRule.AboveSurface, true, true, 27407.5));
            Assert.Equal(GhostStockLineRule.HeldShortPiece, Hold(GhostStockLineRule.Clipped, true, true, 27407.5));
            Assert.Equal(GhostStockLineRule.AboveSurface, Hold(GhostStockLineRule.AboveSurface, true, true, 30395.5));
            Assert.Equal(GhostStockLineRule.AboveSurface, Hold(GhostStockLineRule.AboveSurface, false, true, 27407.5));
            Assert.Equal(GhostStockLineRule.AboveSurface, Hold(GhostStockLineRule.AboveSurface, true, false, 27407.5));
            foreach (GhostStockLineRule off in new[]
            {
                GhostStockLineRule.NotAsked, GhostStockLineRule.HeldUnderground,
                GhostStockLineRule.HeldFadedOut, GhostStockLineRule.Carrier,
            })
                Assert.Equal(off, Hold(off, true, true, 27407.5));

            Assert.True(GhostIconPlacement.IsConicAfterLineRule(true, GhostStockLineRule.HeldShortPiece));
            GhostIconPlacement record = GhostIconPlacementPass.BuildRecord(
                Pid, 16306, 27401.6, "director-stockconic-visible", true, true, false,
                default(GhostIconPlacementPass.PoseResolution), writerAccepted: false,
                lineRule: GhostStockLineRule.HeldShortPiece);
            Assert.Equal(GhostIconMode.Conic, record.Mode);
            Assert.True(record.Shown);
            GhostOrbitLinePatch.ResolveRendererState(true, false, record.Mode, true,
                OrbitRendererBase.DrawIcons.OBJ, out bool line, out OrbitRendererBase.DrawIcons icons, record.LineRule);
            Assert.False(line);
            Assert.Equal(OrbitRendererBase.DrawIcons.OBJ, icons);
            Assert.False(GhostIconPlacement.IsStockLineShownByPlacement(true, record.Mode, record.LineRule));
            Assert.Equal("held-short-piece", GhostIconPlacement.LineRuleToken(record.LineRule));

            // The orbit after the held piece lights when it lasts, since the line was off till then.
            Assert.Equal(GhostStockLineRule.AboveSurface, GhostIconPlacementPass.HoldShortPiece(
                GhostStockLineRule.AboveSurface, true, 30395.5, true, record, 16307, 27405.4));
        }

        /// <summary>
        /// catches: a held line drawn by nobody. Inside a stay orbit the forward pass counts the
        /// stock line as drawn and queues neither the ellipse nor the head's arc, so the pass holds
        /// a line only when the arc is queued this frame.
        /// </summary>
        [Fact]
        public void HeldShortPiece_OnlyWhereParsekQueuedTheArc()
        {
            string pass = StripComments(File.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Controllers", "GhostIconPlacementPass.cs")));
            Assert.Matches(@"if \(lineRule == GhostStockLineRule\.HeldShortPiece\s*"
                + @"&& !Parsek\.Display\.GhostTrajectoryPolylineRenderer\.IsCurrentArcQueuedOnFrame\(pid, frame\)\)\s*"
                + @"lineRule = stockRule;", pass);
            Assert.Equal(-50, OrderOf(typeof(Parsek.Display.GhostTrajectoryPolylineRenderer.Driver)));
            Assert.Equal(-45, OrderOf(typeof(GhostIconPlacementPass)));
        }

        private static int OrderOf(System.Type type)
        {
            return ((UnityEngine.DefaultExecutionOrder)System.Attribute.GetCustomAttribute(
                type, typeof(UnityEngine.DefaultExecutionOrder))).order;
        }

        /// <summary>The held window is the one the render trace calls a blink.</summary>
        [Fact]
        public void MinLitLineFrames_IsTheBlinkWindow()
        {
            Assert.Equal(MapRenderTrace.LineBlinkFrameWindow, GhostIconPlacement.MinLitLineFrames);
        }

        [Fact]
        public void IsLoggedChange_SeesALineRuleChange()
        {
            var a = new GhostIconPlacement
            {
                Mode = GhostIconMode.Conic, PoseKind = GhostIconPoseKind.None, Branch = "terminal-visible",
                LineRule = GhostStockLineRule.AboveSurface,
            };
            GhostIconPlacement b = a;
            Assert.False(GhostIconPlacement.IsLoggedChange(a, b));
            b.LineRule = GhostStockLineRule.Clipped;
            Assert.True(GhostIconPlacement.IsLoggedChange(a, b));
        }

        [Fact]
        public void ArcAnomalies_RefuseANullOrParabolicOrbit()
        {
            Assert.False(OrbitArcSampler.TryResolveArcAnomalies(null, 0.0, 10.0, out _, out _, out _));
            Assert.False(OrbitArcSampler.TryResolveArcAnomalies(
                new Orbit { eccentricity = 1.0 }, 0.0, 10.0, out _, out _, out bool hyperbolic));
            Assert.False(hyperbolic);
        }

        /// <summary>
        /// The pass and the Postfix read the rule through the same pure members, and the pass asks
        /// the arc clip's own plan (not a copy of its conditions) for "the clip runs this frame".
        /// </summary>
        [Fact]
        public void LineRule_IsReadFromTheArcClipsOwnPlan()
        {
            string pass = StripComments(File.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Controllers", "GhostIconPlacementPass.cs")));
            Assert.Contains("GhostOrbitArcPatch.PredictClipThisFrame(", pass);
            Assert.Contains("GhostIconPlacement.ResolveLineRule(", pass);
            Assert.Contains("GhostIconPlacement.IsConicAfterLineRule(d.LineActive, lineRule)", pass);
            string patch = StripComments(File.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Patches", "GhostOrbitLinePatch.cs")));
            // The Prefix and the prediction share PlanArcClip; the prediction adds only the
            // sampler's own anomaly test.
            Assert.Equal(2, Regex.Matches(patch, @"PlanArcClip\(pid, orbit, currentUT, frame\)").Count);
            Assert.Contains("OrbitArcSampler.TryResolveArcAnomalies(orbit, p.FromRaw, p.ToRaw,", patch);
            Assert.Contains("lastClipFrames[pid] = frame;", patch);
            Assert.Contains("GhostIconPlacement.ShouldHoldLineAtDraw(", patch);
            string sampler = StripComments(File.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Trajectory", "OrbitArcSampler.cs")));
            Assert.Contains("if (!TryResolveArcAnomalies(orbit, startUTRaw, endUTRaw,", sampler);
            // The sampler refuses a buffer under two points before the anomaly test; the pass hands
            // the prediction the renderer's buffer length, so a renderer stock has not started yet
            // (no OrbitPoints) is predicted unclipped, as the Prefix then leaves it.
            Assert.Contains("if (outPoints == null || outPoints.Length < 2)", sampler);
            Assert.Contains("sampleBufferLength: renderer.OrbitPoints?.Length ?? 0", pass);
            Assert.Contains("|| sampleBufferLength < 2)", patch);
            Assert.Contains("lineFadedOut: clip && StockLineOpacity.TryPredictAtDraw(renderer, orbit, out float opacity) && opacity <= 0f", pass);
        }

        /// <summary>
        /// A map looking at another planet fades every orbit there to opacity 0. A conic that dips
        /// under the ground is then held (no line to clip) but named apart from one no clip can
        /// draw, and the seam measure still reads the ghost on it, as it does for an orbit above the
        /// ground (V3S `2026-12-23_1641`: the wait beside Duna was held for its whole length and the
        /// crossing into Duna's sphere went unmeasured).
        /// </summary>
        [Fact]
        public void FadedOutLine_IsHeldButStillOnItsConic()
        {
            GhostStockLineRule Rule(bool above, bool clip, bool carrier, bool faded)
                => GhostIconPlacement.ResolveLineRule(true, above, clip, carrier, faded);

            Assert.Equal(GhostStockLineRule.HeldFadedOut, Rule(false, true, false, true));
            Assert.Equal(GhostStockLineRule.Clipped, Rule(false, true, false, false));
            Assert.Equal(GhostStockLineRule.HeldUnderground, Rule(false, false, false, true));
            Assert.Equal(GhostStockLineRule.AboveSurface, Rule(true, true, false, true));
            Assert.Equal(GhostStockLineRule.Carrier, Rule(false, true, true, true));
            Assert.False(GhostIconPlacement.IsConicAfterLineRule(true, GhostStockLineRule.HeldFadedOut));
            Assert.Equal("held-faded-out", GhostIconPlacement.LineRuleToken(GhostStockLineRule.HeldFadedOut));

            // placed, standIn, iconSuppressed, lineActive, heldFadedOut
            Assert.True(MapRenderProbe.IsOnConic(false, false, true, false, true));
            Assert.False(MapRenderProbe.IsOnConic(false, false, true, false, false));
            Assert.True(MapRenderProbe.IsOnConic(false, false, true, true, false));
            Assert.True(MapRenderProbe.IsOnConic(false, false, false, false, false));
            Assert.False(MapRenderProbe.IsOnConic(true, false, true, false, true));
            Assert.False(MapRenderProbe.IsOnConic(false, true, true, false, true));
        }

        /// <summary>
        /// The prediction answers "no clip" for a renderer with no sample buffer before it reads
        /// any plan (S1.7 `2026-12-08_0320`: a ghost built inside the frame had no OrbitPoints, the
        /// Prefix handed the line to stock unclipped while the pass had predicted a clip).
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void PredictClip_RefusesAMissingSampleBuffer(int bufferLength)
        {
            Assert.False(GhostOrbitArcPatch.PredictClipThisFrame(42u, null, 100.0, 7,
                OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE, bufferLength));
        }

        /// <summary>
        /// A Placed ghost's conic, put back (or adopted when a mode switch wrote a new one while the
        /// ghost was Placed) before the classifier runs, has its cached state re-evaluated, so the
        /// atmosphere floor reads the conic, never the carrier (S1.7 `2026-12-08_0738`: a pad ghost
        /// switched to its 100 km orbit classified below-atmosphere on the carrier's 70 m).
        /// </summary>
        [Fact]
        public void RestoredOrAdoptedConic_RefreshesItsCachedState()
        {
            string writer = StripComments(File.ReadAllText(Path.Combine(
                RepoRoot(), "Source", "Parsek", "Controllers", "GhostIconPlacedWriter.cs")));
            int start = writer.IndexOf("internal static void RestoreHeldConic(", StringComparison.Ordinal);
            int end = writer.IndexOf("internal static void ReleaseIfHeld(", StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start);
            string body = writer.Substring(start, end - start);
            Assert.Equal(2, Regex.Matches(body, @"RefreshCachedState\(orbit, state\);").Count);
            Assert.Contains("orbit.UpdateFromUT(state.UT);", writer);
        }

        // ---- helpers ----

        private static string StripComments(string s)
        {
            s = Regex.Replace(s, @"/\*.*?\*/", "", RegexOptions.Singleline);
            return Regex.Replace(s, @"//[^\n]*", "");
        }

        private static string RepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (Directory.Exists(Path.Combine(dir, "scripts")) && Directory.Exists(Path.Combine(dir, "Source")))
                    return dir;
                dir = Path.GetDirectoryName(dir);
            }
            throw new InvalidOperationException("repo root not found from " + AppContext.BaseDirectory);
        }
    }
}
