using System;

namespace Parsek
{
    /// <summary>One shared file, just derived.</summary>
    internal struct PublicFile
    {
        internal string Id;
        /// <summary>What ends its name (<see cref="RaceFileNames"/>).</summary>
        internal string Suffix;
        /// <summary>The <see cref="RaceHash.Name64"/> of <see cref="Bytes"/>.</summary>
        internal string Hash;
        /// <summary>Which bytes of the save it was derived from.</summary>
        internal string From;
        internal byte[] Bytes;
    }

    /// <summary>Where the exchange gets what this player shares. <c>RaceExportSource</c> reads it from the own model.</summary>
    internal interface IPublicStateSource
    {
        PublicStateResult Snapshot();

        /// <summary>
        /// The work of deriving every file <paramref name="state"/> has no name for, one small step a
        /// call; false when nothing is left. <paramref name="keep"/> gets each file once and is the only
        /// one who does. It returns null when it has the file, else why not, and that flight's mission is
        /// then held back.
        /// </summary>
        Func<bool> Derive(PublicState state, Func<PublicFile, string> keep);

        /// <summary>Lets the files be tried again that failed for a reason that can pass: one that
        /// another program held, or that could not be written.</summary>
        void RetryFailed();
    }
}
