using System.IO;
using System.Linq;
using Parsek;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// M4c: the detail-panel note of a round-trip linked route, and the rule that the player
    /// can no longer make such a pair (owner ruling 2027-01-01).
    /// </summary>
    public class LogisticsLinkPresentationTests
    {
        [Fact]
        public void FormatLinkedNote_NamesPartner()
        {
            string note = LogisticsLinkPresentation.FormatLinkedNote("Munar Return");
            Assert.Contains("Munar Return", note);
            Assert.Contains("Round-trip linked", note);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void FormatLinkedNote_NullOrEmpty_RendersUnnamed(string name)
        {
            string note = LogisticsLinkPresentation.FormatLinkedNote(name);
            Assert.Contains("<unnamed>", note);
        }

        // catches: a window or an action offering to link two routes again. Only the store
        // (a dormant pair coming back) and the test seam may make a pair.
        [Fact]
        public void NoPlayerCodeLinksRoutes()
        {
            string root = Path.Combine("..", "..", "..", "..", "..", "Source", "Parsek");
            string[] callers = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    && SourceScanText.HoldsAny(SourceTextCache.ReadAllText(f), "LinkRoutes(")
                    && SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(f)).Contains("LinkRoutes("))
                .Select(Path.GetFileName)
                .OrderBy(f => f, System.StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(new[] { "ParsekTestCommandAddon.RouteCommand.cs", "RouteStore.cs" }, callers);
        }
    }
}
