using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The shape of the race's two ids (design 6.1): a fixed prefix and the 32 lower-case hex digits
    /// of a <c>Guid.ToString("N")</c>. A player id names a folder every player's PC reads, so an id
    /// passes <see cref="SafeFileId"/> first and then has exactly this shape: upper case is refused
    /// because one Windows folder would then answer to two ids.
    /// </summary>
    internal static class RaceIds
    {
        internal const string RacePrefix = "race_";
        internal const string PlayerPrefix = "p_";
        private const int HexDigits = 32;
        internal const int PlayerIdLength = 34;

        /// <summary>The characters of a short id, and of each lengthening.</summary>
        internal const int ShortLength = 8;
        internal const int ShortStep = 4;

        internal static string NewRaceId()
        {
            return RacePrefix + Guid.NewGuid().ToString("N");
        }

        internal static string NewPlayerId()
        {
            return PlayerPrefix + Guid.NewGuid().ToString("N");
        }

        /// <summary>
        /// The seed of every player's save of one race. Stock draws the places of the green monoliths from it
        /// (decompiled <c>PQSCity.GetPQSCitySeed</c>, 1.12.5), so they stand in one place for all of them and a flag beside one leads
        /// the others to it. Never negative: -1 makes stock draw one.
        /// </summary>
        internal static int GameSeed(string raceId)
        {
            string hash = RaceHash.Name64(System.Text.Encoding.ASCII.GetBytes(raceId));
            return int.Parse(hash.Substring(0, 8), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture)
                & int.MaxValue;
        }

        internal static bool IsRaceId(string id)
        {
            return IsId(id, RacePrefix);
        }

        internal static bool IsPlayerId(string id)
        {
            return IsId(id, PlayerPrefix);
        }

        /// <summary>
        /// The start of a player id, long enough to be none of <paramref name="taken"/>: a rival's
        /// folder name in the local cache, where a whole id would make paths too long for Windows.
        /// Two ids that share their first characters are told apart by lengthening the later one, so
        /// the answer depends on what was given out before and has to be kept.
        /// </summary>
        internal static string ShortId(string playerId, ICollection<string> taken)
        {
            for (int length = ShortLength; length < playerId.Length; length += ShortStep)
            {
                string shortId = playerId.Substring(0, length);
                if (!taken.Contains(shortId))
                    return shortId;
            }
            return playerId;
        }

        private static bool IsId(string id, string prefix)
        {
            if (SafeFileId.Check(id) != SafeFileIdVerdict.Ok
                || id.Length != prefix.Length + HexDigits
                || !id.StartsWith(prefix, StringComparison.Ordinal))
                return false;
            for (int i = prefix.Length; i < id.Length; i++)
            {
                char c = id[i];
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f'))
                    return false;
            }
            return true;
        }
    }
}
