// Signatures shared by OpenGLApi and OpenGLApi.Compute; preserve GL scalar widths and pointer types.
#if NETSTANDARD2_1 || WINDENGINE_WINDOWS_LEGACY
global using GlProc01 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc01Delegate;
global using GlProc02 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc02Delegate;
global using GlProc03 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc03Delegate;
global using GlProc04 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc04Delegate;
global using GlProc05 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc05Delegate;
global using GlProc06 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc06Delegate;
global using GlProc07 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc07Delegate;
global using GlProc08 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc08Delegate;
global using GlProc09 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc09Delegate;
global using GlProc10 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc10Delegate;
global using GlProc11 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc11Delegate;
global using GlProc12 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc12Delegate;
global using GlProc13 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc13Delegate;
global using GlProc14 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc14Delegate;
global using GlProc15 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc15Delegate;
global using GlProc16 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc16Delegate;
global using GlProc17 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc17Delegate;
global using GlProc18 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc18Delegate;
global using GlProc19 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc19Delegate;
global using GlProc20 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc20Delegate;
global using GlProc21 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc21Delegate;
global using GlProc22 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc22Delegate;
global using GlProc23 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc23Delegate;
global using GlProc24 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc24Delegate;
global using GlProc25 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc25Delegate;
global using GlProc26 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc26Delegate;
global using GlProc27 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc27Delegate;
global using GlProc28 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc28Delegate;
global using GlProc29 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc29Delegate;
global using GlProc30 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc30Delegate;
global using GlProc31 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc31Delegate;
global using GlProc32 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc32Delegate;
global using GlProc33 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc33Delegate;
global using GlProc34 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc34Delegate;
global using GlProc35 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc35Delegate;
global using GlProc36 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc36Delegate;
global using GlProc37 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc37Delegate;
global using GlProc38 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc38Delegate;
global using GlProc39 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc39Delegate;
global using GlProc40 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc40Delegate;
global using GlProc41 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc41Delegate;
global using GlProc42 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc42Delegate;
global using GlProc43 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc43Delegate;
global using GlProc44 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc44Delegate;
global using GlProc45 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc45Delegate;
global using GlProc46 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc46Delegate;
global using GlProc47 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc47Delegate;
global using GlProc48 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc48Delegate;
global using GlProc49 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc49Delegate;
global using GlProc50 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc50Delegate;
global using GlProc51 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc51Delegate;
global using GlProc52 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc52Delegate;
global using GlProc53 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc53Delegate;
global using GlProc54 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc54Delegate;
global using GlProc55 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc55Delegate;
global using GlProc56 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc56Delegate;
global using GlProc57 = global::WindEngine.Graphics.OpenGL.Bindings.GlProc57Delegate;
#else
global using unsafe GlProc01 = delegate* unmanaged<uint, uint, void>;
global using unsafe GlProc02 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, uint, void>;
global using unsafe GlProc03 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, void>;
global using unsafe GlProc04 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, nuint, void*, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, void>;
global using unsafe GlProc05 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, nint, nuint, void*, void>;
global using unsafe GlProc06 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum>;
global using unsafe GlProc07 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.ClearBufferMask, void>;
global using unsafe GlProc08 = delegate* unmanaged<float, float, float, float, void>;
global using unsafe GlProc09 = delegate* unmanaged<uint, void>;
global using unsafe GlProc10 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int, global::WindEngine.Graphics.OpenGL.Bindings.InternalFormat, uint, uint, int, uint, void*, void>;
global using unsafe GlProc11 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int, int, int, uint, uint, global::WindEngine.Graphics.OpenGL.Bindings.InternalFormat, uint, void*, void>;
global using unsafe GlProc12 = delegate* unmanaged<uint>;
global using unsafe GlProc13 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.ShaderType, uint>;
global using unsafe GlProc14 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.EnableCap, void>;
global using unsafe GlProc15 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.PrimitiveType, int, uint, void>;
global using unsafe GlProc16 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.PrimitiveType, uint, global::WindEngine.Graphics.OpenGL.Bindings.DrawElementsType, void*, void>;
global using unsafe GlProc17 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, uint, int, void>;
global using unsafe GlProc18 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum>;
global using unsafe GlProc19 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.PixelStoreParameter, int, void>;
global using unsafe GlProc20 = delegate* unmanaged<int, int, uint, uint, global::WindEngine.Graphics.OpenGL.Bindings.PixelFormat, global::WindEngine.Graphics.OpenGL.Bindings.PixelType, void*, void>;
global using unsafe GlProc21 = delegate* unmanaged<int, int, uint, uint, void>;
global using unsafe GlProc22 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int, global::WindEngine.Graphics.OpenGL.Bindings.InternalFormat, uint, uint, int, global::WindEngine.Graphics.OpenGL.Bindings.PixelFormat, global::WindEngine.Graphics.OpenGL.Bindings.PixelType, void*, void>;
global using unsafe GlProc23 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int, int, int, uint, uint, global::WindEngine.Graphics.OpenGL.Bindings.PixelFormat, global::WindEngine.Graphics.OpenGL.Bindings.PixelType, void*, void>;
global using unsafe GlProc24 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int, void>;
global using unsafe GlProc25 = delegate* unmanaged<int, int, void>;
global using unsafe GlProc26 = delegate* unmanaged<int, float, void>;
global using unsafe GlProc27 = delegate* unmanaged<int, float, float, void>;
global using unsafe GlProc28 = delegate* unmanaged<int, float, float, float, void>;
global using unsafe GlProc29 = delegate* unmanaged<int, float, float, float, float, void>;
global using unsafe GlProc30 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, uint, uint, void>;
global using unsafe GlProc31 = delegate* unmanaged<uint, uint, uint, void>;
global using unsafe GlProc32 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.PrimitiveType, uint, global::WindEngine.Graphics.OpenGL.Bindings.DrawElementsType, void*, int, void>;
global using unsafe GlProc33 = delegate* unmanaged<int, uint*, void>;
global using unsafe GlProc34 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int*, void>;
global using unsafe GlProc35 = delegate* unmanaged<uint, global::WindEngine.Graphics.OpenGL.Bindings.ProgramPropertyARB, int*, void>;
global using unsafe GlProc36 = delegate* unmanaged<uint, global::WindEngine.Graphics.OpenGL.Bindings.ShaderParameterName, int*, void>;
global using unsafe GlProc37 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.StringName, byte*>;
global using unsafe GlProc38 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.StringName, uint, byte*>;
global using unsafe GlProc39 = delegate* unmanaged<uint, byte*, int>;
global using unsafe GlProc40 = delegate* unmanaged<uint, uint, byte*, void>;
global using unsafe GlProc41 = delegate* unmanaged<uint, int, byte**, int*, void>;
global using unsafe GlProc42 = delegate* unmanaged<uint, int, int*, byte*, void>;
global using unsafe GlProc43 = delegate* unmanaged<uint, int, global::WindEngine.Graphics.OpenGL.Bindings.VertexAttribPointerType, byte, uint, void*, void>;
global using unsafe GlProc44 = delegate* unmanaged<int, uint, byte, float*, void>;
global using unsafe GlProc45 = delegate* unmanaged<byte, void>;
global using unsafe GlProc46 = delegate* unmanaged<double, void>;
global using unsafe GlProc47 = delegate* unmanaged<float, void>;
global using unsafe GlProc48 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int, int, void>;
global using unsafe GlProc49 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, uint, void>;
global using unsafe GlProc50 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int, int, void>;
global using unsafe GlProc51 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, int*, void>;
global using unsafe GlProc52 = delegate* unmanaged<int, int, int, int, int, int, int, int, global::WindEngine.Graphics.OpenGL.Bindings.ClearBufferMask, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, void>;
global using unsafe GlProc53 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.PrimitiveType, uint, global::WindEngine.Graphics.OpenGL.Bindings.DrawElementsType, void*, uint, void>;
global using unsafe GlProc54 = delegate* unmanaged<uint, uint, int, byte, int, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, void>;
global using unsafe GlProc55 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, nint, nint, uint, void*>;
global using unsafe GlProc56 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, byte>;
global using unsafe GlProc57 = delegate* unmanaged<global::WindEngine.Graphics.OpenGL.Bindings.GLEnum, uint, int*, void>;
#endif

