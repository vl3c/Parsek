using System.Globalization;

namespace Parsek
{
    /// <summary>What the far watch's per-frame liveness check read of the player ship (7.6).</summary>
    internal enum FarWatchShipLivenessVerdict
    {
        /// <summary>Nothing to check: no watch, a Mission Rewatch (no ship) or the ship already dropped.</summary>
        NotChecked = 0,
        /// <summary>The ship is alive and in the vessel list.</summary>
        Alive = 1,
        /// <summary>The ship's Unity object is destroyed (stock's <c>ProtoVessel.Clean</c>: DestroyImmediate).</summary>
        Destroyed = 2,
        /// <summary>The ship is marked DEAD.</summary>
        Dead = 3,
        /// <summary>The ship is alive but gone from <c>FlightGlobals.Vessels</c> (a removal before its destroy).</summary>
        Unlisted = 4,
    }

    /// <summary>Where a ship found gone by the liveness check goes.</summary>
    internal enum FarWatchShipGoneRoute
    {
        /// <summary>The ship-lost path (7.6): the abort, and with the drone active stock's flight-ended screen.</summary>
        ShipLost = 0,
        /// <summary>The hand-back is already switching to the watched ghost's spawned vessel: it carries on.</summary>
        KeepEndSpawnSwitch = 1,
        /// <summary>A hand-back after a spawn end: try the spawned vessel first, the ship-lost path when that is refused.</summary>
        TryEndSpawnFallback = 2,
    }

    /// <summary>Which distance a W decision reads as the ghost's distance from the player ship.</summary>
    internal enum FarWatchShipDistanceSource
    {
        /// <summary>No far watch runs: the ship is the active vessel, the engine's distance is the ship's.</summary>
        EngineDistance = 0,
        /// <summary>A far watch runs with its ship: the ghost read against the parked ship.</summary>
        ParkedShip = 1,
        /// <summary>A far watch runs with no ship (lost, removed, or a Mission Rewatch): no reading (NaN).</summary>
        NoShip = 2,
    }

    /// <summary>
    /// The far watch's ship liveness (design-far-watch.md 7.6, todo
    /// FAR-WATCH-SHIP-REMOVED-AS-KSC-DEBRIS). Stock removes some vessels with no
    /// <c>onVesselWillDestroy</c>: its KSC declutter (<c>FlightState</c>'s constructor, on every
    /// save, marks a non-commandable, non-persistent vessel LANDED in KSC or at a stock launch
    /// site for auto-clean; <c>Vessel.Update</c> then runs <c>ProtoVessel.Clean</c> once it is
    /// unloaded, which fires <c>onVesselRecovered</c>, drops the proto vessel and
    /// <c>DestroyImmediate</c>s the vessel), the vessel budget (the same auto-clean) and
    /// FinePrint's <c>ExpungeVessel</c> (RemoveVessel, then a deferred destroy). The far watch
    /// parks the player ship unloaded, so it reads the ship every frame and treats any of these as
    /// the ship lost. Pure.
    /// </summary>
    internal static class FarWatchShipLiveness
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// The verdict for one read: <paramref name="haveShipReference"/> is a reference held at
        /// all (a destroyed Unity object still counts), <paramref name="unityAlive"/> its Unity
        /// null check, <paramref name="listed"/> whether <c>FlightGlobals.Vessels</c> holds it,
        /// <paramref name="markedDead"/> its <c>Vessel.State.DEAD</c>.
        /// </summary>
        internal static FarWatchShipLivenessVerdict Classify(bool running, bool rewatch, bool haveShipReference,
            bool unityAlive, bool listed, bool markedDead)
        {
            if (!running || rewatch || !haveShipReference)
                return FarWatchShipLivenessVerdict.NotChecked;
            if (!unityAlive)
                return FarWatchShipLivenessVerdict.Destroyed;
            if (markedDead)
                return FarWatchShipLivenessVerdict.Dead;
            if (!listed)
                return FarWatchShipLivenessVerdict.Unlisted;
            return FarWatchShipLivenessVerdict.Alive;
        }

        /// <summary>Whether a verdict is the ship lost (routes into the watch's ship-lost path).</summary>
        internal static bool IsLost(FarWatchShipLivenessVerdict verdict)
        {
            return verdict == FarWatchShipLivenessVerdict.Destroyed
                || verdict == FarWatchShipLivenessVerdict.Dead
                || verdict == FarWatchShipLivenessVerdict.Unlisted;
        }

        /// <summary>
        /// The route of a ship found gone: during the hand-back a spawned vessel the watch can
        /// switch to takes the ship's place (as when the ship never loads), otherwise the ship is lost.
        /// </summary>
        internal static FarWatchShipGoneRoute DecideGoneRoute(FarWatchState state, bool endSpawnSwitchUnderway)
        {
            if (state != FarWatchState.HandoverBack)
                return FarWatchShipGoneRoute.ShipLost;
            return endSpawnSwitchUnderway ? FarWatchShipGoneRoute.KeepEndSpawnSwitch : FarWatchShipGoneRoute.TryEndSpawnFallback;
        }

        /// <summary>
        /// The ghost-to-ship distance source for the W decisions: the parked ship while a far watch
        /// runs with one, no reading while it runs without one (never the drone's distance, which
        /// is what the engine measures while the drone is the active vessel).
        /// </summary>
        internal static FarWatchShipDistanceSource ChooseDistanceSource(bool farWatchRunning, bool shipAlive)
        {
            if (!farWatchRunning)
                return FarWatchShipDistanceSource.EngineDistance;
            return shipAlive ? FarWatchShipDistanceSource.ParkedShip : FarWatchShipDistanceSource.NoShip;
        }

        /// <summary>The one ERROR line of a ship found gone by the liveness check (no destroy event came).</summary>
        internal static string FormatLostLine(FarWatchState state, uint shipPid, FarWatchShipLivenessVerdict verdict,
            bool lastPlaceKnown)
        {
            return string.Format(ic,
                "player ship lost during far watch state={0} shipPid={1} via=liveness-check verdict={2} lastPlaceKnown={3} (removed with no destroy event, e.g. stock's KSC debris cleanup)",
                state, shipPid, verdict, lastPlaceKnown);
        }
    }
}
