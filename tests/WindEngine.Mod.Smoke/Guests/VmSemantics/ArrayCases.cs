namespace VmSemantics
{
    public static class ArrayCases
    {
        private struct Cell { public int Score; }
        private class Tile { }
        private sealed class SpecialTile : Tile { }

        private static T At<T>(T[,] cells, int row, int column) => cells[row, column];
        private static void Put<T>(T[,] cells, T value) => cells[1, 0] = value;

        public static int Validate()
        {
            int[,] grid = { { 1, 2, 3 }, { 4, 5, 6 } };
            Put(grid, 7);
            ref int cell = ref grid[1, 0];
            cell += 10;
            if (At(grid, 1, 0) != 17 || grid.Length != 6 || grid.Rank != 2 ||
                grid.GetLength(1) != 3 || grid.GetLowerBound(0) != 0 || grid.GetUpperBound(1) != 2)
            {
                throw new Exception("Incorrect rectangular dimensions or reference write.");
            }

            var cube = new Cell[2, 1, 3];
            cube[1, 0, 2].Score = 19;
            Cell copy = cube[1, 0, 2];
            copy.Score++;
            Array boxed = cube;
            boxed.SetValue(copy, 0, 0, 1);
            if (cube[1, 0, 2].Score != 19 || ((Cell)boxed.GetValue(0, 0, 1)!).Score != 20 ||
                boxed.LongLength != 6 || boxed.GetLongLength(1) != 1 || boxed is Cell[,] || boxed is Cell[])
            {
                throw new Exception("Incorrect rectangular element type or value-type copy.");
            }

            Array.Copy(grid, 1, grid, 2, 4);
            Array.Clear(grid, 1, 2);
            if (grid[0, 1] != 0 || grid[0, 2] != 0 || grid[1, 0] != 3 || grid[1, 1] != 17)
            {
                throw new Exception("Array.Copy or Clear used the wrong row-major offset.");
            }

            Tile[,] tiles = new SpecialTile[1, 2];
            tiles[0, 0] = new SpecialTile();
            try { tiles[0, 1] = new Tile(); throw new Exception("Covariant array accepted an invalid element."); }
            catch (ArrayTypeMismatchException) { }

            int[] origins = { -3, 4 };
            var shifted = (int[,])Array.CreateInstance(typeof(int), new[] { 2, 3 }, origins);
            origins[0] = 0;
            shifted[-2, 6] = 42;
            if (shifted.GetLowerBound(0) != -3 || shifted.GetUpperBound(1) != 6 ||
                (int)shifted.GetValue(-2, 6)! != 42)
            {
                throw new Exception("Incorrect nonzero array bounds.");
            }

            var empty = new int[4, 0];
            if (empty.Length != 0 || empty.GetUpperBound(1) != -1)
            {
                throw new Exception("Incorrect empty dimension.");
            }

            try { _ = grid[0, 3]; throw new Exception("Invalid column wrapped into the next row."); }
            catch (IndexOutOfRangeException) { }
            try { _ = empty.GetLength(2); throw new Exception("Invalid dimension accepted."); }
            catch (IndexOutOfRangeException) { }
            return grid[1, 1] + cube[0, 0, 1].Score;
        }
    }
}
