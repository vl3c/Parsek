using System;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>The stock FlightCamera frame a carried view is decomposed in (design-far-watch.md 7.7).</summary>
    internal enum FarWatchCameraFrame
    {
        /// <summary><c>FoRModes.SRF_NORTH</c> at the ACTIVE vessel (stock FREE, or AUTO resolving to FREE).</summary>
        SurfaceNorth,
        /// <summary><c>FoRModes.OBT_ABS</c>, the world axes (stock ORBITAL, or AUTO resolving to ORBITAL).</summary>
        Absolute,
        /// <summary>CHASE / LOCKED and anything else: the carry falls back to stock's own placement.</summary>
        Unsupported,
    }

    /// <summary>
    /// The far watch's camera carry (design-far-watch.md 7.7; V 2026-11-29: "keep the same camera
    /// angles relative to the ghost from near-to-far watch"). Stock's FlightCamera orbits its pivot
    /// at <c>frame * Yaw(camHdg) * Pitch(camPitch)</c> with the camera at <c>(0, 0, -distance)</c>,
    /// and the frame is read from the ACTIVE vessel (<c>FlightGlobals.GetFoR</c> uses
    /// <c>ActiveVessel.ReferenceTransform</c>): the ship's frame in the near watch, the drone's (at
    /// the ghost) in the far watch. The same angles therefore point another way after the switch,
    /// so the view is carried as the camera's offset from the ghost and re-expressed in the frame
    /// the camera reads next. Pure Unity-struct math (no engine calls), the same conventions as
    /// stock's <c>SetCamCoordsFromPosition</c>.
    /// </summary>
    internal static class FarWatchCameraCarry
    {
        /// <summary>Frames after a carry before the check reads the camera stock placed.</summary>
        internal const int CheckDelayFrames = 3;

        /// <summary>
        /// Stock's angles (radians) and distance that place the camera at
        /// <paramref name="worldOffset"/> from its pivot in <paramref name="frame"/> (stock's
        /// <c>SetCamCoordsFromPosition</c>, against a given frame rather than the current one).
        /// </summary>
        internal static bool TryDecomposeOffset(Quaternion frame, Vector3 worldOffset,
            out float pitchRad, out float hdgRad, out float distance)
        {
            pitchRad = 0f;
            hdgRad = 0f;
            distance = Length(worldOffset);
            if (!(distance > 1e-4f) || float.IsInfinity(distance))
                return false;
            Vector3 dir = new Vector3(worldOffset.x / distance, worldOffset.y / distance, worldOffset.z / distance);
            Vector3 v = Rotate(new Quaternion(-frame.x, -frame.y, -frame.z, frame.w), dir);
            hdgRad = (float)(Math.Atan2(-v.z, v.x) - Math.PI / 2.0);
            pitchRad = (float)Math.Atan2(v.y, Math.Sqrt(v.x * v.x + v.z * v.z));
            if (hdgRad < -(float)Math.PI) hdgRad += 2f * (float)Math.PI;
            return !float.IsNaN(pitchRad) && !float.IsNaN(hdgRad);
        }

        /// <summary>The world direction from the pivot to the camera at stock's angles (radians) in <paramref name="frame"/>.</summary>
        internal static Vector3 ComposeDirection(Quaternion frame, float pitchRad, float hdgRad)
        {
            double cp = Math.Cos(pitchRad);
            return Rotate(frame, new Vector3((float)(-cp * Math.Sin(hdgRad)), (float)Math.Sin(pitchRad),
                (float)(-cp * Math.Cos(hdgRad))));
        }

        /// <summary>Stock's angles in <paramref name="to"/> of the view they give in <paramref name="from"/>.</summary>
        internal static bool TryReframeAngles(Quaternion from, Quaternion to, ref float pitchRad, ref float hdgRad)
        {
            float p, h, dist;
            if (!TryDecomposeOffset(to, ComposeDirection(from, pitchRad, hdgRad), out p, out h, out dist))
                return false;
            pitchRad = p;
            hdgRad = h;
            return true;
        }

        /// <summary>
        /// The frame stock reads next for camera mode <paramref name="mode"/> on an active vessel
        /// whose AUTO mode is <paramref name="autoModeForActive"/> (decompiled 1.12.5
        /// <c>FlightCamera.LateUpdate</c>: FREE and AUTO-FREE read <c>SRF_NORTH</c>, ORBITAL and
        /// AUTO-ORBITAL read <c>OBT_ABS</c>, which <c>FlightGlobals.getFoR</c> returns as identity).
        /// </summary>
        internal static FarWatchCameraFrame ResolveFrame(FlightCamera.Modes mode, FlightCamera.Modes autoModeForActive)
        {
            if (mode == FlightCamera.Modes.AUTO)
                mode = autoModeForActive;
            switch (mode)
            {
                case FlightCamera.Modes.FREE: return FarWatchCameraFrame.SurfaceNorth;
                case FlightCamera.Modes.ORBITAL: return FarWatchCameraFrame.Absolute;
                default: return FarWatchCameraFrame.Unsupported;
            }
        }

        /// <summary>
        /// The AUTO mode stock's FlightCamera reads for the camera drone during a far watch
        /// (design-far-watch.md 7.7, owner ruling 2026-11-30: the far watch keeps the player's
        /// camera mode). Stock picks FREE (the surface-north frame) or ORBITAL (the world axes)
        /// from the drone's own orbit every frame, and the drone takes the watched ghost's state,
        /// so stock's pick flipped wherever the ghost's orbit changed kind and at every segment
        /// handoff, where the split rules cut. While a far watch runs and watches a ghost, the
        /// frame is held by watch camera mode (owner 2026-12-13: "for horizon the horizon is
        /// horizontal, for free the horizon is vertical"): HorizonLocked holds FREE (the ghost's
        /// local horizon, north along the body's axis), so stock keeps the player's angles
        /// relative to the ground; Free holds ORBITAL (fixed to the stars), except near the ground
        /// (<paramref name="freeNearGround"/>, <see cref="IsNearGroundForFree"/>), where stock
        /// itself refuses ORBITAL and Free holds FREE too. False leaves stock's own pick.
        /// </summary>
        internal static bool TryResolveHeldAutoMode(bool farWatchRunning, bool watchingGhost,
            bool vesselIsDrone, WatchCameraMode watchMode, bool freeNearGround, out FlightCamera.Modes held)
        {
            held = FlightCamera.Modes.AUTO;
            if (!farWatchRunning || !watchingGhost || !vesselIsDrone)
                return false;
            held = watchMode == WatchCameraMode.HorizonLocked || freeNearGround
                ? FlightCamera.Modes.FREE
                : FlightCamera.Modes.ORBITAL;
            return true;
        }

        /// <summary>Radar altitude below which stock's FlightCamera refuses ORBITAL (decompiled LateUpdate).</summary>
        internal const double FreeNearGroundEnterM = 2000.0;

        /// <summary>Radar altitude above which Free goes back to the star-fixed frame (hysteresis).</summary>
        internal const double FreeNearGroundLeaveM = 2500.0;

        /// <summary>
        /// Free near the ground (owner pick 2026-12-13, after the Fable review: like stock, the
        /// star-fixed frame is not used below 2 km, where it would show the ground sideways):
        /// true below <see cref="FreeNearGroundEnterM"/>, false above
        /// <see cref="FreeNearGroundLeaveM"/>, else (and for a non-finite altitude) unchanged.
        /// </summary>
        internal static bool IsNearGroundForFree(double radarAltitudeM, bool wasNearGround)
        {
            if (double.IsNaN(radarAltitudeM) || double.IsInfinity(radarAltitudeM))
                return wasNearGround;
            if (radarAltitudeM < FreeNearGroundEnterM)
                return true;
            if (radarAltitudeM > FreeNearGroundLeaveM)
                return false;
            return wasNearGround;
        }

        /// <summary>
        /// The height above the ground <see cref="IsNearGroundForFree"/> reads in a far watch.
        /// Stock's radar altitude of the drone is the live reading near the ground, but under very
        /// high warp the drone and the body are a tick apart and it swings by hundreds of km (V's
        /// Steam rewatch 2026-12-15, leaving Kerbin for Eve at 20,000x and up: -245 km, +120 km,
        /// -280 km on successive frames), so Free flipped frames every frame and the view with it.
        /// A ghost whose own recorded altitude clears the body's highest terrain by the leave
        /// height is not near the ground whatever the radar says.
        /// </summary>
        internal static double HeightForFree(double radarAltitudeM, double ghostAltitudeM, double maxTerrainM)
        {
            double clear = ghostAltitudeM - (maxTerrainM > 0.0 ? maxTerrainM : 0.0);
            return clear > FreeNearGroundLeaveM && !double.IsInfinity(clear) ? clear : radarAltitudeM;
        }

        /// <summary>
        /// The ghost's local horizon at <paramref name="pivotWorld"/>: up from the body's centre,
        /// north along the body's spin axis in the tangent plane, east = up x north. False when
        /// the pivot is at the centre or on the axis line.
        /// </summary>
        internal static bool TryHorizonBasis(Vector3 pivotWorld, Vector3 bodyWorld, Vector3 spinAxis,
            out Vector3 up, out Vector3 north, out Vector3 east)
        {
            up = pivotWorld - bodyWorld;
            north = Vector3.zero;
            east = Vector3.zero;
            float r = Length(up);
            if (!(r > 1e-3f) || float.IsInfinity(r))
                return false;
            up = up / r;
            Vector3 n = spinAxis - up * Vector3.Dot(spinAxis, up);
            float nl = Length(n);
            if (!(nl > 1e-6f))
                return false;
            north = n / nl;
            east = Vector3.Cross(up, north);
            return true;
        }

        /// <summary>A world direction in the horizon basis: x = east, y = up, z = north.</summary>
        internal static Vector3 ToHorizon(Vector3 worldDir, Vector3 up, Vector3 north, Vector3 east)
        {
            return new Vector3(Vector3.Dot(worldDir, east), Vector3.Dot(worldDir, up), Vector3.Dot(worldDir, north));
        }

        /// <summary>The inverse of <see cref="ToHorizon"/>.</summary>
        internal static Vector3 FromHorizon(Vector3 h, Vector3 up, Vector3 north, Vector3 east)
        {
            return east * h.x + up * h.y + north * h.z;
        }

        /// <summary>
        /// Where the camera sits relative to the ghost's horizon, in degrees: pitch above the
        /// horizon, heading clockwise from north (90 = east).
        /// </summary>
        internal static void HorizonAngles(Vector3 h, out float pitchDeg, out float hdgDeg)
        {
            float len = Length(h);
            if (!(len > 1e-6f))
            {
                pitchDeg = 0f;
                hdgDeg = 0f;
                return;
            }
            double y = Math.Max(-1.0, Math.Min(1.0, h.y / len));
            pitchDeg = (float)(Math.Asin(y) * 180.0 / Math.PI);
            hdgDeg = (float)(Math.Atan2(h.x, h.z) * 180.0 / Math.PI);
        }

        /// <summary>Elevation above the ghost's horizon of the first view a V press gives a watch camera mode.</summary>
        internal const float ToggleDefaultElevationDeg = 35f;

        /// <summary>
        /// The camera angles (stock's camPitch / camHdg in the held frame of the mode switched to:
        /// surface north for HorizonLocked, the stars for Free) a V press in a far watch gives
        /// that mode: the angles the player last had in it, else the given bearing at
        /// <see cref="ToggleDefaultElevationDeg"/> (the caller keeps the on-screen pitch for Free),
        /// so the ghost is seen from above with the body it orbits below it.
        /// </summary>
        internal static void ToggleTargetAngles(bool hasRemembered, float rememberedPitchRad, float rememberedHdgRad,
            float currentHdgRad, out float pitchRad, out float hdgRad)
        {
            if (hasRemembered && !float.IsNaN(rememberedPitchRad) && !float.IsInfinity(rememberedPitchRad)
                && !float.IsNaN(rememberedHdgRad) && !float.IsInfinity(rememberedHdgRad))
            {
                pitchRad = rememberedPitchRad;
                hdgRad = rememberedHdgRad;
                return;
            }
            pitchRad = (float)(ToggleDefaultElevationDeg * Math.PI / 180.0);
            hdgRad = float.IsNaN(currentHdgRad) || float.IsInfinity(currentHdgRad) ? 0f : currentHdgRad;
        }

        /// <summary>
        /// A pitch held to stock's own range (<c>FlightCamera.minPitch</c> / <c>maxPitch</c>, -54.4
        /// to 88.8 degrees): a view seen from below in one frame can lie outside it in another.
        /// </summary>
        internal static float ClampPitchRad(float pitchRad, float minPitchRad, float maxPitchRad)
        {
            if (pitchRad < minPitchRad) return minPitchRad;
            return pitchRad > maxPitchRad ? maxPitchRad : pitchRad;
        }

        /// <summary>
        /// The world direction from the pivot to the camera a mode change starts from. With the map
        /// open the camera is parked by stock and its offset is an old one, so the angles it holds
        /// in the frame of the mode it leaves give the view.
        /// </summary>
        internal static Vector3 ViewBeforeModeChange(bool mapOpen, Vector3 lastOffset, Quaternion heldFrame,
            float heldPitchRad, float heldHdgRad)
        {
            return mapOpen ? ComposeDirection(heldFrame, heldPitchRad, heldHdgRad) : lastOffset;
        }

        /// <summary>
        /// The camera's offset from its pivot, no longer than the distance the camera is set to.
        /// Stock parks the flight camera at its maximum distance while the map is open and eases it
        /// back in over the first second in flight view (FlightCamera.LateUpdate lerps the local
        /// position to <c>distance</c>), so a view read in that second is tens of km too far out,
        /// and a carry that wrote it as the new distance would keep it there.
        /// </summary>
        internal static Vector3 SettledOffset(Vector3 offset, float setDistance)
        {
            float length = offset.magnitude;
            if (!(setDistance > 0f) || !(length > setDistance))
                return offset;
            return offset * (setDistance / length);
        }

        /// <summary>
        /// After a switch to another ship: the drone's horizon and the ghost's count as one under
        /// this angle (a drone at its ghost is metres away; at a high warp it can trail by more).
        /// </summary>
        internal const float GhostSwitchFrameDeg = 0.5f;

        /// <summary>
        /// Degrees the held camera may turn from its last set point before the still check logs
        /// it (7.7): stock's own frame-to-frame float noise stays far under it.
        /// </summary>
        internal const float StillDriftDeg = 1f;

        /// <summary>
        /// The still check's test: a heading turn of more than <see cref="StillDriftDeg"/>, or the
        /// pitch lowered by more than that. A raised pitch alone is not drift: stock's
        /// <c>FlightCamera.UpdateCameraTransform</c> raises <c>camPitch</c> by itself to keep the
        /// camera above the terrain or the sea.
        /// </summary>
        internal static bool IsStillDrift(float dPitchDeg, float dHdgDeg)
        {
            if (float.IsNaN(dPitchDeg) || float.IsNaN(dHdgDeg))
                return false;
            return dPitchDeg < -StillDriftDeg || Math.Abs(dHdgDeg) > StillDriftDeg;
        }

        /// <summary>
        /// The still check's set point (7.7): no reference yet, the SOI turn, the hold's start
        /// carry, a mode ease under way (each of its frames writes the angles on purpose), the
        /// player's camera input this frame or the last (stock's camera applies a frame's mouse
        /// after this check reads it), a write Parsek made this frame or the last, or a new target or
        /// mode. Once an ease ends nothing of it is left: the next move with none of these is drift.
        /// </summary>
        internal static bool IsStillCheckSetPoint(bool refValid, bool soiTurn, bool holdStartCarry,
            bool modeEaseActive, bool playerInput, int frame, int setPointFrame, bool targetOrModeChanged)
        {
            return !refValid || soiTurn || holdStartCarry || modeEaseActive || playerInput
                || frame - setPointFrame <= 1
                || targetOrModeChanged;
        }

        /// <summary>A set point frame no frame is within one frame of: no grace left.</summary>
        internal const int NoSetPointFrame = -10;

        /// <summary>
        /// The set point frame after a mode ease stops. A stop for a turn something else wrote
        /// (<c>moved</c>) is not a set point: the ease marked the frame before as one, and the
        /// still check runs in the same frame right after the stop, so without this it would take
        /// the moved view as its new reference within the one-frame grace and never log the move.
        /// The grace is cleared, so the still check measures from the ease's last write (its
        /// reference from that frame) and logs the turn. A set point marked this very frame by
        /// another write stays one; every other stop keeps the grace (its cause is its own set
        /// point or ends the check).
        /// </summary>
        internal static int SetPointFrameAfterModeEaseStop(bool movedByOther, int setPointFrame, int frame)
        {
            if (movedByOther && setPointFrame < frame)
                return NoSetPointFrame;
            return setPointFrame;
        }

        /// <summary>Elevation above the ghost's horizon the camera turns to when the ghost enters a new SOI.</summary>
        internal const float SoiSwingElevationDeg = 70f;

        /// <summary>Real seconds the SOI turn takes.</summary>
        internal const float SoiSwingSeconds = 2f;

        /// <summary>
        /// A unit horizon direction (x = east, y = up, z = north) on the bearing of
        /// <paramref name="current"/> at <paramref name="elevationDeg"/> above the horizon; a
        /// camera straight above or below the ghost takes the south bearing.
        /// </summary>
        internal static Vector3 RaiseToElevation(Vector3 current, float elevationDeg)
        {
            float hx = current.x, hz = current.z;
            float hl = (float)Math.Sqrt(hx * hx + hz * hz);
            if (!(hl > 1e-4f) || float.IsInfinity(hl))
            {
                hx = 0f;
                hz = -1f;
                hl = 1f;
            }
            double e = elevationDeg * Math.PI / 180.0;
            float c = (float)Math.Cos(e), sn = (float)Math.Sin(e);
            return new Vector3(hx / hl * c, sn, hz / hl * c);
        }

        /// <summary>
        /// The view during the SOI turn at <paramref name="t"/> (0 = start, 1 = done), eased in
        /// and out: a unit direction on the great circle from <paramref name="from"/> to
        /// <paramref name="to"/>.
        /// </summary>
        internal static Vector3 SoiSwingDir(Vector3 from, Vector3 to, float t)
        {
            if (float.IsNaN(t) || t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            float eased = t * t * (3f - 2f * t);
            return SlerpUnit(from, to, eased);
        }

        /// <summary>Spherical interpolation between two directions, normalized (no Unity call).</summary>
        internal static Vector3 SlerpUnit(Vector3 a, Vector3 b, float t)
        {
            float la = Length(a), lb = Length(b);
            if (!(la > 1e-6f) || !(lb > 1e-6f))
                return lb > 1e-6f ? new Vector3(b.x / lb, b.y / lb, b.z / lb) : new Vector3(0f, 1f, 0f);
            Vector3 ua = new Vector3(a.x / la, a.y / la, a.z / la);
            Vector3 ub = new Vector3(b.x / lb, b.y / lb, b.z / lb);
            double dot = Math.Max(-1.0, Math.Min(1.0, Vector3.Dot(ua, ub)));
            double omega = Math.Acos(dot);
            double so = Math.Sin(omega);
            Vector3 r;
            if (so < 1e-5)
            {
                r = new Vector3(ua.x + (ub.x - ua.x) * t, ua.y + (ub.y - ua.y) * t, ua.z + (ub.z - ua.z) * t);
                if (Length(r) < 1e-6f)
                    return ub;
            }
            else
            {
                float wa = (float)(Math.Sin((1.0 - t) * omega) / so), wb = (float)(Math.Sin(t * omega) / so);
                r = new Vector3(ua.x * wa + ub.x * wb, ua.y * wa + ub.y * wb, ua.z * wa + ub.z * wb);
            }
            float lr = Length(r);
            return new Vector3(r.x / lr, r.y / lr, r.z / lr);
        }

        /// <summary>The angle between two directions in degrees (0 for a zero vector).</summary>
        internal static float AngleBetweenDeg(Vector3 a, Vector3 b)
        {
            float la = Length(a), lb = Length(b);
            if (!(la > 1e-6f) || !(lb > 1e-6f))
                return 0f;
            double c = Vector3.Dot(a, b) / (la * lb);
            c = Math.Max(-1.0, Math.Min(1.0, c));
            return (float)(Math.Acos(c) * 180.0 / Math.PI);
        }

        internal static string FrameToken(FarWatchCameraFrame f)
        {
            switch (f)
            {
                case FarWatchCameraFrame.SurfaceNorth: return "SRF_NORTH";
                case FarWatchCameraFrame.Absolute: return "OBT_ABS";
                default: return "unsupported";
            }
        }

        /// <summary>
        /// The carry's one Info line: <c>far watch camera carry: at=&lt;takeover|hand-back&gt;
        /// stockMode=&lt;m&gt; autoMode=&lt;m&gt; frame=&lt;f&gt; watchMode=&lt;Free|HorizonLocked&gt;
        /// beforePitchDeg=&lt;p&gt; beforeHdgDeg=&lt;h&gt; afterPitchDeg=&lt;p&gt; afterHdgDeg=&lt;h&gt;
        /// distM=&lt;d&gt; horizonPitchDeg=&lt;p&gt; horizonHdgDeg=&lt;h&gt; applied=&lt;bool&gt;</c>;
        /// before / after are stock's camPitch / camHdg in the frame each side read, the horizon
        /// pair is the carried view relative to the ghost.
        /// </summary>
        internal static string FormatCarryLine(string at, string stockMode, string autoMode, FarWatchCameraFrame frame,
            string watchMode, float beforePitchRad, float beforeHdgRad, float afterPitchRad, float afterHdgRad,
            float distance, float horizonPitchDeg, float horizonHdgDeg, bool applied)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            const float r2d = 57.29578f;
            return string.Format(ic,
                "far watch camera carry: at={0} stockMode={1} autoMode={2} frame={3} watchMode={4} "
                + "beforePitchDeg={5} beforeHdgDeg={6} afterPitchDeg={7} afterHdgDeg={8} distM={9} "
                + "horizonPitchDeg={10} horizonHdgDeg={11} applied={12}",
                at, stockMode, autoMode, FrameToken(frame), watchMode,
                (beforePitchRad * r2d).ToString("F1", ic), (beforeHdgRad * r2d).ToString("F1", ic),
                (afterPitchRad * r2d).ToString("F1", ic), (afterHdgRad * r2d).ToString("F1", ic),
                distance.ToString("F1", ic), horizonPitchDeg.ToString("F1", ic), horizonHdgDeg.ToString("F1", ic),
                applied ? "True" : "False");
        }

        /// <summary>
        /// The measured check a few frames after a carry: <c>far watch camera carry check:
        /// at=&lt;a&gt; frames=&lt;n&gt; horizonPitchDeg=&lt;p&gt; horizonHdgDeg=&lt;h&gt; distM=&lt;d&gt;
        /// deltaDeg=&lt;x&gt;</c>, delta being the angle between the carried horizon-relative view
        /// and the one the camera shows.
        /// </summary>
        internal static string FormatCheckLine(string at, int frames, float horizonPitchDeg, float horizonHdgDeg,
            float distance, float deltaDeg)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "far watch camera carry check: at={0} frames={1} horizonPitchDeg={2} horizonHdgDeg={3} distM={4} deltaDeg={5}",
                at, frames.ToString(ic), horizonPitchDeg.ToString("F1", ic), horizonHdgDeg.ToString("F1", ic),
                distance.ToString("F1", ic), deltaDeg.ToString("F2", ic));
        }

        /// <summary>
        /// <paramref name="q"/> (normalized here) applied to <paramref name="v"/>, managed math only,
        /// kept local so this pure type depends on no controller (the watch camera's quaternion
        /// helper uses the same formula; a test pins the two equal).
        /// </summary>
        internal static Vector3 Rotate(Quaternion q, Vector3 v)
        {
            double sq = (double)q.x * q.x + (double)q.y * q.y + (double)q.z * q.z + (double)q.w * q.w;
            if (!(sq > 1e-12) || double.IsInfinity(sq))
                return v;
            double inv = 1.0 / Math.Sqrt(sq);
            double x = q.x * inv, y = q.y * inv, z = q.z * inv, w = q.w * inv;
            double dot = x * v.x + y * v.y + z * v.z;
            double aa = x * x + y * y + z * z;
            double cx = y * v.z - z * v.y, cy = z * v.x - x * v.z, cz = x * v.y - y * v.x;
            return new Vector3(
                (float)(2.0 * dot * x + (w * w - aa) * v.x + 2.0 * w * cx),
                (float)(2.0 * dot * y + (w * w - aa) * v.y + 2.0 * w * cy),
                (float)(2.0 * dot * z + (w * w - aa) * v.z + 2.0 * w * cz));
        }

        private static float Length(Vector3 v)
        {
            return (float)Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);
        }
    }
}
