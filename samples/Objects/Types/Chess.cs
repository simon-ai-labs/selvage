using Selvage;

namespace Objects.Types;

// 8 · Nested class with an indexer.
public sealed class Chess
{
    public sealed class Board
    {
        private readonly char[,] _fields = new char[8, 8];

        public char this[int row, int column]
        {
            get => Inside(row, column) ? _fields[row, column] : '#';
            set
            {
                if (Inside(row, column))
                    _fields[row, column] = value;
            }
        }

        [Verify]
        internal static bool Inside(int row, int column)
        {
            Spec.Ensures((bool ok) => ok == (row >= 0 && row < 8 && column >= 0 && column < 8));

#if REFUTED
            // Broken variant: index 8 lies outside the array.
            return row >= 0 && row <= 8 && column >= 0 && column <= 8;
#else
            return row >= 0 && row < 8 && column >= 0 && column < 8;
#endif
        }
    }
}
