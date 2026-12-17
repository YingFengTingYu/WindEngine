#import <MetalKit/MetalKit.h>

void WindMetalRelease(const void *value)
{
    CFRelease(value);
}
int WindMetalIsMain(void)
{
    return NSThread.isMainThread;
}

// Metal validation can abort on unsupported formats before newTextureWithDescriptor: returns.
int WindDeviceSupportsFormat(id<MTLDevice> device, MTLPixelFormat format)
{
    if (format >= MTLPixelFormatBC1_RGBA && format <= MTLPixelFormatBC7_RGBAUnorm_sRGB)
        return device.supportsBCTextureCompression;
    if (format >= MTLPixelFormatASTC_4x4_HDR && format <= MTLPixelFormatASTC_12x12_HDR)
        return [device supportsFamily:MTLGPUFamilyApple6];
#if TARGET_OS_SIMULATOR
    if (format >= MTLPixelFormatB5G6R5Unorm && format <= MTLPixelFormatABGR4Unorm)
        return 0;
#endif
    // Use WindEngine's RGBA conversion for legacy PowerVR formats.
    if (format >= 160 && format <= 167)
        return 0;
    return format != MTLPixelFormatInvalid;
}

uint64_t WindDeviceRecommendedMaxWorkingSetSize(id<MTLDevice> self)
{
    return self.recommendedMaxWorkingSetSize;
}
uint64_t WindDeviceCurrentAllocatedSize(id<MTLDevice> self)
{
    return self.currentAllocatedSize;
}
MTLSize WindDeviceMaxThreadsPerThreadgroup(id<MTLDevice> self)
{
    return self.maxThreadsPerThreadgroup;
}
int WindDeviceSupportsFamily(id<MTLDevice> self, MTLGPUFamily family)
{
    return [self supportsFamily:family];
}
int WindDeviceSupportsTextureSampleCount(id<MTLDevice> self, NSUInteger count)
{
    return [self supportsTextureSampleCount:count];
}
const void *WindDeviceCreateCommandQueue(id<MTLDevice> self)
{
    return CFBridgingRetain([self newCommandQueue]);
}
const void *WindDeviceCreateBuffer(id<MTLDevice> self, NSUInteger size, MTLResourceOptions options)
{
    return CFBridgingRetain([self newBufferWithLength:size options:options]);
}
const void *WindDeviceCreateTexture(id<MTLDevice> self, MTLTextureDescriptor *descriptor)
{
    return CFBridgingRetain([self newTextureWithDescriptor:descriptor]);
}
const void *WindDeviceCreateLibrary(id<MTLDevice> self, const char *source, MTLCompileOptions *options,
                                    const char **message)
{
    NSError *error = nil;
    id result = [self newLibraryWithSource:@(source) options:options error:&error];
    *message = error.localizedDescription.UTF8String;
    return CFBridgingRetain(result);
}
const void *WindDeviceCreateRenderPipelineState(id<MTLDevice> self, MTLRenderPipelineDescriptor *descriptor,
                                                const char **message)
{
    NSError *error = nil;
    id result = [self newRenderPipelineStateWithDescriptor:descriptor error:&error];
    *message = error.localizedDescription.UTF8String;
    return CFBridgingRetain(result);
}
const void *WindDeviceCreateComputePipelineState(id<MTLDevice> self, id<MTLFunction> function, const char **message)
{
    NSError *error = nil;
    id result = [self newComputePipelineStateWithFunction:function error:&error];
    *message = error.localizedDescription.UTF8String;
    return CFBridgingRetain(result);
}
const void *WindDeviceCreateDepthStencilState(id<MTLDevice> self, MTLDepthStencilDescriptor *descriptor)
{
    return CFBridgingRetain([self newDepthStencilStateWithDescriptor:descriptor]);
}
const void *WindDeviceCreateSamplerState(id<MTLDevice> self, MTLSamplerDescriptor *descriptor)
{
    return CFBridgingRetain([self newSamplerStateWithDescriptor:descriptor]);
}

const void *WindLibraryCreateFunction(id<MTLLibrary> self, const char *name)
{
    return CFBridgingRetain([self newFunctionWithName:@(name)]);
}

NSUInteger WindComputePipelineStateMaxTotalThreadsPerThreadgroup(id<MTLComputePipelineState> self)
{
    return self.maxTotalThreadsPerThreadgroup;
}

void *WindBufferContents(id<MTLBuffer> self)
{
    return self.contents;
}
NSUInteger WindBufferLength(id<MTLBuffer> self)
{
    return self.length;
}

