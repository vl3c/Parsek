namespace Parsek
{
    /// <summary>
    /// The debris limit of a race save (owner, 2026-12-26: "100 for everyone"; design 7.12), so that
    /// a long game does not slow down under the stages its player leaves behind. It is a ceiling on
    /// stock's "Max Persistent Debris" (<c>GameSettings.MAX_VESSELS_BUDGET</c>), which every player
    /// can raise or turn off in the settings of their own KSP: at each save stock drops the oldest
    /// debris vessels while the save holds more vessels, of every type, than that number.
    /// </summary>
    internal static class RaceDebrisLimit
    {
        internal const int MaxVessels = 100;

        /// <summary>Stock's "no limit"; a plain minimum would let it through.</summary>
        internal const int Unlimited = -1;

        /// <summary>The number a race save is held to: the player's own one when it is lower.</summary>
        internal static int Hold(int playersBudget)
        {
            return playersBudget == Unlimited || playersBudget > MaxVessels ? MaxVessels : playersBudget;
        }
    }
}
