namespace WindEngine.Shaders.Compiler
{
    // SPIR-V represents matrices as column vectors. Slang's row-major source
    // layout already accounts for transposition in the emitted operations.
    internal sealed partial class ShaderValues<T> where T : struct
    {
        private readonly Dictionary<(int Variable, int Member), T[][]> matrixMembers = [];
        private readonly Dictionary<int, T[][]> matrices = [];
        private readonly HashSet<int> matrixTypes = [];

        internal void BindMatrix(Variable variable, int member, ShaderModule module, Func<int, T[]> vector)
        {
            var columns = Enumerable.Range(0, 4).Select(vector).ToArray();
            matrixMembers.Add((variable.Id, member), module.RowMajor.Contains((variable.Type, member)) ? Transpose(columns) : columns);
        }

        private void ExtractColumn(int id, T[][] matrix, int column, int? component)
        {
            if ((uint)column >= matrix.Length)
            {
                throw new InvalidDataException("Matrix column out of range.");
            }

            Add(id, component is int n ? [Component(matrix[column], n)] : matrix[column]);
        }

        private static T[][] Transpose(T[][] columns) =>
            Enumerable.Range(0, columns[0].Length).Select(i => columns.Select(column => Component(column, i)).ToArray()).ToArray();

        internal bool TryMatrix(Op op, int[] a, Func<T[], T[], T[]> multiply, Func<T[], T[], T[]> add, Func<T[], T[], T[]> dot)
        {
            T[] Product(T[][] matrix, T[] right)
            {
                if (matrix.Length != right.Length)
                {
                    throw new InvalidDataException("Incompatible matrix dimensions.");
                }

                var result = multiply(matrix[0], [right[0]]);
                for (int i = 1; i < matrix.Length; i++)
                {
                    result = add(result, multiply(matrix[i], [right[i]]));
                }

                return result;
            }

            switch (op)
            {
                case Op.MatrixTimesVector:
                    Add(a[1], Product(matrices[a[2]], this[a[3]]));
                    break;
                case Op.VectorTimesMatrix:
                    Add(a[1], matrices[a[3]].Select(column => dot(this[a[2]], column).Single()).ToArray());
                    break;
                case Op.MatrixTimesMatrix:
                    matrices.Add(a[1], matrices[a[3]].Select(column => Product(matrices[a[2]], column)).ToArray());
                    break;
                case Op.MatrixTimesScalar:
                    matrices.Add(a[1], matrices[a[2]].Select(column => multiply(column, this[a[3]])).ToArray());
                    break;
                default: return false;
            }
            return true;
        }
    }
}
