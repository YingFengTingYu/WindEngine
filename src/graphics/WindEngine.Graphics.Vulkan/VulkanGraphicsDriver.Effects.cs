using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Vulkan;

public unsafe sealed partial class VulkanGraphicsDriver
{
    private sealed record EffectDescriptors(ulong Set, ulong Pipeline, (uint Slot, bool Uniform)[] Bindings, bool HasUniform);
    private readonly Dictionary<RenderEffectProgram, EffectDescriptors> descriptorLayouts = new();

    private void CollectEffectPrograms()
    {
        if (!RenderDevice.Programs.TakeRetired()) return;
        RenderEffectPrograms.Collect(screenRenderEffectPipelines, static k => k.Program, Retire);
        RenderEffectPrograms.Collect(targetRenderEffectPipelines, static k => k.Program, Retire);
        RenderEffectPrograms.Collect(multisampleEffectPipelines, static k => k.Program, Retire);
        RenderEffectPrograms.Collect(descriptorLayouts, static k => k, layout =>
        {
            if (layout != null) DeferGpuRelease(() => DestroyEffectLayout(layout));
        });

        void Retire(RenderEffectPipelineSet set) => DeferGpuRelease(() => DestroyEffectPipelines(set));
    }

    private void DestroyEffectPipelines(RenderEffectPipelineSet set)
    {
        if (set.Triangles != 0) vk.VkDestroyPipeline(device, set.Triangles, null);
        if (set.Lines != 0) vk.VkDestroyPipeline(device, set.Lines, null);
    }

    private void DestroyEffectLayout(EffectDescriptors layout)
    {
        vk.VkDestroyPipelineLayout(device, layout.Pipeline, null);
        vk.VkDestroyDescriptorSetLayout(device, layout.Set, null);
    }

    private EffectDescriptors EffectLayout(RenderEffectPass pass)
    {
        if (descriptorLayouts.TryGetValue(pass.Program, out var cached)) return cached;
        Dictionary<uint, bool> resources = [];
        ReadBindings(pass.VertexShader.Data.Span, resources);
        ReadBindings(pass.PixelShader.Data.Span, resources);
        // Existing sprite textures already carry this descriptor set and dynamic uniform binding.
        if (resources.All(p => p.Key == (p.Value ? 1u : 0u)))
        {
            descriptorLayouts.Add(pass.Program, null);
            return null;
        }
        var slots = resources.OrderBy(p => p.Key).Select(p => (Slot: p.Key, Uniform: p.Value)).ToArray();
        if (slots.Count(p => p.Uniform) > 1) throw new NotSupportedException("WindFX supports one packed uniform block.");
        VkDescriptorSetLayoutBinding* bindings = stackalloc VkDescriptorSetLayoutBinding[slots.Length];
        for (int i = 0; i < slots.Length; i++)
            bindings[i] = new() { Binding = slots[i].Slot, DescriptorCount = 1, StageFlags = VkShaderStageFlags.AllGraphics,
                DescriptorType = slots[i].Uniform ? VkDescriptorType.UniformBufferDynamic : VkDescriptorType.CombinedImageSampler };
        VkDescriptorSetLayoutCreateInfo setInfo = new() { SType = VkStructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = (uint)slots.Length, PBindings = bindings };
        ulong set = 0, pipeline = 0;
        VulkanNative.Check(vk.VkCreateDescriptorSetLayout(device, &setInfo, null, &set), "vkCreateDescriptorSetLayout(effect)");
        try
        {
            VkPipelineLayoutCreateInfo info = new() { SType = VkStructureType.PipelineLayoutCreateInfo, SetLayoutCount = 1, PSetLayouts = &set };
            VulkanNative.Check(vk.VkCreatePipelineLayout(device, &info, null, &pipeline), "vkCreatePipelineLayout(effect)");
            var result = new EffectDescriptors(set, pipeline, slots, slots.Any(p => p.Uniform));
            descriptorLayouts.Add(pass.Program, result);
            return result;
        }
        catch
        {
            if (pipeline != 0) vk.VkDestroyPipelineLayout(device, pipeline, null);
            vk.VkDestroyDescriptorSetLayout(device, set, null);
            throw;
        }
    }

