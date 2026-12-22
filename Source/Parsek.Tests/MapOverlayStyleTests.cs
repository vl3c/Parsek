using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Display;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The style of what Parsek itself draws on the map (multiplayer plan r5-looks, R5-05): marker
    /// icon, marker label and trajectory line. No style, every own ghost, is the look it always had.
    /// </summary>
    public class MapOverlayStyleTests
    {
        private static readonly PlaybackTrajectoryStyle Ana =
            new PlaybackTrajectoryStyle(new Color(0.9f, 0.4f, 0.2f, 1f), "Ana - ");

        private static void AssertColor(Color expected, Color actual)
        {
            Assert.Equal(expected.r, actual.r);
            Assert.Equal(expected.g, actual.g);
            Assert.Equal(expected.b, actual.b);
            Assert.Equal(expected.a, actual.a);
        }

        [Fact]
        public void MarkerColor_WithoutAStyleIsTheCallersColor()
        {
            AssertColor(new Color(0.71f, 0.71f, 0.71f, 1f),
                MapMarkerRenderer.ResolveMarkerColor(null, MapMarkerRenderer.StockVesselIconColor));
            AssertColor(new Color(0.78f, 0.78f, 0f),
                MapMarkerRenderer.ResolveMarkerColor(null, MapMarkerRenderer.GetLabelColor()));
        }

        [Fact]
        public void MarkerColor_WithAStyleIsTheStylesAndTakesTheMarkerOpacity()
        {
            Color icon = MapMarkerRenderer.ResolveMarkerColor(Ana, MapMarkerRenderer.StockVesselIconColor);
            AssertColor(Ana.Color, icon);

            AssertColor(new Color(0.9f, 0.4f, 0.2f, 0.8f), MapMarkerRenderer.WithMarkerOpacity(icon, sticky: false));
            AssertColor(new Color(0.9f, 0.4f, 0.2f, 1f), MapMarkerRenderer.WithMarkerOpacity(icon, sticky: true));
        }

        [Theory]
        [InlineData("Kerbal X", "Ghost: Kerbal X", "Ghost: Ana - Kerbal X")]
        [InlineData("", "Ghost: ", "Ghost: Ana - ")]
        [InlineData(null, "Ghost: (unknown)", "Ghost: Ana - (unknown)")]
        public void MarkerLabel_TakesThePrefixOnlyFromAStyle(string label, string unstyled, string styled)
        {
            Assert.Equal(unstyled, MapMarkerRenderer.ResolveLabelText(label, null));
            Assert.Equal(styled, MapMarkerRenderer.ResolveLabelText(label, Ana));
            Assert.Equal(GhostMapPresence.ComposeGhostVesselName(label ?? "(unknown)", null),
                MapMarkerRenderer.ResolveLabelText(label, null));
            Assert.Equal(GhostMapPresence.ComposeGhostVesselName(label ?? "(unknown)", Ana),
                MapMarkerRenderer.ResolveLabelText(label, Ana));
        }

        [Fact]
        public void LineColor_WithoutAStyleIsTheStockOrbitGrey()
        {
            AssertColor(new Color(0.71f * 0.5f, 0.71f * 0.5f, 0.71f * 0.5f, 1f),
                GhostTrajectoryPolylineRenderer.ResolveOrbitLineColor(null));
        }

        [Fact]
        public void LineColor_WithAStyleIsHalvedLikeAStockOrbitLineAndKeepsItsAlpha()
        {
            AssertColor(new Color(0.45f, 0.2f, 0.1f, 1f), GhostTrajectoryPolylineRenderer.ResolveOrbitLineColor(Ana));
            AssertColor(new Color(0.45f, 0.2f, 0.1f, 0.6f), GhostTrajectoryPolylineRenderer.ResolveOrbitLineColor(
                new PlaybackTrajectoryStyle(new Color(0.9f, 0.4f, 0.2f, 0.6f), "Ana - ")));
        }

        // The line material is the one stock draws every orbit line with: a color written to it
        // would tint every orbit on the map.
        [Fact]
        public void TheSharedOrbitMaterialIsNeverGivenAColor()
        {
            string code = SourceScanText.StripCommentsAndMaskLiterals(GhostTrajectoryPolylineRendererSourceFiles.ReadAll(
                Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "..", "Source", "Parsek", "Display"))));

            Assert.Contains("line.SetColor(ResolveOrbitLineColor(style));", code);
            Assert.DoesNotContain("orbitMat.SetColor(", code);
            Assert.DoesNotContain("orbitMat.color", code);
            Assert.DoesNotContain("OrbitLinesMaterial.color", code);
            Assert.DoesNotContain("OrbitLinesMaterial.SetColor(", code);
        }

        [Fact]
        public void EveryStyledDrawDefaultsToNoStyle()
        {
            const BindingFlags all = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            ParameterInfo[] optional = new[] { typeof(MapMarkerRenderer), typeof(GhostTrajectoryPolylineRenderer) }
                .SelectMany(t => t.GetMethods(all))
                .Where(m => m.Name == "DrawMarker" || m.Name == "DrawMarkerAtScreen"
                    || m.Name == "BuildContinuousMapLine" || m.Name == "RebuildLineForMode")
                .Select(m => m.GetParameters().Last())
                .ToArray();

            Assert.Equal(4, optional.Length);
            Assert.All(optional, p =>
            {
                Assert.Equal(typeof(PlaybackTrajectoryStyle), p.ParameterType);
                Assert.True(p.HasDefaultValue);
                Assert.Null(p.DefaultValue);
            });
        }
    }
}
