using System;

namespace Parsek
{
    /// <summary>
    /// The Switch-To gated replay of a vessel switch (design-far-watch.md 8.5), which the far
    /// watch hands to <see cref="FarWatchController.RequestEndThenSwitch"/> when it starts a switch
    /// itself (the end spawn, item 17). The switch-token patch registers it when Harmony applies
    /// the patches, so the far watch never names the patch types, which name the flight
    /// controller back. Null before that (the test host): the far watch then hands back with no
    /// switch.
    /// </summary>
    internal static class FarWatchSwitchReplay
    {
        private static Action<Vessel, string> gated;

        /// <summary>The replay: target and the label its log lines carry.</summary>
        internal static Action<Vessel, string> Gated => gated;

        internal static void Register(Action<Vessel, string> replay)
        {
            gated = replay;
        }
    }
}
