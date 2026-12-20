using System;
using System.Collections.Generic;
using System.IO;
using System.IO.IsolatedStorage;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using WindEngine.Assets;
using WindEngine.Assets.Bundles;
using WindEngine.Assets.Catalog;
using WindEngine.Assets.Storage;

namespace WindEngine.Platforms.WP7
{
    /// <summary>XAP installation plus verified, content-addressed bundles in app isolated storage.</summary>
    public sealed class PhoneAssetStorage : IAssetStorage, IDisposable
    {
        private const string Prefix = "wind-bundle-";
        private static readonly object titleGate = new();
        private readonly LooseAssetStorage installed = new(name => OpenTitle("wind-assets/" + name));
        private readonly object gate = new();
        private static readonly SemaphoreSlim download = new(1, 1);
        private IsolatedStorageFile store;
        private HttpClient client;
        private bool disposed;

        public bool WorkerSafe => true;

        internal static Stream OpenTitle(string path)
        {
            // Serialize XNA entry only. Reads and decompression use separate streams on workers.
            lock (titleGate) return TitleContainer.OpenStream(path);
        }

        private IsolatedStorageFile Store => store ??= IsolatedStorageFile.GetUserStoreForApplication();

        public Stream OpenRead(string name)
        {
            LooseAssetStorage.ValidateName(name);
            lock (gate)
            {
                CheckOpen();
                if (name.EndsWith(".bundle", StringComparison.Ordinal) && Store.FileExists(Prefix + name))
                    return Store.OpenFile(Prefix + name, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            return installed.OpenRead(name);
        }

        /// <summary>Prepare a game's bundle dependencies, including imports hosted under the same directory.</summary>
        public async Task PrepareAsync(AssetPackage package, IEnumerable<string> requested, Uri directory,
            CancellationToken cancellation = default, IEnumerable<AssetPackage>? imports = null)
        {
            if (package == null) throw new ArgumentNullException(nameof(package));
            if (requested == null) throw new ArgumentNullException(nameof(requested));
            cancellation.ThrowIfCancellationRequested();
            var graph = new AssetBundleGraph(package.Catalog);
            var packages = new Dictionary<string, AssetBundleGraph> { { package.Name, graph } };
            if (imports != null)
                foreach (var other in imports) packages.Add(other.Name, new AssetBundleGraph(other.Catalog));

            // Resolve the whole graph before starting any network operations.
            var pending = new List<AssetBundleInfo>();
            var hashes = new HashSet<string>();
            foreach (var item in AssetBundleGraph.Closure(graph, requested, g => g,
                (_, name) => packages.TryGetValue(name, out var dependency) ? dependency : null))
            {
                cancellation.ThrowIfCancellationRequested();
                if (hashes.Add(item.Item2.Hash)) pending.Add(item.Item2);
            }
            foreach (var bundle in pending)
                await PrepareAsync(bundle, directory, cancellation).ConfigureAwait(false);
        }

        /// <summary>Ensure one bundle from a trusted catalog is present.</summary>
        public async Task PrepareAsync(AssetBundleInfo bundle, Uri directory, CancellationToken cancellation = default)
        {
            if (bundle == null) throw new ArgumentNullException(nameof(bundle));
            AssetMetadata.ValidateHash(bundle.Hash);
            if (bundle.Length <= 0) throw new InvalidDataException("Invalid catalog bundle length.");
            if (directory == null || !directory.IsAbsoluteUri || directory.Scheme != "https" && directory.Scheme != "http"
                || !directory.AbsolutePath.EndsWith("/", StringComparison.Ordinal))
                throw new ArgumentException("Expected an HTTP(S) directory.", nameof(directory));

            await download.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                var name = bundle.Hash + ".bundle";
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    using var local = OpenRead(name);
                    if (local.Length == bundle.Length) return;
                }
                catch (FileNotFoundException) { }
                HttpClient http;
                lock (gate)
                {
                    CheckOpen();
                    http = client ??= new HttpClient();
                }
                using var response = await http.GetAsync(new Uri(directory, name), HttpCompletionOption.ResponseHeadersRead,
                    cancellation).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var input = await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false);
                await Task.Run(() =>
                {
                    Publish(input, Prefix + name, bundle, cancellation);
                    return true;
                }).ConfigureAwait(false);
            }
            finally { download.Release(); }
        }

        private void Publish(Stream input, string path, AssetBundleInfo bundle, CancellationToken cancellation)
        {
            // Use a separate handle so host shutdown cannot close the store during a worker write.
            using var writer = IsolatedStorageFile.GetUserStoreForApplication();
            string temp = path + ".tmp";
            try
            {
                using (var output = writer.OpenFile(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var sha = new SHA256Managed())
                {
                    byte[] buffer = new byte[32768];
                    while (true)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        int count = input.Read(buffer, 0, buffer.Length);
                        if (count == 0) break;
                        if (count > bundle.Length - output.Position) throw new InvalidDataException("Bundle too large.");
                        sha.TransformBlock(buffer, 0, count, buffer, 0);
                        output.Write(buffer, 0, count);
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    if (output.Position != bundle.Length || AssetMetadata.FormatHash(sha.Hash) != bundle.Hash)
                        throw new InvalidDataException("Bundle checksum failed.");
                }
                lock (gate)
                {
                    CheckOpen();
                    cancellation.ThrowIfCancellationRequested();
                    if (writer.FileExists(path)) writer.DeleteFile(path);
                    writer.MoveFile(temp, path);
                }
            }
            finally { if (writer.FileExists(temp)) writer.DeleteFile(temp); }
        }

        private void CheckOpen()
        {
            if (disposed) throw new ObjectDisposedException(nameof(PhoneAssetStorage));
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                client?.Dispose();
                store?.Dispose();
            }
        }
    }
}
