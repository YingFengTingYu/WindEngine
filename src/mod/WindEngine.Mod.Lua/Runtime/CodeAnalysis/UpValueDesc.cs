namespace Lua.CodeAnalysis
{
    internal record struct UpValueDesc
    {
        public string Name;
        public bool IsLocal;
        public int Index;
    }
}
