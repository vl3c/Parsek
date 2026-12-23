using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.Mapview;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The grey pentagon over a watched kerbal (todo REWATCH-MARKER-OVER-KERBAL): a stock map node
    /// made while the map is closed and never updated. Pins when the patch hides one, the stock
    /// members it reads, and when a linked science part's vessel gets stock's linked type.
    /// </summary>
    public class MapNodeRefreshHidePatchTests
    {
        [Theory]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        public void HidesOnlyInFlightWithTheMapClosed(bool flight, bool map, bool expected)
        {
            Assert.Equal(expected, MapNodeRefreshHidePatch.ShouldHideRefreshedNodes(flight, map));
        }

        [Fact]
        public void Targets_StockRefreshMapObject_AndItsFiveNodeFields()
        {
            var attr = typeof(MapNodeRefreshHidePatch).GetCustomAttributes(typeof(HarmonyPatch), false)
                .Cast<HarmonyPatch>().Single();
            Assert.Equal(typeof(OrbitRendererBase), attr.info.declaringType);
            Assert.NotNull(typeof(OrbitRendererBase).GetMethod(attr.info.methodName,
                BindingFlags.Instance | BindingFlags.Public));
            foreach (string name in new[] { "objectNode", "ascNode", "descNode", "apNode", "peNode" })
                Assert.Equal(typeof(MapNode), typeof(OrbitRendererBase)
                    .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.FieldType);
        }

        [Theory]
        [InlineData(5u, 9u, VesselType.DeployedScienceController, true)]
        [InlineData(9u, 9u, VesselType.DeployedScienceController, false)]
        [InlineData(5u, 9u, VesselType.DeployedSciencePart, false)]
        [InlineData(5u, 9u, VesselType.Base, false)]
        [InlineData(5u, 9u, VesselType.DroppedPart, false)]
        public void LinkedPart_TakesStocksLinkedType_OnlyFromTheUnlinkedOne(
            uint part, uint controller, VesselType current, bool expected)
        {
            Assert.Equal(expected, GroundScienceClusterRestore.ShouldRetypeLinkedPart(part, controller, current));
        }
    }
}
