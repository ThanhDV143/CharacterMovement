namespace ThanhDV.CharacterMovement
{
    /// <summary>What has become of a request for another up.</summary>
    public enum TurnResult
    {
        /// <summary>Up was that already.</summary>
        Unchanged,
        Turned,

        /// <summary>Something is in the way. The character keeps its up.</summary>
        Blocked,
    }
}
