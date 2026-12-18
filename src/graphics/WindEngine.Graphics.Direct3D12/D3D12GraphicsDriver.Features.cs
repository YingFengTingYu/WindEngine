using WindEngine.Graphics.Direct3D12.Bindings;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.Direct3D12;

public unsafe sealed partial class D3D12GraphicsDriver
{
    private GraphicsDeviceCapabilities capabilities;
    GraphicsDeviceCapabilities IGraphicsDeviceFeatureSource.DeviceCapabilities => capabilities;
    internal D3DFeatureLevel HardwareFeatureLevel { get; private set; }
    internal D3DFeatureLevel EffectiveFeatureLevel { get; private set; }
    internal string SelectedFeatureLevel => EffectiveFeatureLevel.Display();
    internal string MaximumFeatureLevel => HardwareFeatureLevel.Display();
    internal uint ShaderModel { get; private set; }

    // D3D12_FEATURE_DATA_FEATURE_LEVELS has pointer-sized alignment on x64.
    private struct FeatureLevels
    {
        internal uint Count;
        internal D3DFeatureLevel* Requested;
        internal D3DFeatureLevel Maximum;
    }

    private D3DFeatureLevel QueryMaximum(ReadOnlySpan<D3DFeatureLevel> levels)
    {
        const uint featureLevels = 2;
        fixed (D3DFeatureLevel* candidates = levels)
        {
            FeatureLevels query = new() { Requested = candidates, Count = (uint)levels.Length };
            while (true)
            {
                int hr = device.CheckDeviceFeature(featureLevels, &query, (uint)sizeof(FeatureLevels));
                if (hr != unchecked((int)0x80070057) || query.Count == 1)
                {
                    Check(hr);
                    return query.Maximum;
                }
                // An older runtime can reject a newer feature-level enum.
                query.Requested++;
                query.Count--;
            }
        }
    }

    private void DetectFeatures(D3DFeatureLevel[] requested)
    {
        const uint options5 = 27, options7 = 32;
        // D3D12CreateDevice sets a minimum. Query the device with both the complete
        // and the user-requested lists, without masking independent optional features.
        ReadOnlySpan<D3DFeatureLevel> all =
        [
            D3DFeatureLevel.Level122, D3DFeatureLevel.Level121, D3DFeatureLevel.Level120,
            D3DFeatureLevel.Level111, D3DFeatureLevel.Level110
        ];
        HardwareFeatureLevel = QueryMaximum(all);
        EffectiveFeatureLevel = requested.Length == all.Length ? HardwareFeatureLevel : QueryMaximum(requested);
        if (EffectiveFeatureLevel < requested[^1] || EffectiveFeatureLevel > requested[0])
            throw new NotSupportedException("D3D12 reports no feature level in the requested range.");
        ShaderModel = QueryShaderModel();
        GraphicsFeature supported = GraphicsFeature.GeometryShader | GraphicsFeature.Tessellation | GraphicsFeature.ComputeShader;
        uint* values = stackalloc uint[3];
        if (device.CheckDeviceFeature(options5, values, 3 * sizeof(uint)) >= 0 && values[2] != 0)
            supported |= GraphicsFeature.RayTracing;
        if (device.CheckDeviceFeature(options7, values, 2 * sizeof(uint)) >= 0 && values[0] != 0)
            supported |= GraphicsFeature.MeshShader;
        capabilities = new(supported, GraphicsDeviceCapabilities.Direct3DQueries);
        Debug.Log(DebugType.Info, $"[D3D12] Maximum FL {HardwareFeatureLevel.Display()}, effective FL {EffectiveFeatureLevel.Display()}, SM {ShaderModel >> 4}.{ShaderModel & 15}, features {supported}.");
    }

    private uint QueryShaderModel()
    {
        const uint shaderModel = 7;
        uint ceiling = 0x69;
        string configured = Environment.GetEnvironmentVariable("WINDENGINE_D3D12_MAX_SHADER_MODEL");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            string model = configured.Trim().Replace('_', '.');
            if (model == "5.1") return 0x51;
            if (model.Length != 3 || !model.StartsWith("6.", StringComparison.Ordinal) || model[2] is < '0' or > '9')
                throw new InvalidOperationException("WINDENGINE_D3D12_MAX_SHADER_MODEL must be 5.1 or 6.0 through 6.9.");
            ceiling = (uint)(0x60 + model[2] - '0');
        }
        // Older runtimes reject unknown models. All D3D12 devices can consume SM5 DXBC.
        for (uint model = ceiling; model >= 0x60; model--)
        {
            uint highest = model;
            if (device.CheckDeviceFeature(shaderModel, &highest, sizeof(uint)) >= 0 && highest >= 0x51)
                return highest;
        }
        return 0x51;
    }
}
