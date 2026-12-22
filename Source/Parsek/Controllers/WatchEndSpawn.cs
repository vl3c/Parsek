using System.Globalization;

namespace Parsek
{
    /// <summary>How a far watch ends when its watched ghost became a real vessel (design-far-watch.md item 17).</summary>
    internal enum FarWatchGhostSpawnedEnd
    {
        /// <summary>The normal hand-back to the player's ship (reason GhostSpawned).</summary>
        ReturnToShip,
        /// <summary>The ship cannot take focus back: focus goes to the spawned vessel (reason EndSpawnSwitch).</summary>
        SwitchToSpawned,
        /// <summary>Neither can take focus: the plain watch exit, whose loss paths take over.</summary>
        HandBackNoVessel,
    }

    /// <summary>Where the camera goes when a near watch's ghost became a real vessel.</summary>
    internal enum NearGhostSpawnedFocus
    {
        /// <summary>The player's own vessel holds focus: it keeps it (the watch exit already put the camera there).</summary>
        StayOnShip,
        /// <summary>The player's vessel is gone and the spawned vessel is loaded: focus goes to it.</summary>
        SwitchToSpawned,
        /// <summary>Neither: nothing to switch to; stock keeps what it has.</summary>
        NoChange,
    }

    /// <summary>
    /// The end of a watch whose ghost became a real vessel (owner ruling 2026-12-01 11:29Z, V: "i
    /// agree with fable and you; 2", replacing the 2026-11-28 17:38Z switch to the spawned vessel):
    /// the watch ends like every other watch end, the camera and control back on the player's
    /// original vessel at 1x (near watch: the plain exit; far watch: the normal hand-back), with
    /// one screen message naming the new vessel. Only when the original vessel cannot take focus
    /// back (destroyed, recovered, the hand-back switch failed) does focus go to the spawned
    /// vessel instead of aborting. Pure: no game reads.
    /// </summary>
    internal static class WatchEndSpawn
    {
        internal const string Tag = "WatchEnd";

        /// <summary>
        /// The far watch's end once the spawn is known: the ship that can take focus gets it
        /// back; otherwise the spawned vessel, when found and no gate refuses the switch;
        /// otherwise the plain exit.
        /// </summary>
        internal static FarWatchGhostSpawnedEnd DecideFarEnd(bool shipUsable, bool spawnedFound, string switchBlock)
        {
            if (shipUsable)
                return FarWatchGhostSpawnedEnd.ReturnToShip;
            if (spawnedFound && switchBlock == null)
                return FarWatchGhostSpawnedEnd.SwitchToSpawned;
            return FarWatchGhostSpawnedEnd.HandBackNoVessel;
        }

        /// <summary>
        /// The hand-back to the ship failed on a watch that ended for a spawn (the ship never
        /// loaded, the switch failed after its retry, the ship is gone): focus goes to the
        /// spawned vessel instead of the Aborted state, when it is alive and no gate refuses.
        /// </summary>
        internal static bool ShouldFallBackToSpawned(bool endedForGhostSpawn, bool spawnedAlive, string switchBlock)
        {
            return endedForGhostSpawn && spawnedAlive && switchBlock == null;
        }

        /// <summary>The near watch's focus after its ghost spawned (the exit already put the camera on the ship).</summary>
        internal static NearGhostSpawnedFocus DecideNearFocus(bool originalUsable, bool spawnedFound, bool spawnedLoaded)
        {
            if (originalUsable)
                return NearGhostSpawnedFocus.StayOnShip;
            if (spawnedFound && spawnedLoaded)
                return NearGhostSpawnedFocus.SwitchToSpawned;
            return NearGhostSpawnedFocus.NoChange;
        }

        /// <summary>
        /// The one screen message for the event, e.g. "P1 is now a real vessel in Mun orbit". The
        /// situation is stock's (<c>Vessel.Situations</c>); an unknown body reads "its body".
        /// </summary>
        internal static string FormatSpawnedMessage(string vesselName, Vessel.Situations situation, string bodyName)
        {
            string name = string.IsNullOrEmpty(vesselName) ? "The vessel" : vesselName;
            string body = string.IsNullOrEmpty(bodyName) ? "its body" : bodyName;
            CultureInfo ic = CultureInfo.InvariantCulture;
            switch (situation)
            {
                case Vessel.Situations.ORBITING:
                    return string.Format(ic, "{0} is now a real vessel in {1} orbit", name, body);
                case Vessel.Situations.LANDED:
                case Vessel.Situations.PRELAUNCH:
                    return string.Format(ic, "{0} is now a real vessel, landed on {1}", name, body);
                case Vessel.Situations.SPLASHED:
                    return string.Format(ic, "{0} is now a real vessel, splashed down on {1}", name, body);
                case Vessel.Situations.ESCAPING:
                    return string.Format(ic, "{0} is now a real vessel, escaping {1}", name, body);
                case Vessel.Situations.FLYING:
                    return string.Format(ic, "{0} is now a real vessel, flying over {1}", name, body);
                case Vessel.Situations.SUB_ORBITAL:
                    return string.Format(ic, "{0} is now a real vessel on a suborbital path over {1}", name, body);
                default:
                    return string.Format(ic, "{0} is now a real vessel near {1}", name, body);
            }
        }

        /// <summary>
        /// The Info line that goes with the message: <c>watch end: the watched ghost is now a real
        /// vessel pid=&lt;pid&gt; name='&lt;n&gt;' sit=&lt;s&gt; body=&lt;b&gt; watch=&lt;near|far&gt;
        /// focus=&lt;decision&gt; message='&lt;the screen message&gt;'</c>.
        /// </summary>
        internal static string FormatSpawnedLine(uint pid, string vesselName, Vessel.Situations situation, string bodyName,
            bool far, string focus, string message)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "watch end: the watched ghost is now a real vessel pid={0} name='{1}' sit={2} body={3} watch={4} focus={5} message='{6}'",
                pid, vesselName ?? "(none)", situation, bodyName ?? "(none)", far ? "far" : "near", focus ?? "none",
                message ?? "");
        }
    }
}
