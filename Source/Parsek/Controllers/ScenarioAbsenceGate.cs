namespace Parsek
{
    /// <summary>
    /// Whether a scene host may run its playback pass this frame: only while a
    /// <c>ParsekScenario</c> exists. On a scene change stock destroys the scenario modules
    /// at the request (<c>ScenarioRunner.OnGameSceneLoadRequested</c>, DestroyImmediate) and then
    /// loads the next scene behind a buffer scene, so the Space Center and Tracking Station hosts
    /// tick on for a few frames. The supersede rows, retirements and tombstones live on the
    /// scenario and read as empty there, so a replaced flight would count as part of the timeline:
    /// in the loop units, the end spawns and the ledger walk (todo LOOP-BUILT-WHILE-LEAVING). The
    /// flight host stands down the same way through its own <c>sceneChangeInProgress</c>.
    ///
    /// <para>No frame of a scene's start is lost: <c>SpaceCenterMain.Start</c> and
    /// <c>SpaceTracking.Start</c> load the game, scenario modules included, before the first
    /// Update of the scene. One instance for each host instance; one line when the pass stops
    /// and one if it goes on.</para>
    /// </summary>
    internal sealed class ScenarioAbsenceGate
    {
        private readonly string tag;
        private int skippedFrames;

        internal ScenarioAbsenceGate(string tag) { this.tag = tag; }

        /// <summary>
        /// True when this frame's playback pass must not run. Called once per Update with whether
        /// <c>ParsekScenario.Instance</c> is there.
        /// </summary>
        internal bool SkipFrame(bool scenarioPresent)
        {
            if (scenarioPresent)
            {
                if (skippedFrames > 0)
                    ParsekLog.Verbose(tag, "ParsekScenario is back after " + skippedFrames
                        + " skipped frame(s): the playback pass goes on");
                skippedFrames = 0;
                return false;
            }
            if (skippedFrames++ == 0)
                ParsekLog.Verbose(tag, "No ParsekScenario instance (the scene is being left): "
                    + "no loop unit rebuild, end spawn or ledger clock until there is one");
            return true;
        }
    }
}
