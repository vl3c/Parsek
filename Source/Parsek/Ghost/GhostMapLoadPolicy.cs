using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Keeps a ghost map vessel unloaded (map-icons plan step 2, todo
    /// GHOST-MAP-VESSEL-NEVER-LOADED).
    ///
    /// A ghost map vessel is a real, Owned KSP <see cref="Vessel"/> of one
    /// <c>sensorBarometer</c> part. Stock loads a vessel in two places only (decompiled KSP
    /// 1.12.5, the two <c>call Vessel::Load()</c> sites in Assembly-CSharp):
    /// <c>Vessel.MakeActive</c> (a switch, which Parsek already refuses for a ghost) and
    /// <c>Vessel.Update</c>, which every frame runs
    /// <c>if (!loaded &amp;&amp; Vector3.Distance(vesselTransform.position,
    /// ActiveVessel.vesselTransform.position) &lt; vesselRanges.GetSituationRanges(situation).load)
    /// Load();</c>. <c>vesselRanges</c> is the vessel's OWN copy (<c>Vessel.Awake</c> is the only
    /// writer of the field: <c>new VesselRanges(PhysicsGlobals.VesselRangesDefault)</c>, a deep
    /// copy), so a ghost whose seven situations carry a load range of 0 is never in range: the
    /// comparison is false at every distance (NaN included), <c>Load</c> is never called, and
    /// stock does no more per frame than for any other unloaded vessel. Its other readers are
    /// the pack ranges (<c>Vessel.CheckKill</c>, already skipped for a ghost by
    /// <c>GhostCheckKillPatch</c>, and <c>OrbitPhysicsManager.LateUpdate</c>, loaded vessels
    /// only), which this leaves untouched.
    ///
    /// The belt is a prefix on <c>Vessel.Load</c> (<c>Parsek.Patches.GhostVesselNeverLoadPatch</c>)
    /// refusing a ghost map vessel, for a caller that ignores the ranges (a mod that rewrites
    /// every vessel's ranges, a direct call). It logs once per ghost (<c>VerboseOnChange</c>),
    /// because a range-ignoring caller would call it every frame. The camera drone is never a
    /// ghost map vessel and keeps its own load path (design-far-watch.md 6.2).
    /// </summary>
    internal static class GhostMapLoadPolicy
    {
        internal const string Tag = "GhostMap";

        /// <summary>The load range written to every situation of a ghost map vessel.</summary>
        internal const float NeverLoadRange = 0f;

        /// <summary>The number of situations a <see cref="VesselRanges"/> holds.</summary>
        internal const int SituationCount = 7;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>
        /// Stock's load test in <c>Vessel.Update</c> (<c>Distance &lt; load</c>, compiled as
        /// <c>bge.un</c> to the skip, so NaN never loads).
        /// </summary>
        internal static bool StockWouldLoad(float distance, float loadRange)
        {
            return distance < loadRange;
        }

        /// <summary>The <c>Vessel.Load</c> belt: refuse a ghost map vessel, run every other one.</summary>
        internal static bool ShouldRefuseLoad(bool isGhostMapVessel)
        {
            return isGhostMapVessel;
        }

        /// <summary>
        /// The inert-on-load postfix runs for a ghost only when the load really happened: Harmony
        /// runs a postfix even when a prefix skipped the original, so a refused load must not be
        /// hardened, walked for colliders and logged as a load.
        /// </summary>
        internal static bool ShouldMakeInertAfterLoad(bool isGhostMapVessel, bool loaded)
        {
            return isGhostMapVessel && loaded;
        }

        /// <summary>
        /// Writes <see cref="NeverLoadRange"/> to the load range of every situation of
        /// <paramref name="ranges"/> (unload, pack and unpack stay stock's). Returns the number of
        /// situations written; 0 for no ranges.
        /// </summary>
        internal static int ApplyNeverLoadRanges(VesselRanges ranges)
        {
            if (ranges == null)
                return 0;
            int n = 0;
            n += ZeroLoad(ranges.prelaunch);
            n += ZeroLoad(ranges.landed);
            n += ZeroLoad(ranges.splashed);
            n += ZeroLoad(ranges.flying);
            n += ZeroLoad(ranges.subOrbital);
            n += ZeroLoad(ranges.orbit);
            n += ZeroLoad(ranges.escaping);
            return n;
        }

        private static int ZeroLoad(VesselRanges.Situation s)
        {
            if (s == null)
                return 0;
            s.load = NeverLoadRange;
            return 1;
        }

        /// <summary>True when stock would load the vessel in none of the seven situations.</summary>
        internal static bool IsNeverInLoadRange(VesselRanges ranges)
        {
            if (ranges == null)
                return false;
            return !LoadsAtZero(ranges.prelaunch) && !LoadsAtZero(ranges.landed)
                && !LoadsAtZero(ranges.splashed) && !LoadsAtZero(ranges.flying)
                && !LoadsAtZero(ranges.subOrbital) && !LoadsAtZero(ranges.orbit)
                && !LoadsAtZero(ranges.escaping);
        }

        private static bool LoadsAtZero(VesselRanges.Situation s)
        {
            return s == null || StockWouldLoad(0f, s.load);
        }

        /// <summary>
        /// Zeroes the load ranges of a ghost map vessel the builder just made. Called once per
        /// ghost, right after <c>pv.Load</c> (same frame, before stock's next <c>Vessel.Update</c>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ApplyNeverLoadRanges(Vessel v, string logContext)
        {
            if ((object)v == null)
                return;
            int written;
            try
            {
                written = ApplyNeverLoadRanges(v.vesselRanges);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Ghost vessel load range not zeroed: pid={0} for {1}: {2}; the Vessel.Load belt still refuses it",
                    v.persistentId, logContext ?? "?", ParsekLog.DescribeException(ex)));
                return;
            }
            ParsekLog.Verbose(Tag, FormatNeverLoadRanges(v.persistentId, v.vesselName, written, logContext));
        }

        /// <summary>
        /// Zeroes the load ranges again when something replaced them. Physics Range Extender writes
        /// new ranges on every vessel whenever one is created, loaded, unpacked or switched to.
        /// </summary>
        internal static bool RestoreNeverLoadRanges(VesselRanges ranges)
        {
            return !IsNeverInLoadRange(ranges) && ApplyNeverLoadRanges(ranges) > 0;
        }

        internal static string FormatNeverLoadRanges(uint pid, string vesselName, int situations, string logContext)
        {
            return string.Format(ic,
                "Ghost vessel load range zeroed: vessel='{0}' pid={1} situations={2}/{3} for {4} (stock never loads it)",
                vesselName ?? "(null)", pid, situations, SituationCount, logContext ?? "?");
        }

        internal static string FormatRefusedLoad(uint pid, string vesselName)
        {
            return string.Format(ic,
                "Refused Vessel.Load for ghost map vessel '{0}' pid={1} - a ghost map vessel is never loaded",
                vesselName ?? "(null)", pid);
        }

        /// <summary>
        /// The belt's refusal line, once per ghost (a range-ignoring caller would call
        /// <c>Load</c> every frame). The key names the pid, so it is dropped with the ghost
        /// (<c>GhostMapPresence.ForgetGhostPidLogKeys</c>).
        /// </summary>
        internal static void LogRefusedLoad(uint pid, string vesselName)
        {
            ParsekLog.VerboseOnChange(Tag,
                identity: "refuse-load|" + pid.ToString(ic),
                stateKey: vesselName ?? "(null)",
                message: FormatRefusedLoad(pid, vesselName));
        }
    }
}
