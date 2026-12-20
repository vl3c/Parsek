using System;

namespace Parsek
{
    /// <summary>
    /// Marks a navigation-target change Parsek itself makes (the target handed from a ghost to
    /// the real vessel its end spawn created, the target moved to a replaced chain tip), so the
    /// Mission Rewatch interaction lock (<c>RewatchInteractionGate</c>, design-mission-rewatch.md
    /// 15) refuses only the player's own targeting of a real vessel and never Parsek's hand-over.
    /// Open it around the one <c>FlightGlobals.SetVesselTarget</c> call:
    /// <c>using (ParsekNavTargetScope.Begin()) { ... }</c>.
    ///
    /// Lifetime (scripts/arch/lifetimes.toml, scoped): the depth is opened and closed around
    /// one call, so between calls it is 0.
    /// </summary>
    internal static class ParsekNavTargetScope
    {
        private static int depth;

        /// <summary>True inside a Parsek-made target change.</summary>
        internal static bool IsOpen
        {
            get { return depth > 0; }
        }

        /// <summary>Opens the scope; dispose the returned handle to close it.</summary>
        internal static Handle Begin()
        {
            depth++;
            return new Handle(true);
        }

        /// <summary>Closes the scope it was opened with, once.</summary>
        internal struct Handle : IDisposable
        {
            private bool open;

            internal Handle(bool open)
            {
                this.open = open;
            }

            public void Dispose()
            {
                if (!open)
                    return;
                open = false;
                if (depth > 0)
                    depth--;
            }
        }
    }
}
