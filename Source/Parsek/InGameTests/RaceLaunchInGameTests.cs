using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI.TooltipTypes;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of a race's launch rules (multiplayer R2-08, design 7.3): stock's launch call, its
    /// launch site list and its difficulty window in a race created without the other launch sites. The
    /// xUnit suite proves the rule itself. Hosted by SITES-3-launch-rules; self-skips outside such a race.
    /// </summary>
    public class RaceLaunchInGameTests
    {
        private const string Tag = "RaceLaunchInGame";

        private static void RequireRaceWithoutOtherSites()
        {
            if (!RaceGate.HasRaceMark || !RaceLaunchRules.AlternateSitesBlocked(RaceGate.CurrentLink))
                InGameAssert.Skip("requires a race save created without the other launch sites");
        }

        [InGameTest(Category = "RaceLaunch", Scene = GameScenes.SPACECENTER,
            Description = "In a race created without the other launch sites, stock's launch call from one of "
                + "them starts nothing: no scene change, and stock's launch fields stay as they were.")]
        public IEnumerator OtherSiteLaunchRefused()
        {
            RequireRaceWithoutOtherSites();
            MethodBase launch = AccessTools.Method(typeof(FlightDriver), nameof(FlightDriver.StartWithNewLaunch));
            HarmonyLib.Patches patches = Harmony.GetPatchInfo(launch);
            bool guarded = patches != null && patches.Prefixes.Any(
                prefix => prefix.PatchMethod.DeclaringType == typeof(Parsek.Patches.RaceLaunchGuardPatch));
            // Without the guard the call below would leave the test's scene.
            InGameAssert.IsTrue(guarded, "Parsek's guard on FlightDriver.StartWithNewLaunch");

            string site = FlightDriver.LaunchSiteName, file = FlightDriver.newShipToLoadPath;
            FlightDriver.StartupBehaviours startup = FlightDriver.StartupBehaviour;
            FlightDriver.StartWithNewLaunch("no such craft", HighLogic.CurrentGame.flagURL, "Desert_Launch_Site", null);
            yield return null;
            yield return null;
            InGameAssert.AreEqual(GameScenes.SPACECENTER, HighLogic.LoadedScene, "the scene after a refused launch");
            InGameAssert.IsTrue(FlightDriver.LaunchSiteName == site && FlightDriver.newShipToLoadPath == file
                && FlightDriver.StartupBehaviour == startup, "a refused launch changed stock's launch fields");
        }

        [InGameTest(Category = "RaceLaunch", Scene = GameScenes.SPACECENTER,
            Description = "In a race created without the other launch sites, the option is off after the load, "
                + "its switch in the stock difficulty window is grey with a tooltip that says why, and a "
                + "window that closes with the option on leaves it off.")]
        public IEnumerator OtherSitesOptionHeld()
        {
            RequireRaceWithoutOtherSites();
            if (!LaunchSiteExclusionZones.IsMakingHistoryInstalled())
                InGameAssert.Skip("requires Making History: stock shows the switch only with it");
            Game game = HighLogic.CurrentGame;
            GameParameters before = game.Parameters;
            GameParameters.Preset preset = before.preset;
            InGameAssert.IsFalse(before.Difficulty.AllowOtherLaunchSites, "the option after the load");

            MethodInfo close = AccessTools.Method(typeof(DifficultyOptionsMenu), "Dismiss", new[] { typeof(bool) });
            InGameAssert.IsNotNull(close, "DifficultyOptionsMenu.Dismiss(bool)");
            DifficultyOptionsMenu menu = DifficultyOptionsMenu.Create(
                game.Mode, game.Parameters, false, (parameters, changed) => game.Parameters = parameters);
            bool closed = false;
            try
            {
                yield return null;
                yield return null;
                DialogGUIToggle option = ParsekRaceLaunchHold.FindOption();
                InGameAssert.IsNotNull(option, "the option's switch in the difficulty window");
                InGameAssert.IsFalse(option.toggle.interactable, "the option's switch can be clicked");
                TooltipController_Text tooltip = option.uiItem.GetComponent<TooltipController_Text>();
                InGameAssert.IsNotNull(tooltip, "the switch's tooltip");
                InGameAssert.IsTrue(!tooltip.RequireInteractable && tooltip.textString == RaceLaunchRules.OptionTooltip,
                    "the switch's tooltip reads '" + tooltip.textString + "'");
                // Scratch flight branch only.
                yield return new UnityEngine.WaitForSecondsRealtime(1.5f);
                UnityEngine.ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(KSPUtil.ApplicationRootPath,
                    TestCommands.TestCommandCaptureScreenshot.RelativePathFor("race-difficulty-window")));
                yield return new UnityEngine.WaitForSecondsRealtime(1f);

                // As a mod's own button could: the window edits the live values while it is open.
                game.Parameters.Difficulty.AllowOtherLaunchSites = true;
                closed = true;
                Close(close, menu, true);
                InGameAssert.IsFalse(game.Parameters.Difficulty.AllowOtherLaunchSites,
                    "the option after the window closed with it on");
                ParsekLog.Info(Tag, "OtherSitesOptionHeld: switch grey, tooltip set, value held");
            }
            finally
            {
                if (!closed)
                    Close(close, menu, false);
                game.Parameters = before;
                before.preset = preset;
                before.Difficulty.AllowOtherLaunchSites = false;
            }
        }

        private static void Close(MethodInfo close, DifficultyOptionsMenu menu, bool apply)
        {
            close.Invoke(menu, new object[] { apply });
            PopupDialog.DismissPopup(ParsekRaceLaunchHold.DifficultyDialogName);
        }

        [InGameTest(Category = "RaceLaunch", Scene = GameScenes.EDITOR,
            Description = "In a race created without the other launch sites, the editor's launch site list "
                + "holds the player's own launch pad and runway only, even with the option on: neither Making "
                + "History's sites nor, in a sandbox game, the ones a career offers after a visit.")]
        public void EditorListsOwnSitesOnly()
        {
            RequireRaceWithoutOtherSites();
            GameParameters.DifficultyParams difficulty = HighLogic.CurrentGame.Parameters.Difficulty;
            InGameAssert.IsFalse(difficulty.AllowOtherLaunchSites, "the option after the load");
            MethodInfo refill = AccessTools.Method(typeof(EditorDriver), "setupValidLaunchSites");
            InGameAssert.IsNotNull(refill, "EditorDriver.setupValidLaunchSites");
            difficulty.AllowOtherLaunchSites = true;
            try
            {
                refill.Invoke(null, null);
                string sites = string.Join(",", EditorDriver.ValidLaunchSites.ToArray());
                ParsekLog.Info(Tag, "EditorListsOwnSitesOnly: sites=" + sites);
                InGameAssert.IsTrue(EditorDriver.ValidLaunchSites.Count > 0, "the editor lists no launch site");
                foreach (string name in EditorDriver.ValidLaunchSites)
                    InGameAssert.IsTrue(name == "LaunchPad" || name == "Runway", "the editor lists " + sites);
            }
            finally
            {
                difficulty.AllowOtherLaunchSites = false;
                refill.Invoke(null, null);
            }
        }
    }
}
