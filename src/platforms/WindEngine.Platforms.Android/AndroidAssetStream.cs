using global::Android.Content.Res;
using global::Android.Runtime;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Android
{
    // APK and bundle tools may store or deflate an asset. The NDK supports seeking in both.
    internal sealed unsafe partial class AndroidAssetStream : Stream
    {
        private readonly AssetHandle asset;

        public AndroidAssetStream(AssetManager manager, string path)
        {
            nint nativeManager = AAssetManager_fromJava(JNIEnv.Handle, manager.Handle);
            if (nativeManager == 0)
                throw new IOException("Android asset manager is unavailable.");

            this.asset = AAssetManager_open(nativeManager, path, 1); // AASSET_MODE_RANDOM
            GC.KeepAlive(manager);
            if (this.asset.IsInvalid)
            {
                this.asset.Dispose();
                throw new FileNotFoundException("Packaged Android asset is missing.", path);
            }
        }

        public override bool CanRead => !this.asset.IsClosed;
        public override bool CanSeek => !this.asset.IsClosed;
        public override bool CanWrite => false;
        public override long Length => AAsset_getLength64(this.asset);
        public override long Position
        {
            get => Seek(0, SeekOrigin.Current);
            set => Seek(value, SeekOrigin.Begin);
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long position = AAsset_seek64(this.asset, offset, (int)origin);
            return position >= 0 ? position : throw new IOException("Could not seek in Android asset.");
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty) return 0;
            fixed (byte* destination = buffer)
            {
                int count = AAsset_read(this.asset, destination, (nuint)buffer.Length);
                return count >= 0 ? count : throw new IOException("Could not read Android asset.");
            }
        }

        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) this.asset.Dispose();
            base.Dispose(disposing);
        }

        private sealed class AssetHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
        {
            protected override bool ReleaseHandle()
            {
                AAsset_close(handle);
                return true;
            }
        }

        [LibraryImport("libandroid.so")]
        private static partial nint AAssetManager_fromJava(nint env, nint manager);
        [LibraryImport("libandroid.so", StringMarshalling = StringMarshalling.Utf8)]
        private static partial AssetHandle AAssetManager_open(nint manager, string filename, int mode);
        [LibraryImport("libandroid.so")]
        private static partial void AAsset_close(nint asset);
        [LibraryImport("libandroid.so")]
        private static partial long AAsset_getLength64(AssetHandle asset);
        [LibraryImport("libandroid.so")]
        private static partial long AAsset_seek64(AssetHandle asset, long offset, int origin);
        [LibraryImport("libandroid.so")]
        private static partial int AAsset_read(AssetHandle asset, byte* buffer, nuint count);
    }
}
