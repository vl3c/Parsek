using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// Gives the clock jump the held-ship answer of <see cref="ClaimedVesselDisposalGate"/> and
    /// the departure note of <see cref="ParsekScenario"/>, and Warp to Time the save it makes
    /// before it leaves a flight (<see cref="SceneExitInterceptor"/>), before any scene exists. A
    /// read that fails counts as held: the jump removes the ships this answers false for. A
    /// Database reload runs it again, which installs the same three.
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
            WarpToTimeController.InstallSaveBeforeLeaving(SceneExitInterceptor.TryWritePersistentToLeaveFlight);
            WarpToTimeController.InstallLeaveAnswers(ParsekFlight.WarpRefusedNow, ParsekFlight.WarpSavedFirstText);
            ParsekLog.Verbose(ClaimedVesselDisposalGate.Tag, "Held-ship rule, lost-ship note and save before leaving a flight installed for clock jumps");
        }
    }
}
