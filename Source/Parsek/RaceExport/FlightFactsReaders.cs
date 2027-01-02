using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>A list of times that grows: what meets the last one goes on in it.</summary>
    internal static class FlightSpans
    {
        internal static void Extend(List<FlightSpan> spans, string world, double fromUT, double untilUT, bool isNew)
        {
            if (!isNew && spans.Count > 0 && spans[spans.Count - 1].World == world)
            {
                FlightSpan span = spans[spans.Count - 1];
                span.UntilUT = untilUT;
                spans[spans.Count - 1] = span;
            }
            else
                spans.Add(new FlightSpan { World = world, FromUT = fromUT, UntilUT = untilUT });
        }
    }

    /// <summary>The worlds it was at, when it was in space, and when in a stable orbit.</summary>
    internal sealed class FlightWorldReader : FlightReader
    {
        /// <summary>An orbit read from two places half a second apart is not exact: it must clear the air by so much.</summary>
        private const double OrbitMargin = 2000;

        private bool isInSpace, isInOrbit;

        internal override void Sample(ref FlightSample sample)
        {
            string world = sample.Body.Name;
            FlightSpans.Extend(Facts.Visits, world, sample.UT, sample.UT, false);
            bool above = sample.Label == SampleLabel.Space;
            if (above)
                FlightSpans.Extend(Facts.InSpace, world, sample.UT, sample.UT, !isInSpace);
            isInSpace = above;
            if (!above)
                isInOrbit = false;
            else if (!double.IsNaN(sample.OrbitSpeed))
            {
                bool now = IsInOrbit(ref sample);
                if (now)
                    FlightSpans.Extend(Facts.Orbits, world, sample.UT, sample.UT, !isInOrbit);
                isInOrbit = now;
            }
        }

        private static bool IsInOrbit(ref FlightSample sample)
        {
            double mu = sample.Body.GravParameter, r = sample.OrbitPosition.magnitude, v = sample.OrbitSpeed;
            double axis = 1 / (2 / r - v * v / mu);
            if (!(axis > 0))
                return false;
            double spin = Vector3d.Cross(sample.OrbitPosition, sample.OrbitVelocity).magnitude;
            double e = Math.Sqrt(Math.Max(0, 1 - spin * spin / (mu * axis)));
            return FlightOrbit.IsStable(sample.Body, axis * (1 - e), axis * (1 + e), OrbitMargin);
        }

        internal override void Orbit(ref FlightOrbit orbit)
        {
            string world = orbit.Body.Name;
            FlightSpans.Extend(Facts.Visits, world, orbit.FromUT, orbit.UntilUT, false);
            FlightSpans.Extend(Facts.InSpace, world, orbit.FromUT, orbit.UntilUT, !isInSpace);
            isInSpace = true;
            if (orbit.Stable)
                FlightSpans.Extend(Facts.Orbits, world, orbit.FromUT, orbit.UntilUT, !isInOrbit);
            isInOrbit = orbit.Stable;
        }

        internal override void End()
        {
            if (Facts.Ending != FlightEnding.Orbiting || Facts.EndingIsPredicted)
                return;
            OrbitSegment end = Read.Rec.TerminalOrbitAsSegment();
            FlightBody? body = string.IsNullOrEmpty(end.bodyName) ? null : Read.BodyOf(end.bodyName);
            // Stock called it an orbit; without the path its word stands.
            Facts.EndsInStableOrbit = body == null || !(end.semiMajorAxis > 0)
                || new FlightOrbit { Body = body.Value, Elements = end }.Stable;
            if (Facts.EndsInStableOrbit && !isInOrbit && body != null)
                FlightSpans.Extend(Facts.Orbits, end.bodyName, Facts.EndUT, Facts.EndUT, true);
        }
    }

    internal sealed class FlightSpeedReader : FlightReader
    {
        internal override void Sample(ref FlightSample sample)
        {
            if (sample.IsDown || double.IsNaN(sample.OrbitSpeed))
                return;
            Facts.TopOrbitSpeed.Add(sample.UT, sample.OrbitSpeed);
            if (sample.Place.Altitude < sample.Body.AirHeight)
                Facts.TopAirSpeed.Add(sample.UT, sample.GroundSpeed);
        }

        internal override void Orbit(ref FlightOrbit orbit)
        {
            foreach (KeyValuePair<double, double> at in FlightApses.Of(orbit, closest: true))
                Facts.TopOrbitSpeed.Add(at.Key, Math.Sqrt(Math.Max(0, orbit.Body.GravParameter * (2 / at.Value - 1 / orbit.Elements.semiMajorAxis))));
        }
    }

    /// <summary>Where a path is closest to its world, or farthest from it, while the ship was on it.</summary>
    internal static class FlightApses
    {
        /// <summary>Dates with the distance from the middle of the world then: both ends, and the turning point when it lies between.</summary>
        internal static List<KeyValuePair<double, double>> Of(FlightOrbit orbit, bool closest)
        {
            var found = new List<KeyValuePair<double, double>>();
            BallisticExtrapolator.TwoBodyOrbit path;
            if (!TryPath(orbit, out path))
                return found;
            found.Add(new KeyValuePair<double, double>(orbit.FromUT, RadiusAt(path, orbit.FromUT)));
            double turn = TurningDate(path, orbit.FromUT, closest);
            if (turn < orbit.UntilUT)
                found.Add(new KeyValuePair<double, double>(turn, closest ? orbit.PeriapsisRadius : orbit.ApoapsisRadius));
            found.Add(new KeyValuePair<double, double>(orbit.UntilUT, RadiusAt(path, orbit.UntilUT)));
            return found;
        }

        internal static bool TryPath(FlightOrbit orbit, out BallisticExtrapolator.TwoBodyOrbit path)
        {
            return BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit.Elements, orbit.Body.GravParameter, out path);
        }

        private static double RadiusAt(BallisticExtrapolator.TwoBodyOrbit path, double ut) => path.GetPositionAtUT(ut).magnitude;

        private static double TurningDate(BallisticExtrapolator.TwoBodyOrbit path, double fromUT, bool closest)
        {
            double motion = path.GetMeanMotion();
            if (!(motion > 0) || !path.IsElliptic && !closest)
                return double.PositiveInfinity;
            double to = (closest ? 0 : Math.PI) - path.GetMeanAnomalyAtUT(fromUT);
            if (path.IsElliptic)
                to = (to % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);
            return to > 0 ? fromUT + to / motion : double.PositiveInfinity;
        }
    }

    /// <summary>
    /// How far from the sun it was. Near a world the way round it is a small part of that, so there the distance is the world's own, made
    /// shorter for the farthest and longer for the closest by what the ship was off its middle: never too good.
    /// </summary>
    internal sealed class FlightSunReader : FlightReader
    {
        /// <summary>A world moves on slowly; asked again after so many seconds.</summary>
        private const double WorldSeconds = 3600;
        private const int MostWorlds = 8;

        private double nextUT = double.NegativeInfinity;
        private string world;
        private FlightSample last;
        private bool hasLast;

        internal override void Sample(ref FlightSample sample)
        {
            last = sample;
            hasLast = true;
            if (sample.Body.Around == null)
                Add(sample.UT, sample.Body.Radius + sample.Place.Altitude, 0);
            else if (sample.UT >= nextUT || world != sample.Body.Name)
                AddSample(sample);
        }

        private void AddSample(FlightSample sample)
        {
            nextUT = sample.UT + WorldSeconds;
            world = sample.Body.Name;
            AddWorld(sample.Body, sample.UT, sample.Body.Radius + sample.Place.Altitude);
        }

        internal override void Orbit(ref FlightOrbit orbit)
        {
            world = null;
            hasLast = false;
            if (orbit.Body.Around == null)
            {
                foreach (KeyValuePair<double, double> at in FlightApses.Of(orbit, closest: false))
                    Add(at.Key, at.Value, 0);
                foreach (KeyValuePair<double, double> at in FlightApses.Of(orbit, closest: true))
                    Add(at.Key, at.Value, 0);
                return;
            }
            BallisticExtrapolator.TwoBodyOrbit path;
            if (!FlightApses.TryPath(orbit, out path))
                return;
            foreach (double ut in new[] { orbit.FromUT, orbit.UntilUT })
                AddWorld(orbit.Body, ut, path.GetPositionAtUT(ut).magnitude);
        }

        internal override void End()
        {
            if (hasLast && last.Body.Around != null)
                AddSample(last);
        }

        private void AddWorld(FlightBody body, double ut, double off)
        {
            Vector3d sum = Vector3d.zero;
            int deep = 0;
            while (body.Around != null)
            {
                FlightBody? around = Read.BodyOf(body.Around);
                BallisticExtrapolator.TwoBodyOrbit path;
                if (around == null || ++deep > MostWorlds
                    || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(body.Orbit, around.Value.GravParameter, out path))
                    return;
                sum += path.GetPositionAtUT(ut);
                body = around.Value;
            }
            Add(ut, sum.magnitude, off);
        }

        private void Add(double ut, double distance, double off)
        {
            Facts.FarthestFromSun.Add(ut, distance - off);
            Facts.ClosestToSun.Add(ut, distance + off);
        }
    }

    /// <summary>Low in the air: the way round a world, glides, and how deep into a world with no ground.</summary>
    internal sealed class FlightAirReader : FlightReader
    {
        private const double LowShare = 1.0 / 3;
        private const double PlaceDegrees = 0.25;
        /// <summary>A longer time between two samples breaks the way: nobody knows how high it went.</summary>
        private const double LongestSeconds = 60;

        internal static bool IsLow(ref FlightSample sample) => sample.Label == SampleLabel.Air && sample.Place.Altitude < sample.Body.AirHeight * LowShare;

        private FlightTrack track;
        private FlightGlide glide;
        private FlightPlace last, glideFrom;
        private double highest, way;

        internal override void Sample(ref FlightSample sample)
        {
            FlightBody body = sample.Body;
            if (!body.HasGround && sample.Place.Altitude < body.AirHeight)
            {
                StatSteps lowest;
                if (!Facts.LowestInAir.TryGetValue(body.Name, out lowest))
                    Facts.LowestInAir[body.Name] = lowest = new StatSteps(least: true, grain: 10);
                lowest.Add(sample.UT, sample.Place.Altitude);
            }
            bool isLow = IsLow(ref sample);
            if (!isLow || track != null && (track.World != body.Name || sample.UT - last.UT > LongestSeconds))
            {
                CloseTrack();
                glide = null;
            }
            if (isLow)
            {
                Track(ref sample);
                Glide(ref sample);
            }
            last = sample.Place;
        }

        internal override void Orbit(ref FlightOrbit orbit)
        {
            CloseTrack();
            glide = null;
        }

        internal override void End() => CloseTrack();

        private void Track(ref FlightSample sample)
        {
            if (track == null)
            {
                track = new FlightTrack { World = sample.Body.Name, WorldRadius = sample.Body.Radius, FromUT = sample.UT };
                Facts.LowTracks.Add(track);
            }
            track.UntilUT = sample.UT;
            if (track.Places.Count == 0 || FlightPlace.DegreesBetween(track.Places[track.Places.Count - 1], sample.Place) >= PlaceDegrees)
                track.Places.Add(sample.Place);
        }

        private void CloseTrack()
        {
            if (track != null && track.Places[track.Places.Count - 1].UT < last.UT)
                track.Places.Add(last);
            track = null;
        }

        private void Glide(ref FlightSample sample)
        {
            if (Read.Craft.Burning > 0 || Read.Craft.HasCanopy || Read.Craft.IsKerbal)
            {
                glide = null;
                return;
            }
            double metres = glide == null || sample.IsNewStart ? 0 : FlightPlace.Between(glideFrom, sample.Place, sample.Body.Radius);
            if (glide == null)
            {
                glide = new FlightGlide { World = sample.Body.Name, FromUT = sample.UT };
                Facts.Glides.Add(glide);
                highest = double.NegativeInfinity;
            }
            glide.UntilUT = sample.UT;
            glide.UntilAltitude = sample.Place.Altitude;
            glideFrom = sample.Place;
            way += metres;
            // What is thrown up is no glide: it counts from the top on.
            if (sample.Place.Altitude >= highest)
            {
                highest = glide.FromAltitude = sample.Place.Altitude;
                way = 0;
                if (glide.Way.Count > 0)
                    glide.Way = new StatSteps(grain: 50);
            }
            else
                glide.Way.Add(sample.UT, way);
        }
    }

    /// <summary>Engines, parachutes, what was dropped and what was lost.</summary>
    internal sealed class FlightPartReader : FlightReader
    {
        private double burnsSince = double.NaN;

        internal override void Event(PartEvent happened)
        {
            bool burns = Read.Craft.Burning > 0;
            if (burns && double.IsNaN(burnsSince))
                burnsSince = happened.ut;
            else if (!burns)
                CloseBurn(happened.ut);
            if (Read.Craft.BurningBoosters > 0)
                Facts.MostSolidBoosters.Add(happened.ut, Read.Craft.BurningBoosters);
            switch (happened.eventType)
            {
                case PartEventType.ParachuteDeployed:
                case PartEventType.ParachuteSemiDeployed:
                    Facts.Canopies.Add(happened.ut);
                    break;
                case PartEventType.Destroyed:
                    if (!Read.Craft.IsClamp(happened))
                    {
                        Facts.Losses.Add(new FlightLoss { UT = happened.ut, Parts = 1 });
                        Dropped(happened.ut);
                    }
                    break;
                case PartEventType.Decoupled:
                case PartEventType.FairingJettisoned:
                    if (!Read.Craft.IsClamp(happened))
                        Dropped(happened.ut);
                    break;
            }
        }

        private void Dropped(double ut) => Facts.FirstDropUT = Math.Min(Facts.FirstDropUT, ut);

        private void CloseBurn(double ut)
        {
            if (!double.IsNaN(burnsSince))
                Facts.Burns.Add(new FlightSpan { FromUT = burnsSince, UntilUT = ut });
            burnsSince = double.NaN;
        }

        internal override void End()
        {
            CloseBurn(Facts.EndUT);
            if (Facts.Ending == FlightEnding.Destroyed && !Facts.EndingIsPredicted)
                Facts.Losses.Add(new FlightLoss { UT = Facts.EndUT, Parts = Read.Craft.PartsLeft() });
        }
    }

    /// <summary>What the ship gave to another between a dock and the undocking after it: what the one lost and the other gained.</summary>
    internal sealed class FlightHandoverReader : FlightReader
    {
        /// <summary>Less is what a tank loses by rounding.</summary>
        private const double LeastUnits = 1;

        internal override void End()
        {
            foreach (RouteConnectionWindow window in Read.Rec.RouteConnectionWindows ?? new List<RouteConnectionWindow>())
            {
                if (window == null || !window.IsComplete || string.IsNullOrEmpty(window.WindowId))
                    continue;
                var handover = new FlightHandover { WindowId = window.WindowId, DockedUT = window.DockUT, UndockedUT = window.UndockUT };
                foreach (KeyValuePair<string, ResourceAmount> had in window.DockTransportResources ?? new Dictionary<string, ResourceAmount>())
                {
                    double given = Math.Min(had.Value.amount - AmountOf(window.UndockTransportResources, had.Key),
                        AmountOf(window.UndockEndpointResources, had.Key) - AmountOf(window.DockEndpointResources, had.Key));
                    if (given >= LeastUnits && !Logistics.EnergyResources.IsNeverCargo(had.Key))
                        handover.Given[had.Key] = given;
                }
                int parts = Math.Min(Lost(window.DockTransportInventory, window.UndockTransportInventory), Lost(window.UndockEndpointInventory, window.DockEndpointInventory));
                if (parts > 0)
                    handover.Given[FlightHandover.StoredParts] = parts;
                handover.Tonnes = TonnesOf(handover);
                if (handover.Given.Count > 0)
                    Facts.Handovers.Add(handover);
            }
        }

        private double TonnesOf(FlightHandover handover)
        {
            double tonnes = 0;
            foreach (KeyValuePair<string, double> given in handover.Given)
            {
                if (given.Key != FlightHandover.StoredParts)
                    tonnes += given.Value * (Read.DensityOf?.Invoke(given.Key) ?? double.NaN);
            }
            return tonnes;
        }

        private static double AmountOf(Dictionary<string, ResourceAmount> held, string name)
        {
            ResourceAmount amount;
            return held != null && held.TryGetValue(name, out amount) ? amount.amount : 0;
        }

        private static int Lost(List<InventoryPayloadItem> before, List<InventoryPayloadItem> after)
        {
            var left = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (InventoryPayloadItem item in before ?? new List<InventoryPayloadItem>())
                Count(left, item, 1);
            foreach (InventoryPayloadItem item in after ?? new List<InventoryPayloadItem>())
                Count(left, item, -1);
            int lost = 0;
            foreach (int of in left.Values)
                lost += Math.Max(0, of);
            return lost;
        }

        private static void Count(Dictionary<string, int> parts, InventoryPayloadItem item, int sign)
        {
            int known;
            parts.TryGetValue(item.PartName ?? "", out known);
            parts[item.PartName ?? ""] = known + sign * item.Quantity;
        }
    }
}
