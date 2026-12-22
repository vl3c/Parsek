using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using KSP.UI.Screens.Mapview;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// Read-only diagnostic for a small screen marker drawn over the watched ghost in the flight
    /// view (todo REWATCH-MARKER-OVER-KERBAL: a grey 19 x 20 px pentagon sat on the ghost of an
    /// EVA kerbal, and nothing in the log said what drew it). Every
    /// <see cref="ScreenMarkerProbeIntervalSeconds"/> of real time while a ghost is watched, also
    /// while paused, it lists the small UI graphics near the ghost's screen position or the
    /// screen centre (the watch camera's pivot is the ghost, so the two mostly coincide) with the
    /// object, sprite, owner and canvas of each. It reads uGUI's own registry of enabled
    /// graphics, so it covers stock and every mod and searches no scene; a marker on screen with
    /// <c>near=0</c> in the line is not uGUI (IMGUI or a mesh). It never changes what is drawn.
    /// </summary>
    internal partial class WatchModeController
    {
        internal const float ScreenMarkerProbeIntervalSeconds = 5f;
        /// <summary>A graphic larger than this on either side is a panel, not a marker.</summary>
        internal const float ScreenMarkerMaxSizePixels = 64f;
        /// <summary>How far a marker's rectangle may be from the point it is stuck to.</summary>
        internal const float ScreenMarkerReachPixels = 40f;
        private const int ScreenMarkerMaxListed = 6;

        private readonly Vector3[] screenMarkerCorners = new Vector3[4];
        private float screenMarkerNextProbeTime;

        /// <summary>
        /// PURE: is this screen rectangle a marker candidate: no side longer than
        /// <see cref="ScreenMarkerMaxSizePixels"/>, not empty, and within
        /// <see cref="ScreenMarkerReachPixels"/> of the point? False for a non-finite point.
        /// </summary>
        internal static bool IsScreenMarkerNear(
            float minX, float minY, float maxX, float maxY, float pointX, float pointY)
        {
            float width = maxX - minX;
            float height = maxY - minY;
            if (!(width > 0f) || !(height > 0f)
                || width > ScreenMarkerMaxSizePixels || height > ScreenMarkerMaxSizePixels)
                return false;
            float dx = Math.Max(Math.Max(minX - pointX, pointX - maxX), 0f);
            float dy = Math.Max(Math.Max(minY - pointY, pointY - maxY), 0f);
            return dx <= ScreenMarkerReachPixels && dy <= ScreenMarkerReachPixels;
        }

        /// <summary>PURE: one listed graphic.</summary>
        internal static string FormatScreenMarker(
            string type, string path, string sprite, string owner, string canvas,
            float minX, float minY, float maxX, float maxY, string color)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "[{0} path={1} sprite={2} owner={3} canvas={4} rect=({5:F0},{6:F0})-({7:F0},{8:F0}) color={9}]",
                type, path, sprite ?? "none", owner ?? "none", canvas, minX, minY, maxX, maxY, color);
        }

        /// <summary>PURE: the whole line.</summary>
        internal static string FormatScreenMarkerProbe(
            int recordingIndex, string ghostScreen, string centre, int graphics, int near,
            string listed, double elapsedMs)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Screen marker probe: watched=#{0} ghostScreen={1} centre={2} graphics={3} near={4} ms={5:F2} {6}",
                recordingIndex, ghostScreen, centre, graphics, near, elapsedMs,
                string.IsNullOrEmpty(listed) ? "none" : listed);
        }

        /// <summary>Once per LateUpdate, after the watch camera is driven.</summary>
        internal void SampleScreenMarkers()
        {
            if (watchedRecordingIndex < 0 || !ParsekLog.IsVerboseEnabled)
                return;
            SampleScreenMarkersCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SampleScreenMarkersCore()
        {
            float now = Time.realtimeSinceStartup;
            if (now < screenMarkerNextProbeTime)
                return;
            screenMarkerNextProbeTime = now + ScreenMarkerProbeIntervalSeconds;
            if (MapView.MapIsEnabled)
                return;
            Camera camera = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : null;
            Transform pivot = FindWatchedGhostState()?.cameraPivot;
            if (camera == null || pivot == null)
                return;

            // No public list of the canvases holding graphics; the registry's own dictionary
            // is read by name, and a missing field is logged as graphics=-1.
            var registry = typeof(GraphicRegistry)
                .GetField("m_Graphics", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(GraphicRegistry.instance) as IDictionary;
            long started = Stopwatch.GetTimestamp();
            Vector3 ghost = camera.WorldToScreenPoint(pivot.position);
            float centreX = Screen.width * 0.5f;
            float centreY = Screen.height * 0.5f;
            bool ghostInFront = ghost.z > 0f;
            int graphics = registry != null ? 0 : -1;
            int near = 0;
            var listed = new StringBuilder();
            if (registry != null)
            {
                foreach (object key in registry.Keys)
                {
                    var canvas = key as Canvas;
                    if (canvas == null || !canvas.enabled)
                        continue;
                    Canvas root = canvas.rootCanvas;
                    Camera uiCamera = root.renderMode == RenderMode.ScreenSpaceOverlay
                        ? null
                        : root.worldCamera;
                    IList<Graphic> list = GraphicRegistry.GetGraphicsForCanvas(canvas);
                    for (int i = 0; i < list.Count; i++)
                    {
                        Graphic graphic = list[i];
                        if (graphic == null)
                            continue;
                        graphics++;
                        if (graphic.color.a <= 0.02f || graphic.canvasRenderer.cull
                            || graphic.canvasRenderer.GetInheritedAlpha() <= 0.02f)
                            continue;
                        ReadScreenRect(graphic.rectTransform, uiCamera,
                            out float minX, out float minY, out float maxX, out float maxY);
                        if (!IsScreenMarkerNear(minX, minY, maxX, maxY, centreX, centreY)
                            && !(ghostInFront
                                && IsScreenMarkerNear(minX, minY, maxX, maxY, ghost.x, ghost.y)))
                            continue;
                        near++;
                        if (near > ScreenMarkerMaxListed)
                            continue;
                        if (listed.Length > 0)
                            listed.Append(' ');
                        listed.Append(DescribeScreenMarker(graphic, canvas, minX, minY, maxX, maxY));
                    }
                }
            }
            double elapsedMs = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            ParsekLog.Verbose("CameraFollow", FormatScreenMarkerProbe(
                watchedRecordingIndex, FormatVector3ForLogs(ghost),
                FormatVector3ForLogs(new Vector3(centreX, centreY, 0f)),
                graphics, near, listed.ToString(), elapsedMs));
        }

        private void ReadScreenRect(RectTransform rect, Camera uiCamera,
            out float minX, out float minY, out float maxX, out float maxY)
        {
            rect.GetWorldCorners(screenMarkerCorners);
            Vector2 a = RectTransformUtility.WorldToScreenPoint(uiCamera, screenMarkerCorners[0]);
            Vector2 b = RectTransformUtility.WorldToScreenPoint(uiCamera, screenMarkerCorners[2]);
            minX = Math.Min(a.x, b.x);
            maxX = Math.Max(a.x, b.x);
            minY = Math.Min(a.y, b.y);
            maxY = Math.Max(a.y, b.y);
        }

        private static string DescribeScreenMarker(Graphic graphic, Canvas canvas,
            float minX, float minY, float maxX, float maxY)
        {
            var image = graphic as Image;
            string sprite = image != null && image.sprite != null ? image.sprite.name : null;
            string path = graphic.name;
            Transform parent = graphic.transform.parent;
            for (int i = 0; i < 3 && parent != null; i++, parent = parent.parent)
                path = parent.name + "/" + path;

            string owner = null;
            VesselLabel label = graphic.GetComponentInParent<VesselLabel>();
            if (label != null)
            {
                Vessel v = label.vessel;
                owner = v == null
                    ? "vessel-label:null"
                    : "vessel-label:'" + v.vesselName + "' pid="
                        + v.persistentId.ToString(CultureInfo.InvariantCulture)
                        + " type=" + v.vesselType
                        + " active=" + (v == FlightGlobals.ActiveVessel)
                        + " ghost=" + GhostMapPresence.IsGhostMapVessel(v.persistentId);
            }
            else
            {
                MapNode node = graphic.GetComponentInParent<MapNode>();
                if (node != null)
                    owner = "map-node:'" + node.name + "'";
            }
            Color32 c = graphic.color;
            return FormatScreenMarker(graphic.GetType().Name, path, sprite, owner, canvas.name,
                minX, minY, maxX, maxY,
                string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}", c.r, c.g, c.b, c.a));
        }
    }
}
