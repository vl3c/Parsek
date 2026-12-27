using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        private readonly PlainLoopReader loopReader = new PlainLoopReader();
        // What the rows were made of, the rows and their text.
        private IReadOnlyList<PlainLoop> loopsOf;
        private List<StandingLoop> loops;
        private string loopsText;
        private double loopsUT = double.NegativeInfinity;
        private int timesWentBack;

        /// <summary>How the game draws a looped ship on past its recording, given by the entry layer: this module may not name it.</summary>
        internal Func<Recording, double, Recording, Recording> DrawnOn { set => loopReader.DrawnOn = value; }

        public string LoopsToken()
        {
            // With the clock's steps back: they end rows, and the plan can be the same after one.
            return Loops() == null ? null : timesWentBack.ToString(CultureInfo.InvariantCulture) + " " + loopsText;
        }

        /// <summary>
        /// The loops of the scene that runs that another game can draw, as rows with no dates of their beginning and
        /// end: <see cref="LoopRows"/> gives them those. Null in a scene that plans none.
        /// </summary>
        private PublicLoops Loops()
        {
            double nowUT;
            IReadOnlyList<PlainLoop> plain = loopReader.Read(out nowUT);
            if (plain == null)
                return null;
            if (nowUT < loopsUT - 1.0)
                timesWentBack++;
            loopsUT = nowUT;
            if (!ReferenceEquals(plain, loopsOf))
            {
                loops = new List<StandingLoop>();
                foreach (PlainLoop loop in plain)
                {
                    var row = new StandingLoop { TreeId = loop.TreeId, FirstUT = loop.FirstUT, EverySeconds = loop.EverySeconds, StartUT = loop.StartUT };
                    foreach (PlainLoopShip ship in loop.Ships)
                        row.Ships.Add(new StandingLoopShip { RecordingId = ship.RecordingId, StartUT = ship.StartUT, EndUT = ship.EndUT, DrawnUntilUT = ship.DrawnUntilUT });
                    loops.Add(row);
                }
                loopsText = StandingCodec.LoopsText(loops);
                loopsOf = plain;
            }
            return new PublicLoops(nowUT, loops);
        }
    }
}
