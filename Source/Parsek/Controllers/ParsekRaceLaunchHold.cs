using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using KSP.Localization;
using KSP.UI.TooltipTypes;
using UnityEngine;
using UnityEngine.UI;

namespace Parsek
{
    /// <summary>
    /// Holds stock's "Allow Other Launch Sites" option off in a race created without those sites
    /// (owner, 2026-11-15: the race setting wins, the option is greyed). The value itself is held, not
    /// only the launch site lists, because stock reads it elsewhere too: <c>CommNetHome.CreateNode</c>
    /// keeps the ground stations of those sites while it is on. By <see cref="RaceGate.HasRaceMark"/>,
    /// so it holds while Parsek is inert in the race save.
    ///
    /// <para>Decompiled KSP 1.12.5. <c>CommNetScenario.Start</c> builds the network, after every
    /// scenario module has loaded, so the race scenario's load is early enough. The difficulty
    /// window (<c>DifficultyOptionsMenu</c>) edits the live parameters while it is open and hands
    /// them to its opener's callback in <c>Dismiss</c>, which then fires
    /// <c>OnDifficultySettingsDismiss</c>. Its switch is grey by then, so the hold at that event only
    /// answers a switch that was not found or a mod's own button.</para>
    /// </summary>
    internal static class ParsekRaceLaunchHold
    {
        private const string Tag = "Race";

        /// <summary>The name stock gives the difficulty window's <c>MultiOptionDialog</c>.</summary>
        internal const string DifficultyDialogName = "GameDifficulty";

        /// <summary>The stock text key of the option's switch.</summary>
        internal const string OptionLabelKey = "#autoLOC_6005017";

        /// <summary>
        /// The running game's settings in a unit test. A <c>GameParameters</c> cannot be made there: its
        /// static constructor (decompiled KSP 1.12.5) reads the loaded mods and logs through Unity.
        /// </summary>
        internal static Func<GameParameters.DifficultyParams> DifficultyOverrideForTesting;

        /// <summary>Switches the option of the running game off when its race holds it. True when it was on.</summary>
        internal static bool Hold(string site)
        {
            return Hold(DifficultyOverrideForTesting != null ? DifficultyOverrideForTesting() : ReadDifficulty(), site);
        }

        internal static bool Hold(GameParameters.DifficultyParams difficulty, string site)
        {
            if (!RaceGate.HasRaceMark || !RaceLaunchRules.AlternateSitesBlocked(RaceGate.CurrentLink))
                return false;
            if (difficulty == null || !difficulty.AllowOtherLaunchSites)
                return false;
            difficulty.AllowOtherLaunchSites = false;
            ParsekLog.Info(Tag, "Launch rules: other launch sites switched off again at=" + site);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameParameters.DifficultyParams ReadDifficulty()
        {
            return HighLogic.CurrentGame?.Parameters?.Difficulty;
        }

        /// <summary>
        /// Greys the option's switch in the difficulty window that just opened and gives it its
        /// reason as tooltip, both through the dialog element's own stock fields.
        /// </summary>
        internal static void GreyOption()
        {
            if (!RaceGate.HasRaceMark || !RaceLaunchRules.AlternateSitesBlocked(RaceGate.CurrentLink))
                return;
            // Stock leaves the switch out without Making History.
            if (!LaunchSiteExclusionZones.IsMakingHistoryInstalled())
                return;
            DialogGUIToggle option = FindOption();
            if (option == null)
            {
                ParsekLog.Warn(Tag, "Launch rules: the other launch sites switch was not found, so it stays "
                    + "clickable; its value is held when the window closes");
                return;
            }
            bool tooltip = Grey(option, RaceLaunchRules.OptionTooltip);
            ParsekLog.Info(Tag, "Launch rules: other launch sites switch greyed tooltip=" + tooltip);
        }

        /// <summary>
        /// Greys an element of the open difficulty window and gives it <paramref name="tooltipText"/> as
        /// its stock tooltip (null: none). True when it has a tooltip to show it in.
        ///
        /// <para>Stock greys an element once, when its condition turns false, and only what is active then
        /// (decompiled <c>DialogGUIBase.Update</c>). The window has run its first update by the time it is
        /// announced, so the elements of every section but the open one are hidden: they are greyed here,
        /// the way stock does it.</para>
        /// </summary>
        internal static bool Grey(DialogGUIBase element, string tooltipText)
        {
            element.OptionInteractableCondition = () => false;
            foreach (Selectable control in element.uiItem.GetComponentsInChildren<Selectable>(true))
                control.interactable = false;
            foreach (Graphic graphic in element.uiItem.GetComponentsInChildren<Graphic>(true))
                graphic.color = new Color(graphic.color.r, graphic.color.g, graphic.color.b, 0.5f);
            TooltipController_Text tooltip = element.uiItem.GetComponent<TooltipController_Text>();
            if (tooltipText == null || tooltip == null)
                return false;
            element.tooltipText = tooltipText;
            // Stock shows no tooltip on a greyed control unless told to.
            tooltip.RequireInteractable = false;
            return true;
        }

        /// <summary>The option's switch in the open difficulty window; null when there is none.</summary>
        internal static DialogGUIToggle FindOption()
        {
            string label = Localizer.Format(OptionLabelKey);
            return WindowElements().OfType<DialogGUIToggle>().FirstOrDefault(toggle => toggle.label == label);
        }

        /// <summary>Every built element of the open difficulty window, each before its children; empty when none is open.</summary>
        internal static List<DialogGUIBase> WindowElements()
        {
            var elements = new List<DialogGUIBase>();
            foreach (PopupDialog popup in UnityEngine.Object.FindObjectsOfType<PopupDialog>())
            {
                MultiOptionDialog dialog = popup.dialogToDisplay;
                if (dialog != null && dialog.name == DifficultyDialogName)
                    AddTo(elements, dialog.Options);
            }
            return elements;
        }

        private static void AddTo(List<DialogGUIBase> elements, IEnumerable<DialogGUIBase> added)
        {
            foreach (DialogGUIBase element in added)
            {
                if (element.uiItem != null)
                    elements.Add(element);
                AddTo(elements, element.children);
            }
        }
    }
}
