using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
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

        internal static GhostPartScaleRead Nothing => new GhostPartScaleRead();
    }

    /// <summary>Reads the factor from the saved MODULE node and the part config's MODULE node of
    /// the same name (null when the config has none).</summary>
    internal delegate GhostPartScaleRead GhostPartScaleFieldReader(ConfigNode savedModule, ConfigNode configModule);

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
    }

    // ==========================================================================================
    // THE ONE PLACE that knows anything about TweakScale's own names, saved fields and timing.
    //
    // PENDING: every member marked PENDING below waits for the decompiled TweakScale
    // (net-lisias-ksp) and TweakScale Rescaled (JonnyOThan) assemblies. Until they are filled in
    // from that evidence ReadSaved answers "nothing", so no ghost changes size.
    // ==========================================================================================
    internal static class GhostPartScaleFields
    {
        /// <summary>The MODULE name in the part config and the saved part. PENDING: confirm it for
        /// both mods.</summary>
        internal const string ModuleName = "TweakScale";

        /// <summary>PENDING: true once <see cref="ReadSaved"/> and <see cref="TryAuthor"/> read and
        /// write the real saved fields. False also keeps the part parity sweep from planning scaled
        /// cases it could not author.</summary>
        internal static bool FieldsKnown => false;

        /// <summary>
        /// PENDING: the factor from the saved module, and from the part config's module when the
        /// save alone is not enough. It must return the final size over the unscaled prefab's size.
        /// </summary>
        internal static GhostPartScaleRead ReadSaved(ConfigNode savedModule, ConfigNode configModule)
            => GhostPartScaleRead.Nothing;

        /// <summary>
        /// PENDING: writes the saved fields of a part resized by <paramref name="factor"/> into its
        /// authored MODULE node, the inverse of <see cref="ReadSaved"/>. False when not possible.
        /// </summary>
        internal static bool TryAuthor(ConfigNode savedModule, ConfigNode configModule, float factor)
            => false;

        // The next three say whether an effect object ends up scaled WITH the part. Stock nests an
        // EFFECTS instance keeping its world scale (ModelMultiParticleFX / ModelParticleFX /
        // PrefabParticleFX NestToParent) in Part.InitializeEffects, which Part.Start calls after
        // ModulesOnStart: an instance nested before the model is resized is resized with it, one
        // nested after keeps its authored world size. Decompiled KSP 1.12.5.

        /// <summary>PENDING: EFFECTS plumes (engines and RCS).</summary>
        internal static bool EffectsPlumesFollow => false;

        /// <summary>PENDING: legacy <c>fx_*</c> plumes, which ModuleEngines.AutoPlaceFXGroup parents
        /// from the engine module's own start.</summary>
        internal static bool LegacyPlumesFollow => false;

        /// <summary>PENDING: Waterfall effects without relative scaling (lamp flares).</summary>
        internal static bool WaterfallFollows => false;
    }

    /// <summary>
    /// The size of a part resized with TweakScale: one uniform factor, read from the part's snapshot
    /// node (and its part config), that the ghost builder multiplies onto the ghost's model node.
    /// Pure except <see cref="LookupPartConfig"/>. The mod's own names live in
    /// <see cref="GhostPartScaleFields"/> alone.
    ///
    /// <para>The part's position and attachment are not touched: stock saves every part's
    /// <c>position</c> in the vessel's frame (ProtoPartSnapshot.Save, KSP 1.12.5), so the neighbours
    /// of a resized part already stand where they were in flight.</para>
    /// </summary>
    internal static class GhostPartScale
    {
        /// <summary>A factor this close to 1 is the prefab size (a ratio of two saved decimals).</summary>
        internal const float UnityTolerance = 1e-5f;

        /// <summary>Longer than any session: one line per part and reason.</summary>
        private const double OncePerSessionSeconds = 1e9;

        internal static GhostPartScaleResult Classify(GhostPartScaleRead read)
        {
            if (!read.HasFactor)
                return read.Problem == null
                    ? new GhostPartScaleResult { Status = GhostPartScaleStatus.None, Factor = 1f }
                    : Rejected(read.Problem);
            // Judged as the float the transform gets: a huge double is an infinite float and a tiny
            // one a zero float.
            float f = (float)read.Factor;
            if (float.IsNaN(f) || float.IsInfinity(f)) return Rejected("non-finite");
            if (f <= 0f) return Rejected("non-positive");
            if (Math.Abs(f - 1f) <= UnityTolerance)
                return new GhostPartScaleResult { Status = GhostPartScaleStatus.None, Factor = 1f };
            return new GhostPartScaleResult { Status = GhostPartScaleStatus.Applied, Factor = f };
        }

        private static GhostPartScaleResult Rejected(string reason)
            => new GhostPartScaleResult { Status = GhostPartScaleStatus.Rejected, Factor = 1f, Reason = reason };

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

        /// <summary>The part's size factor. A part whose snapshot has no resize module keeps the
        /// prefab size. <paramref name="reader"/> is for tests.</summary>
        internal static GhostPartScaleResult Resolve(ConfigNode partConfig, ConfigNode snapshotPart,
            GhostPartScaleFieldReader reader = null)
        {
            ConfigNode saved = FindModule(snapshotPart, GhostPartScaleFields.ModuleName);
            if (saved == null) return Classify(GhostPartScaleRead.Nothing);
            ConfigNode config = FindModule(partConfig, GhostPartScaleFields.ModuleName);
            return Classify((reader ?? GhostPartScaleFields.ReadSaved)(saved, config));
        }

        /// <summary><see cref="Resolve"/>, with a rejected value logged once per part. Every reader of
        /// one part (the build, the splash box, the spawn bounds) shares that line.</summary>
        internal static float ResolveFactor(ConfigNode partConfig, ConfigNode snapshotPart, string partName,
            uint persistentId, GhostPartScaleFieldReader reader = null)
        {
            GhostPartScaleResult result = Resolve(partConfig, snapshotPart, reader);
            if (result.Status == GhostPartScaleStatus.Rejected)
            {
                string pid = persistentId.ToString(CultureInfo.InvariantCulture);
                ParsekLog.WarnRateLimited("GhostVisual", "part-scale-rejected|" + partName + "|" + pid,
                    $"Part '{partName}' pid={pid}: saved {GhostPartScaleFields.ModuleName} size rejected " +
                    $"({result.Reason}); the ghost keeps the prefab size", OncePerSessionSeconds);
            }
            return result.Factor;
        }

        /// <summary><see cref="ResolveFactor(ConfigNode,ConfigNode,string,uint,GhostPartScaleFieldReader)"/>
        /// for a caller that holds only the snapshot PART node; the part config is looked up only for a
        /// part that carries the module.</summary>
        internal static float ResolveSnapshotFactor(ConfigNode snapshotPart, GhostPartScaleFieldReader reader = null)
        {
            if (FindModule(snapshotPart, GhostPartScaleFields.ModuleName) == null) return 1f;
            string partName = SnapshotPartName(snapshotPart);
            uint.TryParse(snapshotPart.GetValue("persistentId"), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out uint pid);
            return ResolveFactor(LookupPartConfig(partName), snapshotPart, partName, pid, reader);
        }

        /// <summary>The PART's <c>name</c>, or the name half of a craft-style <c>part = name_id</c>.</summary>
        private static string SnapshotPartName(ConfigNode snapshotPart)
        {
            string name = snapshotPart.GetValue("name");
            if (!string.IsNullOrEmpty(name)) return name;
            string part = snapshotPart.GetValue("part");
            int cut = part != null ? part.LastIndexOf('_') : -1;
            return cut > 0 ? part.Substring(0, cut) : part;
        }

        // Kept out of line: PartLoader is a Unity object, and a unit test calls the readers above.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ConfigNode LookupPartConfig(string partName)
        {
            if (string.IsNullOrEmpty(partName) || (object)PartLoader.Instance == null) return null;
            return PartLoader.getPartInfoByName(partName)?.partConfig;
        }

        // ----- the sizes a scaled model node does not carry by itself -----

        /// <summary>
        /// The multiplier for an effect object just parented under the scaled model.
        /// <paramref name="worldScaleKept"/>: it was parented keeping its world scale (else its local
        /// scale). <paramref name="follows"/>: the live effect is scaled with the part.
        /// </summary>
        internal static float FxNestFactor(float partScale, bool worldScaleKept, bool follows)
        {
            if (worldScaleKept) return follows ? partScale : 1f;
            return follows ? 1f : 1f / partScale;
        }

        /// <summary>
        /// The multiplier on a PREFAB mount's scale before stock's nesting divides by it
        /// (<c>GhostVisualBuilder.NestedModelFxScale</c>): the live mount was already scaled when an
        /// effect that does not follow the part was nested under it.
        /// </summary>
        internal static float FxMountFactor(float partScale, bool follows) => follows ? 1f : partScale;

        /// <summary>
        /// A strut or fuel line's local z scale. Stock's TrackAnchor writes the distance times
        /// <c>part.scaleFactor</c> under the unscaled model; under a model scaled by
        /// <paramref name="partScale"/> the same distance needs that much less.
        /// </summary>
        internal static float LinkedMeshLineScaleZ(float distance, float prefabScaleFactor, float partScale)
            => distance * prefabScaleFactor / partScale;

        /// <summary>
        /// The local travel of a piston's moving transform per recorded metre. Stock measures
        /// <c>currentExtension</c> in the part's frame, while the moving transform sits under the
        /// scaled model.
        /// </summary>
        internal static float LinearTravelFactor(float partScale) => 1f / partScale;

        /// <summary>The half extent the spawn check uses for an ordinary part: the default, grown by
        /// an enlarged part and never shrunk (the default is already smaller than many parts).</summary>
        internal static float SpawnHalfExtent(float defaultHalfExtent, float partScale)
            => Math.Max(defaultHalfExtent, defaultHalfExtent * partScale);
    }
}
