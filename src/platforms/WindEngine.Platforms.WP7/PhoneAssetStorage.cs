using System.IO;
using Microsoft.Xna.Framework;
using WindEngine.Assets.Storage;

namespace WindEngine.Platforms.WP7
{
    /// <summary>Read-only XAP resources. Every call returns a fresh, independently seekable cursor.</summary>
    public sealed class PhoneAssetStorage : IAssetStorage
    {
        private static readonly object titleGate = new();
        private readonly LooseAssetStorage installed = new(name => OpenTitle("wind-assets/" + name));

        public bool WorkerSafe => true;

        internal static Stream OpenTitle(string path)
        {
            // Serialize XNA entry only. Reads and decompression use separate streams on workers.
            lock (titleGate) return TitleContainer.OpenStream(path);
        }

        public Stream OpenRead(string name) => installed.OpenRead(name);
    }
}
