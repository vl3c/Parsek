using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// The look of stock's own dialogs for a window Parsek draws itself (multiplayer plan R4-09, owner
    /// ruling 2026-12-22): a <c>GUISkin</c> whose styles wear the sprites, fonts and colors of
    /// <c>HighLogic.UISkin</c>. Spacing, which a <c>UIStyle</c> does not have, stays as in
    /// <c>HighLogic.Skin</c>, stock's older skin of the same kind.
    ///
    /// <para>If a piece cannot be copied, the whole window wears <c>HighLogic.Skin</c>: half of each would
    /// look like neither.</para>
    ///
    /// <para>The switch is not in the skin: stock's dialogs take its box and its check mark from a prefab
    /// (decompiled KSP 1.12.5, <c>DialogGUIToggle.Create</c>), and so does this.</para>
    /// </summary>
    internal sealed class StockSkin
    {
        /// <summary>One style of the skin and where both sides keep it.</summary>
        internal sealed class StylePair
        {
            internal readonly string Name;
            internal readonly Func<UISkinDef, UIStyle> From;
            internal readonly Func<GUISkin, GUIStyle> To;
            /// <summary>Without its sprite the style would draw nothing.</summary>
            internal readonly bool NeedsSprite;

            internal StylePair(string name, bool needsSprite, Func<UISkinDef, UIStyle> from, Func<GUISkin, GUIStyle> to)
            {
                Name = name;
                NeedsSprite = needsSprite;
                From = from;
                To = to;
            }
        }

        internal static readonly IReadOnlyList<StylePair> Styles = Array.AsReadOnly(new[]
        {
            new StylePair("window", true, s => s.window, s => s.window),
            new StylePair("box", false, s => s.box, s => s.box),
            new StylePair("button", true, s => s.button, s => s.button),
            new StylePair("label", false, s => s.label, s => s.label),
            new StylePair("textField", false, s => s.textField, s => s.textField),
            new StylePair("verticalScrollbar", true, s => s.verticalScrollbar, s => s.verticalScrollbar),
            new StylePair("verticalScrollbarThumb", true, s => s.verticalScrollbarThumb, s => s.verticalScrollbarThumb),
        });

        private const string TogglePrefab = "UITogglePrefab";
        /// <summary>The switch's box, and how far its text stands from it.</summary>
        private const int ToggleSize = 18, ToggleGap = 5;
        internal const float ToggleHeight = 20f;

        // A Parsek window's title sits this much lower than the skin's own (ParsekUI.BuildOpaqueWindowStyleFromSource).
        private const int TitleSpaceAbove = 10, TitleSpaceBelow = 4;

        private readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();
        private readonly Dictionary<Sprite, Texture2D> copies = new Dictionary<Sprite, Texture2D>();

        internal GUISkin Skin { get; private set; }

        /// <summary>For the window call, which does not read the skin's own.</summary>
        internal GUIStyle Window => Skin.window;

        private StockSkin()
        {
        }

        /// <summary>Takes some 10 ms, so a window makes one at its first draw and keeps it. Only while drawing.</summary>
        internal static StockSkin Make()
        {
            var skin = new StockSkin();
            var clock = Stopwatch.StartNew();
            string problem = MissingPiece(HighLogic.UISkin);
            if (problem == null)
            {
                try
                {
                    skin.CopyStyles(HighLogic.UISkin);
                    skin.CopyToggle(HighLogic.UISkin.toggle);
                }
                catch (Exception ex)
                {
                    problem = ex.GetType().Name + " " + ex.Message;
                }
            }
            if (problem == null)
            {
                ParsekLog.Verbose("UI", string.Format(CultureInfo.InvariantCulture, "Stock look made: styles={0} pictures={1} ms={2:F1}",
                    Styles.Count + 1, skin.made.Count - 1, clock.Elapsed.TotalMilliseconds));
            }
            else
            {
                ParsekLog.Warn("UI", "Stock look not made, the older stock skin is used: " + problem);
                skin.Destroy();
                skin.Skin = HighLogic.Skin;
            }
            return skin;
        }

        /// <summary>The first style of <see cref="Styles"/> stock's skin has no picture for; null when it has them all.</summary>
        internal static string MissingPiece(UISkinDef from)
        {
            if (from == null)
                return "no skin";
            foreach (StylePair pair in Styles)
            {
                UIStyle style = pair.From(from);
                if (style == null)
                    return "no style " + pair.Name;
                // Not Unity's own null check, which the unit tests cannot run: a sprite of stock's skin is never destroyed.
                if (pair.NeedsSprite && ((object)style.normal == null || (object)style.normal.background == null))
                    return "no picture for " + pair.Name;
            }
            return from.toggle == null ? "no style toggle" : null;
        }

        /// <summary>
        /// Runs <paramref name="draw"/> under <paramref name="skin"/> and puts back what was there, on every way out.
        /// </summary>
        internal static void Under(GUISkin skin, Func<GUISkin> read, Action<GUISkin> write, Action draw)
        {
            GUISkin before = read();
            write(skin);
            try
            {
                draw();
            }
            finally
            {
                write(before);
            }
        }

        /// <summary>Frees the copied pictures. The skin is not to be drawn with after it.</summary>
        internal void Destroy()
        {
            foreach (UnityEngine.Object thing in made)
                UnityEngine.Object.Destroy(thing);
            made.Clear();
            copies.Clear();
            Skin = null;
        }

        private void CopyStyles(UISkinDef from)
        {
            Skin = UnityEngine.Object.Instantiate(HighLogic.Skin);
            made.Add(Skin);
            foreach (StylePair pair in Styles)
                Fill(pair.To(Skin), pair.From(from));
            RectOffset p = Skin.window.padding;
            Skin.window.padding = new RectOffset(p.left, p.right, p.top + TitleSpaceAbove, p.bottom + TitleSpaceBelow);
        }

        private void Fill(GUIStyle to, UIStyle from)
        {
            CopyText(to, from);
            Sprite sprite = from.normal != null ? from.normal.background : null;
            if (sprite == null)
                return;
            // Sprite.border is left, bottom, right, top; RectOffset is left, right, top, bottom.
            to.border = new RectOffset((int)sprite.border.x, (int)sprite.border.z, (int)sprite.border.w, (int)sprite.border.y);
            if (to == Skin.window)
            {
                // Parsek's windows let nothing through; stock's dialogs mostly have nothing behind them.
                Texture2D solid = CutOut(sprite, Mathf.RoundToInt(sprite.textureRect.width), Mathf.RoundToInt(sprite.textureRect.height));
                Color[] pixels = solid.GetPixels();
                MakeSolid(pixels, pixels[solid.height / 2 * solid.width + solid.width / 2].a);
                solid.SetPixels(pixels);
                solid.Apply(false, true);
                to.normal.background = to.focused.background = to.active.background = to.hover.background
                    = to.onNormal.background = to.onHover.background = to.onActive.background = to.onFocused.background = solid;
                return;
            }
            Texture2D normal = CopyOf(sprite);
            Texture2D hover = CopyOf(BackgroundOr(from.highlight, sprite));
            Texture2D pressed = CopyOf(BackgroundOr(from.active, sprite));
            to.normal.background = to.focused.background = normal;
            to.hover.background = hover;
            // A button that is one of a choice stays pressed in while it is the chosen one.
            to.active.background = to.onNormal.background = to.onHover.background = to.onActive.background
                = to.onFocused.background = pressed;
        }

        /// <summary>Makes what is as clear as the middle solid; a rounded corner stays as soft as it was. Pure.</summary>
        internal static void MakeSolid(Color[] pixels, float middleAlpha)
        {
            for (int i = 0; i < pixels.Length; i++)
                pixels[i].a = middleAlpha <= 0f ? 1f : Mathf.Min(1f, pixels[i].a / middleAlpha);
        }

        private static Sprite BackgroundOr(UIStyleState state, Sprite otherwise)
        {
            return state != null && state.background != null ? state.background : otherwise;
        }

        private static void CopyText(GUIStyle to, UIStyle from)
        {
            if (from.font != null)
                to.font = from.font;
            if (from.fontSize > 0)
                to.fontSize = from.fontSize;
            to.fontStyle = from.fontStyle;
            to.alignment = from.alignment;
            to.wordWrap = from.wordWrap;
            to.richText = false;
            if (from.normal == null)
                return;
            // Stock's dialogs change a control's picture under the mouse and never its text (decompiled KSP
            // 1.12.5, DialogGUIBase.SetUpTextObject); what the skin holds for the other states is black.
            to.normal.textColor = to.hover.textColor = to.active.textColor = to.focused.textColor
                = to.onNormal.textColor = to.onHover.textColor = to.onActive.textColor = to.onFocused.textColor
                    = from.normal.textColor;
        }

        private Texture2D CopyOf(Sprite sprite)
        {
            Texture2D copy;
            if (!copies.TryGetValue(sprite, out copy))
            {
                Rect at = sprite.textureRect;
                copies[sprite] = copy = CutOut(sprite, Mathf.RoundToInt(at.width), Mathf.RoundToInt(at.height));
                copy.Apply(false, true);
            }
            return copy;
        }

        /// <summary>
        /// A sprite's part of its atlas in a texture of its own, at the given size. The graphics card cuts
        /// it out: the processor cannot read stock's atlas.
        /// </summary>
        private Texture2D CutOut(Sprite sprite, int width, int height)
        {
            Rect at = sprite.textureRect;
            Texture atlas = sprite.texture;
            RenderTexture before = RenderTexture.active;
            RenderTexture cut = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            try
            {
                Graphics.Blit(atlas, cut, new Vector2(at.width / atlas.width, at.height / atlas.height),
                    new Vector2(at.x / atlas.width, at.y / atlas.height));
                RenderTexture.active = cut;
                Texture2D copy = NewTexture(width, height);
                copy.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                return copy;
            }
            finally
            {
                RenderTexture.active = before;
                RenderTexture.ReleaseTemporary(cut);
            }
        }

        private Texture2D NewTexture(int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            made.Add(texture);
            return texture;
        }

        /// <summary>
        /// The switch as one picture per state, with its box in the top left corner and clear pixels right
        /// and below: those are what the style stretches, so the box keeps its size and stays off the text.
        /// </summary>
        private void CopyToggle(UIStyle text)
        {
            Toggle toggle = UISkinManager.GetPrefab(TogglePrefab).GetComponent<Toggle>();
            var box = (Image)toggle.targetGraphic;
            var check = (Image)toggle.graphic;
            Color[] off = PixelsOf(box.sprite, box.color);
            Color[] over = PixelsOf(BackgroundOr(text.highlight, box.sprite), box.color);
            Color[] mark = PixelsOf(check.sprite, check.color);

            GUIStyle style = Skin.toggle;
            CopyText(style, text);
            style.border = new RectOffset(ToggleSize, 1, ToggleSize, 1);
            style.padding = new RectOffset(ToggleSize + ToggleGap, 0, 0, 0);
            style.overflow = new RectOffset(0, 0, 0, 0);
            style.contentOffset = Vector2.zero;
            style.fixedWidth = 0f;
            style.fixedHeight = ToggleHeight;
            style.alignment = TextAnchor.MiddleLeft;
            style.wordWrap = false;
            style.clipping = TextClipping.Clip;
            style.normal.background = style.focused.background = style.active.background = Picture(off);
            style.hover.background = Picture(over);
            style.onNormal.background = style.onFocused.background = style.onActive.background = Picture(Laid(mark, off));
            style.onHover.background = Picture(Laid(mark, over));
        }

        private Color[] PixelsOf(Sprite sprite, Color tint)
        {
            Color[] pixels = CutOut(sprite, ToggleSize, ToggleSize).GetPixels();
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] *= tint;
            return pixels;
        }

        private Texture2D Picture(Color[] box)
        {
            const int clear = 2;
            Texture2D picture = NewTexture(ToggleSize + clear, ToggleSize + clear);
            picture.SetPixels(new Color[(ToggleSize + clear) * (ToggleSize + clear)]);
            // A texture's first row is its lowest.
            picture.SetPixels(0, clear, ToggleSize, ToggleSize, box);
            picture.Apply(false, true);
            return picture;
        }

        /// <summary><paramref name="top"/> laid over <paramref name="under"/>. Pure.</summary>
        internal static Color[] Laid(Color[] top, Color[] under)
        {
            var laid = new Color[under.Length];
            for (int i = 0; i < laid.Length; i++)
            {
                float a = top[i].a, rest = under[i].a * (1f - a), all = a + rest;
                laid[i] = all <= 0f ? default(Color) : new Color(
                    (top[i].r * a + under[i].r * rest) / all,
                    (top[i].g * a + under[i].g * rest) / all,
                    (top[i].b * a + under[i].b * rest) / all, all);
            }
            return laid;
        }
    }
}
