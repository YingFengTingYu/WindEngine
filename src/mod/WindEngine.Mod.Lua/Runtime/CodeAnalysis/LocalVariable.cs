namespace Lua.CodeAnalysis
{
    internal record struct LocalVariable
    {
        public string Name;
        public int StartPc,
            EndPc;
    }
}
