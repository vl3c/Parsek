namespace Parsek.Tests
{
    /// <summary>
    /// The watched line's end read without the linked-old-tip lookup (no recording reads as a
    /// linked old tip), for the tests that pin the line rules.
    /// </summary>
    internal static class RewatchLineEndReads
    {
        internal static double WatchedLineEndUT(MissionProfile profile, string watchedRecordingId,
            out string lineId, out string why)
        {
            double explosionUT;
            return RewatchJumpRows.WatchedLineEndUT(profile, watchedRecordingId, null, out lineId, out why, out explosionUT);
        }
    }
}
