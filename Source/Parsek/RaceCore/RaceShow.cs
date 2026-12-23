namespace Parsek
{
    /// <summary>
    /// Whose flights this PC's player wants to see: <c>SHOW { RIVAL { playerId show } }</c> of
    /// <c>local.cfg</c> (design 6.1), read by <see cref="RaceManifestCodec.ReadHiddenRivals"/>. A rival without
    /// a row is shown.
    /// </summary>
    internal static class RaceShow
    {
        /// <summary>A copy of <paramref name="show"/> (<see cref="RaceLocal.Show"/>, may be null) that says so of one rival; whatever else it holds stays.</summary>
        internal static ConfigNode With(ConfigNode show, string playerId, bool shown)
        {
            var node = new ConfigNode(RaceManifestCodec.NodeShow);
            if (show != null)
            {
                foreach (ConfigNode.Value value in show.values)
                    node.AddValue(value.name, value.value);
                foreach (ConfigNode child in show.nodes)
                {
                    if (child.name != RaceManifestCodec.NodeShowRival || child.GetValue(RaceLinkCodec.KeyPlayerId) != playerId)
                        child.CopyTo(node.AddNode(child.name));
                }
            }
            ConfigNode row = node.AddNode(RaceManifestCodec.NodeShowRival);
            row.AddValue(RaceLinkCodec.KeyPlayerId, playerId);
            row.AddValue(RaceManifestCodec.KeyShow, shown ? "True" : "False");
            return node;
        }
    }
}
