using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The Drain button of a drain valve: <c>PartAction button=drainvalve</c>. A shut valve is first set to let
    /// out everything its tank holds, as ticking each resource in its menu does
    /// (<c>ModuleResourceDrain.TogglePartResource</c>), since a valve fresh from the editor has none chosen and
    /// stock then opens nothing (<c>TurnOnDrain</c>, KSP 1.12.5, decompiled). An open one is shut.
    /// </summary>
    internal static class DrainValvePress
    {
        internal const string EventName = "isDraining";

        internal static void Press(Part part, ModuleResourceDrain valve)
        {
            bool before = valve.IsDraining;
            if (before)
                valve.TurnOffDrain();
            else
            {
                for (int i = 0; i < valve.resourcesAvailable.Count; i++)
                    valve.TogglePartResource(valve.resourcesAvailable[i], true);
                valve.TurnOnDrain();
            }
            ParsekLog.Info("TestCommands", string.Format(CultureInfo.InvariantCulture,
                "partaction drain valve: part='{0}' pid={1} open={2}->{3} rate={4:F1} resources={5}",
                part.partInfo?.name, part.persistentId, before, valve.IsDraining, valve.drainRate, valve.resourcesAvailable.Count));
        }
    }
}
