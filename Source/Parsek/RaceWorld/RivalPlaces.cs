using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// What a scene draws of the rivals, slot by slot: every flight of the store at its own date, and behind them
    /// one place for each recording that a rival flies again and again, which holds the copy of the flight that is
    /// under way or comes next. A slot means the same ship for as long as the scene lasts.
    /// </summary>
    internal sealed class RivalPlaces
    {
        /// <summary>How long a ship that is gone keeps its place, in game seconds, while the next one is not near: an
        /// explosion is seen to its end.</summary>
        internal const double LingerSeconds = 5.0;

        private readonly IReadOnlyList<RivalLoopShip> loops;
        private readonly RivalLaunch[] launches;
        private readonly List<RivalFlight> shown;
        private readonly int flights;
        private readonly Func<string, UnrecordedCoastBridge.BridgeBody?> bodies;
        private readonly Dictionary<(string, string), RivalFlight> flightsById = new Dictionary<(string, string), RivalFlight>();
        private int first;
        private double lastUT = double.NaN;

        internal RivalPlaces(RivalStore store, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            this.bodies = bodies;
            // In order of time: the engine goes through the slots in turn, and where a ship goes on in its next recording the one
            // that ends comes first (GhostPlaybackEngine.TryHandOverSeamGhost).
            loops = store.LoopShips.OrderBy(ship => ship.AsFlown.StartUT).ToArray();
            flights = store.Flights.Count;
            shown = store.Flights.OrderBy(flight => flight.StartUT).ToList();
            foreach (RivalFlight flight in store.Flights)
                flightsById[(flight.Header.PlayerId, flight.Header.RecordingId)] = flight;
            launches = new RivalLaunch[loops.Count];
            for (int i = 0; i < loops.Count; i++)
            {
                launches[i] = loops[i].At(double.NegativeInfinity);
                shown.Add(loops[i].AsFlown.MovedCopy(launches[i].Move, bodies, null, loops[i].Number, FlightOf));
            }
        }

        /// <summary>By slot. The list stays, what stands in the places of the loops changes in <see cref="Tick"/>.</summary>
        internal IReadOnlyList<RivalFlight> Flights => shown;

        /// <summary>Whether the slot is the place of a ship that flies again and again.</summary>
        internal bool IsLoop(int slot) => slot >= flights;

        /// <summary>Which ship of its recording the slot is: -1 for the flight itself, else the number of the looped ship.</summary>
        internal int ShipOf(int slot) => slot < flights ? -1 : loops[slot - flights].Number;

        /// <summary>
        /// Once a frame, before anything is drawn or opened: gives each place the flight the date asks for. At most
        /// one with its points and orbits is made in a frame, so a fast clock costs no more than a slow one; the
        /// places take turns. So it is with the samples of a ship that stays docked for long
        /// (<see cref="RivalFlight.KeepNear"/>).
        /// </summary>
        /// <param name="leadSeconds">As for <see cref="RivalLaneFrame.ComputeFlags"/>.</param>
        /// <param name="replaced">The slot whose ship is another one now, and the one before.</param>
        internal void Tick(double ut, double leadSeconds, Action<int, RivalFlight> replaced)
        {
            bool made = false;
            int begin = first;
            double frameSeconds = double.IsNaN(lastUT) ? 0.0 : ut - lastUT;
            lastUT = ut;
            for (int n = 0; n < launches.Length; n++)
            {
                int i = (begin + n) % launches.Length;
                RivalLaunch now = launches[i];
                RivalLaunch next = Choose(now, loops[i].At(ut), ut, leadSeconds);
                RivalFlight before = shown[flights + i];
                bool hasFiles = loops[i].AsFlown.HasPayload;
                if (next.IsSame(now) && before.HasPayload == hasFiles && !before.IsBesideAnother)
                {
                    if (!made && before.KeepNear(ut, frameSeconds))
                    {
                        made = true;
                        first = i + 1;
                    }
                    continue;
                }
                if (hasFiles && made)
                    continue;
                if (hasFiles)
                {
                    made = true;
                    first = i + 1;
                }
                launches[i] = next;
                shown[flights + i] = loops[i].AsFlown.MovedCopy(next.Move, bodies, before, loops[i].Number, FlightOf);
                shown[flights + i].KeepNear(ut, frameSeconds);
                if (!next.IsSame(now))
                    Say(loops[i], next, ut);
                replaced(flights + i, before);
            }
        }

        private RivalFlight FlightOf(string playerId, string recordingId)
            => flightsById.TryGetValue((playerId, recordingId), out RivalFlight flight) ? flight : null;

        private static RivalLaunch Choose(RivalLaunch now, RivalLaunch next, double ut, double leadSeconds)
        {
            // Under way, to come, or the last of them all.
            if (!next.Exists || next.IsSame(now))
                return now;
            bool isJustOver = now.Exists && ut >= now.EndUT && next.StartUT > now.EndUT;
            double gap = next.StartUT - now.EndUT;
            return isJustOver && ut < now.EndUT + Math.Max(Math.Min(LingerSeconds, 0.5 * gap), gap - leadSeconds) ? now : next;
        }

        private static void Say(RivalLoopShip ship, RivalLaunch next, double ut)
        {
            RivalFlightHeader flown = ship.AsFlown.Header;
            ParsekLog.InfoRateLimited(RivalFlight.LogTag, "loop-" + flown.PlayerId + flown.RecordingId + ship.Number.ToString(CultureInfo.InvariantCulture), string.Format(CultureInfo.InvariantCulture,
                "loop ship player={0} rec={1} launch={2:F0} from={3:F1} until={4:F1} ut={5:F1}" + (ship.Number > 0 ? " number={6}" : ""), flown.PlayerId, flown.RecordingId,
                next.Number, next.StartUT, next.EndUT, ut, ship.Number), 1.0);
        }
    }
}
