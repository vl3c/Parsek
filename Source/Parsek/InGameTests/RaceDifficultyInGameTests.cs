using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI.TooltipTypes;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the held progression settings (multiplayer R1-21, design 7.12): the race's own file and
    /// stock's difficulty window in a race save. The xUnit suite proves the rule. Hosted by RACE-9; skips
    /// itself outside a race save.
    /// </summary>
    public class RaceDifficultyInGameTests
    {
        private const string Tag = "RaceModeInGame";

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "In a race save the nine progression settings are the race's after the load; the ones stock's "
                + "difficulty window shows in a running game are grey there with the reason as tooltip, on the "
                + "section that opens hidden too; and a window that closes with all nine changed leaves them "
                + "as they were, and the setting next to them changed.")]
        public IEnumerator ProgressionSettingsHeld()
        {
            if (!RaceGate.HasRaceMark)
                InGameAssert.Skip("requires a race save");
            string reason;
            ConfigNode race = RaceSession.ReadDifficulty(RaceGate.CurrentLink, RaceFolder.ForCurrentSave(), out reason);
            if (race == null)
                InGameAssert.Skip("requires the race file the save was made with: " + reason);
            Game game = HighLogic.CurrentGame;
            GameParameters before = game.Parameters;
            GameParameters.Preset preset = before.preset;
            // One stored float: KSP's Mono works a sum out in more digits than the field keeps.
            float heat = before.Difficulty.ReentryHeatScale, moved = heat + 0.1f;
            AssertHeld(race, before, "after the load");

            MethodInfo close = AccessTools.Method(typeof(DifficultyOptionsMenu), "Dismiss", new[] { typeof(bool) });
            FieldInfo section = AccessTools.Field(typeof(DifficultyOptionsMenu), "currentSection");
            InGameAssert.IsTrue(close != null && section != null, "DifficultyOptionsMenu.Dismiss(bool) and currentSection");
            DifficultyOptionsMenu menu = DifficultyOptionsMenu.Create(
                game.Mode, game.Parameters, false, (parameters, changed) => game.Parameters = parameters);
            bool closed = false;
            try
            {
                yield return null;
                yield return null;
                foreach (string shown in new[] { "Basic", "Advanced" })
                {
                    section.SetValue(menu, shown);
                    yield return null;
                    yield return null;
                    foreach (RaceHeldControl control in RaceDifficultyHold.ControlsIn(RaceGate.CurrentLink.GameMode))
                        if (control.IsSlider == (shown == "Basic"))
                            CheckGrey(control, before.Career);
                }

                // As another mod could: the window edits the live values while it is open.
                foreach (string key in Keys())
                {
                    object owner = Owner(game.Parameters, key), now = RaceInstallFacts.ReadMember(owner, key);
                    Write(owner, key, now is bool ? !(bool)now : (object)((float)now + 0.5f));
                }
                game.Parameters.Difficulty.ReentryHeatScale = moved;
                closed = true;
                Close(close, menu, true);
                AssertHeld(race, game.Parameters, "after the window closed with all nine changed");
                InGameAssert.IsTrue(game.Parameters.Difficulty.ReentryHeatScale == moved,
                    "a setting that is not held stays the player's own");
                ParsekLog.Info(Tag, "ProgressionSettingsHeld: controls grey, nine values held mode=" + game.Mode);
            }
            finally
            {
                if (!closed)
                    Close(close, menu, false);
                game.Parameters = before;
                before.preset = preset;
                before.Difficulty.ReentryHeatScale = heat;
                ParsekRaceDifficultyHold.Hold(false);
            }
        }

        private static void CheckGrey(RaceHeldControl control, GameParameters.CareerParams career)
        {
            List<DialogGUIBase> elements = ParsekRaceLaunchHold.WindowElements();
            int at = ParsekRaceDifficultyHold.Find(elements, control, career);
            InGameAssert.IsTrue(at >= 0, "the control of " + control.Key + " in the difficulty window");
            Selectable widget = elements[at].uiItem.GetComponentInChildren<Selectable>(true);
            InGameAssert.IsTrue(widget.gameObject.activeInHierarchy, "the control of " + control.Key + " is on the shown section");
            InGameAssert.IsFalse(widget.interactable, "the control of " + control.Key + " can be used");
            InGameAssert.IsTrue(elements[at].uiItem.GetComponentsInChildren<Graphic>().All(g => g.color.a < 0.6f),
                "the control of " + control.Key + " is not grey");
            TooltipController_Text tooltip = elements[at].uiItem.GetComponent<TooltipController_Text>();
            InGameAssert.IsNotNull(tooltip, "the tooltip of " + control.Key);
            InGameAssert.IsTrue(!tooltip.RequireInteractable && tooltip.textString.EndsWith(RaceDifficultyHold.ControlTooltip,
                StringComparison.Ordinal), "the tooltip of " + control.Key + " reads '" + tooltip.textString + "'");
        }

        private static void AssertHeld(ConfigNode race, GameParameters parameters, string when)
        {
            var own = new ConfigNode();
            foreach (string key in Keys())
                RaceDifficulty.AddTo(own, new[] { key }, k => RaceInstallFacts.ReadMember(Owner(parameters, k), k));
            foreach (ConfigNode.Value value in own.values)
                InGameAssert.AreEqual(race.GetValue(value.name), value.value, value.name + " " + when);
        }

        private static IEnumerable<string> Keys()
        {
            return RaceDifficultyHold.DifficultyKeys.Concat(RaceDifficultyHold.CareerKeys).Concat(RaceDifficultyHold.AdvancedKeys);
        }

        private static object Owner(GameParameters parameters, string key)
        {
            return RaceDifficultyHold.DifficultyKeys.Contains(key) ? parameters.Difficulty
                : RaceDifficultyHold.CareerKeys.Contains(key) ? (object)parameters.Career
                : parameters.CustomParams<GameParameters.AdvancedParams>();
        }

        private static void Write(object owner, string key, object value)
        {
            FieldInfo field = owner.GetType().GetField(key);
            if (field != null)
                field.SetValue(owner, value);
            else
                owner.GetType().GetProperty(key).SetValue(owner, value, null);
        }

        private static void Close(MethodInfo close, DifficultyOptionsMenu menu, bool apply)
        {
            close.Invoke(menu, new object[] { apply });
            PopupDialog.DismissPopup(ParsekRaceLaunchHold.DifficultyDialogName);
        }
    }
}
