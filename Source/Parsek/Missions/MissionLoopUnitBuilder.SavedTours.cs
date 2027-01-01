using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    // The launches of tours over a save and a load, once a station of theirs was moved: those that have left are not the ones its
    // present orbit gives (TourLaunches.HasMoved). Kept are the times of all that left, and for the ships that may still be drawn
    // what the stations answered as each was found, so that it is found again.
    internal static partial class MissionLoopUnitBuilder
    {
        private const string SavedTourNode = "TOUR", SavedShipNode = "SHIP";
        // Names launches that a save cannot keep: a load in the same session finds them in memory.
        private const string KeptInMemoryKey = "inMemory";
        // A ship that left by the timing of 1.0.6, before the update.
        private const string Of106Key = "asOf106";
        // So many launches that are over keep their times. Of those before, their number is kept, by which a route counts its runs.
        private const int MostTimesKept = 50, MostCounted = 1000000;
        // The clock of the load while a ship of it is timed by an earlier one (TimeAgain), -infinity for one that is over; NaN else.
        private static double savedToursAskedAtUT = double.NaN;

        // By mission id, until the first build of that flight takes them up.
        private static readonly Dictionary<string, List<ConfigNode>> savedTours = new Dictionary<string, List<ConfigNode>>(StringComparer.Ordinal);

        private static int SaveTours(ConfigNode all, double nowUT)
        {
            int saved = 0;
            var read = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlownTour flown in toursFlown.Values)
            {
                if (!flown.Launches.HasMoved)
                    continue;
                List<TourLaunches.Left> left = flown.Launches.LeftBy(nowUT);
                // Still being found again: what was loaded is handed on.
                ConfigNode node = left == null ? flown.Loaded?.CreateCopy() ?? NameInMemory(flown) : WriteTour(flown, left, nowUT);
                if (node == null)
                    continue;
                all.AddNode(node);
                saved++;
            }
            foreach (FlownTour flown in toursFlown.Values)
                read.Add(flown.MissionId);
            // Of a mission no scene has built since the load.
            foreach (KeyValuePair<string, List<ConfigNode>> waiting in savedTours)
                foreach (ConfigNode node in read.Contains(waiting.Key) ? new List<ConfigNode>() : waiting.Value)
                {
                    all.AddNode(node.CreateCopy());
                    saved++;
                }
            return saved;
        }

        private static ConfigNode NameInMemory(FlownTour flown)
        {
            var node = new ConfigNode(SavedTourNode);
            node.AddValue("mission", flown.MissionId);
            node.AddValue(KeptInMemoryKey, flown.InMemory = flown.InMemory ?? Guid.NewGuid().ToString("N"));
            return node;
        }

        private static ConfigNode WriteTour(FlownTour flown, List<TourLaunches.Left> left, double nowUT)
        {
            if (left.Count == 0)
                return null;
            var ic = CultureInfo.InvariantCulture;
            var node = new ConfigNode(SavedTourNode);
            node.AddValue("mission", flown.MissionId);
            node.AddValue("flight", flown.Saved.ToString("x16", ic));
            if (flown.Launches.HandsOver)
                node.AddValue("handsOver", "True");
            if (!double.IsInfinity(flown.Launches.ChangedUT))
                node.AddValue("changedUT", flown.Launches.ChangedUT.ToString("R", ic));
            List<TourLaunches.Left> over = left.FindAll(one => one.By == null);
            int first = Math.Max(0, over.Count - MostTimesKept);
            if (first > 0)
                node.AddValue("before", first.ToString(ic));
            node.AddValue("over", string.Join(",", over.Skip(first).Select(one => one.LaunchUT.ToString("R", ic) + ":" + one.RunSeconds.ToString("R", ic))));
            foreach (TourLaunches.Left one in left.Where(one => one.By != null))
            {
                ConfigNode ship = node.AddNode(SavedShipNode);
                ship.AddValue("launchUT", one.LaunchUT.ToString("R", ic));
                if (one.IsOf106)
                    ship.AddValue(Of106Key, "True");
                one.By.SaveInto(ship);
            }
            NoteSavedAt(node, nowUT);
            return node;
        }

        private static int LoadTours(ConfigNode all)
        {
            ConfigNode[] nodes = all?.GetNodes(SavedTourNode) ?? new ConfigNode[0];
            // What this session knew may be another timeline's, but for what the save names.
            var named = new HashSet<string>(nodes.Select(node => node.GetValue(KeptInMemoryKey)).Where(name => name != null), StringComparer.Ordinal);
            foreach (ulong flight in toursFlown.Where(one => one.Value.InMemory == null || !named.Contains(one.Value.InMemory)).Select(one => one.Key).ToList())
                toursFlown.Remove(flight);
            foreach (ConfigNode node in nodes)
            {
                string missionId = node.GetValue("mission");
                if (string.IsNullOrEmpty(missionId) || node.GetValue(KeptInMemoryKey) != null)
                    continue;
                if (!savedTours.TryGetValue(missionId, out List<ConfigNode> ofMission))
                    savedTours[missionId] = ofMission = new List<ConfigNode>();
                ofMission.Add(node.CreateCopy());
            }
            return nodes.Length;
        }

        /// <summary>The saved launches of this flight of <paramref name="mission"/>, once; null when there are none, or the clock is further back.</summary>
        private static TourLaunches TakeUpSavedTour(Mission mission, ulong flight, double nowUT, StationReadings now, Func<bool, double, List<TourLaunches.Left>, TourLaunches> resume,
            out ConfigNode taken)
        {
            taken = null;
            if (double.IsNegativeInfinity(savedToursAskedAtUT) || string.IsNullOrEmpty(mission.Id) || !savedTours.TryGetValue(mission.Id, out List<ConfigNode> ofMission))
                return null;
            var ic = CultureInfo.InvariantCulture;
            ConfigNode node = ofMission.Find(n => n.GetValue("flight") == flight.ToString("x16", ic));
            if (node == null)
                return null;
            ofMission.Remove(node);
            List<TourLaunches.Left> left = IsAtTheSavedTime(node, double.IsNaN(savedToursAskedAtUT) ? nowUT : savedToursAskedAtUT) ? ReadTour(node, now) : null;
            TourLaunches launches = null;
            if (left != null)
            {
                bool changed = double.TryParse(node.GetValue("changedUT"), NumberStyles.Float, ic, out double changedUT);
                launches = resume(node.GetValue("handsOver") == "True", changed ? changedUT : double.NegativeInfinity, left);
            }
            if (!SuppressLogging)
                ParsekLog.Info("Mission", $"MissionLoopUnit: mission='{mission.Name}' saved launches past its stops " +
                    (launches == null ? "not taken up" : $"taken up: left={left.Count.ToString(ic)} inTheAir={left.Count(one => one.By != null).ToString(ic)} of106={left.Count(one => one.IsOf106).ToString(ic)}") +
                    $" savedUT={node.GetValue(SavedAtKey)}");
            taken = launches != null ? node : null;
            return launches;
        }

        private static List<TourLaunches.Left> ReadTour(ConfigNode node, StationReadings now)
        {
            var ic = CultureInfo.InvariantCulture;
            var left = new List<TourLaunches.Left>();
            foreach (string one in (node.GetValue("over") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = one.Split(':');
                if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, ic, out double launchUT) || !double.TryParse(parts[1], NumberStyles.Float, ic, out double runSeconds))
                    return null;
                left.Add(new TourLaunches.Left { LaunchUT = launchUT, RunSeconds = runSeconds });
            }
            if (int.TryParse(node.GetValue("before"), NumberStyles.Integer, ic, out int before) && before > 0 && before < MostCounted && left.Count > 1)
            {
                // When they were is not asked any more: they stand as far apart as the others on average.
                double firstUT = left[0].LaunchUT, apart = (left[left.Count - 1].LaunchUT - firstUT) / (left.Count - 1);
                left.InsertRange(0, Enumerable.Range(0, before).Select(i => new TourLaunches.Left { LaunchUT = firstUT - (before - i) * apart }));
            }
            foreach (ConfigNode ship in node.GetNodes(SavedShipNode))
            {
                StationReadings by = now.AskedAgain(ship);
                if (by == null)
                    return null;
                left.Add(new TourLaunches.Left { By = by, IsOf106 = ship.GetValue(Of106Key) == "True" });
            }
            return left;
        }

        // The flight without the rows it stands in: a load may list the recordings anew.
        private static ulong HashOf(MissionTour tour)
        {
            ulong hash = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.OffsetBasis, tour.Plan.StartUT), tour.Plan.EndUT);
            foreach (string id in tour.Members.Select(tour.IdOf).OrderBy(id => id, StringComparer.Ordinal))
                hash = ReaimWindowDigest.Mix(hash, id);
            foreach (TourWayThere way in tour.Plan.WaysThere)
                hash = ReaimWindowDigest.Mix(hash, way.Stay.FromUT);
            return ReaimWindowDigest.Mix(hash, tour.Plan.Pieces.Count);
        }
    }
}
