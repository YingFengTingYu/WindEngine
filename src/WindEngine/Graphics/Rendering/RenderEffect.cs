using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Rendering
{
    public sealed class RenderEffectDefinition : IDisposable
    {
        internal event Action Disposing;
        public bool IsDisposed { get; private set; }

        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            Disposing?.Invoke();
            Disposing = null;
            IsDisposed = true;
            Data = default;
            WindFx = null;
        }

        public ReadOnlyMemory<byte> Data { get; private set; }
        public string SourceFileName { get; private set; } = string.Empty;
        public string DataFormat { get; private set; } = string.Empty;
        public WindFxDocument? WindFx { get; private set; }
        public string? LastError { get; private set; }

        public bool LoadFromMemory(ReadOnlyMemory<byte> data, string? sourceFileName = null, string dataFormat = "windfx")
        {
            BclCompat.ThrowIfDisposed(IsDisposed, this);
            if (!WindFxDocument.TryRead(data, out WindFxDocument document, out string error))
            {
                LastError = error;
                return false;
            }

            // A successful reload invalidates compiled passes. A failed parse keeps the old effect usable.
            if (WindFx != null) Disposing?.Invoke();
            Data = data;
            SourceFileName = sourceFileName ?? string.Empty;
            DataFormat = NormalizeFormat(dataFormat);
            WindFx = document;
            LastError = null;
            return true;
        }

        private static string NormalizeFormat(string format)
        {
            return (format ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
        }
    }

    public readonly struct RenderEffectRunHandle
    {
        internal RenderEffectRunHandle(RenderEffect owner, RenderTargetBinding context, int generation)
        {
            Owner = owner;
            Context = context;
            Generation = generation;
        }

        internal RenderEffect Owner { get; }
        internal int Generation { get; }
        public RenderTargetBinding Context { get; }
    }

#if !ILBACKPORT
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
#else
    [InlineArray(Capacity)]
#endif
    public struct RenderEffectParameterSnapshot
    {
        public const int Capacity = 64;
#if !ILBACKPORT
        private float element0, element1, element2, element3, element4, element5, element6, element7;
        private float element8, element9, element10, element11, element12, element13, element14, element15;
        private float element16, element17, element18, element19, element20, element21, element22, element23;
        private float element24, element25, element26, element27, element28, element29, element30, element31;
        private float element32, element33, element34, element35, element36, element37, element38, element39;
        private float element40, element41, element42, element43, element44, element45, element46, element47;
        private float element48, element49, element50, element51, element52, element53, element54, element55;
        private float element56, element57, element58, element59, element60, element61, element62, element63;
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public Span<float> AsSpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref element0, Capacity);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public readonly ReadOnlySpan<float> AsReadOnlySpan() => global::System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in element0), Capacity);
        [global::System.Diagnostics.CodeAnalysis.UnscopedRef]
        public ref float this[int index] => ref AsSpan()[index];
#else
        private float element;
