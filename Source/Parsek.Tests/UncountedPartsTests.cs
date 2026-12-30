using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which parts keep a flight from scoring (multiplayer R1-22, design 7.12).</summary>
    public class UncountedPartsTests
    {
        private static readonly string[] MakingHistory = { RacePartSets.MakingHistory };

        private static FlownPart Part(string name, string variant = null, bool clamp = false)
        {
            return new FlownPart { Name = name, VariantName = variant, Title = "The " + name, IsClamp = clamp };
        }

        private static string Classify(string[] sets, string[] changedNames, params FlownPart[] parts)
        {
            List<FlownPart> uncounted, changed;
            UncountedParts.Classify(parts, SyntheticRaceContent.Table(), sets, changedNames, out uncounted, out changed);
            return string.Join(",", uncounted.Select(p => p.Name)) + "|" + string.Join(",", changed.Select(p => p.Name));
        }

        private static string Classify(string[] sets, params FlownPart[] parts) => Classify(sets, new string[0], parts);

        [Theory]
        [InlineData("miniFuelTank", "")]
        [InlineData("liquidEngineT91", RacePartSets.MakingHistory)]
        [InlineData("rotor", RacePartSets.BreakingGround)]
        [InlineData("restock.tank", RacePartSets.RestockPlus)]
        public void APartCountsWithItsSet_AndTheBaseGamesAlways(string name, string set)
        {
            Assert.Equal("|", Classify(RacePartSets.All, Part(name)));
            Assert.Equal((set == "" ? "" : name) + "|", Classify(new string[0], Part(name)));
            Assert.Equal((set == "" ? "" : name) + "|", Classify(RacePartSets.All.Where(s => s != set).ToArray(), Part(name)));
        }

        /// <summary>Owner, 2026-12-30: every part counts. What stays guarded is a part whose values are not the game's.</summary>
        [Fact]
        public void WhereAllPartsCount_OnlyAChangedOneDoesNot()
        {
            Assert.Equal("|", Classify(RacePartSets.OfNewRace, Part("miniFuelTank"), Part("liquidEngineT91"), Part("rotor"), Part("restock.tank"),
                Part("mumech.box"), Part("other")));
            Assert.Equal("|rotor,copy,adapter", Classify(RacePartSets.OfNewRace, new[] { "rotor", "copy", "adapter:Solid" },
                Part("rotor"), Part("copy_12"), Part("adapter", "Solid"), Part("other")));
        }

        [Fact]
        public void TheTokenForAllParts_StandsAlone_AndIsNoSetOfATable()
        {
            string[] sets;
            Assert.True(RacePartSets.TryOrder(new[] { "restock-plus", "all-parts", "making-history" }, out sets));
            Assert.Equal(new[] { "all-parts" }, sets);
            Assert.True(RacePartSets.TryOrder(new[] { "restock-plus", "making-history" }, out sets));
            Assert.Equal(new[] { "making-history", "restock-plus" }, sets);
            Assert.False(RacePartSets.TryOrder(new[] { "all-parts", "near-future" }, out sets));
            Assert.DoesNotContain(RacePartSets.AllParts, RacePartSets.All);
        }

        [Fact]
        public void AModsPartNeverCounts_AndIsNamedOnce()
        {
            Assert.Equal("mumech.box,other|", Classify(RacePartSets.All,
                Part("mumech.box"), Part("miniFuelTank"), Part("other"), Part("mumech.box")));
        }

        [Fact]
        public void AKerbalOutsideCounts_WhateverSuitHeWears()
        {
            Assert.Equal("|", Classify(new string[0], Part("kerbalEVA"), Part("kerbalEVAVintage")));
        }

        [Fact]
        public void OnTheRealTable_StocksKerbalsAndTheFlagCount_AndAModsSuitDoesNot()
        {
            RaceContentTable table;
            Assert.True(RaceContentTables.TryGet("race-content-1", out table));
            string[] stock = { "kerbalEVA", "kerbalEVAfemale", "kerbalEVASlimSuit", "kerbalEVASlimSuitFemale", "kerbalEVAVintage",
                "kerbalEVAfemaleVintage", "kerbalEVAFuture", "kerbalEVAfemaleFuture", "flag", "PotatoRoid", "fuelTank" };
            List<FlownPart> uncounted, changed;
            UncountedParts.Classify(stock.Concat(new[] { "kerbalEVASomeModSuit" }).Select(n => Part(n)), table, new string[0], new string[0],
                out uncounted, out changed);
            Assert.Equal("kerbalEVASomeModSuit", string.Join(",", uncounted.Select(p => p.Name)));
            Assert.Empty(changed);
        }

        [Fact]
        public void ALaunchClampIsNeverReported()
        {
            Assert.Equal("|", Classify(MakingHistory, new[] { "rtg" }, Part("mod.clamp", clamp: true), Part("rtg", clamp: true)));
            Assert.Equal("mod.clamp|", Classify(MakingHistory, Part("mod.clamp", clamp: true), Part("mod.clamp")));
        }

        [Fact]
        public void ACountedPartWithOtherValuesIsChanged_AnUncountedOneIsJustThat()
        {
            Assert.Equal("rotor|rtg", Classify(MakingHistory, new[] { "rtg", "rotor" }, Part("rtg"), Part("rotor"), Part("probeCore")));
        }

        [Fact]
        public void AChangedVariantCountsAgainstThePartFlownInIt()
        {
            string[] changed = { RaceContentDiff.VariantKey("adapter", "Solid") };
            Assert.Equal("|", Classify(MakingHistory, changed, Part("adapter", "White"), Part("adapter")));
            Assert.Equal("|adapter", Classify(MakingHistory, changed, Part("adapter", "White"), Part("adapter", "Solid")));
        }

        [Fact]
        public void ANameIsReadAsASnapshotOrAPartFileWritesIt()
        {
            Assert.Equal("|", Classify(RacePartSets.All, Part("restock_tank_4294967295"), Part("restock_tank"), Part("rtg_12")));
            Assert.Equal("mod.part|", Classify(RacePartSets.All, Part("mod_part_7"), Part("mod.part")));
            Assert.Equal("|", Classify(RacePartSets.All, Part(null), Part("")));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("rtg")]
        [InlineData("rtg_123")]
        [InlineData("rtg_12a")]
        [InlineData("rtg_")]
        [InlineData("rtg__7")]
        [InlineData("solidBooster_v2")]
        [InlineData("solidBooster_v2_100000")]
        [InlineData("tank_1_2")]
        [InlineData("1234")]
        [InlineData("_5")]
        [InlineData("liquidEngine3")]
        public void TheNumberBehindAName_IsCutAsTheGhostBuilderCutsIt(string raw)
        {
            Assert.Equal(GhostVisualBuilder.TryExtractPartName(raw)?.Replace('_', '.'), UncountedParts.NameOf(raw));
        }
    }

    /// <summary>When the player is told that a ship earns no points, over vessels that are not there.</summary>
    [Collection("Sequential")]
    public class UncountedPartsWarningTests : IDisposable
    {
        private readonly List<string> log = new List<string>();
        private readonly List<string> shown = new List<string>();
        private RaceContentDiff diff = new RaceContentDiff();

        public UncountedPartsWarningTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => shown.Add(text);
            RaceContentTables.ExtraForTesting = SyntheticRaceContent.Table();
        }

        public void Dispose()
        {
            RaceContentTables.ExtraForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        private UncountedPartsWarning Warning()
        {
            return new UncountedPartsWarning(Link(), () => diff);
        }

        private static RaceLink Link()
        {
            return new RaceLink(RaceFormat.LinkCurrent, "race_a", "p_a", 1, RaceFormat.SiteTableKerbinEquator1, "standard-1", "s",
                "kerbin", false, "CAREER", "digest", new string[0], SyntheticRaceContent.TableId, true);
        }

        private static UncountedPartsWarning.FlownVessel Ship(params string[] parts)
        {
            return new UncountedPartsWarning.FlownVessel
            {
                Name = "Ana 1", IsActive = true,
                Parts = parts.Select(p => new FlownPart { Name = p, Title = "The " + p }).ToList(),
            };
        }

        private static UncountedPartsWarning.FlownVessel OnPad(params string[] parts)
        {
            UncountedPartsWarning.FlownVessel ship = Ship(parts);
            ship.OnPad = true;
            return ship;
        }

        private string Shown()
        {
            string text = string.Join(";", shown);
            shown.Clear();
            return text;
        }

        [Fact]
        public void ALaunchWarnsOnce_AndADockWithANewPartAgain()
        {
            UncountedPartsWarning warning = Warning();
            warning.FlightReady(OnPad("probeCore", "mumech.box"));
            warning.Look(OnPad("probeCore", "mumech.box"));
            Assert.Equal("", Shown());

            warning.Look(Ship("probeCore", "mumech.box"), true);
            Assert.Equal("This ship earns no points: The mumech.box", Shown());
            Assert.Contains(log, l => l.Contains("[Race] Unscored flight warned: vessel=Ana 1 parts=mumech.box changed=none"));

            warning.Look(Ship("probeCore"));
            warning.Look(Ship("probeCore", "mumech.box"));
            Assert.Equal("", Shown());

            warning.Look(Ship("probeCore", "mumech.box", "rotor", "rtg"));
            Assert.Equal("This ship earns no more points: The rotor", Shown());
        }

        [Fact]
        public void ACleanVesselNeverWarns()
        {
            UncountedPartsWarning warning = Warning();
            warning.FlightReady(OnPad("probeCore"));
            warning.Look(Ship("probeCore", "rtg"));
            Assert.Equal("", Shown());
            Assert.Empty(log);
        }

        [Fact]
        public void AFlightThatGoesOn_IsNotToldWhatItHadAboard()
        {
            UncountedPartsWarning warning = Warning();
            warning.Look(Ship("mumech.box"));
            warning.FlightReady(Ship("mumech.box"));
            warning.Look(Ship("mumech.box"));
            Assert.Equal("", Shown());
            warning.Look(Ship("mumech.box", "restock.tank"));
            Assert.Equal("This ship earns no more points: The restock.tank", Shown());
        }

        [Fact]
        public void AnotherVesselNearbyIsNoneOfItsBusiness()
        {
            UncountedPartsWarning warning = Warning();
            warning.FlightReady(OnPad("probeCore"));
            warning.Look(new UncountedPartsWarning.FlownVessel { Name = "a rock" });
            Assert.Equal("", Shown());
        }

        /// <summary>The kerbal who builds is the active vessel, so the ship is not.</summary>
        [Fact]
        public void APartAnEngineerAttachesToAShipNearbyWarnsOnce()
        {
            UncountedPartsWarning warning = Warning();
            warning.FlightReady(Ship("probeCore"));
            UncountedPartsWarning.FlownVessel built = Ship("rtg");
            built.IsActive = false;
            built.IsBuiltOn = true;
            warning.Look(built);
            Assert.Equal("", Shown());

            built.Parts = Ship("mumech.box").Parts;
            warning.Look(built);
            Assert.Equal("This ship earns no more points: The mumech.box", Shown());
            Assert.Contains(log, l => l.Contains("Unscored flight warned: vessel=Ana 1 parts=mumech.box"));
            // Attached again, and flown once he is back aboard.
            warning.Look(built);
            warning.Look(Ship("probeCore", "mumech.box"));
            Assert.Equal("", Shown());

            // The same change of a ship he did not build on.
            built.Parts = Ship("rotor").Parts;
            built.IsBuiltOn = false;
            warning.Look(built);
            Assert.Equal("", Shown());
        }

        [Fact]
        public void APartAttachedAtTheLaunchSiteWarnsAsTheShipLeaves()
        {
            UncountedPartsWarning warning = Warning();
            warning.FlightReady(OnPad("probeCore"));
            UncountedPartsWarning.FlownVessel built = OnPad("mumech.box");
            built.IsActive = false;
            built.IsBuiltOn = true;
            warning.Look(built);
            Assert.Equal("", Shown());
            warning.Look(Ship("probeCore", "mumech.box"), true);
            Assert.Equal("This ship earns no points: The mumech.box", Shown());
        }

        [Fact]
        public void TheInstallIsAskedOnce()
        {
            int asked = 0;
            var warning = new UncountedPartsWarning(Link(), () =>
            {
                asked++;
                return diff;
            });
            warning.FlightReady(OnPad("probeCore"));
            warning.Look(Ship("probeCore"));
            warning.Look(Ship("probeCore", "rtg"));
            Assert.Equal(1, asked);
        }

        [Fact]
        public void ACountedPartWithOtherValuesWarnsToo_AndALongListIsCutShort()
        {
            diff.Changed.Add("rtg");
            UncountedPartsWarning warning = Warning();
            warning.FlightReady(OnPad());
            warning.Look(Ship("rtg", "a", "b", "c", "d"), true);
            Assert.Equal("This ship earns no points: The a, The b, The c and 2 more", Shown());
            Assert.Contains(log, l => l.Contains("parts=a,b,c,d changed=rtg"));
        }
    }
}
