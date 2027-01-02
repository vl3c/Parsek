using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// When a ship was on the ground, on water and off both, where, and what it did there.
    ///
    /// <para>The recorder's word is late. At a start it says "down" for up to three seconds more, so the last height over the ground that
    /// the ship stood at is the end of the stay. On a world without air it says "down" for every ship below 100 m that is in no orbit
    /// (<c>EnvironmentDetector</c>), so a ship that comes down on a plain at height 0 is down only when it stopped sinking.</para>
    /// </summary>
    internal sealed class FlightStretchReader : FlightReader
    {
        /// <summary>Below it "down" says nothing on a world without air.</summary>
        private const double UnsureAltitude = 100;
        /// <summary>How long "down" can be late at a start from a world with air, with room.</summary>
        private const double LateSeconds = 5;
        /// <summary>How far the middle of a ship moves over its ground by leaning, and by the ground under a slope.</summary>
        private const double LeanMetres = 3;
        /// <summary>A ship whose middle is higher over the ground hovers.</summary>
        private const double TallestShip = 30, TallestUnseenShip = 12;
        /// <summary>A longer time between two samples says nothing of when a ship came down or left.</summary>
        private const double ContactSeconds = 5;
        private const double WaterSeconds = 3;
        private const double PlaceMetres = 50;
        /// <summary>Shorter shifts are the shaking of a ship that stands.</summary>
        private const double WheelMetres = 5;

        private struct DownSample
        {
            internal FlightSample Seen;
            internal bool OnWheels;
            internal Footing On;
        }

        private readonly List<DownSample> down = new List<DownSample>();
        private FlightStretch off;
        private FlightPlace last;
        private double lastClimb = double.NaN;

        protected override void OnBegin()
        {
            Read.Craft.CountWheels();
        }

        internal override void Sample(ref FlightSample sample)
        {
            if (sample.Label == SampleLabel.Unknown)
                return;
            if (sample.IsDown)
                down.Add(new DownSample { Seen = sample, OnWheels = Read.Craft.HasWheelsDown });
            else
            {
                CloseDown(sample.UT);
                GoOff(sample.Place, sample.Body);
                if (!double.IsNaN(sample.ClimbSpeed))
                    lastClimb = sample.ClimbSpeed;
                off.LastSinkSpeed = Math.Max(0, -lastClimb);
            }
            last = sample.Place;
        }

        internal override void Orbit(ref FlightOrbit orbit)
        {
            var start = new FlightPlace { UT = orbit.FromUT, Altitude = double.NaN, Latitude = double.NaN, Longitude = double.NaN };
            CloseDown(orbit.FromUT);
            GoOff(start, orbit.Body);
            start.UT = orbit.UntilUT;
            off.Until = last = start;
            off.UntilUT = start.UT;
            off.LastSinkSpeed = double.NaN;
            lastClimb = double.NaN;
        }

        internal override void End()
        {
            CloseDown(double.NaN);
            CloseOff();
        }

        private void GoOff(FlightPlace place, FlightBody body)
        {
            if (off == null)
                off = New(Footing.Off, place, body);
            off.Until = place;
            off.UntilUT = place.UT;
        }

        private FlightStretch New(Footing on, FlightPlace place, FlightBody body)
        {
            return new FlightStretch
            {
                On = on, World = body.Name, WorldRadius = body.Radius, FromUT = place.UT, From = place, UntilUT = place.UT, Until = place,
                Kerbals = Read.Craft.KerbalsAt(place.UT),
            };
        }

        private void CloseOff()
        {
            if (off != null)
                Facts.Stretches.Add(off);
            off = null;
        }

        /// <param name="leftUT">Of the first moment that is not down any more; NaN at the end of the flight.</param>
        private void CloseDown(double leftUT)
        {
            if (down.Count == 0)
                return;
            int first = 0, until = down.Count - 1;
            // A flight may be cut where the word changes, and then begins or ends in the air with "down".
            bool cameDown = off != null ? down[0].Seen.UT - off.UntilUT <= ContactSeconds : Facts.Stretches.Count == 0;
            bool goesUp = double.IsNaN(leftUT) || leftUT - last.UT <= ContactSeconds;
            bool isReal = Trim(ref first, ref until, cameDown, goesUp);
            if (isReal)
            {
                double speed = double.NaN;
                if (first > 0)
                    GoOff(down[0].Seen.Place, down[0].Seen.Body);
                if (cameDown && off != null)
                {
                    EndOffAt(down[first].Seen.Place);
                    speed = TouchdownSpeed(first);
                }
                else
                    CloseOff();
                int before = Facts.Stretches.Count;
                AddStays(first, until);
                Facts.Stretches[before].TouchdownSpeed = speed;
                if (goesUp && until < down.Count - 1 || leftUT - last.UT <= ContactSeconds)
                    GoOff(down[until].Seen.Place, down[until].Seen.Body);
                if (double.IsNaN(leftUT) && until < down.Count - 1)
                    GoOff(last, down[until].Seen.Body);
            }
            else
            {
                GoOff(down[0].Seen.Place, down[0].Seen.Body);
                GoOff(down[down.Count - 1].Seen.Place, down[0].Seen.Body);
            }
            down.Clear();
            lastClimb = double.NaN;
        }

        private void EndOffAt(FlightPlace place)
        {
            off.Until = place;
            off.UntilUT = place.UT;
            CloseOff();
        }

        /// <summary>Takes off what was no stay at both ends; false when nothing was one.</summary>
        private bool Trim(ref int first, ref int until, bool cameDown, bool goesUp)
        {
            bool isSure = down[0].Seen.Body.AirHeight > 0;
            double lowest = double.PositiveInfinity, highest = double.NegativeInfinity;
            foreach (DownSample sample in down)
            {
                lowest = Math.Min(lowest, Above(sample));
                highest = Math.Max(highest, sample.Seen.Place.Altitude);
            }
            if (double.IsInfinity(lowest))
                return true;
            if (cameDown && !isSure && down[0].Seen.Place.Altitude < UnsureAltitude)
            {
                while (Above(down[first]) > lowest + LeanMetres)
                    first++;
            }
            if (goesUp)
                until = LastOnGround(first, isSure ? LowestOfTheLast() : lowest, isSure ? LateSeconds : double.PositiveInfinity);
            return isSure || highest >= UnsureAltitude || StoodStill(first, until, lowest);
        }

        // Of a height that was not saved the recorder's word stands.
        private static double Above(DownSample sample)
        {
            double above = sample.Seen.Above;
            // Under water a ship is as much down as on it.
            return double.IsNaN(above) ? double.NegativeInfinity : sample.Seen.Body.HasSea ? Math.Max(0, above) : above;
        }

        private double LowestOfTheLast()
        {
            double lowest = double.PositiveInfinity;
            for (int i = down.Count - 1; i >= 0 && down[down.Count - 1].Seen.UT - down[i].Seen.UT <= 2 * LateSeconds; i--)
                lowest = Math.Min(lowest, Above(down[i]));
            return lowest;
        }

        private int LastOnGround(int first, double lowest, double lateSeconds)
        {
            int until = down.Count - 1;
            while (until > first && Above(down[until]) > lowest + LeanMetres && down[down.Count - 1].Seen.UT - down[until].Seen.UT <= lateSeconds)
                until--;
            return until;
        }

        /// <summary>Whether a ship below 100 m on a world without air stood there, and did not pass or hover.</summary>
        private bool StoodStill(int first, int until, double lowest)
        {
            if (lowest > TallestShip)
                return false;
            if (double.IsNaN(Read.Facts.EndUT) || until == down.Count - 1 && down[until].Seen.UT >= Read.Facts.EndUT - ContactSeconds && HasLandedEnd())
                return true;
            if (lowest <= TallestUnseenShip && down[until].Seen.UT - down[first].Seen.UT >= ShipFacts.HoldSeconds)
                return true;
            for (int i = first; i <= until; i++)
            {
                if (down[i].Seen.Label == SampleLabel.Still)
                    return true;
            }
            return false;
        }

        private bool HasLandedEnd() => Facts.Ending == FlightEnding.Landed || Facts.Ending == FlightEnding.Splashed || Facts.Ending == FlightEnding.Recovered;

        /// <summary>Of the last moments before it touched: no more than was seen, so a hard stop counts as the softer of two readings.</summary>
        private double TouchdownSpeed(int first)
        {
            double climb = lastClimb;
            for (int i = 1; i <= first; i++)
            {
                if (!double.IsNaN(down[i].Seen.ClimbSpeed))
                    climb = down[i].Seen.ClimbSpeed;
            }
            return Math.Max(0, -climb);
        }

        private void AddStays(int first, int until)
        {
            MarkWater(first, until);
            for (int from = first, i = first; i <= until; i++)
            {
                if (i < until && down[i + 1].On == down[from].On && down[i + 1].Seen.Body.Name == down[from].Seen.Body.Name)
                    continue;
                // The time up to the next sample is the one's or the other's.
                AddStay(from, i, i < until ? i + 1 : i);
                from = i + 1;
            }
        }

        /// <summary>Water is where the ground lies below the sea; on a beach it changes only when it stays changed.</summary>
        private void MarkWater(int first, int until)
        {
            Footing on = Footing.Land;
            bool isKnown = false;
            int changedAt = -1;
            for (int i = first; i <= until; i++)
            {
                DownSample sample = down[i];
                Footing now = WaterOrGround(sample.Seen, on);
                if (!isKnown && !double.IsNaN(sample.Seen.GroundHeight))
                {
                    // The sample of the touch itself is often one from the air, without the height of the ground.
                    isKnown = true;
                    on = now;
                    SetFooting(first, i - 1, on);
                }
                if (now == on)
                    changedAt = -1;
                else if (changedAt < 0)
                    changedAt = i;
                sample.On = on;
                down[i] = sample;
                if (changedAt < 0 || sample.Seen.UT - down[changedAt].Seen.UT < WaterSeconds)
                    continue;
                on = now;
                SetFooting(changedAt, i, on);
                changedAt = -1;
            }
        }

        private void SetFooting(int from, int until, Footing on)
        {
            for (int i = from; i <= until; i++)
            {
                DownSample sample = down[i];
                sample.On = on;
                down[i] = sample;
            }
        }

        private Footing WaterOrGround(FlightSample sample, Footing before)
        {
            if (!sample.Body.HasSea)
                return Footing.Land;
            if (double.IsNaN(sample.GroundHeight))
                return Facts.Ending == FlightEnding.Splashed ? Footing.Water : before;
            return sample.GroundHeight < 0 ? Footing.Water : Footing.Land;
        }

        private void AddStay(int first, int until, int untilTime)
        {
            FlightStretch stay = New(down[first].On, down[first].Seen.Place, down[first].Seen.Body);
            stay.Until = down[untilTime].Seen.Place;
            stay.UntilUT = stay.Until.UT;
            if (stay.On == Footing.Water)
                stay.Depth = new StatSteps(grain: 1);
            stay.Places = new List<FlightPlace>();
            for (int i = first; i <= until; i++)
            {
                FlightSample seen = down[i].Seen;
                stay.StoodStill |= seen.Label == SampleLabel.Still;
                if (stay.Places.Count == 0 || FlightPlace.Between(stay.Places[stay.Places.Count - 1], seen.Place, stay.WorldRadius) >= PlaceMetres)
                    stay.Places.Add(seen.Place);
                if (stay.On == Footing.Water)
                    stay.Depth.Add(seen.UT, -seen.Place.Altitude);
                else
                    AddGround(stay, seen.UT, seen.GroundHeight);
            }
            if (until == down.Count - 1 && stay.On == Footing.Land && Facts.Ending == FlightEnding.Landed && down[until].Seen.UT >= Facts.EndUT - ContactSeconds)
                AddGround(stay, Facts.EndUT, Read.Rec.TerrainHeightAtEnd);
            if (stay.On == Footing.Land)
                AddDrives(stay, first, until);
            Facts.Stretches.Add(stay);
        }

        private static void AddGround(FlightStretch stay, double ut, double height)
        {
            if (double.IsNaN(height))
                return;
            stay.HighestGround = stay.HighestGround ?? new StatSteps(grain: 1);
            stay.LowestGround = stay.LowestGround ?? new StatSteps(least: true, grain: 1);
            stay.HighestGround.Add(ut, height);
            stay.LowestGround.Add(ut, height);
        }

        private void AddDrives(FlightStretch stay, int first, int until)
        {
            FlightDrive drive = null;
            bool hasStood = false;
            var from = new FlightPlace();
            double way = 0;
            for (int i = first; i <= until; i++)
            {
                FlightSample seen = down[i].Seen;
                bool rolls = seen.Label == SampleLabel.Down && down[i].OnWheels;
                hasStood |= seen.Label == SampleLabel.Still;
                if (drive != null && (!rolls || seen.IsNewStart))
                {
                    // Up to here it still rolled; over a jump nothing is known.
                    if (!seen.IsNewStart)
                        way = Roll(drive, ref from, seen, way, 0);
                    drive.UntilUT = seen.UT;
                    if (rolls)
                        from = seen.Place;
                    else
                        drive = null;
                }
                if (!rolls)
                    continue;
                if (drive == null)
                {
                    drive = new FlightDrive { FromUT = seen.UT, RollsIn = !hasStood };
                    (stay.Drives = stay.Drives ?? new List<FlightDrive>()).Add(drive);
                    from = seen.Place;
                    way = 0;
                }
                way = Roll(drive, ref from, seen, way, i == until ? 0 : WheelMetres);
                drive.UntilUT = seen.UT;
                drive.TopSpeed.Add(seen.UT, seen.GroundSpeed);
            }
            if (stay.Drives == null)
                return;
            foreach (FlightDrive done in stay.Drives)
                done.RollsOut = true;
            hasStood = false;
            for (int i = until; i >= first && stay.Drives.Count > 0; i--)
            {
                hasStood |= down[i].Seen.Label == SampleLabel.Still;
                if (!hasStood)
                    continue;
                foreach (FlightDrive done in stay.Drives)
                    done.RollsOut &= done.UntilUT > down[i].Seen.UT;
                break;
            }
            stay.Drives.RemoveAll(d => d.Way.Count == 0);
            if (stay.Drives.Count == 0)
                stay.Drives = null;
        }

        private static double Roll(FlightDrive drive, ref FlightPlace from, FlightSample seen, double way, double atLeast)
        {
            double metres = FlightPlace.Between(from, seen.Place, seen.Body.Radius);
            if (metres < atLeast || metres <= 0)
                return way;
            from = seen.Place;
            drive.Way.Add(seen.UT, way + metres);
            return way + metres;
        }
    }
}
