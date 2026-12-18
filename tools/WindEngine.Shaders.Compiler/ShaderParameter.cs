namespace WindEngine.Shaders.Compiler
{
    public enum ShaderStage { Vertex, Fragment }

    public enum ShaderParameterType
    {
        Float = 1, Vector2 = 2, Vector3 = 3, Vector4 = 4, Texture, Matrix4x4, Int, Other
    }

    /// <summary>Parameters in declaration order. A texture's binding comes from SPIR-V.</summary>
    public readonly record struct ShaderParameter(string Name, ShaderParameterType Type)
    {
        internal int Components => Type switch
        {
            ShaderParameterType.Float or ShaderParameterType.Int => 1,
            ShaderParameterType.Vector2 => 2,
            ShaderParameterType.Vector3 => 3,
            ShaderParameterType.Vector4 => 4,
            ShaderParameterType.Matrix4x4 => 16,
            _ => 0
        };
    }
}