    private static void ReadBindings(ReadOnlySpan<byte> bytecode, Dictionary<uint, bool> result)
    {
        // SPIR-V OpDecorate supplies binding numbers, OpVariable supplies storage class.
        var words = MemoryMarshal.Cast<byte, uint>(bytecode);
        Dictionary<uint, uint> bindings = [], groups = [], variables = [];
        for (int i = 5; i < words.Length;)
        {
            int length = (int)(BclCompat.ReadAt(words, i) >> 16), opcode = (int)(BclCompat.ReadAt(words, i) & 65535);
            if (length == 0 || length > words.Length - i) throw new InvalidDataException("Malformed SPIR-V instruction.");
            if (opcode == 71 && length >= 4)
            {
                if (BclCompat.ReadAt(words, i + 2) == 33) bindings[BclCompat.ReadAt(words, i + 1)] = BclCompat.ReadAt(words, i + 3);
                if (BclCompat.ReadAt(words, i + 2) == 34) groups[BclCompat.ReadAt(words, i + 1)] = BclCompat.ReadAt(words, i + 3);
            }
            if (opcode == 59 && length >= 4) variables[BclCompat.ReadAt(words, i + 2)] = BclCompat.ReadAt(words, i + 3);
            i += length;
        }
        foreach (var (id, slot) in bindings)
        {
            if (groups.GetValueOrDefault(id) != 0 || !variables.TryGetValue(id, out uint storage) || (storage != 0 && storage != 2))
                throw new NotSupportedException("WindFX supports combined textures and uniforms in descriptor set zero.");
            bool uniform = storage == 2;
            if ((!uniform && slot >= 16) || (result.TryGetValue(slot, out bool other) && other != uniform))
                throw new NotSupportedException("Incompatible WindFX descriptor binding.");
            result[slot] = uniform;
        }
    }

    private ulong AllocateEffectSet(EffectDescriptors layout, Image[] textures, VulkanTexture primary)
    {
        ulong setLayout = layout.Set, set = 0;
        VkDescriptorSetAllocateInfo info = new() { SType = VkStructureType.DescriptorSetAllocateInfo, DescriptorPool = descriptorPool,
            DescriptorSetCount = 1, PSetLayouts = &setLayout };
        var bindings = layout.Bindings;
        VkWriteDescriptorSet* writes = stackalloc VkWriteDescriptorSet[bindings.Length];
        VkDescriptorImageInfo* images = stackalloc VkDescriptorImageInfo[bindings.Length];
        VkDescriptorBufferInfo uniform = new() { Buffer = renderEffectConstantBuffer.Buffer, Range = RenderEffectConstantBufferStride };
        VulkanNative.Check(vk.VkAllocateDescriptorSets(device, &info, &set), "vkAllocateDescriptorSets(effect)");
        commandTexturesToRelease.Add(new(set, 0, 0, 0, 0));
        for (int i = 0; i < bindings.Length; i++)
        {
            var (slot, isUniform) = bindings[i];
            writes[i] = new() { SType = VkStructureType.WriteDescriptorSet, DstSet = set, DstBinding = slot, DescriptorCount = 1,
                DescriptorType = isUniform ? VkDescriptorType.UniformBufferDynamic : VkDescriptorType.CombinedImageSampler };
            if (isUniform) writes[i].PBufferInfo = &uniform;
            else
            {
                var resource = slot < textures.Length && textures[slot] != null ? GetTexture(textures[slot]) : slot == 0 ? primary : GetWhitePixelImage().Texture;
                images[i] = new() { ImageView = resource.ImageView, Sampler = sampler, ImageLayout = VkImageLayout.ShaderReadOnlyOptimal };
                writes[i].PImageInfo = &images[i];
            }
        }
        vk.VkUpdateDescriptorSets(device, (uint)bindings.Length, writes, 0, null);
        return set;
    }

    private void PrepareEffectSample(VulkanTexture texture)
    {
        if (texture.Owner != this || texture.IsDisposed) throw new ArgumentException("Invalid Vulkan effect texture.");
        for (int i = 0; !currentContext.IsScreen && i < currentContext.TargetCount; i++)
            if (texture.Image == GetTexture(currentContext.GetTarget(i)).Image) throw new InvalidOperationException("Cannot sample a Vulkan render attachment.");
        EnsureTextureShaderRead(texture);
    }
}
