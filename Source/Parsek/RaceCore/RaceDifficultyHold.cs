using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>A control of stock's difficulty window that shows a held setting in a running game.</summary>
    internal struct RaceHeldControl
    {
        /// <summary>The setting, a <see cref="RaceDifficulty"/> key.</summary>
        internal string Key;
        /// <summary>The stock text key of a switch's label, or of the line of text above a slider.</summary>
        internal string LabelKey;
        internal bool IsSlider;
        /// <summary>The race game modes stock shows it in.</summary>
        internal string[] Modes;
    }

    /// <summary>
    /// The nine progression settings, which stay as the race was created (design 7.12, plan R1-21): how
    /// fast a player earns their way up the tree. The other settings of <see cref="RaceDifficulty"/> stay
    /// the player's own, apart from "Allow Other Launch Sites" (<see cref="RaceLaunchRules"/>).
    /// </summary>
    internal static class RaceDifficultyHold
    {
        internal const string RestoredMessage = "Progression settings stay as this race was created";
        internal const string ControlTooltip = "Locked for this race: it stays as the race was created.";

        /// <summary>Of <c>GameParameters.DifficultyParams</c>.</summary>
        internal static readonly string[] DifficultyKeys = { "BypassEntryPurchaseAfterResearch", "ResourceAbundance" };

        /// <summary>Of <c>GameParameters.CareerParams</c>.</summary>
        internal static readonly string[] CareerKeys = { "ScienceGainMultiplier", "FundsGainMultiplier", "RepGainMultiplier" };

        /// <summary>Of <c>GameParameters.AdvancedParams</c>.</summary>
        internal static readonly string[] AdvancedKeys =
        {
            "PartUpgradesInSandbox", "PartUpgradesInCareer", "EnableKerbalExperience", "ImmediateLevelUp",
        };

        // Decompiled KSP 1.12.5, DifficultyOptionsMenu.CreateDifficultWindow: three of the nine have a
        // control in the new game window only (the entry purchase bypass, the resource abundance and
        // kerbal experience), so a running game has nothing to grey for them. The switches' labels and
        // modes are their CustomParameterUI attributes.
        private static readonly RaceHeldControl[] Controls =
        {
            Slider("ScienceGainMultiplier", "#autoLOC_189762", "CAREER", "SCIENCE_SANDBOX"),
            Slider("FundsGainMultiplier", "#autoLOC_189776", "CAREER"),
            Slider("RepGainMultiplier", "#autoLOC_189786", "CAREER"),
            Switch("PartUpgradesInSandbox", "#autoLOC_140992", "SANDBOX"),
            Switch("PartUpgradesInCareer", "#autoLOC_140995", "CAREER", "SCIENCE_SANDBOX"),
            Switch("ImmediateLevelUp", "#autoLOC_140984", "CAREER", "SCIENCE_SANDBOX", "SANDBOX"),
        };

        /// <summary>The controls stock shows in a running game of the race's mode.</summary>
        internal static IEnumerable<RaceHeldControl> ControlsIn(string gameMode)
        {
            return Controls.Where(control => Array.IndexOf(control.Modes, gameMode) >= 0);
        }

        /// <summary>The control's own stock tooltip, when it has one, with the reason after it.</summary>
        internal static string TooltipFor(string stock)
        {
            return string.IsNullOrEmpty(stock) ? ControlTooltip : stock + " " + ControlTooltip;
        }

        private static RaceHeldControl Slider(string key, string labelKey, params string[] modes)
        {
            return new RaceHeldControl { Key = key, LabelKey = labelKey, IsSlider = true, Modes = modes };
        }

        private static RaceHeldControl Switch(string key, string labelKey, params string[] modes)
        {
            return new RaceHeldControl { Key = key, LabelKey = labelKey, Modes = modes };
        }
    }
}
