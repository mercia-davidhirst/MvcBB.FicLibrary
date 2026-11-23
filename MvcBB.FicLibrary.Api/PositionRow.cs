namespace MvcBB.FicLibrary.Api
{
    /// <summary>A chapter or page's place in its parent, used when reordering.</summary>
    public sealed class PositionRow
    {
        public int ParentId { get; set; }
        public int Id { get; set; }
        public int Position { get; set; }

        /// <summary>
        /// New positions for (row, neighbour) after moving row one step in
        /// <paramref name="direction"/>. Normally a straight swap; equal positions
        /// (which the mod never writes, but cost nothing to handle) still change order.
        /// </summary>
        public static (int Row, int Neighbour) Swapped(PositionRow row, PositionRow neighbour, int direction) =>
            neighbour.Position == row.Position
                ? (row.Position + direction, row.Position)
                : (neighbour.Position, row.Position);
    }
}