NSUInteger WindTextureWidth(id<MTLTexture> self)
{
    return self.width;
}
NSUInteger WindTextureHeight(id<MTLTexture> self)
{
    return self.height;
}
void WindTextureReplaceRegion(id<MTLTexture> self, MTLRegion region, NSUInteger level, NSInteger bytes,
                              NSUInteger pitch)
{
    [self replaceRegion:region mipmapLevel:level withBytes:(const void *)bytes bytesPerRow:pitch];
}

const void *WindMTKViewCurrentDrawable(MTKView *self)
{
    return CFBridgingRetain(self.currentDrawable);
}
const void *WindMTKViewDevice(MTKView *self)
{
    return CFBridgingRetain(self.device);
}

const void *WindDrawableTexture(id<MTLDrawable> self)
{
    return CFBridgingRetain(((id<CAMetalDrawable>)self).texture);
}

const void *WindCommandQueueCommandBuffer(id<MTLCommandQueue> self)
{
    return CFBridgingRetain([self commandBuffer]);
}

const void *WindCommandBufferBlitCommandEncoder(id<MTLCommandBuffer> self)
{
    return CFBridgingRetain(self.blitCommandEncoder);
}
const void *WindCommandBufferComputeCommandEncoder(id<MTLCommandBuffer> self)
{
    return CFBridgingRetain(self.computeCommandEncoder);
}
MTLCommandBufferStatus WindCommandBufferStatus(id<MTLCommandBuffer> self)
{
    return self.status;
}
const void *WindCommandBufferCreateRenderCommandEncoder(id<MTLCommandBuffer> self, MTLRenderPassDescriptor *descriptor)
{
    return CFBridgingRetain([self renderCommandEncoderWithDescriptor:descriptor]);
}
void WindCommandBufferPresentDrawable(id<MTLCommandBuffer> self, id<MTLDrawable> drawable)
{
    [self presentDrawable:drawable];
}
void WindCommandBufferCommit(id<MTLCommandBuffer> self)
{
    [self commit];
}
void WindCommandBufferWaitUntilCompleted(id<MTLCommandBuffer> self)
{
    [self waitUntilCompleted];
}
const char *WindMetalError(id<MTLCommandBuffer> command)
{
    return command.error.localizedDescription.UTF8String;
}
void WindMetalCompleted(id<MTLCommandBuffer> command, void (*callback)(void *), void *context)
{
    [command addCompletedHandler:^(id<MTLCommandBuffer> completed) {
      callback(context);
    }];
}

void WindRenderCommandEncoderSetViewport(id<MTLRenderCommandEncoder> self, MTLViewport value)
{
    [self setViewport:value];
}
void WindRenderCommandEncoderSetScissorRect(id<MTLRenderCommandEncoder> self, MTLScissorRect value)
{
    [self setScissorRect:value];
}
void WindRenderCommandEncoderSetDepthStencilState(id<MTLRenderCommandEncoder> self, id<MTLDepthStencilState> value)
{
    [self setDepthStencilState:value];
}
void WindRenderCommandEncoderSetRenderPipelineState(id<MTLRenderCommandEncoder> self, id<MTLRenderPipelineState> value)
{
    [self setRenderPipelineState:value];
}
void WindRenderCommandEncoderSetVertexBuffer(id<MTLRenderCommandEncoder> self, id<MTLBuffer> buffer, NSUInteger offset,
                                             NSUInteger slot)
{
    [self setVertexBuffer:buffer offset:offset atIndex:slot];
}
void WindRenderCommandEncoderSetFragmentTexture(id<MTLRenderCommandEncoder> self, id<MTLTexture> texture,
                                                NSUInteger slot)
{
    [self setFragmentTexture:texture atIndex:slot];
}
void WindRenderCommandEncoderSetFragmentSamplerState(id<MTLRenderCommandEncoder> self, id<MTLSamplerState> sampler,
                                                     NSUInteger slot)
{
    [self setFragmentSamplerState:sampler atIndex:slot];
}
void WindRenderCommandEncoderSetVertexBytes(id<MTLRenderCommandEncoder> self, NSInteger bytes, NSUInteger length,
                                            NSUInteger slot)
{
    [self setVertexBytes:(const void *)bytes length:length atIndex:slot];
}
void WindRenderCommandEncoderSetFragmentBytes(id<MTLRenderCommandEncoder> self, NSInteger bytes, NSUInteger length,
                                              NSUInteger slot)
{
    [self setFragmentBytes:(const void *)bytes length:length atIndex:slot];
}
void WindRenderCommandEncoderDrawIndexedPrimitives(id<MTLRenderCommandEncoder> self, MTLPrimitiveType type,
                                                   NSUInteger count, MTLIndexType indices, id<MTLBuffer> buffer,
                                                   NSUInteger offset, NSUInteger instances)
{
    [self drawIndexedPrimitives:type
                     indexCount:count
                      indexType:indices
                    indexBuffer:buffer
              indexBufferOffset:offset
                  instanceCount:instances];
}
void WindRenderCommandEncoderDrawPrimitives(id<MTLRenderCommandEncoder> self, MTLPrimitiveType type, NSUInteger first,
                                            NSUInteger count)
{
    [self drawPrimitives:type vertexStart:first vertexCount:count];
}
void WindRenderCommandEncoderEndEncoding(id<MTLRenderCommandEncoder> self)
{
    [self endEncoding];
}

