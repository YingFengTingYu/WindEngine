#if !ILBACKPORT_WP7
namespace WindEngine
{
    // A native device or context operation failed. Keep ordinary InvalidOperationException
    // (including invalid state and disposed objects) out of graphics fallback.
    internal class GraphicsDeviceException : InvalidOperationException
    {
        internal GraphicsDeviceException(string message) : base(message) { }
    }
}
#endif