#endif
        internal RenderEffectParameterSnapshot(ReadOnlySpan<float> source)
        {
            if (source.Length > Capacity)
            {
                throw new ArgumentException($"Render-effect parameter snapshots support at most {Capacity} float constants.", nameof(source));
            }

            this = default;
#if !ILBACKPORT
            source.CopyTo(AsSpan());
#else
            source.CopyTo(this);
#endif
        }
    }

    internal static class RenderEffectParameterLayout
    {
        public static int GetPackedConstantCount(IReadOnlyList<WindFxParameter> definitions)
        {
            int offset = 0;
            foreach (WindFxParameter definition in definitions)
            {
                int componentCount = GetComponentCount(definition.Type);
                if (componentCount == 0)
                {
                    continue;
                }

                int registerOffset = offset & 3;
                if (componentCount > 4 || registerOffset + componentCount > 4)
                {
                    offset = (offset + 3) & ~3;
                }

                offset += componentCount;
            }

            return (offset + 3) & ~3;
        }

        public static int GetComponentCount(WindFxParameterType type)
        {
            return type switch
            {
                WindFxParameterType.Float or WindFxParameterType.Int => 1,
                WindFxParameterType.Vector2 => 2,
                WindFxParameterType.Vector3 => 3,
                WindFxParameterType.Vector4 => 4,
                WindFxParameterType.Matrix4x4 => 16,
                _ => 0
            };
        }
    }

    public sealed class RenderEffectParameterBlock
    {
        private readonly Dictionary<string, ParameterBinding> bindings = new(StringComparer.Ordinal);
        private readonly Dictionary<string, float[]> values = new(StringComparer.Ordinal);
        private readonly float[] constants;
        private readonly List<int> integerSlots;
        private readonly int[] integers;
        internal IReadOnlyList<WindFxParameter> Definitions { get; }
        internal Dictionary<string, Image> Textures { get; private set; }
        internal ulong Version { get; private set; }

        internal void SetTexture(string name, Image image)
        {
            Image previous = null;
            Textures?.TryGetValue(name, out previous);
            if (ReferenceEquals(previous, image)) return;
            Dictionary<string, Image> next = Textures == null ? new(StringComparer.Ordinal) : new(Textures, StringComparer.Ordinal);
            if (image == null) next.Remove(name);
            else next[name] = image;
            Textures = next.Count == 0 ? null : next;
            Version++;
        }
        internal RenderEffectParameterBlock(IReadOnlyList<WindFxParameter> definitions, bool nativeIntegers = false)
        {
            Definitions = definitions;
            int offset = 0;
            foreach (WindFxParameter definition in definitions)
            {
                int componentCount = RenderEffectParameterLayout.GetComponentCount(definition.Type);
                if (componentCount == 0)
                {
                    continue;
                }

                int registerOffset = offset & 3;
                if (componentCount > 4 || registerOffset + componentCount > 4)
                {
                    offset = (offset + 3) & ~3;
                }

                this.bindings[definition.Name] = new ParameterBinding(offset, componentCount, definition.Type == WindFxParameterType.Int);
                if (nativeIntegers && definition.Type == WindFxParameterType.Int)
                    (integerSlots ??= []).Add(offset);
                offset += componentCount;
            }

            int constantCount = RenderEffectParameterLayout.GetPackedConstantCount(definitions);
            if (constantCount > RenderEffectParameterSnapshot.Capacity)
            {
                throw new InvalidDataException($"Render effect declares {constantCount} float constants; the maximum is " + $"{RenderEffectParameterSnapshot.Capacity}.");
            }

            this.constants = new float[constantCount];
            if (integerSlots != null) integers = new int[constantCount];
            foreach (WindFxParameter definition in definitions)
            {
                if (definition.DefaultValue.Length > 0)
                {
                    SetParameter(definition.Name, definition.DefaultValue);
                }
            }
        }

        public IReadOnlyDictionary<string, float[]> Values => this.values;
        public ReadOnlyMemory<float> Constants => this.constants;
        internal int ConstantCount => this.constants.Length;

        internal void SetParameter(string name, ReadOnlySpan<float> source)
            => Store(name, source, null);

        // Keep the public numeric view for float-register targets without rounding
        // native integers through float (even 16777217 cannot survive that conversion).
        internal void SetInt(string name, int value)
        {
            // CLR 2 lacks the modern ReadOnlySpan(ref T) constructor.
            Span<float> scalar = stackalloc float[1];
            scalar[0] = value;
            Store(name, scalar, value);
        }

        private void Store(string name, ReadOnlySpan<float> source, int? exact)
        {
            int paddedLength = (source.Length + 3) & ~3;
            if (!this.values.TryGetValue(name, out float[] destination) || destination.Length != paddedLength)
            {
                destination = new float[paddedLength];
                this.values[name] = destination;
            }

            source.CopyTo(destination);
            destination.AsSpan(source.Length).Clear();
            if (!this.bindings.TryGetValue(name, out ParameterBinding binding))
            {
                return;
            }

            // Compare the packed shader input, including zero-filled tails and exact native integers.
            if (integers != null && binding.Integer)
            {
                float numeric = source.IsEmpty ? 0 : source[0];
                constants[binding.Offset] = numeric;
                int value = exact ?? (int)numeric;
                if (integers[binding.Offset] != value)
                {
                    integers[binding.Offset] = value;
                    Version++;
                }
                return;
            }

            Span<float> packed = constants.AsSpan(binding.Offset, binding.ComponentCount);
            bool changed = false;
            for (int i = 0; i < packed.Length; i++)
            {
                float value = i < source.Length ? source[i] : 0;
                if (IntegerBits(packed[i]) == IntegerBits(value)) continue;
                packed[i] = value;
                changed = true;
            }
            if (changed) Version++;
        }

        // Write directly to the caller. Returning the 64-float inline array by value
        // faults in Mono AOT on the arm64 iOS simulator.
        internal void CreateSnapshot(out RenderEffectParameterSnapshot snapshot)
        {
            snapshot = new RenderEffectParameterSnapshot(this.constants);
            // Preserve numeric values in the public block and encode the integer bits only for upload.
            if (integerSlots != null)
                foreach (int slot in integerSlots)
                    snapshot[slot] = new IntegerConstant { Value = integers[slot] }.Bits;
        }

        // The CLR 2 backport does not have BitConverter.Int32BitsToSingle.
        [StructLayout(LayoutKind.Explicit)]
        private struct IntegerConstant
        {
            [FieldOffset(0)] public int Value;
            [FieldOffset(0)] public float Bits;
        }

        internal static int IntegerBits(float bits) => new IntegerConstant { Bits = bits }.Value;

        private readonly record struct ParameterBinding(int Offset, int ComponentCount, bool Integer);
    }

    public abstract class RenderEffect : IDisposable
    {
        public abstract RenderDevice Device { get; }
        public abstract RenderEffectDefinition Definition { get; }

        public virtual void SetTexture(string parameterName, Image? image) => throw new NotSupportedException("This effect cannot bind textures.");
        public abstract void SetParameter(string parameterName, ReadOnlySpan<float> values);
        public void SetFloat(string parameterName, float value)
        {
            SetParameter(parameterName, [value]);
        }

        public virtual void SetInt(string parameterName, int value)
        {
            SetParameter(parameterName, [value]);
        }

        public void SetVector2(string parameterName, float x, float y)
        {
            SetParameter(parameterName, [x, y]);
        }

        public void SetVector3(string parameterName, float x, float y, float z)
        {
            SetParameter(parameterName, [x, y, z]);
        }

        public void SetVector4(string parameterName, float x, float y, float z, float w)
        {
            SetParameter(parameterName, [x, y, z, w]);
        }

        public void SetColor(string parameterName, Color color)
        {
            SetParameter(parameterName, [color.Red / 255f, color.Green / 255f, color.Blue / 255f, color.Alpha / 255f]);
        }

        public void SetVector3(string parameterName, ReadOnlySpan<float> value)
        {
            if (value.Length < 3)
            {
                throw new ArgumentException("A three-component vector is required.", nameof(value));
            }

            SetParameter(parameterName, [BclCompat.ReadAt(value,0), BclCompat.ReadAt(value,1), BclCompat.ReadAt(value,2), 1f]);
        }

        public void SetVector4(string parameterName, ReadOnlySpan<float> value)
        {
            if (value.Length < 4)
            {
                throw new ArgumentException("A four-component vector is required.", nameof(value));
            }

            SetParameter(parameterName, value[..4]);
        }

        public virtual void SetMatrix(string parameterName, ReadOnlySpan<float> value)
        {
            if (value.Length < 16)
            {
                throw new ArgumentException("A 4x4 matrix is required.", nameof(value));
            }

            SetParameter(parameterName, value[..16]);
        }

        public void SetMatrix(string parameterName, float m11, float m12, float m13, float m14, float m21, float m22, float m23, float m24, float m31, float m32, float m33, float m34, float m41, float m42, float m43, float m44)
        {
            SetParameter(parameterName, [m11, m12, m13, m14, m21, m22, m23, m24, m31, m32, m33, m34, m41, m42, m43, m44]);
        }

        public abstract int GetParameterBySemantic(uint semantic, Span<float> destination);
        /// <summary>Whether the current technique (including a resolved fallback) has compatible passes on this device.</summary>
        public virtual bool IsSupported => !string.IsNullOrEmpty(GetCurrentTechniqueName());

        /// <summary>Checks the named technique itself, without following fallbacks or changing state.</summary>
        public virtual bool IsTechniqueSupported(string name)
            => IsSupported && string.Equals(GetCurrentTechniqueName(), name, StringComparison.OrdinalIgnoreCase);

        /// <summary>Reports which technique would be selected, including fallbacks, without changing the active technique.</summary>
        public virtual bool TryResolveTechnique(string name, out string actual)
        {
            actual = IsTechniqueSupported(name) ? name : string.Empty;
            return actual.Length != 0;
        }

        public abstract void SetCurrentTechnique(string name, bool checkValid = true);
        public abstract string GetCurrentTechniqueName();
        public int Begin(out RenderEffectRunHandle runHandle)
        {
            return Begin(out runHandle, Device.CurrentTargets);
        }

        public abstract int Begin(out RenderEffectRunHandle runHandle, RenderTargetBinding renderContext);
        public abstract void BeginPass(RenderEffectRunHandle runHandle, int pass);
        public abstract void EndPass(RenderEffectRunHandle runHandle, int pass);
        public abstract void End(RenderEffectRunHandle runHandle);
        public abstract bool PassUsesVertexShader(int pass);
        public abstract bool PassUsesPixelShader(int pass);
        public abstract void Dispose();
    }

    public sealed class RenderEffectAutoState : IDisposable
    {
        private RenderEffect effect;
        private RenderEffectRunHandle runHandle;
        private int passCount;
        private int currentPass;
        private bool disposed;
        public RenderEffectAutoState(DrawingContext? graphics = null, RenderEffect? effect = null, int defaultPassCount = 1)
        {
            Start(graphics, effect, defaultPassCount);
        }

        /// <summary>Number of passes in the current run, after resolving technique fallbacks.</summary>
        public int PassCount => passCount;
        public bool IsDone => this.currentPass >= this.passCount;
        public bool PassUsesVertexShader => this.effect?.PassUsesVertexShader(this.currentPass) == true;
        public bool PassUsesPixelShader => this.effect?.PassUsesPixelShader(this.currentPass) == true;

        public void Reset(DrawingContext? graphics = null, RenderEffect? newEffect = null, int defaultPassCount = 1)
        {
            ThrowIfDisposed();
            Finish();
            Start(graphics, newEffect, defaultPassCount);
        }

        public bool NextPass()
        {
            ThrowIfDisposed();
            if (this.effect != null && this.currentPass < this.passCount)
            {
                this.effect.EndPass(this.runHandle, this.currentPass);
            }

            this.currentPass++;
            if (this.effect != null && this.currentPass < this.passCount)
            {
                BeginCurrentPass();
            }

            return !IsDone;
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            Finish();
            this.disposed = true;
        }

        private void Start(DrawingContext graphics, RenderEffect newEffect, int defaultPassCount)
        {
            if (defaultPassCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(defaultPassCount));
            }

            this.effect = newEffect;
            this.currentPass = 0;
            if (this.effect == null)
            {
                this.passCount = defaultPassCount;
                return;
            }

            try
            {
                passCount = graphics == null ? effect.Begin(out runHandle) : effect.Begin(out runHandle, graphics.Targets);
            }
            catch
            {
                effect = null;
                throw;
            }
            if (passCount > 0) BeginCurrentPass();
        }

        private void BeginCurrentPass()
        {
            try { effect.BeginPass(runHandle, currentPass); }
            catch (Exception error)
            {
                // BeginPass unwinds the device state. Release the run too, even if construction failed.
                currentPass = passCount;
                throw DisposalBatch.Preserve(error, Finish);
            }
        }

        private void Finish()
        {
            var running = effect;
            effect = null;
            if (running == null) return;
            try
            {
                if (currentPass < passCount) running.EndPass(runHandle, currentPass);
            }
            finally
            {
                running.End(runHandle);
                runHandle = default;
                passCount = currentPass = 0;
            }
        }

        private void ThrowIfDisposed()
        {
            BclCompat.ThrowIfDisposed(this.disposed, this);
        }
    }

    public abstract class RenderEffectPass : IDisposable
    {
        internal const int DefaultTextureSlotCount = 16;
        private readonly int textureSlotCount;

        protected RenderEffectPass(WindFxPass definition, WindFxShader? vertexShader, WindFxShader? pixelShader)
            : this(definition, vertexShader, pixelShader, DefaultTextureSlotCount) { }

        protected RenderEffectPass(WindFxPass definition, WindFxShader? vertexShader, WindFxShader? pixelShader, int textureSlotCount)
        {
            Definition = definition;
            VertexShader = vertexShader;
            PixelShader = pixelShader;
            this.textureSlotCount = textureSlotCount;
        }

        internal RenderEffectProgram Program { get; private set; }

        internal bool Prepare(RenderDevice device, IReadOnlyList<WindFxParameter> layout)
        {
            if (VertexShader == null || PixelShader == null || Program != null) return true;
            Program = device.Programs.Acquire(VertexShader, PixelShader, layout);
            bool ready = false;
            try { return ready = device.PrepareRenderEffectProgram(this); }
            finally
            {
                if (!ready)
                {
                    device.Programs.Release(Program);
                    Program = null;
                }
            }
        }

        public WindFxPass Definition { get; }
        public WindFxShader? VertexShader { get; }
        public WindFxShader? PixelShader { get; private set; }

        // Only during initial preparation, before a texture layout or commands exist.
        // A retry must share the actual replacement program and its sampler metadata.
        internal void RetryPixelShader(RenderDevice device, WindFxShader replacement)
        {
            var previous = Program;
            Program = device.Programs.Acquire(VertexShader, replacement, previous.Layout);
            PixelShader = replacement;
            device.Programs.Release(previous);
        }
        internal virtual bool UsesVertexShader => VertexShader != null;
        internal virtual bool UsesPixelShader => PixelShader != null;
        public abstract bool IsValid { get; }
        private bool texturesInitialized;
        private Dictionary<string, Image> textureParameters;
        internal IReadOnlyDictionary<string, Image> NamedTextures => textureParameters;
        internal Image[] TextureSlots { get; private set; } = [];
        private void UpdateTextures(RenderEffectParameterBlock parameters)
        {
            if (texturesInitialized && ReferenceEquals(textureParameters, parameters.Textures)) return;
            Image[] slots = [];
            if (PixelShader != null)
            {
                foreach (WindFxShaderParameter binding in PixelShader.Parameters)
                {
                    if (binding.Type != WindFxParameterType.Texture) continue;
                    if (binding.Binding < 0 || binding.Binding >= textureSlotCount || binding.Space != 0)
                    {
                        // Older effects describe their implicit draw texture without a register.
                        if (parameters.Textures?.ContainsKey(binding.Name) == true)
                            throw new NotSupportedException($"Texture '{binding.Name}' needs a fragment slot in space zero.");
                        continue;
                    }
                    if (binding.Binding >= slots.Length) Array.Resize(ref slots, binding.Binding + 1);
                    parameters.Textures?.TryGetValue(binding.Name, out slots[binding.Binding]);
                }
            }
            texturesInitialized = true;
            TextureSlots = slots;
            textureParameters = parameters.Textures;
        }

        internal void Begin(RenderDevice device, RenderTargetBinding context, RenderEffectParameterBlock parameters)
        {
            UpdateTextures(parameters);
            ParameterConstantCount = parameters.ConstantCount;
            OnBegin(device, context, parameters);
        }

        public int ParameterConstantCount { get; private set; }

        internal void UpdateParameters(RenderEffectParameterBlock parameters)
        {
            UpdateTextures(parameters);
            OnUpdateParameters(parameters);
        }

        internal void End(RenderDevice device, RenderTargetBinding context)
        {
            OnEnd(device, context);
        }

        protected abstract void OnBegin(RenderDevice device, RenderTargetBinding context, RenderEffectParameterBlock parameters);
        protected virtual void OnUpdateParameters(RenderEffectParameterBlock parameters)
        {
        }

        protected virtual void OnEnd(RenderDevice device, RenderTargetBinding context)
        {
        }

        public virtual void Dispose()
        {
        }
    }

    internal sealed class WindFxRenderEffect : RenderEffect
    {
        private readonly RenderDevice device;
        private readonly RenderEffectDefinition definition;
        private readonly List<CompiledTechnique> techniques = [];
        private readonly RenderEffectParameterBlock parameters;
        private CompiledTechnique currentTechnique;
        private CompiledTechnique runningTechnique;
        private CompiledTechnique SelectedTechnique => activeRunGeneration != 0 ? runningTechnique : currentTechnique;
        private RenderEffectPass activePass;
        private int activeRunGeneration;
        private int nextRunGeneration;
        private bool passActive;
        private bool disposed;
        public WindFxRenderEffect(RenderDevice device, RenderEffectDefinition definition)
        {
            this.device = device ?? throw new ArgumentNullException(nameof(device));
            this.definition = definition ?? throw new ArgumentNullException(nameof(definition));
            if (definition.WindFx == null)
            {
                throw new InvalidOperationException("The render effect definition has not been loaded.");
            }

            this.parameters = new RenderEffectParameterBlock(definition.WindFx.Parameters, device.UsesNativeIntegerConstants);
            foreach (WindFxTechnique technique in definition.WindFx.Techniques)
            {
                List<RenderEffectPass> passes = [];
                bool isValid = true;
                foreach (WindFxPass pass in technique.Passes)
                {
                    RenderEffectPass compiledPass = device.CompileRenderEffectPass(definition, technique, pass);
                    passes.Add(compiledPass);
                    isValid &= compiledPass.IsValid;
                }

                this.techniques.Add(new CompiledTechnique(technique, passes, isValid));
            }

            SetCurrentTechnique("Default");
            definition.Disposing += Dispose;
        }

        public override RenderDevice Device => this.device;
        public override RenderEffectDefinition Definition => this.definition;

        public override void SetTexture(string parameterName, Image? image)
        {
            ThrowIfDisposed();
            BclCompat.ThrowIfNullOrWhiteSpace(parameterName);
            if (image != null) BclCompat.ThrowIfDisposed(image.IsDisposed, image);
            if (!HasTextureParameter(parameterName))
                throw new ArgumentException($"No compiled fragment texture named '{parameterName}'.", nameof(parameterName));
            this.parameters.SetTexture(parameterName, image);
            this.activePass?.UpdateParameters(this.parameters);
        }

        private bool HasTextureParameter(string name)
        {
            // Avoid allocating capturing predicates for each binding, including repeated writes.
            var declared = definition.WindFx.Parameters;
            for (int i = 0; i < declared.Count; i++)
                if (declared[i].Type == WindFxParameterType.Texture && declared[i].Name == name) return true;

            foreach (var technique in techniques)
            {
                for (int i = 0; i < technique.Passes.Count; i++)
                {
                    var reflected = technique.Passes[i].PixelShader?.Parameters;
                    if (reflected == null) continue;
                    for (int j = 0; j < reflected.Count; j++)
                        if (reflected[j].Type == WindFxParameterType.Texture && reflected[j].Name == name) return true;
                }
            }
            return false;
        }

        public override void SetInt(string parameterName, int value)
        {
            ThrowIfDisposed();
            BclCompat.ThrowIfNullOrWhiteSpace(parameterName);
            parameters.SetInt(parameterName, value);
            activePass?.UpdateParameters(parameters);
        }

        public override void SetParameter(string parameterName, ReadOnlySpan<float> values)
        {
            ThrowIfDisposed();
            BclCompat.ThrowIfNullOrWhiteSpace(parameterName);
            this.parameters.SetParameter(parameterName, values);
            this.activePass?.UpdateParameters(this.parameters);
        }

        public override int GetParameterBySemantic(uint semantic, Span<float> destination)
        {
            return this.device.GetRenderEffectParameterBySemantic(semantic, destination);
        }

        public override void SetCurrentTechnique(string name, bool checkValid = true)
        {
            ThrowIfDisposed();
            if (this.activeRunGeneration != 0)
            {
                throw new InvalidOperationException("The technique cannot change while the effect is running.");
            }

            if (this.currentTechnique != null && this.currentTechnique.IsValid && string.Equals(this.currentTechnique.Definition.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            this.currentTechnique = checkValid ? ResolveTechnique(name) : FindTechnique(name);
        }

        public override bool IsSupported
        {
            get { ThrowIfDisposed(); return SelectedTechnique?.IsValid == true; }
        }

        public override bool IsTechniqueSupported(string name)
        {
            ThrowIfDisposed();
            return FindTechnique(name)?.IsValid == true;
        }

        public override bool TryResolveTechnique(string name, out string actual)
        {
            ThrowIfDisposed();
            var resolved = ResolveTechnique(name);
            actual = resolved?.Definition.Name ?? string.Empty;
            return resolved != null;
        }

        private CompiledTechnique ResolveTechnique(string name)
        {
            // A valid chain cannot visit more techniques than the document contains.
            // Bounding the walk also handles cycles without allocating a visited set.
            for (int remaining = techniques.Count; remaining > 0 && !string.IsNullOrWhiteSpace(name); remaining--)
            {
                var technique = FindTechnique(name);
                if (technique == null || technique.IsValid) return technique;
                name = technique.Definition.Fallback;
            }
            return null;
        }

        public override string GetCurrentTechniqueName()
        {
            return SelectedTechnique?.Definition.Name ?? string.Empty;
        }

        public override int Begin(out RenderEffectRunHandle runHandle, RenderTargetBinding renderContext)
        {
            ThrowIfDisposed();
            if (this.activeRunGeneration != 0)
            {
                throw new InvalidOperationException("The render effect is already running.");
            }

            this.device.BindTargets(renderContext);
            renderContext = this.device.CurrentTargets;
            runningTechnique = PrepareTechnique();

            int generation = unchecked(++this.nextRunGeneration);
            if (generation == 0)
            {
                generation = unchecked(++this.nextRunGeneration);
            }

            runHandle = new RenderEffectRunHandle(this, renderContext, generation);
            this.activeRunGeneration = generation;
            return runningTechnique?.Passes.Count ?? 1;
        }

        private CompiledTechnique PrepareTechnique()
        {
            // Choose the complete technique before publishing a pass count. Permanent
            // program failures and target-specific pipeline failures have different scope.
            var candidate = currentTechnique;
            for (int left = techniques.Count; left > 0 && candidate != null; left--)
            {
                if (!candidate.IsValid)
                    throw new NotSupportedException($"Unsupported technique '{candidate.Definition.Name}'.");
                if (!candidate.Prepared && !candidate.Prepare(device, parameters.Definitions))
                {
                    var next = ResolveTechnique(candidate.Definition.Fallback);
                    if (ReferenceEquals(currentTechnique, candidate)) currentTechnique = next;
                    candidate = next;
                    continue;
                }
                if (candidate.CanBind(device)) return candidate;
                candidate = ResolveTechnique(candidate.Definition.Fallback);
            }
            return null;
        }

        public override void BeginPass(RenderEffectRunHandle runHandle, int pass)
        {
            ValidateRunHandle(runHandle);
            if (this.passActive)
            {
                throw new InvalidOperationException("A render effect pass is already active.");
            }

            this.device.BindTargets(runHandle.Context);
            this.device.PushState();
            this.passActive = true;
            if (runningTechnique == null)
            {
                return;
            }

            if ((uint)pass >= (uint)runningTechnique.Passes.Count)
            {
                this.passActive = false;
                this.device.PopState();
                throw new ArgumentOutOfRangeException(nameof(pass));
            }

            this.activePass = runningTechnique.Passes[pass];
            try
            {
                this.activePass.Begin(this.device, runHandle.Context, this.parameters);
            }
            catch
            {
                this.activePass = null;
                this.passActive = false;
                this.device.PopState();
                throw;
            }
        }

        public override void EndPass(RenderEffectRunHandle runHandle, int pass)
        {
            ValidateRunHandle(runHandle);
            if (!this.passActive)
            {
                throw new InvalidOperationException("No render effect pass is active.");
            }

            try
            {
                this.device.BindTargets(runHandle.Context);
                this.activePass?.End(this.device, runHandle.Context);
            }
            finally
            {
                this.activePass = null;
                this.passActive = false;
                this.device.PopState();
            }
        }

        public override void End(RenderEffectRunHandle runHandle)
        {
            ValidateRunHandle(runHandle);
            if (this.passActive)
            {
                throw new InvalidOperationException("EndPass must be called before End.");
            }

            try { this.device.BindTargets(runHandle.Context); }
            finally
            {
                runningTechnique = null;
                this.activeRunGeneration = 0;
            }
        }

        public override bool PassUsesVertexShader(int pass)
        {
            return GetPass(pass)?.UsesVertexShader == true;
        }

        public override bool PassUsesPixelShader(int pass)
        {
            return GetPass(pass)?.UsesPixelShader == true;
        }

        public override void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            if (this.activeRunGeneration != 0)
            {
                throw new InvalidOperationException("A running render effect cannot be disposed.");
            }

            this.disposed = true;
            this.definition.Disposing -= Dispose;
            foreach (CompiledTechnique technique in this.techniques)
            {
                foreach (RenderEffectPass pass in technique.Passes)
                {
                    if (pass.Program != null) device.Programs.Release(pass.Program);
                    pass.Dispose();
                }
            }

            this.device.ReleaseRenderEffect(this.definition, this);
        }

        private CompiledTechnique FindTechnique(string name)
        {
            foreach (CompiledTechnique technique in this.techniques)
            {
                if (string.Equals(technique.Definition.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return technique;
                }
            }

            return null;
        }

        private RenderEffectPass GetPass(int pass)
        {
            if (SelectedTechnique == null || (uint)pass >= (uint)SelectedTechnique.Passes.Count)
            {
                return null;
            }

            return SelectedTechnique.Passes[pass];
        }

        private void ValidateRunHandle(RenderEffectRunHandle runHandle)
        {
            ThrowIfDisposed();
            if (!ReferenceEquals(runHandle.Owner, this) || runHandle.Generation == 0 || runHandle.Generation != this.activeRunGeneration)
            {
                throw new ArgumentException("The render effect run handle is not active.", nameof(runHandle));
            }
        }

        private void ThrowIfDisposed()
        {
            BclCompat.ThrowIfDisposed(this.disposed, this);
        }

        private sealed class CompiledTechnique(WindFxTechnique definition, IReadOnlyList<RenderEffectPass> passes, bool valid)
        {
            internal WindFxTechnique Definition { get; } = definition;
            internal IReadOnlyList<RenderEffectPass> Passes { get; } = passes;
            internal bool IsValid { get; private set; } = valid;
            internal bool Prepared { get; private set; }

            internal bool Prepare(RenderDevice device, IReadOnlyList<WindFxParameter> layout)
            {
                foreach (var pass in Passes)
                {
                    if (pass.Prepare(device, layout)) continue;
                    IsValid = false;
                    return false;
                }
                Prepared = true;
                return true;
            }

            internal bool CanBind(RenderDevice device)
            {
                if (string.IsNullOrEmpty(Definition.Fallback)) return true;
                for (int i = 0; i < Passes.Count; i++)
                    if (Passes[i].Program != null && !device.CanBindRenderEffectPass(Passes[i])) return false;
                return true;
            }
        }
    }
}
