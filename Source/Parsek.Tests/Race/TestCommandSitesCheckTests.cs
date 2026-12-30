using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// <c>ListHandles kind=sites expectSite= tolerance=</c> (multiplayer T-46): the args, the boundary of the
    /// tolerance, and what the measured readings of the SITES lanes give at every site.
    /// </summary>
    public class TestCommandSitesCheckTests
    {
        private static Dictionary<string, string> Check(SitesReading reading, int slot, double tolerance, out List<string> lines)
        {
            var payload = new List<KeyValuePair<string, string>>();
            TestCommandSitesCheck.AddTo(payload, reading, slot, tolerance);
            lines = TestCommandSitesCheck.LogLines(payload, ListHandlesKind.Sites);
            return payload.ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        [Theory]
        [InlineData(null, null, "Board", -1, null)]
        [InlineData("0", "3", "Sites", 0, null)]
        [InlineData("3", "0.5", "Sites", 3, null)]
        [InlineData("0", "3", "Board", -1, "expect-site-kind-mismatch")]
        [InlineData(null, "3", "Chains", -1, "expect-site-kind-mismatch")]
        [InlineData("4", "3", "Sites", -1, "expect-site-invalid")]
        [InlineData("-1", "3", "Sites", -1, "expect-site-invalid")]
        [InlineData("", "3", "Sites", -1, "expect-site-invalid")]
        [InlineData(null, "3", "Sites", -1, "expect-site-invalid")]
        [InlineData("1", null, "Sites", -1, "tolerance-invalid")]
        [InlineData("1", "0", "Sites", -1, "tolerance-invalid")]
        [InlineData("1", "-3", "Sites", -1, "tolerance-invalid")]
        [InlineData("1", "NaN", "Sites", -1, "tolerance-invalid")]
        [InlineData("1", "Infinity", "Sites", -1, "tolerance-invalid")]
        [InlineData("1", "1,5", "Sites", -1, "tolerance-invalid")]
        public void TryParse_TakesBothArgsOrNeither(string site, string tolerance, string kind, int slot, string reason)
        {
            bool ok = TestCommandSitesCheck.TryParse(site, tolerance,
                (ListHandlesKind)System.Enum.Parse(typeof(ListHandlesKind), kind), out int got, out _, out string why);
            Assert.Equal(reason == null, ok);
            Assert.Equal(reason, why);
            Assert.Equal(slot, got);
        }

        [Theory]
        [InlineData(2.999, true)]
        [InlineData(3.0, true)]
        [InlineData(3.001, false)]
        [InlineData(double.NaN, false)]
        public void Within_HoldsUpToTheToleranceItself(double off, bool within)
            => Assert.Equal(within, TestCommandSitesCheck.Within(off, 3.0));

        /// <summary>The comparison itself at the boundary: the ground 3 m up, just under and just over.</summary>
        [Theory]
        [InlineData(2.99, "2.990", "ok")]
        [InlineData(3.01, "3.010", "mismatch")]
        [InlineData(-3.01, "3.010", "mismatch")]
        public void AGroundOffItsRow_IsMeasuredInMetres(double up, string off, string result)
        {
            SitesReading reading = SitesLaneReadings.Reading(SitesLaneReadings.Rows[2]);
            TerrainSampleRow pad = reading.Samples[4];
            pad.Height += up;
            reading.Samples[4] = pad;
            Dictionary<string, string> payload = Check(reading, 2, 3.0, out _);
            Assert.Equal("ground", payload["check4"]);
            Assert.Equal(off, payload["check4off"]);
            Assert.Equal(result, payload["check4result"]);
            Assert.Equal(result == "ok" ? "0" : "1", payload["mismatches"]);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void EverySite_ReadsItsOwnRowAndNoOther(bool fullyBuilt, bool kopernicus)
        {
            foreach (SiteRow home in SitesLaneReadings.Rows)
                foreach (SiteRow asked in SitesLaneReadings.Rows)
                {
                    SitesReading reading = SitesLaneReadings.Reading(home, fullyBuilt: fullyBuilt, kopernicus: kopernicus);
                    Dictionary<string, string> payload = Check(reading, asked.SiteSlot, 3.0, out List<string> lines);
                    // The ground is flat at all four sites whoever's home it is.
                    Assert.Equal(home.SiteSlot == asked.SiteSlot ? "0" : "4", payload["mismatches"]);
                    Assert.Equal(TestCommandSitesCheck.CheckNames.Length + 1, lines.Count);
                }
        }

        /// <summary>The object and the recovery reference stand together, on stock's place or on Kopernicus',
        /// and on neither is more than the tolerance let through.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheReference_StandsWhereTheObjectDoes(bool kopernicus)
        {
            SiteRow home = SitesLaneReadings.Rows[1];
            SitesReading reading = SitesLaneReadings.Reading(home, kopernicus: kopernicus);
            SitesReading other = SitesLaneReadings.Reading(home, kopernicus: !kopernicus);
            reading.RecoveryLatitude = other.RecoveryLatitude;
            reading.RecoveryLongitude = other.RecoveryLongitude;
            Dictionary<string, string> payload = Check(reading, 1, 3.0, out _);
            Assert.Equal("ok", payload["check0result"]);
            Assert.Equal("mismatch", payload["check1result"]);

            // The height goes with the place.
            reading = SitesLaneReadings.Reading(home, kopernicus: kopernicus);
            reading.SpaceCenterAltitude = other.SpaceCenterAltitude;
            Assert.Equal("mismatch", Check(reading, 1, 3.0, out _)["check0result"]);

            // 4 m north of the place, and left at the stock KSC while the rest moved.
            reading = SitesLaneReadings.Reading(home, kopernicus: kopernicus);
            reading.SpaceCenterLatitude += 4.0 / 10471.98;
            reading.RecoveryLongitude = SitesLaneReadings.Reading(SitesLaneReadings.Rows[0], kopernicus: kopernicus).RecoveryLongitude;
            payload = Check(reading, 1, 3.0, out _);
            Assert.Equal("mismatch", payload["check0result"]);
            Assert.Equal("mismatch", payload["check1result"]);
        }

        /// <summary>The constants of the city's origin are stock's own radial.</summary>
        [Fact]
        public void TheCitysOrigin_IsStocksRadial()
        {
            SitePlacementMath.LatLonOf(157000.0, -1000.0, -570000.0, out double latitude, out double longitude);
            Assert.Equal(latitude, TestCommandSitesCheck.CityOriginLatitude, 5);
            Assert.Equal(longitude, TestCommandSitesCheck.CityOriginLongitude, 5);
        }

        [Fact]
        public void TheLines_CarryThePayload()
        {
            Check(SitesLaneReadings.Reading(SitesLaneReadings.Rows[1]), 1, 3.0, out List<string> lines);
            Assert.Matches("^listhandles sites check index=0 name=spaceCenter site=1 off=[0-9]\\.[0-9]{3} tolerance=3\\.000 result=ok$", lines[0]);
            Assert.Equal("listhandles sites checked site=1 tolerance=3.000 mismatches=0", lines.Last());
        }

        [Fact]
        public void WhatCannotBeRead_IsAMismatch()
        {
            Dictionary<string, string> payload = Check(new SitesReading { BodyName = "Kerbin" }, 0, 3.0, out _);
            Assert.Equal("5", payload["mismatches"]);
            Assert.Equal("none", payload["check0off"]);

            SitesReading elsewhere = SitesLaneReadings.Reading(SitesLaneReadings.Rows[0]);
            elsewhere.BodyName = "Earth";
            Assert.Equal("5", Check(elsewhere, 0, 3.0, out _)["mismatches"]);
        }

        [Fact]
        public void APlainRead_ComparesNothing()
        {
            Assert.Empty(Check(SitesLaneReadings.Reading(SitesLaneReadings.Rows[0]), -1, 0.0, out List<string> lines));
            Assert.Empty(lines);
        }
    }
}
