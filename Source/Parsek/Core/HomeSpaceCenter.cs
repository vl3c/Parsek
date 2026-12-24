namespace Parsek
{
    /// <summary>
    /// The home space center's launch pad and runway start positions on the home world
    /// (degrees), the centres of the KSC end-of-flight exclusion circles
    /// (<c>SpawnCollisionDetector.ClassifyKscExclusionZone</c>).
    ///
    /// Immutable. The one in effect (<c>LiveHomeSpaceCenter.Current</c>) is <see cref="Stock"/>
    /// while the game's own pad and runway stand where stock puts them, and a new instance at
    /// their real position when a mod (KSC Switcher, a planet pack) moved the space center.
    /// <see cref="Version"/> is 0 for stock and differs for every other position. A reader that
    /// caches anything derived from the position keys the cache on <see cref="Version"/>.
    ///
    /// The position values and <see cref="Version"/> are readonly fields rather than
    /// properties, and <see cref="Stock"/> is built by the type initializer, so the type adds
    /// no accessor that only a test reaches.
    /// </summary>
    internal sealed class HomeSpaceCenter
    {
        /// <summary>Stock KSC launch pad latitude in degrees.</summary>
        internal const double StockPadLatitude = -0.0972;

        /// <summary>Stock KSC launch pad longitude in degrees.</summary>
        internal const double StockPadLongitude = -74.5575;

        /// <summary>
        /// Latitude in degrees of the spot stock puts a Runway launch on when the runway is fully
        /// built, 60 m in from the west threshold (measured: every vessel the committed fixtures and
        /// lane RLH-6 hold with <c>landedAt = Runway</c> and no metre driven stands at -0.048685,
        /// -74.724506). The first two levels of the building start a plane elsewhere: see
        /// <see cref="FirstLevelRunwayStartLatitude"/>.
        /// </summary>
        internal const double StockRunwayStartLatitude = -0.048685;

        /// <summary>Stock KSC runway start spot longitude in degrees.</summary>
        internal const double StockRunwayStartLongitude = -74.724506;

        /// <summary>
        /// Latitude in degrees of the start spot of a first-level Runway, a new career's, about
        /// 150 m east of the fully built one's (measured in game, lane LS-3).
        /// </summary>
        internal const double FirstLevelRunwayStartLatitude = -0.048904;

        /// <summary>First-level Runway start spot longitude in degrees.</summary>
        internal const double FirstLevelRunwayStartLongitude = -74.710160;

        /// <summary>Latitude in degrees of the start spot of a second-level Runway (measured in
        /// game, lane LS-3).</summary>
        internal const double SecondLevelRunwayStartLatitude = -0.048549;

        /// <summary>Second-level Runway start spot longitude in degrees.</summary>
        internal const double SecondLevelRunwayStartLongitude = -74.713163;

        /// <summary>The start spots of a first and second level Runway at the stock KSC.</summary>
        internal static readonly (double Latitude, double Longitude)[] LowerLevelRunwayStarts =
        {
            (FirstLevelRunwayStartLatitude, FirstLevelRunwayStartLongitude),
            (SecondLevelRunwayStartLatitude, SecondLevelRunwayStartLongitude),
        };

        /// <summary>The stock Kerbin KSC, version 0.</summary>
        internal static readonly HomeSpaceCenter Stock = new HomeSpaceCenter(
            StockPadLatitude, StockPadLongitude,
            StockRunwayStartLatitude, StockRunwayStartLongitude,
            0, 0.0);

        /// <summary>Launch pad latitude in degrees.</summary>
        internal readonly double PadLatitude;

        /// <summary>Launch pad longitude in degrees.</summary>
        internal readonly double PadLongitude;

        /// <summary>Runway start spot latitude in degrees.</summary>
        internal readonly double RunwayStartLatitude;

        /// <summary>Runway start spot longitude in degrees.</summary>
        internal readonly double RunwayStartLongitude;

        /// <summary>Identity of this position set for cache keys; 0 for <see cref="Stock"/>.</summary>
        internal readonly int Version;

        /// <summary>
        /// How far the whole space center stands turned about the planet's axis from the stock spot,
        /// in degrees east: 0 for <see cref="Stock"/>, a race's site shift, NaN for a space center that
        /// stands in any other way. Turned, every stock point keeps its latitude and has its
        /// longitude shifted by this much, and the runway start is the fully built level's, as in
        /// <see cref="Stock"/>.
        /// </summary>
        internal readonly double TurnedEastDegrees;

        internal HomeSpaceCenter(
            double padLatitude, double padLongitude,
            double runwayStartLatitude, double runwayStartLongitude,
            int version, double turnedEastDegrees = double.NaN)
        {
            PadLatitude = padLatitude;
            PadLongitude = padLongitude;
            RunwayStartLatitude = runwayStartLatitude;
            RunwayStartLongitude = runwayStartLongitude;
            Version = version;
            TurnedEastDegrees = turnedEastDegrees;
        }
    }
}
