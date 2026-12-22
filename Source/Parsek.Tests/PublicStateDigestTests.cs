using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What a share is compared by (multiplayer R3E-02; design 7.5), and what the shared state may hold at all.</summary>
    public class PublicStateDigestTests
    {
        private static readonly StandingLook Look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 };

        private static PublicRecording Rec(string id, double end = -12.5, string name = "Ship", string ghostName = null, string precName = null)
        {
            return new PublicRecording(id, "t1", -1000000.25, end, name, false, "00ff00ff00ff00ff", precName, "11ff00ff00ff00ff", true, ghostName, 2, 4);
        }

        private static PublicState State(PublicRecording[] recs, string treeName = "Trip", params PublicTreeNotReady[] held)
        {
            var trees = new List<PublicTree> { new PublicTree("t2", "Other", new byte[] { 2 }), new PublicTree("t1", treeName, new byte[] { 1 }) };
            return new PublicState(recs.ToList(), trees, held.ToList());
        }

        [Fact]
        public void TheOrderFound_AndTheCulture_DoNotMatter()
        {
            string digest = PublicStateDigest.Compute(State(new[] { Rec("a"), Rec("B"), Rec("c") }), Look);
            Assert.True(RaceHash.IsProof256(digest));
            Assert.Equal(digest, PublicStateDigest.Compute(State(new[] { Rec("c"), Rec("B"), Rec("a") }), Look));
            UnderOddCulture(() =>
                Assert.Equal(digest, PublicStateDigest.Compute(State(new[] { Rec("B"), Rec("a"), Rec("c") }), Look)));
        }

        /// <summary>A comma for the point and a sign of its own for minus: every number format that forgets the culture shows.</summary>
        internal static void UnderOddCulture(Action body)
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            var odd = (CultureInfo)new CultureInfo("de-DE").Clone();
            odd.NumberFormat.NegativeSign = "~";
            try
            {
                Thread.CurrentThread.CurrentCulture = odd;
                body();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Fact]
        public void EveryChangeARivalWouldSee_ChangesIt()
        {
            var digests = new List<string>
            {
                PublicStateDigest.Compute(State(new[] { Rec("a") }), Look),
                PublicStateDigest.Compute(State(new[] { Rec("a"), Rec("b") }), Look),
                PublicStateDigest.Compute(State(new[] { Rec("a", -12.4999) }), Look),
                PublicStateDigest.Compute(State(new[] { Rec("a", name: "Ship 2") }), Look),
                PublicStateDigest.Compute(State(new[] { Rec("a") }, "Trip 2"), Look),
                PublicStateDigest.Compute(State(new[] { Rec("a") }), new StandingLook { DisplayName = "Ada", Look = 1, SiteSlot = 2 }),
                PublicStateDigest.Compute(State(new[] { Rec("a") }), new StandingLook { DisplayName = "Vera", Look = 2, SiteSlot = 2 }),
                PublicStateDigest.Compute(State(new[] { Rec("a") }), new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 3 }),
                PublicStateDigest.Compute(State(new[] { Rec("a", ghostName: "11ff00ff00ff00ff") }), Look),
                PublicStateDigest.Compute(State(new[] { Rec("a", ghostName: "22ff00ff00ff00ff") }), Look),
                PublicStateDigest.Compute(State(new[] { Rec("a", precName: "00ff00ff00ff00ff") }), Look),
                // One field's text never reads as the next one's.
                PublicStateDigest.Compute(State(new[] { Rec("a", name: "Ship 16:00ff00ff00ff00ff") }), Look),
            };
            Assert.Equal(digests.Count, digests.Distinct().Count());
        }

        [Fact]
        public void AHeldTree_IsNotInIt()
        {
            Assert.Equal(PublicStateDigest.Compute(State(new[] { Rec("a") }), Look),
                PublicStateDigest.Compute(State(new[] { Rec("a") }, "Trip", new PublicTreeNotReady { TreeId = "t3", Reason = "inert" }), Look));
        }

        /// <summary>
        /// A field added to one of these types is on its way to a rival. Name it here only when the
        /// design shares it: funds, science, reputation, craft files and kerbals stay in the save.
        /// </summary>
        [Fact]
        public void TheSharedState_HoldsTheseFieldsAndNoOther()
        {
            Func<Type, string> fields = type => string.Join(" ", type
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Select(f => f.Name));
            Assert.Equal("Recordings Trees NotReadyTrees FrontierUT", fields(typeof(PublicState)));
            Assert.Equal("Id TreeId StartUT EndUT VesselName ParentAnchored PrecHash PrecName GhostHash GhostFromVessel GhostName Format Generation", fields(typeof(PublicRecording)));
            Assert.Equal("Id Name Bytes Name64 Proof", fields(typeof(PublicTree)));
            Assert.Equal("TreeId Reason", fields(typeof(PublicTreeNotReady)));
            Assert.Equal("DisplayName Look SiteSlot", fields(typeof(StandingLook)));
        }
    }
}
