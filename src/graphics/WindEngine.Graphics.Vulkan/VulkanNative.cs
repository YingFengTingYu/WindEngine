using System;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Graphics.Vulkan
{
    internal sealed unsafe class VulkanNative
    {
        public const uint ApiVersion10 = 1u << 22;
        public const uint QueueFamilyIgnored = uint.MaxValue;
        public const uint SubpassExternal = uint.MaxValue;
        public const ulong WholeSize = ulong.MaxValue;
        private readonly delegate* unmanaged<nint, byte*, nint> vkGetInstanceProcAddr;
        private delegate* unmanaged<nint, byte*, nint> vkGetDeviceProcAddr;
        public delegate* unmanaged<VkInstanceCreateInfo*, void*, nint*, VkResult> VkCreateInstance;
        public delegate* unmanaged<nint, void*, void> VkDestroyInstance;
        public delegate* unmanaged<byte*, uint*, VkExtensionProperties*, VkResult> VkEnumerateInstanceExtensionProperties;
        public delegate* unmanaged<nint, uint*, nint*, VkResult> VkEnumeratePhysicalDevices;
        public delegate* unmanaged<nint, uint*, VkQueueFamilyProperties*, void> VkGetPhysicalDeviceQueueFamilyProperties;
        public delegate* unmanaged<nint, VkPhysicalDeviceMemoryProperties*, void> VkGetPhysicalDeviceMemoryProperties;
        public delegate* unmanaged<nint, VkFormat, VkFormatProperties*, void> VkGetPhysicalDeviceFormatProperties;
        public delegate* unmanaged<nint, VkFormat, VkImageType, VkImageTiling, VkImageUsageFlags, uint, VkImageFormatProperties*, VkResult> VkGetPhysicalDeviceImageFormatProperties;
        public delegate* unmanaged<nint, void*, void> VkGetPhysicalDeviceFeatures;
        public delegate* unmanaged<nint, void*, void> VkGetPhysicalDeviceProperties;
        public delegate* unmanaged<nint, byte*, uint*, VkExtensionProperties*, VkResult> VkEnumerateDeviceExtensionProperties;
        public delegate* unmanaged<nint, VkDeviceCreateInfo*, void*, nint*, VkResult> VkCreateDevice;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroySurfaceKHR;
        public delegate* unmanaged<nint, uint, ulong, uint*, VkResult> VkGetPhysicalDeviceSurfaceSupportKHR;
        public delegate* unmanaged<nint, ulong, VkSurfaceCapabilitiesKhr*, VkResult> VkGetPhysicalDeviceSurfaceCapabilitiesKHR;
        public delegate* unmanaged<nint, ulong, uint*, VkSurfaceFormatKhr*, VkResult> VkGetPhysicalDeviceSurfaceFormatsKHR;
        public delegate* unmanaged<nint, ulong, uint*, VkPresentModeKhr*, VkResult> VkGetPhysicalDeviceSurfacePresentModesKHR;
        public delegate* unmanaged<nint, void*, void> VkDestroyDevice;
        public delegate* unmanaged<nint, uint, uint, nint*, void> VkGetDeviceQueue;
        public delegate* unmanaged<nint, VkResult> VkDeviceWaitIdle;
        public delegate* unmanaged<nint, VkResult> VkQueueWaitIdle;
        public delegate* unmanaged<nint, VkSwapchainCreateInfoKhr*, void*, ulong*, VkResult> VkCreateSwapchainKHR;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroySwapchainKHR;
        public delegate* unmanaged<nint, ulong, uint*, ulong*, VkResult> VkGetSwapchainImagesKHR;
        public delegate* unmanaged<nint, ulong, ulong, ulong, ulong, uint*, VkResult> VkAcquireNextImageKHR;
        public delegate* unmanaged<nint, VkPresentInfoKhr*, VkResult> VkQueuePresentKHR;
        public delegate* unmanaged<nint, VkCommandPoolCreateInfo*, void*, ulong*, VkResult> VkCreateCommandPool;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyCommandPool;
        public delegate* unmanaged<nint, ulong, uint, VkResult> VkResetCommandPool;
        public delegate* unmanaged<nint, VkCommandBufferAllocateInfo*, nint*, VkResult> VkAllocateCommandBuffers;
        public delegate* unmanaged<nint, VkCommandBufferBeginInfo*, VkResult> VkBeginCommandBuffer;
        public delegate* unmanaged<nint, VkResult> VkEndCommandBuffer;
        public delegate* unmanaged<nint, uint, VkSubmitInfo*, ulong, VkResult> VkQueueSubmit;
        public delegate* unmanaged<nint, VkFenceCreateInfo*, void*, ulong*, VkResult> VkCreateFence;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyFence;
        public delegate* unmanaged<nint, uint, ulong*, uint, ulong, VkResult> VkWaitForFences;
        public delegate* unmanaged<nint, uint, ulong*, VkResult> VkResetFences;
        public delegate* unmanaged<nint, VkSemaphoreCreateInfo*, void*, ulong*, VkResult> VkCreateSemaphore;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroySemaphore;
        public delegate* unmanaged<nint, VkBufferCreateInfo*, void*, ulong*, VkResult> VkCreateBuffer;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyBuffer;
        public delegate* unmanaged<nint, ulong, VkMemoryRequirements*, void> VkGetBufferMemoryRequirements;
        public delegate* unmanaged<nint, VkImageCreateInfo*, void*, ulong*, VkResult> VkCreateImage;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyImage;
        public delegate* unmanaged<nint, ulong, VkMemoryRequirements*, void> VkGetImageMemoryRequirements;
        public delegate* unmanaged<nint, VkMemoryAllocateInfo*, void*, ulong*, VkResult> VkAllocateMemory;
        public delegate* unmanaged<nint, ulong, void*, void> VkFreeMemory;
        public delegate* unmanaged<nint, ulong, ulong, ulong, VkResult> VkBindBufferMemory;
        public delegate* unmanaged<nint, ulong, ulong, ulong, VkResult> VkBindImageMemory;
        public delegate* unmanaged<nint, ulong, ulong, ulong, uint, void**, VkResult> VkMapMemory;
        public delegate* unmanaged<nint, ulong, void> VkUnmapMemory;
        public delegate* unmanaged<nint, uint, VkMappedMemoryRange*, VkResult> VkFlushMappedMemoryRanges;
        public delegate* unmanaged<nint, uint, VkMappedMemoryRange*, VkResult> VkInvalidateMappedMemoryRanges;
        public delegate* unmanaged<nint, VkImageViewCreateInfo*, void*, ulong*, VkResult> VkCreateImageView;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyImageView;
        public delegate* unmanaged<nint, VkSamplerCreateInfo*, void*, ulong*, VkResult> VkCreateSampler;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroySampler;
        public delegate* unmanaged<nint, VkDescriptorSetLayoutCreateInfo*, void*, ulong*, VkResult> VkCreateDescriptorSetLayout;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyDescriptorSetLayout;
        public delegate* unmanaged<nint, VkDescriptorPoolCreateInfo*, void*, ulong*, VkResult> VkCreateDescriptorPool;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyDescriptorPool;
        public delegate* unmanaged<nint, VkDescriptorSetAllocateInfo*, ulong*, VkResult> VkAllocateDescriptorSets;
        public delegate* unmanaged<nint, ulong, uint, ulong*, VkResult> VkFreeDescriptorSets;
        public delegate* unmanaged<nint, uint, VkWriteDescriptorSet*, uint, void*, void> VkUpdateDescriptorSets;
        public delegate* unmanaged<nint, VkRenderPassCreateInfo*, void*, ulong*, VkResult> VkCreateRenderPass;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyRenderPass;
        public delegate* unmanaged<nint, VkFramebufferCreateInfo*, void*, ulong*, VkResult> VkCreateFramebuffer;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyFramebuffer;
        public delegate* unmanaged<nint, VkShaderModuleCreateInfo*, void*, ulong*, VkResult> VkCreateShaderModule;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyShaderModule;
        public delegate* unmanaged<nint, VkPipelineLayoutCreateInfo*, void*, ulong*, VkResult> VkCreatePipelineLayout;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyPipelineLayout;
        public delegate* unmanaged<nint, ulong, uint, VkGraphicsPipelineCreateInfo*, void*, ulong*, VkResult> VkCreateGraphicsPipelines;
        public delegate* unmanaged<nint, ulong, void*, void> VkDestroyPipeline;
        public delegate* unmanaged<nint, VkPipelineStageFlags, VkPipelineStageFlags, uint, uint, void*, uint, void*, uint, VkImageMemoryBarrier*, void> VkCmdPipelineBarrier;
        public delegate* unmanaged<nint, ulong, uint, VkComputePipelineCreateInfo*, void*, ulong*, VkResult> VkCreateComputePipelines;
        public delegate* unmanaged<nint, uint, uint, uint, void> VkCmdDispatch;
        public delegate* unmanaged<nint, ulong, ulong, uint, VkBufferCopy*, void> VkCmdCopyBuffer;
        public delegate* unmanaged<nint, ulong, ulong, VkImageLayout, uint, VkBufferImageCopy*, void> VkCmdCopyBufferToImage;
        public delegate* unmanaged<nint, ulong, VkImageLayout, ulong, uint, VkBufferImageCopy*, void> VkCmdCopyImageToBuffer;
        public delegate* unmanaged<nint, VkRenderPassBeginInfo*, uint, void> VkCmdBeginRenderPass;
        public delegate* unmanaged<nint, void> VkCmdEndRenderPass;
        public delegate* unmanaged<nint, uint, VkClearAttachment*, uint, VkClearRect*, void> VkCmdClearAttachments;
        public delegate* unmanaged<nint, uint, uint, VkViewport*, void> VkCmdSetViewport;
        public delegate* unmanaged<nint, uint, uint, VkRect2D*, void> VkCmdSetScissor;
        public delegate* unmanaged<nint, VkPipelineBindPoint, ulong, void> VkCmdBindPipeline;
        public delegate* unmanaged<nint, VkPipelineBindPoint, ulong, uint, uint, ulong*, uint, uint*, void> VkCmdBindDescriptorSets;
        public delegate* unmanaged<nint, uint, uint, ulong*, ulong*, void> VkCmdBindVertexBuffers;
        public delegate* unmanaged<nint, ulong, ulong, VkIndexType, void> VkCmdBindIndexBuffer;
        public delegate* unmanaged<nint, ulong, VkShaderStageFlags, uint, uint, void*, void> VkCmdPushConstants;
        public delegate* unmanaged<nint, uint, uint, uint, uint, void> VkCmdDraw;
        public delegate* unmanaged<nint, uint, uint, uint, int, uint, void> VkCmdDrawIndexed;
        public VulkanNative(IntPtr loaderHandle)
        {
            if (loaderHandle == IntPtr.Zero)
            {
                throw new ArgumentException("A valid Vulkan loader handle is required.", nameof(loaderHandle));
            }

            this.vkGetInstanceProcAddr = (delegate* unmanaged<nint, byte*, nint>)NativeLibrary.GetExport(loaderHandle, "vkGetInstanceProcAddr");
            this.VkEnumerateInstanceExtensionProperties = (delegate* unmanaged<byte*, uint*, VkExtensionProperties*, VkResult>)RequireInstanceProcAddress(0, "vkEnumerateInstanceExtensionProperties");
            this.VkCreateInstance = (delegate* unmanaged<VkInstanceCreateInfo*, void*, nint*, VkResult>)RequireInstanceProcAddress(0, "vkCreateInstance");
        }

        public void LoadInstance(nint instance)
        {
            this.vkGetDeviceProcAddr = (delegate* unmanaged<nint, byte*, nint>)RequireInstanceProcAddress(instance, "vkGetDeviceProcAddr");
            this.VkDestroyInstance = (delegate* unmanaged<nint, void*, void>)RequireInstanceProcAddress(instance, "vkDestroyInstance");
            this.VkEnumeratePhysicalDevices = (delegate* unmanaged<nint, uint*, nint*, VkResult>)RequireInstanceProcAddress(instance, "vkEnumeratePhysicalDevices");
            this.VkGetPhysicalDeviceQueueFamilyProperties = (delegate* unmanaged<nint, uint*, VkQueueFamilyProperties*, void>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceQueueFamilyProperties");
            this.VkGetPhysicalDeviceMemoryProperties = (delegate* unmanaged<nint, VkPhysicalDeviceMemoryProperties*, void>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceMemoryProperties");
            this.VkGetPhysicalDeviceFormatProperties = (delegate* unmanaged<nint, VkFormat, VkFormatProperties*, void>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceFormatProperties");
            this.VkGetPhysicalDeviceImageFormatProperties = (delegate* unmanaged<nint, VkFormat, VkImageType, VkImageTiling, VkImageUsageFlags, uint, VkImageFormatProperties*, VkResult>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceImageFormatProperties");
            this.VkGetPhysicalDeviceFeatures = (delegate* unmanaged<nint, void*, void>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceFeatures");
            this.VkGetPhysicalDeviceProperties = (delegate* unmanaged<nint, void*, void>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceProperties");
            this.VkEnumerateDeviceExtensionProperties = (delegate* unmanaged<nint, byte*, uint*, VkExtensionProperties*, VkResult>)RequireInstanceProcAddress(instance, "vkEnumerateDeviceExtensionProperties");
            this.VkCreateDevice = (delegate* unmanaged<nint, VkDeviceCreateInfo*, void*, nint*, VkResult>)RequireInstanceProcAddress(instance, "vkCreateDevice");
            this.VkDestroySurfaceKHR = (delegate* unmanaged<nint, ulong, void*, void>)RequireInstanceProcAddress(instance, "vkDestroySurfaceKHR");
            this.VkGetPhysicalDeviceSurfaceSupportKHR = (delegate* unmanaged<nint, uint, ulong, uint*, VkResult>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceSurfaceSupportKHR");
            this.VkGetPhysicalDeviceSurfaceCapabilitiesKHR = (delegate* unmanaged<nint, ulong, VkSurfaceCapabilitiesKhr*, VkResult>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");
            this.VkGetPhysicalDeviceSurfaceFormatsKHR = (delegate* unmanaged<nint, ulong, uint*, VkSurfaceFormatKhr*, VkResult>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceSurfaceFormatsKHR");
            this.VkGetPhysicalDeviceSurfacePresentModesKHR = (delegate* unmanaged<nint, ulong, uint*, VkPresentModeKhr*, VkResult>)RequireInstanceProcAddress(instance, "vkGetPhysicalDeviceSurfacePresentModesKHR");
        }

        public void LoadDevice(nint device)
        {
            this.VkDestroyDevice = (delegate* unmanaged<nint, void*, void>)RequireDeviceProcAddress(device, "vkDestroyDevice");
            this.VkGetDeviceQueue = (delegate* unmanaged<nint, uint, uint, nint*, void>)RequireDeviceProcAddress(device, "vkGetDeviceQueue");
            this.VkDeviceWaitIdle = (delegate* unmanaged<nint, VkResult>)RequireDeviceProcAddress(device, "vkDeviceWaitIdle");
            this.VkQueueWaitIdle = (delegate* unmanaged<nint, VkResult>)RequireDeviceProcAddress(device, "vkQueueWaitIdle");
            this.VkCreateSwapchainKHR = (delegate* unmanaged<nint, VkSwapchainCreateInfoKhr*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateSwapchainKHR");
            this.VkDestroySwapchainKHR = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroySwapchainKHR");
            this.VkGetSwapchainImagesKHR = (delegate* unmanaged<nint, ulong, uint*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkGetSwapchainImagesKHR");
            this.VkAcquireNextImageKHR = (delegate* unmanaged<nint, ulong, ulong, ulong, ulong, uint*, VkResult>)RequireDeviceProcAddress(device, "vkAcquireNextImageKHR");
            this.VkQueuePresentKHR = (delegate* unmanaged<nint, VkPresentInfoKhr*, VkResult>)RequireDeviceProcAddress(device, "vkQueuePresentKHR");
            this.VkCreateCommandPool = (delegate* unmanaged<nint, VkCommandPoolCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateCommandPool");
            this.VkDestroyCommandPool = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyCommandPool");
            this.VkResetCommandPool = (delegate* unmanaged<nint, ulong, uint, VkResult>)RequireDeviceProcAddress(device, "vkResetCommandPool");
            this.VkAllocateCommandBuffers = (delegate* unmanaged<nint, VkCommandBufferAllocateInfo*, nint*, VkResult>)RequireDeviceProcAddress(device, "vkAllocateCommandBuffers");
            this.VkBeginCommandBuffer = (delegate* unmanaged<nint, VkCommandBufferBeginInfo*, VkResult>)RequireDeviceProcAddress(device, "vkBeginCommandBuffer");
            this.VkEndCommandBuffer = (delegate* unmanaged<nint, VkResult>)RequireDeviceProcAddress(device, "vkEndCommandBuffer");
            this.VkQueueSubmit = (delegate* unmanaged<nint, uint, VkSubmitInfo*, ulong, VkResult>)RequireDeviceProcAddress(device, "vkQueueSubmit");
            this.VkCreateFence = (delegate* unmanaged<nint, VkFenceCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateFence");
            this.VkDestroyFence = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyFence");
            this.VkWaitForFences = (delegate* unmanaged<nint, uint, ulong*, uint, ulong, VkResult>)RequireDeviceProcAddress(device, "vkWaitForFences");
            this.VkResetFences = (delegate* unmanaged<nint, uint, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkResetFences");
            this.VkCreateSemaphore = (delegate* unmanaged<nint, VkSemaphoreCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateSemaphore");
            this.VkDestroySemaphore = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroySemaphore");
            this.VkCreateBuffer = (delegate* unmanaged<nint, VkBufferCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateBuffer");
            this.VkDestroyBuffer = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyBuffer");
            this.VkGetBufferMemoryRequirements = (delegate* unmanaged<nint, ulong, VkMemoryRequirements*, void>)RequireDeviceProcAddress(device, "vkGetBufferMemoryRequirements");
            this.VkCreateImage = (delegate* unmanaged<nint, VkImageCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateImage");
            this.VkDestroyImage = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyImage");
            this.VkGetImageMemoryRequirements = (delegate* unmanaged<nint, ulong, VkMemoryRequirements*, void>)RequireDeviceProcAddress(device, "vkGetImageMemoryRequirements");
            this.VkAllocateMemory = (delegate* unmanaged<nint, VkMemoryAllocateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkAllocateMemory");
            this.VkFreeMemory = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkFreeMemory");
            this.VkBindBufferMemory = (delegate* unmanaged<nint, ulong, ulong, ulong, VkResult>)RequireDeviceProcAddress(device, "vkBindBufferMemory");
            this.VkBindImageMemory = (delegate* unmanaged<nint, ulong, ulong, ulong, VkResult>)RequireDeviceProcAddress(device, "vkBindImageMemory");
            this.VkMapMemory = (delegate* unmanaged<nint, ulong, ulong, ulong, uint, void**, VkResult>)RequireDeviceProcAddress(device, "vkMapMemory");
            this.VkUnmapMemory = (delegate* unmanaged<nint, ulong, void>)RequireDeviceProcAddress(device, "vkUnmapMemory");
            this.VkFlushMappedMemoryRanges = (delegate* unmanaged<nint, uint, VkMappedMemoryRange*, VkResult>)RequireDeviceProcAddress(device, "vkFlushMappedMemoryRanges");
            this.VkInvalidateMappedMemoryRanges = (delegate* unmanaged<nint, uint, VkMappedMemoryRange*, VkResult>)RequireDeviceProcAddress(device, "vkInvalidateMappedMemoryRanges");
            this.VkCreateImageView = (delegate* unmanaged<nint, VkImageViewCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateImageView");
            this.VkDestroyImageView = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyImageView");
            this.VkCreateSampler = (delegate* unmanaged<nint, VkSamplerCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateSampler");
            this.VkDestroySampler = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroySampler");
            this.VkCreateDescriptorSetLayout = (delegate* unmanaged<nint, VkDescriptorSetLayoutCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateDescriptorSetLayout");
            this.VkDestroyDescriptorSetLayout = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyDescriptorSetLayout");
            this.VkCreateDescriptorPool = (delegate* unmanaged<nint, VkDescriptorPoolCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateDescriptorPool");
            this.VkDestroyDescriptorPool = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyDescriptorPool");
            this.VkAllocateDescriptorSets = (delegate* unmanaged<nint, VkDescriptorSetAllocateInfo*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkAllocateDescriptorSets");
            this.VkFreeDescriptorSets = (delegate* unmanaged<nint, ulong, uint, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkFreeDescriptorSets");
            this.VkUpdateDescriptorSets = (delegate* unmanaged<nint, uint, VkWriteDescriptorSet*, uint, void*, void>)RequireDeviceProcAddress(device, "vkUpdateDescriptorSets");
            this.VkCreateRenderPass = (delegate* unmanaged<nint, VkRenderPassCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateRenderPass");
            this.VkDestroyRenderPass = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyRenderPass");
            this.VkCreateFramebuffer = (delegate* unmanaged<nint, VkFramebufferCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateFramebuffer");
            this.VkDestroyFramebuffer = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyFramebuffer");
            this.VkCreateShaderModule = (delegate* unmanaged<nint, VkShaderModuleCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateShaderModule");
            this.VkDestroyShaderModule = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyShaderModule");
            this.VkCreatePipelineLayout = (delegate* unmanaged<nint, VkPipelineLayoutCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreatePipelineLayout");
            this.VkDestroyPipelineLayout = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyPipelineLayout");
            this.VkCreateGraphicsPipelines = (delegate* unmanaged<nint, ulong, uint, VkGraphicsPipelineCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateGraphicsPipelines");
            this.VkDestroyPipeline = (delegate* unmanaged<nint, ulong, void*, void>)RequireDeviceProcAddress(device, "vkDestroyPipeline");
            this.VkCmdPipelineBarrier = (delegate* unmanaged<nint, VkPipelineStageFlags, VkPipelineStageFlags, uint, uint, void*, uint, void*, uint, VkImageMemoryBarrier*, void>)RequireDeviceProcAddress(device, "vkCmdPipelineBarrier");
            this.VkCreateComputePipelines = (delegate* unmanaged<nint, ulong, uint, VkComputePipelineCreateInfo*, void*, ulong*, VkResult>)RequireDeviceProcAddress(device, "vkCreateComputePipelines");
            this.VkCmdDispatch = (delegate* unmanaged<nint, uint, uint, uint, void>)RequireDeviceProcAddress(device, "vkCmdDispatch");
            this.VkCmdCopyBuffer = (delegate* unmanaged<nint, ulong, ulong, uint, VkBufferCopy*, void>)RequireDeviceProcAddress(device, "vkCmdCopyBuffer");
            this.VkCmdCopyBufferToImage = (delegate* unmanaged<nint, ulong, ulong, VkImageLayout, uint, VkBufferImageCopy*, void>)RequireDeviceProcAddress(device, "vkCmdCopyBufferToImage");
            this.VkCmdCopyImageToBuffer = (delegate* unmanaged<nint, ulong, VkImageLayout, ulong, uint, VkBufferImageCopy*, void>)RequireDeviceProcAddress(device, "vkCmdCopyImageToBuffer");
            this.VkCmdBeginRenderPass = (delegate* unmanaged<nint, VkRenderPassBeginInfo*, uint, void>)RequireDeviceProcAddress(device, "vkCmdBeginRenderPass");
            this.VkCmdEndRenderPass = (delegate* unmanaged<nint, void>)RequireDeviceProcAddress(device, "vkCmdEndRenderPass");
            this.VkCmdClearAttachments = (delegate* unmanaged<nint, uint, VkClearAttachment*, uint, VkClearRect*, void>)RequireDeviceProcAddress(device, "vkCmdClearAttachments");
            this.VkCmdSetViewport = (delegate* unmanaged<nint, uint, uint, VkViewport*, void>)RequireDeviceProcAddress(device, "vkCmdSetViewport");
            this.VkCmdSetScissor = (delegate* unmanaged<nint, uint, uint, VkRect2D*, void>)RequireDeviceProcAddress(device, "vkCmdSetScissor");
            this.VkCmdBindPipeline = (delegate* unmanaged<nint, VkPipelineBindPoint, ulong, void>)RequireDeviceProcAddress(device, "vkCmdBindPipeline");
            this.VkCmdBindDescriptorSets = (delegate* unmanaged<nint, VkPipelineBindPoint, ulong, uint, uint, ulong*, uint, uint*, void>)RequireDeviceProcAddress(device, "vkCmdBindDescriptorSets");
            this.VkCmdBindVertexBuffers = (delegate* unmanaged<nint, uint, uint, ulong*, ulong*, void>)RequireDeviceProcAddress(device, "vkCmdBindVertexBuffers");
            this.VkCmdBindIndexBuffer = (delegate* unmanaged<nint, ulong, ulong, VkIndexType, void>)RequireDeviceProcAddress(device, "vkCmdBindIndexBuffer");
            this.VkCmdPushConstants = (delegate* unmanaged<nint, ulong, VkShaderStageFlags, uint, uint, void*, void>)RequireDeviceProcAddress(device, "vkCmdPushConstants");
            this.VkCmdDraw = (delegate* unmanaged<nint, uint, uint, uint, uint, void>)RequireDeviceProcAddress(device, "vkCmdDraw");
            this.VkCmdDrawIndexed = (delegate* unmanaged<nint, uint, uint, uint, int, uint, void>)RequireDeviceProcAddress(device, "vkCmdDrawIndexed");
        }

        public nint GetInstanceProcAddress(nint instance, string name)
        {
            return GetProcAddress(this.vkGetInstanceProcAddr, instance, name);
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

        private static nint GetProcAddress(delegate* unmanaged<nint, byte*, nint> getProcAddress, nint dispatchHandle, string name)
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
                throw new InvalidOperationException($"{operation} failed with Vulkan result {result} ({(int)result}).");
            }
        }
    }
}
