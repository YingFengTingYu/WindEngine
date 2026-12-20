using Geometry;
using WindEngine;
using WindEngine.Mod;

internal static class Rejected
{
#if WRONG_NAME
    [ModHook("bad")] public static WrongName Hook(WrongName value) => value;
#elif WRONG_TYPE
    [ModHook("bad")] public static WrongType Hook(WrongType value) => value;
#elif AMBIGUOUS
    [ModHook("bad")] public static Ambiguous Hook(Ambiguous value) => value;
#elif COLLISION
    [ModHook("bad")] public static Collision Hook(Collision value) => value;
#elif REFERENCE
    [ModHook("bad")] public static Reference Hook(Reference value) => value;
#elif HIDDEN
    [ModHook("bad")] public static Hidden Hook(Hidden value) => value;
#elif NONPUBLIC
    [ModHook("bad")] public static NonPublic Hook(NonPublic value) => value;
#elif NESTED
    [ModHook("bad")] public static Nested Hook(Nested value) => value;
#elif ENUM
    [ModHook("bad")] public static Axis Hook(Axis value) => value;
#elif INLINE_ARRAY
    [ModHook("bad")] public static Coordinates Hook(Coordinates value) => value;
#elif REF_STRUCT
    [ModHook("bad")] public static Borrowed Hook(Borrowed value) => value;
#elif OVERLAP
    [ModHook("bad")] public static Overlap Hook(Overlap value) => value;
#elif BYREF
    [ModHook("bad")] public static void Hook(ref Rect value) { }
#elif ASYNC
    [ModResultHook("bad")] public static Task<Rect> Hook() => Task.FromResult(Rect.Empty);
#elif EXPORT
    [ModExport("bad")] public static Rect Hook(Rect value) => value;
#endif
}
