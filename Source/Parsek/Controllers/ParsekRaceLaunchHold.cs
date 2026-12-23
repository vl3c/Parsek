using System.Collections.Generic;
using System.Runtime.CompilerServices;
using KSP.Localization;
using KSP.UI.TooltipTypes;
using UnityEngine;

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

        /// <summary>Switches the option of the running game off when its race holds it. True when it was on.</summary>
        internal static bool Hold(string site)
        {
            return Hold(ReadParameters()?.Difficulty, site);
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
        private static GameParameters ReadParameters()
        {
            return HighLogic.CurrentGame?.Parameters;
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
            option.OptionInteractableCondition = () => false;
            option.tooltipText = RaceLaunchRules.OptionTooltip;
            TooltipController_Text tooltip = option.uiItem.GetComponent<TooltipController_Text>();
            // Stock shows no tooltip on a greyed control unless told to.
            if (tooltip != null)
                tooltip.RequireInteractable = false;
            ParsekLog.Info(Tag, "Launch rules: other launch sites switch greyed tooltip=" + (tooltip != null));
        }

        /// <summary>The option's switch in the open difficulty window; null when there is none.</summary>
        internal static DialogGUIToggle FindOption()
        {
            string label = Localizer.Format(OptionLabelKey);
            foreach (PopupDialog popup in Object.FindObjectsOfType<PopupDialog>())
            {
                MultiOptionDialog dialog = popup.dialogToDisplay;
                if (dialog == null || dialog.name != DifficultyDialogName)
                    continue;
                DialogGUIToggle option = Find(dialog.Options, label);
                if (option != null && option.uiItem != null)
                    return option;
            }
            return null;
        }

        private static DialogGUIToggle Find(IEnumerable<DialogGUIBase> elements, string label)
        {
            foreach (DialogGUIBase element in elements)
            {
                var toggle = element as DialogGUIToggle;
                if (toggle != null && toggle.label == label)
                    return toggle;
                toggle = Find(element.children, label);
                if (toggle != null)
                    return toggle;
            }
            return null;
        }
    }
}
