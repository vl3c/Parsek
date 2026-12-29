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
        /// <summary>Makes and starts the race save at the main menu; false with a reason.</summary>
        private delegate bool RaceSetupStep(string flagUrl, out RaceSavePlan plan, out string reason);

        private void RaceSetupImpl(ParsedCommand cmd)
        {
            if (RefuseNewGameInGuiMock())
                return;
            NewGamePending pending = null;
            string reject = TestCommandRaceSetup.ParseAction(ArgOrNull(cmd, TestCommandRaceSetup.ActionKey));
            if (reject == null)
            {
                // Each asks the race's checks while the loaded game is still there, so a refusal costs
                // the lane nothing; the setup asks all of them again at the main menu.
                pending = ArgOrNull(cmd, TestCommandRaceSetup.ActionKey) == TestCommandRaceSetup.ActionJoin
                    ? PrepareRaceJoin(cmd, out reject)
                    : PrepareRaceCreate(cmd, out reject);
            }
            if (reject != null)
            {
                ParsekLog.Warn(Tag, "racesetup rejected reason=" + reject);
                SetExecResult("REJECTED", null, reject);
                return;
            }
            LeaveForNewGame(pending, HighLogic.SaveFolder);
        }

        private static Func<string, bool> AnswerUnscored(bool playUnscored)
        {
            return text =>
            {
                RaceContentCheck.LogChoice(playUnscored, ParsekRaceContentGate.SourceSeam);
                return playUnscored;
            };
        }

        private static NewGamePending PrepareRaceCreate(ParsedCommand cmd, out string reject)
        {
            RaceCreateRequest request;
            NewGameMode mode;
            NewGamePreset preset;
            RaceCreatePlan prepared;
            bool playUnscored;
            if (!TestCommandRaceSetup.TryParse(key => ArgOrNull(cmd, key), out request, out mode, out preset, out playUnscored, out reject))
                return null;
            // Every race the harness makes is a test game: its flights score although a tool flew them.
            request.TestGame = true;
            Game.Modes stockMode = ToStockMode(mode);
            GameParameters.Preset stockPreset = ToStockPreset(preset);
            GameParameters parameters = GameParameters.GetDefaultParameters(stockMode, stockPreset);
            Func<string, bool> confirm = AnswerUnscored(playUnscored);
            if (!ParsekRaceSetup.TryPrepare(request, stockMode, parameters, out prepared, out _, out reject)
                || !ParsekRaceSetup.CheckContent(prepared, parameters, confirm, out reject))
                return null;
            return new NewGamePending
            {
                Mode = mode,
                Preset = preset,
                Save = prepared.SaveName,
                Phase = NewGamePhase.Exiting,
                Race = (string flagUrl, out RaceSavePlan plan, out string reason) =>
                {
                    RaceCreatePlan created;
                    bool ok = ParsekRaceSetup.Create(request, stockMode,
                        GameParameters.GetDefaultParameters(stockMode, stockPreset), flagUrl, confirm, out created, out reason);
                    plan = created;
                    return ok;
                },
            };
        }

        // No preset: the race's own difficulty is what stock calls Custom.
        private static NewGamePending PrepareRaceJoin(ParsedCommand cmd, out string reject)
        {
            RaceJoinRequest request;
            RaceJoinPlan prepared;
            bool playUnscored;
            if (!TestCommandRaceSetup.TryParseJoin(key => ArgOrNull(cmd, key), out request, out playUnscored, out reject))
                return null;
            Func<string, bool> confirm = AnswerUnscored(playUnscored);
            if (!ParsekRaceSetup.TryPrepareJoin(request, confirm, out prepared, out reject))
                return null;
            return new NewGamePending
            {
                Mode = TestCommandNewGame.ModeFromStockName(prepared.Link.GameMode),
                Preset = NewGamePreset.None,
                Save = prepared.SaveName,
                Phase = NewGamePhase.Exiting,
                Race = (string flagUrl, out RaceSavePlan plan, out string reason) =>
                {
                    RaceJoinPlan joined;
                    bool ok = ParsekRaceSetup.Join(request, flagUrl, confirm, out joined, out reason);
                    plan = joined;
                    return ok;
                },
            };
        }

        // At the settled main menu, in CreateAndStartNewGame's place.
        private void StartRaceGame(NewGamePending p, double elapsed)
        {
            MainMenu menu = Object.FindObjectOfType<MainMenu>();
            string reason;
            // Before the call: it starts the game itself, and the next poll must read as that phase.
            p.Phase = NewGamePhase.Starting;
            p.ReadyPolls = 0;
            // One seen before, of the exit to the menu, would make the menu that is still open a failed start.
            loadSceneChangeSeen = false;
            if (!p.Race(TestCommandNewGame.ResolveFlagUrl(menu != null ? menu.DefaultFlagURL : null),
                    out p.RacePlan, out reason))
            {
                FinishNewGame("ERROR", p, reason, elapsed);
                return;
            }
            p.Save = p.RacePlan.SaveName;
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
