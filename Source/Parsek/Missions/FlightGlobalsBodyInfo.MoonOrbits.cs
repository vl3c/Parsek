using System.Runtime.CompilerServices;

namespace Parsek
{
    internal sealed partial class FlightGlobalsBodyInfo : IMoonOrbitSource
    {
        public StationLiveOrbit ReadBodyOrbit(string bodyName)
        {
            CelestialBody body = Find(bodyName);
            return object.ReferenceEquals(body, null) ? default(StationLiveOrbit) : ReadBodyOrbitCore(body);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static StationLiveOrbit ReadBodyOrbitCore(CelestialBody body)
        {
            var live = new StationLiveOrbit { Packed = true };
            ReadOrbitInto(body.orbit, ref live);
            // The star has no orbit, so nothing it goes round.
            live.Found = !string.IsNullOrEmpty(live.Elements.bodyName);
            return live;
        }
    }
}
