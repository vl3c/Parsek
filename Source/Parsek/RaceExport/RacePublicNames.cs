using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Parsek
{
    /// <summary>
    /// The names of vessels and missions as rivals may read them. A kerbal outside is a vessel named
    /// after the kerbal, and kerbal names are private (design 4.3), so such a name is replaced; the
    /// rest is made fit for a value of a race file.
    /// </summary>
    internal sealed class RacePublicNames
    {
        /// <summary>Every kerbal's name outside a vessel.</summary>
        internal const string Kerbal = "Kerbal on EVA";

        /// <summary>What <see cref="RecordingGroupStore.GenerateUniqueGroupName"/> puts after a name that is taken.</summary>
        private static readonly Regex Number = new Regex(@"( #[0-9a-f]+)+$", RegexOptions.CultureInvariant);

        /// <summary>
        /// How stock names the ship of a kerbal to be rescued (<c>Contracts.Templates.RecoverAsset.VesselName</c>,
        /// decompiled): this format, of the kerbal's first name and one of the ten words below.
        /// </summary>
        internal const string RescueShipFormat = "#autoLOC_6100052";
        private const int FirstRescueShipWord = 6100036;

        /// <summary>
        /// Stock gives the format the name with the kerbal's gender, in capitals for a name
        /// (<c>LingoonaGrammarExtensions.LocalizeNoun</c>, decompiled): the grammar reads both.
        /// </summary>
        private static readonly string[] Genders = { "^M", "^F" };

        private readonly Func<string, string[], string> localize;
        /// <summary>As stock hands them to the format: with a grammar mark in two languages ("Nave^f").</summary>
        private readonly string[] rescueShipWords = new string[10];
        /// <summary>First names, longest first: one kerbal's name can be a part of another's.</summary>
        private readonly List<string> firstNames = new List<string>();
        private readonly HashSet<string> kerbals = new HashSet<string>(StringComparer.Ordinal);

        /// <param name="missions">Whole: a mission can be named after a flight that is not shared.</param>
        /// <param name="localize">Stock's text of a tag with its arguments.</param>
        internal RacePublicNames(IEnumerable<RecordingTree> missions, Func<string, string[], string> localize)
        {
            this.localize = localize;
            for (int i = 0; i < rescueShipWords.Length; i++)
                rescueShipWords[i] = localize("#autoLOC_" + (FirstRescueShipWord + i).ToString(CultureInfo.InvariantCulture), new string[0]);
            // The crew end states name the kerbal a stand-in stands in for, never the stand-in.
            foreach (KeyValuePair<string, string> pair in CrewReservationManager.CrewReplacements)
            {
                Add(pair.Key);
                Add(pair.Value);
            }
            foreach (RecordingTree mission in missions)
            {
                foreach (Recording rec in mission.Recordings.Values)
                    AddKerbalsOf(rec);
            }
            foreach (string kerbal in kerbals)
            {
                int lastName = kerbal.LastIndexOf(' ');
                string first = lastName > 0 ? kerbal.Substring(0, lastName) : kerbal;
                if (!firstNames.Contains(first))
                    firstNames.Add(first);
            }
            firstNames.Sort((a, b) => a.Length != b.Length ? b.Length - a.Length : string.CompareOrdinal(a, b));
        }

        private void AddKerbalsOf(Recording rec)
        {
            Add(rec.EvaCrewName);
            if (IsKerbal(rec))
                Add(rec.RecordedName);
            foreach (string name in (IEnumerable<string>)rec.CrewEndStates?.Keys ?? new string[0])
                Add(name);
            foreach (string name in rec.RecoveredCrewNames ?? new List<string>())
                Add(name);
            // A vessel a kerbal sat down on can carry the kerbal's name.
            foreach (string name in CrewReservationManager.ExtractCrewFromSnapshot(rec.GhostVisualSnapshot))
                Add(name);
            if (!ReferenceEquals(rec.VesselSnapshot, rec.GhostVisualSnapshot))
            {
                foreach (string name in CrewReservationManager.ExtractCrewFromSnapshot(rec.VesselSnapshot))
                    Add(name);
            }
        }

        private void Add(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length > 0)
                kerbals.Add(name);
        }

        /// <summary>
        /// A flight whose vessel is a kerbal. The crew name is set only when the kerbal left a vessel
        /// that was being recorded; else the start or a snapshot tells.
        /// </summary>
        private static bool IsKerbal(Recording rec)
        {
            return !string.IsNullOrEmpty(rec.EvaCrewName)
                || string.Equals(rec.StartSituation, "EVA", StringComparison.OrdinalIgnoreCase)
                || IsKerbal(rec.GhostVisualSnapshot) || IsKerbal(rec.VesselSnapshot);
        }

        private static bool IsKerbal(ConfigNode snapshot)
        {
            return snapshot != null && snapshot.GetValue("type") == "EVA";
        }

        internal string Of(string name)
        {
            name = (name ?? "").Trim();
            if (kerbals.Contains(name))
                return Kerbal;
            Match number = Number.Match(name);
            if (number.Success && kerbals.Contains(name.Substring(0, number.Index)))
                return Kerbal + number.Value;
            name = WithoutTheRescued(name);
            return RaceNames.FitsCfgValue(name) ? name : RaceCfgText.CleanValue(name);
        }

        /// <summary>
        /// The name of a rescued kerbal's ship without the kerbal. The rest stays: a folder's number, and
        /// the word for debris that stock puts after the ship's name or, in six languages, before it. A
        /// ship the player named after a kerbal keeps its name: that was the player's choice.
        /// </summary>
        private string WithoutTheRescued(string name)
        {
            foreach (string word in rescueShipWords)
            {
                // Asked first, because the texts below cost too much to make for every name.
                if (name.IndexOf(Stem(word), StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                foreach (string first in firstNames)
                {
                    foreach (string gender in Genders)
                    {
                        string ship = localize(RescueShipFormat, new[] { first + gender, word });
                        int at = name.IndexOf(ship, StringComparison.Ordinal);
                        if (at >= 0)
                            return name.Substring(0, at) + localize(RescueShipFormat, new[] { "Kerbal^M", word })
                                + name.Substring(at + ship.Length);
                    }
                }
            }
            return name;
        }

        /// <summary>
        /// The start of a word, without its mark, which the finished text never holds. The grammar can
        /// change a word's end.
        /// </summary>
        private static string Stem(string word)
        {
            string bare = word.Split('^')[0];
            return bare.Length > 3 ? bare.Substring(0, 3) : bare;
        }

        internal string OfVessel(Recording rec, string name)
        {
            return IsKerbal(rec) ? Kerbal : Of(name);
        }
    }
}
