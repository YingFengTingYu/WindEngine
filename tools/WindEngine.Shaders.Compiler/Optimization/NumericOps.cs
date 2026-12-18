namespace WindEngine.Shaders.Compiler
{
    internal static class NumericOps
    {
        // Legacy shader ALUs use floats for WindFX integer parameters and small
        // loop counters. Conversion to float is then an alias, handled by ShaderValues.
        internal static Op FloatEquivalent(Op op) => op switch
        {
            Op.SNegate => Op.FNegate,
            Op.IAdd => Op.FAdd,
            Op.ISub => Op.FSub,
            Op.IMul => Op.FMul,
            Op.IEqual or Op.LogicalEqual => Op.FOrdEqual,
            Op.INotEqual or Op.LogicalNotEqual => Op.FOrdNotEqual,
            Op.ULessThan or Op.SLessThan => Op.FOrdLessThan,
            Op.UGreaterThan or Op.SGreaterThan => Op.FOrdGreaterThan,
            Op.ULessThanEqual or Op.SLessThanEqual => Op.FOrdLessThanEqual,
            Op.UGreaterThanEqual or Op.SGreaterThanEqual => Op.FOrdGreaterThanEqual,
            _ => op
        };
    }
}
