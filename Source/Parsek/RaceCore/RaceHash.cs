using System;
using System.Security.Cryptography;

namespace Parsek
{
    /// <summary>
    /// The two hashes of the exchange (design 6.3), both lower-case hex. A NAME is the first 64 bits
    /// of SHA-1 and tells two versions of one file apart; it is the function of
    /// <c>SidecarContentHash.Compute</c>, which this module may not name. A PROOF is a SHA-256 and is
    /// what the chain, the receipts and the payload checks compare.
    /// </summary>
    internal static class RaceHash
    {
        internal const int NameLength = 16;
        internal const int ProofLength = 64;
        private const string Digits = "0123456789abcdef";

        internal static string Name64(byte[] bytes)
        {
            using (SHA1 sha = SHA1.Create())
                return Hex(sha.ComputeHash(bytes), NameLength);
        }

        internal static string Proof256(byte[] bytes)
        {
            return Proof256(bytes, bytes.Length);
        }

        /// <param name="count">Of the first bytes alone.</param>
        internal static string Proof256(byte[] bytes, int count)
        {
            using (SHA256 sha = SHA256.Create())
                return Hex(sha.ComputeHash(bytes, 0, count), ProofLength);
        }

        /// <summary>
        /// The proof of the bytes given to <paramref name="sha"/> so far with <c>TransformBlock</c>, for a
        /// file read in parts. It takes no more afterwards.
        /// </summary>
        internal static string EndProof(SHA256 sha)
        {
            sha.TransformFinalBlock(new byte[0], 0, 0);
            return Hex(sha.Hash, ProofLength);
        }

        /// <summary><see cref="EndProof"/> for the hash in a name.</summary>
        internal static string EndName(SHA1 sha)
        {
            sha.TransformFinalBlock(new byte[0], 0, 0);
            return Hex(sha.Hash, NameLength);
        }

        internal static bool IsName64(string text)
        {
            return IsHex(text, NameLength);
        }

        internal static bool IsProof256(string text)
        {
            return IsHex(text, ProofLength);
        }

        private static string Hex(byte[] digest, int length)
        {
            var chars = new char[length];
            for (int i = 0; i < length; i++)
                chars[i] = Digits[i % 2 == 0 ? digest[i / 2] >> 4 : digest[i / 2] & 0xF];
            return new string(chars);
        }

        private static bool IsHex(string text, int length)
        {
            if (text == null || text.Length != length)
                return false;
            foreach (char c in text)
            {
                if (Digits.IndexOf(c) < 0)
                    return false;
            }
            return true;
        }
    }
}
