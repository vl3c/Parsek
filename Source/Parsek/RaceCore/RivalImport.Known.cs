namespace Parsek
{
    internal sealed partial class RivalImport
    {
        /// <summary>
        /// Gives a run that imports nothing, one in a flight among them, the verdicts of the last import of this visit
        /// of the save: its board would lose the rivals without them.
        /// </summary>
        internal void FillKnown(SyncResult result)
        {
            if (Poll != null)
                Fill(result);
        }
    }
}
