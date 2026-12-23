namespace Parsek
{
    /// <summary>Where the exchange gets what this player shares. <c>RaceExportSource</c> reads it from the own model.</summary>
    internal interface IPublicStateSource
    {
        PublicStateResult Snapshot();
    }
}
