using System;

namespace Parsek
{
    /// <summary>What the bytes of one of a rival's standings are good for.</summary>
    internal enum RivalStandingUse
    {
        /// <summary>It can be in effect.</summary>
        Applies,
        /// <summary>It is not whole, or a file it names is not in the folder. Looked at again at the next poll.</summary>
        StillArriving,
        /// <summary>Of a race format this build does not read.</summary>
        NewerFormat,
        /// <summary>These bytes will never do.</summary>
        Refused,
    }

    /// <summary>
    /// Judges a rival's standing by its own bytes and by the names in the rival's folder (design 6.3).
    /// Nothing of a flight's file is asked: the board needs none, so a standing is in effect before they
    /// are here.
    /// </summary>
    internal static class RivalStandingCheck
    {
        /// <summary>Followed by the name of a file that the standing names and the folder does not list.</summary>
        internal const string FileNotTherePrefix = "file-not-there:";

        /// <param name="playerId">Whose folder it was in.</param>
        /// <param name="seq">The number in its file's name.</param>
        /// <param name="isThere">Whether a file of that name is in the folder. No two kinds share a name.</param>
        /// <param name="standing">Null unless the standing applies.</param>
        internal static RivalStandingUse Judge(byte[] bytes, string playerId, int seq, Predicate<string> isThere,
            out Standing standing, out string reason)
        {
            Standing read;
            standing = null;
            if (!StandingCodec.TryRead(bytes, out read, out reason))
                return reason == StandingCodec.ReasonArriving ? RivalStandingUse.StillArriving
                    : reason == RaceLinkCodec.ReasonFormatNewer ? RivalStandingUse.NewerFormat : RivalStandingUse.Refused;
            reason = read.PlayerId != playerId ? OwnMirror.ReasonOtherPlayer
                : read.Seq != seq ? OwnMirror.ReasonOtherSeq : null;
            if (reason != null)
                return RivalStandingUse.Refused;
            if (read.FormatClass == RaceFormatClass.Newer)
            {
                reason = RaceLinkCodec.ReasonFormatNewer;
                return RivalStandingUse.NewerFormat;
            }
            foreach (RivalFile file in RivalFile.Of(read))
            {
                if (isThere(file.Name))
                    continue;
                reason = FileNotTherePrefix + file.Name;
                return RivalStandingUse.StillArriving;
            }
            standing = read;
            return RivalStandingUse.Applies;
        }
    }
}
