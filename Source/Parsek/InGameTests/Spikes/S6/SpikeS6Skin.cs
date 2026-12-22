using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only. Step (g): can a window of Parsek's own kind (IMGUI) wear the look of
    // stock's newer dialogs? Copies the sprites of a UISkinDef into textures of their own and
    // fills a GUISkin with them, then draws today's skin and the copy beside a stock dialog.
    internal sealed class SpikeS6Skin : MonoBehaviour
    {
        internal static GUISkin Copy;
        internal static readonly List<string> Rows = new List<string>();
        internal static long TextureBytes;
        internal static double Milliseconds;
        private static readonly Dictionary<Sprite, Texture2D> made = new Dictionary<Sprite, Texture2D>();
        internal static float Scale = 1f;
        private bool toggled = true;
        private string text = "Mun or Bust";
        private Vector2 scroll;

        internal static void Build(UISkinDef from)
        {
            var clock = Stopwatch.StartNew();
            Copy = Instantiate(HighLogic.Skin);
            Fill(Copy.window, from.window);
            Fill(Copy.box, from.box);
            Fill(Copy.button, from.button);
            Fill(Copy.toggle, from.toggle);
            Fill(Copy.label, from.label);
            Fill(Copy.textField, from.textField);
            Fill(Copy.textArea, from.textArea);
            Fill(Copy.scrollView, from.scrollView);
            Fill(Copy.verticalScrollbar, from.verticalScrollbar);
            Fill(Copy.verticalScrollbarThumb, from.verticalScrollbarThumb);
            Fill(Copy.horizontalSlider, from.horizontalSlider);
            Fill(Copy.horizontalSliderThumb, from.horizontalSliderThumb);
            Milliseconds = clock.Elapsed.TotalMilliseconds;
        }

        internal static void Clear()
        {
            foreach (Texture2D t in made.Values) Destroy(t);
            made.Clear();
            Rows.Clear();
            TextureBytes = 0;
            if (Copy != null) Destroy(Copy);
            Copy = null;
        }

        private static void Fill(GUIStyle to, UIStyle from)
        {
            if (from == null) { Rows.Add(to.name + ",missing"); return; }
            // A UIStyle carries no padding and no margin (decompiled): those stay the old skin's.
            State(to.name, "normal", to.normal, to.onNormal, from.normal);
            State(to.name, "highlight", to.hover, to.onHover, from.highlight);
            State(to.name, "active", to.active, to.onActive, from.active);
            State(to.name, "focused", to.focused, to.onFocused, from.normal);
            Sprite s = from.normal?.background;
            // Sprite.border is left, bottom, right, top; RectOffset is left, right, top, bottom.
            if (s != null) to.border = new RectOffset((int)s.border.x, (int)s.border.z, (int)s.border.w, (int)s.border.y);
            if (from.font != null) to.font = from.font;
            if (from.fontSize > 0) to.fontSize = from.fontSize;
            to.fontStyle = from.fontStyle;
            to.alignment = from.alignment;
            to.wordWrap = from.wordWrap;
            to.richText = from.richText;
        }

        private static void State(string style, string name, GUIStyleState a, GUIStyleState b, UIStyleState from)
        {
            if (from == null) return;
            a.textColor = b.textColor = from.textColor;
            Texture2D copy = CopyOf(from.background);
            a.background = b.background = copy;
            Sprite s = from.background;
            Rows.Add(SpikeCsv.FormatRow(style, name, s?.name, s == null ? "" : s.textureRect.ToString(), s == null ? "" : s.border.ToString(),
                s != null && s.packed, s != null && s.texture.isReadable, ColorUtility.ToHtmlStringRGBA(from.textColor)));
        }

        private static Texture2D CopyOf(Sprite s)
        {
            if (s == null) return null;
            Texture2D done;
            if (made.TryGetValue(s, out done)) return done;
            Rect r = s.textureRect;
            int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
            // Stock's atlas is not readable by the processor, so the graphics card draws the cut-out.
            RenderTexture before = RenderTexture.active;
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(s.texture, rt, new Vector2(r.width / s.texture.width, r.height / s.texture.height),
                new Vector2(r.x / s.texture.width, r.y / s.texture.height));
            RenderTexture.active = rt;
            var copy = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "ParsekSpikeSkin_" + s.name };
            copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            copy.Apply(false, true);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            TextureBytes += 4L * w * h;
            made[s] = copy;
            return copy;
        }

        void OnGUI()
        {
            if (Copy == null) return;
            Matrix4x4 before = GUI.matrix;
            GUISkin skin = GUI.skin;
            GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1f));
            Draw(HighLogic.Skin, new Rect(12f, 60f, 260f, 300f), "Parsek today");
            Draw(Copy, new Rect(284f, 60f, 260f, 300f), "Stock look, copied");
            GUI.matrix = before;
            GUI.skin = skin;
        }

        // A GUI.Box in the window's style, not a GUILayout window: it is only looked at.
        private void Draw(GUISkin skin, Rect at, string title)
        {
            GUI.skin = skin;
            GUI.Box(at, title, skin.window);
            GUILayout.BeginArea(new Rect(at.x + 10f, at.y + 34f, at.width - 20f, at.height - 44f));
            GUILayout.Label("A line of ordinary text.");
            GUILayout.Button("Normal");
            // The mouse cannot be held over these, so each state is drawn as if it were the normal one.
            GUILayout.Label("Hovered", As(skin.button, skin.button.hover), GUILayout.ExpandWidth(true));
            GUILayout.Label("Pressed", As(skin.button, skin.button.active), GUILayout.ExpandWidth(true));
            toggled = GUILayout.Toggle(toggled, "A switch");
            text = GUILayout.TextField(text);
            GUILayout.HorizontalSlider(0.4f, 0f, 1f);
            scroll = GUILayout.BeginScrollView(scroll, false, true);
            for (int i = 1; i <= 6; i++) GUILayout.Label("Row " + i);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private static GUIStyle As(GUIStyle style, GUIStyleState state)
        {
            var s = new GUIStyle(style);
            s.normal.background = state.background;
            s.normal.textColor = state.textColor;
            return s;
        }
    }
}
