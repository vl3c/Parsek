using System.Collections;
using System.Collections.Generic;
using System.Linq;
using KSP.UI;
using KSP.UI.Screens;
using Parsek.Patches;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The race's block on stock's suit window (multiplayer R5-14), driven in the Astronaut Complex. The
    /// cell gives the race gate each answer itself, only within the frames that drive the window, so it
    /// proves both halves in any save.
    /// </summary>
    public partial class FlightIntegrationTests
    {
        [InGameTest(Category = "RaceLooks", Scene = GameScenes.SPACECENTER,
            Description = "R5-14: stock's suit window offers every suit in a single-player save; in a race save it opens on the suit the kerbal wears, its suit buttons are grey with the reason on stock's suit label, a forced choice changes nothing, and the helmet button still works")]
        public IEnumerator SuitChoiceIsBlockedInARaceSaveOnly()
        {
            yield return WaitForLoadedScene(GameScenes.SPACECENTER, 15f);
            yield return WaitForAstronautComplexClosed(8f);
            KerbalRoster roster = HighLogic.CurrentGame.CrewRoster;
            ProtoCrewMember kerbal;
            using (SuppressionGuard.Crew())
                kerbal = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
            HelmetSuitPickerWindow window = null;
            try
            {
                if (!TryEnterSpaceCenterBuilding<AstronautComplexFacility>("Astronaut Complex", out _))
                    yield break;
                yield return WaitForAstronautComplex(8f);
                CrewListItem row = null;
                yield return WaitUntilTrue(() => (row = FindAstronautRow(kerbal.name)) != null,
                    "the new kerbal's row must be listed", 8f);
                window = GameDatabase.Instance.GetComponent<SuitCombos>().helmetSuitPickerWindow;
                InGameAssert.IsNotNull(window, "stock's suit window");

                RaceLink link;
                string reason;
                InGameAssert.IsTrue(RaceLinkCodec.TryRead(RaceModeTests.BuildProbeNode(), out link, out reason),
                    "the made-up race mark must read: " + reason);
                // The window and its buttons listen to clicks from their Start, a frame after each opening.
                ForOneFrame(null, () => Open(window, row, kerbal));
                yield return null;
                yield return null;
                ForOneFrame(null, () =>
                {
                    InGameAssert.IsTrue(SuitChoices(window).All(b => b.interactable), "single player: every suit button is live");
                    InGameAssert.IsFalse(Label(window).Contains(RaceSuitPicker.Reason), "single player: stock's own suit label");
                    string free = Other(window, kerbal.ComboId);
                    Choose(window, free);
                    InGameAssert.AreEqual(free, kerbal.ComboId, "single player: a choice is taken");
                });

                string race = null;
                ForOneFrame(link, () =>
                {
                    new RaceLooks(1).DressCrew(new[] { kerbal });
                    race = kerbal.ComboId;
                    // As before his first walk outside, when stock puts him in the first suit by itself.
                    kerbal.completedFirstEVA = false;
                    Open(window, row, kerbal);
                    AssertStillRaceSuit(kerbal, race, "after opening the window");
                });
                yield return null;
                yield return null;
                ForOneFrame(link, () =>
                {
                    List<Button> choices = SuitChoices(window);
                    InGameAssert.IsTrue(choices.Count > window.suitButtons.Count && choices.All(b => !b.interactable),
                        "race: every suit button is grey");
                    InGameAssert.IsTrue(Label(window).Contains(RaceSuitPicker.Reason), "race: the reason stands on the suit label");
                    Choose(window, Other(window, race));
                    AssertStillRaceSuit(kerbal, race, "after a forced choice");

                    SuitButton worn = window.suitButtons.First(s => s.KerbalSuit == kerbal.suit);
                    InGameAssert.IsTrue(worn.HelmetNeckRingButton.interactable, "race: the helmet button is live");
                    bool helmet = kerbal.hasHelmetOn;
                    worn.HelmetNeckRingButton.onClick.Invoke();
                    InGameAssert.AreEqual(!helmet, kerbal.hasHelmetOn, "race: the helmet is the player's");
                    AssertStillRaceSuit(kerbal, race, "after the helmet button");
                    InGameAssert.IsTrue(Label(window).Contains(RaceSuitPicker.Reason), "race: the reason stays after the helmet button");
                    InGameAssert.AreEqual(1, window.suitButtons[0].ComboName.text.Split('\n').Length - 1,
                        "race: the reason is written once");
                });
                yield return null;
                yield return null;
                var label = window.suitButtons[0].ComboName;
                ParsekLog.Info("InGameTest", $"RaceSuitPicker: suits={window.suitButtons.Count} choices={SuitChoices(window).Count}"
                    + $" labelWidth={label.rectTransform.rect.width:F0} labelHeight={label.rectTransform.rect.height:F0}"
                    + $" textWidth={label.preferredWidth:F0} textHeight={label.preferredHeight:F0} overflows={label.isTextOverflowing}");
            }
            finally
            {
                if (window != null)
                    window.gameObject.SetActive(false);
                using (SuppressionGuard.Crew())
                    roster.Remove(kerbal);
                CloseAstronautForOverlayTest();
            }
            yield return WaitForAstronautComplexClosed(8f);
        }

        // Drives the window with the gate's answer for this mark (null: a single-player save), then puts
        // the save's own answer back before the frame ends.
        private static void ForOneFrame(RaceLink link, System.Action drive)
        {
            RaceGateDecision before;
            if (link == null)
                RaceGate.Clear(out before);
            else
                RaceGate.Apply(new RaceGateDecision(link, false, RaceGate.ReasonRace), out before);
            try
            {
                drive();
            }
            finally
            {
                RaceGate.Apply(before, out _);
            }
        }

        // What CrewListItem's own suit button does.
        private static void Open(HelmetSuitPickerWindow window, CrewListItem row, ProtoCrewMember kerbal)
        {
            window.gameObject.SetActive(true);
            window.SetupSuitTypeButtons(row, kerbal, CrewListItem.KerbalTypes.AVAILABLE);
        }

        private static string Label(HelmetSuitPickerWindow window) => window.suitButtons[0].ComboName.text;

        private static List<Button> SuitChoices(HelmetSuitPickerWindow window)
        {
            var buttons = new List<Button>();
            foreach (SuitButton suit in window.suitButtons)
            {
                Take(buttons, suit, RaceSuitPicker.SuitButtonFields);
                Take(buttons, suit.comboSelector, RaceSuitPicker.SelectorButtonFields);
                foreach (ComboButton combo in suit.comboSelector.comboList)
                    Take(buttons, combo, RaceSuitPicker.ComboButtonFields);
            }
            return buttons;
        }

        private static void Take(List<Button> buttons, object owner, string[] fields)
        {
            foreach (string field in fields)
            {
                var button = HarmonyLib.AccessTools.Field(owner.GetType(), field)?.GetValue(owner) as Button;
                InGameAssert.IsNotNull(button, $"stock's {owner.GetType().Name}.{field}");
                buttons.Add(button);
            }
        }

        private static string Other(HelmetSuitPickerWindow window, string worn) =>
            window.suitButtons.SelectMany(s => s.comboSelector.comboList).Select(c => c.comboId).First(id => id != worn);

        private static void Choose(HelmetSuitPickerWindow window, string suit)
        {
            ComboButton combo = window.suitButtons.SelectMany(s => s.comboSelector.comboList).First(c => c.comboId == suit);
            combo.OnSuitComboSelection();
        }

        private static void AssertStillRaceSuit(ProtoCrewMember kerbal, string race, string when)
        {
            InGameAssert.AreEqual(race, kerbal.ComboId, "race: the suit " + when);
            InGameAssert.AreEqual(ProtoCrewMember.KerbalSuit.Slim, kerbal.suit, "race: the suit type " + when);
        }
    }
}
