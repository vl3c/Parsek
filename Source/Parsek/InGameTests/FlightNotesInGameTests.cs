using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof that the watch over the flown ship (multiplayer R9-03) reads what stock reads: its own recording of a few seconds, with the
    /// watch on whatever save it runs in, and dropped again.
    /// </summary>
    public class FlightNotesInGameTests
    {
        private const string Tag = "RaceStatsInGame";
        private const float FirstPointTimeoutSeconds = 10f;
        /// <summary>An orbit is noted once it held for two seconds.</summary>
        private const float FlySeconds = 4f;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = "RaceStats", Scene = GameScenes.FLIGHT,
            Description = "A recording of a few seconds with the watch over the flown ship on: the weight and the value of the ship are noted, at its "
                + "launch or in its orbit, its parts too in an orbit, and they are the ones that stock works out for it; the g-force it stood or flew under is noted.")]
        public IEnumerator TheWatchReadsWhatStockReads()
        {
            IEnumerator unpack = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpack.MoveNext())
                yield return unpack.Current;
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel vessel = FlightGlobals.ActiveVessel;
            if (flight == null || vessel == null || vessel.packed || vessel.isEVA)
                InGameAssert.Skip("requires a flight with an unpacked active ship");
            bool isOnPad = vessel.situation == Vessel.Situations.PRELAUNCH, isInOrbit = vessel.situation == Vessel.Situations.ORBITING;
            if (!isOnPad && !isInOrbit)
                InGameAssert.Skip("requires a ship on its launch pad or in an orbit: only there it is weighed");
            if (flight.IsRecording || flight.HasActiveTree)
                InGameAssert.Skip("requires no recording of its own running: this test starts and drops one");

            try
            {
                FlightRecorder.NotesOnForTesting = true;
                double weight, value;
                int parts;
                StockNumbers(vessel, out weight, out value, out parts);
                flight.StartRecording(suppressStartScreenMessage: true);
                InGameAssert.IsTrue(flight.IsRecording, "the recording did not start");
                IEnumerator point = RuntimeTests.WaitForActiveRecordingPoint(flight, FirstPointTimeoutSeconds);
                while (point.MoveNext())
                    yield return point.Current;
                yield return new WaitForSeconds(FlySeconds);
                flight.FlushRecorderIntoActiveTreeForSerialization();

                RecordingTree tree = flight.ActiveTreeForSerialization;
                Recording rec = tree.Recordings[tree.ActiveRecordingId];
                List<FlightNote> notes = rec.FlightNotes ?? new List<FlightNote>();
                ParsekLog.Info("TestRunner", Line(weight, value, parts, notes));
                IsNoted(notes, isOnPad ? FlightNoteKind.LaunchWeight : FlightNoteKind.OrbitWeight, weight, 0.001);
                IsNoted(notes, isOnPad ? FlightNoteKind.LaunchValue : FlightNoteKind.OrbitValue, value, 0.001);
                double noted, worth;
                int counted;
                InGameAssert.IsTrue(new FlightRecorder.LiveNotedShip(vessel).Weigh(out noted, out worth, out counted), "the ship could not be weighed");
                InGameAssert.AreEqual(parts, counted, "parts");
                if (isInOrbit)
                    IsNoted(notes, FlightNoteKind.OrbitParts, parts, 0);
                else
                    InGameAssert.IsTrue(FlightNoteList.Count(notes, FlightNoteKind.GForce) > 0, "the g-force on the pad is noted");
                InGameAssert.IsTrue(notes.TrueForAll(n => n.World == vessel.mainBody.name), "every note names the world the ship is at");
            }
            finally
            {
                FlightRecorder.NotesOnForTesting = false;
                RuntimeTests.DiscardActiveTreeForRuntimeTest(flight, "RaceStats test cleanup");
            }
        }

        internal static string Line(double weight, double value, int parts, List<FlightNote> notes)
        {
            return string.Format(IC, "{0}: stock weight={1:F3} value={2:F0} parts={3} notes={4}", Tag, weight, value, parts,
                string.Join(", ", notes.Select(FlightNotesCodec.Write).ToArray()));
        }

        /// <summary>As stock's recovery prices the ship and its engineer weighs it, part by part, without the clamps that stay on the ground.</summary>
        private static void StockNumbers(Vessel vessel, out double weight, out double value, out int parts)
        {
            weight = vessel.GetTotalMass();
            value = 0;
            parts = 0;
            foreach (Part part in vessel.parts)
            {
                if (part.FindModuleImplementing<LaunchClamp>() != null)
                {
                    weight -= part.mass + part.GetResourceMass();
                    continue;
                }
                float dry, fuel;
                value += ShipConstruction.GetPartCosts(new ProtoPartSnapshot(part, vessel.protoVessel), part.partInfo, out dry, out fuel);
                parts++;
            }
        }

        private static void IsNoted(List<FlightNote> notes, FlightNoteKind kind, double stock, double share)
        {
            InGameAssert.IsTrue(FlightNoteList.Count(notes, kind) == 1, kind + " is noted once");
            double noted = notes.Find(n => n.Kind == kind).Value;
            InGameAssert.IsTrue(Math.Abs(noted - stock) <= share * stock, kind + ": noted " + noted.ToString("R", IC) + ", stock " + stock.ToString("R", IC));
        }
    }
}
