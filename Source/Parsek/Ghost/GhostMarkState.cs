using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>The three marks Losket leaves on a part, in the order it draws them.</summary>
    internal enum GhostMarkKind { Scorch, Soot, Dust }

    /// <summary>What Losket has added up on one part (the saved fields of its three modules).</summary>
    internal struct GhostMarkTotals
    {
        /// <summary>Heat taken in (J/m2 over the threshold), the sum of dose times airflow direction, the
        /// hottest skin, evened out with the parts beside it as the mod draws it.</summary>
        internal float scorchDose, peakSkinTemp;
        internal Vector3 scorchDir;

        internal float sootDose, sootSelf, sootPeakFlux, sootSpread;
        internal Vector3 sootDir, sootFlow, sootPos;

        internal float dustDose, dustRing;
        internal Vector3 dustDir, dustColor;

        internal float Dose(GhostMarkKind kind)
            => kind == GhostMarkKind.Scorch ? scorchDose : kind == GhostMarkKind.Soot ? sootDose : dustDose;

        /// <summary>One kind of these totals, <paramref name="f"/> of the way to <paramref name="b"/>. Every
        /// field is a sum over what was laid down, so in between they are the sums so far.</summary>
        internal GhostMarkTotals Toward(in GhostMarkTotals b, GhostMarkKind kind, float f)
        {
            GhostMarkTotals t = this;
            switch (kind)
            {
                case GhostMarkKind.Scorch:
                    t.scorchDose = Mix(scorchDose, b.scorchDose, f);
                    t.peakSkinTemp = Mix(peakSkinTemp, b.peakSkinTemp, f);
                    t.scorchDir = Mix(scorchDir, b.scorchDir, f);
                    break;
                case GhostMarkKind.Soot:
                    t.sootDose = Mix(sootDose, b.sootDose, f);
                    t.sootSelf = Mix(sootSelf, b.sootSelf, f);
                    t.sootPeakFlux = Mix(sootPeakFlux, b.sootPeakFlux, f);
                    t.sootSpread = Mix(sootSpread, b.sootSpread, f);
                    t.sootDir = Mix(sootDir, b.sootDir, f);
                    t.sootFlow = Mix(sootFlow, b.sootFlow, f);
                    t.sootPos = Mix(sootPos, b.sootPos, f);
                    break;
                default:
                    t.dustDose = Mix(dustDose, b.dustDose, f);
                    t.dustRing = Mix(dustRing, b.dustRing, f);
                    t.dustDir = Mix(dustDir, b.dustDir, f);
                    t.dustColor = Mix(dustColor, b.dustColor, f);
                    break;
            }
            return t;
        }

        private static float Mix(float a, float b, float f) => a + (b - a) * f;
        private static Vector3 Mix(Vector3 a, Vector3 b, float f) => a + (b - a) * f;
    }

    /// <summary>The box a folded part had when it was marked; nothing is drawn outside it.</summary>
    internal struct GhostMarkBox
    {
        internal const int Stowed = 1;
        internal int state;
        internal Vector3 min, max;
    }

    /// <summary>
    /// One saved part as Losket left it: what it added up and how the player set the part's marks up.
    /// Read from a vessel snapshot, never written.
    /// </summary>
    internal sealed class GhostMarkPart
    {
        internal const string ScorchModule = "ModuleLosketBurn";
        internal const string SootModule = "ModuleLosketExhaust";
        internal const string DustModule = "ModuleLosketDust";

        // The two of the mod's four choices a player can turn a part's marks off with.
        private const string TakesNothing = "None", TakesScorchOnly = "Burn", TakesDustOnly = "Dust";

        internal GhostMarkTotals totals;
        internal bool takesScorch = true, takesDust = true;
        internal bool shielded, unfolds;
        /// <summary>The part's place on its vessel (its root part's frame).</summary>
        internal Vector3 position;
        internal Quaternion rotation = Quaternion.identity;

        internal Color sootColor = new Color(0.05f, 0.048f, 0.045f);
        internal float temper = 0.15f, sharpness = 1.3f, streak = 1f, noiseScale = 3f, pattern, bleach;
        internal bool matte = true, tileMetalParts = true;
        internal float tileSize = 0.25f, tileLeak = 0.16f, tileBroken = 0.01f, tileLength = 1.5f,
            tileFan = 6f, tileEdgeWear = 1f, tileStyle, tileSeed;
        internal bool frameSet;
        internal Vector3 framePos;
        internal Quaternion frameRot = Quaternion.identity;
        internal float windowMin, windowRange = -1f;
        internal Vector3 hullTip, hullAxis = Vector3.up;
        internal float hullRadius = -1f;
        internal GhostMarkBox scorchBox, sootBox, dustBox;

        internal bool Takes(GhostMarkKind kind) => kind == GhostMarkKind.Dust ? takesDust : takesScorch;

        internal GhostMarkBox Box(GhostMarkKind kind)
            => kind == GhostMarkKind.Scorch ? scorchBox : kind == GhostMarkKind.Soot ? sootBox : dustBox;

        /// <summary>The same part with nothing on it yet.</summary>
        internal GhostMarkPart Clean()
        {
            var clean = (GhostMarkPart)MemberwiseClone();
            clean.totals = default(GhostMarkTotals);
            return clean;
        }

        /// <summary>The parts of a vessel snapshot by persistent id, without those that carry none of the
        /// mod's modules; null when none does.</summary>
        internal static Dictionary<uint, GhostMarkPart> ReadAll(ConfigNode snapshot)
        {
            ConfigNode[] nodes = snapshot?.GetNodes("PART");
            if (nodes == null) return null;
            var parts = new GhostMarkPart[nodes.Length];
            Dictionary<uint, GhostMarkPart> byPid = null;
            for (int i = 0; i < nodes.Length; i++)
            {
                parts[i] = Read(nodes[i]);
                if (parts[i] == null || !uint.TryParse(nodes[i].GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint pid) || pid == 0)
                    continue;
                (byPid ?? (byPid = new Dictionary<uint, GhostMarkPart>()))[pid] = parts[i];
            }
            if (byPid != null) EvenOutTemperatures(nodes, parts);
            return byPid;
        }

        internal static GhostMarkPart Read(ConfigNode partNode)
        {
            GhostMarkPart part = null;
            foreach (ConfigNode module in partNode.GetNodes("MODULE"))
            {
                string name = module.GetValue("name");
                if (name == ScorchModule) (part ?? (part = new GhostMarkPart())).ReadScorch(module);
                else if (name == SootModule) (part ?? (part = new GhostMarkPart())).ReadSoot(module);
                else if (name == DustModule) (part ?? (part = new GhostMarkPart())).ReadDust(module);
            }
            if (part == null) return null;
            part.position = Vector(partNode, "position", Vector3.zero);
            part.rotation = Rotation(partNode, "rotation");
            part.shielded = Flag(partNode, "shielded", false);
            return part;
        }

        private void ReadScorch(ConfigNode m)
        {
            totals.scorchDose = Number(m, "dose", 0f);
            totals.peakSkinTemp = Number(m, "peakSkinTemp", 0f);
            totals.scorchDir = Vector(m, "dirAccum", Vector3.zero);
            string affected = m.GetValue("affectedBy");
            takesScorch = affected != TakesNothing && affected != TakesDustOnly;
            takesDust = affected != TakesNothing && affected != TakesScorchOnly;
            sootColor = new Color(Number(m, "sootR", sootColor.r), Number(m, "sootG", sootColor.g), Number(m, "sootB", sootColor.b));
            temper = Number(m, "temperIntensity", temper);
            sharpness = Number(m, "sharpness", sharpness);
            streak = Number(m, "streak", streak);
            noiseScale = Number(m, "noiseScale", noiseScale);
            pattern = Number(m, "pattern", pattern);
            bleach = Number(m, "bleach", bleach);
            matte = Flag(m, "matte", matte);
            tileMetalParts = Flag(m, "tileMetalParts", tileMetalParts);
            tileSize = Number(m, "tileSize", tileSize);
            tileLeak = Number(m, "tileLeak", tileLeak);
            tileBroken = Number(m, "tileBroken", tileBroken);
            tileLength = Number(m, "tileLength", tileLength);
            tileFan = Number(m, "tileFan", tileFan);
            tileEdgeWear = Number(m, "tileEdgeWear", tileEdgeWear);
            tileStyle = Number(m, "tileStyle", tileStyle);
            tileSeed = Number(m, "tileSeed", tileSeed);
            frameSet = Flag(m, "patternFrameSet", false);
            framePos = Vector(m, "patternFramePos", Vector3.zero);
            frameRot = Rotation(m, "patternFrameRot");
            windowMin = Number(m, "patternWindowMin", 0f);
            windowRange = Number(m, "patternWindowRange", -1f);
            hullTip = Vector(m, "hullTip", Vector3.zero);
            hullAxis = Vector(m, "hullAxis", Vector3.up);
            hullRadius = Number(m, "hullRadius", -1f);
            scorchBox = ReadBox(m);
        }

        private void ReadSoot(ConfigNode m)
        {
            totals.sootDose = Number(m, "dose", 0f);
            totals.sootSelf = Number(m, "selfDose", 0f);
            totals.sootPeakFlux = Number(m, "peakFlux", 0f);
            totals.sootSpread = Number(m, "spreadAccum", 0f);
            totals.sootDir = Vector(m, "dirAccum", Vector3.zero);
            totals.sootFlow = Vector(m, "flowAccum", Vector3.zero);
            totals.sootPos = Vector(m, "posAccum", Vector3.zero);
            sootBox = ReadBox(m);
        }

        private void ReadDust(ConfigNode m)
        {
            totals.dustDose = Number(m, "dose", 0f);
            totals.dustRing = Number(m, "ringAccum", 0f);
            totals.dustDir = Vector(m, "dirAccum", Vector3.zero);
            totals.dustColor = Vector(m, "colorAccum", Vector3.zero);
            dustBox = ReadBox(m);
        }

        // The mod draws a part's temperature as 40 % its own and 60 % the mean of itself, the part it hangs
        // on and the parts that hang on it.
        private static void EvenOutTemperatures(ConfigNode[] nodes, GhostMarkPart[] parts)
        {
            var sum = new float[parts.Length];
            var count = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null) continue;
                sum[i] += parts[i].totals.peakSkinTemp;
                count[i]++;
                if (!int.TryParse(nodes[i].GetValue("parent"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int p)
                    || p == i || p < 0 || p >= parts.Length || parts[p] == null)
                    continue;
                sum[i] += parts[p].totals.peakSkinTemp;
                count[i]++;
                sum[p] += parts[i].totals.peakSkinTemp;
                count[p]++;
            }
            var even = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null) even[i] = 0.4f * parts[i].totals.peakSkinTemp + 0.6f * (sum[i] / count[i]);
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null) parts[i].totals.peakSkinTemp = even[i];
        }

        private static GhostMarkBox ReadBox(ConfigNode m) => new GhostMarkBox
        {
            state = (int)Number(m, "envState", 0f),
            min = Vector(m, "envMin", Vector3.zero),
            max = Vector(m, "envMax", Vector3.zero),
        };

        private static float Number(ConfigNode node, string key, float fallback)
            => float.TryParse(node.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
                && !float.IsNaN(v) && !float.IsInfinity(v) ? v : fallback;

        private static bool Flag(ConfigNode node, string key, bool fallback)
            => bool.TryParse(node.GetValue(key), out bool v) ? v : fallback;

        // A part module's saved vector is "(x, y, z)" (stock BaseField.GetStringValue), a part's own "x,y,z".
        private static string Bare(ConfigNode node, string key) => node.GetValue(key)?.Trim(' ', '(', ')');

        private static Vector3 Vector(ConfigNode node, string key, Vector3 fallback)
        {
            Vector3 v = WaterfallLightFxPlan.ParseVector3(Bare(node, key), fallback);
            float sum = v.x + v.y + v.z;
            return float.IsNaN(sum) || float.IsInfinity(sum) ? fallback : v;
        }

        private static Quaternion Rotation(ConfigNode node, string key)
        {
            string[] c = Bare(node, key)?.Split(',');
            if (c == null || c.Length < 4) return Quaternion.identity;
            var v = new float[4];
            for (int i = 0; i < 4; i++)
                if (!float.TryParse(c[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return Quaternion.identity;
            float length = (float)Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2] + v[3] * v[3]);
            return length > 1e-4f && !float.IsInfinity(length)
                ? new Quaternion(v[0] / length, v[1] / length, v[2] / length, v[3] / length) : Quaternion.identity;
        }
    }
}
