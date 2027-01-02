using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Parsek.TestCommands
{
    /// <summary>
    /// <c>CaptureScreenshot side=</c>: one picture of the watched replay, or of the flown ship when
    /// nothing is watched, from a place given in the subject's own axes and with the subject upright,
    /// so a live picture and its replay's can be laid side by side whatever way the ship has turned.
    /// The scene's own cameras draw it into a texture, so no window of the game or of a mod is in it.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private const float PortraitFieldOfView = 50f;
        private const float PortraitNearClip = 0.1f;
        // The night side of an orbit leaves the subject black; weak enough to keep the sun's shadows.
        private const float PortraitFillLight = 0.5f;

        private IEnumerator CapturePortrait(string path, string label, float side, float above, float distance)
        {
            // After the frame's ghosts and ships are in place, and outside Unity's own rendering.
            yield return new WaitForEndOfFrame();
            try
            {
                DrawPortrait(path, label, side, above, distance);
            }
            catch (Exception ex)
            {
                // No file follows, so the verb ends ERROR screenshot-not-written.
                ParsekLog.Error(Tag, $"capturescreenshot portrait threw label={label}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void DrawPortrait(string path, string label, float side, float above, float distance)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            bool watched = flight != null
                && flight.TryGetWatchedGhostRootPoseForFarWatch(out Vector3d _, out Quaternion _);
            Vector3 subject;
            Quaternion axes;
            if (watched)
            {
                flight.TryGetWatchedGhostRootPoseForFarWatch(out Vector3d at, out axes);
                subject = at;
            }
            else if (active != null)
            {
                subject = active.transform.position;
                axes = active.transform.rotation;
            }
            else
            {
                ParsekLog.Error(Tag, $"capturescreenshot portrait has no subject label={label}");
                return;
            }

            TestCommandCaptureScreenshot.PortraitDirection(side, above, out float x, out float y, out float z);
            Vector3 from = subject + axes * new Vector3(x, y, z) * distance;
            Quaternion look = Quaternion.LookRotation(subject - from, axes * Vector3.up);

            int width = Screen.width, height = Screen.height;
            var rig = new WatchMountedCameraRig();
            RenderTexture activeBefore = RenderTexture.active;
            RenderTexture drawn = null, resolved = null;
            Texture2D readback = null;
            GameObject fill = null;
            int cameras = 0;
            try
            {
                if (!rig.Apply(from, look, PortraitFieldOfView, PortraitNearClip))
                {
                    ParsekLog.Error(Tag, $"capturescreenshot portrait has no camera label={label}");
                    return;
                }
                fill = new GameObject("ParsekPortraitFill");
                fill.transform.rotation = look;
                Light light = fill.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = PortraitFillLight;
                light.shadows = LightShadows.None;

                drawn = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                resolved = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
                RenderTexture.active = drawn;
                GL.Clear(true, true, Color.black);
                foreach (Camera camera in PortraitCameras())
                {
                    RenderTexture targetBefore = camera.targetTexture;
                    camera.targetTexture = drawn;
                    try { camera.Render(); }
                    finally { camera.targetTexture = targetBefore; }
                    cameras++;
                }
                Graphics.Blit(drawn, resolved);
                RenderTexture.active = resolved;
                readback = new Texture2D(width, height, TextureFormat.RGBA32, false);
                readback.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                File.WriteAllBytes(path, PartParityPng.EncodeRgba(width, height, TopDownOpaque(readback.GetPixels32(), width, height)));
            }
            finally
            {
                rig.Restore();
                RenderTexture.active = activeBefore;
                if (fill != null) DestroyImmediate(fill);
                if (readback != null) Destroy(readback);
                if (drawn != null) { drawn.Release(); Destroy(drawn); }
                if (resolved != null) { resolved.Release(); Destroy(resolved); }
            }
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag, $"capturescreenshot portrait label={label} subject={(watched ? "watched" : "flown")} "
                + $"index={(watched ? flight.WatchedRecordingIndex : -1).ToString(ic)} "
                + $"side={side.ToString("F0", ic)} above={above.ToString("F0", ic)} distance={distance.ToString("F1", ic)} "
                + $"cameras={cameras.ToString(ic)} ut={Planetarium.GetUniversalTime().ToString("F2", ic)}");
        }

        // The sky, the planets and the ships, in the order stock draws them.
        private static List<Camera> PortraitCameras()
        {
            var cameras = new List<Camera>();
            ScaledCamera scaled = ScaledCamera.Instance;
            if (scaled != null)
            {
                if (scaled.galaxyCamera != null) cameras.Add(scaled.galaxyCamera);
                if (scaled.cam != null) cameras.Add(scaled.cam);
            }
            foreach (Camera camera in FlightCamera.fetch.cameras)
                if (camera != null && camera.isActiveAndEnabled) cameras.Add(camera);
            cameras.Sort((a, b) => a.depth.CompareTo(b.depth));
            return cameras;
        }

        // ReadPixels rows are bottom-up and carry whatever alpha the shaders left.
        private static byte[] TopDownOpaque(Color32[] pixels, int width, int height)
        {
            var bytes = new byte[pixels.Length * 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    Color32 p = pixels[(height - 1 - y) * width + x];
                    int o = (y * width + x) * 4;
                    bytes[o] = p.r;
                    bytes[o + 1] = p.g;
                    bytes[o + 2] = p.b;
                    bytes[o + 3] = 255;
                }
            return bytes;
        }
    }
}
