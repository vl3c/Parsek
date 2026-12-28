using System;
using System.Collections.Generic;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A cockpit hatch of FreeIva or RasterPropMonitor and a kerbal a committed flight holds (todo
    /// COCKPIT-HATCH-SKIPS-THE-KERBAL-HOLD). The mods never call <c>FlightEVA.spawnEVA</c>: they
    /// clear <c>overrideEVA</c>, fire <c>GameEvents.onAttemptEva</c> and go on unless a listener
    /// set the flag. The cell does the same up to that check, so nobody leaves the ship.
    /// </summary>
    public class CockpitHatchEvaInGameTests
    {
        [InGameTest(Category = "CrewReservation", Scene = GameScenes.FLIGHT,
            Description = "A mod's cockpit hatch: the EVA of a kerbal held by a committed flight is refused through onAttemptEva, a free kerbal's is not, and the stock EVA of the held one is refused once")]
        public void CockpitHatchEva_OfAHeldKerbal_IsRefused()
        {
            Vessel ship = FlightGlobals.ActiveVessel;
            FlightEVA eva = FlightEVA.fetch;
            Part part = null;
            if (ship != null)
                foreach (Part p in ship.parts)
                    if (p.airlock != null && p.protoModuleCrew.Count > 0) { part = p; break; }
            if (eva == null || part == null) InGameAssert.Skip("needs a crewed part with a hatch");
            ProtoCrewMember crew = part.protoModuleCrew[0];
            int crewBefore = part.protoModuleCrew.Count;

            var titles = new List<string>();
            Func<string, bool> savedHeld = StockUiFlightCrewDecoration.HeldKerbalProviderForTesting;
            Func<uint, string, bool> savedContinues = StockUiFlightCrewDecoration.VesselContinuesProviderForTesting;
            Action<string, string, string> savedDialog = CommittedActionDialog.TestHookForTesting;
            try
            {
                CommittedActionDialog.TestHookForTesting = (title, reason, detail) => titles.Add(title);
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = (pid, guid) => false;

                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => false;
                InGameAssert.IsFalse(AttemptAsAModHatch(eva, crew, part), "the EVA of a free kerbal was refused");
                InGameAssert.AreEqual(0, titles.Count, "a free kerbal's EVA raised a dialog");

                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = name => name == crew.name;
                InGameAssert.IsTrue(AttemptAsAModHatch(eva, crew, part), "the EVA of a held kerbal was not refused");
                InGameAssert.AreEqual(1, titles.Count, "the refusal raises one dialog");

                InGameAssert.IsTrue(eva.spawnEVA(crew, part, part.airlock, false) == null, "stock's EVA of a held kerbal went ahead");
                InGameAssert.AreEqual(2, titles.Count, "stock's refused EVA raises one dialog of its own");
                InGameAssert.AreEqual(crewBefore, part.protoModuleCrew.Count, "a kerbal left the part");
            }
            finally
            {
                eva.overrideEVA = false;
                StockUiFlightCrewDecoration.HeldKerbalProviderForTesting = savedHeld;
                StockUiFlightCrewDecoration.VesselContinuesProviderForTesting = savedContinues;
                CommittedActionDialog.TestHookForTesting = savedDialog;
            }
            ParsekLog.Info("TestRunner", "Cockpit hatch EVA of held '" + crew.name + "' refused, free one allowed");
        }

        private static bool AttemptAsAModHatch(FlightEVA eva, ProtoCrewMember crew, Part part)
        {
            eva.overrideEVA = false;
            GameEvents.onAttemptEva.Fire(crew, part, part.airlock);
            return eva.overrideEVA;
        }
    }
}
