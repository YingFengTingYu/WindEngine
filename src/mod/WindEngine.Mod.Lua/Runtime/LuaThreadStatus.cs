namespace Lua
{
    internal enum LuaThreadStatus : byte
    {
        Suspended,
        Normal,
        Running,
        Dead,
    }
}
