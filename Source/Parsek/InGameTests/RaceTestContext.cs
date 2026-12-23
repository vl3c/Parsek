namespace Parsek.InGameTests
{
    /// <summary>
    /// What an in-game race cell asks of the save it runs in (multiplayer T-29): a loaded race save,
    /// as lane RACE-9 makes one. Anywhere else the cell skips and says so.
    /// <para>It reads the save's own race mark, never <see cref="RaceGate"/>: a gate that misses a
    /// race then fails the cells instead of skipping them.</para>
    /// </summary>
    internal static class RaceTestContext
    {
        private const string Required = "requires a loaded race save (RACE-9) with Parsek running in it";

        /// <summary>The live race scenario of the loaded race save; a Skip ends the cell without one.</summary>
        internal static ParsekRaceScenario RequireRace()
        {
            ProtoScenarioModule proto = FindRaceProto(HighLogic.CurrentGame);
            var scenario = proto != null ? proto.moduleRef as ParsekRaceScenario : null;
            if (scenario == null || scenario.Link == null || ParsekGameModeGate.IsInertForCurrentGame)
                InGameAssert.Skip(Required);
            return scenario;
        }

        /// <summary>The race session of the loaded race save, which must be of the save's own race.</summary>
        internal static RaceSession RequireSession()
        {
            RaceLink link = RequireRace().Link;
            RaceSession session = RaceSession.Current;
            InGameAssert.IsTrue(session != null && RaceGate.SameLink(link, session.Link),
                "a running race save must have the session of its own race");
            return session;
        }

        /// <summary>The race mark's proto in a game, or null.</summary>
        internal static ProtoScenarioModule FindRaceProto(Game game)
        {
            if (game == null || game.scenarios == null)
                return null;
            for (int i = 0; i < game.scenarios.Count; i++)
            {
                ProtoScenarioModule p = game.scenarios[i];
                if (p != null && p.moduleName == RaceFormat.ScenarioModuleName)
                    return p;
            }
            return null;
        }
    }
}
