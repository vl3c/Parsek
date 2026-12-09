using System;
using System.Collections;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Adds a hover tooltip to the stock funds and science currency widgets explaining how
    /// Parsek's committed-future reservation produces the displayed value: the bar already
    /// shows Available = Total - Reserved, and the tooltip surfaces the Total and Reserved
    /// components.
    ///
    /// Hover is detected by a screen-space rectangle test in <see cref="OnGUI"/> against each
    /// widget's world rect, NOT via UGUI pointer handlers. The stock funds widget renders its
    /// digits through a rotating 3D <c>KSP.UI.Screens.Tumbler</c> (an odometer reel whose
    /// transform is rotated about X), which tilts the digit RectTransforms out of the screen
    /// plane and breaks UGUI raycasting there - a raycast-target overlay never received pointer
    /// events on funds while flat science text worked. A screen-rect test sidesteps canvas mode,
    /// sorting, masks, CanvasGroups, and the tumbler rotation entirely.
    ///
    /// Reputation is intentionally NOT decorated: it is never reserved
    /// (<c>KspStatePatcher.PatchReputation</c> writes the true running value), so its tooltip
    /// would always read "Reserved: 0". See docs/dev/research/reputation-reservation-not-warranted.md.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.EveryScene, false)]
    internal sealed class CurrencyReservationOverlay : MonoBehaviour
    {
        private const string Tag = "CurrencyOverlay";
        private const float TooltipWidth = 147f; // 2/3 of the original 220px width
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly Vector3[] CornerBuf = new Vector3[4];

        // Stock's AddonLoader starts an EveryScene addon once per startup phase it runs, and
        // the editor runs several (three instances measured in ZF-1's VAB visit), so only the
        // first live controller of a scene draws; the rest stay idle.
        private static CurrencyReservationOverlay activeInstance;

        private bool active;
        private GameScenes activeScene;
        private RectTransform fundsRect;
        private RectTransform scienceRect;
        private GUIStyle style;
        // The opaque box (Parsek's window background, owner request 2026-12-09), built once
        // per scene and rebuilt when a background texture is gone; `style` is the stock box
        // fallback while the skin is not ready.
        private GUIStyle opaqueStyle;
        private GameScenes opaqueStyleScene;

        /// <summary>What the tooltip draws with this frame.</summary>
        internal enum TooltipStyleChoice
        {
            /// <summary>The cached opaque box, still valid.</summary>
            UseOpaque,
            /// <summary>Build (or rebuild) the opaque box from the skin.</summary>
            BuildOpaque,
            /// <summary>The skin is not ready: the stock box, as before.</summary>
            Fallback,
        }

        private void Start()
        {
            GameScenes scene = HighLogic.LoadedScene;
            if (!ShowsCurrencyTooltipInScene(scene))
            {
                ParsekLog.Verbose(Tag, $"CurrencyOverlay: scene={scene} has no currency bar - controller idle");
                return;
            }
            // S9 game-mode gate: no reservation tooltips in a mission / scenario game.
            if (ParsekGameModeGate.CheckInert("CurrencyReservationOverlay.Start"))
                return;

            CurrencyReservationOverlay other = activeInstance;
            bool otherActive = other != null && other != this && other.active;
            if (IsDuplicateController(otherActive, otherActive ? other.activeScene : scene, scene))
            {
                ParsekLog.Info(Tag,
                    $"CurrencyOverlay: another controller is already active for scene={scene} - this one stays idle");
                return;
            }

            active = true;
            activeScene = scene;
            activeInstance = this;
            ParsekLog.Info(Tag, $"CurrencyOverlay: initialised for scene={scene} - starting widget refresh loop");
            StartCoroutine(RefreshLoop());
        }

        /// <summary>
        /// Pure: the scenes whose stock currency bar gets the reservation tooltip. The EDITOR
        /// is where funds are spent and its funds number already has the reserve taken off
        /// (owner ruling 2026-10-24, RESERVATION-OVERLAY-GAPS (a)); the tooltip reads the
        /// live <c>Funding.Instance.Funds</c> the widget draws, so the editor's own vessel
        /// cost readout is never subtracted a second time. A scene with no widget stays
        /// harmless: the refresh loop simply never finds one.
        /// </summary>
        internal static bool ShowsCurrencyTooltipInScene(GameScenes scene)
        {
            return scene == GameScenes.SPACECENTER
                || scene == GameScenes.FLIGHT
                || scene == GameScenes.EDITOR;
        }

        /// <summary>
        /// Pure: a new controller stays idle when another one is already drawing in the same
        /// scene. A live controller from a different scene is a stale leftover (its scene is
        /// being torn down) and does not block the new one.
        /// </summary>
        internal static bool IsDuplicateController(bool otherActive, GameScenes otherScene, GameScenes scene)
        {
            return otherActive && otherScene == scene;
        }

        private void OnDestroy()
        {
            ParsekUI.DestroyOpaqueStyleBackgrounds(opaqueStyle);
            opaqueStyle = null;
            active = false;
            if (activeInstance == this)
                activeInstance = null;
        }

        // The currency app instantiates its widgets a few frames after scene load; re-find on a
        // slow heartbeat for the scene lifetime. References are cached between ticks (cheap).
        private IEnumerator RefreshLoop()
        {
            var wait = new WaitForSeconds(1f);
            while (active)
            {
                if (fundsRect == null)
                {
                    var w = UnityEngine.Object.FindObjectOfType<FundsWidget>();
                    if (w != null)
                    {
                        fundsRect = w.transform as RectTransform;
                        ParsekLog.Verbose(Tag, "CurrencyOverlay: located Funds widget");
                    }
                }
                if (scienceRect == null)
                {
                    var w = UnityEngine.Object.FindObjectOfType<ScienceWidget>();
                    if (w != null)
                    {
                        scienceRect = w.transform as RectTransform;
                        ParsekLog.Verbose(Tag, "CurrencyOverlay: located Science widget");
                    }
                }
                yield return wait;
            }
        }

        private void OnGUI()
        {
            // No overlay gate: committed-future overlays are unconditional since the
            // 2026-08-27 settings simplification (showCommittedFutureOverlays removed).
            if (!active)
                return;

            Vector2 mouse = Input.mousePosition;
            DrawTooltipIfHover(fundsRect, GetFundsTooltip, "funds", mouse);
            DrawTooltipIfHover(scienceRect, GetScienceTooltip, "science", mouse);
        }

        private void DrawTooltipIfHover(RectTransform rt, Func<string> provider, string key, Vector2 mouse)
        {
            if (rt == null)
                return;
            if (!TryGetWidgetScreenRect(rt, out Rect screenRect))
                return;
            if (!screenRect.Contains(mouse))
                return;

            string text = provider();
            if (string.IsNullOrEmpty(text))
                return;

            ParsekLog.VerboseRateLimited(Tag, "hover-" + key,
                $"CurrencyOverlay: hover over {key} - tooltip={text.Replace("\n", " | ")}", 3.0);

            GUIStyle boxStyle = ResolveTooltipStyle();

            // The hover test above stays in physical pixels (the stock widget and
            // Input.mousePosition both are); the box itself follows KSP's UI Scale.
            using (ParsekUiScale.BeginHost("CurrencyOverlay"))
            {
                var content = new GUIContent(text);
                // Never wrapped: a line longer than the default width (a large balance)
                // widens the box instead of running past its edge.
                float width = Mathf.Max(TooltipWidth, boxStyle.CalcSize(content).x);
                float height = boxStyle.CalcHeight(content, width);
                GUI.Box(PlaceTooltip(mouse, Screen.width, Screen.height, width, height,
                    ParsekUiScale.ActiveScale), content, boxStyle);
            }
        }

        /// <summary>
        /// Pure: whether the tooltip reuses its opaque box, builds one, or falls back to the
        /// stock box. A cached box is reused only in the scene it was built in and while every
        /// background texture is alive (a scene change can destroy them); otherwise a new one
        /// is built when the skin's window background exists, else the stock box is drawn.
        /// </summary>
        internal static TooltipStyleChoice DecideTooltipStyle(bool hasOpaque, bool builtThisScene,
            bool backgroundsPresent, bool skinReady)
        {
            if (hasOpaque && builtThisScene && backgroundsPresent)
                return TooltipStyleChoice.UseOpaque;
            return skinReady ? TooltipStyleChoice.BuildOpaque : TooltipStyleChoice.Fallback;
        }

        private GUIStyle ResolveTooltipStyle()
        {
            GameScenes scene = HighLogic.LoadedScene;
            GUISkin skin = GUI.skin;
            TooltipStyleChoice choice = DecideTooltipStyle(opaqueStyle != null, opaqueStyleScene == scene,
                ParsekUI.AreAllOpaqueStyleBackgroundsPresent(opaqueStyle), ParsekUI.IsOpaqueStyleSkinReady(skin));
            if (choice == TooltipStyleChoice.UseOpaque)
                return opaqueStyle;
            if (choice == TooltipStyleChoice.BuildOpaque)
            {
                bool rebuild = opaqueStyle != null;
                ParsekUI.DestroyOpaqueStyleBackgrounds(opaqueStyle);
                opaqueStyle = ParsekUI.BuildOpaqueWindowStyleFromSource(skin.window);
                ApplyTooltipText(opaqueStyle, skin.box);
                opaqueStyleScene = scene;
                ParsekLog.Verbose(Tag, $"CurrencyOverlay: {(rebuild ? "rebuilt" : "built")} the opaque tooltip box for scene={scene}");
                return opaqueStyle;
            }

            ParsekLog.VerboseRateLimited(Tag, "tooltip-style-fallback",
                "CurrencyOverlay: skin not ready - drawing the tooltip with the stock box", 5.0);
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.box);
                ApplyTooltipText(style, null);
            }
            return style;
        }

        /// <summary>
        /// The tooltip's own text layout on a box style: left and centred vertically, never
        /// wrapped, 10/10/8/8 padding, no window-title offset, and the stock box's font size
        /// (the opaque window style carries a larger title font).
        /// </summary>
        private static void ApplyTooltipText(GUIStyle target, GUIStyle textSource)
        {
            target.alignment = TextAnchor.MiddleLeft;
            target.wordWrap = false;
            target.padding = new RectOffset(10, 10, 8, 8);
            target.contentOffset = Vector2.zero;
            if (textSource != null)
            {
                target.font = textSource.font;
                target.fontSize = textSource.fontSize;
                target.fontStyle = textSource.fontStyle;
            }
        }

        /// <summary>
        /// The tooltip box rect in scaled-root GUI units: 16 px below-right of the pointer
        /// (in scaled units), kept 8 px inside the screen's right and bottom edges.
        /// <paramref name="mouseUp"/> is <see cref="Input.mousePosition"/> (physical,
        /// y up); the screen size is physical too.
        /// </summary>
        internal static Rect PlaceTooltip(Vector2 mouseUp, float screenWidth, float screenHeight,
            float width, float height, float scale)
        {
            float sw = ParsekUiScale.ToScaled(screenWidth, scale);
            float sh = ParsekUiScale.ToScaled(screenHeight, scale);
            float mx = ParsekUiScale.ToScaled(mouseUp.x, scale);
            float my = ParsekUiScale.ToScaled(screenHeight - mouseUp.y, scale);
            float x = Mathf.Min(mx + 16f, sw - width - 8f);
            float y = Mathf.Min(my + 16f, sh - height - 8f);
            return new Rect(x, y, width, height);
        }

        /// <summary>
        /// Computes the widget's screen-space rectangle (bottom-left origin, matching
        /// <see cref="Input.mousePosition"/>). Returns false when the rect is degenerate.
        /// </summary>
        internal static bool TryGetWidgetScreenRect(RectTransform rt, out Rect screenRect)
        {
            screenRect = default(Rect);
            if (rt == null)
                return false;

            Canvas canvas = rt.GetComponentInParent<Canvas>();
            Camera cam = (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                ? canvas.worldCamera
                : null;

            rt.GetWorldCorners(CornerBuf);
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector2 sp = RectTransformUtility.WorldToScreenPoint(cam, CornerBuf[i]);
                if (sp.x < minX) minX = sp.x;
                if (sp.y < minY) minY = sp.y;
                if (sp.x > maxX) maxX = sp.x;
                if (sp.y > maxY) maxY = sp.y;
            }

            screenRect = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return screenRect.width > 1f && screenRect.height > 1f;
        }

        // ================================================================
        // Tooltip text (pure / testable)
        // ================================================================

        /// <summary>
        /// Builds the "Total / Reserved" tooltip body. Always renders (even at Reserved 0) so
        /// the breakdown is discoverable - a hidden tooltip would leave the player wondering
        /// how much, if anything, is reserved. No header line: the hovered widget makes the
        /// currency obvious. <paramref name="available"/> is the value shown on the bar, so by
        /// construction the bar equals <paramref name="available"/> = Total - Reserved.
        ///
        /// <paramref name="minProjected"/> is the projection's unclamped minimum balance
        /// (never above <paramref name="total"/>: the projection seeds its minimum at the
        /// current balance and only lowers it). When it is negative the committed future
        /// overdraws the pool, and the Total / Reserved pair cannot say so: that is not a
        /// reservation (nothing is being held back), so it gets its own "Short by" line
        /// carrying the over-commit magnitude. A negative <paramref name="total"/> is the
        /// genuine deficit whose bar is floored at zero, where the pair would read
        /// "Total: 0 / Reserved: 0"; it renders the signed "Balance" instead, plus
        /// "Short by" only when the future digs deeper than the current hole (the two
        /// numbers nest, so the line is omitted when it would just repeat the balance).
        /// </summary>
        internal static string BuildReservationTooltip(
            double total, double available, string format, double minProjected)
        {
            if (total < 0.0)
            {
                string deficit = "Balance: " + total.ToString(format, IC);
                if (minProjected < total)
                    deficit += "\nShort by: " + (-minProjected).ToString(format, IC);
                return deficit;
            }

            double reserved = total - available;
            if (reserved < 0.0)
                reserved = 0.0;

            string text = "Total: " + total.ToString(format, IC) + "\n"
                + "Reserved: " + reserved.ToString(format, IC);
            if (minProjected < 0.0)
                text += "\nShort by: " + (-minProjected).ToString(format, IC);
            return text;
        }

        // "Available" is anchored on the LIVE singleton (Funding.Instance.Funds /
        // ResearchAndDevelopment.Instance.Science), which IS the number drawn on the bar.
        // Reserved is the ledger's committed-future drawdown (current balance minus the
        // ledger available), and Total = displayed + Reserved. Anchoring on the live value
        // rather than GetAvailable*() keeps Total - Reserved exactly equal to the on-screen
        // number even when KspStatePatcher applies an extra hold-back to the bar (science
        // pending-tech-unlock catch-up window) that GetAvailable*() does not reflect.
        internal static string GetFundsTooltip()
        {
            var funds = LedgerOrchestrator.Funds;
            if (funds == null || Funding.Instance == null)
                return null;
            return BuildTooltipFromLedger(
                funds.GetProjectionCurrentBalance(),
                funds.GetAvailableFunds(),
                funds.GetProjectionMinBalance(),
                Funding.Instance.Funds,
                "N0",
                funds.GetOutstandingDebt());
        }

        internal static string GetScienceTooltip()
        {
            var science = LedgerOrchestrator.Science;
            if (science == null || ResearchAndDevelopment.Instance == null)
                return null;
            return BuildTooltipFromLedger(
                science.GetProjectionCurrentBalance(),
                science.GetAvailableScience(),
                science.GetProjectionMinBalance(),
                ResearchAndDevelopment.Instance.Science,
                "F1",
                science.GetOutstandingDebt());
        }

        /// <summary>
        /// Pure: derives the tooltip from the ledger's running balance, its floored
        /// availability, its unclamped projected minimum and the value on the bar. The
        /// deficit wording engages only when the running balance is negative AND the bar
        /// shows nothing: KspStatePatcher's "keep what you earned" drawdown guard can hold
        /// the bar at a positive live value while the ledger runs below zero, and the
        /// tooltip must reconcile with the number the player is looking at, so that case
        /// stays on the bar-anchored Total / Reserved form (with its Short by line).
        /// Otherwise Total = displayed + reserved as before.
        ///
        /// <para><paramref name="debt"/> is the walk's outstanding debt (design 3.13 rule 4):
        /// the part of a loss below the reserved floor, repaid from later gains before the
        /// pool rises. One <c>Debt:</c> line, only while one is outstanding.</para>
        ///
        /// <para>Open contracts' fail penalties are not part of it: nothing holds them ahead
        /// of time (owner ruling 2026-12-09), so the bar is what a purchase can spend.</para>
        /// </summary>
        internal static string BuildTooltipFromLedger(
            double runningBalance, double available, double minProjected, double displayed, string format,
            double debt = 0.0)
        {
            string text;
            if (runningBalance < 0.0 && displayed <= 0.0)
            {
                text = BuildReservationTooltip(runningBalance, 0.0, format, minProjected);
            }
            else
            {
                double reserved = runningBalance - available;
                if (reserved < 0.0)
                    reserved = 0.0;
                text = BuildReservationTooltip(displayed + reserved, displayed, format, minProjected);
            }
            return AppendDebtLine(text, debt, format);
        }

        /// <summary>The <c>Debt:</c> line (design 3.13 rule 4), only when a debt rounds to
        /// something the format shows.</summary>
        internal static string AppendDebtLine(string text, double debt, string format)
        {
            if (!(debt > 0.0))
                return text;
            string shown = debt.ToString(format, IC);
            double parsed;
            if (double.TryParse(shown, System.Globalization.NumberStyles.Any, IC, out parsed) && parsed <= 0.0)
                return text;
            return text + "\nDebt: " + shown;
        }
    }
}
