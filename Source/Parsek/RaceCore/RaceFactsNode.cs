namespace Parsek
{
    /// <summary>
    /// In the save's race node: what is known of the player's own game that no recording and no ledger row
    /// carries (design 7.12, <c>RACE_FACTS</c>). A fact is only ever added: the race scenario puts the loaded one
    /// together with what this game knew already, and a cold load forgets the latter (design 15.7). What a newer
    /// build wrote beside them goes back as it was.
    /// </summary>
    internal sealed class RaceFactsNode : IRaceScenarioChild
    {
        internal const string NodeName = "RACE_FACTS";

        public string ChildNodeName => NodeName;

        private ConfigNode loaded;

        /// <summary>Parsek's test tools were live or ran in this save.</summary>
        internal bool TestTooling { get; private set; }

        internal void Note(bool testTooling)
        {
            TestTooling |= testTooling;
        }

        public void Load(ConfigNode child)
        {
            loaded = child.CreateCopy();
            Note(child.GetValue(StandingCodec.KeyTestTooling) == bool.TrueString);
        }

        public void Save(ConfigNode child)
        {
            loaded?.CopyTo(child);
            if (TestTooling)
                child.SetValue(StandingCodec.KeyTestTooling, bool.TrueString, true);
        }
    }
}
