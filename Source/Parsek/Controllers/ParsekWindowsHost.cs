using System;

namespace Parsek
{
    /// <summary>
    /// The scene host that owns the Parsek windows right now (<c>ParsekFlight</c> in flight and
    /// map view, <c>ParsekKSC</c> at the Space Center), so code outside the host can hide and
    /// show them the way the Parsek menus key does, with the window layout memory
    /// (<see cref="ParsekWindowLayout"/>). Registered when the host builds its toolbar button,
    /// cleared when that host is destroyed; with no host registered a request does nothing.
    /// </summary>
    internal static class ParsekWindowsHost
    {
        private static object owner;
        private static Func<string, bool> hide;
        private static Func<string, bool> show;

        internal static void Register(object host, Func<string, bool> hideWindows, Func<string, bool> showWindows)
        {
            owner = host;
            hide = hideWindows;
            show = showWindows;
        }

        /// <summary>Clears the registration if <paramref name="host"/> still holds it (a newer
        /// scene's host may already have registered).</summary>
        internal static void Unregister(object host)
        {
            if (!ReferenceEquals(owner, host))
                return;
            owner = null;
            hide = null;
            show = null;
        }

        internal static bool HasHost => hide != null;

        /// <summary>Hides the Parsek windows, remembering their layout. True when they were
        /// shown and are now hidden.</summary>
        internal static bool Hide(string via)
        {
            Func<string, bool> h = hide;
            if (h == null)
            {
                ParsekLog.Verbose(ParsekWindowLayout.Tag, "Parsek windows hide skipped: no scene host via=" + (via ?? "unknown"));
                return false;
            }
            try
            {
                return h(via);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(ParsekWindowLayout.Tag, $"Parsek windows hide threw via={via ?? "unknown"}: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        /// <summary>Shows the Parsek windows again with the remembered layout. True when they
        /// were hidden and are now shown.</summary>
        internal static bool Show(string via)
        {
            Func<string, bool> s = show;
            if (s == null)
            {
                ParsekLog.Verbose(ParsekWindowLayout.Tag, "Parsek windows show skipped: no scene host via=" + (via ?? "unknown"));
                return false;
            }
            try
            {
                return s(via);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(ParsekWindowLayout.Tag, $"Parsek windows show threw via={via ?? "unknown"}: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        internal static void ResetForTesting()
        {
            owner = null;
            hide = null;
            show = null;
        }
    }
}