using System.Runtime.InteropServices;

namespace WindEngine.Graphics.OpenGL.Bindings;

#if NETSTANDARD2_1 || WINDENGINE_WINDOWS_LEGACY
internal unsafe delegate void GlProc01Delegate(uint a0, uint a1);
internal unsafe delegate void GlProc02Delegate(GLEnum a0, uint a1);
internal unsafe delegate void GlProc03Delegate(GLEnum a0, GLEnum a1, GLEnum a2, GLEnum a3);
internal unsafe delegate void GlProc04Delegate(GLEnum a0, nuint a1, void* a2, GLEnum a3);
internal unsafe delegate void GlProc05Delegate(GLEnum a0, nint a1, nuint a2, void* a3);
internal unsafe delegate GLEnum GlProc06Delegate(GLEnum a0);
internal unsafe delegate void GlProc07Delegate(ClearBufferMask a0);
internal unsafe delegate void GlProc08Delegate(float a0, float a1, float a2, float a3);
internal unsafe delegate void GlProc09Delegate(uint a0);
internal unsafe delegate void GlProc10Delegate(GLEnum a0, int a1, InternalFormat a2, uint a3, uint a4, int a5, uint a6, void* a7);
internal unsafe delegate void GlProc11Delegate(GLEnum a0, int a1, int a2, int a3, uint a4, uint a5, InternalFormat a6, uint a7, void* a8);
internal unsafe delegate uint GlProc12Delegate();
internal unsafe delegate uint GlProc13Delegate(ShaderType a0);
internal unsafe delegate void GlProc14Delegate(EnableCap a0);
internal unsafe delegate void GlProc15Delegate(PrimitiveType a0, int a1, uint a2);
internal unsafe delegate void GlProc16Delegate(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3);
internal unsafe delegate void GlProc17Delegate(GLEnum a0, GLEnum a1, GLEnum a2, uint a3, int a4);
internal unsafe delegate GLEnum GlProc18Delegate();
internal unsafe delegate void GlProc19Delegate(PixelStoreParameter a0, int a1);
internal unsafe delegate void GlProc20Delegate(int a0, int a1, uint a2, uint a3, PixelFormat a4, PixelType a5, void* a6);
internal unsafe delegate void GlProc21Delegate(int a0, int a1, uint a2, uint a3);
internal unsafe delegate void GlProc22Delegate(GLEnum a0, int a1, InternalFormat a2, uint a3, uint a4, int a5, PixelFormat a6, PixelType a7, void* a8);
internal unsafe delegate void GlProc23Delegate(GLEnum a0, int a1, int a2, int a3, uint a4, uint a5, PixelFormat a6, PixelType a7, void* a8);
internal unsafe delegate void GlProc24Delegate(GLEnum a0, GLEnum a1, int a2);
internal unsafe delegate void GlProc25Delegate(int a0, int a1);
internal unsafe delegate void GlProc26Delegate(int a0, float a1);
internal unsafe delegate void GlProc27Delegate(int a0, float a1, float a2);
internal unsafe delegate void GlProc28Delegate(int a0, float a1, float a2, float a3);
internal unsafe delegate void GlProc29Delegate(int a0, float a1, float a2, float a3, float a4);
internal unsafe delegate void GlProc30Delegate(GLEnum a0, uint a1, uint a2);
internal unsafe delegate void GlProc31Delegate(uint a0, uint a1, uint a2);
internal unsafe delegate void GlProc32Delegate(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3, int a4);
internal unsafe delegate void GlProc33Delegate(int a0, uint* a1);
internal unsafe delegate void GlProc34Delegate(GLEnum a0, int* a1);
internal unsafe delegate void GlProc35Delegate(uint a0, ProgramPropertyARB a1, int* a2);
internal unsafe delegate void GlProc36Delegate(uint a0, ShaderParameterName a1, int* a2);
internal unsafe delegate byte* GlProc37Delegate(StringName a0);
internal unsafe delegate byte* GlProc38Delegate(StringName a0, uint a1);
internal unsafe delegate int GlProc39Delegate(uint a0, byte* a1);
internal unsafe delegate void GlProc40Delegate(uint a0, uint a1, byte* a2);
internal unsafe delegate void GlProc41Delegate(uint a0, int a1, byte** a2, int* a3);
internal unsafe delegate void GlProc42Delegate(uint a0, int a1, int* a2, byte* a3);
internal unsafe delegate void GlProc43Delegate(uint a0, int a1, VertexAttribPointerType a2, byte a3, uint a4, void* a5);
internal unsafe delegate void GlProc44Delegate(int a0, uint a1, byte a2, float* a3);
internal unsafe delegate void GlProc45Delegate(byte a0);
internal unsafe delegate void GlProc46Delegate(double a0);
internal unsafe delegate void GlProc47Delegate(float a0);
internal unsafe delegate void GlProc48Delegate(GLEnum a0, GLEnum a1, int a2, int a3);
internal unsafe delegate void GlProc49Delegate(GLEnum a0, GLEnum a1, GLEnum a2, uint a3);
internal unsafe delegate void GlProc50Delegate(GLEnum a0, int a1, GLEnum a2, int a3, int a4);
internal unsafe delegate void GlProc51Delegate(GLEnum a0, GLEnum a1, int* a2);
internal unsafe delegate void GlProc52Delegate(int a0, int a1, int a2, int a3, int a4, int a5, int a6, int a7, ClearBufferMask a8, GLEnum a9);
internal unsafe delegate void GlProc53Delegate(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3, uint a4);
internal unsafe delegate void GlProc54Delegate(uint a0, uint a1, int a2, byte a3, int a4, GLEnum a5, GLEnum a6);
internal unsafe delegate void* GlProc55Delegate(GLEnum a0, nint a1, nint a2, uint a3);
internal unsafe delegate byte GlProc56Delegate(GLEnum a0);
internal unsafe delegate void GlProc57Delegate(GLEnum a0, uint a1, int* a2);
#endif

