using System.Collections.Generic;
using System.Runtime.CompilerServices;
using KSP.Localization;

namespace Parsek
{
    /// <summary>
    /// Holds the nine progression settings at what the race was created with (design 7.12, plan R1-21,
    /// owner 2026-11-15): set back when the race scenario loads and when stock's difficulty window
    /// closes, and grey in that window. By <see cref="RaceGate.HasRaceMark"/>, so they hold while Parsek
    /// is inert in the race save. When and how the window works: <see cref="ParsekRaceLaunchHold"/>.
    /// </summary>
    internal static class ParsekRaceDifficultyHold
    {
        private const string Tag = "Race";

        /// <summary>
        /// Sets back what differs from the race in the running game; true when something did. After the
        /// difficulty window (<paramref name="windowClosed"/>) the player is told: a held control is grey,
        /// so only one that was not found, or another mod, can have changed it.
        /// </summary>
        internal static bool Hold(bool windowClosed)
        {
            string site = windowClosed ? "difficulty-window" : "load";
            ConfigNode race = ReadRace(RaceFolder.ForCurrentSave(), site);
            GameParameters parameters = ReadParameters();
            return race != null && parameters != null && SetBack(race, parameters.Difficulty, parameters.Career,
                parameters.CustomParams<GameParameters.AdvancedParams>(), site, windowClosed);
        }

        /// <summary>The settings the save's race was created with; null outside a race save, and when they do not read.</summary>
        internal static ConfigNode ReadRace(IRaceFolder folder, string site)
        {
            if (!RaceGate.HasRaceMark)
                return null;
            string reason;
            ConfigNode race = RaceSession.ReadDifficulty(RaceGate.CurrentLink, folder, out reason);
            // The controls are grey all the same: that goes by the mark alone.
            if (race == null)
                ParsekLog.Info(Tag, "Difficulty not held at=" + site + ": " + RaceManifestCodec.RaceFileName
                    + " not used, reason=" + reason);
            return race;
        }

        internal static bool SetBack(ConfigNode race, GameParameters.DifficultyParams difficulty,
            GameParameters.CareerParams career, GameParameters.AdvancedParams advanced, string site, bool tellPlayer)
        {
            List<string> changed = RaceInstallFacts.SetProgressionBack(race, difficulty, career, advanced);
            if (changed.Count == 0)
                return false;
            ParsekLog.Info(Tag, "Difficulty held: keys=" + string.Join(",", changed.ToArray()) + " at=" + site);
            if (tellPlayer)
                ParsekLog.ScreenMessage(RaceDifficultyHold.RestoredMessage, 6f);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameParameters ReadParameters()
        {
            return HighLogic.CurrentGame?.Parameters;
        }

        /// <summary>Greys the held controls of the difficulty window that just opened, with the reason as tooltip.</summary>
        internal static void GreyControls()
        {
            if (!RaceGate.HasRaceMark)
                return;
            List<DialogGUIBase> elements = ParsekRaceLaunchHold.WindowElements();
            var greyed = new List<string>();
            var missing = new List<string>();
            GameParameters.CareerParams career = ReadParameters()?.Career;
            foreach (RaceHeldControl control in RaceDifficultyHold.ControlsIn(RaceGate.CurrentLink.GameMode))
            {
                int at = Find(elements, control, career);
                if (at < 0)
                {
                    missing.Add(control.Key);
                    continue;
                }
                ParsekRaceLaunchHold.Grey(elements[at], RaceDifficultyHold.TooltipFor(elements[at].tooltipText));
                if (control.IsSlider)
                    ParsekRaceLaunchHold.Grey(elements[at - 1], null);
                greyed.Add(control.Key);
            }
            ParsekLog.Info(Tag, "Difficulty controls greyed: keys=" + string.Join(",", greyed.ToArray()));
            if (missing.Count > 0)
                ParsekLog.Warn(Tag, "Difficulty controls not found, so they stay usable and their values are set back "
                    + "when the window closes: keys=" + string.Join(",", missing.ToArray()));
        }

        /// <summary>
        /// Where the control is in the window's elements, or -1. A stock slider carries no name; the line of
        /// text right before it does, with the setting's value in it.
        /// </summary>
        internal static int Find(List<DialogGUIBase> elements, RaceHeldControl control, GameParameters.CareerParams career)
        {
            if (!control.IsSlider)
            {
                string label = Localizer.Format(control.LabelKey);
                return elements.FindIndex(e => e is DialogGUIToggle && ((DialogGUIToggle)e).label == label);
            }
            if (career == null)
                return -1;
            // As stock writes it.
            string line = Localizer.Format(control.LabelKey,
                ((float)RaceInstallFacts.ReadMember(career, control.Key) * 100f).ToString("N0"));
            for (int i = 1; i < elements.Count; i++)
            {
                var text = elements[i - 1] as DialogGUILabel;
                if (elements[i] is DialogGUISlider && text != null && text.GetString != null && text.GetString() == line)
                    return i;
            }
            return -1;
        }
    }
}
