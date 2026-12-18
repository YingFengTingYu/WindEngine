namespace WindEngine.Shaders.Compiler
{

    // Numeric values match SPIR-V. Operands are retained as words to preserve literal bits.
    internal enum Op
    {
        Undef = 1, Name = 5, MemberName = 6, ExtInstImport = 11, ExtInst = 12, EntryPoint = 15,
        TypeBool = 20, TypeInt = 21, TypeFloat = 22, TypeVector = 23, TypeMatrix = 24, TypeImage = 25,
        TypeSampledImage = 27, TypeStruct = 30, TypePointer = 32,
        ConstantTrue = 41, ConstantFalse = 42, Constant = 43, ConstantComposite = 44, ConstantNull = 46,
        Function = 54, FunctionEnd = 56, Variable = 59, Load = 61, Store = 62, AccessChain = 65,
        Decorate = 71, MemberDecorate = 72, VectorShuffle = 79, CompositeConstruct = 80, CompositeExtract = 81, CompositeInsert = 82, CopyObject = 83, Transpose = 84,
        ImageSampleImplicitLod = 87, ImageSampleExplicitLod = 88,
        ConvertFToU = 109, ConvertFToS = 110, ConvertSToF = 111, ConvertUToF = 112,
        SNegate = 126, FNegate = 127, IAdd = 128, FAdd = 129, ISub = 130, FSub = 131,
        IMul = 132, FMul = 133, FDiv = 136, FRem = 140, FMod = 141, VectorTimesScalar = 142, MatrixTimesScalar = 143,
        VectorTimesMatrix = 144, MatrixTimesVector = 145, MatrixTimesMatrix = 146, Dot = 148,
        Any = 154, All = 155, LogicalEqual = 164, LogicalNotEqual = 165,
        LogicalOr = 166, LogicalAnd = 167, LogicalNot = 168, Select = 169,
        IEqual = 170, INotEqual = 171, UGreaterThan = 172, SGreaterThan = 173,
        UGreaterThanEqual = 174, SGreaterThanEqual = 175, ULessThan = 176, SLessThan = 177,
        ULessThanEqual = 178, SLessThanEqual = 179, FOrdEqual = 180, FOrdNotEqual = 182,
        FOrdLessThan = 184, FOrdGreaterThan = 186, FOrdLessThanEqual = 188, FOrdGreaterThanEqual = 190,
        Phi = 245, LoopMerge = 246, SelectionMerge = 247, Label = 248, Branch = 249,
        BranchConditional = 250, Switch = 251, Return = 253
    }

    internal sealed record VectorProjection(int Width, int[] Lanes);

    internal sealed record Instruction(Op Op, int[] Args)
    {
        internal Instruction? Paired { get; init; }
        internal VectorProjection? Projection { get; init; }
    }
    // GLSL.std.450 instruction numbers used by the Slang frontend.
    internal enum GlslOp
    {
        Trunc = 3, FAbs = 4, SAbs = 5, FSign = 6, SSign = 7, Floor = 8, Ceil = 9, Fract = 10,
        Radians = 11, Degrees = 12, Sin = 13, Cos = 14, Tan = 15, Pow = 26, Exp = 27, Log = 28, Exp2 = 29, Log2 = 30,
        Sqrt = 31, InverseSqrt = 32, FMin = 37, UMin = 38, SMin = 39, FMax = 40, UMax = 41, SMax = 42,
        FClamp = 43, UClamp = 44, SClamp = 45, FMix = 46, Step = 48, SmoothStep = 49, Fma = 50,
        Length = 66, Distance = 67, Cross = 68, Normalize = 69, FaceForward = 70, Reflect = 71, Refract = 72
    }
}