void WindComputeCommandEncoderSetComputePipelineState(id<MTLComputeCommandEncoder> self,
                                                      id<MTLComputePipelineState> state)
{
    [self setComputePipelineState:state];
}
void WindComputeCommandEncoderSetTexture(id<MTLComputeCommandEncoder> self, id<MTLTexture> texture, NSUInteger index)
{
    [self setTexture:texture atIndex:index];
}
void WindComputeCommandEncoderSetBuffer(id<MTLComputeCommandEncoder> self, id<MTLBuffer> buffer, NSUInteger offset,
                                        NSUInteger index)
{
    [self setBuffer:buffer offset:offset atIndex:index];
}
void WindComputeCommandEncoderDispatchThreadgroups(id<MTLComputeCommandEncoder> self, MTLSize count, MTLSize size)
{
    [self dispatchThreadgroups:count threadsPerThreadgroup:size];
}
void WindComputeCommandEncoderEndEncoding(id<MTLComputeCommandEncoder> self)
{
    [self endEncoding];
}

void WindBlitCommandEncoderCopyFromBuffer(id<MTLBlitCommandEncoder> self, id<MTLBuffer> src, NSUInteger offset,
                                          id<MTLBuffer> dest, NSUInteger dst, NSUInteger size)
{
    [self copyFromBuffer:src sourceOffset:offset toBuffer:dest destinationOffset:dst size:size];
}
void WindBlitCommandEncoderCopyFromBufferToTexture(id<MTLBlitCommandEncoder> self, id<MTLBuffer> src, NSUInteger offset,
                                                   NSUInteger row, NSUInteger image, MTLSize size, id<MTLTexture> dest,
                                                   NSUInteger slice, NSUInteger level, MTLOrigin origin)
{
    [self copyFromBuffer:src
               sourceOffset:offset
          sourceBytesPerRow:row
        sourceBytesPerImage:image
                 sourceSize:size
                  toTexture:dest
           destinationSlice:slice
           destinationLevel:level
          destinationOrigin:origin];
}
void WindBlitCommandEncoderCopyFromTexture(id<MTLBlitCommandEncoder> self, id<MTLTexture> src, NSUInteger slice,
                                           NSUInteger level, MTLOrigin origin, MTLSize size, id<MTLBuffer> dest,
                                           NSUInteger offset, NSUInteger row, NSUInteger image)
{
    [self copyFromTexture:src
                     sourceSlice:slice
                     sourceLevel:level
                    sourceOrigin:origin
                      sourceSize:size
                        toBuffer:dest
               destinationOffset:offset
          destinationBytesPerRow:row
        destinationBytesPerImage:image];
}
void WindBlitCommandEncoderEndEncoding(id<MTLBlitCommandEncoder> self)
{
    [self endEncoding];
}

const void *WindTextureDescriptorCreateTexture2DDescriptor(MTLPixelFormat format, NSUInteger width, NSUInteger height,
                                                           int mipmaps)
{
    return CFBridgingRetain([MTLTextureDescriptor texture2DDescriptorWithPixelFormat:format
                                                                               width:width
                                                                              height:height
                                                                           mipmapped:mipmaps]);
}
void WindTextureDescriptorSetMipmapLevelCount(MTLTextureDescriptor *self, NSUInteger value)
{
    self.mipmapLevelCount = value;
}
void WindTextureDescriptorSetStorageMode(MTLTextureDescriptor *self, MTLStorageMode value)
{
    self.storageMode = value;
}
MTLTextureUsage WindTextureDescriptorGetUsage(MTLTextureDescriptor *self)
{
    return self.usage;
}
void WindTextureDescriptorSetUsage(MTLTextureDescriptor *self, MTLTextureUsage value)
{
    self.usage = value;
}
void WindTextureDescriptorSetTextureType(MTLTextureDescriptor *self, MTLTextureType value)
{
    self.textureType = value;
}
void WindTextureDescriptorSetSampleCount(MTLTextureDescriptor *self, NSUInteger value)
{
    self.sampleCount = value;
}

