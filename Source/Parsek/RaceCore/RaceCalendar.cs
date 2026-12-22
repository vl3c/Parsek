namespace Parsek
{
    /// <summary>
    /// The race's calendar (design 6.6): how long a displayed day is, and the rule that game dates
    /// are compared to the exact second. Display only, so the calendar itself is never refused here.
    /// </summary>
    internal static class RaceCalendar
    {
        internal const string Kerbin = "KERBIN";
        internal const string Earth = "EARTH";

        /// <summary>False for a race that compares dates in a unit this build does not know.</summary>
        internal static bool TryAcceptDateRule(string dateUnit, out string reason)
        {
            reason = dateUnit == RaceFormat.DateUnitSecond ? null : RaceSetupReasons.DateUnitNotSecond;
            return reason == null;
        }
    }
}
