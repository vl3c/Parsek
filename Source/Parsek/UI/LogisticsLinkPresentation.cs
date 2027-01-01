namespace Parsek
{
    /// <summary>
    /// The detail-panel note of a round-trip linked route (M4c). The player can no longer
    /// link routes (owner ruling 2027-01-01): only a pair from an older save shows it, with
    /// its Unlink button. Unity-free and side-effect-free.
    /// </summary>
    internal static class LogisticsLinkPresentation
    {
        /// <summary>
        /// The detail-panel pairing note shown when a route is round-trip linked,
        /// naming the partner. A null/empty partner name renders as
        /// <c>&lt;unnamed&gt;</c> so the note is never blank.
        /// </summary>
        internal static string FormatLinkedNote(string partnerName)
        {
            string name = string.IsNullOrEmpty(partnerName) ? "<unnamed>" : partnerName;
            return $"Round-trip linked to '{name}' (alternates: runs only after its partner completes a run).";
        }
    }
}
