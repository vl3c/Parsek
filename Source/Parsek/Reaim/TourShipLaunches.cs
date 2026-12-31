using System;

namespace Parsek.Reaim
{
    /// <summary>
    /// The launches one ship of a tour flies where several are under way at once, one from each transfer window
    /// (<see cref="TourLaunches.Ships"/>): every n-th of the flight's, on the recordings of its own. One search finds
    /// the launches of all of them. What another ship's work found is news here too, told when this ship is asked next.
    /// </summary>
    internal sealed class TourShipLaunches : ISearchedLaunches
    {
        private readonly MissionTour tour;
        private readonly int ship;

        /// <param name="tour">The flight as this ship's recordings have it.</param>
        /// <param name="ship">0 for the recorded one.</param>
        internal TourShipLaunches(MissionTour tour, TourLaunches flight, int ship)
        {
            this.tour = tour;
            this.ship = ship;
            Flight = flight;
            Count = CountFound();
        }

        /// <summary>The launches of all the ships.</summary>
        internal TourLaunches Flight { get; }

        public string RootBody => Flight.RootBody;

        public int Count { get; private set; }

        private int CountFound() => Math.Max(0, (Flight.Count - ship + Flight.Ships - 1) / Flight.Ships);

        private int InFlight(int index) => ship + index * Flight.Ships;

        public double LaunchUTOf(int index) => Flight.LaunchUTOf(InFlight(index));

        public LaunchTimingEntry TimingOf(int index)
        {
            LaunchTimingEntry timing = Flight[InFlight(index)].Timing;
            timing.Path = Flight.PathOf(InFlight(index), tour);
            return timing;
        }

        public int IndexAt(double liveUT)
        {
            int last = Flight.IndexAt(liveUT);
            return last < ship ? -1 : Math.Min((last - ship) / Flight.Ships, Count - 1);
        }

        // Also of what another schedule of the same flight has found since.
        public bool IsKnownAfter(double liveUT) => IsKnownAfter(liveUT, CountFound());

        private bool IsKnownAfter(double liveUT, int count) => Flight.Ended || (count > 0 && LaunchUTOf(count - 1) > liveUT);

        public bool WorkOut(double liveUT, Func<bool> mayGoOn)
        {
            int before = Count;
            bool ended = Flight.Ended;
            while (!IsKnownAfter(liveUT, CountFound()) && mayGoOn())
                Flight.Step();
            Count = CountFound();
            return Count != before || Flight.Ended != ended;
        }
    }
}
