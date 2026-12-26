using System;
using System.Globalization;

namespace Parsek
{
    /// <summary>Which of the two TweakScale mods wrote a saved module. They share the module name and
    /// cannot be installed together; they size plumes differently.</summary>
    internal enum GhostPartScaleFork
    {
        /// <summary>No key only one of them writes: the size is read, plumes keep their own size.</summary>
        Unknown,
        /// <summary>TweakScale (net-lisias-ksp), read at 2.4.8.9.</summary>
        Lisias,
        /// <summary>TweakScale Rescaled, read at 3.3.2.1.</summary>
        Rescaled,
    }

    /// <summary>The kind of effect a plume was built from, as far as the two mods tell them apart.</summary>
    internal enum GhostPartScalePlume
    {
        /// <summary>A MODEL_MULTI_PARTICLE node.</summary>
        ModelMultiParticle,
        /// <summary>A MODEL_PARTICLE node.</summary>
        ModelParticle,
        /// <summary>A PREFAB_PARTICLE node.</summary>
        PrefabParticle,
        /// <summary>A legacy <c>fx_*</c> system of one of the part's fxGroups.</summary>
        LegacyGroup,
        /// <summary>A SmokeScreen node. SmokeScreen reads the factor off the resize module itself and
        /// sizes the plume by it (<see cref="GhostSmokeScreenPlume.Evaluate"/>), so nothing is done here.</summary>
        SmokeScreen,
    }

    /// <summary>What one saved resize module says: a factor, or why it cannot be read.</summary>
    internal struct GhostPartScaleRead
    {
        /// <summary>True when <see cref="Factor"/> holds the number the save names.</summary>
        internal bool HasFactor;
        /// <summary>The part's size over its unscaled prefab's size (1 = prefab size).</summary>
        internal double Factor;
        /// <summary>Why the saved text gives no number; null when it does, or when the module has
        /// nothing to say (then the part keeps the prefab size, unlogged).</summary>
        internal string Problem;
        internal GhostPartScaleFork Fork;
    }

    /// <summary>How <see cref="GhostPartScale.Classify"/> took a read.</summary>
    internal enum GhostPartScaleStatus
    {
        /// <summary>No resize module, no value, or the prefab size: the ghost is built as it is.</summary>
        None,
        /// <summary>A usable factor other than 1.</summary>
        Applied,
        /// <summary>A value no part can have; the ghost keeps the prefab size and logs once.</summary>
        Rejected,
    }

    internal struct GhostPartScaleResult
    {
        internal GhostPartScaleStatus Status;
        /// <summary>The factor to build with: 1 unless <see cref="Status"/> is Applied.</summary>
        internal float Factor;
        /// <summary>The rejection reason; null otherwise.</summary>
        internal string Reason;
        internal GhostPartScaleFork Fork;
    }

    // ==========================================================================================
    // THE ONE PLACE that knows anything about TweakScale's own names, saved fields and timing, read
    // from the two decompiled assemblies (docs/dev/mod-compatibility-notes.md, "TweakScale", which
    // also lists what was not read). Stock behaviour below is decompiled KSP 1.12.5.
    // ==========================================================================================
    internal static class GhostPartScaleFields
    {
        /// <summary>The MODULE name in the part config and the saved part, the same in both mods. A
        /// duplicate module is renamed <c>TweakScaleRogueDuplicate</c>, so it never matches.</summary>
        internal const string ModuleName = "TweakScale";

        /// <summary>Rescaled only: the factor itself.</summary>
        internal const string FactorKey = "currentScaleFactor";
        /// <summary>Both: the size, in the units of <see cref="DefaultSizeKey"/> (metres or percent).</summary>
        internal const string SizeKey = "currentScale";
        internal const string DefaultSizeKey = "defaultScale";
        /// <summary>What Lisias's module holds in both size fields until a size is known.</summary>
        internal const double UnsetSize = -1.0;

        private static readonly string[] LisiasOnlyKeys = { "active", "available", "DryCost", "OriginalCrewCapacity" };

        internal static GhostPartScaleFork ForkOf(ConfigNode savedModule)
        {
            if (savedModule.HasValue(FactorKey)) return GhostPartScaleFork.Rescaled;
            for (int i = 0; i < LisiasOnlyKeys.Length; i++)
                if (savedModule.HasValue(LisiasOnlyKeys[i])) return GhostPartScaleFork.Lisias;
            return GhostPartScaleFork.Unknown;
        }

