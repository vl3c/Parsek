using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One crewed cabin of a replayed ship: the part, its stock interior and who sits in it.</summary>
    internal sealed class GhostCabinSpec
    {
        /// <summary>The part's persistentId in the snapshot the ghost was built from.</summary>
        internal uint PartPid;
        internal string PartName;
        /// <summary>The name of the part's <c>INTERNAL</c> config, stock's key for the interior.</summary>
        internal string InteriorName;
        /// <summary>Who sits in the seat of each number, null in an empty one. Without recorded seats the
        /// snapshot's order, in which stock seats an unseated crew.</summary>
        internal readonly List<string> Crew = new List<string>();
        /// <summary>Whose eyes the view uses: a place in <see cref="Crew"/>, and the seat of that number. The
        /// first taken one until <see cref="From"/> says another.</summary>
        internal int Viewer;

        /// <summary>The same cabin from the eyes of the kerbal in another seat.</summary>
        internal GhostCabinSpec From(int seat)
        {
            var spec = new GhostCabinSpec { PartPid = PartPid, PartName = PartName, InteriorName = InteriorName, Viewer = seat };
            spec.Crew.AddRange(Crew);
            return spec;
        }

        /// <summary>The same cabin with the same crew, so the one that is built can stay, whoever's eyes are used.</summary>
        internal bool SameCabin(GhostCabinSpec other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null || PartPid != other.PartPid || InteriorName != other.InteriorName || Crew.Count != other.Crew.Count) return false;
            for (int i = 0; i < Crew.Count; i++)
                if (Crew[i] != other.Crew[i]) return false;
            return true;
        }
    }

    /// <summary>
    /// Pure rules of the cabin (IVA) view of a replayed ship (docs/dev/design-far-watch.md 7.9).
    /// The instrument formulas are stock's own (decompiled KSP 1.12.5, the class named at each).
    /// </summary>
    internal static class GhostCabinRules
    {
        /// <summary>
        /// The entry of the recorded seats that holds at <paramref name="ut"/> (recording time), or null for
        /// the snapshot's crew. The first entry is written a moment after the recording starts, so before it
        /// the first one counts, as long as it has the snapshot's kerbals in the snapshot's parts. A kerbal
        /// and his stand-in have one name in the snapshot, also in one part.
        /// </summary>
        internal static CrewSeating SeatingAt(List<CrewSeating> seatings, double ut, ConfigNode snapshot)
        {
            int index = CrewSeatingList.IndexAt(seatings, ut);
            if (index >= 0) return seatings[index];
            index = CrewSeatingList.FirstReadable(seatings);
            return index >= 0 && SameCrewPerPart(snapshot, seatings[index].Seats) ? seatings[index] : null;
        }

        private static bool SameCrewPerPart(ConfigNode snapshot, List<CabinSeat> seats)
        {
            var aboard = new List<string>();
            ConfigNode[] parts = snapshot != null ? snapshot.GetNodes("PART") : new ConfigNode[0];
            for (int i = 0; i < parts.Length; i++)
                foreach (string kerbal in parts[i].GetValues("crew"))
                    if (!string.IsNullOrEmpty(kerbal))
                        aboard.Add(parts[i].GetValue("persistentId") + "," + kerbal);
            for (int i = 0; i < seats.Count; i++)
                if (!aboard.Remove(seats[i].PartPid.ToString(CultureInfo.InvariantCulture) + "," + seats[i].SnapshotName))
                    return false;
            return aboard.Count == 0;
        }

        /// <summary>The part's crew by seat number, null for an empty seat. A kerbal whose seat is not known
        /// takes the next free one, as in stock (<c>InternalModel.Initialize</c>).</summary>
        internal static List<string> CrewBySeat(List<CabinSeat> seats, uint partPid)
        {
            var crew = new List<string>();
            var unseated = new List<string>();
            for (int i = 0; i < seats.Count; i++)
            {
                if (seats[i].PartPid != partPid) continue;
                int seat = seats[i].Seat;
                if (seat < 0 || seat >= CrewSeatingList.MaxSeatsPerPart || (seat < crew.Count && crew[seat] != null))
                {
                    unseated.Add(seats[i].Kerbal);
                    continue;
                }
                while (crew.Count <= seat) crew.Add(null);
                crew[seat] = seats[i].Kerbal;
            }
            SeatInFreeSeats(crew, unseated, int.MaxValue);
            return crew;
        }

        private static void SeatInFreeSeats(List<string> crew, List<string> unseated, int seatCount)
        {
            int seat = 0;
            for (int i = 0; i < unseated.Count; i++)
            {
                while (seat < crew.Count && crew[seat] != null) seat++;
                if (seat >= seatCount) return;
                if (seat == crew.Count) crew.Add(null);
                crew[seat] = unseated[i];
            }
        }

        /// <summary>
        /// The cabin's crew in an interior of <paramref name="seatCount"/> seats. A mod can give the part
        /// another interior after the flight: a kerbal whose seat it lacks takes a free one, and one with
        /// no seat left is not shown. <paramref name="viewer"/> is -1 when nobody has a seat.
        /// </summary>
        internal static List<string> FitToInterior(GhostCabinSpec cabin, int seatCount, out int viewer)
        {
            List<string> crew = cabin.Crew.GetRange(0, Math.Min(seatCount, cabin.Crew.Count));
            var unseated = new List<string>();
            for (int i = crew.Count; i < cabin.Crew.Count; i++)
                if (!string.IsNullOrEmpty(cabin.Crew[i])) unseated.Add(cabin.Crew[i]);
            SeatInFreeSeats(crew, unseated, seatCount);
            // By seat first: in an older flight a kerbal and his stand-in, both aboard, can carry one name.
            viewer = cabin.Viewer < crew.Count && !string.IsNullOrEmpty(crew[cabin.Viewer])
                ? cabin.Viewer : crew.IndexOf(cabin.Crew[cabin.Viewer]);
            if (viewer < 0) viewer = crew.FindIndex(kerbal => !string.IsNullOrEmpty(kerbal));
            return crew;
        }

        /// <summary>The crewed parts that have an interior, in the order of the ship's parts. The crew is
        /// <paramref name="seating"/>'s, or the snapshot's when that is null.</summary>
        internal static List<GhostCabinSpec> ReadCabins(ConfigNode snapshot,
            Func<string, string> partNameOf, Func<string, string> interiorOf, CrewSeating seating = null)
        {
            var found = new List<GhostCabinSpec>();
            ConfigNode[] parts = snapshot != null ? snapshot.GetNodes("PART") : null;
            Func<ConfigNode, string[]> crewOf = seating == null ? CrewOwnNames.OfSnapshot(snapshot, null) : null;
            for (int i = 0; parts != null && i < parts.Length; i++)
            {
                if (!uint.TryParse(parts[i].GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint pid) || pid == 0)
                    continue;
                List<string> crew = seating != null ? CrewBySeat(seating.Seats, pid) : SnapshotCrew(crewOf(parts[i]));
                if (crew.Count == 0) continue;
                string name = partNameOf(parts[i].GetValue("name") ?? parts[i].GetValue("part"));
                string interior = string.IsNullOrEmpty(name) ? null : interiorOf(name);
                if (string.IsNullOrEmpty(interior)) continue;
                var spec = new GhostCabinSpec { PartPid = pid, PartName = name, InteriorName = interior };
                spec.Crew.AddRange(crew);
                spec.Viewer = crew.FindIndex(kerbal => kerbal != null);
                found.Add(spec);
            }
            return found;
        }

        /// <summary>The cabin once from the eyes of each kerbal in it, by seat.</summary>
        internal static List<GhostCabinSpec> ViewsOf(GhostCabinSpec cabin)
        {
            var views = new List<GhostCabinSpec>();
            for (int seat = 0; seat < cabin.Crew.Count; seat++)
                if (!string.IsNullOrEmpty(cabin.Crew[seat]))
                    views.Add(cabin.From(seat));
            return views;
        }

        /// <summary>"0=Jebediah Kerman,2=Bob Kerman", for the log.</summary>
        internal static string DescribeSeats(List<string> crew)
        {
            var words = new List<string>();
            for (int i = 0; i < crew.Count; i++)
                if (!string.IsNullOrEmpty(crew[i]))
                    words.Add(i.ToString(CultureInfo.InvariantCulture) + "=" + crew[i]);
            return string.Join(",", words.ToArray());
        }

        private static List<string> SnapshotCrew(string[] kerbals)
        {
            var crew = new List<string>(kerbals);
            crew.RemoveAll(string.IsNullOrEmpty);
            return crew;
        }

        /// <summary>The name of a kerbal's view of a cabin: "IVA, Jebediah Kerman".</summary>
        internal static string ViewName(GhostCabinSpec cabin) => "IVA, " + cabin.Crew[cabin.Viewer];

        /// <summary>
        /// Whether the speed reads orbital, as stock switches it (<c>FlightGlobals.UpdateSpeedMode</c>):
        /// up at <paramref name="switchUp"/> body radii, back down at <paramref name="switchDown"/>.
        /// </summary>
        internal static bool OrbitSpeedShown(bool shownNow, double altitude, double bodyRadius, double switchUp, double switchDown)
        {
            return shownNow ? !(altitude < bodyRadius * switchDown) : altitude > bodyRadius * switchUp;
        }

        /// <summary>The unit of a speed on the cabin's display (<c>InternalSpeed.OnUpdate</c>).</summary>
        internal enum SpeedUnit { MetersPerSecond, KilometersPerSecond, MegametersPerSecond }

        /// <summary>The number, format and unit of a speed on the cabin's display (<c>InternalSpeed.OnUpdate</c>).</summary>
        internal static double SpeedNumber(double speed, out string format, out SpeedUnit unit)
        {
            unit = SpeedUnit.MetersPerSecond;
            if (speed >= 10000000.0)
            {
                unit = SpeedUnit.MegametersPerSecond;
                speed /= 1000000.0;
            }
            else if (speed >= 10000.0)
            {
                unit = SpeedUnit.KilometersPerSecond;
                speed /= 1000.0;
            }
            format = speed >= 1000.0 ? "N0" : speed >= 100.0 ? "F1" : "F2";
            return speed;
        }

        /// <summary>The turn in degrees, 0 to 360, of an altimeter hand that goes round once in
        /// <paramref name="metersPerTurn"/> (<c>InternalAltimeterThreeHands</c>: 1, 10 and 100 km).</summary>
        internal static float AltimeterHandDegrees(double altitude, double metersPerTurn)
        {
            double turns = altitude / metersPerTurn;
            return (float)((turns - Math.Floor(turns)) * 360.0);
        }

        /// <summary>The atmosphere gauge's place, 0 (no air) to 1 (sea level) (<c>InternalAtmosphereDepth</c>).</summary>
        internal static float AirGauge(double density, double seaLevelDensity)
        {
            if (!(density > 0.0) || !(seaLevelDensity > 0.0)) return 0f;
            return (float)Math.Pow(Math.Min(1.0, density / seaLevelDensity), 0.25);
        }

        /// <summary>The radar altimeter's height: over the ground, or over the sea where the ground is below it.</summary>
        internal static double RadarHeight(double altitude, double terrainAltitude)
        {
            return terrainAltitude > 0.0 ? altitude - terrainAltitude : altitude;
        }

        /// <summary>One step of the head's turn, kept inside stock's limits (<c>InternalCamera</c>).</summary>
        internal static void StepLook(ref float pitch, ref float yaw, float pitchStep, float yawStep,
            float minPitch, float maxPitch, float maxYaw)
        {
            pitch = Math.Max(minPitch, Math.Min(maxPitch, pitch + pitchStep));
            yaw = Math.Max(-maxYaw, Math.Min(maxYaw, yaw + yawStep));
        }
    }
}
