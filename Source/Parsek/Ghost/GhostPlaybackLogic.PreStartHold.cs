namespace Parsek
{
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// How far before its activation start a pre-start-held slot is drawn at its first point
        /// (the Mission Rewatch countdown is 10 s; the window is wider so a flight start that took
        /// a few seconds longer still shows it).
        /// </summary>
        internal const double PreStartHoldWindowSeconds = 60.0;

        /// <summary>
        /// Pure: a slot the host holds before its start is drawn standing at its first point while
        /// the clock is before its activation start and inside <see cref="PreStartHoldWindowSeconds"/>.
        /// </summary>
        internal static bool IsInPreStartHoldWindow(bool held, double currentUT, double activationStartUT)
        {
            if (!held)
                return false;
            if (double.IsNaN(currentUT) || double.IsNaN(activationStartUT)
                || double.IsInfinity(currentUT) || double.IsInfinity(activationStartUT))
                return false;
            return currentUT < activationStartUT
                && currentUT >= activationStartUT - PreStartHoldWindowSeconds;
        }
    }
}
