using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// todo GHOST-FLAG-DECAL-BLACK: a ghost's flag decal drew black because stock paints the
    /// vessel's flag in <c>FlagDecal.OnStart</c>, which a prefab never runs, and the ghost cloned
    /// the prefab's placeholder material. This cell builds one-part ghosts from snapshots of live
    /// PartLoader parts that carry a FlagDecal or FlagDecalBackground and reads the cloned flag
    /// renderer: it must draw the recorded flag texture, mirrored when the snapshot says so,
    /// hidden when the snapshot hides it, and the prefab's own material must stay untouched.
    /// The headless half (GhostFlagDecalPlanTests) pins the stock rules.
    /// </summary>
    public class FlagDecalGhostInGameTests
    {
        private readonly InGameTestRunner runner;
        public FlagDecalGhostInGameTests(InGameTestRunner runner) { this.runner = runner; }

        private const uint FixturePartPid = 100000u;
        private const int MaxPartsPerModule = 3;

        /// <summary>Stock flags, any but the new-game default so a placeholder cannot pass.</summary>
        private static readonly string[] CandidateFlags =
            { "Squad/Flags/minmus", "Squad/Flags/kerbin", "Squad/Flags/hexagon", "Squad/Flags/default" };

        [InGameTest(Category = "GhostVisuals", Scene = GameScenes.FLIGHT,
            Description = "A ghost's flag decal and flag part draw the recorded flag (mirrored / hidden as recorded), not a black placeholder")]
        public void GhostFlagDecalDrawsTheRecordedFlag()
        {
            string flagUrl = null;
            Texture2D flagTexture = null;
            for (int i = 0; i < CandidateFlags.Length && flagTexture == null; i++)
            {
                flagTexture = GameDatabase.Instance != null
                    ? GameDatabase.Instance.GetTexture(CandidateFlags[i], false) : null;
                if (flagTexture != null) flagUrl = CandidateFlags[i];
            }
            if (flagTexture == null)
            {
                InGameAssert.Skip("GameDatabase holds none of " + string.Join(",", CandidateFlags));
                return;
            }

            var failures = new List<string>();
            var summary = new List<string>();
            int decalTested = 0;
            int backgroundTested = 0;
            foreach (AvailablePart ap in PartLoader.LoadedPartsList)
            {
                if (ap == null || ap.partPrefab == null || ap.partConfig == null) continue;
                List<FlagDecalGhostPlan> plans = GhostVisualBuilder.ResolveFlagDecalPlans(ap.partConfig, null);
                if (plans.Count == 0) continue;
                bool background = plans[0].background;
                if (background ? backgroundTested >= MaxPartsPerModule : decalTested >= MaxPartsPerModule)
                    continue;

                string err = background
                    ? CheckBackgroundPart(ap, plans[0], flagUrl, flagTexture)
                    : CheckDecalPart(ap, plans[0], flagUrl, flagTexture);
                if (err == "skip") continue;
                if (background) backgroundTested++; else decalTested++;
                summary.Add(ap.name + (err == null ? "=ok" : "=FAIL"));
                if (err != null) failures.Add(ap.name + ": " + err);
                if (decalTested >= MaxPartsPerModule && backgroundTested >= MaxPartsPerModule)
                    break;
            }

            ParsekLog.Info("InGameTest", string.Format(CultureInfo.InvariantCulture,
                "FlagDecalGhost: flag={0} decalParts={1} flagParts={2} [{3}] failures={4}",
                flagUrl, decalTested, backgroundTested, string.Join(" ", summary.ToArray()), failures.Count));
            if (decalTested == 0)
            {
                InGameAssert.Skip("PartLoader holds no part with a FlagDecal whose quad clones");
                return;
            }
            InGameAssert.AreEqual(0, failures.Count,
                "ghost flag decals do not draw the recorded flag: " + string.Join("; ", failures.ToArray()));
        }

        /// <summary>
        /// Builds the FlagDecal part twice (mirrored and shown, then hidden) and reads the quad.
        /// Returns null on success, "skip" when the quad is not cloned, else the failure.
        /// </summary>
        private string CheckDecalPart(AvailablePart ap, FlagDecalGhostPlan plan, string flagUrl, Texture2D flagTexture)
        {
            string quad = plan.transformNames[0];
            Renderer prefabRenderer = FindRenderer(ap.partPrefab.transform, quad);
            if (prefabRenderer == null) return "skip";
            Material prefabMaterial = prefabRenderer.sharedMaterial;
            Texture prefabTexture = prefabMaterial != null ? prefabMaterial.mainTexture : null;

            Renderer shown = BuildAndFind(ap, "FlagDecal", flagUrl, quad,
                new[] { "flagDisplayed", "True", "isMirrored", "True" });
            if (shown == null) return "skip";
            Material m = shown.sharedMaterial;
            if (m == null || m.mainTexture != flagTexture)
                return "quad '" + quad + "' draws '" + (m != null && m.mainTexture != null ? m.mainTexture.name : "<none>")
                    + "' not flag '" + flagUrl + "'";
            if (m.GetTextureScale("_MainTex").x >= 0f)
                return "mirrored flag not flipped";
            if (!shown.enabled)
                return "shown flag renderer disabled";
            if (ReferenceEquals(m, prefabMaterial))
                return "ghost wrote the prefab material";
            if (prefabMaterial != null && prefabMaterial.mainTexture != prefabTexture)
                return "prefab material texture changed";

            Renderer hidden = BuildAndFind(ap, "FlagDecal", flagUrl, quad,
                new[] { "flagDisplayed", "False", "isMirrored", "False" });
            if (hidden == null) return "hidden build lost the quad";
            if (hidden.enabled)
                return "flagDisplayed=False renderer still enabled";
            return null;
        }

        private string CheckBackgroundPart(AvailablePart ap, FlagDecalGhostPlan plan, string flagUrl, Texture2D flagTexture)
        {
            GhostBuildResult build = Build(ap, "FlagDecalBackground", flagUrl,
                new[] { "currentflagUrl", flagUrl, "isMirrored", "False" });
            if (build == null) return "skip";
            Transform part = GhostVisualBuilder.FindGhostPartTransform(build.root, FixturePartPid);
            if (part == null) return "no ghost part";
            int found = 0;
            for (int i = 0; i < plan.transformNames.Count; i++)
            {
                foreach (Transform t in GhostVisualBuilder.FindTransformsRecursive(part, plan.transformNames[i]))
                {
                    Renderer r = t.GetComponent<Renderer>();
                    if (r == null) continue;
                    found++;
                    if (r.sharedMaterial == null || r.sharedMaterial.mainTexture != flagTexture)
                        return "flag mesh '" + t.name + "' does not draw flag '" + flagUrl + "'";
                    if (r.sharedMaterial.renderQueue != GhostVisualBuilder.FlagDecalBackgroundRenderQueue)
                        return "flag mesh '" + t.name + "' renderQueue " + r.sharedMaterial.renderQueue;
                }
            }
            return found == 0 ? "skip" : null;
        }

        private Renderer BuildAndFind(AvailablePart ap, string module, string flagUrl, string quad, string[] kv)
        {
            GhostBuildResult build = Build(ap, module, flagUrl, kv);
            if (build == null) return null;
            Transform part = GhostVisualBuilder.FindGhostPartTransform(build.root, FixturePartPid);
            return part != null ? FindRenderer(part, quad) : null;
        }

        private GhostBuildResult Build(AvailablePart ap, string module, string flagUrl, string[] kv)
        {
            Recording rec = BuildFixture(ap.name, module, flagUrl, kv);
            GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(rec, "ParsekTest_flag_" + ap.name);
            if (build == null || build.root == null) return null;
            runner.TrackForCleanup(build.root);
            return build;
        }

        private static Renderer FindRenderer(Transform root, string name)
        {
            Transform t = GhostVisualBuilder.FindTransformRecursive(root, name);
            return t != null ? t.GetComponent<Renderer>() : null;
        }

        private static Recording BuildFixture(string partName, string module, string flagUrl, string[] kv)
        {
            string idPrefix = "parsektest-flag-" + partName;
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", idPrefix);
            ConfigNode partNode = snapshot.AddNode("PART");
            partNode.AddValue("name", partName);
            partNode.AddValue("persistentId", FixturePartPid.ToString(CultureInfo.InvariantCulture));
            partNode.AddValue("flag", flagUrl);
            ConfigNode moduleNode = partNode.AddNode("MODULE");
            moduleNode.AddValue("name", module);
            moduleNode.AddValue("isEnabled", "True");
            for (int i = 0; i + 1 < kv.Length; i += 2)
                moduleNode.AddValue(kv[i], kv[i + 1]);
            double t0 = Planetarium.GetUniversalTime();
            return new Recording
            {
                RecordingId = idPrefix + "-" + System.Guid.NewGuid().ToString("N").Substring(0, 8),
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
                VesselName = idPrefix,
                VesselPersistentId = FixturePartPid,
                ExplicitStartUT = t0,
                ExplicitEndUT = t0 + 100.0,
                GhostVisualSnapshot = snapshot.CreateCopy(),
                VesselSnapshot = snapshot.CreateCopy()
            };
        }
    }
}
