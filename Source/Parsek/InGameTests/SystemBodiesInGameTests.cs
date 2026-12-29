using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The bodies of the running system, whatever mod made them: prints every one with its numbers, for
    /// a lane to hold them to the table its made-up flights were computed with, and names the split
    /// rules new recordings get there (todo RESCALED-SYSTEMS-SUPPORT). Consumer: the lanes of the
    /// <c>modded-rescale</c> and <c>modded-jnsq</c> installs. Needs no mod.
    /// </summary>
    public class SystemBodiesInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = "SystemBodies", Scene = GameScenes.FLIGHT,
            Description = "Every body orbits inside the sphere of influence of its planet and clear of the ground, and the split rules of new recordings are the ones for this system (prints every body; lanes PP-135, PP-136, PP-165, PP-166)")]
        public void Bodies_FitTogether_AndNewRecordingsGetTheRulesOfThisSystem()
        {
            var problems = new List<string>();
            int bodies = 0;
            foreach (CelestialBody b in FlightGlobals.Bodies)
            {
                if (b == null)
                    continue;
                bodies++;
                ParsekLog.Info("TestRunner", "SystemBodies (FLIGHT) " + OuterPlanetsInGameTests.DescribeBody(b));
                CelestialBody parent = b.referenceBody;
                if (parent == null || parent == b)
                    continue;
                if (b.orbit.ApR + b.sphereOfInfluence > parent.sphereOfInfluence)
                    problems.Add(b.bodyName + " leaves the sphere of influence of " + parent.bodyName);
                if (b.orbit.PeR - b.sphereOfInfluence < parent.Radius)
                    problems.Add(b.bodyName + "'s sphere of influence reaches the ground of " + parent.bodyName);
            }
            InGameAssert.IsTrue(bodies > 0, "no bodies");
            InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems.ToArray()));

            int version = SplitRuleV4.VersionForNewRows();
            InGameAssert.IsTrue(version == SplitRuleV4.Version || version == SplitRuleV4.VersionOwnBodies,
                "new recordings would get split rules " + version.ToString(IC));
            ParsekLog.Info("TestRunner", string.Format(IC,
                "SystemBodies (FLIGHT) PASS: bodies={0} splitRulesOfNewRecordings={1}", bodies, version));
        }
    }
}
