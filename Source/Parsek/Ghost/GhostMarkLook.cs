using System;
using UnityEngine;

namespace Parsek
{
    /// <summary>What a mark looks like at one moment, as far as it changes while it grows.</summary>
    internal struct GhostMarkShown
    {
        /// <summary>How much of the surface is covered (0 to 1) and how hot the metal looks (0 to 1).</summary>
        internal float cover, heat;
        /// <summary>The side it came from, in the part's own axes, and how steadily it came from there.</summary>
        internal Vector3 from;
        internal float steady;
        /// <summary>Soot: the middle and the size of the spot, the way the gas ran, the share a nozzle made itself.</summary>
        internal Vector3 spot, flow;
        internal float spotRadius, self;
        /// <summary>Dust: its colour and the share that came in low over the ground.</summary>
        internal Vector3 color;
        internal float ring;

        /// <summary>Losket draws nothing under this.</summary>
        internal const float MinCover = 0.02f;
        internal bool IsDrawn => cover >= MinCover;

        // The steps the drawn mark follows the recorded one in: too small to see, and rare enough that a
        // growing mark is a few writes a second.
        internal const float CoverStep = 0.01f, HeatStep = 0.02f, ShapeStep = 0.05f;

        /// <summary>The mark has moved, turned or changed colour: more than its cover and heat.</summary>
        internal bool HasAnotherShape(in GhostMarkShown drawn)
            => (from - drawn.from).sqrMagnitude > ShapeStep * ShapeStep
                || Math.Abs(steady - drawn.steady) > ShapeStep
                || (spot - drawn.spot).sqrMagnitude > ShapeStep * ShapeStep
                || (flow - drawn.flow).sqrMagnitude > ShapeStep * ShapeStep
                || Math.Abs(spotRadius - drawn.spotRadius) > ShapeStep
                || Math.Abs(self - drawn.self) > ShapeStep
                || (color - drawn.color).sqrMagnitude > ShapeStep * ShapeStep
                || Math.Abs(ring - drawn.ring) > ShapeStep;

        internal bool HasGrown(in GhostMarkShown drawn)
            => Math.Abs(cover - drawn.cover) >= CoverStep || Math.Abs(heat - drawn.heat) >= HeatStep;
    }

    /// <summary>
    /// Turns a part's saved totals into the parameters Losket 1.2.4 hands its own shader (the three modules'
    /// <c>LateUpdate</c>), by the names of its <c>BurnParams</c> fields. Pure.
    /// </summary>
    internal static class GhostMarkLook
    {
        internal const float ScorchScale = 2e7f, SootScale = 4f, DustScale = 150f;
        private const float TemperMin = 400f, TemperMax = 650f;
        private const int SootQueue = 2101, DustQueue = 2102;
        private const float TilesPattern = 1.5f;
        private const float MaxHullRadius = 100f;

        /// <summary>The fields of the mod's <c>BurnParams</c> that <see cref="Fill"/> writes.</summary>
        internal static readonly string[] Fields =
        {
            "BurnMag", "PeakTemp", "TemperGain", "DirPower", "Wrap", "RingMask", "Spread", "Sharpness", "Streak", "NoiseScale",
            "Pattern", "Bleach", "DepositColor", "RenderQueue", "PartToPattern", "UsePatternWindow", "PatternWindowMin",
            "PatternWindowRange", "SpotEnabled", "SpotPosPart", "SpotRadius", "SpotFlowPart", "SpotStretch", "SootGain",
            "SpotCut", "NoiseWarp", "Matte", "UseEnvelope", "EnvelopeMin", "EnvelopeMax", "TileSize", "TileLeak",
            "TileBroken", "TileLength", "TileFan", "TileEdgeWear", "TileStyle", "TileSeed", "FreezePose", "MetalParts",
        };

        internal static GhostMarkShown Show(GhostMarkKind kind, in GhostMarkTotals t)
        {
            var s = new GhostMarkShown { from = Vector3.down };
            float dose = t.Dose(kind);
            if (!(dose > 0f)) return s;
            switch (kind)
            {
                case GhostMarkKind.Scorch:
                    s.cover = Cover(dose, ScorchScale);
                    s.heat = Clamp01((t.peakSkinTemp - TemperMin) / (TemperMax - TemperMin));
                    s.from = Unit(t.scorchDir, Vector3.down);
                    s.steady = Clamp01(t.scorchDir.magnitude / dose);
                    break;
                case GhostMarkKind.Soot:
                    s.cover = Cover(dose, SootScale);
                    s.heat = Clamp01(t.sootPeakFlux * 1.5f);
                    s.from = Unit(t.sootDir, Vector3.down);
                    s.steady = Clamp01(t.sootDir.magnitude / dose);
                    s.self = Clamp01(t.sootSelf / dose);
                    s.spot = t.sootPos / dose;
                    s.spotRadius = (float)Math.Sqrt(Math.Max(t.sootSpread / dose - s.spot.sqrMagnitude, 0.01f));
                    s.flow = Unit(t.sootFlow, -s.from);
                    break;
                default:
                    s.cover = Cover(dose, DustScale);
                    s.from = Unit(t.dustDir, Vector3.down);
                    s.color = t.dustColor / dose;
                    s.ring = Clamp01(t.dustRing / dose);
                    break;
            }
            return s;
        }

