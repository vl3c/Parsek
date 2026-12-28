using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What flies beside a ship that waits in a low orbit, or takes longer or shorter on the way
    /// (<see cref="MoonWay"/>). A dropped stage up there is carried round with it. A ship left on an orbit of its
    /// own goes on round it and stays ahead of its recording by what the launch changes, and its orbit keeps the
    /// turn it was brought up with. One that stands on the ground stays there. A stage that
    /// comes down on the planet afterwards would come down beside its place, or hang on its way: a launch that
    /// changes something leaves it out, as one with changed laps does (<see cref="LandingAfterLaps"/>).
    /// </summary>
    internal sealed class LowOrbitCompanions
    {
        /// <summary>None, for a flight that waits nowhere.</summary>
        internal static readonly LowOrbitCompanions None = new LowOrbitCompanions();

        /// <summary>From when a ship goes on alone, and the recorded instant the path of the others turns another way
        /// at there: it never flies that part.</summary>
        internal struct Left
        {
            public double FromUT;
            public double TurnsAtUT;
        }

        private readonly Dictionary<string, Left> goOn = new Dictionary<string, Left>(StringComparer.Ordinal);
        private readonly Dictionary<int, Left> goOnMembers = new Dictionary<int, Left>();
        private readonly Dictionary<int, double> stand = new Dictionary<int, double>();
        private readonly HashSet<string> standAllThrough = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<int> comeDown = new HashSet<int>();

        internal void AddGoesOn(int member, string recordingId, in Left left)
        {
            goOnMembers[member] = left;
            if (!string.IsNullOrEmpty(recordingId))
                goOn[recordingId] = left;
        }

        /// <summary>A ship that stands on the ground from <paramref name="fromUT"/> on. One that does all through the
        /// flight has its <paramref name="recordingId"/> too: nothing of it is turned.</summary>
        internal void AddStands(int member, double fromUT, string recordingId = null)
        {
            stand[member] = fromUT;
            if (!string.IsNullOrEmpty(recordingId))
                standAllThrough.Add(recordingId);
        }

        internal void AddComesDown(int index) => comeDown.Add(index);

        /// <summary>True when any ship goes on alone.</summary>
        internal bool AnyGoesOn => goOnMembers.Count > 0;

        internal bool GoesOn(int member, out Left left) => goOnMembers.TryGetValue(member, out left);

        internal bool GoesOn(string recordingId, out Left left)
        {
            left = default;
            return recordingId != null && goOn.TryGetValue(recordingId, out left);
        }

        /// <summary>True for a member that stands on the ground at recorded time <paramref name="ut"/>.</summary>
        internal bool Stands(int member, double ut) => stand.TryGetValue(member, out double fromUT) && ut >= fromUT;

        internal bool StandsAllThrough(string recordingId) => recordingId != null && standAllThrough.Contains(recordingId);

        internal bool ComesDown(int index) => comeDown.Contains(index);

        public override string ToString()
            => goOn.Count + " go on, " + stand.Count + " stand, " + comeDown.Count + " left out";
    }
}