const void *WindNewMTLCompileOptions(void)
{
    return CFBridgingRetain([MTLCompileOptions new]);
}

const void *WindNewMTLDepthStencilDescriptor(void)
{
    return CFBridgingRetain([MTLDepthStencilDescriptor new]);
}
void WindDepthStencilDescriptorSetDepthCompareFunction(MTLDepthStencilDescriptor *self, MTLCompareFunction value)
{
    self.depthCompareFunction = value;
}
void WindDepthStencilDescriptorSetDepthWriteEnabled(MTLDepthStencilDescriptor *self, int value)
{
    self.depthWriteEnabled = value;
}

const void *WindNewMTLSamplerDescriptor(void)
{
    return CFBridgingRetain([MTLSamplerDescriptor new]);
}
void WindSamplerDescriptorSetMinFilter(MTLSamplerDescriptor *self, MTLSamplerMinMagFilter value)
{
    self.minFilter = value;
}
void WindSamplerDescriptorSetMagFilter(MTLSamplerDescriptor *self, MTLSamplerMinMagFilter value)
{
    self.magFilter = value;
}
void WindSamplerDescriptorSetMipFilter(MTLSamplerDescriptor *self, MTLSamplerMipFilter value)
{
    self.mipFilter = value;
}
void WindSamplerDescriptorSetSAddressMode(MTLSamplerDescriptor *self, MTLSamplerAddressMode value)
{
    self.sAddressMode = value;
}
void WindSamplerDescriptorSetTAddressMode(MTLSamplerDescriptor *self, MTLSamplerAddressMode value)
{
    self.tAddressMode = value;
}
void WindSamplerDescriptorSetNormalizedCoordinates(MTLSamplerDescriptor *self, int value)
{
    self.normalizedCoordinates = value;
}

const void *WindNewMTLVertexDescriptor(void)
{
    return CFBridgingRetain([MTLVertexDescriptor new]);
}

void WindMetalVertexAttributeSetFormat(MTLVertexDescriptor *self, NSInteger index, MTLVertexFormat value)
{
    self.attributes[index].format = value;
}
void WindMetalVertexAttributeSetOffset(MTLVertexDescriptor *self, NSInteger index, NSUInteger value)
{
    self.attributes[index].offset = value;
}
void WindMetalVertexAttributeSetBufferIndex(MTLVertexDescriptor *self, NSInteger index, NSUInteger value)
{
    self.attributes[index].bufferIndex = value;
}

void WindMetalLayoutSetStepFunction(MTLVertexDescriptor *self, NSInteger index, MTLVertexStepFunction value)
{
    self.layouts[index].stepFunction = value;
}
void WindMetalLayoutSetStride(MTLVertexDescriptor *self, NSInteger index, NSUInteger value)
{
    self.layouts[index].stride = value;
}

const void *WindNewMTLRenderPipelineDescriptor(void)
{
    return CFBridgingRetain([MTLRenderPipelineDescriptor new]);
}
void WindRenderPipelineDescriptorSetVertexFunction(MTLRenderPipelineDescriptor *self, id<MTLFunction> value)
{
    self.vertexFunction = value;
}
void WindRenderPipelineDescriptorSetFragmentFunction(MTLRenderPipelineDescriptor *self, id<MTLFunction> value)
{
    self.fragmentFunction = value;
}
void WindRenderPipelineDescriptorSetRasterSampleCount(MTLRenderPipelineDescriptor *self, NSUInteger value)
{
    self.rasterSampleCount = value;
}
void WindRenderPipelineDescriptorSetVertexDescriptor(MTLRenderPipelineDescriptor *self, MTLVertexDescriptor *value)
{
    self.vertexDescriptor = value;
}
void WindRenderPipelineDescriptorSetDepthAttachmentPixelFormat(MTLRenderPipelineDescriptor *self, MTLPixelFormat value)
{
    self.depthAttachmentPixelFormat = value;
}