        /// <summary>
        /// The factor of a saved module: <see cref="FactorKey"/> when it is a positive number, else
        /// <see cref="SizeKey"/> over <see cref="DefaultSizeKey"/> when both are, else none. A module
        /// with no size (an empty node, or <see cref="UnsetSize"/>) is an unscaled part and has no
        /// problem; any other unusable text is one.
        /// </summary>
        internal static GhostPartScaleRead ReadSaved(ConfigNode savedModule)
        {
            var read = new GhostPartScaleRead { Fork = ForkOf(savedModule) };
            string factorText = savedModule.GetValue(FactorKey);
            string sizeText = savedModule.GetValue(SizeKey);
            string defaultText = savedModule.GetValue(DefaultSizeKey);
            if (TryReadPositive(factorText, out double factor))
            {
                read.HasFactor = true;
                read.Factor = factor;
            }
            else if (TryReadPositive(sizeText, out double size) && TryReadPositive(defaultText, out double byDefault))
            {
                read.HasFactor = true;
                read.Factor = size / byDefault;
            }
            else if (factorText != null || !IsUnset(sizeText))
            {
                read.Problem = $"unusable {FactorKey}='{factorText}' {SizeKey}='{sizeText}' {DefaultSizeKey}='{defaultText}'";
            }
            return read;
        }

        /// <summary>
        /// The size of an Infernal Robotics part: <c>ModuleIRVariant</c> saves the factor it puts on
        /// the part's <c>model</c> child and on <c>rescaleFactor</c> (3.1.22, <c>RefreshVariant</c>).
        /// It touches no plume.
        /// </summary>
        internal static GhostPartScaleRead ReadSavedInfernalSize(ConfigNode savedModule)
            => ReadSavedFactor(savedModule, InfernalRoboticsServo.SizeFactorKey);

        /// <summary>A module that saves the factor itself under one key.</summary>
        internal static GhostPartScaleRead ReadSavedFactor(ConfigNode savedModule, string key)
        {
            var read = new GhostPartScaleRead();
            string text = savedModule.GetValue(key);
            if (TryReadPositive(text, out double factor))
            {
                read.HasFactor = true;
                read.Factor = factor;
            }
            else if (text != null)
            {
                read.Problem = $"unusable {key}='{text}'";
            }
            return read;
        }

        private static bool TryReadPositive(string text, out double value)
            => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && value > 0.0 && !double.IsInfinity(value);

        private static bool IsUnset(string text)
            => text == null || (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                && v == UnsetSize);

        /// <summary>
        /// Writes a part resized by <paramref name="factor"/> into its authored MODULE node, the
        /// inverse of <see cref="ReadSaved"/>, for the mod that will load it. Rescaled loads
        /// <see cref="FactorKey"/>; Lisias needs the part's own default size, so without one
        /// (<paramref name="defaultSize"/> not positive) nothing is written and the answer is false.
        /// </summary>
        internal static bool TryAuthor(ConfigNode savedModule, GhostPartScaleFork installed, double defaultSize, float factor)
        {
            if (savedModule == null || !(factor > 0f) || float.IsInfinity(factor)) return false;
            bool hasDefault = defaultSize > 0.0 && !double.IsInfinity(defaultSize);
            if (installed != GhostPartScaleFork.Rescaled && !hasDefault) return false;
            if (hasDefault)
            {
                savedModule.SetValue(DefaultSizeKey, defaultSize.ToString("R", CultureInfo.InvariantCulture), true);
                savedModule.SetValue(SizeKey, (defaultSize * factor).ToString("R", CultureInfo.InvariantCulture), true);
            }
            if (installed == GhostPartScaleFork.Rescaled)
                savedModule.SetValue(FactorKey, factor.ToString("R", CultureInfo.InvariantCulture), true);
            return true;
        }

        // ----- plumes -----
        // Lisias resizes the model in OnLoad and Rescaled in OnStart, both before Part.Start calls
        // InitializeEffects, whose EFFECTS instances are nested keeping their world scale
        // (NestToParent). So an EFFECTS plume never inherits the part's size: what follows the size
        // is only what the mod then does to the emitter itself.

