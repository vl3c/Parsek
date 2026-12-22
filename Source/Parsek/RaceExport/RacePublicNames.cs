using System;
using System.Collections.Generic;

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

        private readonly HashSet<string> kerbals = new HashSet<string>(StringComparer.Ordinal);

        internal RacePublicNames(IEnumerable<Recording> recordings)
        {
            foreach (Recording rec in recordings)
            {
                if (!string.IsNullOrEmpty(rec.EvaCrewName))
                    kerbals.Add(rec.EvaCrewName);
                if (rec.CrewEndStates != null)
                    kerbals.UnionWith(rec.CrewEndStates.Keys);
                if (rec.RecoveredCrewNames != null)
                    kerbals.UnionWith(rec.RecoveredCrewNames);
            }
        }

        internal string Of(string name)
        {
            name = (name ?? "").Trim();
            if (kerbals.Contains(name))
                return Kerbal;
            return RaceNames.FitsCfgValue(name) ? name : RaceCfgText.CleanValue(name);
        }

        internal string OfVessel(Recording rec, string name)
        {
            return string.IsNullOrEmpty(rec.EvaCrewName) ? Of(name) : Kerbal;
        }
    }
}
