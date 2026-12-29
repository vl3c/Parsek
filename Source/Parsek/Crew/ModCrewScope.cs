using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Is a supported mod's own crew method running, and which mod's (todo
    /// CREW-MANIFEST-SKIPS-THE-KERBAL-RULES)? A Harmony prefix opens the scope around the mod's
    /// method and its finalizer closes it. While it is open, stock's pick of the next free kerbal
    /// passes over the ones the timeline holds (<c>Patches.KerbalModPickPatch</c>); when it closes,
    /// every crew member the roster gained is filed as a free hire under the mod's name, with the
    /// name and stats the mod gave him.
    ///
    /// <para>Scopes nest (Fill Vessel calls Add a Kerbal); the outermost files. Outside a scope
    /// nothing changes for stock or for any other mod.</para>
    /// </summary>
    internal static class ModCrewScope
    {
        internal const string Tag = "ModCrew";

        private static int depth;
        private static int moveDepth;
        private static string mod;
        private static HashSet<ProtoCrewMember> before;

        internal static bool IsOpen => depth > 0;

        /// <summary>True while a mod moves a kerbal from one part to another: its own method takes
        /// him out and then calls its Add, which must not refuse him, or he is lost from the ship.</summary>
        internal static bool IsMoving => moveDepth > 0;

        /// <summary>The mod whose method is running, or null.</summary>
        internal static string CurrentMod => mod;

        /// <summary>Test seam: the live roster. Null in production.</summary>
        internal static Func<IEnumerable<ProtoCrewMember>> RosterProviderForTesting;

        internal static void Open(string modName, bool moves = false)
        {
            if (moves) moveDepth++;
            if (depth++ > 0) return;
            mod = modName;
            before = new HashSet<ProtoCrewMember>(ReadRoster());
        }

        /// <summary>
        /// Closes one <see cref="Open"/>. The outermost returns the crew members the roster gained,
        /// in roster order, and <paramref name="modName"/>; an inner one returns null.
        /// </summary>
        internal static List<ProtoCrewMember> Close(bool moves, out string modName)
        {
            modName = mod;
            if (moves && moveDepth > 0) moveDepth--;
            if (depth == 0 || --depth > 0) return null;
            HashSet<ProtoCrewMember> known = before;
            mod = null;
            before = null;
            moveDepth = 0;
            var made = new List<ProtoCrewMember>();
            foreach (ProtoCrewMember kerbal in ReadRoster())
                if (!known.Contains(kerbal) && kerbal.type == ProtoCrewMember.KerbalType.Crew)
                    made.Add(kerbal);
            return made;
        }

        /// <summary>
        /// Pure: the free hire row of a kerbal <paramref name="modName"/> made: the debug menu's row
        /// (<see cref="CheatKerbalCreation.BuildRow"/>, which carries his stats) under the mod's name
        /// instead of stock's cheat reason, so the Timeline does not call him a cheat.
        /// </summary>
        internal static GameAction BuildRow(string modName, ProtoCrewMember kerbal, double ut)
        {
            GameAction row = CheatKerbalCreation.BuildRow(kerbal.name, kerbal.trait, kerbal.gender.ToString(),
                kerbal.experienceLevel, kerbal.courage, kerbal.stupidity, kerbal.veteran, kerbal.isBadass, ut);
            row.IncomeReason = modName;
            return row;
        }

        /// <summary>Files the kerbals a mod made, through the live-only door the debug menu's
        /// Create uses (<see cref="LedgerOrchestrator.OnLiveOnlyIncome"/>).</summary>
        internal static void FileMade(string modName, List<ProtoCrewMember> made, double ut)
        {
            if (made == null || made.Count == 0) return;
            var rows = new List<GameAction>(made.Count);
            foreach (ProtoCrewMember kerbal in made)
            {
                GameAction row = BuildRow(modName, kerbal, ut);
                rows.Add(row);
                ParsekLog.Info(Tag, $"{modName} made kerbal {CheatKerbalCreation.Describe(row)} " +
                    $"ut={ut.ToString("R", CultureInfo.InvariantCulture)}: filed as a free hire");
            }
            LedgerOrchestrator.OnLiveOnlyIncome(ut, rows, modName);
        }

        internal static void ResetForTesting()
        {
            depth = 0;
            moveDepth = 0;
            mod = null;
            before = null;
            RosterProviderForTesting = null;
        }

        private static IEnumerable<ProtoCrewMember> ReadRoster()
        {
            return RosterProviderForTesting != null ? RosterProviderForTesting() : ReadLiveRoster();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IEnumerable<ProtoCrewMember> ReadLiveRoster()
        {
            var all = new List<ProtoCrewMember>();
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            for (int i = 0; roster != null && i < roster.Count; i++)
                if (roster[i] != null)
                    all.Add(roster[i]);
            return all;
        }
    }
}
