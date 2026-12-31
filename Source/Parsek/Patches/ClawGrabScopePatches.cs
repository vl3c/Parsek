using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Holds <see cref="ClawGrabScope"/> open around stock's private
    /// <c>ModuleGrappleNode.Grapple(Part other, Part dockerSide)</c>. KSP 1.12.5: the part
    /// passed as <c>dockerSide</c> is on the vessel that is absorbed (the claw's own part when
    /// the other ship outranks the claw's, else the grabbed part), and the method reads both
    /// vessels before anything moves, as the prefix does.
    /// </summary>
    [HarmonyPatch(typeof(ModuleGrappleNode), "Grapple", new[] { typeof(Part), typeof(Part) })]
    internal static class ClawGrabScopePatch
    {
        static void Prefix(ModuleGrappleNode __instance, Part other, Part dockerSide)
        {
            if (ParsekGameModeGate.CheckInert("ClawGrabScopePatch.Prefix")) return; // S9 game-mode gate
            OpenFor(__instance != null ? __instance.part : null, other, dockerSide);
        }

        static Exception Finalizer(Exception __exception)
        {
            ClawGrabScope.Close();
            return __exception;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void OpenFor(Part clawPart, Part otherPart, Part dockerSide)
        {
            Vessel clawVessel = clawPart != null ? clawPart.vessel : null;
            Vessel otherVessel = otherPart != null ? otherPart.vessel : null;
            if (clawVessel == null || otherVessel == null)
            {
                ParsekLog.Verbose(ClawGrabScope.Tag,
                    "Claw grab not opened: the claw or the grabbed part has no vessel");
                return;
            }
            SettleWaitingSplit();
            bool clawIsAbsorbed = dockerSide == clawPart;
            Vessel absorbed = clawIsAbsorbed ? clawVessel : otherVessel;
            Vessel absorber = clawIsAbsorbed ? otherVessel : clawVessel;
            ClawGrabScope.Open(absorbed.persistentId, absorber.persistentId,
                ClawGrabScope.ReadFrameCount());
        }

        /// <summary>
        /// A split still waiting its one frame is finished while the recorded ship is the flown
        /// one: the claw moves the focus before it couples, and the recorder resumes on the flown
        /// ship (todo SHIPS-LOST-UNPROVEN-SHAPES).
        /// </summary>
        internal static void SettleWaitingSplit()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (!ReferenceEquals(flight, null))
                flight.SplitBrancher.SettlePendingSplitFor("claw grab");
        }
    }

    /// <summary>
    /// Opens <see cref="ClawGrabScope"/> for a grabbed kerbal at <c>KerbalEVA.OnGrapple()</c>.
    /// KSP 1.12.5: only the claw's contact event calls it, and the lines after it make the
    /// claw's ship active before <c>Grapple</c> runs, so <see cref="ClawGrabScopePatch"/> alone
    /// is too late. The kerbal is always the one absorbed. That patch re-opens the scope with
    /// both vessels known and closes it.
    /// </summary>
    [HarmonyPatch(typeof(KerbalEVA), "OnGrapple", new Type[0])]
    internal static class ClawGrabKerbalScopePatch
    {
        static void Prefix(KerbalEVA __instance)
        {
            if (ParsekGameModeGate.CheckInert("ClawGrabKerbalScopePatch.Prefix")) return; // S9 game-mode gate
            OpenFor(__instance != null ? __instance.vessel : null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void OpenFor(Vessel kerbal)
        {
            if (kerbal == null)
            {
                ParsekLog.Verbose(ClawGrabScope.Tag,
                    "Claw grab not opened: the grabbed kerbal has no vessel");
                return;
            }
            ClawGrabScopePatch.SettleWaitingSplit();
            ClawGrabScope.Open(kerbal.persistentId, 0u, ClawGrabScope.ReadFrameCount());
        }
    }
}
