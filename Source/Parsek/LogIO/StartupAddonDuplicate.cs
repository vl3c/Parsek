using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The log line of a startup addon's duplicate-init guard. Stock's AddonLoader starts a
    /// <c>[KSPAddon(Instantly, once: true)]</c> addon once per <c>LoadedAssembly</c> object
    /// (decompiled KSP 1.12.5 <c>AddonLoader.LoadedOnceContains</c> compares the type AND
    /// that object), and the Alt+F12 Database reload rebuilds those objects
    /// (<c>AssemblyLoader.Initialize</c> / <c>ClearPlugins</c> in the <c>GameDatabase</c>
    /// load) before it calls <c>StartAddons(Instantly)</c> again, so every startup addon gets
    /// a second instance in the same process. A guard hit while
    /// <c>GameDatabase.Recompile</c> is set (stock's reload sets it for the reload's length)
    /// is that designed path and logs Info; a hit outside a reload has no stock cause and
    /// stays a warning.
    /// </summary>
    internal static class StartupAddonDuplicate
    {
        internal const string ReloadSuffix = " (Database reload re-created the startup addon)";
        internal const string UnexpectedSuffix = " (second instance outside a Database reload)";

        /// <summary>Pure: the message for a guard hit, naming its cause.</summary>
        internal static string FormatMessage(string what, bool databaseReloading)
            => what + (databaseReloading ? ReloadSuffix : UnexpectedSuffix);

        /// <summary>Pure: a reload's duplicate is expected (Info); any other is a warning.</summary>
        internal static bool IsExpected(bool databaseReloading) => databaseReloading;

        /// <summary>Logs a guard hit, reading whether a Database reload is under way.</summary>
        internal static void Log(string tag, string what)
            => Log(tag, what, ReadDatabaseReloading());

        internal static void Log(string tag, string what, bool databaseReloading)
        {
            string message = FormatMessage(what, databaseReloading);
            if (IsExpected(databaseReloading))
                ParsekLog.Info(tag, message);
            else
                ParsekLog.Warn(tag, message);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadDatabaseReloading()
        {
            GameDatabase db = GameDatabase.Instance;
            return !ReferenceEquals(db, null) && db != null && db.Recompile;
        }
    }
}