        /// <summary>The multiplier Rescaled puts on the transform of an emitter whose
        /// <c>scalingMode</c> is Local (no other emitter is touched).</summary>
        internal static float LocalEmitterScale(GhostPartScaleFork fork, GhostPartScalePlume plume, float factor)
        {
            if (fork != GhostPartScaleFork.Rescaled) return 1f;
            switch (plume)
            {
                case GhostPartScalePlume.ModelMultiParticle:
                case GhostPartScalePlume.LegacyGroup: return factor;
                // The system itself was nested (1 / factor), so the square leaves it factor times larger.
                case GhostPartScalePlume.PrefabParticle: return factor * factor;
                default: return 1f;
            }
        }

        /// <summary>The multiplier Lisias puts on a <c>KSPParticleEmitter</c>'s own sizes (particle
        /// size, shape, local velocity, force).</summary>
        internal static float EmitterValueScale(GhostPartScaleFork fork, GhostPartScalePlume plume, float factor)
            => fork == GhostPartScaleFork.Lisias
                && (plume == GhostPartScalePlume.ModelMultiParticle || plume == GhostPartScalePlume.ModelParticle)
                ? factor : 1f;

        /// <summary>
        /// Whether a legacy <c>fx_*</c> plume inherits the part's size. ModuleEngines.OnStart parents
        /// it (AutoPlaceFXGroup, keeping its world scale) and modules start in part order, so only an
        /// engine listed before a module that resizes in OnStart nests it under an unscaled model.
        /// Indices are those of the part's module list; -1 = not on the part.
        /// </summary>
        internal static bool LegacyPlumeInherits(GhostPartScaleFork fork, int engineIndex, int resizeIndex)
            => fork == GhostPartScaleFork.Rescaled && engineIndex >= 0 && resizeIndex > engineIndex;

        /// <summary>The multiplier Rescaled puts on a Waterfall effect's template scale (its position
        /// offset is left alone); Lisias leaves Waterfall alone.</summary>
        internal static float WaterfallScale(GhostPartScaleFork fork, float factor)
            => fork == GhostPartScaleFork.Rescaled ? factor : 1f;
    }

    /// <summary>
    /// The size of a part resized with TweakScale or with Infernal Robotics' own size choice: one uniform factor, read from the part's snapshot
    /// node, that the ghost builder multiplies onto the ghost's model node. Pure. The mod's own names
    /// live in <see cref="GhostPartScaleFields"/> alone.
    ///
    /// <para>The part's position and attachment are not touched: stock saves every part's
    /// <c>position</c> in the vessel's frame (ProtoPartSnapshot.Save, KSP 1.12.5), so the neighbours
    /// of a resized part already stand where they were in flight.</para>
    ///
    /// <para>Three sizes need no correction, because stock's own code already says what a resized part
    /// does (decompiled KSP 1.12.5). A piston's <c>currentExtension</c> is its moving transform's local
    /// position, under the scaled model. A wheel's collider radius is <c>radius * part.rescaleFactor</c>,
    /// which both mods multiply, so the ghost's rolling radius takes the factor. A strut or fuel line is
    /// drawn <c>distance * part.scaleFactor</c> long under the scaled model; neither mod was seen to
    /// change <c>scaleFactor</c>, so a resized one draws its line too long, live and on the ghost.</para>
    /// </summary>
    internal static class GhostPartScale
    {
        /// <summary>A factor this close to 1 is the prefab size (a ratio of two saved decimals).</summary>
        internal const float UnityTolerance = 1e-5f;

        /// <summary>Longer than any session: one line per part and reason.</summary>
        private const double OncePerSessionSeconds = 1e9;

        internal static GhostPartScaleResult Classify(GhostPartScaleRead read)
        {
            var result = new GhostPartScaleResult { Status = GhostPartScaleStatus.None, Factor = 1f, Fork = read.Fork };
            // Judged as the float the transform gets: a huge double is an infinite float and a tiny
            // one a zero float.
            float f = (float)read.Factor;
            if (!read.HasFactor) result.Reason = read.Problem;
            else if (float.IsNaN(f) || float.IsInfinity(f)) result.Reason = "non-finite";
            else if (f <= 0f) result.Reason = "non-positive";
            else if (Math.Abs(f - 1f) > UnityTolerance)
            {
                result.Status = GhostPartScaleStatus.Applied;
                result.Factor = f;
            }
            if (result.Reason != null) result.Status = GhostPartScaleStatus.Rejected;
            return result;
        }

