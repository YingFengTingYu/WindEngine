#if NET9_0_OR_GREATER
global using SystemLock = System.Threading.Lock;
#else
global using SystemLock = System.Object;
#endif
