using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// A kerbal the Alt+F12 debug menu made (Gameplay > Kerbals > Create,
    /// <c>ScreenKerbalCreate.OnSubmitClicked</c>, captured by
    /// <c>Patches.KerbalCreateCapturePatch</c>). Stock adds him to the roster as an
    /// Available crew member with the chosen trait, level, courage, stupidity, veteran and
    /// badass flags, charges nothing and fires no <c>OnCrewmemberHired</c>, so no hire row
    /// would exist. The patch files him, through the live-only income door, as a free
    /// (cost 0) KerbalHire row at the creation UT (<see cref="BuildRow"/>) that is live-only
    /// like cheat income (<c>LiveOnlyIncome</c>, reason <c>Cheating</c>). Owner ruling Q2
    /// 2026-12-11: a Rewind, Warp back, Re-Fly start or Discard Re-fly to before the creation
    /// keeps the row (the loaded save, which predates him, has no such kerbal), and he is made
    /// again with his own stats when the clock reaches it
    /// (<c>KerbalsModule.PromoteReachedCommittedHires</c>), or earlier when a committed
    /// recording's end spawn needs him (<c>VesselSpawner.EnsureCrewExistInRoster</c>), never
    /// as a random kerbal that only carries his name. A stock revert of the flight he was made
    /// in, or an unannounced backwards load to a save made before him, drops the row (a row
    /// the loaded state already held, kept by an earlier rewind, stays), unless a committed
    /// recording flew him (a KerbalAssignment row tagged to a committed recording names him):
    /// then it stays, as the record of how he was made.
    /// </summary>
    internal static class CheatKerbalCreation
    {
        internal const string Tag = "CheatKerbal";

        /// <summary>The live-only reason the row carries (stock's <c>TransactionReasons.Cheating</c> name).</summary>
        internal static readonly string Reason = TransactionReasons.Cheating.ToString();

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>What the capture decides for one press of the debug menu's Create button.</summary>
        internal enum CaptureDecision
        {
            /// <summary>A new crew member of that name: file his row.</summary>
            Capture,
            /// <summary>The name was empty.</summary>
            NoName,
            /// <summary>A kerbal of that name was on the roster before the press (stock refused
            /// the add, or the press changed nothing).</summary>
            ExistedBefore,
            /// <summary>No kerbal of that name is on the roster after the press (stock's add failed).</summary>
            NotAdded,
            /// <summary>The kerbal on the roster is not a crew member.</summary>
            NotCrew,
        }

        /// <summary>Pure: the capture decision for one Create press.</summary>
        internal static CaptureDecision DecideCapture(
            string name, bool existedBefore, ProtoCrewMember.KerbalType? typeAfter)
        {
            if (string.IsNullOrEmpty(name)) return CaptureDecision.NoName;
            if (existedBefore) return CaptureDecision.ExistedBefore;
            if (!typeAfter.HasValue) return CaptureDecision.NotAdded;
            if (typeAfter.Value != ProtoCrewMember.KerbalType.Crew) return CaptureDecision.NotCrew;
            return CaptureDecision.Capture;
        }

        /// <summary>
        /// Pure: the live-only free KerbalHire row for a kerbal the debug menu made at
        /// <paramref name="ut"/>, carrying his stats.
        /// </summary>
        internal static GameAction BuildRow(
            string name, string trait, string gender, int level, float courage, float stupidity,
            bool veteran, bool badass, double ut)
        {
            return new GameAction
            {
                UT = ut,
                Type = GameActionType.KerbalHire,
                KerbalName = name,
                KerbalRole = trait,
                HireCost = 0f,
                IncomeReason = Reason,
                KerbalGender = string.IsNullOrEmpty(gender) ? ProtoCrewMember.Gender.Male.ToString() : gender,
                KerbalLevel = level,
                Courage = courage,
                Stupidity = stupidity,
                KerbalVeteran = veteran,
                KerbalBadass = badass
            };
        }

        /// <summary>Pure: the row text for a log line.</summary>
        internal static string Describe(GameAction row)
        {
            if (row == null) return "(none)";
            return $"'{row.KerbalName}' trait={row.KerbalRole ?? "(none)"} gender={row.KerbalGender ?? "(none)"} " +
                $"level={row.KerbalLevel.ToString(IC)} courage={row.Courage.ToString("R", IC)} " +
                $"stupidity={row.Stupidity.ToString("R", IC)} veteran={row.KerbalVeteran} badass={row.KerbalBadass}";
        }

        /// <summary>
        /// Pure: the latest KerbalHire row of <paramref name="actions"/> that made
        /// <paramref name="name"/> with the debug menu (it carries his stats), or null.
        /// </summary>
        internal static GameAction FindCreationRow(IReadOnlyList<GameAction> actions, string name)
        {
            if (actions == null || string.IsNullOrEmpty(name)) return null;
            GameAction best = null;
            for (int i = 0; i < actions.Count; i++)
            {
                GameAction a = actions[i];
                if (a == null || a.Type != GameActionType.KerbalHire || !a.CarriesCreatedKerbalStats
                    || !string.Equals(a.KerbalName, name, StringComparison.Ordinal))
                    continue;
                if (best == null || a.UT >= best.UT)
                    best = a;
            }
            return best;
        }

        /// <summary>
        /// Live: gives a kerbal Parsek re-creates the stats his creation row recorded (trait,
        /// gender, courage, stupidity, veteran, badass, then the level, which stock writes as
        /// a training entry of a cleared career log).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ApplyStats(ProtoCrewMember pcm, GameAction row)
        {
            if (pcm == null || row == null || !row.CarriesCreatedKerbalStats) return;
            ProtoCrewMember.Gender gender;
            if (TryParseGender(row.KerbalGender, out gender))
                pcm.gender = gender;
            if (!string.IsNullOrEmpty(row.KerbalRole))
                KerbalRoster.SetExperienceTrait(pcm, row.KerbalRole);
            pcm.courage = row.Courage;
            pcm.stupidity = row.Stupidity;
            pcm.veteran = row.KerbalVeteran;
            pcm.isBadass = row.KerbalBadass;
            KerbalRoster.SetExperienceLevel(pcm, row.KerbalLevel);
            ParsekLog.Info(Tag, $"Made kerbal again as made: {Describe(row)}");
        }

        /// <summary>Pure: parses a stored gender name.</summary>
        internal static bool TryParseGender(string text, out ProtoCrewMember.Gender gender)
        {
            gender = ProtoCrewMember.Gender.Male;
            if (string.IsNullOrEmpty(text)) return false;
            try
            {
                gender = (ProtoCrewMember.Gender)Enum.Parse(typeof(ProtoCrewMember.Gender), text, false);
                return Enum.IsDefined(typeof(ProtoCrewMember.Gender), gender);
            }
            catch (ArgumentException)
            {
                gender = ProtoCrewMember.Gender.Male;
                return false;
            }
        }
    }
}
