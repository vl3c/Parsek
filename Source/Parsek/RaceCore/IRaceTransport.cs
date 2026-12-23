using System.Collections.Generic;

namespace Parsek
{
    internal enum RaceCopyDirection
    {
        /// <summary>
        /// From the save's race directory. A file that is there under the name is never written over, unless the
        /// request says so (<see cref="RaceIfThere"/>).
        /// </summary>
        ToShared,
        /// <summary>
        /// Into the save's race directory, in the place of what is there. Where that is a file with the bytes
        /// <see cref="RaceCopyRequest.Proof"/> asks for, it stays and the shared one is not looked at; one with
        /// other bytes is removed first.
        /// </summary>
        ToLocal,
    }

    /// <summary>What a copy to the shared folder does with a file that is there under the name.</summary>
    internal enum RaceIfThere
    {
        /// <summary>The two are compared. With the same bytes the copy was done, else nothing is written.</summary>
        Compare,
        /// <summary>It is not looked at, and nothing is written.</summary>
        Leave,
        /// <summary>It was found to be wrong, and goes. It is not opened.</summary>
        Replace,
    }

    /// <summary>A copy, or a question about a shared file, for which the direction and the local path do not count.</summary>
    internal struct RaceCopyRequest
    {
        internal RaceCopyDirection Direction;
        internal string SharedPath;
        internal string LocalPath;
        /// <summary>A longer file is not copied.</summary>
        internal int MaxBytes;
        /// <summary>The SHA-256 the bytes must have, or nothing gets the name; null when it is not known.</summary>
        internal string Proof;
        /// <summary>The 64-bit hash in the file's own name, which the bytes must have where <see cref="Proof"/> is null; null when that is not known either.</summary>
        internal string Name64;
        /// <summary>Of a copy to the shared folder.</summary>
        internal RaceIfThere IfThere;
    }

    /// <summary>The answer to one request.</summary>
    internal struct RaceArrival
    {
        /// <summary>As it was asked for: the file, or the listed folder.</summary>
        internal string SharedPath;
        internal bool IsListing;
        internal bool IsDeletion;
        /// <summary>The answer to <see cref="IRaceTransport.RequestProof"/>.</summary>
        internal bool IsProof;
        /// <summary>
        /// Null when it was done, else one of <see cref="RaceReadReasons"/>. A file that was to go out and
        /// is there already with the same bytes was done.
        /// </summary>
        internal string Reason;
        /// <summary>Of a listing: sorted, and none when there is no such folder.</summary>
        internal string[] Names;
        /// <summary>
        /// Of a listing that was asked for them: for each of <see cref="Names"/> its size and write time in one
        /// word, which is another one after every write; empty for a folder.
        /// </summary>
        internal string[] Stamps;
        /// <summary>
        /// Of a copied file, and with <see cref="RaceReadReasons.OtherBytes"/> of the bytes that were found:
        /// the same ones for long are no file that is still arriving.
        /// </summary>
        internal string Proof;
    }

    /// <summary>
    /// The only way between a race's shared folder and the save's race directory while a game is played
    /// (design 15.3, 15.9). A request is answered later, once, through <see cref="Drain"/>; one that is
    /// still open is not taken twice. A copy that is cut off leaves at most a file that ends in
    /// <see cref="RaceFileNames.PartSuffix"/>, never half a file under its own name. Paths are relative and
    /// checked as <see cref="IRaceFolder"/>'s are; no member throws.
    /// </summary>
    internal interface IRaceTransport
    {
        /// <summary>
        /// A new look at the folder begins: files a sync program keeps online get their share of time
        /// anew, and the ones that waited are looked at again.
        /// </summary>
        void BeginPoll();

        /// <param name="withStamps">Answers with <see cref="RaceArrival.Stamps"/>, which opens no file.</param>
        void RequestListing(string sharedDirectory, int maxEntries, bool withStamps = false);

        void RequestCopy(RaceCopyRequest request);

        /// <summary>
        /// Reads a shared file and says whether its bytes are the ones the request names
        /// (<see cref="RaceReadReasons.OtherBytes"/> when not). One that a sync program keeps online is not
        /// opened (<see cref="RaceReadReasons.KeptOnline"/>).
        /// </summary>
        void RequestProof(RaceCopyRequest request);

        /// <summary>Deletes a file of this player. One that is not there is deleted already.</summary>
        void RequestDeletion(string sharedPath);

        /// <summary>
        /// Lets go of what is open for this path, a listing or a copy to this PC: it is not answered,
        /// unless it was by now. A copy to the shared folder goes on.
        /// </summary>
        void Forget(string sharedPath);

        /// <summary>
        /// Whether <see cref="Drain"/> has an answer or <see cref="Step"/> can come by one before the next
        /// <see cref="BeginPoll"/>.
        /// </summary>
        bool HasWork { get; }

        /// <summary>A frame's part of the work.</summary>
        void Step();

        /// <summary>The answers since the last call.</summary>
        List<RaceArrival> Drain();

        /// <summary>Forgets every open request and lets go of every file.</summary>
        void Stop();
    }
}
