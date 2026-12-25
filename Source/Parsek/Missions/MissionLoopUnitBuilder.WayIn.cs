using System;
using System.Collections.Generic;

namespace Parsek
{
    // The way in of a flight timed by whole periods (TimeByWholePeriods) to a landing on another body than the one
    // it starts from. A launch may come while that ground is some degrees off its recorded place
    // (ParsekSettings.LandingBodyAlignmentMode). What was flown low is drawn over the ground, so an orbit left as
    // recorded would end that far beside it, right before the landing.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// From when on each member lies over the ground of the last body the flight comes to, when it lands there and
        /// nothing leaves again: from where it enters that body's space, or from its start there. The step then lies where the ship
        /// enters, and the way down ends on its place. Null for every other flight: no landing on another body
        /// (<paramref name="extraction"/> asks for none), a ship that flies on from there, or a station met in orbit
        /// there, which stands where the time says and not where the ground is. Nor a landing on the planet of the
        /// moon it starts from: that planet's space is all of the way from the moon, and five degrees of its ground
        /// are more than a moon's space out there. Pure.
        /// </summary>
        internal static Dictionary<int, double> ReadWaysInToTheGround(
            in ConstraintExtraction extraction,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed,
            Func<string, string> referenceBodyOf)
        {
            string body = null;
            double last = double.NegativeInfinity;
            for (int i = 0; i < (extraction.Constraints?.Count ?? 0); i++)
            {
                PhaseConstraint c = extraction.Constraints[i];
                if (!MissionPeriodicity.IsTransitedBodyRotation(c, extraction.LaunchBodyName) || !(c.PhaseOffsetSeconds > last))
                    continue;
                body = c.BodyName;
                last = c.PhaseOffsetSeconds;
            }
            if (body == null || windows == null || GoesRound(extraction.LaunchBodyName, body, referenceBodyOf))
                return null;
            for (int i = 0; i < extraction.Constraints.Count; i++)
                if (extraction.Constraints[i].Kind == ConstraintKind.VesselOrbital
                    && string.Equals(extraction.Constraints[i].BodyName, body, StringComparison.Ordinal))
                    return null;
            var waysIn = new Dictionary<int, double>();
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in windows)
            {
                double from = double.NaN;
                foreach (KeyValuePair<double, string> at in BodiesAlong(committed[member.Key]))
                {
                    if (at.Key > member.Value.EndUT)
                        break;
                    if (!string.Equals(at.Value, body, StringComparison.Ordinal))
                    {
                        if (!double.IsNaN(from))
                            return null;
                    }
                    else if (double.IsNaN(from))
                        from = at.Key;
                }
                if (!double.IsNaN(from))
                    waysIn[member.Key] = from;
            }
            return waysIn.Count > 0 && NothingElsewhereAfter(waysIn, windows) ? waysIn : null;
        }

        // True for a moon of the body, and for a moon of its moon.
        private static bool GoesRound(string moon, string body, Func<string, string> referenceBodyOf)
        {
            string at = moon;
            for (int depth = 0; depth < 8 && !string.IsNullOrEmpty(at); depth++)
            {
                string around = referenceBodyOf(at);
                if (string.Equals(around, at, StringComparison.Ordinal))
                    return false;
                if (string.Equals(around, body, StringComparison.Ordinal))
                    return true;
                at = around;
            }
            return false;
        }

        // A member that starts after the others are there is there itself, or the flight went on from it.
        private static bool NothingElsewhereAfter(
            Dictionary<int, double> waysIn, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            double entered = double.PositiveInfinity;
            foreach (double from in waysIn.Values)
                entered = Math.Min(entered, from);
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in windows)
                if (!waysIn.ContainsKey(member.Key) && member.Value.StartUT > entered)
                    return false;
            return true;
        }

        // A landing that waits in its last orbit turns from there on already.
        private static void AddWaysIn(LandingAfterLaps landing, Dictionary<int, double> waysIn)
        {
            if (landing == null || landing.Wait != null || waysIn == null)
                return;
            foreach (KeyValuePair<int, double> way in waysIn)
                landing.AddWayIn(way.Key, way.Value);
        }
    }
}
