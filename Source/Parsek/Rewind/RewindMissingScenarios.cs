using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// A rewind save written before a mod was installed has no scenario module of that mod.
    /// Stock adds the missing ones on its own loads of an older save (the Load Game menu, and F9:
    /// decompiled <c>QuickSaveLoad.onQuickloadPipelineFinished</c>), with
    /// <c>GamePersistence.UpdateScenarioModules</c>. Parsek's own loads of an older save (Rewind to
    /// Launch, Warp to game start, Re-Fly, Discard Re-fly) make the same call here, before
    /// anything starts the game or writes it to persistent.sfs; without it the mod sleeps until
    /// the save is loaded from the main menu.
    /// </summary>
    internal static class RewindMissingScenarios
    {
        internal const string Tag = "Rewind";

        /// <summary>Adds the scenario modules the loaded save lacks. Never fails the load.</summary>
        internal static void AddTo(Game game, string label)
        {
            if (game == null)
                return;
            try
            {
                AddToCore(game, label);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"{label}: adding the scenario modules the save lacks failed " +
                    $"({ex.GetType().Name}: {ex.Message}); a mod installed after it may stay off");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddToCore(Game game, string label)
        {
            List<string> before = ModuleNames(game);
            GamePersistence.UpdateScenarioModules(game);
            ParsekLog.Info(Tag, DescribeAdded(label, before, ModuleNames(game)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<string> ModuleNames(Game game)
        {
            var names = new List<string>();
            if (game.scenarios != null)
                for (int i = 0; i < game.scenarios.Count; i++)
                    names.Add(game.scenarios[i]?.moduleName);
            return names;
        }

        /// <summary>Pure: the log line naming the modules that are in <paramref name="after"/> only.</summary>
        internal static string DescribeAdded(string label, List<string> before, List<string> after)
        {
            var had = new HashSet<string>(before);
            var added = new List<string>();
            for (int i = 0; i < after.Count; i++)
                if (!had.Contains(after[i]))
                    added.Add(after[i]);
            return $"{label}: scenario modules the save lacked: added={added.Count}" +
                (added.Count == 0 ? "" : $" [{string.Join(", ", added)}]");
        }
    }
}
