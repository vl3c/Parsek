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
        Continue,
    }

    /// <summary>What a player can do on a page.</summary>
    internal enum RaceSetupAct
    {
        /// <summary>Start New was pressed in the main menu.</summary>
        Open,
        Singleplayer,
        Multiplayer,
        Create,
        Join,
        Continue,
        Load,
        Back,
        Cancel,
        Escape,
    }

    /// <summary>Which page follows what. A page's task adds its page here; its button wakes by that.</summary>
    internal static class RaceSetupFlow
    {
        /// <summary>
        /// The page after <paramref name="act"/>. The same page when the act is not on it, or when it
        /// leads to a page that is not built yet: Create (R1-15) and Join (R1-17).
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
                case RaceSetupAct.Join:
                    return page;
                case RaceSetupAct.Continue:
                    return page == RaceSetupPage.Multiplayer ? RaceSetupPage.Continue : page;
                case RaceSetupAct.Load:
                    return page == RaceSetupPage.Continue ? RaceSetupPage.Closed : page;
                case RaceSetupAct.Back:
                    return page == RaceSetupPage.Continue ? RaceSetupPage.Multiplayer
                        : page == RaceSetupPage.Multiplayer ? RaceSetupPage.StartNew : page;
                case RaceSetupAct.Cancel:
                case RaceSetupAct.Escape:
                    return RaceSetupPage.Closed;
                default:
                    throw new ArgumentOutOfRangeException(nameof(act));
            }
        }

        /// <summary>Whether the act's button does anything on that page; a button that does not is greyed.</summary>
        internal static bool Leads(RaceSetupPage page, RaceSetupAct act)
        {
            return Next(page, act) != page;
        }
    }
}
