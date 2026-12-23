using System;
using System.Collections.Generic;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The two crew consequences that used to be silent (the 2026-09-22 Kerbals-window
    /// review, recommendation 6): a reserved kerbal swapped out of the active craft gets
    /// ONE screen message per swap call that actually swapped someone, and a refused
    /// dismissal raises the same Action Blocked dialog its four sibling blocks raise.
    /// </summary>
    public class KerbalCrewNoticeTests
    {
        private static List<KeyValuePair<string, string>> Swaps(params string[] pairs)
        {
            var list = new List<KeyValuePair<string, string>>();
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                list.Add(new KeyValuePair<string, string>(pairs[i], pairs[i + 1]));
            return list;
        }

        // catches: a message for a no-op. The house rule is a ScreenMessage for an EVENT
        // that changed something, never for a call that swapped nobody.
        [Fact]
        public void SwapMessage_NoSwapMeansNoMessage()
        {
            Assert.Null(CrewReservationManager.FormatReservedCrewSwapMessage(null));
            Assert.Null(CrewReservationManager.FormatReservedCrewSwapMessage(Swaps()));
        }

        [Fact]
        public void SwapMessage_OneSwapNamesBothKerbals()
        {
            Assert.Equal(
                "Jebediah Kerman is reserved by timeline; Debwig Kerman takes the seat.",
                CrewReservationManager.FormatReservedCrewSwapMessage(
                    Swaps("Jebediah Kerman", "Debwig Kerman")));
        }

        [Fact]
        public void SwapMessage_SeveralSwapsAreCountedInOneMessage()
        {
            Assert.Equal(
                "3 kerbals are reserved by timeline; their stand-ins take the seats.",
                CrewReservationManager.FormatReservedCrewSwapMessage(Swaps(
                    "Bill Kerman", "Jane Kerman",
                    "Bob Kerman", "Sizon Kerman",
                    "Valentina Kerman", "Kathdan Kerman")));
        }

        // The swap site wires the message the way the rule says: built from the Pass-1
        // swaps only, shown once, and only when the formatter returned text.
        [Fact]
        public void SwapMessage_IsShownOnceFromTheSwapSiteAndOnlyForRealSwaps()
        {
            string src = SourceScanText.StripCSharpComments(TooltipEchoBudgetTests.ReadParsekSource("Crew/CrewReservationManager.cs"))
                .Replace("\r\n", "\n");
            int start = src.IndexOf("public static int SwapReservedCrewInFlight()",
                StringComparison.Ordinal);
            Assert.True(start >= 0, "SwapReservedCrewInFlight moved or was renamed.");
            int end = src.IndexOf("internal const float ReservedCrewSwapMessageSeconds",
                start, StringComparison.Ordinal);
            Assert.True(end > start, "the swap-message duration constant moved.");
            string body = src.Substring(start, end - start);

            Assert.Contains(
                "seatSwaps.Add(new KeyValuePair<string, string>(original.name, replacement.name));",
                body);
            Assert.Contains("FormatReservedCrewSwapMessage(seatSwaps)", body);
            Assert.Contains("if (swapMessage != null)", body);
            Assert.Equal(1, CountOf(body, "ParsekLog.ScreenMessage("));
        }

        [Theory]
        [InlineData((int)KerbalReservationKind.ReservedActive,
            "Reserved by timeline.")]
        [InlineData((int)KerbalReservationKind.ReservedRetired,
            "Retired after standing in for a reserved kerbal, blocked by timeline.")]
        [InlineData((int)KerbalReservationKind.NotManaged,
            "Kept as a stand-in for a reserved kerbal, blocked by timeline.")]
        public void DismissalBlock_ReasonUsesTheKerbalsWindowVocabulary(int kind, string expected)
        {
            Assert.Equal(expected,
                KerbalDismissalPatch.DescribeDismissalBlock((KerbalReservationKind)kind));
        }

        // catches: a returned owner (hold ended, still named by a committed flight) getting
        // the stand-in wording, and the other kinds changing wording through the overload.
        [Fact]
        public void DismissalBlock_AReturnedOwnerIsToldHeFlewACommittedFlight()
        {
            Assert.Equal("Flown in an earlier flight, blocked by timeline.",
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.NotManaged, true));
            Assert.Equal("Kept as a stand-in for a reserved kerbal, blocked by timeline.",
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.NotManaged, false));
            Assert.Equal("Reserved by timeline.",
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.ReservedActive, true));
        }

        // catches: the stand-in refusal falling back to chain jargon, or dropping the owner
        // the Kerbals window names ("Stand-in for <owner>") when he is known.
        [Fact]
        public void DismissalBlock_AnActiveStandInNamesTheOwnerHeCovers()
        {
            const string expected = "Standing in for Bill Kerman, reserved by timeline.";
            Assert.Equal(expected,
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.NotManaged, false, "Bill Kerman"));
            Assert.Equal(expected,
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.NotManaged, "Bill Kerman"));
            // Also when he flew a flight of the seat, which names him since 2026-12-23.
            Assert.Equal(expected,
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.NotManaged, true, "Bill Kerman"));
            // A returned owner covers nobody; the reserved / retired kinds ignore the owner argument.
            Assert.Equal("Flown in an earlier flight, blocked by timeline.",
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.NotManaged, true));
            Assert.Equal("Reserved by timeline.",
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.ReservedActive, "Bill Kerman"));
            Assert.Equal("Retired after standing in for a reserved kerbal, blocked by timeline.",
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.ReservedRetired, "Bill Kerman"));
            // Unknown owner: the owner-less line, no dangling name.
            Assert.Equal("Kept as a stand-in for a reserved kerbal, blocked by timeline.",
                KerbalDismissalPatch.DescribeDismissalBlock(KerbalReservationKind.NotManaged, ""));
            foreach (char c in expected)
                Assert.True(c < 128, "ASCII only");
        }

        // catches: the refused dismissal going back to being the one silent refusal.
        [Fact]
        public void DismissalBlock_RaisesTheExistingActionBlockedDialog()
        {
            string src = SourceScanText.StripCSharpComments(
                TooltipEchoBudgetTests.ReadParsekSource("Patches/KerbalDismissalPatch.cs"));
            Assert.Contains("CommittedActionDialog.ShowBlocked(", src);
            Assert.Contains("DescribeDismissalBlock(kerbals.GetReservationKind(kerbalName),", src);
            Assert.Contains("kerbals.ShouldBlockDismissal(kerbalName)", src);
            // No new dialog type: the patch never spawns its own popup.
            Assert.DoesNotContain("PopupDialog", src);
            Assert.DoesNotContain("MultiOptionDialog", src);
        }

        private static int CountOf(string haystack, string needle)
        {
            int n = 0, i = 0;
            while ((i = haystack.IndexOf(needle, i, StringComparison.Ordinal)) >= 0)
            {
                n++;
                i += needle.Length;
            }
            return n;
        }
    }
}
