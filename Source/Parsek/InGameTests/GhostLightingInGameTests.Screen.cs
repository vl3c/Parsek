using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Parsek.InGameTests
{
    public partial class GhostLightingInGameTests
    {
        private const int ScreenSettleFrames = 12;

        /// <summary>
        /// The frame as the player sees it: the game's own final image (every camera, mod effect
        /// and post process: TUFX exposure, Scatterer, Deferred), captured once with only the
        /// real vessel drawn and once with only the ghost drawn on the very same pose, each after
        /// a dozen frames so temporal effects (TAA, eye adaptation) settle. The silhouette both
        /// are read over comes from one forward render of the real vessel through a copy of the
        /// flight camera.
        /// </summary>
        private static IEnumerator MeasureScreen(Vessel v, GameObject ghostRoot, PhaseResult r)
        {
            Camera main = FlightCamera.fetch != null ? FlightCamera.fetch.mainCamera : Camera.main;
            if (main == null) { r.ScreenError = "no flight camera"; yield break; }
            var realAll = new List<Renderer>();
            foreach (Part p in v.parts)
                if (p != null) realAll.AddRange(p.GetComponentsInChildren<Renderer>(false));
            ghostRoot.SetActive(true);
            ghostRoot.transform.SetPositionAndRotation(v.transform.position, v.transform.rotation);
            List<Renderer> realSurface = VisibleMeshRenderers(realAll);
            var ghostAll = new List<Renderer>(ghostRoot.GetComponentsInChildren<Renderer>(false));
            var saved = new Dictionary<Renderer, bool>();
            foreach (Renderer x in realAll) if (x != null && !saved.ContainsKey(x)) saved[x] = x.forceRenderingOff;
            foreach (Renderer x in ghostAll) if (x != null && !saved.ContainsKey(x)) saved[x] = x.forceRenderingOff;
            byte[] maskBlack = null, maskWhite = null, shotReal = null, shotGhost = null, shotEmpty = null;
            int w = 0, h = 0;
            // The stock HUD (navball, altimeter) and mod popups must not sit over the vessel.
            GameEvents.onHideUI.Fire();
            try
            {
                // Real only.
                foreach (Renderer x in ghostAll) if (x != null) x.forceRenderingOff = true;
                for (int i = 0; i < ScreenSettleFrames; i++)
                {
                    yield return null;
                    if (v == null || ghostRoot == null) { r.ScreenError = "vessel or ghost lost"; yield break; }
                    ghostRoot.transform.SetPositionAndRotation(v.transform.position, v.transform.rotation);
                }
                yield return new WaitForEndOfFrame();
                shotReal = CaptureScreen(out w, out h);
                RenderMask(main, realSurface, w, h, out maskBlack, out maskWhite);

                // Ghost only, same pose.
                foreach (Renderer x in realAll) if (x != null) x.forceRenderingOff = true;
                foreach (Renderer x in ghostAll) if (x != null) x.forceRenderingOff = saved[x];
                for (int i = 0; i < ScreenSettleFrames; i++)
                {
                    yield return null;
                    if (v == null || ghostRoot == null) { r.ScreenError = "vessel or ghost lost"; yield break; }
                    ghostRoot.transform.SetPositionAndRotation(v.transform.position, v.transform.rotation);
                }
                yield return new WaitForEndOfFrame();
                shotGhost = CaptureScreen(out int w2, out int h2);
                if (w2 != w || h2 != h) { r.ScreenError = "screen size changed"; yield break; }

                // Neither: what is behind the silhouette, to prove the vessel is what was read.
                foreach (Renderer x in ghostAll) if (x != null) x.forceRenderingOff = true;
                for (int i = 0; i < ScreenSettleFrames; i++) yield return null;
                yield return new WaitForEndOfFrame();
                shotEmpty = CaptureScreen(out int w3, out int h3);
                if (w3 != w || h3 != h) { r.ScreenError = "screen size changed"; yield break; }
            }
            finally
            {
                foreach (var kv in saved) if (kv.Key != null) kv.Key.forceRenderingOff = kv.Value;
                if (ghostRoot != null) ghostRoot.SetActive(false);
                GameEvents.onShowUI.Fire();
            }
            bool okReal = GhostLightingMath.TryMeasureMasked(maskBlack, maskWhite, shotReal, out int covered, out r.ScreenReal);
            bool okGhost = GhostLightingMath.TryMeasureMasked(maskBlack, maskWhite, shotGhost, out _, out r.ScreenGhost);
            GhostLightingMath.TryMeasureMasked(maskBlack, maskWhite, shotEmpty, out _, out double emptyLuma);
            r.ScreenCovered = covered;
            r.ScreenMeasured = okReal && okGhost;
            if (!r.ScreenMeasured && r.ScreenError == null)
                r.ScreenError = "too few silhouette pixels on screen (" + covered.ToString(Ic) + ")";
            else if (r.ScreenMeasured && !GhostLightingMath.SilhouetteVisible(r.ScreenReal, emptyLuma))
            {
                // The silhouette reads the same with the vessel gone: something else (a popup,
                // the HUD) covers it, so the frame says nothing about the vessel.
                r.ScreenMeasured = false;
                r.ScreenError = "silhouette covered on screen (empty=" + emptyLuma.ToString("F1", Ic) + ")";
            }
            ParsekLog.Info(Tag, $"screen measure phase={r.Phase} size={w.ToString(Ic)}x{h.ToString(Ic)} silhouettePx={covered.ToString(Ic)} " +
                $"real={r.ScreenReal.ToString("F2", Ic)} ghost={r.ScreenGhost.ToString("F2", Ic)} " +
                $"empty={emptyLuma.ToString("F2", Ic)} camera={main.name} " +
                $"path={main.actualRenderingPath} hdr={main.allowHDR}");
            WritePngSized("ghostlight-" + r.Phase + "-screen-real.png", w, h, shotReal);
            WritePngSized("ghostlight-" + r.Phase + "-screen-ghost.png", w, h, shotGhost);
            WritePngSized("ghostlight-" + r.Phase + "-screen-empty.png", w, h, shotEmpty);
        }

        private static byte[] CaptureScreen(out int w, out int h)
        {
            Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
            try
            {
                w = tex.width;
                h = tex.height;
                return TopDownRgba(tex.GetPixels32(), w, h);
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }
        }

        private static byte[] TopDownRgba(Color32[] px, int w, int h)
        {
            var bytes = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                int src = (h - 1 - y) * w;
                for (int x = 0; x < w; x++)
                {
                    Color32 p = px[src + x];
                    int o = (y * w + x) * 4;
                    bytes[o] = p.r; bytes[o + 1] = p.g; bytes[o + 2] = p.b; bytes[o + 3] = 255;
                }
            }
            return bytes;
        }

        /// <summary>The real vessel's silhouette through a copy of the flight camera, over black
        /// and over white, at the screen's size. Every other layer-0 renderer is held off for
        /// the two renders.</summary>
        private static void RenderMask(Camera main, List<Renderer> show, int w, int h,
            out byte[] overBlack, out byte[] overWhite)
        {
            overBlack = overWhite = null;
            GameObject go = null;
            RenderTexture rt = null;
            Texture2D readback = null;
            RenderTexture activeBefore = RenderTexture.active;
            var others = new List<Renderer>();
            try
            {
                go = new GameObject("ParsekGhostLightingMaskCamera");
                Camera cam = go.AddComponent<Camera>();
                cam.CopyFrom(main);
                cam.enabled = false;
                cam.renderingPath = RenderingPath.Forward;
                cam.allowHDR = false;
                cam.allowMSAA = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.cullingMask = 1;
                rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
                rt.Create();
                readback = new Texture2D(w, h, TextureFormat.RGBA32, false);
                cam.targetTexture = rt;
                var showSet = new HashSet<Renderer>(show);
                foreach (Renderer x in UnityEngine.Object.FindObjectsOfType<Renderer>())
                {
                    if (x == null || showSet.Contains(x) || x.forceRenderingOff || x.gameObject.layer != 0) continue;
                    x.forceRenderingOff = true;
                    others.Add(x);
                }
                for (int pass = 0; pass < 2; pass++)
                {
                    cam.backgroundColor = pass == 0 ? new Color(0f, 0f, 0f, 0f) : new Color(1f, 1f, 1f, 0f);
                    cam.Render();
                    RenderTexture.active = rt;
                    readback.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                    byte[] bytes = TopDownRgba(readback.GetPixels32(), w, h);
                    if (pass == 0) overBlack = bytes; else overWhite = bytes;
                }
            }
            finally
            {
                foreach (Renderer x in others) if (x != null) x.forceRenderingOff = false;
                RenderTexture.active = activeBefore;
                if (go != null) UnityEngine.Object.Destroy(go);
                if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); }
                if (readback != null) UnityEngine.Object.Destroy(readback);
            }
        }

        private static void WritePngSized(string name, int w, int h, byte[] rgba)
        {
            if (rgba == null) return;
            try
            {
                string dir = Path.Combine(KSPUtil.ApplicationRootPath ?? string.Empty, "Screenshots");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                FileIOUtils.SafeWriteBytes(Parsek.TestCommands.PartParityPng.EncodeRgba(w, h, rgba),
                    Path.Combine(dir, name), Tag);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "png " + name + ": write failed " + ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
