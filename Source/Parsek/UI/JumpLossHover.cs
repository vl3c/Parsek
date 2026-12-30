using System;

namespace Parsek
{
    /// <summary>
    /// Keeps the loss clause of the one hovered jump button
    /// (<see cref="TimeJumpManager.LossHoverBeforeJump"/>). Reading it follows every ship that may
    /// not hold its orbit across the jump, far too much for every frame, so it is read when the
    /// pointer reaches a button, when the end of its jump moves (an alarm was set), and every
    /// <see cref="RefreshSeconds"/> while the pointer stays.
    /// </summary>
    internal sealed class JumpLossHover
    {
        internal const float RefreshSeconds = 5f;
        private const double SameEndSeconds = 0.5;

        private string key;
        private double endUT;
        private float readAt;
        private string text = "";

        /// <summary>The clause last read for this button, empty when it was read for another.</summary>
        internal string TextFor(string buttonKey)
        {
            return buttonKey != null && buttonKey == key ? text : "";
        }

        /// <summary>Called while the button is hovered.</summary>
        internal void Read(string buttonKey, double jumpEndUT, float realtime, Func<double, string> lossesBefore)
        {
            if (buttonKey == null)
                return;
            if (buttonKey == key && Math.Abs(jumpEndUT - endUT) < SameEndSeconds
                && realtime >= readAt && realtime - readAt < RefreshSeconds)
                return;
            text = lossesBefore(jumpEndUT) ?? "";
            key = buttonKey;
            endUT = jumpEndUT;
            readAt = realtime;
        }
    }
}
