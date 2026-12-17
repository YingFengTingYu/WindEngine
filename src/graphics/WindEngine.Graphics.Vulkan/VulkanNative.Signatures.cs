// Vulkan dispatch signatures. Only the bridge differs; platform hosts still own the loader and surface.
#if !NETSTANDARD2_1
global using unsafe PfnVkGetInstanceProcAddr = delegate* unmanaged<nint, byte*, nint>;
global using unsafe PfnVkCreateInstance = delegate* unmanaged<global::WindEngine.Graphics.Vulkan.VkInstanceCreateInfo*, void*, nint*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyInstance = delegate* unmanaged<nint, void*, void>;
global using unsafe PfnVkEnumerateInstanceExtensionProperties = delegate* unmanaged<byte*, uint*, global::WindEngine.Graphics.Vulkan.VkExtensionProperties*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkEnumeratePhysicalDevices = delegate* unmanaged<nint, uint*, nint*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkGetPhysicalDeviceQueueFamilyProperties = delegate* unmanaged<nint, uint*, global::WindEngine.Graphics.Vulkan.VkQueueFamilyProperties*, void>;
global using unsafe PfnVkGetPhysicalDeviceMemoryProperties = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkPhysicalDeviceMemoryProperties*, void>;
global using unsafe PfnVkGetPhysicalDeviceFormatProperties = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkFormat, global::WindEngine.Graphics.Vulkan.VkFormatProperties*, void>;
global using unsafe PfnVkGetPhysicalDeviceImageFormatProperties = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkFormat, global::WindEngine.Graphics.Vulkan.VkImageType, global::WindEngine.Graphics.Vulkan.VkImageTiling, global::WindEngine.Graphics.Vulkan.VkImageUsageFlags, uint, global::WindEngine.Graphics.Vulkan.VkImageFormatProperties*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkGetPhysicalDeviceFeatures = delegate* unmanaged<nint, void*, void>;
global using unsafe PfnVkGetPhysicalDeviceProperties = delegate* unmanaged<nint, void*, void>;
global using unsafe PfnVkEnumerateDeviceExtensionProperties = delegate* unmanaged<nint, byte*, uint*, global::WindEngine.Graphics.Vulkan.VkExtensionProperties*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkCreateDevice = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkDeviceCreateInfo*, void*, nint*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroySurfaceKHR = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkGetPhysicalDeviceSurfaceSupportKHR = delegate* unmanaged<nint, uint, ulong, uint*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR = delegate* unmanaged<nint, ulong, global::WindEngine.Graphics.Vulkan.VkSurfaceCapabilitiesKhr*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkGetPhysicalDeviceSurfaceFormatsKHR = delegate* unmanaged<nint, ulong, uint*, global::WindEngine.Graphics.Vulkan.VkSurfaceFormatKhr*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkGetPhysicalDeviceSurfacePresentModesKHR = delegate* unmanaged<nint, ulong, uint*, global::WindEngine.Graphics.Vulkan.VkPresentModeKhr*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyDevice = delegate* unmanaged<nint, void*, void>;
global using unsafe PfnVkGetDeviceQueue = delegate* unmanaged<nint, uint, uint, nint*, void>;
global using unsafe PfnVkDeviceWaitIdle = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkQueueWaitIdle = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkCreateSwapchainKHR = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkSwapchainCreateInfoKhr*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroySwapchainKHR = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkGetSwapchainImagesKHR = delegate* unmanaged<nint, ulong, uint*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkAcquireNextImageKHR = delegate* unmanaged<nint, ulong, ulong, ulong, ulong, uint*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkQueuePresentKHR = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkPresentInfoKhr*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkCreateCommandPool = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkCommandPoolCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyCommandPool = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkResetCommandPool = delegate* unmanaged<nint, ulong, uint, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkAllocateCommandBuffers = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkCommandBufferAllocateInfo*, nint*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkBeginCommandBuffer = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkCommandBufferBeginInfo*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkEndCommandBuffer = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkQueueSubmit = delegate* unmanaged<nint, uint, global::WindEngine.Graphics.Vulkan.VkSubmitInfo*, ulong, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkCreateFence = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkFenceCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyFence = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkWaitForFences = delegate* unmanaged<nint, uint, ulong*, uint, ulong, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkResetFences = delegate* unmanaged<nint, uint, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkCreateSemaphore = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkSemaphoreCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroySemaphore = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCreateBuffer = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkBufferCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyBuffer = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkGetBufferMemoryRequirements = delegate* unmanaged<nint, ulong, global::WindEngine.Graphics.Vulkan.VkMemoryRequirements*, void>;
global using unsafe PfnVkCreateImage = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkImageCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyImage = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkGetImageMemoryRequirements = delegate* unmanaged<nint, ulong, global::WindEngine.Graphics.Vulkan.VkMemoryRequirements*, void>;
global using unsafe PfnVkAllocateMemory = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkMemoryAllocateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkFreeMemory = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkBindBufferMemory = delegate* unmanaged<nint, ulong, ulong, ulong, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkBindImageMemory = delegate* unmanaged<nint, ulong, ulong, ulong, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkMapMemory = delegate* unmanaged<nint, ulong, ulong, ulong, uint, void**, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkUnmapMemory = delegate* unmanaged<nint, ulong, void>;
global using unsafe PfnVkFlushMappedMemoryRanges = delegate* unmanaged<nint, uint, global::WindEngine.Graphics.Vulkan.VkMappedMemoryRange*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkInvalidateMappedMemoryRanges = delegate* unmanaged<nint, uint, global::WindEngine.Graphics.Vulkan.VkMappedMemoryRange*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkCreateImageView = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkImageViewCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyImageView = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCreateSampler = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkSamplerCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroySampler = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCreateDescriptorSetLayout = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkDescriptorSetLayoutCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyDescriptorSetLayout = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCreateDescriptorPool = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkDescriptorPoolCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyDescriptorPool = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkAllocateDescriptorSets = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkDescriptorSetAllocateInfo*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkFreeDescriptorSets = delegate* unmanaged<nint, ulong, uint, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkUpdateDescriptorSets = delegate* unmanaged<nint, uint, global::WindEngine.Graphics.Vulkan.VkWriteDescriptorSet*, uint, void*, void>;
global using unsafe PfnVkCreateRenderPass = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkRenderPassCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyRenderPass = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCreateFramebuffer = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkFramebufferCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyFramebuffer = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCreateShaderModule = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkShaderModuleCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyShaderModule = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCreatePipelineLayout = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkPipelineLayoutCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyPipelineLayout = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCreateGraphicsPipelines = delegate* unmanaged<nint, ulong, uint, global::WindEngine.Graphics.Vulkan.VkGraphicsPipelineCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkDestroyPipeline = delegate* unmanaged<nint, ulong, void*, void>;
global using unsafe PfnVkCmdPipelineBarrier = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkPipelineStageFlags, global::WindEngine.Graphics.Vulkan.VkPipelineStageFlags, uint, uint, void*, uint, void*, uint, global::WindEngine.Graphics.Vulkan.VkImageMemoryBarrier*, void>;
global using unsafe PfnVkCreateComputePipelines = delegate* unmanaged<nint, ulong, uint, global::WindEngine.Graphics.Vulkan.VkComputePipelineCreateInfo*, void*, ulong*, global::WindEngine.Graphics.Vulkan.VkResult>;
global using unsafe PfnVkCmdDispatch = delegate* unmanaged<nint, uint, uint, uint, void>;
global using unsafe PfnVkCmdCopyBuffer = delegate* unmanaged<nint, ulong, ulong, uint, global::WindEngine.Graphics.Vulkan.VkBufferCopy*, void>;
global using unsafe PfnVkCmdCopyBufferToImage = delegate* unmanaged<nint, ulong, ulong, global::WindEngine.Graphics.Vulkan.VkImageLayout, uint, global::WindEngine.Graphics.Vulkan.VkBufferImageCopy*, void>;
global using unsafe PfnVkCmdCopyImageToBuffer = delegate* unmanaged<nint, ulong, global::WindEngine.Graphics.Vulkan.VkImageLayout, ulong, uint, global::WindEngine.Graphics.Vulkan.VkBufferImageCopy*, void>;
global using unsafe PfnVkCmdBeginRenderPass = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkRenderPassBeginInfo*, uint, void>;
global using unsafe PfnVkCmdEndRenderPass = delegate* unmanaged<nint, void>;
global using unsafe PfnVkCmdClearAttachments = delegate* unmanaged<nint, uint, global::WindEngine.Graphics.Vulkan.VkClearAttachment*, uint, global::WindEngine.Graphics.Vulkan.VkClearRect*, void>;
global using unsafe PfnVkCmdSetViewport = delegate* unmanaged<nint, uint, uint, global::WindEngine.Graphics.Vulkan.VkViewport*, void>;
global using unsafe PfnVkCmdSetScissor = delegate* unmanaged<nint, uint, uint, global::WindEngine.Graphics.Vulkan.VkRect2D*, void>;
global using unsafe PfnVkCmdBindPipeline = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkPipelineBindPoint, ulong, void>;
global using unsafe PfnVkCmdBindDescriptorSets = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkPipelineBindPoint, ulong, uint, uint, ulong*, uint, uint*, void>;
global using unsafe PfnVkCmdBindVertexBuffers = delegate* unmanaged<nint, uint, uint, ulong*, ulong*, void>;
global using unsafe PfnVkCmdBindIndexBuffer = delegate* unmanaged<nint, ulong, ulong, global::WindEngine.Graphics.Vulkan.VkIndexType, void>;
global using unsafe PfnVkCmdPushConstants = delegate* unmanaged<nint, ulong, global::WindEngine.Graphics.Vulkan.VkShaderStageFlags, uint, uint, void*, void>;
global using unsafe PfnVkCmdDraw = delegate* unmanaged<nint, uint, uint, uint, uint, void>;
global using unsafe PfnVkCmdDrawIndexed = delegate* unmanaged<nint, uint, uint, uint, int, uint, void>;
global using unsafe PfnVkGetPhysicalDeviceFeatures2KHR = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkPhysicalDeviceFeatures2*, void>;
global using unsafe PfnVkGetPhysicalDeviceMemoryProperties2KHR = delegate* unmanaged<nint, global::WindEngine.Graphics.Vulkan.VkPhysicalDeviceMemoryProperties2*, void>;
#endif

