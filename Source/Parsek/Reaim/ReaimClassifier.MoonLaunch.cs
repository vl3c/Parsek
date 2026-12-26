using System.Collections.Generic;

namespace Parsek.Reaim
{
    // The moon-launch half of the classifier (todo REAIM-MOON-LAUNCH): the same planet-to-planet
    // reading, taken from where the ship is first in the SOI of its moon's planet.
    internal static partial class ReaimClassifier
    {
        /// <summary>
        /// Reads a vessel line's recorded orbit segments as a moon launch: a run at a moon, then that
        /// moon's planet, then a flight <see cref="Classify"/> supports from the planet. From a moon of a moon the
        /// run also holds the way out past the outer one (<see cref="MoonLaunchShape.OuterMoon"/>).
        /// Refused with a reason: a moon deeper than that, a return to the launch moon, another moon before the
        /// Sun leg, and every reason the planet flight itself refuses with. A flight that does not start
        /// at a moon answers Found = false with a null reason. Pure.
        /// </summary>
        internal static MoonLaunchShape ClassifyMoonLaunch(IReadOnlyList<OrbitSegment> lineSegments, IBodyInfo bodyInfo)
        {
            var shape = new MoonLaunchShape { MoonExitUT = double.NaN };
            if (lineSegments == null || bodyInfo == null)
                return shape;
            var segs = new List<OrbitSegment>(lineSegments.Count);
            for (int i = 0; i < lineSegments.Count; i++)
                if (!lineSegments[i].isPredicted && !string.IsNullOrEmpty(lineSegments[i].bodyName))
                    segs.Add(lineSegments[i]);
            if (segs.Count == 0)
                return shape;
            segs.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));

            string moon = segs[0].bodyName;
            string planet = bodyInfo.ReferenceBodyName(moon);
            string star = string.IsNullOrEmpty(planet) ? null : bodyInfo.ReferenceBodyName(planet);
            if (string.IsNullOrEmpty(planet) || string.IsNullOrEmpty(star))
                return shape; // starts at a planet (or the star): not a moon launch
            string above = bodyInfo.ReferenceBodyName(star), outer = null;
            if (!string.IsNullOrEmpty(above))
            {
                outer = planet;
                planet = star;
                star = above;
            }
            shape.LaunchMoon = moon;
            shape.OuterMoon = outer;
            shape.Planet = planet;
            // The first other body the ship reaches after its leg round the star: where it flew to.
            bool sunSeen = false;
            for (int i = 0; i < segs.Count; i++)
            {
                string b = segs[i].bodyName;
                if (b == star)
                    sunSeen = true;
                else if (sunSeen && b != planet && b != moon && b != outer && shape.FlownTo == null)
                    shape.FlownTo = b;
            }
            if (!string.IsNullOrEmpty(bodyInfo.ReferenceBodyName(star)))
            {
                shape.Reason = "starts at a moon deeper than a moon of a moon";
                return shape;
            }

            int first = 0;
            while (first < segs.Count && (segs[first].bodyName == moon || segs[first].bodyName == outer))
                first++;
            if (first >= segs.Count || segs[first].bodyName != planet)
            {
                shape.Reason = "never leaves the moon for its planet";
                return shape;
            }
            sunSeen = false;
            for (int i = first; i < segs.Count; i++)
            {
                string b = segs[i].bodyName;
                if (b == star)
                    sunSeen = true;
                if (b == moon || b == outer)
                {
                    shape.Reason = "comes back to the launch moon";
                    return shape;
                }
                if (!sunSeen && b != planet)
                {
                    shape.Reason = "passes " + b + " before leaving the planet";
                    return shape;
                }
            }

            ReaimMissionPlan plan = Classify(segs.GetRange(first, segs.Count - first), bodyInfo);
            if (!plan.Supported)
            {
                shape.Reason = plan.Reason;
                return shape;
            }
            shape.Found = true;
            shape.MoonExitUT = segs[first].startUT;
            shape.Plan = plan;
            return shape;
        }
    }
}
