using System;
using Object = UnityEngine.Object;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin applier for the two-phase <c>RaceSetup</c> verb; the contract is on
    /// <see cref="TestCommandRaceSetup"/>. The way to the main menu and the wait for the Space
    /// Center are <c>NewGame</c>'s, in the <c>.NewGame.cs</c> partial.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private void RaceSetupImpl(ParsedCommand cmd)
        {
            if (RefuseNewGameInGuiMock())
                return;
            RaceCreateRequest request;
            NewGameMode mode;
            NewGamePreset preset;
            string reject;
            RaceCreatePlan plan = null;
            if (TestCommandRaceSetup.TryParse(key => ArgOrNull(cmd, key), out request, out mode, out preset, out reject))
            {
                // Asked while the loaded game is still there, so a refusal costs the lane nothing. The
                // create asks all of it again at the main menu.
                Game.Modes stockMode = ToStockMode(mode);
                ParsekRaceSetup.TryPrepare(request, stockMode,
                    GameParameters.GetDefaultParameters(stockMode, ToStockPreset(preset)), out plan, out _, out reject);
            }
            if (reject != null)
            {
                ParsekLog.Warn(Tag, "racesetup rejected reason=" + reject);
                SetExecResult("REJECTED", null, reject);
                return;
            }
            LeaveForNewGame(new NewGamePending
            {
                Mode = mode,
                Preset = preset,
                Save = plan.SaveName,
                Phase = NewGamePhase.Exiting,
                Race = request,
            }, HighLogic.SaveFolder);
        }

        // At the settled main menu, in CreateAndStartNewGame's place.
        private void CreateRaceGame(NewGamePending p, double elapsed)
        {
            MainMenu menu = Object.FindObjectOfType<MainMenu>();
            Game.Modes mode = ToStockMode(p.Mode);
            RaceCreatePlan plan;
            string reason;
            // Before the call: it starts the game itself, and the next poll must read as that phase.
            p.Phase = NewGamePhase.Starting;
            p.ReadyPolls = 0;
            if (!ParsekRaceSetup.Create(p.Race, mode,
                    GameParameters.GetDefaultParameters(mode, ToStockPreset(p.Preset)),
                    TestCommandNewGame.ResolveFlagUrl(menu != null ? menu.DefaultFlagURL : null),
                    out plan, out reason))
            {
                FinishNewGame("ERROR", p, reason, elapsed);
                return;
            }
            p.Save = plan.SaveName;
            p.RaceLink = plan.Link;
        }

        /// <summary>Null when the new save's race is the one running, else the ERROR message.</summary>
        private static string CheckRaceRuns(RaceLink link)
        {
            return RaceGate.IsRaceActive && RaceGate.SameLink(RaceGate.CurrentLink, link)
                ? null
                : TestCommandRaceSetup.NotActiveReason + " gate=" + RaceGate.CurrentReason;
        }
    }
}
