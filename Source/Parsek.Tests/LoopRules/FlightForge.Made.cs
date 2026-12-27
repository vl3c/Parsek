using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight is worked out once per test process. To find its times and ways is most of what it costs to forge one (half of all
    /// the time of the loop rule tests), it comes out the same every time, and the tables, the map tests and the hand-over tests fly
    /// the same ones. What is kept is what was found: the pieces, events and stations. <see cref="ForgeWriter"/> writes the
    /// recordings of it anew for every caller, who may change them, and the pieces and stations are the caller's own as well.
    /// </summary>
    internal sealed partial class FlightForge
    {
        private sealed class Made
        {
            internal ForgeSky Sky;
            internal List<Piece> Pieces;
            internal List<ForgedEvent> Events;
            internal List<ForgedStation> Stations;
            internal List<double> ProbesAt;
            /// <summary>The stops as they stand afterwards: one met again takes its station's body and place.</summary>
            internal (string Body, double Lat, double Lon)[] Stops;

            /// <summary>The same with pieces and stations of its own.</summary>
            internal Made Copy()
            {
                Dictionary<ForgedStation, ForgedStation> own = Stations.ToDictionary(s => s, s => s.Copy());
                return new Made
                {
                    Sky = Sky, Events = Events.ToList(), Stations = Stations.Select(s => own[s]).ToList(), ProbesAt = ProbesAt.ToList(), Stops = Stops,
                    Pieces = Pieces.Select(p =>
                    {
                        Piece c = p.Copy();
                        c.Station = p.Station == null ? null : own[p.Station];
                        return c;
                    }).ToList(),
                };
            }
        }

        private static readonly Dictionary<(string World, string Asked), Made> made = new Dictionary<(string, string), Made>();

        // The bodies the kept flights are worked out among: one world for all that have the same numbers, not one for each flight.
        private static readonly Dictionary<string, LoopWorld> worldOf = new Dictionary<string, LoopWorld>(StringComparer.Ordinal);

        private static readonly FieldInfo[] stopFields = typeof(Stop).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        /// <summary>Everything that is asked for, every digit of it.</summary>
        internal static string Asked(double notBeforeUT, bool takesLevel, IEnumerable<Stop> stops)
        {
            string Text(object v) => v is double d ? d.ToString("R", CultureInfo.InvariantCulture)
                : v is double[] all ? string.Join(";", all.Select(x => x.ToString("R", CultureInfo.InvariantCulture)))
                : Convert.ToString(v, CultureInfo.InvariantCulture);
            return Text(notBeforeUT) + " " + takesLevel + "|" + string.Join("|", stops.Select(s => string.Join(",", stopFields.Select(f => Text(f.GetValue(s))))));
        }

        private static Made Work(LoopWorld world, double notBeforeUT, bool takesLevel, Stop[] stops)
        {
            // A test shakes the edge places by a rounding error: another flight.
            var key = (world.Numbers + " " + ForgeTransfer.ShakeForTesting.ToString("R", CultureInfo.InvariantCulture), Asked(notBeforeUT, takesLevel, stops));
            if (!made.TryGetValue(key, out Made m))
            {
                if (!worldOf.TryGetValue(world.Numbers, out LoopWorld bodies))
                    worldOf[world.Numbers] = bodies = world;
                var f = new FlightForge(bodies, stops) { level = takesLevel ? LevelMetersPerSecond : 0.0 };
                f.Fly(notBeforeUT);
                made[key] = m = new Made
                {
                    Sky = f.sky, Pieces = f.pieces, Events = f.events, Stations = f.stations, ProbesAt = f.probesAt,
                    Stops = stops.Select(s => (s.Body, s.Lat, s.Lon)).ToArray(),
                };
            }
            for (int i = 0; i < stops.Length; i++)
                (stops[i].Body, stops[i].Lat, stops[i].Lon) = m.Stops[i];
            return m.Copy();
        }
    }
}
