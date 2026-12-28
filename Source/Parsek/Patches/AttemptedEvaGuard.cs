using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// Refuses the EVA of a held kerbal that a mod starts without <c>FlightEVA.spawnEVA</c> (the
    /// cockpit hatches of FreeIva and RasterPropMonitor): subscribes
    /// <see cref="StockUiFlightCrewDecoration.OnAttemptEva"/> for the flight scene. An addon of its
    /// own, because a call from ParsekFlight would draw the stock-screen decoration types into its
    /// dependency cycle.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    internal class AttemptedEvaGuard : MonoBehaviour
    {
        void Start()
        {
            if (ParsekGameModeGate.CheckInert("AttemptedEvaGuard.Start")) // S9 game-mode gate
            {
                Destroy(this);
                return;
            }
            GameEvents.onAttemptEva.Add(OnAttemptEva);
        }

        void OnDestroy()
        {
            GameEvents.onAttemptEva.Remove(OnAttemptEva);
        }

        private void OnAttemptEva(ProtoCrewMember crew, Part fromPart, Transform airlock)
        {
            StockUiFlightCrewDecoration.OnAttemptEva(crew, fromPart);
        }
    }
}
