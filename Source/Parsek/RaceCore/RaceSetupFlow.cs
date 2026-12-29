using System;

namespace Parsek
{
    /// <summary>The page the race setup windows show (multiplayer plan R1-14).</summary>
    internal enum RaceSetupPage
    {
        /// <summary>None of ours is open.</summary>
        Closed,
        /// <summary>What Start New opens: Singleplayer or Multiplayer.</summary>
        StartNew,
        Multiplayer,
        /// <summary>The first page of Create: the names, the type of game, the end and the folder.</summary>
        CreateGame,
        /// <summary>The second one: the gameplay mods of the game.</summary>
        CreateMods,
        /// <summary>The third one: the creator's look and the rules.</summary>
        CreateRules,
        /// <summary>The first page of Join: the shared folder.</summary>
        JoinFolder,
        /// <summary>The second one: the game found there and the player's seat in it.</summary>
        JoinSeat,
        Continue,
        /// <summary>In a running game, from Settings: another shared folder.</summary>
        ChangeFolder,
        /// <summary>In a running game, from Settings: another name or look.</summary>
        ChangePlayer,
        /// <summary>In a running game, at the end of a stage: what next.</summary>
        StageEnd,
        /// <summary>The end of the next stage.</summary>
        NewStage,
        /// <summary>The player stops, and the last standing goes out.</summary>
        Stopping,
    }

    /// <summary>What a player can do on a page.</summary>
    internal enum RaceSetupAct
    {
        /// <summary>Start New was pressed in the main menu.</summary>
        Open,
        Singleplayer,
        Multiplayer,
        Create,
        JoinGame,
        Continue,
        /// <summary>To the next page of Create or Join, once this one holds.</summary>
        Next,
        /// <summary>The game of a create, a join or a start over is running.</summary>
        Started,
        Load,
        ChangeFolder,
        ChangePlayer,
        /// <summary>What a page of a running game changed is kept.</summary>
        Saved,
        WhatNext,
        NewStage,
        Stop,
        /// <summary>What the player flew is out, and the game goes to the main menu.</summary>
        Stopped,
        Back,
        Cancel,
        Escape,
    }

    /// <summary>Which page follows what. A page's task adds its page here; its button wakes by that.</summary>
    internal static class RaceSetupFlow
    {
        /// <summary>
        /// The page after <paramref name="act"/>. The same page when the act is not on it, or when it
        /// leads to a page that is not built.
        /// </summary>
        internal static RaceSetupPage Next(RaceSetupPage page, RaceSetupAct act)
        {
            switch (act)
            {
                case RaceSetupAct.Open:
                    return page == RaceSetupPage.Closed ? RaceSetupPage.StartNew : page;
                case RaceSetupAct.Singleplayer:
                    return page == RaceSetupPage.StartNew ? RaceSetupPage.Closed : page;
                case RaceSetupAct.Multiplayer:
                    return page == RaceSetupPage.StartNew ? RaceSetupPage.Multiplayer : page;
                case RaceSetupAct.Create:
                    return page == RaceSetupPage.Multiplayer ? RaceSetupPage.CreateGame : page;
                case RaceSetupAct.JoinGame:
                    return page == RaceSetupPage.Multiplayer ? RaceSetupPage.JoinFolder : page;
                case RaceSetupAct.Next:
                    return page == RaceSetupPage.CreateGame ? RaceSetupPage.CreateMods
                        : page == RaceSetupPage.CreateMods ? RaceSetupPage.CreateRules
                        : page == RaceSetupPage.JoinFolder ? RaceSetupPage.JoinSeat : page;
                case RaceSetupAct.Started:
                    return page == RaceSetupPage.CreateRules || page == RaceSetupPage.JoinSeat ? RaceSetupPage.Closed : page;
                case RaceSetupAct.Continue:
                    return page == RaceSetupPage.Multiplayer ? RaceSetupPage.Continue : page;
                case RaceSetupAct.Load:
                    return page == RaceSetupPage.Continue ? RaceSetupPage.Closed : page;
                case RaceSetupAct.ChangeFolder:
                    return page == RaceSetupPage.Closed ? RaceSetupPage.ChangeFolder : page;
                case RaceSetupAct.ChangePlayer:
                    return page == RaceSetupPage.Closed ? RaceSetupPage.ChangePlayer : page;
                case RaceSetupAct.Saved:
                    return page == RaceSetupPage.ChangeFolder || page == RaceSetupPage.ChangePlayer || page == RaceSetupPage.NewStage
                        || page == RaceSetupPage.StageEnd ? RaceSetupPage.Closed : page;
                case RaceSetupAct.WhatNext:
                    return page == RaceSetupPage.Closed ? RaceSetupPage.StageEnd : page;
                case RaceSetupAct.NewStage:
                    return page == RaceSetupPage.StageEnd ? RaceSetupPage.NewStage : page;
                case RaceSetupAct.Stop:
                    return page == RaceSetupPage.StageEnd ? RaceSetupPage.Stopping : page;
                case RaceSetupAct.Stopped:
                    return page == RaceSetupPage.Stopping ? RaceSetupPage.Closed : page;
                case RaceSetupAct.Back:
                    return Before(page);
                case RaceSetupAct.Cancel:
                case RaceSetupAct.Escape:
                    return RaceSetupPage.Closed;
                default:
                    throw new ArgumentOutOfRangeException(nameof(act));
            }
        }

        private static RaceSetupPage Before(RaceSetupPage page)
        {
            switch (page)
            {
                case RaceSetupPage.Multiplayer:
                    return RaceSetupPage.StartNew;
                case RaceSetupPage.CreateGame:
                case RaceSetupPage.JoinFolder:
                case RaceSetupPage.Continue:
                    return RaceSetupPage.Multiplayer;
                case RaceSetupPage.CreateMods:
                    return RaceSetupPage.CreateGame;
                case RaceSetupPage.CreateRules:
                    return RaceSetupPage.CreateMods;
                case RaceSetupPage.JoinSeat:
                    return RaceSetupPage.JoinFolder;
                case RaceSetupPage.NewStage:
                    return RaceSetupPage.StageEnd;
                default:
                    return page;
            }
        }

        /// <summary>Whether the act's button does anything on that page; a button that does not is greyed.</summary>
        internal static bool Leads(RaceSetupPage page, RaceSetupAct act)
        {
            return Next(page, act) != page;
        }
    }
}
