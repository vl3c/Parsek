namespace Parsek
{
    /// <summary>
    /// The flat ground of one race site: stock's KSC ground patch at another place
    /// (<see cref="RaceSitesWorld"/> fills it), which answers for its own side of Kerbin only.
    ///
    /// <para>Stock's patch tests a point by its sideways distance from the axis through the patch,
    /// so a height query (<c>PQS.GetSurfaceHeight</c>: every altitude above ground, every terrain
    /// height of an unloaded place) finds it on the far side of the planet too. Drawn ground does
    /// not, it is filtered per quad before (decompiled KSP 1.12.5, <c>PQSMod_MapDecalTangent
    /// .OnQuadPreBuild</c>, <c>OnVertexBuildHeight</c>). A race's sites stand nearly opposite each
    /// other, so without this test the land and sea 13 to 16 km from a space center would read
    /// another site's height.</para>
    /// </summary>
    internal sealed class RaceSitePatch : PQSMod_MapDecalTangent
    {
        public override void OnVertexBuildHeight(PQS.VertexBuildData vbData)
        {
            Vector3d d = vbData.directionFromCenter;
            if (d.x * position.x + d.y * position.y + d.z * position.z > 0.0)
                base.OnVertexBuildHeight(vbData);
        }
    }
}