        /// <summary>Writes the mark's parameters over the mod's defaults. The airflow direction is not among
        /// them: the drawing sets it in the part's own axes.</summary>
        internal static void Fill(GhostMarkKind kind, GhostMarkPart part, in GhostMarkShown s, Action<string, object> set)
        {
            set("BurnMag", s.cover);
            set("PeakTemp", s.heat);
            // The pattern runs on from part to part in the ship's axes, as they were at the first mark.
            set("PartToPattern", part.frameSet ? Rigid(part.framePos, part.frameRot) : Rigid(part.position, part.rotation));
            GhostMarkBox box = part.Box(kind);
            if (box.state == GhostMarkBox.Stowed)
            {
                set("UseEnvelope", true);
                set("EnvelopeMin", box.min);
                set("EnvelopeMax", box.max);
            }
            if (kind == GhostMarkKind.Dust)
            {
                set("Pattern", 0f);
                set("Wrap", 1.7f);
                set("RingMask", s.ring);
                set("DirPower", 0.8f);
                set("Spread", 0f);
                set("Sharpness", 1.2f);
                set("NoiseScale", 5f);
                set("DepositColor", DustColor(s));
                set("RenderQueue", DustQueue);
                return;
            }

            set("Sharpness", part.sharpness);
            set("NoiseScale", part.noiseScale);
            set("Bleach", part.bleach);
            set("DepositColor", part.sootColor);
            set("Matte", part.matte ? 1f : 0f);
            set("MetalParts", part.tileMetalParts);
            // Handed over for soot too, as the mod does, though its shader uses them for the tiles pattern alone.
            set("TileSize", part.tileSize);
            set("TileLeak", part.tileLeak);
            set("TileBroken", part.tileBroken);
            set("TileLength", part.tileLength);
            set("TileFan", part.tileFan);
            set("TileEdgeWear", part.tileEdgeWear);
            set("TileStyle", part.tileStyle);
            set("TileSeed", part.tileSeed);
            if (kind == GhostMarkKind.Soot)
            {
                set("Pattern", 0f);
                set("Streak", 1f);
                set("TemperGain", Lerp(Math.Max(0.35f, part.temper), 0.4f, s.self));
                set("SpotCut", 0.35f * s.self);
                set("NoiseWarp", 1f);
                set("SootGain", Lerp(1f, 0.3f, s.self));
                set("Spread", 0f);
                set("Wrap", Lerp(2f, 1.4f, s.steady * (1f - s.self)));
                set("DirPower", Lerp(0.5f, 1.2f, s.steady));
                set("RenderQueue", SootQueue);
                set("SpotEnabled", true);
                set("SpotPosPart", s.spot);
                set("SpotRadius", s.spotRadius);
                set("SpotFlowPart", s.flow);
                set("SpotStretch", Lerp(3f, 1f, s.self));
                return;
            }

            set("Pattern", part.pattern);
            set("Streak", part.streak);
            set("TemperGain", part.temper);
            set("Wrap", Lerp(2f, 1.3f, s.steady));
            set("DirPower", Lerp(0.5f, 1.5f, s.steady));
            set("FreezePose", !part.unfolds || box.state == GhostMarkBox.Stowed);
            if (part.windowRange > 0f)
            {
                set("UsePatternWindow", true);
                set("PatternWindowMin", part.windowMin);
                set("PatternWindowRange", part.windowRange);
            }
        }

        internal static bool HullKnown(GhostMarkPart part) => part.hullRadius > 0f && part.hullRadius <= MaxHullRadius;

        /// <summary>Its look is read off the seams in the part's own texture, which the mod bakes over some frames.</summary>
        internal static bool ReadsSeams(GhostMarkKind kind, GhostMarkPart part)
            => kind == GhostMarkKind.Scorch && part.pattern > TilesPattern;

        // A thick layer of dust is drawn a little stronger in colour.
        private static Color DustColor(in GhostMarkShown s)
        {
            var color = new Color(s.color.x, s.color.y, s.color.z);
            float thick = Clamp01((s.cover - 0.85f) / 0.15f);
            if (!(thick > 0f)) return color;
            Color.RGBToHSV(color, out float h, out float sat, out float v);
            return Color.HSVToRGB(h, Math.Min(1f, sat * (1f + 0.2f * thick)), Math.Min(1f, v * (1f + 0.05f * thick)));
        }

        // Matrix4x4.TRS is a call into Unity, which the headless suite cannot make.
        internal static Matrix4x4 Rigid(Vector3 pos, Quaternion rot)
        {
            Vector3 x = TrajectoryMath.PureRotateVector(rot, new Vector3(1f, 0f, 0f));
            Vector3 y = TrajectoryMath.PureRotateVector(rot, new Vector3(0f, 1f, 0f));
            Vector3 z = TrajectoryMath.PureRotateVector(rot, new Vector3(0f, 0f, 1f));
            return new Matrix4x4(new Vector4(x.x, x.y, x.z, 0f), new Vector4(y.x, y.y, y.z, 0f),
                new Vector4(z.x, z.y, z.z, 0f), new Vector4(pos.x, pos.y, pos.z, 1f));
        }

        private static float Cover(float dose, float scale) => 1f - (float)Math.Exp(-dose / scale);

        private static Vector3 Unit(Vector3 v, Vector3 fallback)
        {
            float length = v.magnitude;
            return length > 1e-4f ? v / length : fallback;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        private static float Clamp01(float v) => v > 0f ? (v < 1f ? v : 1f) : 0f;
    }
}
