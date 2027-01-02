using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI;
using Parsek.Patches;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The two menus one click on the flight map can open (todo GHOST-MENU-DEAD-UNDER-ADD-MANEUVER). The live half,
    /// a press on every entry of both, is <c>MapMenuPairInGameTest</c>.
    /// </summary>
    public class MapMenuPairPatchTests
    {
        private static readonly Rect Canvas = new Rect(-960f, -540f, 1920f, 1080f);

        [Theory]
        [InlineData("ParsekGhostIconMenu", "MapContextMenu", true)]
        [InlineData("MapContextMenu", "ParsekGhostIconMenu", true)]
        [InlineData("ParsekFlightGhostMarkerMenu", "MapContextMenu", true)]
        [InlineData("MapContextMenu", "ParsekFlightGhostMarkerMenu", true)]
        // A dialog that asks something keeps the presses to itself, on top of either menu.
        [InlineData("ParsekRewindConfirm", "MapContextMenu", false)]
        [InlineData("MapContextMenu", "ParsekRewindConfirm", false)]
        [InlineData("ParsekGhostIconMenu", "ParsekFlightGhostMarkerMenu", false)]
        [InlineData("MapContextMenu", "MapContextMenu", false)]
        [InlineData("ParsekGhostIconMenu", null, false)]
        [InlineData(null, "MapContextMenu", false)]
        public void OnlyAGhostMenuAndTheStockMapMenuShareThePresses(string newest, string other, bool pair)
        {
            Assert.Equal(pair, MapMenuPairPatch.IsPair(newest, other));
        }

        [Fact]
        public void TheGhostMenuGoesBelowTheStockMenu()
        {
            // Both open centred below the cursor; the ghost menu is the taller one.
            var stock = new Rect(-60f, -120f, 120f, 80f);
            var ghost = new Rect(-80f, -255f, 160f, 170f);

            Vector2 move = MapMenuPairPatch.MoveOffStockMenu(ghost, stock, Canvas);

            Assert.Equal(0f, move.x);
            ghost.position += move;
            Assert.InRange(ghost.yMax, stock.yMin - MapMenuPairPatch.GapUnits - 0.01f, stock.yMin - MapMenuPairPatch.GapUnits + 0.01f);
        }

        [Theory]
        [InlineData(0f)]     // room on the right
        [InlineData(880f)]   // the right edge of the screen
        public void AtTheBottomOfTheScreenTheGhostMenuGoesBesideTheStockMenu(float x)
        {
            var stock = new Rect(x - 60f, -530f, 120f, 80f);
            var ghost = new Rect(x - 80f, -535f, 160f, 170f);

            Vector2 move = MapMenuPairPatch.MoveOffStockMenu(ghost, stock, Canvas);

            Assert.Equal(0f, move.y);
            ghost.position += move;
            Assert.False(ghost.Overlaps(stock));
            Assert.True(ghost.xMin >= Canvas.xMin && ghost.xMax <= Canvas.xMax);
        }

        [Fact]
        public void MenusThatDoNotTouchStayWhereTheyAre()
        {
            Vector2 move = MapMenuPairPatch.MoveOffStockMenu(
                new Rect(200f, 0f, 160f, 170f), new Rect(-60f, 0f, 120f, 80f), Canvas);

            Assert.Equal(Vector2.zero, move);
        }

        [Fact]
        public void TheStockMethodAndListThePatchReadsExist()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            MethodInfo focus = typeof(UIMasterController).GetMethod("FocusModalDialog", any);
            Assert.NotNull(focus);
            Assert.Equal(new[] { "CanvasGroup" }, focus.GetParameters().Select(p => p.ParameterType.Name).ToArray());
            Assert.Equal("c", focus.GetParameters()[0].Name);
            Assert.Equal("CanvasGroup",
                AccessTools.Field(typeof(UIMasterController), "modalDialogs")?.FieldType.GetGenericArguments().Single().Name);
        }

        [Theory]
        [InlineData("Patches/GhostVesselLoadPatch.cs", "ParsekGhostIconMenu", 3)]
        [InlineData("Controllers/ParsekFlightMapMarkers.GhostMenu.cs", "ParsekFlightGhostMarkerMenu", 1)]
        public void EveryEntryOfAGhostMenuAlsoClosesTheStockMenu(string file, string menuName, int entries)
        {
            string code = SourceScanText.ReadCode(System.IO.Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", file));

            Assert.Contains("\"" + menuName + "\"", code);
            Assert.True(MapMenuPairPatch.IsGhostMapMenu(menuName));
            Assert.Equal(entries, code.Split(new[] { "CloseStockMapMenu(" }, System.StringSplitOptions.None).Length - 1);
        }
    }
}
