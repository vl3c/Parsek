using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One model object an adjustable fairing copies, and where its copy stands.</summary>
    internal sealed class AdjustableFairingPiece
    {
        internal string TransformName;
        internal Vector3 RootOffset;
        internal bool Enabled = true;

        internal bool IsUsable => Enabled && !string.IsNullOrEmpty(TransformName);
    }

    /// <summary>The fairing one <c>ModuleSimpleAdjustableFairing</c> builds.</summary>
    internal sealed class AdjustableFairingPlan
    {
        /// <summary>Null for a piece the config does not have.</summary>
        internal AdjustableFairingPiece WallBase, Wall, Cone, Cap;
        internal float SegmentLength;
        internal Vector3 Axis = Vector3.up;
        internal int Slices = 2;
        internal float Scale = 1f;
        /// <summary>How many walls stand between the base and the cone.</summary>
        internal int Segments;

        internal IEnumerable<string> PieceNames()
        {
            foreach (AdjustableFairingPiece piece in new[] { WallBase, Wall, Cone, Cap })
                if (piece != null && piece.IsUsable) yield return piece.TransformName;
        }
    }

    /// <summary>
    /// Pure rules for SimpleAdjustableFairings 1.12 (decompiled): the module copies pieces of the
    /// part's model into slices when the part starts and destroys the originals, so the ghost builds
    /// the same from the part config, the shown B9 subtypes' data for the module, and the snapshot's
    /// saved wall count. <c>ConfigNode.LoadObjectFromConfig</c> writes the values a node has into the
    /// piece the module already holds, so a subtype changes only the values it names.
    /// </summary>
    internal static class GhostAdjustableFairing
    {
        /// <summary>The part's fairing; null for a part without the module or without a cone, which the
        /// module refuses.</summary>
        internal static AdjustableFairingPlan Resolve(
            ConfigNode partConfig, ConfigNode snapshotPart, List<B9ModuleSelection> subtypes)
        {
            ConfigNode module = FindModule(partConfig);
            if (module == null) return null;
            var plan = new AdjustableFairingPlan();
            ReadFields(plan, module);
            foreach (B9ModuleRule rule in GhostB9Subtypes.ModuleRulesFor(
                subtypes, ModPartModuleTable.AdjustableFairingModuleName, module.GetValue))
                if (rule.Data != null) ReadFields(plan, rule.Data);
            ConfigNode saved = FindModule(snapshotPart);
            if (saved != null && TryFloat(saved.GetValue("numSegments"), out float segments)) plan.Segments = (int)segments;
            return plan.Cone != null && plan.Cone.IsUsable ? plan : null;
        }

        private static void ReadFields(AdjustableFairingPlan plan, ConfigNode node)
        {
            if (TryFloat(node.GetValue("segmentLength"), out float length)) plan.SegmentLength = length;
            if (TryFloat(node.GetValue("scale"), out float scale)) plan.Scale = scale;
            if (TryFloat(node.GetValue("numSlices"), out float slices)) plan.Slices = (int)slices;
            if (TryFloat(node.GetValue("numSegments"), out float segments)) plan.Segments = (int)segments;
            plan.Axis = GhostB9Subtypes.ParseVector(node.GetValue("axis")) ?? plan.Axis;
            ReadPiece(ref plan.WallBase, node.GetNode("WALL_BASE"));
            ReadPiece(ref plan.Wall, node.GetNode("WALL"));
            ReadPiece(ref plan.Cone, node.GetNode("CONE"));
            ReadPiece(ref plan.Cap, node.GetNode("CAP"));
        }

        private static void ReadPiece(ref AdjustableFairingPiece piece, ConfigNode node)
        {
            if (node == null) return;
            if (piece == null) piece = new AdjustableFairingPiece();
            string name = node.GetValue("transformName")?.Trim();
            if (!string.IsNullOrEmpty(name)) piece.TransformName = name;
            piece.RootOffset = GhostB9Subtypes.ParseVector(node.GetValue("rootOffset")) ?? piece.RootOffset;
            string enabled = node.GetValue("enabled");
            if (enabled != null) piece.Enabled = string.Equals(enabled.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        }

        private static ConfigNode FindModule(ConfigNode part)
        {
            if (part == null) return null;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
                if (module.GetValue("name") == ModPartModuleTable.AdjustableFairingModuleName) return module;
            return null;
        }

        private static bool TryFloat(string text, out float value)
            => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
    }

    /// <summary>
    /// Pure rules for Interstellar Fuel Switch's filling tanks (<c>AnimatedContainerContent</c> and its
    /// subclass <c>InflatableStorageTank</c>, 3.30.0, decompiled <c>Update</c>): the clip stands at the share
    /// of the named resource, or of everything with a mass when none is named, or of everything.
    /// </summary>
    internal static class GhostFillClips
    {
        /// <summary>The clip's position, 0 to 1. <paramref name="density"/> gives a resource's density;
        /// a resource it does not know counts as one without a mass.</summary>
        internal static float Position(
            ConfigNode partNode, string resourceName, double exponent, double maximumRatio, Func<string, float> density)
        {
            double ratio = -1.0;
            ConfigNode[] resources = partNode != null ? partNode.GetNodes("RESOURCE") : new ConfigNode[0];
            if (!string.IsNullOrEmpty(resourceName))
                foreach (ConfigNode resource in resources)
                    if (resource.GetValue("name") == resourceName) ratio = Share(new[] { resource });
            if (ratio < 0.0)
            {
                ConfigNode[] heavy = Array.FindAll(resources, r => density(r.GetValue("name")) > 0f);
                ratio = Share(heavy.Length > 0 ? heavy : resources);
            }
            if (maximumRatio > 0.0 && maximumRatio != 1.0) ratio = Math.Min(ratio / maximumRatio, 1.0);
            if (exponent != 1.0) ratio = Math.Pow(ratio, exponent);
            return double.IsNaN(ratio) ? 0f : (float)Math.Round(Math.Min(Math.Max(ratio, 0.0), 1.0), 3);
        }

        private static double Share(ConfigNode[] resources)
        {
            double amount = 0.0, most = 0.0;
            foreach (ConfigNode resource in resources)
            {
                amount += Number(resource.GetValue("amount"));
                most += Number(resource.GetValue("maxAmount"));
            }
            return most > 0.0 ? amount / most : 0.0;
        }

        private static double Number(string text)
            => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0.0;
    }
}
