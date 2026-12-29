using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The polyline's conic anchor list on a landing-turned re-aim window (todo
    /// MAP-REAIM-LANDING-LEG-UNTURNED): the pure per-leg selection and the source gate that the
    /// one list reaches the bracket, the draw and the head publish. The fixture proof is
    /// <c>LandingTurnTests.ALandingTurnedWindow_PlacesTheRecordedSectionsAndAnchorsOnTheTurnedArc</c>.
    /// </summary>
    public class LandingTurnMapAnchorTests
    {
        private static OrbitSegment Seg(double start, double end)
            => new OrbitSegment { startUT = start, endUT = end, bodyName = "Eve", semiMajorAxis = 8e5 };

        [Fact]
        public void SelectLegAnchorSegments_TheTurnedListOnlyForATargetLeg()
        {
            var turned = new List<OrbitSegment> { Seg(345.84, 346.50) };
            Assert.Same(turned, GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(turned, "Eve", "Eve"));
            Assert.Null(GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(turned, "Eve", "Kerbin"));
            Assert.Null(GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(turned, null, "Eve"));
            Assert.Null(GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(null, "Eve", "Eve"));
            Assert.Null(GhostTrajectoryPolylineRenderer.SelectLegAnchorSegments(turned, "Eve", null));
        }

        private static string ReadCode(params string[] parts)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = SourceTextCache.ReadAllText(Path.Combine(root, Path.Combine(parts)));
            string noBlock = Regex.Replace(text, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            string noLine = Regex.Replace(noBlock, @"//[^\n]*", string.Empty);
            return Regex.Replace(noLine, @"\s+", " ");
        }

        private static string MethodBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "missing " + signature);
            int open = source.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced " + signature);
        }

        /// <summary>
        /// The draw's anchor and the head publish bracket a landing-turned window's target leg on
        /// ONE list, the window's turned one, which both PendingLegDraw sites select per leg and
        /// every draw and head call passes on. Red when any link reverts to the recorded list.
        /// </summary>
        [Fact]
        public void TheLandingTurnedAnchorList_ReachesTheBracketTheDrawAndTheHead()
        {
            string anchoring = ReadCode("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.Anchoring.cs");
            string anchor = MethodBody(anchoring, "private static bool TryAnchorLegToConicSeam(");
            Assert.Contains("List<OrbitSegment> segs = anchorSegments ?? rec.OrbitSegments; FindBracketingOrbitSegments( segs,", anchor);
            Assert.DoesNotContain("rec.OrbitSegments,", anchor);

            string headPublish = ReadCode("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.HeadPublish.cs");
            string head = MethodBody(headPublish, "private static bool TryComputeAnchoredHead(");
            Assert.Contains("List<OrbitSegment> segs = anchorSegments ?? rec.OrbitSegments; FindBracketingOrbitSegments( segs,", head);
            Assert.DoesNotContain("rec.OrbitSegments,", head);
            Assert.Contains("out Vector3d anchored, turnBack, anchorSegments, turnBackSeconds, flownHeadUT))",
                MethodBody(headPublish, "internal static PolylineHeadPoint ComputeLegHead("));
            Assert.Contains("p.turnBackSeconds, p.turnBack, p.anchorSegments,", headPublish);

            Assert.Contains("TryAnchorLegToConicSeam(rec, leg, body, scaledXform, turnBack, anchorSegments, turnBackSeconds, flownHeadUT);",
                ReadCode("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.LegDraw.cs"));
            Assert.Contains("turnBack: turnBack, anchorSegments: anchorSegments, inSpaceHeadUT: inSpaceHeadUT, flownHeadUT: flownHeadUT);",
                ReadCode("Source", "Parsek", "MapRender", "TracedPathTreatment.cs"));

            string poly = ReadCode("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.cs");
            Assert.Contains("anchorSegments = SelectLegAnchorSegments( landingTurnAnchorSegs, landingTurnBodies, launchTurnAnchorSegs, launchTurnBody, leg.bodyName),", poly);
            Assert.Contains("List<OrbitSegment> legAnchorSegs = SelectLegAnchorSegments( memberLandingTurnSegs, memberLandingTurnBodies, memberLaunchTurnSegs, memberLaunchTurnBody, leg.bodyName);", poly);
            Assert.Contains("anchorSegments = legAnchorSegs,", poly);
            // A leg is drawn in space exactly when that same list has nothing to anchor it to.
            Assert.Contains("DecideLegInSpace( runWindow, legAnchorSegs ?? member.rec.OrbitSegments,", poly);
            Assert.Contains("List<OrbitSegment> ownSegs = p.anchorSegments ?? p.rec?.OrbitSegments;", poly);
            Assert.Contains("GhostMapPresence.ResolveLandingTurnedMapOrbitSegments( recordingIndex, rec.RecordingId, rec.OrbitSegments, currentUT, loopUnits,", poly);
            Assert.Contains("GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments( recordingIndex, rec.RecordingId, rec.OrbitSegments, currentUT, loopUnits, out TurnedBodies launchTurnBody);", poly);
            Assert.Contains("GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments( member.index, member.rec.RecordingId, member.rec.OrbitSegments, currentUT, loopUnits, out memberLaunchTurnBody, runCopyCycle);", poly);
            Assert.Contains("GhostMapPresence.ResolveLandingTurnedMapOrbitSegments( member.index, member.rec.RecordingId, member.rec.OrbitSegments, currentUT, loopUnits, out memberLandingTurnBodies, runCopyCycle);", poly);
            // The early-launching next copy's line reads that copy's own window, in all three places.
            Assert.Contains("GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments( recordingIndex, rec.RecordingId, rec.OrbitSegments, currentUT, loopUnits, out TurnedBodies secLaunchTurnBody, secondaryHeadCycle);", poly);
            Assert.Contains("anchorSegments = SelectLegAnchorSegments( secLaunchTurnSegs, secLaunchTurnBody, secLeg.bodyName),", poly);
            Assert.Contains("copyCycle: secondaryHeadCycle, boundaryOverlapSecondary: true);", poly);
            Assert.Contains("runCopyCycle = copyCycle;", poly);
            Assert.Contains("loopUnits, out long memberReaimWindow, runCopyCycle);", poly);
            Assert.Contains("turnBack: p.turnBack, anchorSegments: p.anchorSegments, inSpaceHeadUT: inSpaceUT, flownHeadUT: flownUT) : TryDrawLeg(", poly);
            Assert.Contains("seamSpinSeconds: p.seamSpinSeconds, anchorSegments: p.anchorSegments, inSpaceHeadUT: inSpaceUT, flownHeadUT: flownUT);", poly);
        }

    }
}