void WindRenderPipelineColorAttachmentDescriptorSetPixelFormat(MTLRenderPipelineDescriptor *self, NSInteger index,
                                                               MTLPixelFormat value)
{
    self.colorAttachments[index].pixelFormat = value;
}
void WindRenderPipelineColorAttachmentDescriptorSetWriteMask(MTLRenderPipelineDescriptor *self, NSInteger index,
                                                             MTLColorWriteMask value)
{
    self.colorAttachments[index].writeMask = value;
}
void WindRenderPipelineColorAttachmentDescriptorSetBlendingEnabled(MTLRenderPipelineDescriptor *self, NSInteger index,
                                                                   int value)
{
    self.colorAttachments[index].blendingEnabled = value;
}
void WindRenderPipelineColorAttachmentDescriptorSetRgbBlendOperation(MTLRenderPipelineDescriptor *self, NSInteger index,
                                                                     MTLBlendOperation value)
{
    self.colorAttachments[index].rgbBlendOperation = value;
}
void WindRenderPipelineColorAttachmentDescriptorSetAlphaBlendOperation(MTLRenderPipelineDescriptor *self,
                                                                       NSInteger index, MTLBlendOperation value)
{
    self.colorAttachments[index].alphaBlendOperation = value;
}
void WindRenderPipelineColorAttachmentDescriptorSetSourceRgbBlendFactor(MTLRenderPipelineDescriptor *self,
                                                                        NSInteger index, MTLBlendFactor value)
{
    self.colorAttachments[index].sourceRGBBlendFactor = value;
}
void WindRenderPipelineColorAttachmentDescriptorSetDestinationRgbBlendFactor(MTLRenderPipelineDescriptor *self,
                                                                             NSInteger index, MTLBlendFactor value)
{
    self.colorAttachments[index].destinationRGBBlendFactor = value;
}
void WindRenderPipelineColorAttachmentDescriptorSetSourceAlphaBlendFactor(MTLRenderPipelineDescriptor *self,
                                                                          NSInteger index, MTLBlendFactor value)
{
    self.colorAttachments[index].sourceAlphaBlendFactor = value;
}
void WindRenderPipelineColorAttachmentDescriptorSetDestinationAlphaBlendFactor(MTLRenderPipelineDescriptor *self,
                                                                               NSInteger index, MTLBlendFactor value)
{
    self.colorAttachments[index].destinationAlphaBlendFactor = value;
}

const void *WindNewMTLRenderPassDescriptor(void)
{
    return CFBridgingRetain([MTLRenderPassDescriptor new]);
}

void WindRenderPassColorAttachmentDescriptorSetLoadAction(MTLRenderPassDescriptor *self, NSInteger index,
                                                          MTLLoadAction value)
{
    self.colorAttachments[index].loadAction = value;
}
void WindRenderPassColorAttachmentDescriptorSetStoreAction(MTLRenderPassDescriptor *self, NSInteger index,
                                                           MTLStoreAction value)
{
    self.colorAttachments[index].storeAction = value;
}
void WindRenderPassColorAttachmentDescriptorSetClearColor(MTLRenderPassDescriptor *self, NSInteger index,
                                                          MTLClearColor value)
{
    self.colorAttachments[index].clearColor = value;
}
void WindRenderPassColorAttachmentDescriptorSetResolveTexture(MTLRenderPassDescriptor *self, NSInteger index,
                                                              id<MTLTexture> value)
{
    self.colorAttachments[index].resolveTexture = value;
}
void WindRenderPassColorAttachmentDescriptorSetTexture(MTLRenderPassDescriptor *self, NSInteger index,
                                                       id<MTLTexture> value)
{
    self.colorAttachments[index].texture = value;
}

void WindMetalDepthAttachmentSetLoadAction(MTLRenderPassDescriptor *self, NSInteger index, MTLLoadAction value)
{
    self.depthAttachment.loadAction = value;
}
void WindMetalDepthAttachmentSetStoreAction(MTLRenderPassDescriptor *self, NSInteger index, MTLStoreAction value)
{
    self.depthAttachment.storeAction = value;
}
void WindMetalDepthAttachmentSetClearDepth(MTLRenderPassDescriptor *self, NSInteger index, double value)
{
    self.depthAttachment.clearDepth = value;
}
void WindMetalDepthAttachmentSetTexture(MTLRenderPassDescriptor *self, NSInteger index, id<MTLTexture> value)
{
    self.depthAttachment.texture = value;
}
