using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Pure half of <c>UiAction op=warp window=spawncontrol slow=&lt;ms&gt;</c>: the game runs at a low frame rate
    /// for <see cref="SlowSeconds"/>, each frame held for that long, and the button is pressed in the last of
    /// those frames after ALL of its physics steps and before any <c>Update</c>, which is where Unity hands a
    /// window its clicks. Without the arg the press comes after one physics step.
    /// <para>Stock runs several steps of 0.02 s in one frame up to its "Max Physics Delta-Time per Frame"; the
    /// press raises that to <see cref="MaxDeltaSeconds"/>, the slider's own upper end, and puts it back.</para>
    /// </summary>
    internal static class TestCommandUiWarpSlow
    {
        internal const string SlowArg = "slow";
        internal const string SlowArgInvalidReason = "warp-slow-arg-invalid";

        /// <summary>Two physics steps in a frame at least, and four frames a second at worst.</summary>
        internal const int MinMs = 40;
        internal const int MaxMs = 250;

        /// <summary>Longer than two of the window's own scans, so its rows are read at this frame rate too.</summary>
        internal const double SlowSeconds = 5.0;
        internal const float MaxDeltaSeconds = 0.12f;

        /// <summary>True for no arg (<paramref name="ms"/> 0) or a whole number in range.</summary>
        internal static bool TryParse(IDictionary<string, string> args, out int ms)
        {
            ms = 0;
            if (args == null || !args.TryGetValue(SlowArg, out string raw))
                return true;
            return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out ms)
                && ms >= MinMs && ms <= MaxMs;
        }

        internal static string FormatLine(int ms, int frames, int steps, double orbitUT, double clockUT)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return "uiaction warp slow=" + ms.ToString(ic) + "ms frames=" + frames.ToString(ic)
                + " physicsStepsInFrame=" + steps.ToString(ic) + " pressUT=" + clockUT.ToString("F2", ic)
                + " lastUpdateUT=" + orbitUT.ToString("F2", ic);
        }
    }
}
