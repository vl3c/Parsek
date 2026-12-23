namespace Parsek
{
    public static partial class EffectiveState
    {
        /// <summary>
        /// Whether a Re-Fly is being flown. Until it is merged or given up the flights it would
        /// replace are neither settled nor gone, so nothing is shared (multiplayer design 7.5).
        /// </summary>
        internal static bool HasActiveReFlySession()
        {
            var scenario = ParsekScenario.Instance;
            // By reference, like ComputeERS: Unity's == calls a destroyed scenario null.
            return !object.ReferenceEquals(null, scenario) && scenario.ActiveReFlySessionMarker != null;
        }

        /// <summary>
        /// The id of the mission that was flown on and waits for the player to merge or discard it, or
        /// null. Its committed flights are out of ERS meanwhile, though they are not gone.
        /// </summary>
        internal static string TreeAwaitingMerge()
        {
            return PendingTreeSlot.PendingTree?.Id;
        }
    }
}
