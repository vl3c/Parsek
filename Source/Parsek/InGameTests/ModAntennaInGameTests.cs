using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CommNet;
using UnityEngine;
using static Parsek.InGameTests.FelineRoverGhostTests;
using static Parsek.InGameTests.ModPartModuleGhostTests;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The antennas of CommNet Antennas Extension, and the relay dishes of Near Future Exploration
    /// (todo COMMNET-ANTENNAS-EXTENSION). With Near Future Exploration installed both transmit through its
    /// ModuleDataTransmitterFeedeable, which answers an unloaded vessel's power from a saved value of its own, so
    /// the signal of a replayed ship is compared with the one stock gives the real part, and with the part's config.
    /// Skips when the mod is not installed.
    /// </summary>
    public class ModAntennaInGameTests
    {
        private const string Category = "ModAntennas";
        private const double DeployTimeoutSeconds = 90.0;
        private static readonly string[] Folders = { "CommNetAntennasExtension/", "RemoteTechRedev/" };
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static bool IsAdded(Part prefab)
            => Folders.Any(f => (prefab.partInfo.partUrl ?? "").StartsWith(f, StringComparison.Ordinal));

        private static List<Part> Antennas()
        {
            List<Part> antennas = PartLoader.LoadedPartsList.Select(ap => ap?.partPrefab)
                .Where(p => p?.Modules != null && p.partInfo?.partConfig != null
                    && p.FindModuleImplementing<ModuleDataTransmitter>() != null
                    && (IsAdded(p) || p.partInfo.name.StartsWith("nfex-antenna-relay", StringComparison.Ordinal)))
                .ToList();
            if (!antennas.Any(IsAdded)) InGameAssert.Skip("CommNet Antennas Extension is not installed");
            return antennas;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Every antenna of CommNet Antennas Extension and Near Future Exploration's relay dishes: a replay of the real part has the signal stock gives the real one, folded and out, and its dish folds out and in like the real one")]
        public IEnumerator EveryAntennaHasItsRealRangeOnAReplay()
        {
            var wrong = new List<string>();
            int added = 0, others = 0, folding = 0;
            IEnumerator run = OnEveryRealPart(Antennas(), (prefab, real) =>
            {
                if (IsAdded(prefab)) added++;
                else others++;
                if (real.FindModuleImplementing<ModuleDeployablePart>() != null) folding++;
                return CompareSignal(prefab, real, wrong);
            });
            while (run.MoveNext()) yield return run.Current;
            ParsekLog.Info("TestRunner", $"{Category} signal: added={added} others={others} folding={folding} wrong={wrong.Count}");
            foreach (string line in wrong) ParsekLog.Info("TestRunner", $"{Category} signal wrong: {line}");
            InGameAssert.IsTrue(wrong.Count == 0, $"{wrong.Count} differ, first {(wrong.Count > 0 ? wrong[0] : "")}");
        }

        private static IEnumerator CompareSignal(Part prefab, Part real, List<string> wrong)
        {
            string what = prefab.partInfo.name;
            var antenna = real.FindModuleImplementing<ModuleDataTransmitter>();
            var dish = real.FindModuleImplementing<ModuleDeployablePart>();
            CommNetVessel connection = null;
            IEnumerator wait = Until(() => (connection = real.vessel.connection) != null && connection.Comm != null, 10.0);
            while (wait.MoveNext()) yield return wait.Current;
            InGameAssert.IsTrue(connection != null && connection.Comm != null, what + " has no CommNet connection");

            double configured = ConfiguredPower(prefab);
            double t0 = Planetarium.GetUniversalTime();
            Recording first = RecordingOf(prefab, real, t0);
            GhostCommNetVesselSpec asBuilt = GhostCommNetDerivation.DeriveSpec(first.VesselSnapshot, Category);
            Compare(what + (dish != null ? " folded" : ""), antenna, connection, asBuilt, null, t0 + 1.0,
                dish != null ? 0.0 : configured, wrong);
            if (dish == null) yield break;

            Dictionary<string, List<Transform>> meshes = real.GetComponentsInChildren<Transform>(true)
                .GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.ToList());
            Dictionary<string, List<Pose>> folded = Stand(meshes);
            dish.Extend();
            wait = Until(() => dish.deployState == ModuleDeployablePart.DeployState.EXTENDED, DeployTimeoutSeconds);
            while (wait.MoveNext()) yield return wait.Current;
            InGameAssert.IsTrue(dish.deployState == ModuleDeployablePart.DeployState.EXTENDED, what + " never folded out");
            yield return null;
            Dictionary<string, List<Pose>> open = Stand(meshes);
            AddDeploy(first, real, t0 + 100.0, PartEventType.DeployableExtended);
            Compare(what + " out", antenna, connection, GhostCommNetDerivation.DeriveSpec(
                RecordingOf(prefab, real, t0).VesselSnapshot, Category), null, t0 + 1.0, configured, wrong);
            Compare(what + " folded out in flight", antenna, connection, asBuilt, first.PartEvents, t0 + 101.0, configured, wrong);

            dish.Retract();
            wait = Until(() => dish.deployState == ModuleDeployablePart.DeployState.RETRACTED, DeployTimeoutSeconds);
            while (wait.MoveNext()) yield return wait.Current;
            InGameAssert.IsTrue(dish.deployState == ModuleDeployablePart.DeployState.RETRACTED, what + " never folded in");
            yield return null;
            Dictionary<string, List<Pose>> foldedAgain = Stand(meshes);
            AddDeploy(first, real, t0 + 300.0, PartEventType.DeployableRetracted);
            Compare(what + " folded in again", antenna, connection, asBuilt, first.PartEvents, t0 + 301.0, 0.0, wrong);

            WithGhost(first, state =>
            {
                DeployableGhostInfo clip = null;
                state.deployableInfos?.TryGetValue(real.persistentId, out clip);
                InGameAssert.IsTrue(clip != null && clip.transforms.Count > 0, what + ": the replay's dish does not move");
                foreach ((double ut, string when, Dictionary<string, List<Pose>> stand) in new[]
                    { (t0 + 1.0, "folded", folded), (t0 + 290.0, "out", open), (t0 + 490.0, "folded in", foldedAgain) })
                {
                    Play(first, state, ut);
                    // A second frame ends a clip the first one started.
                    Play(first, state, ut + 1.0);
                    string off = clip.transforms.Select(moved => Off(moved.t, stand)).FirstOrDefault(o => o != null);
                    if (off != null) wrong.Add($"{what} {when}: {off}");
                }
                // A dish whose model is built open stands open until it is first used: stock stops its
                // clip before it is drawn (GhostVisualBuilder.IsClipStoppedAtStart).
                int openAtStart = folded.Count(mesh => mesh.Value.Where((p, i) => Differ(p, foldedAgain[mesh.Key][i])).Any());
                ParsekLog.Info("TestRunner",
                    $"{Category} dish '{what}': moving={clip.transforms.Count} openAtStart={openAtStart}");
            });
        }

        private struct Pose
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
        }

        private static bool Differ(Pose a, Pose b)
            => (a.Position - b.Position).magnitude >= 0.01f || Quaternion.Angle(a.Rotation, b.Rotation) >= 1f
                || (a.Scale - b.Scale).magnitude >= 0.01f;

        private static Pose PoseOf(Transform t)
            => new Pose { Position = t.localPosition, Rotation = t.localRotation, Scale = t.localScale };

        private static Dictionary<string, List<Pose>> Stand(Dictionary<string, List<Transform>> meshes)
            => meshes.ToDictionary(m => m.Key, m => m.Value.Select(PoseOf).ToList());

        private static string Off(Transform moved, Dictionary<string, List<Pose>> stand)
        {
            if (!stand.TryGetValue(moved.name, out List<Pose> same)) return $"the real part has no '{moved.name}'";
            Pose ghost = PoseOf(moved);
            if (same.Any(p => !Differ(p, ghost))) return null;
            return $"'{moved.name}' stands at {Text(ghost)}, on the real part at {Text(same[0])}";
        }

        private static string Text(Pose p)
            => $"{p.Position.ToString("F3")} {p.Rotation.eulerAngles.ToString("F1")} scale {p.Scale.ToString("F3")}";

        private static void AddDeploy(Recording rec, Part real, double ut, PartEventType type)
            => rec.PartEvents.Add(new PartEvent
            {
                ut = ut, partPersistentId = real.persistentId, partName = real.partInfo.name, eventType = type,
            });

        private static double ConfiguredPower(Part prefab)
        {
            ConfigNode transmitter = prefab.partInfo.partConfig.GetNodes("MODULE")
                .FirstOrDefault(m => (m.GetValue("name") ?? "").StartsWith("ModuleDataTransmitter", StringComparison.Ordinal));
            InGameAssert.IsTrue(double.TryParse(transmitter?.GetValue("antennaPower"), NumberStyles.Float, IC, out double power)
                && power > 0.0, prefab.partInfo.name + " has no antennaPower in its config");
            return power;
        }

        /// <summary>The real part's signal (stock's own UpdateComm), the replay's and the config's are one number.</summary>
        private static void Compare(string what, ModuleDataTransmitter antenna, CommNetVessel connection,
            GhostCommNetVesselSpec spec, IList<PartEvent> events, double ut, double wanted, List<string> wrong)
        {
            double modifier = HighLogic.CurrentGame.Parameters.CustomParams<CommNetParams>().rangeModifier;
            GhostCommNetPowers replay = GhostCommNetMath.BuildTimeline(spec, events).Sample(ut).Powers;
            connection.OnNetworkPreUpdate();
            CommNode node = connection.Comm;
            bool relays = antenna.antennaType == AntennaType.RELAY;
            double relay = relays ? wanted : 0.0, transmit = relays ? 0.0 : wanted;
            string line = string.Format(IC,
                "'{0}' module={1} relay real={2:R} replay={3:R} transmit real={4:R} replay={5:R} config={6:R} modifier={7:R}",
                what, antenna.moduleName, node.antennaRelay.power, replay.RelayPower * modifier,
                node.antennaTransmit.power, replay.TransmitPower * modifier, wanted, modifier);
            ParsekLog.Info("TestRunner", $"{Category} range {line}");
            if (!Same(node.antennaRelay.power, relay * modifier) || !Same(replay.RelayPower, relay)
                || !Same(node.antennaTransmit.power, transmit * modifier) || !Same(replay.TransmitPower, transmit))
                wrong.Add(line);
        }

        private static bool Same(double a, double b) => Math.Abs(a - b) <= 1e-6 * Math.Max(1.0, Math.Abs(b));

        private static IEnumerator Until(Func<bool> done, double seconds)
        {
            for (float end = Time.time + (float)seconds; Time.time < end && !done();) yield return null;
        }
    }
}
