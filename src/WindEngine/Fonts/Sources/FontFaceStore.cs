using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WindEngine.Fonts.OpenType;
using WindEngine.Resources;

namespace WindEngine.Fonts.Sources
{
    // Copied faces own their buffers. A resident face borrows one generation of the pool.
    internal sealed class FontFaceStore(object syncRoot, int paletteIndex, Action<HashSet<FontFace>> invalidate) : IDisposable
    {
        private object SyncRoot => syncRoot;
        private readonly Dictionary<FontSourceKey, FontFace> faces = new(16);
        private readonly HashSet<NativeResidentBuffer> residentSources = new();
        private bool disposed;
        internal int Count { get { lock (SyncRoot) return faces.Count; } }
        internal long FontByteCount { get; private set; }

        public FontFace LoadFace(ReadOnlySpan<byte> bytes, int faceIndex = 0, float[] location = null,
            TrueTypePhantomPoints[] phantoms = null, bool cff2Outlines = false)
        {
            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                Span<byte> hash = stackalloc byte[32];
                SHA256.HashData(bytes, hash);
                FontContentKey key = new(bytes.Length, BinaryPrimitives.ReadUInt64LittleEndian(hash), BinaryPrimitives.ReadUInt64LittleEndian(hash[8..]), BinaryPrimitives.ReadUInt64LittleEndian(hash[16..]), BinaryPrimitives.ReadUInt64LittleEndian(hash[24..]));
                string anchors = phantoms == null ? null : Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(phantoms.AsSpan())));
                FontSourceKey sourceKey = new(key, null, faceIndex,
                    location == null ? null : Convert.ToHexString(MemoryMarshal.AsBytes(location.AsSpan())), anchors, cff2Outlines);
                if (!this.faces.TryGetValue(sourceKey, out FontFace face))
                {
                    face = new FontFace(bytes, faceIndex, location, paletteIndex, phantoms, cff2Outlines);
                    this.faces.Add(sourceKey, face);
                    FontByteCount += bytes.Length;
                }

                return face;
            }
        }

        public FontFace LoadResidentFace(ReadOnlyMemory<byte> memory, int faceIndex = 0)
        {
            if (!NativeResidentBuffer.TryGetOwner(memory, out NativeResidentBuffer owner, out int start, out int length, out int generation))
            {
                return LoadFace(memory.Span, faceIndex);
            }

            lock (SyncRoot)
            {
                ObjectDisposedException.ThrowIf(this.disposed, this);
                lock (owner.SyncRoot)
                {
                    owner.EnsureGeneration(generation);
                    ReadOnlySpan<byte> bytes = memory.Span;
                    Span<byte> hash = stackalloc byte[32];
                    SHA256.HashData(bytes, hash);
                    FontContentKey content = new(length, BinaryPrimitives.ReadUInt64LittleEndian(hash), BinaryPrimitives.ReadUInt64LittleEndian(hash[8..]), BinaryPrimitives.ReadUInt64LittleEndian(hash[16..]), BinaryPrimitives.ReadUInt64LittleEndian(hash[24..]));
                    FontSourceKey key = new(content, owner, faceIndex, Generation: generation);
                    if (!this.faces.TryGetValue(key, out FontFace face))
                    {
                        face = new FontFace(owner, start, length, faceIndex, paletteIndex);
                        this.faces.Add(key, face);
                        if (!this.faces.Keys.Any(existing => existing != key && existing.Content == content && existing.Owner == owner && existing.Generation == generation))
                        {
                            FontByteCount += length;
                        }

                        if (this.residentSources.Add(owner))
                        {
                            owner.Invalidated += InvalidateResidentSource;
                        }
                    }

                    return face;
                }
            }
        }

        private void InvalidateResidentSource(NativeResidentBuffer owner)
        {
            HashSet<FontFace> retired = new();
            lock (SyncRoot)
            {
                if (disposed) return;
                foreach (var (key, face) in faces.ToArray())
                {
                    // A new generation may already have been loaded by another callback.
                    if (key.Owner != owner || !face.IsDisposed) continue;
                    retired.Add(face);
                    face.Dispose();
                    faces.Remove(key);
                    if (!faces.Keys.Any(other => other.Content == key.Content && other.Owner == owner && other.Generation == key.Generation))
                        FontByteCount -= face.ByteLength;
                }
                if (!faces.Keys.Any(key => key.Owner == owner))
                {
                    owner.Invalidated -= InvalidateResidentSource;
                    residentSources.Remove(owner);
                }
            }
            if (retired.Count != 0) invalidate(retired);
        }

        public void Dispose()
        {
            lock (SyncRoot)
            {
                if (disposed) return;
                disposed = true;
                foreach (var owner in residentSources) owner.Invalidated -= InvalidateResidentSource;
                residentSources.Clear();
                foreach (var face in faces.Values) face.Dispose();
                faces.Clear();
                FontByteCount = 0;
            }
        }

        private readonly record struct FontSourceKey(FontContentKey Content, NativeResidentBuffer Owner, int FaceIndex,
            string Location = null, string Anchors = null, bool Cff2Outlines = false, int Generation = 0);
        private readonly record struct FontContentKey(int Length, ulong A, ulong B, ulong C, ulong D);
    }
}
