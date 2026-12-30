using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>A flight the running game holds as merged.</summary>
    internal struct RaceMergedFlight
    {
        internal string Id;
        /// <summary>NaN when its recording names no end.</summary>
        internal double EndUT;
        internal string Name;
    }

    /// <summary>
    /// Which save a player may load inside a running race (design 7.16, owner 2026-12-24): one made in a
    /// flight, that still has every flight of the running game, each of them merged. So a load takes nothing
    /// back that the others can have seen, and nobody goes back and forth between two histories. A save that
    /// holds more than the running game passes: after KSP itself ended early, it brings back what was lost.
    ///
    /// <para>Compared by id and end, never by date or by what was shared: the running game's own list is what
    /// a load would replace, and a flight waits to be shared for a while. The flight that is being flown is in
    /// a save too, as the mission in the air, and counts as merged only once it is.</para>
    /// </summary>
    internal static class RaceLoadRule
    {
        internal const string ReasonOtherGame = "other-game";
        internal const string ReasonNotInFlight = "not-in-flight";
        /// <summary>Followed by the id of the first merged flight the save lacks.</summary>
        internal const string LacksFlightPrefix = "lacks-flight:";

        internal const float MessageSeconds = 8f;

        private const string KeyScene = "scene";
        private const string KeyActive = "isActive";
        private const string KeyPending = "isPending";
        /// <summary>A flight set aside because its file did not read: not merged yet
        /// (<c>InertRecordingTrees.HeldFlightKey</c>, a layer above this one).</summary>
        internal const string KeyHeldFlight = "heldFlight";
        private const string KeyRecordingId = "recordingId";
        private const string KeyEnd = "explicitEndUT";
        private const string KeyName = "vesselName";
        private const string KeyMergeState = "mergeState";
        private const string NotCommitted = "NotCommitted";
        /// <summary>Seconds. A date written and read again can differ in its last digit; no flying is that short.</summary>
        private const double EndSlack = 0.01;

        /// <summary>
        /// Why the save must not be loaded; null when it may be.
        /// </summary>
        /// <param name="file">The parsed save: its GAME node, or the root that holds it.</param>
        /// <param name="running">The mark of the running game.</param>
        /// <param name="merged">The merged flights of the running game.</param>
        /// <param name="flightOnly">
        /// False while Parsek is off in the running game (a KRASH practice, a failed load): the way out of it is to load a
        /// save, and the player may have none that was made in flight.
        /// </param>
        /// <param name="missing">The flight that is not in the save, for <see cref="LacksFlightPrefix"/>.</param>
        internal static string Refuse(ConfigNode file, RaceLink running, IEnumerable<RaceMergedFlight> merged, bool flightOnly,
            out RaceMergedFlight missing)
        {
            missing = default(RaceMergedFlight);
            ConfigNode game = file?.GetNode("GAME") ?? file;
            ConfigNode mark = ScenarioNodeLookup.FindInGameNode(game, RaceFormat.ScenarioModuleName);
            RaceLink link;
            if (mark == null || !RaceLinkCodec.TryRead(mark, out link, out _)
                || link.RaceId != running.RaceId || link.PlayerId != running.PlayerId)
                return ReasonOtherGame;
            if (flightOnly && game.GetValue(KeyScene) != ((int)GameScenes.FLIGHT).ToString(CultureInfo.InvariantCulture))
                return ReasonNotInFlight;
            var held = new Dictionary<string, double>(StringComparer.Ordinal);
            MergedFlights(ScenarioNodeLookup.FindInGameNode(game, ScenarioNodeLookup.ParsekScenarioName))
                .ForEach(flight => held[flight.Id] = flight.EndUT);
            foreach (RaceMergedFlight flight in merged)
            {
                double end;
                // Without an end on either side the comparison is false: then the id alone has to do.
                if (held.TryGetValue(flight.Id, out end) && !(end < flight.EndUT - EndSlack))
                    continue;
                missing = flight;
                return LacksFlightPrefix + flight.Id;
            }
            return null;
        }

        /// <summary>
        /// The merged flights that Parsek's node of a save names: none of a mission that is in the air or waits
        /// for its merge, nor the attempt of an open Re-Fly.
        /// </summary>
        internal static List<RaceMergedFlight> MergedFlights(ConfigNode parsek)
        {
            var flights = new List<RaceMergedFlight>();
            if (parsek == null)
                return flights;
            foreach (ConfigNode tree in parsek.GetNodes(RaceTreeFile.NodeTree))
                AddMergedFlights(tree, flights);
            return flights;
        }

        /// <summary>The same for one mission's node.</summary>
        internal static void AddMergedFlights(ConfigNode tree, List<RaceMergedFlight> flights)
        {
            if (IsTrue(tree, KeyActive) || IsTrue(tree, KeyPending) || tree.HasValue(KeyHeldFlight))
                return;
            foreach (ConfigNode rec in tree.GetNodes(RaceTreeFile.NodeRecording))
            {
                string id = rec.GetValue(KeyRecordingId);
                if (string.IsNullOrEmpty(id) || rec.GetValue(KeyMergeState) == NotCommitted)
                    continue;
                double end;
                if (!double.TryParse(rec.GetValue(KeyEnd), NumberStyles.Float, CultureInfo.InvariantCulture, out end))
                    end = double.NaN;
                flights.Add(new RaceMergedFlight { Id = id, EndUT = end, Name = rec.GetValue(KeyName) });
            }
        }

        private static bool IsTrue(ConfigNode node, string key)
        {
            bool value;
            return bool.TryParse(node.GetValue(key), out value) && value;
        }

        internal static string MessageFor(string reason, RaceMergedFlight missing)
        {
            if (reason == ReasonOtherGame)
                return "Not loaded: that save is not of this multiplayer game.";
            if (reason == ReasonNotInFlight)
                return "Not loaded: a multiplayer game loads only a save made during a flight that is not merged yet.";
            return "Not loaded: that save is from before "
                + (string.IsNullOrEmpty(missing.Name) ? "a flight" : "the flight of " + missing.Name)
                + " was merged, and other players may have seen it. To fly earlier, use Rewind.";
        }
    }
}
