using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.Vulkan;

public unsafe sealed partial class VulkanGraphicsDriver
{
    private const VkFormat SceneColorFormat = VkFormat.R8G8B8A8Unorm;
    private const VkSampleCountFlags SceneSamples = VkSampleCountFlags.Count4;
    private ulong multisampleRenderPass;
    private VkFormat multisampleDepthFormat;
    private PipelineSet multisamplePipelines;
    private MeshPass multisampleMeshPass;
    private readonly Dictionary<(RenderEffectProgram Program, DrawMode Mode, int Colors), RenderEffectPipelineSet> multisampleEffectPipelines = new();
    private bool IsMultisampleTarget => GetCurrentRenderTargetTexture()?.HasMultisample == true;

    DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height) =>
        this.host.IsRenderThread ? TryCreateMultisampleRenderTarget(width, height)
            : InvokeOnRenderThread(() => TryCreateMultisampleRenderTarget(width, height));

    private DeviceImage TryCreateMultisampleRenderTarget(int width, int height)
    {
        if (!SupportsAttachment(SceneColorFormat, VkImageUsageFlags.ColorAttachment, width, height)) return null;
        if (multisampleRenderPass == 0)
        {
            foreach (var format in new[] { VkFormat.D32Sfloat, VkFormat.X8D24UnormPack32, VkFormat.D16Unorm })
            {
                if (!SupportsAttachment(format, VkImageUsageFlags.DepthStencilAttachment, width, height)) continue;
                multisampleDepthFormat = format;
                break;
            }
            if (multisampleDepthFormat == VkFormat.Undefined) return null;
            var pass = CreateRenderPass(SceneColorFormat, VkAttachmentLoadOp.Load, VkImageLayout.ColorAttachmentOptimal,
                VkImageLayout.ColorAttachmentOptimal, multisampleDepthFormat, samples: SceneSamples);
            try { multisamplePipelines = CreatePipelines(pass, SceneSamples); }
            catch { this.vk.VkDestroyRenderPass(this.device, pass, null); throw; }
            multisampleRenderPass = pass;
        }
        if (!SupportsAttachment(multisampleDepthFormat, VkImageUsageFlags.DepthStencilAttachment, width, height)) return null;

        VulkanTexture target = CreateNativeTexture(width, height, true);
        try
        {
            target.MultisampleColor = CreateAttachment(SceneColorFormat, width, height, SceneSamples, VkImageAspectFlags.Color);
            target.MultisampleDepth = CreateAttachment(multisampleDepthFormat, width, height, SceneSamples, VkImageAspectFlags.Depth);
            ulong* views = stackalloc ulong[3] { target.MultisampleColor.ImageView, target.MultisampleDepth.ImageView, target.ImageView };
            target.MultisampleColor = target.MultisampleColor with { Framebuffer = CreateFramebuffer(multisampleRenderPass, views, 3, width, height) };
            return new VulkanDeviceImage(this, target);
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    private bool SupportsAttachment(VkFormat format, VkImageUsageFlags usage, int width, int height)
    {
        VkImageFormatProperties properties;
        return this.vk.VkGetPhysicalDeviceImageFormatProperties(physicalDevice, format, VkImageType.Image2D,
            VkImageTiling.Optimal, usage, 0, &properties) == VkResult.Success &&
            (properties.SampleCounts & SceneSamples) != 0 && properties.MaxExtent.Width >= width && properties.MaxExtent.Height >= height;
    }

    private void BeginMultisamplePass(VulkanTexture target, ulong pass = 0)
    {
        if (!target.MultisampleAttachmentsInitialized)
        {
            RecordImageBarrier(target.MultisampleColor.Image, VkImageLayout.Undefined, VkImageLayout.ColorAttachmentOptimal);
            RecordImageBarrier(target.MultisampleDepth.Image, VkImageLayout.Undefined, VkImageLayout.DepthStencilAttachmentOptimal, aspect: VkImageAspectFlags.Depth);
            target.MultisampleAttachmentsInitialized = true;
        }
        BeginRenderPass(pass == 0 ? multisampleRenderPass : pass, target.MultisampleColor.Framebuffer, target.Width, target.Height, target, 0);
    }
}
