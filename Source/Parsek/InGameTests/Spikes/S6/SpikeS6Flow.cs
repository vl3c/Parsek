using System;

namespace Parsek.InGameTests.Spikes.S6
{
    // R0 spike branch only (mp/spike-s6, never merged). Which page follows which button. Pure.

    internal enum SpikeS6Page { Closed, StartNew, Stock, Multiplayer, CreateOne, CreateTwo, Join, Continue, Difficulty }

    internal enum SpikeS6Act { Open, Singleplayer, Multiplayer, Create, Join, Continue, Next, Back, Cancel, Escape, Difficulty, PanelClosed, Leave }

    internal static class SpikeS6Flow
    {
        /// <summary>
        /// The page after a press; the same page when that button is not on it. Escape closes any
        /// page: stock's PopupDialog dismisses itself on Escape whatever the page does.
        /// </summary>
        internal static SpikeS6Page Next(SpikeS6Page page, SpikeS6Act act)
        {
            switch (act)
            {
                // Nothing tells us when stock's own dialog closed, so Start New always opens the first page.
                case SpikeS6Act.Open: return page == SpikeS6Page.Closed || page == SpikeS6Page.Stock ? SpikeS6Page.StartNew : page;
                case SpikeS6Act.Singleplayer: return page == SpikeS6Page.StartNew ? SpikeS6Page.Stock : page;
                case SpikeS6Act.Multiplayer: return page == SpikeS6Page.StartNew ? SpikeS6Page.Multiplayer : page;
                case SpikeS6Act.Create: return page == SpikeS6Page.Multiplayer ? SpikeS6Page.CreateOne : page;
                case SpikeS6Act.Join: return page == SpikeS6Page.Multiplayer ? SpikeS6Page.Join : page;
                case SpikeS6Act.Continue: return page == SpikeS6Page.Multiplayer ? SpikeS6Page.Continue : page;
                case SpikeS6Act.Next: return page == SpikeS6Page.CreateOne ? SpikeS6Page.CreateTwo : page;
                case SpikeS6Act.Difficulty: return page == SpikeS6Page.CreateOne ? SpikeS6Page.Difficulty : page;
                case SpikeS6Act.PanelClosed: return page == SpikeS6Page.Difficulty ? SpikeS6Page.CreateOne : page;
                case SpikeS6Act.Back:
                    switch (page)
                    {
                        case SpikeS6Page.Multiplayer: return SpikeS6Page.StartNew;
                        case SpikeS6Page.CreateOne:
                        case SpikeS6Page.Join:
                        case SpikeS6Page.Continue: return SpikeS6Page.Multiplayer;
                        case SpikeS6Page.CreateTwo: return SpikeS6Page.CreateOne;
                        default: return page;
                    }
                case SpikeS6Act.Cancel:
                case SpikeS6Act.Escape:
                case SpikeS6Act.Leave:
                    // With the panel up its own Cancel and Escape come back as PanelClosed.
                    return page == SpikeS6Page.Difficulty ? page : SpikeS6Page.Closed;
                default: throw new ArgumentOutOfRangeException(nameof(act));
            }
        }

        /// <summary>
        /// Our MAIN_MENU lock is held while one of our pages is up or the panel stands in for it.
        /// Stock's own dialog holds stock's lock.
        /// </summary>
        internal static bool HoldsLock(SpikeS6Page page) => page != SpikeS6Page.Closed && page != SpikeS6Page.Stock;
    }
}
