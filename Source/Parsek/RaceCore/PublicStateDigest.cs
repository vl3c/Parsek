using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// One SHA-256 over what a standing would say, so that an unchanged state is not shared again
    /// (design 7.5). The player's name, look and site are in it: a new name goes out without a
    /// flight. What differs between two standings of one state is not: numbers, stamps, the chain,
    /// the note and what was seen of the others. A tree that is not ready is not either.
    ///
    /// <para>A flight is in it by the names of its shared files. Until those are derived the save's own
    /// files stand for them, and that digest compares with no other: compare one only when every
    /// flight has its names.</para>
    /// </summary>
    internal static class PublicStateDigest
    {
        internal static string Compute(PublicState state, StandingLook look)
        {
            var text = new StringBuilder("public-state 1\n");
            Row(text, "LOOK", look.DisplayName, Number(look.Look), Number(look.SiteSlot));
            foreach (PublicRecording rec in state.Recordings)
                Row(text, "REC", rec.Id, rec.TreeId, Number(rec.StartUT), Number(rec.EndUT), rec.VesselName,
                    rec.PrecName ?? "from " + rec.PrecHash, rec.GhostName ?? "from " + rec.GhostHash,
                    Number(rec.Format), Number(rec.Generation));
            foreach (PublicTree tree in state.Trees)
                Row(text, "TREE", tree.Id, tree.Name, tree.Proof);
            return RaceHash.Proof256(Encoding.UTF8.GetBytes(text.ToString()));
        }

        // Each field after its own length, so no name can stand for two fields.
        private static void Row(StringBuilder text, string kind, params string[] fields)
        {
            text.Append(kind);
            foreach (string field in fields)
                text.Append(' ').Append(Number((field ?? "").Length)).Append(':').Append(field);
            text.Append('\n');
        }

        private static string Number(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
