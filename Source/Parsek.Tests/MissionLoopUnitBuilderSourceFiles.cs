using System;
using System.IO;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>The source of every file of <see cref="MissionLoopUnitBuilder"/> as one text, comments
    /// stripped, for the gates that look for a line of it wherever it stands.</summary>
    internal static class MissionLoopUnitBuilderSourceFiles
    {
        internal static string ReadStripped()
        {
            string dir = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Missions");
            return string.Join("\n", Directory.GetFiles(dir, "MissionLoopUnitBuilder*.cs")
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(p))));
        }
    }
}
