using System;

namespace Parsek
{
    /// <summary>
    /// Whose flights this PC's player wants to see: <c>SHOW { RIVAL { playerId show } }</c> of
    /// <c>local.cfg</c> (design 6.1). A rival without a row is shown.
    /// </summary>
    internal static class RaceShow
    {
        internal const string NodeRival = "RIVAL";
        internal const string KeyShow = "show";

        /// <param name="show"><see cref="RaceLocal.Show"/>; may be null.</param>
        internal static bool IsShown(ConfigNode show, string playerId)
        {
            ConfigNode row = show == null ? null
                : Array.Find(show.GetNodes(NodeRival), r => r.GetValue(RaceLinkCodec.KeyPlayerId) == playerId);
            bool shown;
            return row == null || !bool.TryParse(row.GetValue(KeyShow), out shown) || shown;
        }

        /// <summary>A copy of <paramref name="show"/> that says so of one rival; whatever else it holds stays.</summary>
        internal static ConfigNode With(ConfigNode show, string playerId, bool shown)
        {
            var node = new ConfigNode(RaceManifestCodec.NodeShow);
            if (show != null)
            {
                foreach (ConfigNode.Value value in show.values)
                    node.AddValue(value.name, value.value);
                foreach (ConfigNode child in show.nodes)
                {
                    if (child.name != NodeRival || child.GetValue(RaceLinkCodec.KeyPlayerId) != playerId)
                        child.CopyTo(node.AddNode(child.name));
                }
            }
            ConfigNode row = node.AddNode(NodeRival);
            row.AddValue(RaceLinkCodec.KeyPlayerId, playerId);
            row.AddValue(KeyShow, shown ? "True" : "False");
            return node;
        }
    }
}
