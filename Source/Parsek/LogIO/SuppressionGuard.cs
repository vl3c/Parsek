namespace Parsek
{
    /// <summary>
    /// IDisposable guard for GameStateRecorder suppression flags.
    /// Use via <c>using (SuppressionGuard.Crew()) { ... }</c> to ensure
    /// the flag is put back, even on exceptions.
    /// Dispose restores the value each flag had when the guard was opened, so an inner
    /// guard nested inside an outer one (same kind or mixed) leaves the outer scope's
    /// flags on until the outer guard itself is disposed.
    /// Struct to avoid GC allocation.
    /// </summary>
    internal struct SuppressionGuard : System.IDisposable
    {
        private readonly bool crew;
        private readonly bool resource;
        private readonly bool replay;
        private readonly bool previousCrew;
        private readonly bool previousResource;
        private readonly bool previousReplay;

        private SuppressionGuard(bool crew, bool resource, bool replay)
        {
            this.crew = crew;
            this.resource = resource;
            this.replay = replay;
            previousCrew = GameStateRecorder.SuppressCrewEvents;
            previousResource = GameStateRecorder.SuppressResourceEvents;
            previousReplay = GameStateRecorder.IsReplayingActions;
        }

        /// <summary>Suppresses crew events for the scope of a using block.</summary>
        internal static SuppressionGuard Crew()
        {
            var guard = new SuppressionGuard(crew: true, resource: false, replay: false);
            GameStateRecorder.SuppressCrewEvents = true;
            return guard;
        }

        /// <summary>Suppresses resource events for the scope of a using block.</summary>
        internal static SuppressionGuard Resources()
        {
            var guard = new SuppressionGuard(crew: false, resource: true, replay: false);
            GameStateRecorder.SuppressResourceEvents = true;
            return guard;
        }

        /// <summary>Suppresses resource events and marks replay mode for the scope of a using block.</summary>
        internal static SuppressionGuard ResourcesAndReplay()
        {
            var guard = new SuppressionGuard(crew: false, resource: true, replay: true);
            GameStateRecorder.SuppressResourceEvents = true;
            GameStateRecorder.IsReplayingActions = true;
            return guard;
        }

        public void Dispose()
        {
            if (crew) GameStateRecorder.SuppressCrewEvents = previousCrew;
            if (resource) GameStateRecorder.SuppressResourceEvents = previousResource;
            if (replay) GameStateRecorder.IsReplayingActions = previousReplay;
        }
    }
}
