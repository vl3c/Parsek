using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>The helmet and neck ring of a ghost's kerbals: <see cref="KerbalHelmet"/>.</summary>
    internal static partial class GhostPlaybackLogic
    {
        /// <summary><paramref name="atStart"/>: the snapshot's word, which a loop's next pass goes back to.</summary>
        internal static GhostPartEventOutcome ShowKerbalHelmet(GhostPlaybackState state, uint pid, int look, bool atStart)
        {
            if (state == null
                || (state.ghostKerbals == null && state.decoupleSnapshot == null && state.snapshotBaselines == null))
                return GhostPartEventOutcome.NoFamilyState;
            return WriteKerbalHelmet(state, pid, look, atStart);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GhostPartEventOutcome WriteKerbalHelmet(GhostPlaybackState state, uint pid, int look, bool atStart)
        {
            if (state.ghost == null) return GhostPartEventOutcome.NoFamilyState;
            GhostKerbalAnimator.FindKerbals(state);
            for (int i = 0; i < state.ghostKerbals.Length; i++)
            {
                GhostKerbalRig rig = state.ghostKerbals[i]?.rig;
                if (rig == null || rig.partPid != pid) continue;
                if (atStart) rig.helmetAtStart = look;
                if (!rig.ShowHelmet(look, out bool changed)) return GhostPartEventOutcome.NoResolvedVisual;
                if (!changed) return GhostPartEventOutcome.AlreadyInState;
                ParsekLog.VerboseRateLimited(GhostKerbalRig.Tag, "helmet-" + pid + "-" + look,
                    $"Kerbal helmet shown: pid={pid} helmet={KerbalHelmet.ShowsHelmet(look)} " +
                    $"ring={KerbalHelmet.ShowsRing(look)} atStart={atStart}", 30.0);
                return GhostPartEventOutcome.Applied;
            }
            return GhostPartEventOutcome.NoInfoForPart;
        }

        /// <summary>Every kerbal as he was when the recording began: a loop starts again, or the events are
        /// walked from the start.</summary>
        internal static void RestoreKerbalHelmets(GhostPlaybackState state)
        {
            if (state?.ghostKerbals == null) return;
            for (int i = 0; i < state.ghostKerbals.Length; i++)
                state.ghostKerbals[i]?.rig?.ShowHelmet(state.ghostKerbals[i].rig.helmetAtStart, out _);
        }
    }
}
