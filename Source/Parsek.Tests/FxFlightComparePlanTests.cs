using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.InGameTests;
using UnityEngine;
using Xunit;
using Plan = Parsek.InGameTests.FxFlightComparePlan;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half of the FXC flight rig (part parity P9 X8, lane FXC-1): mark selection,
    /// the shot lists and their poses, the camera placement math, the screen rects and masks,
    /// the frame differences, the aero controls and the index.
    /// </summary>
    public class FxFlightComparePlanTests
    {
        private static Plan.FlightSample S(double alt, double mach, double maxMach, bool splashed = false)
            => new Plan.FlightSample { AltitudeM = alt, Mach = mach, MaxMach = maxMach, Splashed = splashed };

        private static void Near(double expected, double actual, double tol = 1e-9)
            => Assert.True(Math.Abs(expected - actual) <= tol, $"expected {expected} got {actual}");

        private static void Near(Vector3d expected, Vector3d actual, double tol = 1e-9)
        {
            Near(expected.x, actual.x, tol); Near(expected.y, actual.y, tol); Near(expected.z, actual.z, tol);
        }

        // ---- marks --------------------------------------------------------------------------

        [Fact]
        public void MarkOrder_IsTheFlightOrder_EndingWithTheSplash()
        {
            Assert.Equal(new[] { "above", "m6", "m375", "m3", "m25", "m2", "m15", "splash" }, Plan.MarkOrder);
            Assert.True(Plan.IsAeroMark("m375"));
            Assert.False(Plan.IsAeroMark("splash"));
            Assert.False(Plan.IsAeroMark("m7"));
        }

        [Theory]
        [InlineData(75000.0, true)]
        [InlineData(75000.5, false)]
        [InlineData(40000.0, true)]
        public void Above_HitsAtOrBelow75Km(double alt, bool hit)
            => Assert.Equal(hit, Plan.MarkHit("above", S(alt, 0, 0)));

        [Theory]
        [InlineData("m6", 6.0, 7.8, true)]
        [InlineData("m6", 6.01, 7.8, false)]
        [InlineData("m6", 5.0, 6.4, false)]   // never fast enough first
        [InlineData("m375", 3.75, 7.8, true)]
        [InlineData("m3", 3.0, 7.8, true)]
        [InlineData("m25", 2.5, 7.8, true)]
        [InlineData("m2", 2.0, 7.8, true)]
        [InlineData("m15", 1.5, 7.8, true)]
        [InlineData("m15", 1.5, 1.6, false)]  // a spawn's climb-out never fires a Mach mark
        public void MachMarks_NeedAFasterPastAndTheMachAtOrBelow(string mark, double mach, double maxMach, bool hit)
            => Assert.Equal(hit, Plan.MarkHit(mark, S(30000, mach, maxMach)));

        [Fact]
        public void Splash_HitsOnlyWhenSplashed()
        {
            Assert.False(Plan.MarkHit("splash", S(0.5, 0.01, 7.8, false)));
            Assert.True(Plan.MarkHit("splash", S(0.5, 0.01, 7.8, true)));
            Assert.False(Plan.MarkHit("nope", S(0, 0, 0, true)));
        }

        [Fact]
        public void SelectMark_ReturnsTheFirstOpenMarkReached()
        {
            var done = new HashSet<string> { "above" };
            var missed = new List<string>();
            Assert.Equal("m6", Plan.SelectMark(done, S(30000, 3.7, 7.8), missed));
            Assert.Empty(missed);
            done.Add("m6");
            Assert.Equal("m375", Plan.SelectMark(done, S(21000, 3.7, 7.8), missed));
            Assert.Empty(missed);
        }

        [Fact]
        public void SelectMark_ListsEveryEarlierOpenMarkAsMissed()
        {
            var done = new HashSet<string> { "above" };
            var missed = new List<string>();
            // Peak Mach 5: the Mach 6 mark never fires, the 3.75 mark does.
            Assert.Equal("m375", Plan.SelectMark(done, S(21000, 3.7, 5.0), missed));
            Assert.Equal(new[] { "m6" }, missed);
        }

        [Fact]
        public void SelectMark_NullWhenNothingIsReached()
        {
            var missed = new List<string>();
            Assert.Null(Plan.SelectMark(new HashSet<string>(), S(90000, 7.5, 0), missed));
            Assert.Empty(missed);
        }

        [Fact]
        public void SelectMark_WalksTheX0DescentInOrder()
        {
            // The X0 re-flight's trace, coarsened: 95 km entry, peak Mach 7.84, the chute, the sea.
            var trace = new[]
            {
                S(90000, 6.8, 0), S(74000, 7.6, 0), S(53000, 7.6, 7.6), S(40000, 7.84, 7.84), S(30000, 5.9, 7.84),
                S(21000, 3.7, 7.84), S(18000, 2.95, 7.84), S(15000, 2.45, 7.84), S(12000, 1.95, 7.84),
                S(8000, 1.45, 7.84), S(1000, 0.05, 7.84), S(0.2, 0.01, 7.84, true),
            };
            var done = new HashSet<string>();
            var order = new List<string>();
            var missed = new List<string>();
            foreach (var s in trace)
            {
                missed.Clear();
                string m = Plan.SelectMark(done, s, missed);
                Assert.Empty(missed);
                if (m == null) continue;
                done.Add(m);
                order.Add(m);
            }
            Assert.Equal(Plan.MarkOrder, order);
        }

        [Fact]
        public void Stage_FiresOnceAt45Km()
        {
            Assert.False(Plan.ShouldStage(false, 45001));
            Assert.True(Plan.ShouldStage(false, 45000));
            Assert.False(Plan.ShouldStage(true, 30000));
        }

        [Fact]
        public void Chute_ArmsAfterMach15OrLow_Once()
        {
            Assert.False(Plan.ShouldArmChute(false, new HashSet<string> { "m2" }, 8000));
            Assert.True(Plan.ShouldArmChute(false, new HashSet<string> { "m15" }, 8000));
            Assert.True(Plan.ShouldArmChute(false, new HashSet<string>(), 5000));
            Assert.False(Plan.ShouldArmChute(true, new HashSet<string> { "m15" }, 100));
        }

        [Fact]
        public void SplashPrepose_LowAndBeforeTheSplash()
        {
            Assert.False(Plan.ShouldPreposeSplash(new HashSet<string>(), 61));
            Assert.True(Plan.ShouldPreposeSplash(new HashSet<string>(), 60));
            Assert.False(Plan.ShouldPreposeSplash(new HashSet<string> { "splash" }, 1));
        }

        [Fact]
        public void RealLegEnd_LostFirst_ThenTheSplashDwell_ThenTheTimeout()
        {
            Assert.Equal(Plan.RealLegEnd.ProbeLost, Plan.DecideRealLegEnd(true, 100, double.NaN, 415));
            Assert.Equal(Plan.RealLegEnd.Continue, Plan.DecideRealLegEnd(false, 100, double.NaN, 415));
            Assert.Equal(Plan.RealLegEnd.Continue, Plan.DecideRealLegEnd(false, 388.9, 385.0, 415));
            Assert.Equal(Plan.RealLegEnd.SplashDwellDone, Plan.DecideRealLegEnd(false, 389.0, 385.0, 415));
            Assert.Equal(Plan.RealLegEnd.Timeout, Plan.DecideRealLegEnd(false, 415.1, double.NaN, 415));
            Assert.Equal(Plan.RealLegEnd.SplashDwellDone, Plan.DecideRealLegEnd(false, 420, 412, 415));
        }

        // ---- shots and poses ----------------------------------------------------------------

        [Fact]
        public void AeroMarkShots_EightPlainFramesTwoIsolationsARestoreAndTheRear()
        {
            List<Plan.ShotPlan> shots = Plan.AeroMarkShots(false);
            Assert.Equal(new[] { "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "B", "C", "D", "rA" }, shots.Select(s => s.Kind));
            Plan.ShotPlan b = shots.Single(s => s.Kind == "B"), c = shots.Single(s => s.Kind == "C"), d = shots.Single(s => s.Kind == "D");
            Assert.Equal(Plan.RealIsolation.AeroOff, b.Real);
            Assert.Equal(Plan.GhostIsolation.FireAndShell, b.Ghost);
            Assert.Equal(Plan.RealIsolation.AeroAndBlackbodyOff, c.Real);
            Assert.Equal(Plan.GhostIsolation.FireShellAndGlow, c.Ghost);
            Assert.False(d.OnGhost);
            Assert.Equal(Plan.RealIsolation.None, d.Real);
            Assert.All(shots.Where(s => s.Kind.StartsWith("A")), s => Assert.Same(Plan.MainPose, s.Pose));
            Assert.Same(Plan.RearPose, shots.Single(s => s.Kind == "rA").Pose);
            Assert.Equal(new[] { "A1", "rA" }, shots.Where(s => s.KeepForDiff).Select(s => s.Kind));
        }

        [Fact]
        public void AeroMarkShots_TheTrailFromAfarOnlyWithFirefly()
        {
            Assert.DoesNotContain(Plan.AeroMarkShots(true), s => s.Pose == Plan.TrailPose);
            Plan.ShotPlan trail = Assert.Single(Plan.AeroMarkShots(true, true), s => s.Pose == Plan.TrailPose);
            Assert.True(trail.OnGhost && trail.KeepForDiff);
            Assert.Equal(Plan.AeroMarkShots(true).Count + 1, Plan.AeroMarkShots(true, true).Count);
        }

        [Fact]
        public void AeroMarkShots_TheBoosterPoseOnlyWithALoadedBooster()
        {
            List<Plan.ShotPlan> shots = Plan.AeroMarkShots(true);
            Plan.ShotPlan ba = shots.Single(s => s.Kind == "bA"), bb = shots.Single(s => s.Kind == "bB");
            Assert.True(ba.OnGhost && ba.KeepForDiff && ba.Pose.OnBooster);
            Assert.False(bb.OnGhost);
            Assert.Equal(Plan.RealIsolation.AeroOff, bb.Real);
            Assert.DoesNotContain(Plan.AeroMarkShots(false), s => s.Pose.OnBooster);
        }

        [Fact]
        public void SplashShots_ABurstThenTimedFrames_AllOnTheGhost()
        {
            List<Plan.ShotPlan> shots = Plan.SplashShots();
            Assert.Equal(new[] { "S1", "S2", "S3", "S4", "S5", "S6", "S7", "S8", "t05", "t10", "t20", "h30" }, shots.Select(s => s.Kind));
            Assert.All(shots, s => Assert.True(s.OnGhost));
            Assert.All(shots, s => Assert.Equal(Plan.PoseFrame.Surface, s.Pose.Frame));
            Assert.All(shots.Take(8), s => Assert.Equal(0.0, s.DelaySeconds));
            Assert.Equal(new[] { 0.5, 1.0, 2.0, 3.0 }, shots.Skip(8).Select(s => s.DelaySeconds));
            Assert.Same(Plan.SplashHighPose, shots.Last().Pose);
        }

        [Fact]
        public void FileNames_NameSideMarkAndKind()
        {
            Assert.Equal("fxc1-real-m375-A1.png", Plan.ShotFileName("real", "m375", "A1"));
            Assert.Equal("fxc1-ghost-splash-t05.png", Plan.ShotFileName("ghost", "splash", "t05"));
            Assert.Equal("fxc1-real-m6-layer-aero.png", Plan.LayerFileName("real", "m6", "aero"));
            Assert.Equal("fxc1-diff-m6-rA.png", Plan.DiffFileName("m6", "rA"));
            Assert.Equal("fxc1-real.fxc.json", Plan.IndexFileName(false));
            Assert.Equal("fxc1-index.fxc.json", Plan.IndexFileName(true));
            Assert.Equal("m6-A1", Plan.ShotLabel("m6", "A1"));
        }

        [Fact]
        public void PlaceCamera_SitsAlongTheDirectionAndLooksBack()
        {
            Plan.CameraPlacement p = Plan.PlaceCamera(new Vector3d(1, 2, 3), new Vector3d(2, 0, 0), new Vector3d(0, 1, 0), new Vector3d(0, 0, 1), 32);
            Near(new Vector3d(33, 2, 3), p.Position);
            Near(new Vector3d(-1, 0, 0), p.Forward);
            Near(new Vector3d(0, 1, 0), p.Up);
        }

        [Fact]
        public void PlaceCamera_FallsBackWhenTheUpHintIsAlongTheView()
        {
            Plan.CameraPlacement p = Plan.PlaceCamera(Vector3d.zero, new Vector3d(0, 1, 0), new Vector3d(0, 1, 0), new Vector3d(0, 0, 1), 10);
            Near(new Vector3d(0, 10, 0), p.Position);
            Near(new Vector3d(0, 0, 1), p.Up);
        }

        [Fact]
        public void PlacePose_VesselLocal_TurnsWithThePart()
        {
            // The part turned 90 degrees about world Y: its +X is world -Z, +Z is world +X.
            var right = new Vector3d(0, 0, -1); var up = new Vector3d(0, 1, 0); var fwd = new Vector3d(1, 0, 0);
            var focus = new Vector3d(100, 0, 0);
            Plan.CameraPlacement main = Plan.PlacePose(Plan.MainPose, focus, right, up, fwd, Vector3d.zero, new Vector3d(0, 1, 0));
            Near(new Vector3d(100, 0, -32), main.Position);
            Near(new Vector3d(0, 1, 0), main.Up);
            Plan.CameraPlacement rear = Plan.PlacePose(Plan.RearPose, focus, right, up, fwd, Vector3d.zero, new Vector3d(0, 1, 0));
            Near(40.0, (rear.Position - focus).magnitude, 1e-9);
            Near(new Vector3d(0.8, 0.6, 0.2).normalized.y * 40.0, rear.Position.y, 1e-9);
        }

        [Fact]
        public void PlacePose_Surface_IsLevelWithTheLocalVertical()
        {
            // A vessel on the equator of a body at the origin, spin axis +Y, at +X.
            var focus = new Vector3d(600000, 0, 0);
            Plan.CameraPlacement p = Plan.PlacePose(Plan.SplashSidePose, focus, new Vector3d(0, 0, 1), new Vector3d(0, 1, 0),
                new Vector3d(1, 0, 0), Vector3d.zero, new Vector3d(0, 1, 0));
            Vector3d off = p.Position - focus;
            Near(30.0, off.magnitude, 1e-6);
            Near(30.0 * Math.Sin(12.0 * Math.PI / 180.0), off.x, 1e-6); // the height above the water
            Near(new Vector3d(1, 0, 0), p.Up, 1e-12);
            Near(-1.0, Vector3d.Dot(p.Forward, off.normalized), 1e-9);
        }

        [Fact]
        public void SurfaceBasis_IsOrthonormal_AndFallsBackOverAPole()
        {
            Plan.SurfaceBasis(new Vector3d(3, 4, 5), Vector3d.zero, new Vector3d(0, 1, 0), out Vector3d up, out Vector3d east, out Vector3d north);
            Near(1.0, up.magnitude); Near(1.0, east.magnitude); Near(1.0, north.magnitude);
            Near(0.0, Vector3d.Dot(up, east)); Near(0.0, Vector3d.Dot(up, north)); Near(0.0, Vector3d.Dot(east, north));
            Near(0.0, east.y);
            Plan.SurfaceBasis(new Vector3d(0, 600000, 0), Vector3d.zero, new Vector3d(0, 1, 0), out up, out east, out north);
            Near(1.0, east.magnitude); Near(0.0, Vector3d.Dot(up, east));
        }

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(12.0, 30.0)]
        [InlineData(50.0, 30.0)]
        [InlineData(90.0, 0.0)]
        public void SurfaceDirection_ElevationIsTheAngleAboveTheHorizon(double el, double az)
        {
            Vector3d d = Plan.SurfaceDirection(new Vector3d(0, 1, 0), new Vector3d(1, 0, 0), new Vector3d(0, 0, 1), el, az);
            Near(1.0, d.magnitude, 1e-12);
            Near(Math.Sin(el * Math.PI / 180.0), d.y, 1e-12);
        }

        // ---- rects and masks ----------------------------------------------------------------

        [Fact]
        public void RectFromScreenPoints_SkipsPointsBehindTheCameraAndClamps()
        {
            var pts = new List<Vector3d> { new Vector3d(10.2, 20.7, 5), new Vector3d(40.1, 30.2, 5), new Vector3d(-900, -900, -1) };
            Plan.PxRect r = Plan.RectFromScreenPoints(pts, 1280, 720);
            Assert.Equal(new[] { 10, 20, 31, 11 }, new[] { r.X, r.Y, r.W, r.H });
            Plan.PxRect clamped = Plan.RectFromScreenPoints(new List<Vector3d> { new Vector3d(-5, -5, 1), new Vector3d(2000, 900, 1) }, 1280, 720);
            Assert.Equal(new[] { 0, 0, 1280, 720 }, new[] { clamped.X, clamped.Y, clamped.W, clamped.H });
            Assert.True(Plan.RectFromScreenPoints(new List<Vector3d> { new Vector3d(5, 5, 0) }, 1280, 720).IsEmpty);
            Assert.True(Plan.RectFromScreenPoints(null, 1280, 720).IsEmpty);
        }

        [Fact]
        public void BoxCorners_AreTheEightCorners()
        {
            List<Vector3d> c = Plan.BoxCorners(new Vector3d(1, 2, 3), new Vector3d(1, 1, 1));
            Assert.Equal(8, c.Count);
            Assert.Equal(8, c.Select(p => (p.x, p.y, p.z)).Distinct().Count());
            Assert.Contains(c, p => p.x == 0 && p.y == 1 && p.z == 2);
            Assert.Contains(c, p => p.x == 2 && p.y == 3 && p.z == 4);
        }

        [Fact]
        public void Dilate_GrowsAndClamps()
        {
            Plan.PxRect d = Plan.Dilate(new Plan.PxRect(10, 700, 20, 15), 24, 1280, 720);
            Assert.Equal(new[] { 0, 676, 54, 44 }, new[] { d.X, d.Y, d.W, d.H });
            Assert.True(Plan.Dilate(new Plan.PxRect(5, 5, 0, 0), 24, 1280, 720).IsEmpty);
        }

        [Fact]
        public void FramingDelta_ReadsTheLargestEdgeOffset()
        {
            // The X0 re-flight's m6 main rects: real [524,354,36,15], ghost [524,352,36,17].
            Assert.Equal(2, Plan.FramingDeltaPx(new Plan.PxRect(524, 354, 36, 15), new Plan.PxRect(524, 352, 36, 17)));
            Assert.Equal(0, Plan.FramingDeltaPx(new Plan.PxRect(524, 282, 36, 87), new Plan.PxRect(524, 282, 36, 87)));
            // The first X0 flight's union with the side ghost: 194 px wider.
            Assert.Equal(194, Plan.FramingDeltaPx(new Plan.PxRect(524, 282, 230, 87), new Plan.PxRect(524, 282, 36, 87)));
            Assert.Equal(-1, Plan.FramingDeltaPx(new Plan.PxRect(0, 0, 0, 0), new Plan.PxRect(1, 1, 1, 1)));
        }

        [Fact]
        public void WatchOverlayMask_IsTheOverlayBox_BottomUp()
        {
            // The default spot is right of stock's time widget: x = 250 x UI_SCALE_TIME + 20.
            Plan.PxRect r = Plan.WatchOverlayMaskPx(1280, 720, 1f);
            Assert.Equal(new[] { 270, 660, 300, 50 }, new[] { r.X, r.Y, r.W, r.H });
            Plan.PxRect r2 = Plan.WatchOverlayMaskPx(1280, 720, 2f);
            Assert.Equal(new[] { 540, 600, 600, 100 }, new[] { r2.X, r2.Y, r2.W, r2.H });
            Plan.PxRect r0 = Plan.WatchOverlayMaskPx(1280, 720, 0f);
            Assert.Equal(r.X, r0.X);
            // A wide screen centres it in the left half; a larger time widget pushes it right.
            Assert.Equal(460, Plan.WatchOverlayMaskPx(2440, 1080, 1f).X);
            Assert.Equal(395, Plan.WatchOverlayMaskPx(1280, 720, 1f, 1.5f).X);
        }

        // ---- differences --------------------------------------------------------------------

        private static Color32[] Frame(int w, int h, byte v)
        {
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(v, v, v, 255);
            return px;
        }

        [Fact]
        public void DiffAll_CountsPixelsAtTheThreshold()
        {
            Color32[] a = Frame(4, 4, 100), b = Frame(4, 4, 100);
            b[0] = new Color32(115, 100, 100, 255);   // 15: below
            b[1] = new Color32(100, 116, 100, 255);   // 16: counts
            b[2] = new Color32(100, 100, 20, 255);    // 80: counts
            Assert.Equal(2, Plan.DiffAll(a, b));
            Assert.Equal(-1, Plan.DiffAll(a, new Color32[3]));
            Assert.Equal(-1, Plan.DiffAll(null, b));
        }

        [Fact]
        public void DiffIn_CountsOnlyInsideTheRect()
        {
            Color32[] a = Frame(4, 4, 0), b = Frame(4, 4, 0);
            b[1 * 4 + 1] = new Color32(200, 0, 0, 255);
            b[3 * 4 + 3] = new Color32(200, 0, 0, 255);
            Assert.Equal(1, Plan.DiffIn(a, b, 4, new Plan.PxRect(0, 0, 2, 2)));
            Assert.Equal(2, Plan.DiffIn(a, b, 4, new Plan.PxRect(-5, -5, 50, 50)));
        }

        [Fact]
        public void DiffOutside_IgnoresTheDilatedMasks_AndSplitsTheHalves()
        {
            const int w = 100, h = 100;
            Color32[] a = Frame(w, h, 0), b = Frame(w, h, 0);
            b[50 * w + 50] = new Color32(255, 255, 255, 255); // inside the dilated mask
            b[90 * w + 5] = new Color32(60, 0, 0, 255);       // top half (rows are bottom-up)
            b[5 * w + 5] = new Color32(20, 0, 0, 255);        // bottom half
            var masks = new List<Plan.PxRect> { new Plan.PxRect(49, 49, 2, 2) };
            Plan.OutsideDiff o = Plan.DiffOutside(a, b, w, h, masks);
            Assert.True(o.Valid);
            Assert.Equal(50 * 50, o.MaskPx);                  // 2 px grown by 24 each side
            Assert.Equal(w * h - 50 * 50, o.OutsidePx);
            Assert.Equal(2, o.Diff);
            Assert.Equal(1, o.DiffBig);
            Assert.Equal(1, o.TopHalf);
            Assert.Equal(1, o.BottomHalf);
            Assert.Contains("diff16=2", o.Format());
            Assert.False(Plan.DiffOutside(a, new Color32[5], w, h, masks).Valid);
            Assert.Equal("n/a", Plan.DiffOutside(a, null, w, h, masks).Format());
        }

        [Fact]
        public void DiffImage_IsFourTimesTheChannelDifference()
        {
            Color32[] d = Plan.DiffImage(new[] { new Color32(10, 20, 30, 255) }, new[] { new Color32(20, 20, 250, 255) });
            Assert.Equal(40, d[0].r); Assert.Equal(0, d[0].g); Assert.Equal(255, d[0].b); Assert.Equal(255, d[0].a);
            Assert.Null(Plan.DiffImage(new Color32[1], new Color32[2]));
        }

        // ---- controls -----------------------------------------------------------------------

        [Fact]
        public void AeroControls_ColdIsTheBackgroundsOwnMotion_HotBeatsTheFlicker()
        {
            // FXC-1 2026-11-28_1908 at 75 km: A8 - B read 0 against two-frame noise up to 129.
            Assert.Equal("ok", Plan.AeroColdVerdict(0, 129));
            Assert.Equal("ok", Plan.AeroColdVerdict(129, 129));
            Assert.Equal("bad", Plan.AeroColdVerdict(130, 129));
            Assert.Equal("bad", Plan.AeroColdVerdict(6, 0));
            Assert.Equal("n/a", Plan.AeroColdVerdict(-1, 129));
            Assert.Equal("n/a", Plan.AeroColdVerdict(0, -1));
            // X0's m375: the camera switch that did not hold read 13955 against noise 13016 to 16777.
            Assert.Equal("bad", Plan.AeroHotVerdict(13955, 16777));
            Assert.Equal("ok", Plan.AeroHotVerdict(40000, 16777));
            Assert.Equal("n/a", Plan.AeroHotVerdict(40000, -1));
            Assert.Equal("above", Plan.ControlAeroColdMark);
            Assert.Equal("m375", Plan.ControlAeroHotMark);
        }

        private static Color32[] Frame(int w, int h, params (int X, int Y, byte V)[] lit)
        {
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 0, 0, 255);
            foreach (var p in lit) px[p.Y * w + p.X] = new Color32(p.V, p.V, p.V, 255);
            return px;
        }

        [Fact]
        public void TwoFrameNoise_IsTheLargestDifferenceTwoFramesApart()
        {
            var frames = new Dictionary<string, Color32[]>();
            for (int k = 1; k <= Plan.ConsecutiveFrames; k++) frames["A" + k] = Frame(4, 4);
            Assert.Equal(0, Plan.TwoFrameNoise(frames));
            // A5 differs from A3 and A7 in two pixels: the noise is 2.
            frames["A5"] = Frame(4, 4, (0, 0, 200), (1, 1, 200));
            Assert.Equal(2, Plan.TwoFrameNoise(frames));
            frames.Remove("A6");
            Assert.Equal(-1, Plan.TwoFrameNoise(frames));
        }

        [Fact]
        public void FlameMean_AveragesTheEightFrames_InsideTheRect()
        {
            var frames = new Dictionary<string, Color32[]>();
            // A flicker: odd frames bright, even frames dim, a pixel outside the rect ignored.
            for (int k = 1; k <= Plan.ConsecutiveFrames; k++)
                frames["A" + k] = Frame(4, 4, (1, 1, (byte)(k % 2 == 1 ? 200 : 100)), (3, 3, 255));
            var m = Plan.FlameMean(frames, 4, new Plan.PxRect(0, 0, 3, 3));
            Assert.Equal(8, m.Frames);
            Assert.Equal(1.0, m.Lit, 9);
            Assert.Equal(150.0, m.Luminance, 6);
            // Under the threshold is not lit; no frames reads 0.
            var dark = new Dictionary<string, Color32[]> { ["A1"] = Frame(4, 4, (1, 1, (byte)(Plan.DiffThreshold - 1))) };
            Assert.Equal(0.0, Plan.FlameMean(dark, 4, new Plan.PxRect(0, 0, 4, 4)).Lit);
            Assert.Equal(0, Plan.FlameMean(new Dictionary<string, Color32[]>(), 4, new Plan.PxRect(0, 0, 4, 4)).Frames);
        }

        // ---- index --------------------------------------------------------------------------

        [Fact]
        public void Index_NamesEveryMarkShotAndControl_Invariantly()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string json = Plan.BuildIndexJson(1280, 720,
                    new List<Plan.MarkRecord> { new Plan.MarkRecord { Mark = "m375", Status = "shot", Ut = 61.5, AltitudeM = 21000, Mach = 3.75, Density = 0.033, FxScalar = 0.836 } },
                    new List<Plan.ShotRecord> { new Plan.ShotRecord { Side = "real", Mark = "m375", Kind = "A1", File = "fxc1-real-m375-A1.png", Pose = "main",
                        Isolation = "None", Ut = 61.5, WantUt = 61.5, Probe = new Plan.PxRect(1, 2, 3, 4), Note = "a \"quoted\" note" } },
                    new List<Plan.ControlRecord> { new Plan.ControlRecord { Name = "ctl-aero-hot", Mark = "m375", Verdict = "ok", Aero = 40000, Noise = 16000 } });
                Assert.StartsWith("{\"schema\":\"parsek-fxc/1\",\"lane\":\"FXC-1\",\"width\":1280,\"height\":720", json);
                Assert.Contains("\"ut\":61.5", json);
                Assert.Contains("\"fxScalar\":0.836", json);
                Assert.Contains("\"ghostToHost\":-1", json);
                Assert.Contains("\"probe\":[1,2,3,4]", json);
                Assert.Contains("\"note\":\"a \\\"quoted\\\" note\"", json);
                Assert.Contains("\"verdict\":\"ok\"", json);
                Assert.Equal(json.Count(ch => ch == '{'), json.Count(ch => ch == '}'));
                Assert.Equal(json.Count(ch => ch == '['), json.Count(ch => ch == ']'));
                Assert.DoesNotContain("61,5", json);
            }
            finally { Thread.CurrentThread.CurrentCulture = saved; }
        }

        [Fact]
        public void Index_WritesNullForNaN_AndEscapesControlCharacters()
        {
            string json = Plan.BuildIndexJson(0, 0,
                new List<Plan.MarkRecord> { new Plan.MarkRecord { Mark = "m6", Status = "not-reached", Ut = double.NaN } }, null, null);
            Assert.Contains("\"ut\":null", json);
            Assert.EndsWith("\"shots\":[],\"controls\":[]}", json);
            Assert.Equal("\"a\\nb\\u0001\"", Plan.Q("a\nb\u0001"));
            Assert.Equal("null", Plan.Q(null));
        }

        [Fact]
        public void Labels_AndTheHarvestedSuffix()
        {
            Assert.Equal("fxc1-real", Plan.RealLabel);
            Assert.Equal("fxc1-ghost", Plan.GhostLabel);
            Assert.StartsWith(Plan.LabelPrefix, Plan.RealLabel);
            Assert.StartsWith(Plan.LabelPrefix, Plan.GhostLabel);
            Assert.Equal(".fxc.json", Plan.OutputSuffix);
        }
    }
}
