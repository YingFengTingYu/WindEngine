using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Graphics.Vulkan
{
    internal sealed unsafe partial class VulkanNative
    {
        public const uint ApiVersion10 = 1u << 22;
        public const uint QueueFamilyIgnored = uint.MaxValue;
        public const uint SubpassExternal = uint.MaxValue;
        public const ulong WholeSize = ulong.MaxValue;
        private readonly Func<nint, string, nint> instanceProcAddress;
        private PfnVkGetInstanceProcAddr vkGetDeviceProcAddr;
        public PfnVkCreateInstance VkCreateInstance;
        public PfnVkDestroyInstance VkDestroyInstance;
        public PfnVkEnumerateInstanceExtensionProperties VkEnumerateInstanceExtensionProperties;
        public PfnVkEnumeratePhysicalDevices VkEnumeratePhysicalDevices;
        public PfnVkGetPhysicalDeviceQueueFamilyProperties VkGetPhysicalDeviceQueueFamilyProperties;
        public PfnVkGetPhysicalDeviceMemoryProperties VkGetPhysicalDeviceMemoryProperties;
        public PfnVkGetPhysicalDeviceFormatProperties VkGetPhysicalDeviceFormatProperties;
        public PfnVkGetPhysicalDeviceImageFormatProperties VkGetPhysicalDeviceImageFormatProperties;
        public PfnVkGetPhysicalDeviceFeatures VkGetPhysicalDeviceFeatures;
        public PfnVkGetPhysicalDeviceProperties VkGetPhysicalDeviceProperties;
        public PfnVkEnumerateDeviceExtensionProperties VkEnumerateDeviceExtensionProperties;
        public PfnVkCreateDevice VkCreateDevice;
        public PfnVkDestroySurfaceKHR VkDestroySurfaceKHR;
        public PfnVkGetPhysicalDeviceSurfaceSupportKHR VkGetPhysicalDeviceSurfaceSupportKHR;
        public PfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR VkGetPhysicalDeviceSurfaceCapabilitiesKHR;
        public PfnVkGetPhysicalDeviceSurfaceFormatsKHR VkGetPhysicalDeviceSurfaceFormatsKHR;
        public PfnVkGetPhysicalDeviceSurfacePresentModesKHR VkGetPhysicalDeviceSurfacePresentModesKHR;
        public PfnVkDestroyDevice VkDestroyDevice;
        public PfnVkGetDeviceQueue VkGetDeviceQueue;
        public PfnVkDeviceWaitIdle VkDeviceWaitIdle;
        public PfnVkQueueWaitIdle VkQueueWaitIdle;
        public PfnVkCreateSwapchainKHR VkCreateSwapchainKHR;
        public PfnVkDestroySwapchainKHR VkDestroySwapchainKHR;
        public PfnVkGetSwapchainImagesKHR VkGetSwapchainImagesKHR;
        public PfnVkAcquireNextImageKHR VkAcquireNextImageKHR;
        public PfnVkQueuePresentKHR VkQueuePresentKHR;
        public PfnVkCreateCommandPool VkCreateCommandPool;
        public PfnVkDestroyCommandPool VkDestroyCommandPool;
        public PfnVkResetCommandPool VkResetCommandPool;
        public PfnVkAllocateCommandBuffers VkAllocateCommandBuffers;
        public PfnVkBeginCommandBuffer VkBeginCommandBuffer;
        public PfnVkEndCommandBuffer VkEndCommandBuffer;
        public PfnVkQueueSubmit VkQueueSubmit;
        public PfnVkCreateFence VkCreateFence;
        public PfnVkDestroyFence VkDestroyFence;
        public PfnVkWaitForFences VkWaitForFences;
        public PfnVkResetFences VkResetFences;
        public PfnVkCreateSemaphore VkCreateSemaphore;
        public PfnVkDestroySemaphore VkDestroySemaphore;
        public PfnVkCreateBuffer VkCreateBuffer;
        public PfnVkDestroyBuffer VkDestroyBuffer;
        public PfnVkGetBufferMemoryRequirements VkGetBufferMemoryRequirements;
        public PfnVkCreateImage VkCreateImage;
        public PfnVkDestroyImage VkDestroyImage;
        public PfnVkGetImageMemoryRequirements VkGetImageMemoryRequirements;
        public PfnVkAllocateMemory VkAllocateMemory;
        public PfnVkFreeMemory VkFreeMemory;
        public PfnVkBindBufferMemory VkBindBufferMemory;
        public PfnVkBindImageMemory VkBindImageMemory;
        public PfnVkMapMemory VkMapMemory;
        public PfnVkUnmapMemory VkUnmapMemory;
        public PfnVkFlushMappedMemoryRanges VkFlushMappedMemoryRanges;
        public PfnVkInvalidateMappedMemoryRanges VkInvalidateMappedMemoryRanges;
        public PfnVkCreateImageView VkCreateImageView;
        public PfnVkDestroyImageView VkDestroyImageView;
        public PfnVkCreateSampler VkCreateSampler;
        public PfnVkDestroySampler VkDestroySampler;
        public PfnVkCreateDescriptorSetLayout VkCreateDescriptorSetLayout;
        public PfnVkDestroyDescriptorSetLayout VkDestroyDescriptorSetLayout;
        public PfnVkCreateDescriptorPool VkCreateDescriptorPool;
        public PfnVkDestroyDescriptorPool VkDestroyDescriptorPool;
        public PfnVkAllocateDescriptorSets VkAllocateDescriptorSets;
        public PfnVkFreeDescriptorSets VkFreeDescriptorSets;
        public PfnVkUpdateDescriptorSets VkUpdateDescriptorSets;
        public PfnVkCreateRenderPass VkCreateRenderPass;
        public PfnVkDestroyRenderPass VkDestroyRenderPass;
        public PfnVkCreateFramebuffer VkCreateFramebuffer;
        public PfnVkDestroyFramebuffer VkDestroyFramebuffer;
        public PfnVkCreateShaderModule VkCreateShaderModule;
        public PfnVkDestroyShaderModule VkDestroyShaderModule;
        public PfnVkCreatePipelineLayout VkCreatePipelineLayout;
        public PfnVkDestroyPipelineLayout VkDestroyPipelineLayout;
        public PfnVkCreateGraphicsPipelines VkCreateGraphicsPipelines;
        public PfnVkDestroyPipeline VkDestroyPipeline;
        public PfnVkCmdPipelineBarrier VkCmdPipelineBarrier;
        public PfnVkCreateComputePipelines VkCreateComputePipelines;
        public PfnVkCmdDispatch VkCmdDispatch;
        public PfnVkCmdCopyBuffer VkCmdCopyBuffer;
        public PfnVkCmdCopyBufferToImage VkCmdCopyBufferToImage;
        public PfnVkCmdCopyImageToBuffer VkCmdCopyImageToBuffer;
        public PfnVkCmdBeginRenderPass VkCmdBeginRenderPass;
        public PfnVkCmdEndRenderPass VkCmdEndRenderPass;
        public PfnVkCmdClearAttachments VkCmdClearAttachments;
        public PfnVkCmdSetViewport VkCmdSetViewport;
        public PfnVkCmdSetScissor VkCmdSetScissor;
        public PfnVkCmdBindPipeline VkCmdBindPipeline;
        public PfnVkCmdBindDescriptorSets VkCmdBindDescriptorSets;
        public PfnVkCmdBindVertexBuffers VkCmdBindVertexBuffers;
        public PfnVkCmdBindIndexBuffer VkCmdBindIndexBuffer;
        public PfnVkCmdPushConstants VkCmdPushConstants;
        public PfnVkCmdDraw VkCmdDraw;
        public PfnVkCmdDrawIndexed VkCmdDrawIndexed;
        public VulkanNative(Func<nint, string, nint> getInstanceProcAddress)
        {
            this.instanceProcAddress = getInstanceProcAddress ?? throw new ArgumentNullException(nameof(getInstanceProcAddress));
            this.VkEnumerateInstanceExtensionProperties = BindPfnVkEnumerateInstanceExtensionProperties(RequireInstanceProcAddress(0, "vkEnumerateInstanceExtensionProperties"));
            this.VkCreateInstance = BindPfnVkCreateInstance(RequireInstanceProcAddress(0, "vkCreateInstance"));
        }

        internal static Func<nint, string, nint> ResolveLoader(nint loaderHandle)
        {
            if (loaderHandle == IntPtr.Zero)
                throw new ArgumentException("A valid Vulkan loader handle is required.", nameof(loaderHandle));
            var getProcAddress = BindPfnVkGetInstanceProcAddr(VulkanLoaderExports.Get(loaderHandle, "vkGetInstanceProcAddr"));
            return (instance, name) => GetProcAddress(getProcAddress, instance, name);
        }

        public void LoadInstance(nint instance)
        {
            // Resolve destruction first so a missing subsequent entry can unwind the instance.
            this.VkDestroyInstance = BindPfnVkDestroyInstance(RequireInstanceProcAddress(instance, "vkDestroyInstance"));
            this.vkGetDeviceProcAddr = BindPfnVkGetInstanceProcAddr(RequireInstanceProcAddress(instance, "vkGetDeviceProcAddr"));
            this.VkEnumeratePhysicalDevices = BindPfnVkEnumeratePhysicalDevices(RequireInstanceProcAddress(instance, "vkEnumeratePhysicalDevices"));
            this.VkGetPhysicalDeviceQueueFamilyProperties = BindPfnVkGetPhysicalDeviceQueueFamilyProperties(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceQueueFamilyProperties"));
            this.VkGetPhysicalDeviceMemoryProperties = BindPfnVkGetPhysicalDeviceMemoryProperties(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceMemoryProperties"));
            this.VkGetPhysicalDeviceFormatProperties = BindPfnVkGetPhysicalDeviceFormatProperties(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceFormatProperties"));
            this.VkGetPhysicalDeviceImageFormatProperties = BindPfnVkGetPhysicalDeviceImageFormatProperties(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceImageFormatProperties"));
            this.VkGetPhysicalDeviceFeatures = BindPfnVkGetPhysicalDeviceFeatures(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceFeatures"));
            this.VkGetPhysicalDeviceProperties = BindPfnVkGetPhysicalDeviceProperties(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceProperties"));
            this.VkEnumerateDeviceExtensionProperties = BindPfnVkEnumerateDeviceExtensionProperties(RequireInstanceProcAddress(instance, "vkEnumerateDeviceExtensionProperties"));
            this.VkCreateDevice = BindPfnVkCreateDevice(RequireInstanceProcAddress(instance, "vkCreateDevice"));
            this.VkDestroySurfaceKHR = BindPfnVkDestroySurfaceKHR(RequireInstanceProcAddress(instance, "vkDestroySurfaceKHR"));
            this.VkGetPhysicalDeviceSurfaceSupportKHR = BindPfnVkGetPhysicalDeviceSurfaceSupportKHR(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceSurfaceSupportKHR"));
            this.VkGetPhysicalDeviceSurfaceCapabilitiesKHR = BindPfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceSurfaceCapabilitiesKHR"));
            this.VkGetPhysicalDeviceSurfaceFormatsKHR = BindPfnVkGetPhysicalDeviceSurfaceFormatsKHR(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceSurfaceFormatsKHR"));
            this.VkGetPhysicalDeviceSurfacePresentModesKHR = BindPfnVkGetPhysicalDeviceSurfacePresentModesKHR(RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceSurfacePresentModesKHR"));
        }

        public void LoadDevice(nint device)
        {
            this.VkDestroyDevice = BindPfnVkDestroyDevice(RequireDeviceProcAddress(device, "vkDestroyDevice"));
            this.VkGetDeviceQueue = BindPfnVkGetDeviceQueue(RequireDeviceProcAddress(device, "vkGetDeviceQueue"));
            this.VkDeviceWaitIdle = BindPfnVkDeviceWaitIdle(RequireDeviceProcAddress(device, "vkDeviceWaitIdle"));
            this.VkQueueWaitIdle = BindPfnVkQueueWaitIdle(RequireDeviceProcAddress(device, "vkQueueWaitIdle"));
            this.VkCreateSwapchainKHR = BindPfnVkCreateSwapchainKHR(RequireDeviceProcAddress(device, "vkCreateSwapchainKHR"));
            this.VkDestroySwapchainKHR = BindPfnVkDestroySwapchainKHR(RequireDeviceProcAddress(device, "vkDestroySwapchainKHR"));
            this.VkGetSwapchainImagesKHR = BindPfnVkGetSwapchainImagesKHR(RequireDeviceProcAddress(device, "vkGetSwapchainImagesKHR"));
            this.VkAcquireNextImageKHR = BindPfnVkAcquireNextImageKHR(RequireDeviceProcAddress(device, "vkAcquireNextImageKHR"));
            this.VkQueuePresentKHR = BindPfnVkQueuePresentKHR(RequireDeviceProcAddress(device, "vkQueuePresentKHR"));
            this.VkCreateCommandPool = BindPfnVkCreateCommandPool(RequireDeviceProcAddress(device, "vkCreateCommandPool"));
            this.VkDestroyCommandPool = BindPfnVkDestroyCommandPool(RequireDeviceProcAddress(device, "vkDestroyCommandPool"));
            this.VkResetCommandPool = BindPfnVkResetCommandPool(RequireDeviceProcAddress(device, "vkResetCommandPool"));
            this.VkAllocateCommandBuffers = BindPfnVkAllocateCommandBuffers(RequireDeviceProcAddress(device, "vkAllocateCommandBuffers"));
            this.VkBeginCommandBuffer = BindPfnVkBeginCommandBuffer(RequireDeviceProcAddress(device, "vkBeginCommandBuffer"));
            this.VkEndCommandBuffer = BindPfnVkEndCommandBuffer(RequireDeviceProcAddress(device, "vkEndCommandBuffer"));
            this.VkQueueSubmit = BindPfnVkQueueSubmit(RequireDeviceProcAddress(device, "vkQueueSubmit"));
            this.VkCreateFence = BindPfnVkCreateFence(RequireDeviceProcAddress(device, "vkCreateFence"));
            this.VkDestroyFence = BindPfnVkDestroyFence(RequireDeviceProcAddress(device, "vkDestroyFence"));
            this.VkWaitForFences = BindPfnVkWaitForFences(RequireDeviceProcAddress(device, "vkWaitForFences"));
            this.VkResetFences = BindPfnVkResetFences(RequireDeviceProcAddress(device, "vkResetFences"));
            this.VkCreateSemaphore = BindPfnVkCreateSemaphore(RequireDeviceProcAddress(device, "vkCreateSemaphore"));
            this.VkDestroySemaphore = BindPfnVkDestroySemaphore(RequireDeviceProcAddress(device, "vkDestroySemaphore"));
            this.VkCreateBuffer = BindPfnVkCreateBuffer(RequireDeviceProcAddress(device, "vkCreateBuffer"));
            this.VkDestroyBuffer = BindPfnVkDestroyBuffer(RequireDeviceProcAddress(device, "vkDestroyBuffer"));
            this.VkGetBufferMemoryRequirements = BindPfnVkGetBufferMemoryRequirements(RequireDeviceProcAddress(device, "vkGetBufferMemoryRequirements"));
            this.VkCreateImage = BindPfnVkCreateImage(RequireDeviceProcAddress(device, "vkCreateImage"));
            this.VkDestroyImage = BindPfnVkDestroyImage(RequireDeviceProcAddress(device, "vkDestroyImage"));
            this.VkGetImageMemoryRequirements = BindPfnVkGetImageMemoryRequirements(RequireDeviceProcAddress(device, "vkGetImageMemoryRequirements"));
            this.VkAllocateMemory = BindPfnVkAllocateMemory(RequireDeviceProcAddress(device, "vkAllocateMemory"));
            this.VkFreeMemory = BindPfnVkFreeMemory(RequireDeviceProcAddress(device, "vkFreeMemory"));
            this.VkBindBufferMemory = BindPfnVkBindBufferMemory(RequireDeviceProcAddress(device, "vkBindBufferMemory"));
            this.VkBindImageMemory = BindPfnVkBindImageMemory(RequireDeviceProcAddress(device, "vkBindImageMemory"));
            this.VkMapMemory = BindPfnVkMapMemory(RequireDeviceProcAddress(device, "vkMapMemory"));
            this.VkUnmapMemory = BindPfnVkUnmapMemory(RequireDeviceProcAddress(device, "vkUnmapMemory"));
            this.VkFlushMappedMemoryRanges = BindPfnVkFlushMappedMemoryRanges(RequireDeviceProcAddress(device, "vkFlushMappedMemoryRanges"));
            this.VkInvalidateMappedMemoryRanges = BindPfnVkInvalidateMappedMemoryRanges(RequireDeviceProcAddress(device, "vkInvalidateMappedMemoryRanges"));
            this.VkCreateImageView = BindPfnVkCreateImageView(RequireDeviceProcAddress(device, "vkCreateImageView"));
            this.VkDestroyImageView = BindPfnVkDestroyImageView(RequireDeviceProcAddress(device, "vkDestroyImageView"));
            this.VkCreateSampler = BindPfnVkCreateSampler(RequireDeviceProcAddress(device, "vkCreateSampler"));
            this.VkDestroySampler = BindPfnVkDestroySampler(RequireDeviceProcAddress(device, "vkDestroySampler"));
            this.VkCreateDescriptorSetLayout = BindPfnVkCreateDescriptorSetLayout(RequireDeviceProcAddress(device, "vkCreateDescriptorSetLayout"));
            this.VkDestroyDescriptorSetLayout = BindPfnVkDestroyDescriptorSetLayout(RequireDeviceProcAddress(device, "vkDestroyDescriptorSetLayout"));
            this.VkCreateDescriptorPool = BindPfnVkCreateDescriptorPool(RequireDeviceProcAddress(device, "vkCreateDescriptorPool"));
            this.VkDestroyDescriptorPool = BindPfnVkDestroyDescriptorPool(RequireDeviceProcAddress(device, "vkDestroyDescriptorPool"));
            this.VkAllocateDescriptorSets = BindPfnVkAllocateDescriptorSets(RequireDeviceProcAddress(device, "vkAllocateDescriptorSets"));
            this.VkFreeDescriptorSets = BindPfnVkFreeDescriptorSets(RequireDeviceProcAddress(device, "vkFreeDescriptorSets"));
            this.VkUpdateDescriptorSets = BindPfnVkUpdateDescriptorSets(RequireDeviceProcAddress(device, "vkUpdateDescriptorSets"));
            this.VkCreateRenderPass = BindPfnVkCreateRenderPass(RequireDeviceProcAddress(device, "vkCreateRenderPass"));
            this.VkDestroyRenderPass = BindPfnVkDestroyRenderPass(RequireDeviceProcAddress(device, "vkDestroyRenderPass"));
            this.VkCreateFramebuffer = BindPfnVkCreateFramebuffer(RequireDeviceProcAddress(device, "vkCreateFramebuffer"));
            this.VkDestroyFramebuffer = BindPfnVkDestroyFramebuffer(RequireDeviceProcAddress(device, "vkDestroyFramebuffer"));
            this.VkCreateShaderModule = BindPfnVkCreateShaderModule(RequireDeviceProcAddress(device, "vkCreateShaderModule"));
            this.VkDestroyShaderModule = BindPfnVkDestroyShaderModule(RequireDeviceProcAddress(device, "vkDestroyShaderModule"));
            this.VkCreatePipelineLayout = BindPfnVkCreatePipelineLayout(RequireDeviceProcAddress(device, "vkCreatePipelineLayout"));
            this.VkDestroyPipelineLayout = BindPfnVkDestroyPipelineLayout(RequireDeviceProcAddress(device, "vkDestroyPipelineLayout"));
            this.VkCreateGraphicsPipelines = BindPfnVkCreateGraphicsPipelines(RequireDeviceProcAddress(device, "vkCreateGraphicsPipelines"));
            this.VkDestroyPipeline = BindPfnVkDestroyPipeline(RequireDeviceProcAddress(device, "vkDestroyPipeline"));
            this.VkCmdPipelineBarrier = BindPfnVkCmdPipelineBarrier(RequireDeviceProcAddress(device, "vkCmdPipelineBarrier"));
            this.VkCreateComputePipelines = BindPfnVkCreateComputePipelines(RequireDeviceProcAddress(device, "vkCreateComputePipelines"));
            this.VkCmdDispatch = BindPfnVkCmdDispatch(RequireDeviceProcAddress(device, "vkCmdDispatch"));
            this.VkCmdCopyBuffer = BindPfnVkCmdCopyBuffer(RequireDeviceProcAddress(device, "vkCmdCopyBuffer"));
            this.VkCmdCopyBufferToImage = BindPfnVkCmdCopyBufferToImage(RequireDeviceProcAddress(device, "vkCmdCopyBufferToImage"));
            this.VkCmdCopyImageToBuffer = BindPfnVkCmdCopyImageToBuffer(RequireDeviceProcAddress(device, "vkCmdCopyImageToBuffer"));
            this.VkCmdBeginRenderPass = BindPfnVkCmdBeginRenderPass(RequireDeviceProcAddress(device, "vkCmdBeginRenderPass"));
            this.VkCmdEndRenderPass = BindPfnVkCmdEndRenderPass(RequireDeviceProcAddress(device, "vkCmdEndRenderPass"));
            this.VkCmdClearAttachments = BindPfnVkCmdClearAttachments(RequireDeviceProcAddress(device, "vkCmdClearAttachments"));
            this.VkCmdSetViewport = BindPfnVkCmdSetViewport(RequireDeviceProcAddress(device, "vkCmdSetViewport"));
            this.VkCmdSetScissor = BindPfnVkCmdSetScissor(RequireDeviceProcAddress(device, "vkCmdSetScissor"));
            this.VkCmdBindPipeline = BindPfnVkCmdBindPipeline(RequireDeviceProcAddress(device, "vkCmdBindPipeline"));
            this.VkCmdBindDescriptorSets = BindPfnVkCmdBindDescriptorSets(RequireDeviceProcAddress(device, "vkCmdBindDescriptorSets"));
            this.VkCmdBindVertexBuffers = BindPfnVkCmdBindVertexBuffers(RequireDeviceProcAddress(device, "vkCmdBindVertexBuffers"));
            this.VkCmdBindIndexBuffer = BindPfnVkCmdBindIndexBuffer(RequireDeviceProcAddress(device, "vkCmdBindIndexBuffer"));
            this.VkCmdPushConstants = BindPfnVkCmdPushConstants(RequireDeviceProcAddress(device, "vkCmdPushConstants"));
            this.VkCmdDraw = BindPfnVkCmdDraw(RequireDeviceProcAddress(device, "vkCmdDraw"));
            this.VkCmdDrawIndexed = BindPfnVkCmdDrawIndexed(RequireDeviceProcAddress(device, "vkCmdDrawIndexed"));
        }

        public nint GetInstanceProcAddress(nint instance, string name)
        {
            return this.instanceProcAddress(instance, name);
        }

        private nint RequireInstanceProcAddress(nint instance, string name)
        {
            nint address = GetInstanceProcAddress(instance, name);
            return address != 0 ? address : throw new EntryPointNotFoundException(name);
        }

        private nint RequireDeviceProcAddress(nint device, string name)
        {
            nint address = GetProcAddress(this.vkGetDeviceProcAddr, device, name);
            return address != 0 ? address : throw new EntryPointNotFoundException(name);
        }

        private static nint GetProcAddress(PfnVkGetInstanceProcAddr getProcAddress, nint dispatchHandle, string name)
        {
            byte[] utf8Name = Encoding.UTF8.GetBytes(name + '\0');
            fixed (byte* namePointer = utf8Name)
            {
                return getProcAddress(dispatchHandle, namePointer);
            }
        }

        public static void Check(VkResult result, string operation)
        {
            if (result != VkResult.Success)
            {
                throw new GraphicsDeviceException($"{operation} failed with Vulkan result {result} ({(int)result}).");
            }
        }
    }
}
