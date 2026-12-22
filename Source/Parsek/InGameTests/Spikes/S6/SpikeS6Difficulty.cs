using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using KSP.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only. Step (d): the stock difficulty panel, driven through its own controls.
    internal static class SpikeS6Difficulty
    {
        internal const string PanelName = "GameDifficulty";

        /// <summary>The 43 values a race records, as the create code reads them.</summary>
        internal static ConfigNode Read(GameParameters p) => RaceInstallFacts.ReadDifficulty(p.Flight, p.Difficulty, p.Career,
            p.CustomParams<GameParameters.AdvancedParams>(), p.CustomParams<CommNet.CommNetParams>());

        /// <summary>Changed keys as "key: a -> b". Pure.</summary>
        internal static List<string> Diff(ConfigNode a, ConfigNode b)
        {
            var changed = new List<string>();
            foreach (string key in a.values.DistinctNames())
                if (a.GetValue(key) != b.GetValue(key)) changed.Add(key + ": " + a.GetValue(key) + " -> " + b.GetValue(key));
            foreach (string key in b.values.DistinctNames())
                if (!a.HasValue(key)) changed.Add(key + ": absent -> " + b.GetValue(key));
            return changed;
        }

        /// <summary>
        /// Null when exactly the planned keys changed. The two revert settings and the site switch's
        /// partner never count as strays here, because no planned edit touches them. Pure.
        /// </summary>
        internal static string Check(ConfigNode before, ConfigNode after, ICollection<string> planned)
        {
            List<string> changed = Diff(before, after);
            var names = changed.Select(c => c.Substring(0, c.IndexOf(':'))).ToList();
            var missing = planned.Where(p => !names.Contains(p)).ToList();
            var stray = changed.Where(c => !planned.Contains(c.Substring(0, c.IndexOf(':')))).ToList();
            if (missing.Count == 0 && stray.Count == 0) return null;
            return "not changed: [" + string.Join(", ", missing.ToArray()) + "] changed by itself: [" + string.Join(", ", stray.ToArray()) + "]";
        }

        private static string Title(Type type, string member)
        {
            var ui = (GameParameters.CustomParameterUI)Attribute.GetCustomAttribute(type.GetField(member), typeof(GameParameters.CustomParameterUI));
            return ui.title;
        }

        /// <summary>One edit in each of the five parts. Fills the keys it changed.</summary>
        internal static IEnumerator EditFive(PopupDialog panel, List<string> planned)
        {
            // Stock builds the launch site switch only with Making History installed.
            string sites = Localizer.Format("#autoLOC_6005017");
            bool hasSites = SpikeS6Ui.Toggle(panel, sites) != null;
            planned.Add(hasSites ? "AllowOtherLaunchSites" : "IndestructibleFacilities");
            yield return Flip(panel, hasSites ? sites : Localizer.Format("#autoLOC_189700"));
            planned.Add("CanQuickLoad");
            yield return Flip(panel, Localizer.Format("#autoLOC_189670"));
            planned.Add("FundsGainMultiplier");
            Slider funds = SpikeS6Ui.SliderAfter(panel, Localizer.Format("#autoLOC_189776", "@@").Split('@')[0]);
            if (funds == null) throw new InvalidOperationException("the funds slider was not found");
            funds.value = 8f; // 80 percent; a drag ends in the same setter
            yield return null;
            planned.Add("GKerbalLimits");
            yield return Flip(panel, Title(typeof(GameParameters.AdvancedParams), "GKerbalLimits"));
            planned.Add("plasmaBlackout");
            yield return Flip(panel, Title(typeof(CommNet.CommNetParams), "plasmaBlackout"));
        }

        private static IEnumerator Flip(PopupDialog panel, string label)
        {
            DialogGUIToggle toggle = SpikeS6Ui.Toggle(panel, label);
            if (toggle == null) throw new InvalidOperationException("no switch '" + label + "' on the panel");
            GameObject go = toggle.toggle.gameObject;
            if (!go.activeInHierarchy)
                foreach (DialogGUIToggleButton section in SpikeS6Ui.Parts(panel).OfType<DialogGUIToggleButton>().Where(b => b.width >= 200f))
                {
                    SpikeS6Ui.Click(section.toggle.gameObject);
                    for (int i = 0; i < 3; i++) yield return null;
                    if (go.activeInHierarchy) break;
                }
            ScrollRect scroll = go.GetComponentInParent<ScrollRect>();
            for (int i = 0; scroll != null && i <= 20 && SpikeS6Ui.InTheWay(go) != null; i++)
            {
                scroll.verticalNormalizedPosition = 1f - i / 20f;
                yield return null;
            }
            string blocked = SpikeS6Ui.Click(go);
            if (blocked != null) throw new InvalidOperationException("switch '" + label + "': " + blocked);
            yield return null;
        }

        internal static string PresetText(GameParameters.Preset preset, string key) =>
            Localizer.Format(key, GameParameters.GetPresetColorHex(preset));
    }
}
