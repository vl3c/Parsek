using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// How a joiner's plugins differ from the race creator's, by name. Information only: what keeps a
    /// joiner out is <see cref="RaceModCheck"/>.
    /// </summary>
    internal sealed class RaceModDiff
    {
        /// <summary>The creator has them and this install does not.</summary>
        internal readonly List<string> Missing = new List<string>();

        /// <summary>This install has them and the creator does not.</summary>
        internal readonly List<string> Extra = new List<string>();

        /// <summary>Both have them, in another version.</summary>
        internal readonly List<string> OtherVersion = new List<string>();

        /// <summary>The same with the versions: <c>&lt;name&gt; &lt;creator's version&gt; (here &lt;own&gt;)</c>.</summary>
        internal readonly List<string> Changed = new List<string>();

        internal int Count => Missing.Count + Extra.Count + OtherVersion.Count;

        /// <summary>Compares two <c>MOD_LIST</c> nodes; the creator's is null when the race file has none.</summary>
        internal static RaceModDiff Compare(ConfigNode creators, ConfigNode own)
        {
            var diff = new RaceModDiff();
            SortedDictionary<string, string> theirs = Read(creators), ours = Read(own);
            foreach (KeyValuePair<string, string> mod in theirs)
            {
                string version;
                if (!ours.TryGetValue(mod.Key, out version))
                    diff.Missing.Add(mod.Key);
                else if (version != mod.Value)
                {
                    diff.OtherVersion.Add(mod.Key);
                    diff.Changed.Add(mod.Key + " " + mod.Value + " (here " + version + ")");
                }
            }
            foreach (string mod in ours.Keys)
            {
                if (!theirs.ContainsKey(mod))
                    diff.Extra.Add(mod);
            }
            return diff;
        }

        private static SortedDictionary<string, string> Read(ConfigNode list)
        {
            var mods = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (list == null)
                return mods;
            foreach (ConfigNode mod in list.GetNodes(RaceManifestCodec.NodeMod))
                mods[RaceText.CleanTitle(mod.GetValue(RaceManifestCodec.KeyModId))] =
                    RaceText.CleanTitle(mod.GetValue(RaceManifestCodec.KeyModVersion) ?? "?");
            return mods;
        }
    }
}