        /// <summary>The first MODULE of a PART node named <paramref name="moduleName"/>, or null.</summary>
        internal static ConfigNode FindModule(ConfigNode part, string moduleName)
        {
            ConfigNode[] modules = part?.GetNodes("MODULE");
            if (modules == null) return null;
            for (int i = 0; i < modules.Length; i++)
                if (string.Equals(modules[i].GetValue("name"), moduleName, StringComparison.Ordinal))
                    return modules[i];
            return null;
        }

        /// <summary>
        /// The size of a snapshot PART node (null and a part without either module: the prefab size).
        /// A part can carry both: Infernal Robotics sets the model's size in <c>OnLoad</c> and
        /// TweakScale Rescaled, whose backstop patch adds its module to every such part, multiplies
        /// what it finds in <c>OnStart</c>, so the factors multiply and a TweakScale size of 1 changes
        /// nothing. A rejected value counts as 1 and is logged once per part; every reader of one part
        /// (the build, the splash box, the spawn bounds) shares that line.
        /// </summary>
        internal static GhostPartScaleResult Resolve(ConfigNode snapshotPart)
        {
            ConfigNode tweak = FindModule(snapshotPart, GhostPartScaleFields.ModuleName);
            ConfigNode infernal = FindModule(snapshotPart, InfernalRoboticsServo.SizeModuleName);
            ConfigNode wheel = FindModule(snapshotPart, KspWheelModule.BaseModuleName);
            GhostPartScaleResult result = tweak == null ? Classify(new GhostPartScaleRead())
                : ClassifyLogged(snapshotPart, GhostPartScaleFields.ModuleName, GhostPartScaleFields.ReadSaved(tweak));
            if (infernal != null)
                result = Times(result, ClassifyLogged(snapshotPart, InfernalRoboticsServo.SizeModuleName,
                    GhostPartScaleFields.ReadSavedInfernalSize(infernal)));
            // KSPWheelBase.setScale puts its own size choice on every child of the model.
            if (wheel != null)
                result = Times(result, ClassifyLogged(snapshotPart, KspWheelModule.BaseModuleName,
                    GhostPartScaleFields.ReadSavedFactor(wheel, KspWheelModule.ScaleField)));
            return result;
        }

        private static GhostPartScaleResult Times(GhostPartScaleResult result, GhostPartScaleResult size)
        {
            if (size.Status == GhostPartScaleStatus.None) return result;
            GhostPartScaleFork fork = result.Fork;
            if (result.Status == GhostPartScaleStatus.Applied && size.Status == GhostPartScaleStatus.Applied)
                size = Classify(new GhostPartScaleRead { HasFactor = true, Factor = (double)result.Factor * size.Factor });
            else if (result.Status == GhostPartScaleStatus.Applied)
                return result;
            size.Fork = fork;
            return size;
        }

        private static GhostPartScaleResult ClassifyLogged(ConfigNode snapshotPart, string moduleName, GhostPartScaleRead read)
        {
            GhostPartScaleResult result = Classify(read);
            if (result.Status == GhostPartScaleStatus.Rejected)
            {
                string partName = snapshotPart.GetValue("name") ?? snapshotPart.GetValue("part");
                string pid = snapshotPart.GetValue("persistentId");
                ParsekLog.WarnRateLimited("GhostVisual", "part-scale-rejected|" + moduleName + "|" + partName + "|" + pid,
                    $"Part '{partName}' pid={pid}: saved {moduleName} size rejected " +
                    $"({result.Reason}); the ghost keeps the prefab size", OncePerSessionSeconds);
            }
            return result;
        }

        /// <summary><see cref="Resolve"/>'s factor alone.</summary>
        internal static float ResolveFactor(ConfigNode snapshotPart) => Resolve(snapshotPart).Factor;

        // ----- the sizes a scaled model node does not carry by itself -----

        /// <summary>
        /// The multiplier for an effect object just parented under the scaled model.
        /// <paramref name="worldScaleKept"/>: it was parented keeping its world scale (else its local
        /// scale). <paramref name="inherits"/>: the live effect was parented before the part was resized.
        /// </summary>
        internal static float FxNestFactor(float partScale, bool worldScaleKept, bool inherits)
        {
            if (worldScaleKept) return inherits ? partScale : 1f;
            return inherits ? 1f : 1f / partScale;
        }

        /// <summary>The half extent the spawn check uses for an ordinary part: the default, grown by
        /// an enlarged part and never shrunk (the default is already smaller than many parts).</summary>
        internal static float SpawnHalfExtent(float defaultHalfExtent, float partScale)
            => Math.Max(defaultHalfExtent, defaultHalfExtent * partScale);
    }
}
