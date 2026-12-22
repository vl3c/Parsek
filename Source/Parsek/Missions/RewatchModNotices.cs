using System;

namespace Parsek
{
    /// <summary>
    /// Screen messages another mod posts on its own timers that a Mission Rewatch hides (owner
    /// ruling 2026-12-12, from his Steam play test: "enabled/disabled EC notifications were shown
    /// while in Rewatch ... they must not show"). The ones seen are BetterTimeWarp's (Continued,
    /// decompiled 2.3.x <c>BetterTimeWarp.Update</c>): with its "Disable EC usage at high warp
    /// rates" option on, crossing its warp index sets stock's
    /// <c>CheatOptions.InfiniteElectricity</c> and posts "Disabling EC Usage", and coming back
    /// below it clears the cheat and posts "Enabling EC Usage", both through
    /// <c>ScreenMessages.PostScreenMessage(string, float)</c>. A rewatch warps up and down all the
    /// time, so the pair kept showing. The match is the exact text, so nothing else is touched,
    /// and only while a rewatch runs: in play the mod's notice is the player's own setting. Pure.
    /// </summary>
    internal static class RewatchModNotices
    {
        internal const string BetterTimeWarpDisablingEc = "Disabling EC Usage";
        internal const string BetterTimeWarpEnablingEc = "Enabling EC Usage";

        /// <summary>Whether <paramref name="text"/> is a mod notice a running rewatch hides.</summary>
        internal static bool ShouldHide(string text, bool rewatchRunning)
        {
            if (!rewatchRunning || string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            return string.Equals(t, BetterTimeWarpDisablingEc, StringComparison.Ordinal)
                || string.Equals(t, BetterTimeWarpEnablingEc, StringComparison.Ordinal);
        }
    }
}
