using System;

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

        internal static string NewRaceId()
        {
            return RacePrefix + Guid.NewGuid().ToString("N");
        }

        internal static string NewPlayerId()
        {
            return PlayerPrefix + Guid.NewGuid().ToString("N");
        }

        internal static bool IsRaceId(string id)
        {
            return IsId(id, RacePrefix);
        }

        internal static bool IsPlayerId(string id)
        {
            return IsId(id, PlayerPrefix);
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
