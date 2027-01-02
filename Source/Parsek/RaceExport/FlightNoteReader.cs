using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What the running game noted of the flown ship: a walk has nothing to do with it, so it is taken over at the end.</summary>
    internal sealed class FlightNoteReader : FlightReader
    {
        internal override void End()
        {
            List<FlightNote> notes = Read.Rec.FlightNotes;
            for (int i = 0; i < (notes?.Count ?? 0); i++)
            {
                FlightNote note = notes[i];
                switch (note.Kind)
                {
                    case FlightNoteKind.LaunchWeight: Facts.WeightAtLaunch = First(Facts.WeightAtLaunch, note.Value); break;
                    case FlightNoteKind.LaunchValue: Facts.ValueAtLaunch = First(Facts.ValueAtLaunch, note.Value); break;
                    case FlightNoteKind.OrbitWeight: Weigh(note, (ref FlightWeighing w) => w.Weight = note.Value); break;
                    case FlightNoteKind.OrbitValue: Weigh(note, (ref FlightWeighing w) => w.Value = note.Value); break;
                    case FlightNoteKind.OrbitParts: Weigh(note, (ref FlightWeighing w) => w.Parts = (int)note.Value); break;
                    case FlightNoteKind.LandedWeight: Facts.LandedWeights.Add(StepOf(note)); break;
                    case FlightNoteKind.Touchdown: Facts.Touches.Add(StepOf(note)); break;
                    default: BestOf(note.Kind)?.Add(note.UT, note.Value); break;
                }
            }
        }

        private StatSteps BestOf(FlightNoteKind kind)
        {
            switch (kind)
            {
                case FlightNoteKind.GForce: return Facts.TopGForce;
                case FlightNoteKind.Thrust: return Facts.TopThrust;
                case FlightNoteKind.Antennas: return Facts.MostAntennas;
                case FlightNoteKind.Hottest: return Facts.HottestReading;
                case FlightNoteKind.Coldest: return Facts.ColdestReading;
                case FlightNoteKind.Pressure: return Facts.TopPressure;
                case FlightNoteKind.Gravity: return Facts.TopGravity;
                case FlightNoteKind.Signal: return Facts.FarthestSignal;
                case FlightNoteKind.Ore: return Facts.RichestOre;
                case FlightNoteKind.Transmission: return Facts.MostScienceSent;
                default: return null;
            }
        }

        private delegate void Put(ref FlightWeighing weighing);

        /// <summary>Weight, value and parts of one moment are three notes of one date; a full list may have lost one of them.</summary>
        private void Weigh(FlightNote note, Put put)
        {
            int at = Facts.OrbitWeighings.FindIndex(w => w.UT == note.UT && w.World == note.World);
            FlightWeighing weighing = at >= 0 ? Facts.OrbitWeighings[at] : new FlightWeighing { UT = note.UT, World = note.World, Weight = double.NaN, Value = double.NaN };
            put(ref weighing);
            if (at >= 0)
                Facts.OrbitWeighings[at] = weighing;
            else
                Facts.OrbitWeighings.Add(weighing);
        }

        private static double First(double had, double value) => double.IsNaN(had) ? value : had;

        private static StatStep StepOf(FlightNote note) => new StatStep { UT = note.UT, Value = note.Value };
    }
}
