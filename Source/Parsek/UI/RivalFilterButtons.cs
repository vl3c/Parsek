using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommNet;
using HarmonyLib;
using KSP.UI.Screens;
using KSP.UI.TooltipTypes;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// One filter button per rival at the end of stock's filter bar, behind the CommNet button, in map view and in
    /// the Tracking Station (multiplayer design 7.7; owner, 2027-01-01). Each is a copy of a stock button with a
    /// square in the rival's color: a click takes that rival's ships off the map and the list or puts them back.
    /// What is hidden is decided in <see cref="Patches.RivalMapFilterPatch"/>; this only draws and listens.
    /// <para>Built once per scene by the scene's rival lane. Stock makes the bar after the scene has begun, so
    /// <see cref="Tick"/> waits for it. A fault takes the buttons away and nothing else.</para>
    /// </summary>
    internal sealed class RivalFilterButtons
    {
        internal const string Tag = "RivalFilter";

        /// <summary>A number under a button that is a quarter of a second old is soon enough.</summary>
        private const double TickSeconds = 0.25;

        private sealed class One
        {
            internal RivalSeat Seat;
            internal TrackingStationObjectButton Button;
            internal Button Click;
            internal TooltipController_Text Tip;
            internal Texture2D On, Off;
            internal int Count = -1;
            internal bool? Shown;
        }

        private readonly RaceRuntime race;
        private readonly Func<string, int> countOf;
        private readonly List<One> buttons = new List<One>();
        private MapViewFiltering bar;
        private TrackingStationObjectButton template;
        private RectTransform commNet, backing;
        private Vector2 backingSize, backingPlace;
        private bool? commNetShown;
        private bool failed;
        private double nextTick = double.NegativeInfinity;

        /// <param name="countOf">How many ships of a rival are on the map.</param>
        internal RivalFilterButtons(RaceRuntime race, Func<string, int> countOf)
        {
            this.race = race;
            this.countOf = countOf;
        }

        /// <summary>The buttons by player id, for the in-game cells.</summary>
        internal IReadOnlyDictionary<string, TrackingStationObjectButton> Buttons => buttons.ToDictionary(b => b.Seat.PlayerId, b => b.Button);

        internal void Tick(double realSeconds)
        {
            if (failed || realSeconds < nextTick || race.Seats.Count == 0)
                return;
            nextTick = realSeconds + TickSeconds;
            try
            {
                if (bar == null)
                {
                    Drop();
                    if (!TryBuild())
                        return;
                }
                bool commNetNow = commNet != null && commNet.gameObject.activeSelf;
                // A bar that is folded up may have switched its buttons off: then there is nothing to measure.
                if (commNetNow != commNetShown && StockButtons(bar).Any())
                    Place(commNetNow);
                foreach (One one in buttons)
                    Refresh(one);
            }
            catch (Exception ex)
            {
                Fail("tick", ex);
            }
        }

        private bool TryBuild()
        {
            MapViewFiltering found = MapViewFiltering.Instance;
            template = LastButton(found);
            if (template == null)
                return false;
            bar = found;
            commNet = Field<RectTransform>("commNetRect");
            if (commNet == null)
            {
                var mode = found.GetComponentInChildren<CommNetUIModeButton>(true);
                commNet = mode != null ? mode.transform as RectTransform : null;
            }
            backing = Field<RectTransform>("backgroundImageRect");
            if (backing != null)
            {
                backingSize = backing.sizeDelta;
                backingPlace = backing.anchoredPosition;
            }
            foreach (RivalSeat seat in race.Seats)
                buttons.Add(Make(seat));
            return true;
        }

        private T Field<T>(string name) where T : class => AccessTools.Field(typeof(MapViewFiltering), name)?.GetValue(bar) as T;

        private static IEnumerable<TrackingStationObjectButton> StockButtons(MapViewFiltering of) =>
            of?.FilterButtons == null ? Enumerable.Empty<TrackingStationObjectButton>()
                : of.FilterButtons.Select(f => f.button).Where(b => b != null && b.gameObject.activeSelf).OrderBy(b => b.transform.position.x);

        private static TrackingStationObjectButton LastButton(MapViewFiltering of) => of == null ? null : StockButtons(of).LastOrDefault();

        private One Make(RivalSeat seat)
        {
            var one = new One { Seat = seat };
            GameObject made = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent, false);
            made.name = "ParsekRivalFilter " + seat.Look.ToString(CultureInfo.InvariantCulture);
            Own<LayoutElement>(made).ignoreLayout = true;
            one.Button = made.GetComponent<TrackingStationObjectButton>();
            one.Click = made.GetComponent<Button>();
            Color color = RaceSuitDye.ColorOf(RaceLookTable.LookAt(seat.Look).UiRgb);
            one.Button.spriteTrue = Square(color, filled: true, out one.On);
            one.Button.spriteFalse = Square(color, filled: false, out one.Off);
            one.Button.image.color = Color.white;
            one.Button.image.type = Image.Type.Simple;
            one.Button.image.preserveAspect = true;
            string id = seat.PlayerId;
            one.Button.OnClickLeft.AddListener(() => Clicked(id, alone: false));
            one.Button.OnClickRight.AddListener(() => Clicked(id, alone: true));
            one.Tip = Own<TooltipController_Text>(made);
            if (one.Tip.prefab == null)
                one.Tip.prefab = bar.GetComponentsInChildren<TooltipController_Text>(true)
                    .Concat(Resources.FindObjectsOfTypeAll<TooltipController_Text>()).Select(t => t.prefab).FirstOrDefault(p => p != null);
            one.Tip.RequireInteractable = false;
            one.Tip.enabled = true;
            return one;
        }

        private static T Own<T>(GameObject of) where T : Component
        {
            T found = of.GetComponent<T>();
            return found != null ? found : of.AddComponent<T>();
        }

        /// <summary>Lit it is the color; off, its dim frame.</summary>
        internal static Sprite Square(Color color, bool filled, out Texture2D texture)
        {
            const int Size = 32, From = 5, To = Size - 1 - From, Frame = 3;
            texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            Color dim = new Color(color.r * 0.55f, color.g * 0.55f, color.b * 0.55f, 1f), inside = new Color(0f, 0f, 0f, 0.35f);
            var pixels = new Color[Size * Size];
            for (int y = From; y <= To; y++)
                for (int x = From; x <= To; x++)
                {
                    bool edge = x < From + Frame || y < From + Frame || x > To - Frame || y > To - Frame;
                    pixels[y * Size + x] = filled ? color : edge ? dim : inside;
                }
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f);
        }

        /// <summary>
        /// A row on with the step of stock's own buttons, from CommNet's or, in a game without CommNet, in its
        /// place. The bar's backing is widened to the right by what they take.
        /// </summary>
        private void Place(bool commNetNow)
        {
            commNetShown = commNetNow;
            var row = (RectTransform)template.transform.parent;
            float[] stock = StockButtons(bar).Select(b => CenterIn(row, (RectTransform)b.transform).x).ToArray();
            float last = stock[stock.Length - 1];
            float step = stock.Length > 1 ? last - stock[stock.Length - 2] : ((RectTransform)template.transform).rect.width;
            float slot = commNet != null ? Mathf.Max(last, CenterIn(row, commNet).x) : last;
            float from = commNetNow ? slot : last;
            Vector3 level = CenterIn(row, (RectTransform)template.transform);
            for (int i = 0; i < buttons.Count; i++)
            {
                var at = (RectTransform)buttons[i].Button.transform;
                Vector3 now = CenterIn(row, at);
                at.localPosition += new Vector3(from + step * (i + 1) - now.x, level.y - now.y, 0f);
            }
            float more = Mathf.Max(0f, from + step * buttons.Count - slot);
            if (backing != null)
            {
                more *= row.lossyScale.x;
                backing.sizeDelta = backingSize + new Vector2(more / backing.lossyScale.x, 0f);
                backing.anchoredPosition = backingPlace + new Vector2(more / backing.parent.lossyScale.x * backing.pivot.x, 0f);
                more /= backing.lossyScale.x;
            }
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "buttons placed rivals={0} scene={1} stockButtons={2} step={3:F1} last={4:F1} commNet={5} commNetAt={6:F1} from={7:F1} backing={8:F0}+{9:F0} screenX={10:F0}..{11:F0} of {12}",
                buttons.Count, HighLogic.LoadedScene, stock.Length, step, last, commNetNow, slot, from, backing != null ? backingSize.x : 0f, more,
                OnScreen(buttons[0]).x, OnScreen(buttons[buttons.Count - 1]).x, Screen.width));
        }

        private static Vector3 CenterIn(RectTransform row, RectTransform of) => row.InverseTransformPoint(of.TransformPoint(of.rect.center));

        private static Vector2 OnScreen(One one)
        {
            Canvas canvas = one.Button.GetComponentInParent<Canvas>();
            return RectTransformUtility.WorldToScreenPoint(canvas != null ? canvas.worldCamera : null, one.Button.transform.position);
        }

        private void Refresh(One one)
        {
            bool shown = race.IsRivalShown(one.Seat.PlayerId);
            if (one.Shown != shown)
            {
                one.Shown = shown;
                one.Tip.SetText(RivalMapFilter.Hover(one.Seat.Name, shown));
            }
            // Not as the stock button beside it: in map view and in a warp stock's are all "not interactable" and take
            // clicks all the same (TrackingStationObjectButton.Update asks nothing, decompiled KSP 1.12.5).
            one.Click.interactable = shown;
            bool on = shown && race.IsRivalOnMap(one.Seat.PlayerId);
            if (one.Button.state != on)
                one.Button.SetState(on);
            int count = countOf(one.Seat.PlayerId);
            if (count != one.Count)
                one.Button.SetCount(one.Count = count);
            one.Button.ShowCount(bar.showObjectCounts);
        }

        // Stock's button has turned itself over by now, also when it may not be clicked.
        private void Clicked(string playerId, bool alone)
        {
            try
            {
                bool may = race.IsRivalShown(playerId);
                if (may)
                {
                    List<string> all = race.Seats.Select(s => s.PlayerId).Where(race.IsRivalShown).ToList();
                    race.FilterMap(alone ? RivalMapFilter.Alone(all, race.RivalsOffMap, playerId) : RivalMapFilter.Toggled(race.RivalsOffMap, playerId));
                }
                foreach (One one in buttons)
                    Refresh(one);
                // The Tracking Station makes its rows anew, as after a click on a stock button.
                if (may)
                    GameEvents.OnMapViewFiltersModified.Fire(MapViewFiltering.vesselTypeFilter);
            }
            catch (Exception ex)
            {
                Fail("click", ex);
            }
        }

        private void Fail(string where, Exception ex)
        {
            failed = true;
            ParsekLog.Error(Tag, "the rivals' filter buttons are gone for this scene: " + where + " threw " + ParsekLog.DescribeException(ex));
            Drop();
        }

        /// <summary>Stock's bar is as it was.</summary>
        internal void Dispose()
        {
            failed = true;
            Drop();
        }

        private void Drop()
        {
            foreach (One one in buttons)
            {
                if (one.Button != null)
                {
                    UnityEngine.Object.Destroy(one.Button.spriteTrue);
                    UnityEngine.Object.Destroy(one.Button.spriteFalse);
                    UnityEngine.Object.Destroy(one.Button.gameObject);
                }
                UnityEngine.Object.Destroy(one.On);
                UnityEngine.Object.Destroy(one.Off);
            }
            buttons.Clear();
            commNetShown = null;
            if (backing != null)
            {
                backing.sizeDelta = backingSize;
                backing.anchoredPosition = backingPlace;
            }
            bar = null;
            backing = null;
        }
    }
}
