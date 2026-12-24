using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// The middle-stop render trim of a multi-stop route (owner request 2026-12-12):
    /// <see cref="ExcludedIntervalKeys"/> are the composition intervals of each middle
    /// stop's station leg after the transporter undocks (they would leave a ghost of the
    /// station parked on the real one), and <see cref="HiddenPartPidsByRecordingId"/> maps
    /// each docked-stretch recording to the station parts its loop ghost hides, so the
    /// docked stretch draws the transporter alone. <see cref="HiddenLegRecordingIds"/> are the
    /// station's legs between two docks at it that lie on a line drawn on both sides of them,
    /// where no key can cut: they are not loop members at all. Runtime only; derived by
    /// <c>RouteBackingMission.ComputeIntermediateStopRender</c>.
    /// </summary>
    internal sealed class RouteIntermediateStopRender
    {
        internal readonly HashSet<string> ExcludedIntervalKeys = new HashSet<string>(StringComparer.Ordinal);
        internal readonly Dictionary<string, HashSet<uint>> HiddenPartPidsByRecordingId =
            new Dictionary<string, HashSet<uint>>(StringComparer.Ordinal);
        internal readonly HashSet<string> HiddenLegRecordingIds = new HashSet<string>(StringComparer.Ordinal);
        internal readonly HashSet<string> StationLegRecordingIds = new HashSet<string>(StringComparer.Ordinal);
    }
}