public sealed unsafe partial class OpenGLApi
{
#if WINDENGINE_WINDOWS_LEGACY
    // The CLR 2 JIT needs the Winapi delegate ABI for GL calls, including byte arguments.
    private static T BindWin32<T>(nint address) where T : Delegate =>
        (T)Marshal.GetDelegateForFunctionPointer(address, typeof(T));

    private static GlProc01 BindGlProc01(nint address) => BindWin32<GlProc01>(address);
    private static GlProc02 BindGlProc02(nint address) => BindWin32<GlProc02>(address);
    private static GlProc03 BindGlProc03(nint address) => BindWin32<GlProc03>(address);
    private static GlProc04 BindGlProc04(nint address) => BindWin32<GlProc04>(address);
    private static GlProc05 BindGlProc05(nint address) => BindWin32<GlProc05>(address);
    private static GlProc06 BindGlProc06(nint address) => BindWin32<GlProc06>(address);
    private static GlProc07 BindGlProc07(nint address) => BindWin32<GlProc07>(address);
    private static GlProc08 BindGlProc08(nint address) => BindWin32<GlProc08>(address);
    private static GlProc09 BindGlProc09(nint address) => BindWin32<GlProc09>(address);
    private static GlProc10 BindGlProc10(nint address) => BindWin32<GlProc10>(address);
    private static GlProc11 BindGlProc11(nint address) => BindWin32<GlProc11>(address);
    private static GlProc12 BindGlProc12(nint address) => BindWin32<GlProc12>(address);
    private static GlProc13 BindGlProc13(nint address) => BindWin32<GlProc13>(address);
    private static GlProc14 BindGlProc14(nint address) => BindWin32<GlProc14>(address);
    private static GlProc15 BindGlProc15(nint address) => BindWin32<GlProc15>(address);
    private static GlProc16 BindGlProc16(nint address) => BindWin32<GlProc16>(address);
    private static GlProc17 BindGlProc17(nint address) => BindWin32<GlProc17>(address);
    private static GlProc18 BindGlProc18(nint address) => BindWin32<GlProc18>(address);
    private static GlProc19 BindGlProc19(nint address) => BindWin32<GlProc19>(address);
    private static GlProc20 BindGlProc20(nint address) => BindWin32<GlProc20>(address);
    private static GlProc21 BindGlProc21(nint address) => BindWin32<GlProc21>(address);
    private static GlProc22 BindGlProc22(nint address) => BindWin32<GlProc22>(address);
    private static GlProc23 BindGlProc23(nint address) => BindWin32<GlProc23>(address);
    private static GlProc24 BindGlProc24(nint address) => BindWin32<GlProc24>(address);
    private static GlProc25 BindGlProc25(nint address) => BindWin32<GlProc25>(address);
    private static GlProc26 BindGlProc26(nint address) => BindWin32<GlProc26>(address);
    private static GlProc27 BindGlProc27(nint address) => BindWin32<GlProc27>(address);
    private static GlProc28 BindGlProc28(nint address) => BindWin32<GlProc28>(address);
    private static GlProc29 BindGlProc29(nint address) => BindWin32<GlProc29>(address);
    private static GlProc30 BindGlProc30(nint address) => BindWin32<GlProc30>(address);
    private static GlProc31 BindGlProc31(nint address) => BindWin32<GlProc31>(address);
    private static GlProc32 BindGlProc32(nint address) => BindWin32<GlProc32>(address);
    private static GlProc33 BindGlProc33(nint address) => BindWin32<GlProc33>(address);
    private static GlProc34 BindGlProc34(nint address) => BindWin32<GlProc34>(address);
    private static GlProc35 BindGlProc35(nint address) => BindWin32<GlProc35>(address);
    private static GlProc36 BindGlProc36(nint address) => BindWin32<GlProc36>(address);
    private static GlProc37 BindGlProc37(nint address) => BindWin32<GlProc37>(address);
    private static GlProc38 BindGlProc38(nint address) => BindWin32<GlProc38>(address);
    private static GlProc39 BindGlProc39(nint address) => BindWin32<GlProc39>(address);
    private static GlProc40 BindGlProc40(nint address) => BindWin32<GlProc40>(address);
    private static GlProc41 BindGlProc41(nint address) => BindWin32<GlProc41>(address);
    private static GlProc42 BindGlProc42(nint address) => BindWin32<GlProc42>(address);
    private static GlProc43 BindGlProc43(nint address) => BindWin32<GlProc43>(address);
    private static GlProc44 BindGlProc44(nint address) => BindWin32<GlProc44>(address);
    private static GlProc45 BindGlProc45(nint address) => BindWin32<GlProc45>(address);
    private static GlProc46 BindGlProc46(nint address) => BindWin32<GlProc46>(address);
    private static GlProc47 BindGlProc47(nint address) => BindWin32<GlProc47>(address);
    private static GlProc48 BindGlProc48(nint address) => BindWin32<GlProc48>(address);
    private static GlProc49 BindGlProc49(nint address) => BindWin32<GlProc49>(address);
    private static GlProc50 BindGlProc50(nint address) => BindWin32<GlProc50>(address);
    private static GlProc51 BindGlProc51(nint address) => BindWin32<GlProc51>(address);
    private static GlProc52 BindGlProc52(nint address) => BindWin32<GlProc52>(address);
    private static GlProc53 BindGlProc53(nint address) => BindWin32<GlProc53>(address);
    private static GlProc54 BindGlProc54(nint address) => BindWin32<GlProc54>(address);
    private static GlProc55 BindGlProc55(nint address) => BindWin32<GlProc55>(address);
    private static GlProc56 BindGlProc56(nint address) => BindWin32<GlProc56>(address);
    private static GlProc57 BindGlProc57(nint address) => BindWin32<GlProc57>(address);
#elif NETSTANDARD2_1
    private static readonly bool UseStdcall = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    // Each delegate retains the native marshalling delegate as its target.
    // Select the ABI when binding, not at each GL call.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc01Stdcall(uint a0, uint a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc01Cdecl(uint a0, uint a1);
    private static GlProc01 BindGlProc01(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc01Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc01Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc02Stdcall(GLEnum a0, uint a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc02Cdecl(GLEnum a0, uint a1);
    private static GlProc02 BindGlProc02(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc02Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc02Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc03Stdcall(GLEnum a0, GLEnum a1, GLEnum a2, GLEnum a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc03Cdecl(GLEnum a0, GLEnum a1, GLEnum a2, GLEnum a3);
    private static GlProc03 BindGlProc03(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc03Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc03Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc04Stdcall(GLEnum a0, nuint a1, void* a2, GLEnum a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc04Cdecl(GLEnum a0, nuint a1, void* a2, GLEnum a3);
    private static GlProc04 BindGlProc04(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc04Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc04Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc05Stdcall(GLEnum a0, nint a1, nuint a2, void* a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc05Cdecl(GLEnum a0, nint a1, nuint a2, void* a3);
    private static GlProc05 BindGlProc05(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc05Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc05Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate GLEnum GlProc06Stdcall(GLEnum a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate GLEnum GlProc06Cdecl(GLEnum a0);
    private static GlProc06 BindGlProc06(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc06Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc06Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc07Stdcall(ClearBufferMask a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc07Cdecl(ClearBufferMask a0);
    private static GlProc07 BindGlProc07(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc07Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc07Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc08Stdcall(float a0, float a1, float a2, float a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc08Cdecl(float a0, float a1, float a2, float a3);
    private static GlProc08 BindGlProc08(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc08Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc08Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc09Stdcall(uint a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc09Cdecl(uint a0);
    private static GlProc09 BindGlProc09(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc09Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc09Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc10Stdcall(GLEnum a0, int a1, InternalFormat a2, uint a3, uint a4, int a5, uint a6, void* a7);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc10Cdecl(GLEnum a0, int a1, InternalFormat a2, uint a3, uint a4, int a5, uint a6, void* a7);
    private static GlProc10 BindGlProc10(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc10Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc10Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc11Stdcall(GLEnum a0, int a1, int a2, int a3, uint a4, uint a5, InternalFormat a6, uint a7, void* a8);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc11Cdecl(GLEnum a0, int a1, int a2, int a3, uint a4, uint a5, InternalFormat a6, uint a7, void* a8);
    private static GlProc11 BindGlProc11(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc11Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc11Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint GlProc12Stdcall();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GlProc12Cdecl();
    private static GlProc12 BindGlProc12(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc12Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc12Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint GlProc13Stdcall(ShaderType a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint GlProc13Cdecl(ShaderType a0);
    private static GlProc13 BindGlProc13(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc13Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc13Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc14Stdcall(EnableCap a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc14Cdecl(EnableCap a0);
    private static GlProc14 BindGlProc14(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc14Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc14Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc15Stdcall(PrimitiveType a0, int a1, uint a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc15Cdecl(PrimitiveType a0, int a1, uint a2);
    private static GlProc15 BindGlProc15(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc15Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc15Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc16Stdcall(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc16Cdecl(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3);
    private static GlProc16 BindGlProc16(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc16Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc16Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc17Stdcall(GLEnum a0, GLEnum a1, GLEnum a2, uint a3, int a4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc17Cdecl(GLEnum a0, GLEnum a1, GLEnum a2, uint a3, int a4);
    private static GlProc17 BindGlProc17(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc17Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc17Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate GLEnum GlProc18Stdcall();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate GLEnum GlProc18Cdecl();
    private static GlProc18 BindGlProc18(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc18Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc18Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc19Stdcall(PixelStoreParameter a0, int a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc19Cdecl(PixelStoreParameter a0, int a1);
    private static GlProc19 BindGlProc19(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc19Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc19Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc20Stdcall(int a0, int a1, uint a2, uint a3, PixelFormat a4, PixelType a5, void* a6);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc20Cdecl(int a0, int a1, uint a2, uint a3, PixelFormat a4, PixelType a5, void* a6);
    private static GlProc20 BindGlProc20(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc20Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc20Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc21Stdcall(int a0, int a1, uint a2, uint a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc21Cdecl(int a0, int a1, uint a2, uint a3);
    private static GlProc21 BindGlProc21(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc21Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc21Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc22Stdcall(GLEnum a0, int a1, InternalFormat a2, uint a3, uint a4, int a5, PixelFormat a6, PixelType a7, void* a8);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc22Cdecl(GLEnum a0, int a1, InternalFormat a2, uint a3, uint a4, int a5, PixelFormat a6, PixelType a7, void* a8);
    private static GlProc22 BindGlProc22(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc22Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc22Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc23Stdcall(GLEnum a0, int a1, int a2, int a3, uint a4, uint a5, PixelFormat a6, PixelType a7, void* a8);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc23Cdecl(GLEnum a0, int a1, int a2, int a3, uint a4, uint a5, PixelFormat a6, PixelType a7, void* a8);
    private static GlProc23 BindGlProc23(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc23Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc23Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc24Stdcall(GLEnum a0, GLEnum a1, int a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc24Cdecl(GLEnum a0, GLEnum a1, int a2);
    private static GlProc24 BindGlProc24(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc24Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc24Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc25Stdcall(int a0, int a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc25Cdecl(int a0, int a1);
    private static GlProc25 BindGlProc25(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc25Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc25Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc26Stdcall(int a0, float a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc26Cdecl(int a0, float a1);
    private static GlProc26 BindGlProc26(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc26Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc26Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc27Stdcall(int a0, float a1, float a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc27Cdecl(int a0, float a1, float a2);
    private static GlProc27 BindGlProc27(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc27Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc27Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc28Stdcall(int a0, float a1, float a2, float a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc28Cdecl(int a0, float a1, float a2, float a3);
    private static GlProc28 BindGlProc28(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc28Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc28Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc29Stdcall(int a0, float a1, float a2, float a3, float a4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc29Cdecl(int a0, float a1, float a2, float a3, float a4);
    private static GlProc29 BindGlProc29(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc29Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc29Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc30Stdcall(GLEnum a0, uint a1, uint a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc30Cdecl(GLEnum a0, uint a1, uint a2);
    private static GlProc30 BindGlProc30(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc30Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc30Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc31Stdcall(uint a0, uint a1, uint a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc31Cdecl(uint a0, uint a1, uint a2);
    private static GlProc31 BindGlProc31(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc31Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc31Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc32Stdcall(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3, int a4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc32Cdecl(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3, int a4);
    private static GlProc32 BindGlProc32(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc32Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc32Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc33Stdcall(int a0, uint* a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc33Cdecl(int a0, uint* a1);
    private static GlProc33 BindGlProc33(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc33Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc33Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc34Stdcall(GLEnum a0, int* a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc34Cdecl(GLEnum a0, int* a1);
    private static GlProc34 BindGlProc34(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc34Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc34Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc35Stdcall(uint a0, ProgramPropertyARB a1, int* a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc35Cdecl(uint a0, ProgramPropertyARB a1, int* a2);
    private static GlProc35 BindGlProc35(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc35Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc35Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc36Stdcall(uint a0, ShaderParameterName a1, int* a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc36Cdecl(uint a0, ShaderParameterName a1, int* a2);
    private static GlProc36 BindGlProc36(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc36Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc36Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate byte* GlProc37Stdcall(StringName a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte* GlProc37Cdecl(StringName a0);
    private static GlProc37 BindGlProc37(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc37Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc37Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate byte* GlProc38Stdcall(StringName a0, uint a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte* GlProc38Cdecl(StringName a0, uint a1);
    private static GlProc38 BindGlProc38(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc38Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc38Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GlProc39Stdcall(uint a0, byte* a1);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GlProc39Cdecl(uint a0, byte* a1);
    private static GlProc39 BindGlProc39(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc39Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc39Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc40Stdcall(uint a0, uint a1, byte* a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc40Cdecl(uint a0, uint a1, byte* a2);
    private static GlProc40 BindGlProc40(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc40Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc40Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc41Stdcall(uint a0, int a1, byte** a2, int* a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc41Cdecl(uint a0, int a1, byte** a2, int* a3);
    private static GlProc41 BindGlProc41(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc41Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc41Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc42Stdcall(uint a0, int a1, int* a2, byte* a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc42Cdecl(uint a0, int a1, int* a2, byte* a3);
    private static GlProc42 BindGlProc42(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc42Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc42Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc43Stdcall(uint a0, int a1, VertexAttribPointerType a2, byte a3, uint a4, void* a5);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc43Cdecl(uint a0, int a1, VertexAttribPointerType a2, byte a3, uint a4, void* a5);
    private static GlProc43 BindGlProc43(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc43Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc43Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc44Stdcall(int a0, uint a1, byte a2, float* a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc44Cdecl(int a0, uint a1, byte a2, float* a3);
    private static GlProc44 BindGlProc44(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc44Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc44Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc45Stdcall(byte a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc45Cdecl(byte a0);
    private static GlProc45 BindGlProc45(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc45Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc45Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc46Stdcall(double a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc46Cdecl(double a0);
    private static GlProc46 BindGlProc46(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc46Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc46Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc47Stdcall(float a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc47Cdecl(float a0);
    private static GlProc47 BindGlProc47(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc47Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc47Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc48Stdcall(GLEnum a0, GLEnum a1, int a2, int a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc48Cdecl(GLEnum a0, GLEnum a1, int a2, int a3);
    private static GlProc48 BindGlProc48(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc48Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc48Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc49Stdcall(GLEnum a0, GLEnum a1, GLEnum a2, uint a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc49Cdecl(GLEnum a0, GLEnum a1, GLEnum a2, uint a3);
    private static GlProc49 BindGlProc49(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc49Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc49Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc50Stdcall(GLEnum a0, int a1, GLEnum a2, int a3, int a4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc50Cdecl(GLEnum a0, int a1, GLEnum a2, int a3, int a4);
    private static GlProc50 BindGlProc50(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc50Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc50Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc51Stdcall(GLEnum a0, GLEnum a1, int* a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc51Cdecl(GLEnum a0, GLEnum a1, int* a2);
    private static GlProc51 BindGlProc51(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc51Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc51Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc52Stdcall(int a0, int a1, int a2, int a3, int a4, int a5, int a6, int a7, ClearBufferMask a8, GLEnum a9);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc52Cdecl(int a0, int a1, int a2, int a3, int a4, int a5, int a6, int a7, ClearBufferMask a8, GLEnum a9);
    private static GlProc52 BindGlProc52(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc52Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc52Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc53Stdcall(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3, uint a4);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc53Cdecl(PrimitiveType a0, uint a1, DrawElementsType a2, void* a3, uint a4);
    private static GlProc53 BindGlProc53(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc53Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc53Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc54Stdcall(uint a0, uint a1, int a2, byte a3, int a4, GLEnum a5, GLEnum a6);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc54Cdecl(uint a0, uint a1, int a2, byte a3, int a4, GLEnum a5, GLEnum a6);
    private static GlProc54 BindGlProc54(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc54Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc54Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void* GlProc55Stdcall(GLEnum a0, nint a1, nint a2, uint a3);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void* GlProc55Cdecl(GLEnum a0, nint a1, nint a2, uint a3);
    private static GlProc55 BindGlProc55(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc55Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc55Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate byte GlProc56Stdcall(GLEnum a0);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte GlProc56Cdecl(GLEnum a0);
    private static GlProc56 BindGlProc56(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc56Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc56Cdecl>(address).Invoke;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlProc57Stdcall(GLEnum a0, uint a1, int* a2);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GlProc57Cdecl(GLEnum a0, uint a1, int* a2);
    private static GlProc57 BindGlProc57(nint address) => UseStdcall
        ? Marshal.GetDelegateForFunctionPointer<GlProc57Stdcall>(address).Invoke
        : Marshal.GetDelegateForFunctionPointer<GlProc57Cdecl>(address).Invoke;

#else
    private static GlProc01 BindGlProc01(nint address) => (GlProc01)address;
    private static GlProc02 BindGlProc02(nint address) => (GlProc02)address;
    private static GlProc03 BindGlProc03(nint address) => (GlProc03)address;
    private static GlProc04 BindGlProc04(nint address) => (GlProc04)address;
    private static GlProc05 BindGlProc05(nint address) => (GlProc05)address;
    private static GlProc06 BindGlProc06(nint address) => (GlProc06)address;
    private static GlProc07 BindGlProc07(nint address) => (GlProc07)address;
    private static GlProc08 BindGlProc08(nint address) => (GlProc08)address;
    private static GlProc09 BindGlProc09(nint address) => (GlProc09)address;
    private static GlProc10 BindGlProc10(nint address) => (GlProc10)address;
    private static GlProc11 BindGlProc11(nint address) => (GlProc11)address;
    private static GlProc12 BindGlProc12(nint address) => (GlProc12)address;
    private static GlProc13 BindGlProc13(nint address) => (GlProc13)address;
    private static GlProc14 BindGlProc14(nint address) => (GlProc14)address;
    private static GlProc15 BindGlProc15(nint address) => (GlProc15)address;
    private static GlProc16 BindGlProc16(nint address) => (GlProc16)address;
    private static GlProc17 BindGlProc17(nint address) => (GlProc17)address;
    private static GlProc18 BindGlProc18(nint address) => (GlProc18)address;
    private static GlProc19 BindGlProc19(nint address) => (GlProc19)address;
    private static GlProc20 BindGlProc20(nint address) => (GlProc20)address;
    private static GlProc21 BindGlProc21(nint address) => (GlProc21)address;
    private static GlProc22 BindGlProc22(nint address) => (GlProc22)address;
    private static GlProc23 BindGlProc23(nint address) => (GlProc23)address;
    private static GlProc24 BindGlProc24(nint address) => (GlProc24)address;
    private static GlProc25 BindGlProc25(nint address) => (GlProc25)address;
    private static GlProc26 BindGlProc26(nint address) => (GlProc26)address;
    private static GlProc27 BindGlProc27(nint address) => (GlProc27)address;
    private static GlProc28 BindGlProc28(nint address) => (GlProc28)address;
    private static GlProc29 BindGlProc29(nint address) => (GlProc29)address;
    private static GlProc30 BindGlProc30(nint address) => (GlProc30)address;
    private static GlProc31 BindGlProc31(nint address) => (GlProc31)address;
    private static GlProc32 BindGlProc32(nint address) => (GlProc32)address;
    private static GlProc33 BindGlProc33(nint address) => (GlProc33)address;
    private static GlProc34 BindGlProc34(nint address) => (GlProc34)address;
    private static GlProc35 BindGlProc35(nint address) => (GlProc35)address;
    private static GlProc36 BindGlProc36(nint address) => (GlProc36)address;
    private static GlProc37 BindGlProc37(nint address) => (GlProc37)address;
    private static GlProc38 BindGlProc38(nint address) => (GlProc38)address;
    private static GlProc39 BindGlProc39(nint address) => (GlProc39)address;
    private static GlProc40 BindGlProc40(nint address) => (GlProc40)address;
    private static GlProc41 BindGlProc41(nint address) => (GlProc41)address;
    private static GlProc42 BindGlProc42(nint address) => (GlProc42)address;
    private static GlProc43 BindGlProc43(nint address) => (GlProc43)address;
    private static GlProc44 BindGlProc44(nint address) => (GlProc44)address;
    private static GlProc45 BindGlProc45(nint address) => (GlProc45)address;
    private static GlProc46 BindGlProc46(nint address) => (GlProc46)address;
    private static GlProc47 BindGlProc47(nint address) => (GlProc47)address;
    private static GlProc48 BindGlProc48(nint address) => (GlProc48)address;
    private static GlProc49 BindGlProc49(nint address) => (GlProc49)address;
    private static GlProc50 BindGlProc50(nint address) => (GlProc50)address;
    private static GlProc51 BindGlProc51(nint address) => (GlProc51)address;
    private static GlProc52 BindGlProc52(nint address) => (GlProc52)address;
    private static GlProc53 BindGlProc53(nint address) => (GlProc53)address;
    private static GlProc54 BindGlProc54(nint address) => (GlProc54)address;
    private static GlProc55 BindGlProc55(nint address) => (GlProc55)address;
    private static GlProc56 BindGlProc56(nint address) => (GlProc56)address;
    private static GlProc57 BindGlProc57(nint address) => (GlProc57)address;
#endif
}
