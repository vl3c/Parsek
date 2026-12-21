using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The watch camera when the map closes (design-far-watch.md 7.7): the view the player had
    /// when the map opened, or the one a mode change, an SOI turn or a hand-over set meanwhile.
    /// Stock's exit (decompiled 1.12.5 MapView.exitMapView) keeps camPitch / camHdg, sets the zoom
    /// to 30 m, reads the AUTO mode again with no frame blend and parks the camera 150 km out, from
    /// where it glides back for about a second. The same angles read in another frame (Free
    /// crossing its near-ground line with the map open) point elsewhere, and any reader of the view
    /// on screen during the glide takes 150 km for the zoom. While the map is open FlightCamera.Distance
    /// is that parked 150 km, never a zoom anyone chose.
    /// </summary>
    internal partial class WatchModeController
    {
        /// <summary>The camera as the last frame with the map open left it.</summary>
        private struct MapOpenView
        {
            public bool Valid;
            public float PitchRad, HdgRad, Distance;
            public FlightCamera.Modes AutoMode;
            public Transform Target;
            public WatchCameraMode Mode;
        }

        private MapOpenView mapOpenView;
        // The view before the map, for the check some frames after it closed.
        private float viewBeforeMapPitch, viewBeforeMapHdg, viewBeforeMapDistance;
        private Transform viewBeforeMapTarget;
        private WatchCameraMode viewBeforeMapMode;
        private bool viewBeforeMapValid;
        private bool mapFrameFlipped;
        private bool mapAnglesWritten; // an ease, an SOI turn or a hand-over wrote them with the map open
        private bool mapPlayerTurned;
        private int framesSinceMapClosed = -1;

        // The zoom the flight view last had on a ship, for a watch started with the map open.
        private Vessel shipZoomVessel;
        private float shipZoom;

        /// <summary>
        /// End of LateUpdate, after every Parsek writer of the angles: the watch's view with the
        /// map open, the ship's zoom with it closed.
        /// </summary>
        internal void SampleMapOpenView()
        {
            mapOpenView.Valid = false;
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null)
                return;
            if (!ReadMapViewEnabledCore())
            {
                NoteShipZoom(cam);
                return;
            }
            if (!IsWatchingGhost)
                return;
            mapOpenView = new MapOpenView
            {
                Valid = true, PitchRad = cam.camPitch, HdgRad = cam.camHdg, Distance = cam.Distance, AutoMode = cam.autoMode,
                Target = cam.Target, Mode = currentCameraMode,
            };
        }

        private void NoteShipZoom(FlightCamera cam)
        {
            Vessel v = cam.targetMode == FlightCamera.TargetMode.Vessel ? cam.vesselTarget : null;
            if (v == null || CameraDrone.Is(v))
                return;
            shipZoomVessel = v;
            shipZoom = cam.Distance;
        }

        /// <summary>
        /// The zoom a watch gives back to <paramref name="ship"/> when it ends: the camera's, or
        /// with the map open the one from before the map, else the one stock's map exit sets.
        /// </summary>
        internal float ReadShipZoom(FlightCamera cam, Vessel ship, string context)
        {
            if (!ReadMapViewEnabledCore())
                return cam.Distance;
            bool known = ship != null && shipZoomVessel == ship && shipZoom > 0f;
            float zoom = known ? shipZoom : StockMapExitZoom(cam, ship);
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Ship camera zoom read with the map open: context={0} distance={1:F1} liveDistance={2:F1} from={3}",
                context, zoom, cam.Distance, known ? "before-map" : "stock-map-exit"));
            return zoom;
        }

        /// <summary>Stock's zoom after a map exit (MapView.exitMapView, FlightCamera.AdjustDistanceToFit).</summary>
        private static float StockMapExitZoom(FlightCamera cam, Vessel ship)
        {
            if (ship == null || ship.parts == null || ship.rootPart == null)
                return cam.startDistance;
            Vector3 size = ShipConstruction.CalculateCraftSize(ship.parts, ship.rootPart);
            return Math.Max(cam.startDistance, KSPCameraUtil.GetDistanceToFit(size, cam.FieldOfView)
                * cam.vesselSwitchBackoffFOVFactor + cam.vesselSwitchBackoffPadding);
        }

        /// <summary>
        /// The first map close of a watch that has had no flight view (started, or handed back,
        /// with the map open): the view the watch wrote with the map open is the one to show.
        /// </summary>
        private void TakeMapOpenViewAsFirst(FlightCamera cam)
        {
            bool sampled = mapOpenView.Valid;
            viewBeforeMapValid = true;
            viewBeforeMapPitch = (sampled ? mapOpenView.PitchRad : cam.camPitch) * Mathf.Rad2Deg;
            viewBeforeMapHdg = (sampled ? mapOpenView.HdgRad : cam.camHdg) * Mathf.Rad2Deg;
            viewBeforeMapDistance = FirstFlightViewZoom(sampled, mapOpenView.Distance, cam.maxDistance);
            viewBeforeMapTarget = cam.Target;
            viewBeforeMapMode = currentCameraMode;
        }

        /// <summary>Pure: the zoom the watch wrote with the map open, or the entry framing's when that is stock's parked distance.</summary>
        internal static float FirstFlightViewZoom(bool sampled, float mapOpenDistance, float parkedDistance)
        {
            return sampled && mapOpenDistance > 0f && mapOpenDistance < parkedDistance
                ? mapOpenDistance : WatchMode.EntryDistance;
        }

        /// <summary>
        /// A near watch started with the map open: the parked camera goes to the entry view at once,
        /// because a hand-over to or from the far watch carries the view from where the camera stands.
        /// </summary>
        private void PlaceEntryViewUnderMap()
        {
            FlightCamera cam = FlightCamera.fetch;
            if (cam == null || !ReadMapViewEnabledCore() || (host != null && host.IsFarWatchRunningForWatch))
                return;
            PlaceCameraAtItsDistance(cam, cam.camPitch, cam.camHdg);
        }

        /// <summary>The map opened: the last flight view is what closing it must show again.</summary>
        private void NoteViewBeforeMap(FlightCamera cam)
        {
            framesSinceMapClosed = -1;
            viewBeforeMapValid = cam != null && hasLastFlightViewCameraState;
            if (!viewBeforeMapValid)
                return;
            viewBeforeMapPitch = lastFlightViewCameraState.Pitch;
            viewBeforeMapHdg = lastFlightViewCameraState.Heading;
            viewBeforeMapDistance = lastFlightViewCameraState.Distance;
            viewBeforeMapTarget = cam.Target;
            viewBeforeMapMode = currentCameraMode;
        }

        /// <summary>
        /// The map closed, the zoom is back: the angles of the last frame with the map open go on
        /// the camera (carried into the new frame when stock's exit read another one), and the
        /// camera goes to its place at once instead of gliding in from 150 km.
        /// </summary>
        private void PlaceViewAfterMap(FlightCamera cam)
        {
            float stockPitch = cam.camPitch, stockHdg = cam.camHdg;
            float p, h;
            bool sampled = ChooseAnglesAfterMap(mapOpenView.Valid, mapOpenView.Target == cam.Target,
                mapOpenView.Mode == currentCameraMode, mapOpenView.PitchRad, mapOpenView.HdgRad, stockPitch, stockHdg, out p, out h);
            FlightCamera.Modes before = sampled ? mapOpenView.AutoMode : cam.autoMode;
            mapAnglesWritten = Math.Abs(p * Mathf.Rad2Deg - viewBeforeMapPitch) > 0.05f
                || Math.Abs(Mathf.DeltaAngle(h * Mathf.Rad2Deg, viewBeforeMapHdg)) > 0.05f;
            mapFrameFlipped = cam.mode == FlightCamera.Modes.AUTO && before != cam.autoMode;
            bool carried = mapFrameFlipped && TryReframeBetweenAutoModes(before, cam.autoMode, ref p, ref h);
            cam.camPitch = p;
            cam.camHdg = h;
            SetNearForLerpDone(cam);
            // The near hold's own carry is settled by this write, like the far watch's.
            nearFrameCarryPending = false;
            if (host != null)
                host.NoteViewPlacedAfterMapForWatch();
            PlaceCameraAtItsDistance(cam, p, h);
            mapOpenView.Valid = false;
            mapPlayerTurned = false;
            framesSinceMapClosed = 0;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch camera view placed after the map: rec=#{0} mode={1} pitch={2:F1} hdg={3:F1} distance={4:F1} stockPitch={5:F1} stockHdg={6:F1} autoMode={7}>{8} carried={9} from={10}",
                watchedRecordingIndex, currentCameraMode, p * Mathf.Rad2Deg, h * Mathf.Rad2Deg, cam.Distance,
                stockPitch * Mathf.Rad2Deg, stockHdg * Mathf.Rad2Deg, before, cam.autoMode, carried,
                sampled ? "map-open" : "camera"));
        }

        /// <summary>
        /// Pure: the angles of the last frame with the map open, unless the target or the mode
        /// changed since. Stock's own are only the fallback: a new AUTO mode at the exit starts its
        /// frame blend, which writes the angles back from the parked camera before the watch reads them.
        /// </summary>
        internal static bool ChooseAnglesAfterMap(bool valid, bool sameTarget, bool sameMode,
            float mapOpenPitch, float mapOpenHdg, float stockPitch, float stockHdg, out float pitchRad, out float hdgRad)
        {
            bool sampled = valid && sameTarget && sameMode;
            pitchRad = sampled ? mapOpenPitch : stockPitch;
            hdgRad = sampled ? mapOpenHdg : stockHdg;
            return sampled;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReframeBetweenAutoModes(FlightCamera.Modes from, FlightCamera.Modes to,
            ref float pitchRad, ref float hdgRad)
        {
            FarWatchCameraFrame a = FarWatchCameraCarry.ResolveFrame(FlightCamera.Modes.AUTO, from);
            FarWatchCameraFrame b = FarWatchCameraCarry.ResolveFrame(FlightCamera.Modes.AUTO, to);
            if (a == FarWatchCameraFrame.Unsupported || b == FarWatchCameraFrame.Unsupported)
                return false;
            return FarWatchCameraCarry.TryReframeAngles(ReadFrameRotation(a), ReadFrameRotation(b), ref pitchRad, ref hdgRad);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Quaternion ReadFrameRotation(FarWatchCameraFrame frame)
        {
            return FlightGlobals.GetFoR(frame == FarWatchCameraFrame.SurfaceNorth ? FoRModes.SRF_NORTH : FoRModes.OBT_ABS);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlaceCameraAtItsDistance(FlightCamera cam, float pitchRad, float hdgRad)
        {
            cam.SetDistanceImmediate(cam.Distance);
            FarWatchCameraFrame frame = FarWatchCameraCarry.ResolveFrame(cam.mode, cam.autoMode);
            if (frame == FarWatchCameraFrame.Unsupported)
                return;
            // Stock turns the pivot in its next LateUpdate; until then it keeps the turn it had
            // when the map opened, which this frame's readers of the view would take.
            WriteCameraPivotRotation(ReadFrameRotation(frame)
                * Quaternion.AngleAxis(hdgRad * Mathf.Rad2Deg, Vector3.up)
                * Quaternion.AngleAxis(pitchRad * Mathf.Rad2Deg, Vector3.right));
        }

        /// <summary>Some frames after the map closed: the view the camera holds against the one before the map.</summary>
        private void TickViewAfterMapCheck(FlightCamera cam, bool mapOn)
        {
            if (framesSinceMapClosed < 0)
                return;
            if (mapOn || cam == null)
            {
                framesSinceMapClosed = -1;
                return;
            }
            mapPlayerTurned |= WatchCameraInput.IsPlayerTurningOrZooming();
            if (framesSinceMapClosed++ < FarWatchCameraCarry.CheckDelayFrames)
                return;
            framesSinceMapClosed = -1;
            if (!viewBeforeMapValid)
                return;
            Transform pivot = cam.GetPivot();
            float at = pivot != null ? (cam.transform.position - pivot.position).magnitude : float.NaN;
            string changed = MapViewChangeToken(viewBeforeMapMode != currentCameraMode, viewBeforeMapTarget != cam.Target,
                mapFrameFlipped, mapAnglesWritten, mapPlayerTurned);
            ParsekLog.Info("CameraFollow", FormatViewAfterMapLine(watchedRecordingIndex, currentCameraMode,
                viewBeforeMapPitch, viewBeforeMapHdg, viewBeforeMapDistance,
                cam.camPitch * Mathf.Rad2Deg, cam.camHdg * Mathf.Rad2Deg, cam.Distance, at, changed));
        }

        /// <summary>Pure: what may have changed the view between the map opening and the check, else "none".</summary>
        internal static string MapViewChangeToken(bool mode, bool target, bool frame, bool angles, bool player)
        {
            if (mode) return "mode";
            if (target) return "target";
            if (frame) return "frame";
            if (angles) return "angles";
            return player ? "player" : "none";
        }

        /// <summary>Pure: the view before the map and some frames after it (degrees, metres), and the angle between the two.</summary>
        internal static string FormatViewAfterMapLine(int recordingIndex, WatchCameraMode mode,
            float pitchBefore, float hdgBefore, float distanceBefore,
            float pitchAfter, float hdgAfter, float distanceAfter, float cameraAt, string changed)
        {
            const float rad = (float)(Math.PI / 180.0);
            float turn = FarWatchCameraCarry.AngleBetweenDeg(
                FarWatchCameraCarry.ComposeDirection(Quaternion.identity, pitchBefore * rad, hdgBefore * rad),
                FarWatchCameraCarry.ComposeDirection(Quaternion.identity, pitchAfter * rad, hdgAfter * rad));
            return string.Format(CultureInfo.InvariantCulture,
                "Watch camera view after the map: rec=#{0} mode={1} pitch={2:F1}>{3:F1} hdg={4:F1}>{5:F1} distance={6:F1}>{7:F1} turnDeg={8:F1} cameraAt={9:F1} changed={10}",
                recordingIndex, mode, pitchBefore, pitchAfter, hdgBefore, hdgAfter, distanceBefore, distanceAfter,
                turn, cameraAt, changed);
        }
    }
}
