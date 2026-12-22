using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The witness of a claw grab in progress: which vessel stock is about to merge into which.
    /// Opened and closed by <c>ClawGrabScopePatch</c> around <c>ModuleGrappleNode.Grapple</c>,
    /// and opened early by <c>ClawGrabKerbalScopePatch</c> for a grabbed kerbal; read by
    /// <see cref="ParsekFlight.OnVesselSwitchComplete"/>.
    ///
    /// <para><b>Why.</b> KSP 1.12.5 (<c>ModuleGrappleNode.Grapple</c>): when the vessel being
    /// absorbed is the active one, the claw moves the focus to the absorber BEFORE it calls
    /// <c>Part.Couple</c>, where a docking port (<c>ModuleDockingNode.DockToVessel</c>) couples
    /// first and moves the focus after. A focus change alone reads as the player flying another
    /// ship, so without this the recorder went to the background and the couple a moment later
    /// found none. A grabbed kerbal loses the focus even before <c>Grapple</c> runs, inside the
    /// contact event that starts with <c>KerbalEVA.OnGrapple</c>.</para>
    ///
    /// <para>The scope counts only in the frame it was opened in: the switch and the couple are
    /// one synchronous call, so a scope a throw left open cannot hide a later real switch.</para>
    /// </summary>
    internal static class ClawGrabScope
    {
        internal const string Tag = "ClawGrab";

        private static bool open;
        private static uint absorbedPid;
        private static uint absorberPid;
        private static int openedFrame;

        internal static bool IsOpen => open;

        /// <summary><paramref name="absorber"/> is 0 when the absorbing vessel is not known yet.</summary>
        internal static void Open(uint absorbed, uint absorber, int frame)
        {
            open = true;
            absorbedPid = absorbed;
            absorberPid = absorber;
            openedFrame = frame;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Claw grab opened: absorbedPid={0} absorberPid={1}", absorbed, absorber));
        }

        internal static void Close()
        {
            if (!open) return;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Claw grab closed: absorbedPid={0} absorberPid={1}", absorbedPid, absorberPid));
            Clear();
        }

        /// <summary>True when the focus leaves <paramref name="recordedPid"/> for
        /// <paramref name="newActivePid"/> because the open grab is about to merge them.</summary>
        internal static bool CoversSwitch(uint recordedPid, uint newActivePid)
        {
            return open && IsGrabSwitch(absorbedPid, absorberPid, openedFrame,
                recordedPid, newActivePid, ReadFrameCount());
        }

        /// <summary>
        /// PURE: the recorded vessel is the one being absorbed, the new active vessel is the
        /// absorber (or the absorber is not known yet), and the grab opened this frame.
        /// </summary>
        internal static bool IsGrabSwitch(
            uint absorbed, uint absorber, int frameOpened,
            uint recordedPid, uint newActivePid, int frameNow)
        {
            return frameOpened == frameNow
                && absorbed != 0u && absorbed == recordedPid
                && newActivePid != 0u && newActivePid != recordedPid
                && (absorber == 0u || absorber == newActivePid);
        }

        internal static int? FrameCountForTesting;

        internal static int ReadFrameCount()
        {
            return FrameCountForTesting ?? ReadFrameCountCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore()
        {
            return Time.frameCount;
        }

        internal static void ResetForTesting()
        {
            Clear();
            FrameCountForTesting = null;
        }

        private static void Clear()
        {
            open = false;
            absorbedPid = 0u;
            absorberPid = 0u;
            openedFrame = 0;
        }
    }
}
