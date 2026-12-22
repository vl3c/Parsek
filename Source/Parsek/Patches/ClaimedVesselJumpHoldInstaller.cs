using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// Gives the clock jump the held-ship answer of <see cref="ClaimedVesselDisposalGate"/> and
    /// the departure note of <see cref="ParsekScenario"/> before any scene exists. A read that fails counts as held: the jump removes the ships
    /// this answers false for. A Database reload runs it again, which installs the same two.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public class ClaimedVesselJumpHoldInstaller : MonoBehaviour
    {
        void Awake()
        {
            Install();
            Destroy(gameObject);
        }

        internal static void Install()
        {
            TimeJumpManager.InstallShipHeldRule((v, site) =>
                ClaimedVesselDisposalGate.IsHeldLive(v, site, out _, failureMeansHeld: true));
            TimeJumpManager.InstallShipLostNote(ParsekScenario.NoteUnrecordedVesselDestroyed);
            ParsekLog.Verbose(ClaimedVesselDisposalGate.Tag, "Held-ship rule and lost-ship note for clock jumps installed");
        }
    }
}
