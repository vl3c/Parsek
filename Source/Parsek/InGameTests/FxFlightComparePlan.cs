using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The pure half of the FXC flight rig (<see cref="FxFlightCompareRig"/>, part parity P9 X8,
    /// design-part-ghost-parity.md G.2.3 and "X8 as built"): which mark a flight sample reaches,
    /// the shots of each mark and their camera poses, the camera placement math, the screen
    /// rects and masks, the frame differences, the two aero controls and the index the
    /// reference page reads. No Unity or KSP call: every input is a plain value the live rig
    /// samples, so each decision is unit-tested (FxFlightComparePlanTests).
    /// </summary>
    internal static class FxFlightComparePlan
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        // ---- MissionMark labels and output names ------------------------------------------

        /// <summary>The MissionMark label that starts the real leg.</summary>
        internal const string RealLabel = "fxc1-real";
        /// <summary>The MissionMark label that starts the ghost leg (after the rewind).</summary>
        internal const string GhostLabel = "fxc1-ghost";
        /// <summary>Every label the rig answers starts with this; the rest are ordinary marks.</summary>
        internal const string LabelPrefix = "fxc1-";
        /// <summary>The prefix of every file the rig writes into the KSP Screenshots folder.</summary>
        internal const string FilePrefix = "fxc1";
        /// <summary>The index suffix; hlib.ARTIFACT_SHOTS_SUFFIXES harvests it beside the PNGs.</summary>
        internal const string OutputSuffix = ".fxc.json";
        internal const string IndexSchema = "parsek-fxc/1";
        internal const string LaneId = "FXC-1";

        internal const string SideReal = "real";
        internal const string SideGhost = "ghost";

        // ---- the entry the rig flies (X0 / Y1: PPS-20c, flown five times) -----------------

        /// <summary>The teleport: 95 km up, 50 km west of the pad, 2.2 km/s surface speed, 35
        /// degrees below the horizon, heading east (peak Mach 7.84, Mach 3.75 at 21.0 km on X0).</summary>
        internal const double EntryAltitudeM = 95000.0;
        internal const double EntryWestOfPadM = 50000.0;
        internal const double EntrySurfaceSpeedMps = 2200.0;
        internal const double EntryFlightPathDeg = 35.0;
        /// <summary>The booster drops here, during the entry (X0: Mach 7.29).</summary>
        internal const double StageAltitudeM = 45000.0;
        /// <summary>The chute arms after the Mach 1.5 mark, or below this when that mark is missed.</summary>
        internal const double ChuteArmFallbackAltitudeM = 5000.0;
        /// <summary>Below this the camera already sits at the splash pose, so the first splash
        /// frame is not a pose change.</summary>
        internal const double SplashPreposeAltitudeM = 60.0;
        /// <summary>The recording runs this long past the splash before the rig commits it.</summary>
        internal const double SplashDwellSeconds = 4.0;
        /// <summary>The real leg commits by this UT at the latest (the spec's last real wait ends
        /// at UT 430; X0's descent puts the splash near UT 385).</summary>
        internal const double RealLegTimeoutUt = 415.0;

        // ---- marks ------------------------------------------------------------------------

        internal const string MarkAbove = "above";
        internal const string MarkM6 = "m6";
        internal const string MarkM375 = "m375";
        internal const string MarkM3 = "m3";
        internal const string MarkM25 = "m25";
        internal const string MarkM2 = "m2";
        internal const string MarkM15 = "m15";
        internal const string MarkSplash = "splash";

        /// <summary>The marks in flight order. m6 stands for the design's "peak heating" mark:
        /// X0 read stock's FxScalar at 1.000 from Mach 7.17 down to 4.13, so Mach 6 is inside
        /// the full-fire plateau with the heat shield at its hottest.</summary>
        internal static readonly string[] MarkOrder =
            { MarkAbove, MarkM6, MarkM375, MarkM3, MarkM25, MarkM2, MarkM15, MarkSplash };

        /// <summary>75 km, above the atmosphere: no effect on either side (ctl-aero-cold).</summary>
        internal const double AboveAltitudeM = 75000.0;

        /// <summary>One frame of the descent, as the rig samples it.</summary>
        internal struct FlightSample
        {
            public double AltitudeM;
            public double Mach;
            /// <summary>The largest Mach seen below 70 km so far (a Mach mark needs the vessel
            /// to have been faster first, so the climb-out of a spawn never fires one).</summary>
            public double MaxMach;
            /// <summary>A part touches the water, or the vessel reads SPLASHED.</summary>
            public bool Splashed;
        }

        internal static bool IsKnownMark(string mark) => Array.IndexOf(MarkOrder, mark) >= 0;

        internal static bool IsAeroMark(string mark) => IsKnownMark(mark) && mark != MarkSplash;

        /// <summary>Whether <paramref name="s"/> has reached <paramref name="mark"/>. Each Mach
        /// mark needs a higher Mach first (maxMach above the mark by a margin) and the current
        /// Mach at or below it.</summary>
        internal static bool MarkHit(string mark, FlightSample s)
        {
            switch (mark)
            {
                case MarkAbove: return s.AltitudeM <= AboveAltitudeM;
                case MarkM6: return s.MaxMach > 6.5 && s.Mach <= 6.0;
                case MarkM375: return s.MaxMach > 4.0 && s.Mach <= 3.75;
                case MarkM3: return s.MaxMach > 3.2 && s.Mach <= 3.0;
                case MarkM25: return s.MaxMach > 2.7 && s.Mach <= 2.5;
                case MarkM2: return s.MaxMach > 2.2 && s.Mach <= 2.0;
                case MarkM15: return s.MaxMach > 1.7 && s.Mach <= 1.5;
                case MarkSplash: return s.Splashed;
                default: return false;
            }
        }

        /// <summary>
        /// The first mark in flight order that is not done and that <paramref name="s"/> has
        /// reached, or null. Every earlier mark not done yet is one the descent skipped past
        /// (it is added to <paramref name="missed"/>); the caller marks both done.
        /// </summary>
        internal static string SelectMark(ICollection<string> done, FlightSample s, List<string> missed)
        {
            for (int i = 0; i < MarkOrder.Length; i++)
            {
                string m = MarkOrder[i];
                if (done.Contains(m) || !MarkHit(m, s)) continue;
                if (missed != null)
                    for (int j = 0; j < i; j++)
                        if (!done.Contains(MarkOrder[j])) missed.Add(MarkOrder[j]);
                return m;
            }
            return null;
        }

        /// <summary>The booster drops once, at <see cref="StageAltitudeM"/> or below.</summary>
        internal static bool ShouldStage(bool staged, double altitudeM)
            => !staged && altitudeM <= StageAltitudeM;

        /// <summary>The chute arms once: after the Mach 1.5 mark (shot or missed), or below the
        /// fallback altitude, so it never opens in the plasma.</summary>
        internal static bool ShouldArmChute(bool armed, ICollection<string> done, double altitudeM)
            => !armed && (done.Contains(MarkM15) || altitudeM <= ChuteArmFallbackAltitudeM);

        /// <summary>The camera moves to the splash pose once the vessel is low over the water.</summary>
        internal static bool ShouldPreposeSplash(ICollection<string> done, double altitudeM)
            => !done.Contains(MarkSplash) && altitudeM <= SplashPreposeAltitudeM;

        internal enum RealLegEnd { Continue, SplashDwellDone, ProbeLost, Timeout }

        /// <summary>When the real leg stops recording and commits. <paramref name="splashUt"/> is
        /// NaN until the splash mark has been shot.</summary>
        internal static RealLegEnd DecideRealLegEnd(bool probeLost, double ut, double splashUt, double timeoutUt)
        {
            if (probeLost) return RealLegEnd.ProbeLost;
            if (!double.IsNaN(splashUt) && ut >= splashUt + SplashDwellSeconds) return RealLegEnd.SplashDwellDone;
            if (ut > timeoutUt) return RealLegEnd.Timeout;
            return RealLegEnd.Continue;
        }

        // ---- poses ------------------------------------------------------------------------

        /// <summary>The frame a pose is fixed in. VesselLocal: the root part's transform (the
        /// ghost's part of the same pid on the replay), so the camera turns with the vessel.
        /// Surface: centred on that part, with up the local vertical and the azimuth from local
        /// east, so a bobbing vessel does not swing the horizon.</summary>
        internal enum PoseFrame { VesselLocal, Surface }

        internal sealed class PoseSpec
        {
            public string Name;
            public PoseFrame Frame;
            /// <summary>VesselLocal: the camera direction from the focus, in the part's frame.</summary>
            public Vector3d DirLocal;
            /// <summary>Surface: degrees above the horizon and degrees from east toward north.</summary>
            public double ElevationDeg;
            public double AzimuthDeg;
            public double DistanceM;
            /// <summary>Framed on the staged booster's tank instead of the probe.</summary>
            public bool OnBooster;
        }

        /// <summary>Side-on, across the stack (the part's +X), the X0 / Y1 framing: the probe's
        /// rect agreed with the ghost's to 2 px on every mark at this distance.</summary>
        internal static readonly PoseSpec MainPose = new PoseSpec
        { Name = "main", Frame = PoseFrame.VesselLocal, DirLocal = new Vector3d(1, 0, 0), DistanceM = 32.0 };

        /// <summary>The rear quarter, from behind and above the trail.</summary>
        internal static readonly PoseSpec RearPose = new PoseSpec
        { Name = "rear", Frame = PoseFrame.VesselLocal, DirLocal = new Vector3d(0.8, 0.6, 0.2), DistanceM = 40.0 };

        /// <summary>Side-on to the staged booster, 60 m (stock drew its fire there at every
        /// distance X0 swept, 20 to 1000 m).</summary>
        internal static readonly PoseSpec BoosterPose = new PoseSpec
        { Name = "booster", Frame = PoseFrame.VesselLocal, DirLocal = new Vector3d(1, 0, 0), DistanceM = 60.0, OnBooster = true };

        /// <summary>Far to the side, for the smoke trail Firefly draws (up to 4 km long).</summary>
        internal static readonly PoseSpec TrailPose = new PoseSpec
        { Name = "trail", Frame = PoseFrame.VesselLocal, DirLocal = new Vector3d(0.9, 0.45, 0.0), DistanceM = 900.0 };

        /// <summary>The splash, low over the water from the east.</summary>
        internal static readonly PoseSpec SplashSidePose = new PoseSpec
        { Name = "splash", Frame = PoseFrame.Surface, ElevationDeg = 12.0, AzimuthDeg = 0.0, DistanceM = 30.0 };

        /// <summary>The splash from above, to read the ring on the water.</summary>
        internal static readonly PoseSpec SplashHighPose = new PoseSpec
        { Name = "splashHigh", Frame = PoseFrame.Surface, ElevationDeg = 50.0, AzimuthDeg = 30.0, DistanceM = 40.0 };

        // ---- shots ------------------------------------------------------------------------

        /// <summary>What a real shot turns off. AeroOff: AerodynamicsFX's detailLevel 0 (its own
        /// LateUpdate then keeps the FX cameras off, which holds through the frame where the X0
        /// camera switch did not) and its light; AeroAndBlackbodyOff: and every part's blackbody
        /// glow.</summary>
        internal enum RealIsolation { None, AeroOff, AeroAndBlackbodyOff }

        /// <summary>What a ghost shot leaves out (GhostPlaybackEngine.ArmReentryIsolationForOneFrame).</summary>
        internal enum GhostIsolation { None, FireAndShell, FireShellAndGlow }

        internal sealed class ShotPlan
        {
            public string Kind;
            public PoseSpec Pose;
            public RealIsolation Real;
            public GhostIsolation Ghost;
            /// <summary>The ghost leg shoots this too, at the real shot's UT.</summary>
            public bool OnGhost;
            /// <summary>The real frame is held in memory for the in-game real-vs-ghost diff.</summary>
            public bool KeepForDiff;
            /// <summary>Splash shots after the first burst: seconds after the splash UT.</summary>
            public double DelaySeconds;
        }

        /// <summary>Frames per mark in one burst: the distribution over about 0.15 s, with
        /// little change in Mach (G.2.3).</summary>
        internal const int ConsecutiveFrames = 8;

        /// <summary>
        /// The shots of one aero mark, in the order the real leg takes them: the main pose's
        /// eight plain frames A1..A8, the two isolation frames B (aero off) and C (and glow off),
        /// D (restored, real only); the rear pose's A; with a loaded booster its pose's A and an
        /// aero-off B (real only). The layers are aero = A1 - B, glow = B - C, body = C. On an
        /// install with Firefly (lane PP-74) one more from afar, tA, for its smoke trail.
        /// </summary>
        internal static List<ShotPlan> AeroMarkShots(bool boosterLoaded, bool firefly = false)
        {
            var list = new List<ShotPlan>();
            for (int i = 1; i <= ConsecutiveFrames; i++)
                list.Add(new ShotPlan { Kind = "A" + i.ToString(Ic), Pose = MainPose, OnGhost = true, KeepForDiff = i == 1 });
            list.Add(new ShotPlan { Kind = "B", Pose = MainPose, Real = RealIsolation.AeroOff, Ghost = GhostIsolation.FireAndShell, OnGhost = true });
            list.Add(new ShotPlan { Kind = "C", Pose = MainPose, Real = RealIsolation.AeroAndBlackbodyOff, Ghost = GhostIsolation.FireShellAndGlow, OnGhost = true });
            list.Add(new ShotPlan { Kind = "D", Pose = MainPose });
            list.Add(new ShotPlan { Kind = "rA", Pose = RearPose, OnGhost = true, KeepForDiff = true });
            if (firefly)
                list.Add(new ShotPlan { Kind = "tA", Pose = TrailPose, OnGhost = true, KeepForDiff = true });
            if (boosterLoaded)
            {
                list.Add(new ShotPlan { Kind = "bA", Pose = BoosterPose, OnGhost = true, KeepForDiff = true });
                list.Add(new ShotPlan { Kind = "bB", Pose = BoosterPose, Real = RealIsolation.AeroOff });
            }
            return list;
        }

        /// <summary>
        /// The splash shots: eight consecutive frames from the side pose starting in the frame the
        /// splash is seen (S1..S8), then single frames 0.5, 1 and 2 s after it, and one from
        /// above at 3 s. Every one is shot on the ghost too.
        /// </summary>
        internal static List<ShotPlan> SplashShots()
        {
            var list = new List<ShotPlan>();
            for (int i = 1; i <= ConsecutiveFrames; i++)
                list.Add(new ShotPlan { Kind = "S" + i.ToString(Ic), Pose = SplashSidePose, OnGhost = true, KeepForDiff = i == 1 });
            list.Add(new ShotPlan { Kind = "t05", Pose = SplashSidePose, OnGhost = true, KeepForDiff = true, DelaySeconds = 0.5 });
            list.Add(new ShotPlan { Kind = "t10", Pose = SplashSidePose, OnGhost = true, KeepForDiff = true, DelaySeconds = 1.0 });
            list.Add(new ShotPlan { Kind = "t20", Pose = SplashSidePose, OnGhost = true, KeepForDiff = true, DelaySeconds = 2.0 });
            list.Add(new ShotPlan { Kind = "h30", Pose = SplashHighPose, OnGhost = true, KeepForDiff = true, DelaySeconds = 3.0 });
            return list;
        }

        internal static string ShotLabel(string mark, string kind) => mark + "-" + kind;

        /// <summary>Screenshots/fxc1-&lt;side&gt;-&lt;mark&gt;-&lt;kind&gt;.png.</summary>
        internal static string ShotFileName(string side, string mark, string kind)
            => FilePrefix + "-" + side + "-" + mark + "-" + kind + ".png";

        /// <summary>A layer image of one side and mark: aero (A1 - B), glow (B - C).</summary>
        internal static string LayerFileName(string side, string mark, string layer)
            => FilePrefix + "-" + side + "-" + mark + "-layer-" + layer + ".png";

        /// <summary>The real-vs-ghost difference image of one kept shot.</summary>
        internal static string DiffFileName(string mark, string kind)
            => FilePrefix + "-diff-" + mark + "-" + kind + ".png";

        /// <summary>The index written at the end of a leg: real only after the real leg, both
        /// sides after the ghost leg.</summary>
        internal static string IndexFileName(bool ghostLegDone)
            => FilePrefix + (ghostLegDone ? "-index" : "-real") + OutputSuffix;

        // ---- camera placement -------------------------------------------------------------

        internal struct CameraPlacement
        {
            public Vector3d Position;
            public Vector3d Forward;
            public Vector3d Up;
        }

        /// <summary>The camera at <paramref name="distanceM"/> from <paramref name="focus"/>
        /// along <paramref name="dir"/>, looking back at it, with <paramref name="upHint"/> as
        /// its up unless that is (nearly) along the view, then <paramref name="upFallback"/>.</summary>
        internal static CameraPlacement PlaceCamera(Vector3d focus, Vector3d dir, Vector3d upHint, Vector3d upFallback, double distanceM)
        {
            Vector3d d = dir.normalized;
            Vector3d up = Vector3d.Cross(upHint, d).sqrMagnitude < 1e-4 ? upFallback : upHint;
            return new CameraPlacement { Position = focus + d * distanceM, Forward = -d, Up = up };
        }

        /// <summary>The local vertical, east and north at <paramref name="pos"/> over a body
        /// centred at <paramref name="bodyCenter"/> whose spin axis points along
        /// <paramref name="northAxis"/>. Over a pole east falls back to any horizontal.</summary>
        internal static void SurfaceBasis(Vector3d pos, Vector3d bodyCenter, Vector3d northAxis,
            out Vector3d up, out Vector3d east, out Vector3d north)
        {
            up = (pos - bodyCenter).normalized;
            Vector3d e = Vector3d.Cross(northAxis, up);
            if (e.sqrMagnitude < 1e-12)
            {
                Vector3d any = Math.Abs(up.x) < 0.9 ? new Vector3d(1, 0, 0) : new Vector3d(0, 0, 1);
                e = Vector3d.Cross(any, up);
            }
            east = e.normalized;
            north = Vector3d.Cross(up, east).normalized;
        }

        /// <summary>The direction <paramref name="elevationDeg"/> above the horizon and
        /// <paramref name="azimuthDeg"/> from east toward north.</summary>
        internal static Vector3d SurfaceDirection(Vector3d up, Vector3d east, Vector3d north, double elevationDeg, double azimuthDeg)
        {
            double el = elevationDeg * Math.PI / 180.0, az = azimuthDeg * Math.PI / 180.0;
            Vector3d horizontal = east * Math.Cos(az) + north * Math.Sin(az);
            return (horizontal * Math.Cos(el) + up * Math.Sin(el)).normalized;
        }

        /// <summary>Where a pose puts the camera. VesselLocal: <paramref name="frameRight"/>,
        /// <paramref name="frameUp"/>, <paramref name="frameForward"/> are the part's world axes
        /// (its +X, +Y, +Z), the up is the part's +Y (its +Z when looking along +Y). Surface: the
        /// basis at the focus over the body.</summary>
        internal static CameraPlacement PlacePose(PoseSpec pose, Vector3d focus,
            Vector3d frameRight, Vector3d frameUp, Vector3d frameForward,
            Vector3d bodyCenter, Vector3d bodyNorthAxis)
        {
            if (pose.Frame == PoseFrame.Surface)
            {
                SurfaceBasis(focus, bodyCenter, bodyNorthAxis, out Vector3d up, out Vector3d east, out Vector3d north);
                Vector3d dir = SurfaceDirection(up, east, north, pose.ElevationDeg, pose.AzimuthDeg);
                return PlaceCamera(focus, dir, up, north, pose.DistanceM);
            }
            Vector3d worldDir = frameRight * pose.DirLocal.x + frameUp * pose.DirLocal.y + frameForward * pose.DirLocal.z;
            return PlaceCamera(focus, worldDir, frameUp, frameForward, pose.DistanceM);
        }

        // ---- screen rects -----------------------------------------------------------------

        /// <summary>A pixel rect, rows counted from the bottom (the readback's order).</summary>
        internal struct PxRect
        {
            public int X, Y, W, H;
            public PxRect(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
            public bool IsEmpty => W <= 0 || H <= 0;
            public string Format() => "[" + X.ToString(Ic) + "," + Y.ToString(Ic) + "," + W.ToString(Ic) + "," + H.ToString(Ic) + "]";
        }

        /// <summary>The screen rect covering every projected point in front of the camera
        /// (<c>z &gt; 0</c>), clamped to the screen; empty when none is.</summary>
        internal static PxRect RectFromScreenPoints(IList<Vector3d> points, int width, int height)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            bool any = false;
            if (points != null)
                foreach (Vector3d p in points)
                {
                    if (p.z <= 0.0) continue;
                    any = true;
                    x0 = Math.Min(x0, p.x); y0 = Math.Min(y0, p.y); x1 = Math.Max(x1, p.x); y1 = Math.Max(y1, p.y);
                }
            if (!any) return new PxRect(0, 0, 0, 0);
            int ix0 = Clamp((int)Math.Floor(x0), 0, width), iy0 = Clamp((int)Math.Floor(y0), 0, height);
            int ix1 = Clamp((int)Math.Ceiling(x1), 0, width), iy1 = Clamp((int)Math.Ceiling(y1), 0, height);
            return new PxRect(ix0, iy0, Math.Max(0, ix1 - ix0), Math.Max(0, iy1 - iy0));
        }

        /// <summary>The eight corners of an axis-aligned box (a renderer's bounds).</summary>
        internal static List<Vector3d> BoxCorners(Vector3d center, Vector3d extents)
        {
            var list = new List<Vector3d>(8);
            for (int i = 0; i < 8; i++)
                list.Add(new Vector3d(
                    center.x + ((i & 1) == 0 ? -extents.x : extents.x),
                    center.y + ((i & 2) == 0 ? -extents.y : extents.y),
                    center.z + ((i & 4) == 0 ? -extents.z : extents.z)));
            return list;
        }

        internal static PxRect Dilate(PxRect r, int px, int width, int height)
        {
            if (r.IsEmpty) return r;
            int x0 = Math.Max(0, r.X - px), y0 = Math.Max(0, r.Y - px);
            int x1 = Math.Min(width, r.X + r.W + px), y1 = Math.Min(height, r.Y + r.H + px);
            return new PxRect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }

        /// <summary>How far two framings of one vessel disagree: the largest edge offset in
        /// pixels, or -1 when either rect is empty. X0 / Y1 read 0 to 2 on the main pose.</summary>
        internal static int FramingDeltaPx(PxRect real, PxRect ghost)
        {
            if (real.IsEmpty || ghost.IsEmpty) return -1;
            int d = Math.Abs(real.X - ghost.X);
            d = Math.Max(d, Math.Abs(real.Y - ghost.Y));
            d = Math.Max(d, Math.Abs(real.X + real.W - (ghost.X + ghost.W)));
            d = Math.Max(d, Math.Abs(real.Y + real.H - (ghost.Y + ghost.H)));
            return d;
        }

        /// <summary>
        /// The pixels of the watch-mode overlay box (WatchModeController.DrawWatchModeOverlay,
        /// drawn on every ghost frame even with the UI hidden; X0 U9 read about 4100 px of
        /// the real-vs-ghost background difference there), as a bottom-up rect. The box sits at
        /// its default spot (<see cref="WatchOverlayBox.DefaultLeft"/>, which keeps it right of
        /// stock's time widget scaled by <paramref name="timeWidgetScale"/>).
        /// </summary>
        internal static PxRect WatchOverlayMaskPx(int screenWidth, int screenHeight, float uiScale,
            float timeWidgetScale = 1f)
        {
            float s = uiScale > 0f ? uiScale : 1f;
            float scaledWidth = screenWidth / s;
            float left = WatchOverlayBox.DefaultLeft(scaledWidth, timeWidgetScale);
            int x = (int)Math.Floor(left * s);
            int top = (int)Math.Floor(WatchModeController.WatchOverlayBoxTop * s);
            int w = (int)Math.Ceiling(WatchModeController.WatchOverlayBoxWidth * s);
            int h = (int)Math.Ceiling(WatchModeController.WatchOverlayBoxHeight * s);
            int x0 = Clamp(x, 0, screenWidth), x1 = Clamp(x + w, 0, screenWidth);
            int yTop = Clamp(screenHeight - top, 0, screenHeight), yBottom = Clamp(screenHeight - top - h, 0, screenHeight);
            return new PxRect(x0, yBottom, Math.Max(0, x1 - x0), Math.Max(0, yTop - yBottom));
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        // ---- frame differences ------------------------------------------------------------

        /// <summary>A pixel differs when any channel moves by this much (X0's threshold).</summary>
        internal const int DiffThreshold = 16;
        internal const int DiffBigThreshold = 48;
        /// <summary>Masks grow by this many pixels before the background is compared.</summary>
        internal const int MaskDilatePx = 24;

        private static int ChannelDelta(Color32 a, Color32 b)
            => Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));

        /// <summary>Differing pixels over the whole frame; -1 when the frames do not match in size.</summary>
        internal static int DiffAll(Color32[] a, Color32[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return -1;
            int n = 0;
            for (int i = 0; i < a.Length; i++) if (ChannelDelta(a[i], b[i]) >= DiffThreshold) n++;
            return n;
        }

        /// <summary>Differing pixels inside <paramref name="r"/>; -1 when the frames do not match.</summary>
        internal static int DiffIn(Color32[] a, Color32[] b, int width, PxRect r)
        {
            if (a == null || b == null || a.Length != b.Length || width <= 0) return -1;
            int height = a.Length / width, n = 0;
            for (int y = Math.Max(0, r.Y); y < Math.Min(height, r.Y + r.H); y++)
                for (int x = Math.Max(0, r.X); x < Math.Min(width, r.X + r.W); x++)
                    if (ChannelDelta(a[y * width + x], b[y * width + x]) >= DiffThreshold) n++;
            return n;
        }

        internal struct OutsideDiff
        {
            public bool Valid;
            public int OutsidePx, MaskPx, Diff, DiffBig, TopHalf, BottomHalf;
            public double MeanAbs;

            public string Format()
            {
                if (!Valid) return "n/a";
                return "outsidePx=" + OutsidePx.ToString(Ic) + " maskPx=" + MaskPx.ToString(Ic)
                    + " diff16=" + Diff.ToString(Ic) + " (" + (100.0 * Diff / Math.Max(1, OutsidePx)).ToString("0.00", Ic) + "%)"
                    + " diff48=" + DiffBig.ToString(Ic) + " meanAbs=" + MeanAbs.ToString("0.00", Ic)
                    + " diffTopHalf=" + TopHalf.ToString(Ic) + " diffBottomHalf=" + BottomHalf.ToString(Ic);
            }
        }

        /// <summary>The background difference: every pixel outside the masks (each dilated by
        /// <see cref="MaskDilatePx"/>). Rows are bottom-up, so the top half is rows from h/2.</summary>
        internal static OutsideDiff DiffOutside(Color32[] a, Color32[] b, int width, int height, IList<PxRect> masks)
        {
            var o = new OutsideDiff();
            if (a == null || b == null || a.Length != b.Length || width <= 0 || height <= 0 || a.Length != width * height)
                return o;
            o.Valid = true;
            var inMask = new bool[a.Length];
            if (masks != null)
                foreach (PxRect m0 in masks)
                {
                    PxRect m = Dilate(m0, MaskDilatePx, width, height);
                    for (int y = m.Y; y < m.Y + m.H; y++)
                        for (int x = m.X; x < m.X + m.W; x++)
                        {
                            int i = y * width + x;
                            if (!inMask[i]) { inMask[i] = true; o.MaskPx++; }
                        }
                }
            long sum = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (inMask[i]) continue;
                o.OutsidePx++;
                int d = ChannelDelta(a[i], b[i]);
                sum += d;
                if (d >= DiffThreshold) { o.Diff++; if (i / width >= height / 2) o.TopHalf++; else o.BottomHalf++; }
                if (d >= DiffBigThreshold) o.DiffBig++;
            }
            o.MeanAbs = sum / (double)Math.Max(1, o.OutsidePx);
            return o;
        }

        /// <summary>A difference image, each channel |a - b| times 4.</summary>
        internal static Color32[] DiffImage(Color32[] a, Color32[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return null;
            var o = new Color32[a.Length];
            for (int i = 0; i < a.Length; i++)
                o[i] = new Color32((byte)Math.Min(255, 4 * Math.Abs(a[i].r - b[i].r)), (byte)Math.Min(255, 4 * Math.Abs(a[i].g - b[i].g)),
                    (byte)Math.Min(255, 4 * Math.Abs(a[i].b - b[i].b)), 255);
            return o;
        }

        // ---- controls (G.4) ---------------------------------------------------------------

        internal const string ControlAeroCold = "ctl-aero-cold";
        internal const string ControlAeroHot = "ctl-aero-hot";
        internal const string ControlAeroColdMark = MarkAbove;
        internal const string ControlAeroHotMark = MarkM375;

        /// <summary>
        /// ctl-aero-cold at the 75 km mark: the aero switch changes nothing where there is no
        /// stock aero FX. The frame B is compared with the last plain frame before it, A8, two
        /// frames earlier (B waits one extra frame for its isolation), and must differ by no more
        /// than two plain frames two frames apart do (<see cref="TwoFrameNoise"/>): at 75 km the
        /// background moves (the probe at 2.2 km/s), so A1 - B, nine frames apart, read 5570 px of
        /// motion on FXC-1's first flight where A8 - B read 0 (todo FXC1-FIRST-FLIGHT-READINGS).
        /// </summary>
        internal static string AeroColdVerdict(int aeroNear, int twoFrameNoise)
            => aeroNear < 0 || twoFrameNoise < 0 ? "n/a" : aeroNear <= twoFrameNoise ? "ok" : "bad";

        /// <summary>The largest difference between two plain frames two frames apart (Ak against
        /// A(k+2), k = 1..6): the motion noise at B's distance from A8; -1 when a frame is missing.</summary>
        internal static int TwoFrameNoise(IDictionary<string, Color32[]> frames)
        {
            int noise = -1;
            for (int k = 1; k + 2 <= ConsecutiveFrames; k++)
            {
                frames.TryGetValue("A" + k.ToString(Ic), out Color32[] a);
                frames.TryGetValue("A" + (k + 2).ToString(Ic), out Color32[] b);
                int d = DiffAll(a, b);
                if (d < 0) return -1;
                noise = Math.Max(noise, d);
            }
            return noise;
        }

        /// <summary>The flame measure of a mark is read inside the probe's rect grown by this
        /// many pixels: the trail stands up to 160 px off the hull in the main pose.</summary>
        internal const int FlameRectPadPx = 160;

        /// <summary>
        /// The flame of one mark, averaged over the eight plain frames: per frame the summed
        /// luminance (0.2126 R + 0.7152 G + 0.0722 B) of the pixels inside <paramref name="rect"/>
        /// whose largest channel reaches <see cref="DiffThreshold"/>, and their count. One frame
        /// is not the flame: stock's and the ghost's both flicker by a factor of two frame to frame
        /// (FXC-1's first flight, Mach 3.75: real A1 1036 against A2 574, ghost A1 544 against A2
        /// 959, in thousands of red), so a sheet of A1 alone read the ghost dimmer where the eight
        /// frames' means agree to 0.2 %. Returns (mean luminance, mean lit pixels, frames read);
        /// frames read 0 when no frame is there.
        /// </summary>
        internal static (double Luminance, double Lit, int Frames) FlameMean(IDictionary<string, Color32[]> frames, int width, PxRect rect)
        {
            double lum = 0.0, lit = 0.0;
            int n = 0;
            for (int k = 1; k <= ConsecutiveFrames; k++)
            {
                if (!frames.TryGetValue("A" + k.ToString(Ic), out Color32[] px) || px == null || width <= 0) continue;
                int height = px.Length / width;
                double l = 0.0;
                int c = 0;
                for (int y = Math.Max(0, rect.Y); y < Math.Min(height, rect.Y + rect.H); y++)
                    for (int x = Math.Max(0, rect.X); x < Math.Min(width, rect.X + rect.W); x++)
                    {
                        Color32 p = px[y * width + x];
                        if (Math.Max(p.r, Math.Max(p.g, p.b)) < DiffThreshold) continue;
                        l += 0.2126 * p.r + 0.7152 * p.g + 0.0722 * p.b;
                        c++;
                    }
                lum += l;
                lit += c;
                n++;
            }
            return n > 0 ? (lum / n, lit / n, n) : (0.0, 0.0, 0);
        }

        /// <summary>ctl-aero-hot at the Mach 3.75 mark: the aero difference B makes is larger than
        /// the difference two plain frames make, so the isolation removed the streaks rather than
        /// reading their flicker (X0 U6). The rig passes B against A8 and the two-frame noise
        /// (<see cref="TwoFrameNoise"/>), the same spacing; A1 against A2..A8 also read the
        /// background's motion over up to seven frames (FXC-1 2026-12-01_2004: A1 - B 5534 against
        /// 8095, A8 - B 7229 against 6945).</summary>
        internal static string AeroHotVerdict(int aeroAll, int noiseMaxAll)
            => aeroAll < 0 || noiseMaxAll < 0 ? "n/a" : aeroAll > noiseMaxAll ? "ok" : "bad";

        // ---- the index the reference page reads -------------------------------------------

        internal sealed class ShotRecord
        {
            public string Side, Mark, Kind, File, Pose, Isolation;
            public double Ut, WantUt;
            public PxRect Probe, Booster;
            public int FramingDeltaPx = -1;
            public string Note;
        }

        internal sealed class MarkRecord
        {
            public string Mark, Status;
            public double Ut, AltitudeM, Mach, Density, FxScalar, GhostToHostM = -1;
        }

        internal sealed class ControlRecord
        {
            public string Name, Mark, Verdict;
            public int Aero = -1, Noise = -1;
        }

        /// <summary>The index: one object per mark, shot and control. Every file it names sits
        /// beside it in the run's <c>results/&lt;runId&gt;_shots/</c> folder.</summary>
        internal static string BuildIndexJson(int width, int height, IList<MarkRecord> marks, IList<ShotRecord> shots,
            IList<ControlRecord> controls)
        {
            var sb = new StringBuilder(4096);
            sb.Append("{\"schema\":").Append(Q(IndexSchema)).Append(",\"lane\":").Append(Q(LaneId))
              .Append(",\"width\":").Append(width.ToString(Ic)).Append(",\"height\":").Append(height.ToString(Ic));
            sb.Append(",\"marks\":[");
            for (int i = 0; marks != null && i < marks.Count; i++)
            {
                MarkRecord m = marks[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"mark\":").Append(Q(m.Mark)).Append(",\"status\":").Append(Q(m.Status))
                  .Append(",\"ut\":").Append(N(m.Ut)).Append(",\"altitude\":").Append(N(m.AltitudeM))
                  .Append(",\"mach\":").Append(N(m.Mach)).Append(",\"density\":").Append(N(m.Density))
                  .Append(",\"fxScalar\":").Append(N(m.FxScalar)).Append(",\"ghostToHost\":").Append(N(m.GhostToHostM)).Append('}');
            }
            sb.Append("],\"shots\":[");
            for (int i = 0; shots != null && i < shots.Count; i++)
            {
                ShotRecord s = shots[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"side\":").Append(Q(s.Side)).Append(",\"mark\":").Append(Q(s.Mark)).Append(",\"kind\":").Append(Q(s.Kind))
                  .Append(",\"file\":").Append(Q(s.File)).Append(",\"pose\":").Append(Q(s.Pose)).Append(",\"isolation\":").Append(Q(s.Isolation))
                  .Append(",\"ut\":").Append(N(s.Ut)).Append(",\"wantUt\":").Append(N(s.WantUt))
                  .Append(",\"probe\":").Append(R(s.Probe)).Append(",\"booster\":").Append(R(s.Booster))
                  .Append(",\"framingDeltaPx\":").Append(s.FramingDeltaPx.ToString(Ic))
                  .Append(",\"note\":").Append(Q(s.Note)).Append('}');
            }
            sb.Append("],\"controls\":[");
            for (int i = 0; controls != null && i < controls.Count; i++)
            {
                ControlRecord c = controls[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":").Append(Q(c.Name)).Append(",\"mark\":").Append(Q(c.Mark)).Append(",\"verdict\":").Append(Q(c.Verdict))
                  .Append(",\"aero\":").Append(c.Aero.ToString(Ic)).Append(",\"noise\":").Append(c.Noise.ToString(Ic)).Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string R(PxRect r)
            => "[" + r.X.ToString(Ic) + "," + r.Y.ToString(Ic) + "," + r.W.ToString(Ic) + "," + r.H.ToString(Ic) + "]";

        private static string N(double v)
            => double.IsNaN(v) || double.IsInfinity(v) ? "null" : v.ToString("R", Ic);

        internal static string Q(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", Ic));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
