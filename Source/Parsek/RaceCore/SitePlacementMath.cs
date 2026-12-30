using System;

namespace Parsek
{
    /// <summary>
    /// Where the pieces of a space center go when it stands at another site. Every site is the stock
    /// KSC turned about Kerbin's axis (<see cref="SiteRow.LongitudeShift"/>) and raised or lowered
    /// (<see cref="SiteRow.HeightAboveStockMeters"/>), so compass headings and distances hold.
    ///
    /// <para>The frame is the terrain sphere's own, in which stock stores both the ground patch's
    /// and the city's position: +y is the north pole, +x longitude 0, +z longitude 90 east
    /// (decompiled KSP 1.12.5, <c>LatLon.GetRelSurfaceNVector</c>).</para>
    /// </summary>
    internal static class SitePlacementMath
    {
        /// <summary>Turns a point of that frame <paramref name="degreesEast"/> about the pole. Its y
        /// does not change.</summary>
        internal static void TurnEast(double x, double z, double degreesEast, out double turnedX, out double turnedZ)
        {
            double r = degreesEast * Math.PI / 180.0, cos = Math.Cos(r), sin = Math.Sin(r);
            turnedX = x * cos - z * sin;
            turnedZ = x * sin + z * cos;
        }

        /// <summary>The place at site <paramref name="to"/> of a point that rides the space center
        /// standing at <paramref name="from"/>.</summary>
        internal static void ToSite(double x, double y, double z, SiteRow from, SiteRow to,
            out double movedX, out double movedY, out double movedZ)
        {
            TurnEast(x, z, to.LongitudeShift - from.LongitudeShift, out movedX, out movedZ);
            double r = Math.Sqrt(x * x + y * y + z * z);
            double grow = (r + to.HeightAboveStockMeters - from.HeightAboveStockMeters) / r;
            movedX *= grow;
            movedY = y * grow;
            movedZ *= grow;
        }

        /// <summary>The longitude <paramref name="degreesEast"/> of another, from -180 to 180.</summary>
        internal static double LongitudeEast(double longitude, double degreesEast)
            => LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(longitude + degreesEast, 0.0);

        /// <summary>
        /// Stock's Space Center camera starts at a fixed height that is right for the stock place alone, so it goes down
        /// by what the site is higher. Kopernicus' starts at minus the space center's own height above the sea
        /// (its patch of <c>SpaceCenterCamera2.Start</c>), so it is down already, and going down again puts the view under the ground.
        /// </summary>
        /// <param name="cameraHeight">The camera's <c>altitudeInitial</c>.</param>
        /// <param name="centerHeight">Of the space center where it stands now, above the sea.</param>
        /// <param name="metersUp">What the site is higher than the stock one.</param>
        internal static double CameraDrop(double cameraHeight, double centerHeight, double metersUp)
            => Math.Abs(cameraHeight + centerHeight) < 1.0 ? 0.0 : metersUp;

        /// <summary>Latitude and longitude of a point of that frame; NaN for the centre.</summary>
        internal static void LatLonOf(double x, double y, double z, out double latitude, out double longitude)
        {
            double r = Math.Sqrt(x * x + y * y + z * z);
            latitude = r > 0.0 ? Math.Asin(Math.Max(-1.0, Math.Min(1.0, y / r))) * 180.0 / Math.PI : double.NaN;
            longitude = r > 0.0 ? Math.Atan2(z, x) * 180.0 / Math.PI : double.NaN;
        }

        /// <summary>
        /// A ground patch's <c>angle</c> at a site. The patch maps the planet to its picture with
        /// <c>AngleAxis(angle, up) * FromToRotation(position, up)</c> (<c>PQSMod_MapDecalTangent
        /// .OnSetup</c>). Turning the position by s east needs angle + s for the picture to turn
        /// with it.
        /// </summary>
        internal static double PatchAngle(double stockAngle, SiteRow site)
            => LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(stockAngle + site.LongitudeShift, 0.0);

        /// <summary>
        /// The space center's <c>reorientFinalAngle</c> at a site. It maps the buildings to the planet
        /// with <c>FromToRotation(up, position) * AngleAxis(angle, up)</c> (<c>PQSCity.Orientate</c>),
        /// the other way round than the ground patch, so the turn is taken off.
        /// </summary>
        internal static double CityAngle(double stockAngle, SiteRow site)
            => LaunchAreaGeometry.WrappedDeltaLongitudeDegrees(stockAngle - site.LongitudeShift, 0.0);
    }
}
