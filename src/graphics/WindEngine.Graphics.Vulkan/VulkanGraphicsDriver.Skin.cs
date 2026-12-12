using System.Numerics;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Vulkan;

public unsafe sealed partial class VulkanGraphicsDriver
{
    private ulong UploadSkinPalette(ReadOnlySpan<Matrix4x4> palette, out uint dynamicOffset)
    {
        if (IsScreenTarget) AcquireSwapchainImage();
        EnsureSkinLayout();
        var bytes = MemoryMarshal.AsBytes(palette);
        // Each recorded draw owns its byte range until the frame fence signals. The descriptor
        // has a fixed range, but the next draw may follow the last joint actually referenced.
        var frame = ReserveUpload(bytes.Length, 256, out int start, SkinPaletteBytes);
        bytes.CopyTo(new Span<byte>(frame.UploadData + start, bytes.Length));
        FlushUpload(frame);
        if (frame.SkinDescriptor == 0)
        {
            ulong layout = skinDescriptorLayout, set = 0;
            VkDescriptorSetAllocateInfo allocation = new()
            {
                SType = VkStructureType.DescriptorSetAllocateInfo, DescriptorPool = descriptorPool,
                DescriptorSetCount = 1, PSetLayouts = &layout
            };
            VulkanNative.Check(vk.VkAllocateDescriptorSets(device, &allocation, &set), "vkAllocateDescriptorSets(skin palette)");
            VkDescriptorBufferInfo buffer = new() { Buffer = frame.Upload.Buffer, Range = SkinPaletteBytes };
            VkWriteDescriptorSet write = new()
            {
                SType = VkStructureType.WriteDescriptorSet, DstSet = set, DstBinding = 0, DescriptorCount = 1,
                DescriptorType = VkDescriptorType.UniformBufferDynamic, PBufferInfo = &buffer
            };
            vk.VkUpdateDescriptorSets(device, 1, &write, 0, null);
            frame.SkinDescriptor = set;
        }
        dynamicOffset = checked((uint)start);
        return frame.SkinDescriptor;
    }

    private void EnsureSkinLayout()
    {
        if (skinPipelineLayout != 0) return;
        VkDescriptorSetLayoutBinding binding = new()
        {
            Binding = 0, DescriptorType = VkDescriptorType.UniformBufferDynamic, DescriptorCount = 1, StageFlags = VkShaderStageFlags.Vertex
        };
        VkDescriptorSetLayoutCreateInfo descriptor = new()
        {
            SType = VkStructureType.DescriptorSetLayoutCreateInfo, BindingCount = 1, PBindings = &binding
        };
        ulong paletteLayout = 0;
        VulkanNative.Check(vk.VkCreateDescriptorSetLayout(device, &descriptor, null, &paletteLayout), "vkCreateDescriptorSetLayout(skin palette)");
        try
        {
            ulong* sets = stackalloc ulong[2] { descriptorSetLayout, paletteLayout };
            VkPushConstantRange range = new() { StageFlags = MeshStages, Size = (uint)sizeof(MeshConstants) };
            VkPipelineLayoutCreateInfo info = new()
            {
                SType = VkStructureType.PipelineLayoutCreateInfo, SetLayoutCount = 2, PSetLayouts = sets,
                PushConstantRangeCount = 1, PPushConstantRanges = &range
            };
            ulong layout = 0;
            VulkanNative.Check(vk.VkCreatePipelineLayout(device, &info, null, &layout), "vkCreatePipelineLayout(skinned mesh)");
            skinDescriptorLayout = paletteLayout;
            skinPipelineLayout = layout;
        }
        catch
        {
            vk.VkDestroyDescriptorSetLayout(device, paletteLayout, null);
            throw;
        }
    }

    private ulong GetMeshVariant(ref MeshPass pass, bool skinned, bool instanced, bool blended)
    {
        int variant = instanced ? 2 : skinned ? 1 : 0;
        if (blended && pass.Blended == null) pass = pass with { Blended = new ulong[3] };
        ulong existing = blended ? pass.Blended[variant] : instanced ? pass.InstancePipeline : skinned ? pass.SkinPipeline : pass.Pipeline;
        if (existing != 0) return existing;
        ulong vertex = 0, fragment = 0;
        try
        {
            vertex = CreateShaderModule(ReadShaderResource(instanced ? "InstancedMesh.vert.spv" : skinned ? "SkinnedMesh.vert.spv" : "Mesh.vert.spv"));
            fragment = CreateShaderModule(ReadShaderResource("Mesh.frag.spv"));
            ulong pipeline = CreateGraphicsPipeline(pass.Pass, vertex, fragment, VkPrimitiveTopology.TriangleList, mesh: true, skinned: skinned, effectLayout: skinned || instanced ? skinPipelineLayout : meshPipelineLayout, blendedMesh: blended,
                samples: IsMultisampleTarget ? VkSampleCountFlags.Count4 : VkSampleCountFlags.Count1);
            if (blended) pass.Blended[variant] = pipeline;
            else pass = instanced ? pass with { InstancePipeline = pipeline } : pass with { SkinPipeline = pipeline };
            return pipeline;
        }
        finally
        {
            if (vertex != 0) vk.VkDestroyShaderModule(device, vertex, null);
            if (fragment != 0) vk.VkDestroyShaderModule(device, fragment, null);
        }
    }
}
