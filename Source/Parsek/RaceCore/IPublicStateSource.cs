using System;
using System.Collections.Generic;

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
        /// <param name="sharedFlights">The ids of the flights in the newest own standing; null when there is none.</param>
        PublicStateResult Snapshot(ICollection<string> sharedFlights);

        /// <summary>
        /// A part of the next <see cref="Snapshot"/>'s work, so that a flight does not stutter; false when none
        /// is left. A snapshot takes as long as one mission needs after it, and all of them without it.
        /// </summary>
        bool Prepare();

        /// <summary>
        /// Another number when the player committed, flew on or took back a flight, or did anything that is
        /// booked. The same while only scenes change. Cheap enough to be asked every second.
        /// </summary>
        ulong ChangeToken();

        /// <summary>Whether a mission is flown, or waits for the player to merge or discard it.</summary>
        bool HasPendingFlight();

        /// <summary>A craft of the player is in the world, whether or not a flight of it was kept.</summary>
        bool HasVessel();

        /// <summary>Whether the files of a flight that counts are not saved yet. Its mission is not shared before they are.</summary>
        bool HasUnsavedFlight();

        /// <summary>
        /// Another number when the player threw such a mission away. The same when the game dropped one that had
        /// changed nothing.
        /// </summary>
        int DiscardsByPlayer();

        /// <summary>
        /// Another text when the player began, changed or ended a loop, or his clock went back; null in a scene that
        /// plans no loops. Apart from <see cref="ChangeToken"/>, because a scene that has just made its plan is no
        /// doing of the player's.
        /// </summary>
        /// <param name="shared">The loops of the newest standing; null for none. One that lists its launches says by them when it wants more.</param>
        string LoopsToken(IReadOnlyList<StandingLoop> shared);

        /// <summary>
        /// The work of deriving every file <paramref name="state"/> has no name for, one small step a
        /// call; false when nothing is left. <paramref name="keep"/> gets each file once and is the only
        /// one who does. It returns null when it has the file, else why not, and that flight's mission is
        /// then held back.
        /// </summary>
        Func<bool> Derive(PublicState state, Func<PublicFile, string> keep);

        /// <summary>
        /// One small step of working out the player's own numbers (<see cref="PublicState.Stats"/>); false when there is nothing to do. The last
        /// <see cref="Snapshot"/> says of what. Nothing waits for it, and it never fails: the first snapshot after it has the numbers.
        /// </summary>
        bool CountStats();

        /// <summary>Lets the files be tried again that failed for a reason that can pass: one that
        /// another program held, or that could not be written.</summary>
        void RetryFailed();
    }
}
