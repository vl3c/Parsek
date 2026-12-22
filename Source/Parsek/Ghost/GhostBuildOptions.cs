using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Lets a caller of the timeline ghost build change how a snapshot part is built
    /// without the ghost code knowing who the caller is.
    /// </summary>
    internal interface IGhostPartDresser
    {
        /// <summary>
        /// The part name to build in place of the recorded one, or null / empty to keep
        /// the recorded name. Receives the name after the snapshot suffix is stripped. Asked
        /// once per snapshot PART, before the part lookup.
        /// </summary>
        string SubstitutePartName(string recordedPartName);

        /// <summary>
        /// The materials the ghost copy of one model renderer draws with, or null to keep the
        /// ones it has. Asked once per copied renderer, before the variant, flag, heat and
        /// colour stages, which then work on copies of what this returns. Not asked for what the
        /// build makes itself (fairing panels, a generated rock, particle effects).
        ///
        /// <paramref name="materials"/> is a fresh array of SHARED materials: entries may be
        /// replaced, a material in it must never be written. A replacement keeps its source's
        /// name, which the variant rules match on. A material made for this ghost is made with
        /// <c>owner.Copy</c>, a new one per renderer, and is destroyed with the ghost; the build
        /// neither registers nor frees any other material returned here.
        /// </summary>
        /// <param name="partName">The part built: the substitute when there is one.</param>
        /// <param name="source">The renderer copied, on the prefab (or on the library model of a
        /// RealChute canopy).</param>
        Material[] DressMaterials(string partName, Part prefab, Renderer source, Material[] materials,
            GhostAssetOwner owner);
    }

    /// <summary>
    /// Per-build options for <see cref="GhostVisualBuilder.BuildTimelineGhostFromSnapshot"/>
    /// and <see cref="GhostVisualBuilder.TryBeginTimelineGhostBuild"/>. A null options
    /// object, or one with a null dresser, builds exactly what the snapshot names.
    /// </summary>
    internal sealed class GhostBuildOptions
    {
        internal readonly IGhostPartDresser Dresser;

        internal GhostBuildOptions(IGhostPartDresser dresser)
        {
            Dresser = dresser;
        }
    }

    /// <summary>
    /// Gives a playback engine the build options of each ghost. Asked once when a build begins;
    /// the frames a longer build takes go on with that answer. A ghost whose visuals were unloaded,
    /// or whose half-finished build was dropped, begins a new build and asks again. A ghost taken
    /// over at a chain seam is not built, so it keeps the options of the piece before it.
    /// </summary>
    internal interface IGhostBuildOptionsSource
    {
        /// <param name="index">The trajectory's place in the list the engine plays.</param>
        /// <returns>Null builds exactly what the snapshot names.</returns>
        GhostBuildOptions OptionsFor(int index, IPlaybackTrajectory traj);
    }

    /// <summary>
    /// One ghost's material dressing. It sits on the ghost root, so a part built after the ghost is
    /// finished (a held part) is dressed like the rest, and it goes wherever the ghost goes. A
    /// ghost with no dresser has none: every copy site then costs one null check.
    /// </summary>
    internal sealed class GhostPartDressing : MonoBehaviour
    {
        private IGhostPartDresser dresser;
        private GhostAssetOwner owner;
        private int dressedRenderers;

        /// <summary>Puts a dressing on the ghost root <paramref name="owner"/> sits on; null with no dresser.</summary>
        internal static GhostPartDressing Attach(GhostBuildOptions options, GhostAssetOwner owner)
            => options?.Dresser == null ? null : AddTo(owner, options.Dresser);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GhostPartDressing AddTo(GhostAssetOwner owner, IGhostPartDresser dresser)
        {
            var dressing = owner.gameObject.AddComponent<GhostPartDressing>();
            dressing.dresser = dresser;
            dressing.owner = owner;
            return dressing;
        }

        /// <summary>Dresses one renderer copy right after it took its source's shared materials.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void Apply(string partName, Part prefab, Renderer source, Renderer copy)
        {
            Material[] dressed = dresser.DressMaterials(partName, prefab, source, copy.sharedMaterials, owner);
            if (dressed == null) return;
            copy.sharedMaterials = dressed;
            dressedRenderers++;
        }

        /// <summary>Logs how many renderers were dressed since the last call.</summary>
        internal void LogDressed(string what)
        {
            ParsekLog.VerboseRateLimited("GhostVisual", "ghost_dressed_" + what,
                $"Ghost dressed: {what} dressedRenderers={dressedRenderers}", 60.0);
            dressedRenderers = 0;
        }
    }
}