using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Vulkan;

#if NETSTANDARD2_1
// VKAPI_CALL is stdcall on Windows x86, and the platform C ABI on desktop Unix.
// Winapi resolves to the platform default; the bound delegate is cached in the dispatch table.
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate nint PfnVkGetInstanceProcAddr(nint p0, byte* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateInstance(VkInstanceCreateInfo* p0, void* p1, nint* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyInstance(nint p0, void* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkEnumerateInstanceExtensionProperties(byte* p0, uint* p1, VkExtensionProperties* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkEnumeratePhysicalDevices(nint p0, uint* p1, nint* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetPhysicalDeviceQueueFamilyProperties(nint p0, uint* p1, VkQueueFamilyProperties* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetPhysicalDeviceMemoryProperties(nint p0, VkPhysicalDeviceMemoryProperties* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetPhysicalDeviceFormatProperties(nint p0, VkFormat p1, VkFormatProperties* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkGetPhysicalDeviceImageFormatProperties(nint p0, VkFormat p1, VkImageType p2, VkImageTiling p3, VkImageUsageFlags p4, uint p5, VkImageFormatProperties* p6);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetPhysicalDeviceFeatures(nint p0, void* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetPhysicalDeviceProperties(nint p0, void* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkEnumerateDeviceExtensionProperties(nint p0, byte* p1, uint* p2, VkExtensionProperties* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateDevice(nint p0, VkDeviceCreateInfo* p1, void* p2, nint* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroySurfaceKHR(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkGetPhysicalDeviceSurfaceSupportKHR(nint p0, uint p1, ulong p2, uint* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR(nint p0, ulong p1, VkSurfaceCapabilitiesKhr* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkGetPhysicalDeviceSurfaceFormatsKHR(nint p0, ulong p1, uint* p2, VkSurfaceFormatKhr* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkGetPhysicalDeviceSurfacePresentModesKHR(nint p0, ulong p1, uint* p2, VkPresentModeKhr* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyDevice(nint p0, void* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetDeviceQueue(nint p0, uint p1, uint p2, nint* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkDeviceWaitIdle(nint p0);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkQueueWaitIdle(nint p0);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateSwapchainKHR(nint p0, VkSwapchainCreateInfoKhr* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroySwapchainKHR(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkGetSwapchainImagesKHR(nint p0, ulong p1, uint* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkAcquireNextImageKHR(nint p0, ulong p1, ulong p2, ulong p3, ulong p4, uint* p5);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkQueuePresentKHR(nint p0, VkPresentInfoKhr* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateCommandPool(nint p0, VkCommandPoolCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyCommandPool(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkResetCommandPool(nint p0, ulong p1, uint p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkAllocateCommandBuffers(nint p0, VkCommandBufferAllocateInfo* p1, nint* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkBeginCommandBuffer(nint p0, VkCommandBufferBeginInfo* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkEndCommandBuffer(nint p0);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkQueueSubmit(nint p0, uint p1, VkSubmitInfo* p2, ulong p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateFence(nint p0, VkFenceCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyFence(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkWaitForFences(nint p0, uint p1, ulong* p2, uint p3, ulong p4);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkResetFences(nint p0, uint p1, ulong* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateSemaphore(nint p0, VkSemaphoreCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroySemaphore(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateBuffer(nint p0, VkBufferCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyBuffer(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetBufferMemoryRequirements(nint p0, ulong p1, VkMemoryRequirements* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateImage(nint p0, VkImageCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyImage(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetImageMemoryRequirements(nint p0, ulong p1, VkMemoryRequirements* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkAllocateMemory(nint p0, VkMemoryAllocateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkFreeMemory(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkBindBufferMemory(nint p0, ulong p1, ulong p2, ulong p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkBindImageMemory(nint p0, ulong p1, ulong p2, ulong p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkMapMemory(nint p0, ulong p1, ulong p2, ulong p3, uint p4, void** p5);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkUnmapMemory(nint p0, ulong p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkFlushMappedMemoryRanges(nint p0, uint p1, VkMappedMemoryRange* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkInvalidateMappedMemoryRanges(nint p0, uint p1, VkMappedMemoryRange* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateImageView(nint p0, VkImageViewCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyImageView(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateSampler(nint p0, VkSamplerCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroySampler(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateDescriptorSetLayout(nint p0, VkDescriptorSetLayoutCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyDescriptorSetLayout(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateDescriptorPool(nint p0, VkDescriptorPoolCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyDescriptorPool(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkAllocateDescriptorSets(nint p0, VkDescriptorSetAllocateInfo* p1, ulong* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkFreeDescriptorSets(nint p0, ulong p1, uint p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkUpdateDescriptorSets(nint p0, uint p1, VkWriteDescriptorSet* p2, uint p3, void* p4);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateRenderPass(nint p0, VkRenderPassCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyRenderPass(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateFramebuffer(nint p0, VkFramebufferCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyFramebuffer(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateShaderModule(nint p0, VkShaderModuleCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyShaderModule(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreatePipelineLayout(nint p0, VkPipelineLayoutCreateInfo* p1, void* p2, ulong* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyPipelineLayout(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateGraphicsPipelines(nint p0, ulong p1, uint p2, VkGraphicsPipelineCreateInfo* p3, void* p4, ulong* p5);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkDestroyPipeline(nint p0, ulong p1, void* p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdPipelineBarrier(nint p0, VkPipelineStageFlags p1, VkPipelineStageFlags p2, uint p3, uint p4, void* p5, uint p6, void* p7, uint p8, VkImageMemoryBarrier* p9);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate VkResult PfnVkCreateComputePipelines(nint p0, ulong p1, uint p2, VkComputePipelineCreateInfo* p3, void* p4, ulong* p5);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdDispatch(nint p0, uint p1, uint p2, uint p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdCopyBuffer(nint p0, ulong p1, ulong p2, uint p3, VkBufferCopy* p4);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdCopyBufferToImage(nint p0, ulong p1, ulong p2, VkImageLayout p3, uint p4, VkBufferImageCopy* p5);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdCopyImageToBuffer(nint p0, ulong p1, VkImageLayout p2, ulong p3, uint p4, VkBufferImageCopy* p5);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdBeginRenderPass(nint p0, VkRenderPassBeginInfo* p1, uint p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdEndRenderPass(nint p0);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdClearAttachments(nint p0, uint p1, VkClearAttachment* p2, uint p3, VkClearRect* p4);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdSetViewport(nint p0, uint p1, uint p2, VkViewport* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdSetScissor(nint p0, uint p1, uint p2, VkRect2D* p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdBindPipeline(nint p0, VkPipelineBindPoint p1, ulong p2);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdBindDescriptorSets(nint p0, VkPipelineBindPoint p1, ulong p2, uint p3, uint p4, ulong* p5, uint p6, uint* p7);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdBindVertexBuffers(nint p0, uint p1, uint p2, ulong* p3, ulong* p4);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdBindIndexBuffer(nint p0, ulong p1, ulong p2, VkIndexType p3);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdPushConstants(nint p0, ulong p1, VkShaderStageFlags p2, uint p3, uint p4, void* p5);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdDraw(nint p0, uint p1, uint p2, uint p3, uint p4);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkCmdDrawIndexed(nint p0, uint p1, uint p2, uint p3, int p4, uint p5);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetPhysicalDeviceFeatures2KHR(nint p0, VkPhysicalDeviceFeatures2* p1);
[UnmanagedFunctionPointer(CallingConvention.Winapi)]
internal unsafe delegate void PfnVkGetPhysicalDeviceMemoryProperties2KHR(nint p0, VkPhysicalDeviceMemoryProperties2* p1);
#endif

internal sealed unsafe partial class VulkanNative
{
#if NETSTANDARD2_1
    private static T Bind<T>(nint address) where T : Delegate =>
        address == 0 ? null : Marshal.GetDelegateForFunctionPointer<T>(address);

    internal static PfnVkGetInstanceProcAddr BindPfnVkGetInstanceProcAddr(nint address) => Bind<PfnVkGetInstanceProcAddr>(address);
    internal static PfnVkCreateInstance BindPfnVkCreateInstance(nint address) => Bind<PfnVkCreateInstance>(address);
    internal static PfnVkDestroyInstance BindPfnVkDestroyInstance(nint address) => Bind<PfnVkDestroyInstance>(address);
    internal static PfnVkEnumerateInstanceExtensionProperties BindPfnVkEnumerateInstanceExtensionProperties(nint address) => Bind<PfnVkEnumerateInstanceExtensionProperties>(address);
    internal static PfnVkEnumeratePhysicalDevices BindPfnVkEnumeratePhysicalDevices(nint address) => Bind<PfnVkEnumeratePhysicalDevices>(address);
    internal static PfnVkGetPhysicalDeviceQueueFamilyProperties BindPfnVkGetPhysicalDeviceQueueFamilyProperties(nint address) => Bind<PfnVkGetPhysicalDeviceQueueFamilyProperties>(address);
    internal static PfnVkGetPhysicalDeviceMemoryProperties BindPfnVkGetPhysicalDeviceMemoryProperties(nint address) => Bind<PfnVkGetPhysicalDeviceMemoryProperties>(address);
    internal static PfnVkGetPhysicalDeviceFormatProperties BindPfnVkGetPhysicalDeviceFormatProperties(nint address) => Bind<PfnVkGetPhysicalDeviceFormatProperties>(address);
    internal static PfnVkGetPhysicalDeviceImageFormatProperties BindPfnVkGetPhysicalDeviceImageFormatProperties(nint address) => Bind<PfnVkGetPhysicalDeviceImageFormatProperties>(address);
    internal static PfnVkGetPhysicalDeviceFeatures BindPfnVkGetPhysicalDeviceFeatures(nint address) => Bind<PfnVkGetPhysicalDeviceFeatures>(address);
    internal static PfnVkGetPhysicalDeviceProperties BindPfnVkGetPhysicalDeviceProperties(nint address) => Bind<PfnVkGetPhysicalDeviceProperties>(address);
    internal static PfnVkEnumerateDeviceExtensionProperties BindPfnVkEnumerateDeviceExtensionProperties(nint address) => Bind<PfnVkEnumerateDeviceExtensionProperties>(address);
    internal static PfnVkCreateDevice BindPfnVkCreateDevice(nint address) => Bind<PfnVkCreateDevice>(address);
    internal static PfnVkDestroySurfaceKHR BindPfnVkDestroySurfaceKHR(nint address) => Bind<PfnVkDestroySurfaceKHR>(address);
    internal static PfnVkGetPhysicalDeviceSurfaceSupportKHR BindPfnVkGetPhysicalDeviceSurfaceSupportKHR(nint address) => Bind<PfnVkGetPhysicalDeviceSurfaceSupportKHR>(address);
    internal static PfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR BindPfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR(nint address) => Bind<PfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR>(address);
    internal static PfnVkGetPhysicalDeviceSurfaceFormatsKHR BindPfnVkGetPhysicalDeviceSurfaceFormatsKHR(nint address) => Bind<PfnVkGetPhysicalDeviceSurfaceFormatsKHR>(address);
    internal static PfnVkGetPhysicalDeviceSurfacePresentModesKHR BindPfnVkGetPhysicalDeviceSurfacePresentModesKHR(nint address) => Bind<PfnVkGetPhysicalDeviceSurfacePresentModesKHR>(address);
    internal static PfnVkDestroyDevice BindPfnVkDestroyDevice(nint address) => Bind<PfnVkDestroyDevice>(address);
    internal static PfnVkGetDeviceQueue BindPfnVkGetDeviceQueue(nint address) => Bind<PfnVkGetDeviceQueue>(address);
    internal static PfnVkDeviceWaitIdle BindPfnVkDeviceWaitIdle(nint address) => Bind<PfnVkDeviceWaitIdle>(address);
    internal static PfnVkQueueWaitIdle BindPfnVkQueueWaitIdle(nint address) => Bind<PfnVkQueueWaitIdle>(address);
    internal static PfnVkCreateSwapchainKHR BindPfnVkCreateSwapchainKHR(nint address) => Bind<PfnVkCreateSwapchainKHR>(address);
    internal static PfnVkDestroySwapchainKHR BindPfnVkDestroySwapchainKHR(nint address) => Bind<PfnVkDestroySwapchainKHR>(address);
    internal static PfnVkGetSwapchainImagesKHR BindPfnVkGetSwapchainImagesKHR(nint address) => Bind<PfnVkGetSwapchainImagesKHR>(address);
    internal static PfnVkAcquireNextImageKHR BindPfnVkAcquireNextImageKHR(nint address) => Bind<PfnVkAcquireNextImageKHR>(address);
    internal static PfnVkQueuePresentKHR BindPfnVkQueuePresentKHR(nint address) => Bind<PfnVkQueuePresentKHR>(address);
    internal static PfnVkCreateCommandPool BindPfnVkCreateCommandPool(nint address) => Bind<PfnVkCreateCommandPool>(address);
    internal static PfnVkDestroyCommandPool BindPfnVkDestroyCommandPool(nint address) => Bind<PfnVkDestroyCommandPool>(address);
    internal static PfnVkResetCommandPool BindPfnVkResetCommandPool(nint address) => Bind<PfnVkResetCommandPool>(address);
    internal static PfnVkAllocateCommandBuffers BindPfnVkAllocateCommandBuffers(nint address) => Bind<PfnVkAllocateCommandBuffers>(address);
    internal static PfnVkBeginCommandBuffer BindPfnVkBeginCommandBuffer(nint address) => Bind<PfnVkBeginCommandBuffer>(address);
    internal static PfnVkEndCommandBuffer BindPfnVkEndCommandBuffer(nint address) => Bind<PfnVkEndCommandBuffer>(address);
    internal static PfnVkQueueSubmit BindPfnVkQueueSubmit(nint address) => Bind<PfnVkQueueSubmit>(address);
    internal static PfnVkCreateFence BindPfnVkCreateFence(nint address) => Bind<PfnVkCreateFence>(address);
    internal static PfnVkDestroyFence BindPfnVkDestroyFence(nint address) => Bind<PfnVkDestroyFence>(address);
    internal static PfnVkWaitForFences BindPfnVkWaitForFences(nint address) => Bind<PfnVkWaitForFences>(address);
    internal static PfnVkResetFences BindPfnVkResetFences(nint address) => Bind<PfnVkResetFences>(address);
    internal static PfnVkCreateSemaphore BindPfnVkCreateSemaphore(nint address) => Bind<PfnVkCreateSemaphore>(address);
    internal static PfnVkDestroySemaphore BindPfnVkDestroySemaphore(nint address) => Bind<PfnVkDestroySemaphore>(address);
    internal static PfnVkCreateBuffer BindPfnVkCreateBuffer(nint address) => Bind<PfnVkCreateBuffer>(address);
    internal static PfnVkDestroyBuffer BindPfnVkDestroyBuffer(nint address) => Bind<PfnVkDestroyBuffer>(address);
    internal static PfnVkGetBufferMemoryRequirements BindPfnVkGetBufferMemoryRequirements(nint address) => Bind<PfnVkGetBufferMemoryRequirements>(address);
    internal static PfnVkCreateImage BindPfnVkCreateImage(nint address) => Bind<PfnVkCreateImage>(address);
    internal static PfnVkDestroyImage BindPfnVkDestroyImage(nint address) => Bind<PfnVkDestroyImage>(address);
    internal static PfnVkGetImageMemoryRequirements BindPfnVkGetImageMemoryRequirements(nint address) => Bind<PfnVkGetImageMemoryRequirements>(address);
    internal static PfnVkAllocateMemory BindPfnVkAllocateMemory(nint address) => Bind<PfnVkAllocateMemory>(address);
    internal static PfnVkFreeMemory BindPfnVkFreeMemory(nint address) => Bind<PfnVkFreeMemory>(address);
    internal static PfnVkBindBufferMemory BindPfnVkBindBufferMemory(nint address) => Bind<PfnVkBindBufferMemory>(address);
    internal static PfnVkBindImageMemory BindPfnVkBindImageMemory(nint address) => Bind<PfnVkBindImageMemory>(address);
    internal static PfnVkMapMemory BindPfnVkMapMemory(nint address) => Bind<PfnVkMapMemory>(address);
    internal static PfnVkUnmapMemory BindPfnVkUnmapMemory(nint address) => Bind<PfnVkUnmapMemory>(address);
    internal static PfnVkFlushMappedMemoryRanges BindPfnVkFlushMappedMemoryRanges(nint address) => Bind<PfnVkFlushMappedMemoryRanges>(address);
    internal static PfnVkInvalidateMappedMemoryRanges BindPfnVkInvalidateMappedMemoryRanges(nint address) => Bind<PfnVkInvalidateMappedMemoryRanges>(address);
    internal static PfnVkCreateImageView BindPfnVkCreateImageView(nint address) => Bind<PfnVkCreateImageView>(address);
    internal static PfnVkDestroyImageView BindPfnVkDestroyImageView(nint address) => Bind<PfnVkDestroyImageView>(address);
    internal static PfnVkCreateSampler BindPfnVkCreateSampler(nint address) => Bind<PfnVkCreateSampler>(address);
    internal static PfnVkDestroySampler BindPfnVkDestroySampler(nint address) => Bind<PfnVkDestroySampler>(address);
    internal static PfnVkCreateDescriptorSetLayout BindPfnVkCreateDescriptorSetLayout(nint address) => Bind<PfnVkCreateDescriptorSetLayout>(address);
    internal static PfnVkDestroyDescriptorSetLayout BindPfnVkDestroyDescriptorSetLayout(nint address) => Bind<PfnVkDestroyDescriptorSetLayout>(address);
    internal static PfnVkCreateDescriptorPool BindPfnVkCreateDescriptorPool(nint address) => Bind<PfnVkCreateDescriptorPool>(address);
    internal static PfnVkDestroyDescriptorPool BindPfnVkDestroyDescriptorPool(nint address) => Bind<PfnVkDestroyDescriptorPool>(address);
    internal static PfnVkAllocateDescriptorSets BindPfnVkAllocateDescriptorSets(nint address) => Bind<PfnVkAllocateDescriptorSets>(address);
    internal static PfnVkFreeDescriptorSets BindPfnVkFreeDescriptorSets(nint address) => Bind<PfnVkFreeDescriptorSets>(address);
    internal static PfnVkUpdateDescriptorSets BindPfnVkUpdateDescriptorSets(nint address) => Bind<PfnVkUpdateDescriptorSets>(address);
    internal static PfnVkCreateRenderPass BindPfnVkCreateRenderPass(nint address) => Bind<PfnVkCreateRenderPass>(address);
    internal static PfnVkDestroyRenderPass BindPfnVkDestroyRenderPass(nint address) => Bind<PfnVkDestroyRenderPass>(address);
    internal static PfnVkCreateFramebuffer BindPfnVkCreateFramebuffer(nint address) => Bind<PfnVkCreateFramebuffer>(address);
    internal static PfnVkDestroyFramebuffer BindPfnVkDestroyFramebuffer(nint address) => Bind<PfnVkDestroyFramebuffer>(address);
    internal static PfnVkCreateShaderModule BindPfnVkCreateShaderModule(nint address) => Bind<PfnVkCreateShaderModule>(address);
    internal static PfnVkDestroyShaderModule BindPfnVkDestroyShaderModule(nint address) => Bind<PfnVkDestroyShaderModule>(address);
    internal static PfnVkCreatePipelineLayout BindPfnVkCreatePipelineLayout(nint address) => Bind<PfnVkCreatePipelineLayout>(address);
    internal static PfnVkDestroyPipelineLayout BindPfnVkDestroyPipelineLayout(nint address) => Bind<PfnVkDestroyPipelineLayout>(address);
    internal static PfnVkCreateGraphicsPipelines BindPfnVkCreateGraphicsPipelines(nint address) => Bind<PfnVkCreateGraphicsPipelines>(address);
    internal static PfnVkDestroyPipeline BindPfnVkDestroyPipeline(nint address) => Bind<PfnVkDestroyPipeline>(address);
    internal static PfnVkCmdPipelineBarrier BindPfnVkCmdPipelineBarrier(nint address) => Bind<PfnVkCmdPipelineBarrier>(address);
    internal static PfnVkCreateComputePipelines BindPfnVkCreateComputePipelines(nint address) => Bind<PfnVkCreateComputePipelines>(address);
    internal static PfnVkCmdDispatch BindPfnVkCmdDispatch(nint address) => Bind<PfnVkCmdDispatch>(address);
    internal static PfnVkCmdCopyBuffer BindPfnVkCmdCopyBuffer(nint address) => Bind<PfnVkCmdCopyBuffer>(address);
    internal static PfnVkCmdCopyBufferToImage BindPfnVkCmdCopyBufferToImage(nint address) => Bind<PfnVkCmdCopyBufferToImage>(address);
    internal static PfnVkCmdCopyImageToBuffer BindPfnVkCmdCopyImageToBuffer(nint address) => Bind<PfnVkCmdCopyImageToBuffer>(address);
    internal static PfnVkCmdBeginRenderPass BindPfnVkCmdBeginRenderPass(nint address) => Bind<PfnVkCmdBeginRenderPass>(address);
    internal static PfnVkCmdEndRenderPass BindPfnVkCmdEndRenderPass(nint address) => Bind<PfnVkCmdEndRenderPass>(address);
    internal static PfnVkCmdClearAttachments BindPfnVkCmdClearAttachments(nint address) => Bind<PfnVkCmdClearAttachments>(address);
    internal static PfnVkCmdSetViewport BindPfnVkCmdSetViewport(nint address) => Bind<PfnVkCmdSetViewport>(address);
    internal static PfnVkCmdSetScissor BindPfnVkCmdSetScissor(nint address) => Bind<PfnVkCmdSetScissor>(address);
    internal static PfnVkCmdBindPipeline BindPfnVkCmdBindPipeline(nint address) => Bind<PfnVkCmdBindPipeline>(address);
    internal static PfnVkCmdBindDescriptorSets BindPfnVkCmdBindDescriptorSets(nint address) => Bind<PfnVkCmdBindDescriptorSets>(address);
    internal static PfnVkCmdBindVertexBuffers BindPfnVkCmdBindVertexBuffers(nint address) => Bind<PfnVkCmdBindVertexBuffers>(address);
    internal static PfnVkCmdBindIndexBuffer BindPfnVkCmdBindIndexBuffer(nint address) => Bind<PfnVkCmdBindIndexBuffer>(address);
    internal static PfnVkCmdPushConstants BindPfnVkCmdPushConstants(nint address) => Bind<PfnVkCmdPushConstants>(address);
    internal static PfnVkCmdDraw BindPfnVkCmdDraw(nint address) => Bind<PfnVkCmdDraw>(address);
    internal static PfnVkCmdDrawIndexed BindPfnVkCmdDrawIndexed(nint address) => Bind<PfnVkCmdDrawIndexed>(address);
    internal static PfnVkGetPhysicalDeviceFeatures2KHR BindPfnVkGetPhysicalDeviceFeatures2KHR(nint address) => Bind<PfnVkGetPhysicalDeviceFeatures2KHR>(address);
    internal static PfnVkGetPhysicalDeviceMemoryProperties2KHR BindPfnVkGetPhysicalDeviceMemoryProperties2KHR(nint address) => Bind<PfnVkGetPhysicalDeviceMemoryProperties2KHR>(address);
#else
    internal static PfnVkGetInstanceProcAddr BindPfnVkGetInstanceProcAddr(nint address) => (PfnVkGetInstanceProcAddr)address;
    internal static PfnVkCreateInstance BindPfnVkCreateInstance(nint address) => (PfnVkCreateInstance)address;
    internal static PfnVkDestroyInstance BindPfnVkDestroyInstance(nint address) => (PfnVkDestroyInstance)address;
    internal static PfnVkEnumerateInstanceExtensionProperties BindPfnVkEnumerateInstanceExtensionProperties(nint address) => (PfnVkEnumerateInstanceExtensionProperties)address;
    internal static PfnVkEnumeratePhysicalDevices BindPfnVkEnumeratePhysicalDevices(nint address) => (PfnVkEnumeratePhysicalDevices)address;
    internal static PfnVkGetPhysicalDeviceQueueFamilyProperties BindPfnVkGetPhysicalDeviceQueueFamilyProperties(nint address) => (PfnVkGetPhysicalDeviceQueueFamilyProperties)address;
    internal static PfnVkGetPhysicalDeviceMemoryProperties BindPfnVkGetPhysicalDeviceMemoryProperties(nint address) => (PfnVkGetPhysicalDeviceMemoryProperties)address;
    internal static PfnVkGetPhysicalDeviceFormatProperties BindPfnVkGetPhysicalDeviceFormatProperties(nint address) => (PfnVkGetPhysicalDeviceFormatProperties)address;
    internal static PfnVkGetPhysicalDeviceImageFormatProperties BindPfnVkGetPhysicalDeviceImageFormatProperties(nint address) => (PfnVkGetPhysicalDeviceImageFormatProperties)address;
    internal static PfnVkGetPhysicalDeviceFeatures BindPfnVkGetPhysicalDeviceFeatures(nint address) => (PfnVkGetPhysicalDeviceFeatures)address;
    internal static PfnVkGetPhysicalDeviceProperties BindPfnVkGetPhysicalDeviceProperties(nint address) => (PfnVkGetPhysicalDeviceProperties)address;
    internal static PfnVkEnumerateDeviceExtensionProperties BindPfnVkEnumerateDeviceExtensionProperties(nint address) => (PfnVkEnumerateDeviceExtensionProperties)address;
    internal static PfnVkCreateDevice BindPfnVkCreateDevice(nint address) => (PfnVkCreateDevice)address;
    internal static PfnVkDestroySurfaceKHR BindPfnVkDestroySurfaceKHR(nint address) => (PfnVkDestroySurfaceKHR)address;
    internal static PfnVkGetPhysicalDeviceSurfaceSupportKHR BindPfnVkGetPhysicalDeviceSurfaceSupportKHR(nint address) => (PfnVkGetPhysicalDeviceSurfaceSupportKHR)address;
    internal static PfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR BindPfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR(nint address) => (PfnVkGetPhysicalDeviceSurfaceCapabilitiesKHR)address;
    internal static PfnVkGetPhysicalDeviceSurfaceFormatsKHR BindPfnVkGetPhysicalDeviceSurfaceFormatsKHR(nint address) => (PfnVkGetPhysicalDeviceSurfaceFormatsKHR)address;
    internal static PfnVkGetPhysicalDeviceSurfacePresentModesKHR BindPfnVkGetPhysicalDeviceSurfacePresentModesKHR(nint address) => (PfnVkGetPhysicalDeviceSurfacePresentModesKHR)address;
    internal static PfnVkDestroyDevice BindPfnVkDestroyDevice(nint address) => (PfnVkDestroyDevice)address;
    internal static PfnVkGetDeviceQueue BindPfnVkGetDeviceQueue(nint address) => (PfnVkGetDeviceQueue)address;
    internal static PfnVkDeviceWaitIdle BindPfnVkDeviceWaitIdle(nint address) => (PfnVkDeviceWaitIdle)address;
    internal static PfnVkQueueWaitIdle BindPfnVkQueueWaitIdle(nint address) => (PfnVkQueueWaitIdle)address;
    internal static PfnVkCreateSwapchainKHR BindPfnVkCreateSwapchainKHR(nint address) => (PfnVkCreateSwapchainKHR)address;
    internal static PfnVkDestroySwapchainKHR BindPfnVkDestroySwapchainKHR(nint address) => (PfnVkDestroySwapchainKHR)address;
    internal static PfnVkGetSwapchainImagesKHR BindPfnVkGetSwapchainImagesKHR(nint address) => (PfnVkGetSwapchainImagesKHR)address;
    internal static PfnVkAcquireNextImageKHR BindPfnVkAcquireNextImageKHR(nint address) => (PfnVkAcquireNextImageKHR)address;
    internal static PfnVkQueuePresentKHR BindPfnVkQueuePresentKHR(nint address) => (PfnVkQueuePresentKHR)address;
    internal static PfnVkCreateCommandPool BindPfnVkCreateCommandPool(nint address) => (PfnVkCreateCommandPool)address;
    internal static PfnVkDestroyCommandPool BindPfnVkDestroyCommandPool(nint address) => (PfnVkDestroyCommandPool)address;
    internal static PfnVkResetCommandPool BindPfnVkResetCommandPool(nint address) => (PfnVkResetCommandPool)address;
    internal static PfnVkAllocateCommandBuffers BindPfnVkAllocateCommandBuffers(nint address) => (PfnVkAllocateCommandBuffers)address;
    internal static PfnVkBeginCommandBuffer BindPfnVkBeginCommandBuffer(nint address) => (PfnVkBeginCommandBuffer)address;
    internal static PfnVkEndCommandBuffer BindPfnVkEndCommandBuffer(nint address) => (PfnVkEndCommandBuffer)address;
    internal static PfnVkQueueSubmit BindPfnVkQueueSubmit(nint address) => (PfnVkQueueSubmit)address;
    internal static PfnVkCreateFence BindPfnVkCreateFence(nint address) => (PfnVkCreateFence)address;
    internal static PfnVkDestroyFence BindPfnVkDestroyFence(nint address) => (PfnVkDestroyFence)address;
    internal static PfnVkWaitForFences BindPfnVkWaitForFences(nint address) => (PfnVkWaitForFences)address;
    internal static PfnVkResetFences BindPfnVkResetFences(nint address) => (PfnVkResetFences)address;
    internal static PfnVkCreateSemaphore BindPfnVkCreateSemaphore(nint address) => (PfnVkCreateSemaphore)address;
    internal static PfnVkDestroySemaphore BindPfnVkDestroySemaphore(nint address) => (PfnVkDestroySemaphore)address;
    internal static PfnVkCreateBuffer BindPfnVkCreateBuffer(nint address) => (PfnVkCreateBuffer)address;
    internal static PfnVkDestroyBuffer BindPfnVkDestroyBuffer(nint address) => (PfnVkDestroyBuffer)address;
    internal static PfnVkGetBufferMemoryRequirements BindPfnVkGetBufferMemoryRequirements(nint address) => (PfnVkGetBufferMemoryRequirements)address;
    internal static PfnVkCreateImage BindPfnVkCreateImage(nint address) => (PfnVkCreateImage)address;
    internal static PfnVkDestroyImage BindPfnVkDestroyImage(nint address) => (PfnVkDestroyImage)address;
    internal static PfnVkGetImageMemoryRequirements BindPfnVkGetImageMemoryRequirements(nint address) => (PfnVkGetImageMemoryRequirements)address;
    internal static PfnVkAllocateMemory BindPfnVkAllocateMemory(nint address) => (PfnVkAllocateMemory)address;
    internal static PfnVkFreeMemory BindPfnVkFreeMemory(nint address) => (PfnVkFreeMemory)address;
    internal static PfnVkBindBufferMemory BindPfnVkBindBufferMemory(nint address) => (PfnVkBindBufferMemory)address;
    internal static PfnVkBindImageMemory BindPfnVkBindImageMemory(nint address) => (PfnVkBindImageMemory)address;
    internal static PfnVkMapMemory BindPfnVkMapMemory(nint address) => (PfnVkMapMemory)address;
    internal static PfnVkUnmapMemory BindPfnVkUnmapMemory(nint address) => (PfnVkUnmapMemory)address;
    internal static PfnVkFlushMappedMemoryRanges BindPfnVkFlushMappedMemoryRanges(nint address) => (PfnVkFlushMappedMemoryRanges)address;
    internal static PfnVkInvalidateMappedMemoryRanges BindPfnVkInvalidateMappedMemoryRanges(nint address) => (PfnVkInvalidateMappedMemoryRanges)address;
    internal static PfnVkCreateImageView BindPfnVkCreateImageView(nint address) => (PfnVkCreateImageView)address;
    internal static PfnVkDestroyImageView BindPfnVkDestroyImageView(nint address) => (PfnVkDestroyImageView)address;
    internal static PfnVkCreateSampler BindPfnVkCreateSampler(nint address) => (PfnVkCreateSampler)address;
    internal static PfnVkDestroySampler BindPfnVkDestroySampler(nint address) => (PfnVkDestroySampler)address;
    internal static PfnVkCreateDescriptorSetLayout BindPfnVkCreateDescriptorSetLayout(nint address) => (PfnVkCreateDescriptorSetLayout)address;
    internal static PfnVkDestroyDescriptorSetLayout BindPfnVkDestroyDescriptorSetLayout(nint address) => (PfnVkDestroyDescriptorSetLayout)address;
    internal static PfnVkCreateDescriptorPool BindPfnVkCreateDescriptorPool(nint address) => (PfnVkCreateDescriptorPool)address;
    internal static PfnVkDestroyDescriptorPool BindPfnVkDestroyDescriptorPool(nint address) => (PfnVkDestroyDescriptorPool)address;
    internal static PfnVkAllocateDescriptorSets BindPfnVkAllocateDescriptorSets(nint address) => (PfnVkAllocateDescriptorSets)address;
    internal static PfnVkFreeDescriptorSets BindPfnVkFreeDescriptorSets(nint address) => (PfnVkFreeDescriptorSets)address;
    internal static PfnVkUpdateDescriptorSets BindPfnVkUpdateDescriptorSets(nint address) => (PfnVkUpdateDescriptorSets)address;
    internal static PfnVkCreateRenderPass BindPfnVkCreateRenderPass(nint address) => (PfnVkCreateRenderPass)address;
    internal static PfnVkDestroyRenderPass BindPfnVkDestroyRenderPass(nint address) => (PfnVkDestroyRenderPass)address;
    internal static PfnVkCreateFramebuffer BindPfnVkCreateFramebuffer(nint address) => (PfnVkCreateFramebuffer)address;
    internal static PfnVkDestroyFramebuffer BindPfnVkDestroyFramebuffer(nint address) => (PfnVkDestroyFramebuffer)address;
    internal static PfnVkCreateShaderModule BindPfnVkCreateShaderModule(nint address) => (PfnVkCreateShaderModule)address;
    internal static PfnVkDestroyShaderModule BindPfnVkDestroyShaderModule(nint address) => (PfnVkDestroyShaderModule)address;
    internal static PfnVkCreatePipelineLayout BindPfnVkCreatePipelineLayout(nint address) => (PfnVkCreatePipelineLayout)address;
    internal static PfnVkDestroyPipelineLayout BindPfnVkDestroyPipelineLayout(nint address) => (PfnVkDestroyPipelineLayout)address;
    internal static PfnVkCreateGraphicsPipelines BindPfnVkCreateGraphicsPipelines(nint address) => (PfnVkCreateGraphicsPipelines)address;
    internal static PfnVkDestroyPipeline BindPfnVkDestroyPipeline(nint address) => (PfnVkDestroyPipeline)address;
    internal static PfnVkCmdPipelineBarrier BindPfnVkCmdPipelineBarrier(nint address) => (PfnVkCmdPipelineBarrier)address;
    internal static PfnVkCreateComputePipelines BindPfnVkCreateComputePipelines(nint address) => (PfnVkCreateComputePipelines)address;
    internal static PfnVkCmdDispatch BindPfnVkCmdDispatch(nint address) => (PfnVkCmdDispatch)address;
    internal static PfnVkCmdCopyBuffer BindPfnVkCmdCopyBuffer(nint address) => (PfnVkCmdCopyBuffer)address;
    internal static PfnVkCmdCopyBufferToImage BindPfnVkCmdCopyBufferToImage(nint address) => (PfnVkCmdCopyBufferToImage)address;
    internal static PfnVkCmdCopyImageToBuffer BindPfnVkCmdCopyImageToBuffer(nint address) => (PfnVkCmdCopyImageToBuffer)address;
    internal static PfnVkCmdBeginRenderPass BindPfnVkCmdBeginRenderPass(nint address) => (PfnVkCmdBeginRenderPass)address;
    internal static PfnVkCmdEndRenderPass BindPfnVkCmdEndRenderPass(nint address) => (PfnVkCmdEndRenderPass)address;
    internal static PfnVkCmdClearAttachments BindPfnVkCmdClearAttachments(nint address) => (PfnVkCmdClearAttachments)address;
    internal static PfnVkCmdSetViewport BindPfnVkCmdSetViewport(nint address) => (PfnVkCmdSetViewport)address;
    internal static PfnVkCmdSetScissor BindPfnVkCmdSetScissor(nint address) => (PfnVkCmdSetScissor)address;
    internal static PfnVkCmdBindPipeline BindPfnVkCmdBindPipeline(nint address) => (PfnVkCmdBindPipeline)address;
    internal static PfnVkCmdBindDescriptorSets BindPfnVkCmdBindDescriptorSets(nint address) => (PfnVkCmdBindDescriptorSets)address;
    internal static PfnVkCmdBindVertexBuffers BindPfnVkCmdBindVertexBuffers(nint address) => (PfnVkCmdBindVertexBuffers)address;
    internal static PfnVkCmdBindIndexBuffer BindPfnVkCmdBindIndexBuffer(nint address) => (PfnVkCmdBindIndexBuffer)address;
    internal static PfnVkCmdPushConstants BindPfnVkCmdPushConstants(nint address) => (PfnVkCmdPushConstants)address;
    internal static PfnVkCmdDraw BindPfnVkCmdDraw(nint address) => (PfnVkCmdDraw)address;
    internal static PfnVkCmdDrawIndexed BindPfnVkCmdDrawIndexed(nint address) => (PfnVkCmdDrawIndexed)address;
    internal static PfnVkGetPhysicalDeviceFeatures2KHR BindPfnVkGetPhysicalDeviceFeatures2KHR(nint address) => (PfnVkGetPhysicalDeviceFeatures2KHR)address;
    internal static PfnVkGetPhysicalDeviceMemoryProperties2KHR BindPfnVkGetPhysicalDeviceMemoryProperties2KHR(nint address) => (PfnVkGetPhysicalDeviceMemoryProperties2KHR)address;
#endif
}
