namespace ThanhDV.CharacterMovement
{
    /// <summary>What a character does to another one that is in its way.</summary>
    public enum CharacterContact
    {
        /// <summary>Stops there, or slides along. Who stands still is not moved.</summary>
        Block,

        /// <summary>
        /// Moves the other one out of the way, as far as there is room and no faster than it goes itself. Two that push into each
        /// other block.
        /// </summary>
        Push,

        /// <summary>Goes through. Enough when one of the two says so.</summary>
        Pass,
    }
}
