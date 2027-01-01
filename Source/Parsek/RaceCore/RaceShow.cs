namespace Parsek
{
    /// <summary>
    /// Which rivals this PC's player wants to see: <c>SHOW { RIVAL { playerId show map } }</c> of
    /// <c>local.cfg</c> (design 6.1). <c>show</c> is the Space Race window's switch and takes everything of the
    /// rival away; <c>map</c> is the rival's filter button and takes the ships off the map and the Tracking
    /// Station only. A rival without a row, or a row without the key, is there.
    /// </summary>
    internal static class RaceShow
    {
        /// <summary>A copy of <paramref name="show"/> (<see cref="RaceLocal.Show"/>, may be null) that says so of one rival; whatever else it holds stays.</summary>
        /// <param name="key"><see cref="RaceManifestCodec.KeyShow"/> or <see cref="RaceManifestCodec.KeyOnMap"/>.</param>
        internal static ConfigNode With(ConfigNode show, string playerId, string key, bool value)
        {
            var node = new ConfigNode(RaceManifestCodec.NodeShow);
            var row = new ConfigNode(RaceManifestCodec.NodeShowRival);
            row.AddValue(RaceLinkCodec.KeyPlayerId, playerId);
            if (show != null)
            {
                foreach (ConfigNode.Value each in show.values)
                    node.AddValue(each.name, each.value);
                foreach (ConfigNode child in show.nodes)
                {
                    if (child.name != RaceManifestCodec.NodeShowRival || child.GetValue(RaceLinkCodec.KeyPlayerId) != playerId)
                        child.CopyTo(node.AddNode(child.name));
                    else
                        row = child.CreateCopy();
                }
            }
            row.RemoveValues(key);
            row.AddValue(key, value ? "True" : "False");
            node.AddNode(row);
            return node;
        }
    }
}
