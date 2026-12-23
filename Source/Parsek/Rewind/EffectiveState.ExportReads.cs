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
    }
}
