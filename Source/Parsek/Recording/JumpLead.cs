namespace Parsek
{
    /// <summary>How long before an event a rewind or a jump to it ends, so the player sees it come.</summary>
    internal static class JumpLead
    {
        internal const double Seconds = 15.0;

        /// <summary>No jump goes to just before this event any more: it is due within the lead, or past.</summary>
        internal static bool IsWithin(double eventUT, double currentUT) => !(eventUT - Seconds > currentUT);
    }
}
