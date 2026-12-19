#include <switch/display/native_window.h>
#include <switch/kernel/svc.h>
#include <deko3d.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "../Shaders/Batch.h"
#include "../Shaders/Mesh.h"
#include "../Shaders/Skin.h"
#include "../Shaders/Instance.h"

// The managed driver owns all game images and batches. This bridge owns GPU
// memory and commands only; the Switch host owns the window and presentation.
enum
{
    COMMAND_SIZE = 2 * 1024 * 1024,
    DATA_SIZE = 8 * 1024 * 1024,
    UPLOAD_SIZE = 2 * 1024 * 1024,
    LARGE_UPLOAD_SLOTS = 8,
    LARGE_UPLOAD_BUDGET = 64 * 1024 * 1024,
    DESCRIPTORS = 16384,
    MAX_SKIN_JOINTS = 256,
    PALETTE_SIZE = 512 * 1024
};
// Public blend modes follow DrawMode. Replace is internal to texture copies.
enum
{
    BLEND_REPLACE = -1,
    BLEND_MULTIPLY = 2,
    BLEND_SCREEN = 3,
    BLEND_SOURCE_ALPHA_DESTINATION_ALPHA = 4
};
typedef struct TextureFormat
{
    DkImageFormat image_format;
    uint32_t block_width, block_height, bytes_per_block;
    bool reverse_components;
} TextureFormat;
typedef struct Texture
{
    DkMemBlock memory;
    DkImage image;
    DkMemBlock multisample_memory;
    DkImage multisample_image;
    bool multisample_dirty, multisample_depth_initialized;
    DkMemBlock depth_memory;
    DkImage depth_image;
    int width, height, descriptor, storage_descriptor, levels;
    TextureFormat storage;
    uint32_t format;
} Texture;
typedef struct Program
{
    DkMemBlock memory[2];
    DkShader shaders[2];
} Program;
typedef struct ComputeProgram
{
    DkMemBlock memory;
    DkShader shader;
} ComputeProgram;
typedef struct ComputeBuffer
{
    DkMemBlock memory;
    uint32_t size;
    bool uniform;
} ComputeBuffer;
typedef struct ComputeBinding
{
    uint32_t kind;
    uint32_t slot;
    void *resource;
} ComputeBinding;
typedef struct Mesh
{
    DkMemBlock vertices, indices;
    uint32_t vertex_size, index_count, joint_count;
    uint64_t last_draw_submission;
} Mesh;
static DkDevice device;
static DkQueue queue;
static DkCmdBuf commands;
static DkMemBlock command_memory, data_memory, upload_memory, descriptors, indices;
static DkSwapchain swapchain;
static Texture frames[2], *target, *fallback_texture;
static unsigned active_color_count = 1;
static Program *sprite, *mesh_program, *skinned_program, *instance_program;
static DkMemBlock palette_memory;
static uint32_t palette_offset;
static int slot = -1, error_state;
static DkMemBlock large_uploads[LARGE_UPLOAD_SLOTS];
static uint32_t large_upload_count, large_upload_bytes;
static uint32_t data_offset, upload_offset, command_count;
static uint64_t current_submission = 1;
static DkGpuAddr vertex_address;
static uint32_t vertex_size;
static bool uniform_valid;
static uint32_t uniform_offset;
static bool descriptor_used[DESCRIPTORS];
static bool descriptors_dirty;
static bool textures_dirty;

static void trace(const char *text)
{
    svcOutputDebugString(text, strlen(text));
#ifdef WIND_DK_PROBE
    FILE *log = fopen("sdmc:/deko3d-probe.log", "a");
    if (log)
    {
        fputs(text, log);
        fclose(log);
    }
#endif
}

void wind_dk_shutdown(void);
void wind_dk_program_destroy(Program *program);
int wind_dk_texture_read(Texture *texture, void *data, int size);
static int allocate_target_attachment(Texture *texture, DkImageFormat format, DkMsMode samples, DkMemBlock *memory, DkImage *image);

static void report(void *user, const char *context, DkResult result, const char *message)
{
    (void)user;
    char text[768];
    snprintf(text, sizeof(text), "[WIND-NX] deko3d %s (%u): %s\n", context, result, message);
    trace(text);
    fprintf(stderr, "[WIND-NX] deko3d %s (%u): %s\n", context, result, message);
    if (result != DkResult_Success)
    {
        error_state = 1;
    }
}

static DkMemBlock allocate(uint32_t size, uint32_t flags)
{
    if (!size || size > UINT32_MAX - DK_MEMBLOCK_ALIGNMENT)
    {
        return NULL;
    }
    DkMemBlockMaker maker;
    dkMemBlockMakerDefaults(&maker, device, (size + DK_MEMBLOCK_ALIGNMENT - 1) & ~(DK_MEMBLOCK_ALIGNMENT - 1));
    maker.flags = flags;
    return dkMemBlockCreate(&maker);
}

// Commands and staging have the same lifetime. Both existing submission paths
// wait for the queue before recycling the command arena.
static void release_large_uploads(void)
{
    while (large_upload_count) dkMemBlockDestroy(large_uploads[--large_upload_count]);
    large_upload_bytes = 0;
}

static void submit_wait(void)
{
    if (!commands || !queue)
    {
        return;
    }
    dkQueueSubmitCommands(queue, dkCmdBufFinishList(commands));
    dkQueueWaitIdle(queue);
    ++current_submission;
    palette_offset = 0;
    release_large_uploads();
    uniform_valid = false;
    dkCmdBufClear(commands);
    dkCmdBufAddMemory(commands, command_memory, 0, COMMAND_SIZE);
    upload_offset = 0;
    command_count = 0;
}

static uint32_t reserve_data(uint32_t size)
{
    size = (size + 255) & ~255U;
    if (size > DATA_SIZE)
    {
        return UINT32_MAX;
    }
    if (data_offset > DATA_SIZE - size)
    {
        submit_wait();
        data_offset = 0;
    }
    uint32_t offset = data_offset;
    data_offset += size;
    return offset;
}

// Raw pixel format values. Tile variants are untiled by the managed loader;
// their pixel packing is identical to the corresponding linear format.
static TextureFormat texture_format(uint32_t format)
{
    switch (format)
    {
    case 0:
        return (TextureFormat){DkImageFormat_RGBA8_Unorm, 1, 1, 4, false};
    case 6:
        return (TextureFormat){DkImageFormat_BGRA8_Unorm, 1, 1, 4, false};
    case 1:
    case 21:
        return (TextureFormat){DkImageFormat_RGBA4_Unorm, 1, 1, 2, true};
    case 2:
    case 22:
        return (TextureFormat){DkImageFormat_BGR565_Unorm, 1, 1, 2, false};
    case 3:
    case 23:
        // The SDK renamed A5BGR5_Unorm to A1BGR5_Unorm without changing this ABI slot.
        return (TextureFormat){(DkImageFormat)(DkImageFormat_BGR5A1_Unorm + 1), 1, 1, 2, false};
    case 32:
    case 33:
        return (TextureFormat){DkImageFormat_RGB_ETC2, 4, 4, 8, false};
    case 34:
        return (TextureFormat){DkImageFormat_RGBA_ETC2, 4, 4, 16, false};
    case 35:
        return (TextureFormat){DkImageFormat_RGB_BC1, 4, 4, 8, false};
    case 166:
        return (TextureFormat){DkImageFormat_RGBA_BC1, 4, 4, 8, false};
    case 36:
        return (TextureFormat){DkImageFormat_RGBA_BC2, 4, 4, 16, false};
    case 37:
        return (TextureFormat){DkImageFormat_RGBA_BC3, 4, 4, 16, false};
    case 165:
        return (TextureFormat){DkImageFormat_RGBA_BC7_Unorm, 4, 4, 16, false};
    case 160:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_4x4, 4, 4, 16, false};
    case 161:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_5x5, 5, 5, 16, false};
    case 162:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_6x6, 6, 6, 16, false};
    case 163:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_8x8, 8, 8, 16, false};
    case 167:
        return (TextureFormat){DkImageFormat_RGB_PTA_ETC2, 4, 4, 8, false};
    case 168:
        return (TextureFormat){DkImageFormat_RGBA_BC6H_UF16_Float, 4, 4, 16, false};
    case 169:
        return (TextureFormat){DkImageFormat_RGBA_BC6H_SF16_Float, 4, 4, 16, false};
    case 170:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_5x4, 5, 4, 16, false};
    case 171:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_6x5, 6, 5, 16, false};
    case 172:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_8x5, 8, 5, 16, false};
    case 173:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_8x6, 8, 6, 16, false};
    case 174:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_10x5, 10, 5, 16, false};
    case 175:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_10x6, 10, 6, 16, false};
    case 176:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_10x8, 10, 8, 16, false};
    case 177:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_10x10, 10, 10, 16, false};
    case 178:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_12x10, 12, 10, 16, false};
    case 179:
        return (TextureFormat){DkImageFormat_RGBA_ASTC_12x12, 12, 12, 16, false};
    case 180:
        return (TextureFormat){DkImageFormat_R_BC4_Unorm, 4, 4, 8, false};
    case 181:
        return (TextureFormat){DkImageFormat_RG_BC5_Unorm, 4, 4, 16, false};
    case 182:
        return (TextureFormat){DkImageFormat_R_ETC2_Unorm, 4, 4, 8, false};
    case 183:
        return (TextureFormat){DkImageFormat_RG_ETC2_Unorm, 4, 4, 16, false};
    default:
        return (TextureFormat){0};
    }
}

int wind_dk_texture_format_supported(uint32_t format)
{
    return texture_format(format).image_format != DkImageFormat_None;
}

static void update_texture_descriptor(Texture *texture)
{
    DkImageView view;
    dkImageViewDefaults(&view, &texture->image);
    if (texture->storage.reverse_components)
    {
        // Packed RGBA4444 stores R in bits 12..15 and A in bits 0..3.
        // deko3d RGBA4 has the opposite component order. Swizzle at sampling
        // time, keeping the original 16-bit pixels in staging and VRAM.
        view.swizzle[0] = DkImageSwizzle_Alpha;
        view.swizzle[1] = DkImageSwizzle_Blue;
        view.swizzle[2] = DkImageSwizzle_Green;
        view.swizzle[3] = DkImageSwizzle_Red;
    }
    DkImageDescriptor descriptor;
    dkImageDescriptorInitialize(&descriptor, &view, false, false);
    memcpy((char *)dkMemBlockGetCpuAddr(descriptors) + texture->descriptor * sizeof(descriptor), &descriptor,
           sizeof(descriptor));
    if (texture->storage_descriptor >= 0)
    {
        dkImageDescriptorInitialize(&descriptor, &view, true, false);
        memcpy((char *)dkMemBlockGetCpuAddr(descriptors) + texture->storage_descriptor * sizeof(descriptor),
               &descriptor, sizeof(descriptor));
    }
    descriptors_dirty = true;
}

static int create_image(Texture *texture, int width, int height, uint32_t format, uint32_t flags, int levels)
{
    DkImageLayoutMaker maker;
    dkImageLayoutMakerDefaults(&maker, device);
    texture->storage = texture_format(format);
    maker.format = texture->storage.image_format;
    if (maker.format == DkImageFormat_None)
    {
        return 0;
    }
    maker.mipLevels = (uint32_t)levels;
    maker.dimensions[0] = width;
    maker.dimensions[1] = height;
    maker.flags = flags;
    DkImageLayout layout;
    dkImageLayoutInitialize(&layout, &maker);
    uint64_t size = dkImageLayoutGetSize(&layout);
    if (size > UINT32_MAX)
    {
        return 0;
    }
    texture->memory =
        allocate((uint32_t)size, DkMemBlockFlags_GpuCached | DkMemBlockFlags_Image | DkMemBlockFlags_ZeroFillInit);
    if (!texture->memory)
    {
        return 0;
    }
    dkImageInitialize(&texture->image, &layout, texture->memory, 0);
    texture->width = width;
    texture->height = height;
    texture->levels = levels;
    texture->format = format;
    return !error_state;
}

static Texture *create_texture(int width, int height, uint32_t format, int render_target, int levels, bool storage)
{
    if (!device || width < 1 || height < 1 || width > 16384 || height > 16384 || levels < 1 || levels > 1 + (31 - __builtin_clz((unsigned)(width > height ? width : height))))
    {
        return NULL;
    }
    int id;
    for (id = 0; id < DESCRIPTORS && descriptor_used[id]; id++)
    {
    }
    if (id == DESCRIPTORS)
    {
        return NULL;
    }
    int storage_id = -1;
    if (storage)
    {
        for (storage_id = id + 1; storage_id < DESCRIPTORS && descriptor_used[storage_id]; storage_id++)
        {
        }
        if (storage_id == DESCRIPTORS) return NULL;
    }
    Texture *texture = calloc(1, sizeof(*texture));
    if (!texture)
    {
        return NULL;
    }
    uint32_t usage = (render_target ? DkImageFlags_UsageRender : 0) | (storage ? DkImageFlags_UsageLoadStore : 0);
    if (!create_image(texture, width, height, format, usage, levels))
    {
        if (texture->memory)
        {
            dkMemBlockDestroy(texture->memory);
        }
        free(texture);
        return NULL;
    }
    if (render_target == 2 &&
        (!allocate_target_attachment(texture, DkImageFormat_RGBA8_Unorm, DkMsMode_4x, &texture->multisample_memory, &texture->multisample_image) ||
         !allocate_target_attachment(texture, DkImageFormat_ZF32, DkMsMode_4x, &texture->depth_memory, &texture->depth_image)))
    {
        if (texture->depth_memory) dkMemBlockDestroy(texture->depth_memory);
        if (texture->multisample_memory) dkMemBlockDestroy(texture->multisample_memory);
        dkMemBlockDestroy(texture->memory);
        free(texture);
        return NULL;
    }
    texture->descriptor = id;
    texture->storage_descriptor = storage_id;
    descriptor_used[id] = true;
    if (storage_id >= 0) descriptor_used[storage_id] = true;
    update_texture_descriptor(texture);
    return texture;
}

Texture *wind_dk_texture_create(int width, int height, uint32_t format, int render_target, int levels)
{
    return create_texture(width, height, format, render_target, levels, false);
}

Texture *wind_dk_storage_image_create(int width, int height)
{
    return create_texture(width, height, 0, 0, 1, true);
}

void wind_dk_texture_destroy(Texture *texture)
{
    if (!texture)
    {
        return;
    }
    submit_wait();
    if (target == texture)
    {
        target = NULL;
    }
    descriptor_used[texture->descriptor] = false;
    if (texture->storage_descriptor >= 0) descriptor_used[texture->storage_descriptor] = false;
    if (texture->depth_memory) dkMemBlockDestroy(texture->depth_memory);
    if (texture->multisample_memory) dkMemBlockDestroy(texture->multisample_memory);
    dkMemBlockDestroy(texture->memory);
    free(texture);
}

static int load_shader(DkMemBlock *memory, DkShader *shader, uint32_t module_type, DkStage stage, const void *data, int size)
{
    // DKSH v0 header: magic, header size, control size, code size,
    // program-table offset, program count. Validate before the native loader.
    if (!data || size < 24)
    {
        return 0;
    }
    uint32_t header[6];
    memcpy(header, data, sizeof(header));
    if (header[0] != 0x48534b44 || header[1] != 24 || header[2] < 256 || (header[2] & 255) || (header[3] & 255) ||
        !header[3] || header[2] > (uint32_t)size || header[3] != (uint32_t)size - header[2] || header[4] < 24 ||
        (header[4] & 3) || header[4] > header[2] - 64 || header[5] != 1)
    {
        return 0;
    }
    uint32_t program_header[16];
    memcpy(program_header, (const char *)data + header[4], sizeof(program_header));
    if (program_header[0] != module_type || program_header[1] >= header[3] || program_header[3] > header[3] ||
        program_header[4] > header[3] - program_header[3])
    {
        return 0;
    }
    *memory = allocate((uint32_t)size + DK_SHADER_CODE_UNUSABLE_SIZE,
                                      DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached | DkMemBlockFlags_Code);
    if (!*memory)
    {
        return 0;
    }
    memcpy(dkMemBlockGetCpuAddr(*memory), data, size);
    DkShaderMaker maker;
    dkShaderMakerDefaults(&maker, *memory, 0);
    dkShaderInitialize(shader, &maker);
    return dkShaderIsValid(shader) && dkShaderGetStage(shader) == stage;
}

Program *wind_dk_program_create(const void *vertex, int vertex_size, const void *fragment, int fragment_size)
{
    Program *program = calloc(1, sizeof(*program));
    if (!program)
    {
        return NULL;
    }
    if (!load_shader(&program->memory[0], &program->shaders[0], 0, DkStage_Vertex, vertex, vertex_size) ||
        !load_shader(&program->memory[1], &program->shaders[1], 1, DkStage_Fragment, fragment, fragment_size))
    {
        wind_dk_program_destroy(program);
        return NULL;
    }
    return program;
}

void wind_dk_program_destroy(Program *program)
{
    if (!program)
    {
        return;
    }
    submit_wait();
    for (int i = 0; i < 2; i++)
    {
        if (program->memory[i])
        {
            dkMemBlockDestroy(program->memory[i]);
        }
    }
    free(program);
}

ComputeProgram *wind_dk_compute_program_create(const void *code, int size)
{
    if (!device || size < 512 || size > 16 * 1024 * 1024) return NULL;
    ComputeProgram *program = calloc(1, sizeof(*program));
    if (!program) return NULL;
    if (!load_shader(&program->memory, &program->shader, 5, DkStage_Compute, code, size))
    {
        if (program->memory) dkMemBlockDestroy(program->memory);
        free(program);
        return NULL;
    }
    return program;
}

void wind_dk_compute_program_destroy(ComputeProgram *program)
{
    if (!program) return;
    submit_wait();
    dkMemBlockDestroy(program->memory);
    free(program);
}

ComputeBuffer *wind_dk_compute_buffer_create(uint32_t size, int uniform)
{
    if (!device || !size || (size & 3) || (uniform && size > DK_UNIFORM_BUF_MAX_SIZE)) return NULL;
    ComputeBuffer *buffer = calloc(1, sizeof(*buffer));
    if (!buffer) return NULL;
    buffer->memory = allocate(size, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuUncached | DkMemBlockFlags_ZeroFillInit);
    if (!buffer->memory)
    {
        free(buffer);
        return NULL;
    }
    buffer->size = size;
    buffer->uniform = uniform != 0;
    return buffer;
}

void wind_dk_compute_buffer_destroy(ComputeBuffer *buffer)
{
    if (!buffer) return;
    submit_wait();
    dkMemBlockDestroy(buffer->memory);
    free(buffer);
}

int wind_dk_compute_buffer_transfer(ComputeBuffer *buffer, void *data, uint32_t size, int write)
{
    if (!buffer || !data || size != buffer->size || error_state) return 0;
    submit_wait();
    if (error_state || dkQueueIsInErrorState(queue)) return 0;
    void *mapped = dkMemBlockGetCpuAddr(buffer->memory);
    if (write) memcpy(mapped, data, size);
    else memcpy(data, mapped, size);
    return 1;
}

int wind_dk_compute_dispatch(ComputeProgram *program, const ComputeBinding *bindings, uint32_t count,
                             uint32_t x, uint32_t y, uint32_t z)
{
    if (!program || !commands || !queue || error_state || (count && !bindings) || !x || !y || !z) return 0;
    for (uint32_t i = 0; i < count; i++)
    {
        const ComputeBinding *binding = &bindings[i];
        if (!binding->resource) return 0;
        if (binding->kind == 2)
        {
            const Texture *texture = binding->resource;
            if (binding->slot >= DK_NUM_IMAGE_BINDINGS || texture->storage_descriptor < 0) return 0;
        }
        else
        {
            const ComputeBuffer *buffer = binding->resource;
            if (binding->kind > 1 || buffer->uniform != (binding->kind == 0) ||
                binding->slot >= (buffer->uniform ? DK_NUM_UNIFORM_BUFS : DK_NUM_STORAGE_BUFS)) return 0;
        }
    }
    if (command_count >= 512)
    {
        submit_wait();
        data_offset = 0;
    }
    const uint32_t invalidate = DkInvalidateFlags_Image | DkInvalidateFlags_Shader | DkInvalidateFlags_L2Cache;
    dkCmdBufBarrier(commands, DkBarrier_Primitives, invalidate | (descriptors_dirty ? DkInvalidateFlags_Descriptors : 0));
    descriptors_dirty = false;
    const DkShader *shader = &program->shader;
    dkCmdBufBindShaders(commands, DkStageFlag_Compute, &shader, 1);
    for (uint32_t i = 0; i < count; i++)
    {
        const ComputeBinding *binding = &bindings[i];
        if (binding->kind == 2)
        {
            const Texture *texture = binding->resource;
            dkCmdBufBindImage(commands, DkStage_Compute, binding->slot, dkMakeImageHandle((uint32_t)texture->storage_descriptor));
        }
        else
        {
            const ComputeBuffer *buffer = binding->resource;
            DkGpuAddr address = dkMemBlockGetGpuAddr(buffer->memory);
            if (buffer->uniform)
            {
                uint32_t aligned = (buffer->size + DK_UNIFORM_BUF_ALIGNMENT - 1) & ~(DK_UNIFORM_BUF_ALIGNMENT - 1);
                dkCmdBufBindUniformBuffer(commands, DkStage_Compute, binding->slot, address, aligned);
            }
            else dkCmdBufBindStorageBuffer(commands, DkStage_Compute, binding->slot, address, buffer->size);
        }
    }
    dkCmdBufDispatchCompute(commands, x, y, z);
    dkCmdBufBarrier(commands, DkBarrier_Primitives, invalidate);
    ++command_count;
    return !error_state;
}

int wind_dk_init(int width, int height)
{
    if (device || width <= 0 || height <= 0)
    {
        return 0;
    }
    error_state = 0;
    DkDeviceMaker maker;
    dkDeviceMakerDefaults(&maker);
    maker.flags = DkDeviceFlags_OriginLowerLeft | DkDeviceFlags_DepthMinusOneToOne;
    maker.cbDebug = report;
    device = dkDeviceCreate(&maker);
    trace("[WIND-NX] deko3d.device.created\n");
    if (!device)
    {
        goto fail;
    }
    DkQueueMaker queue_maker;
    dkQueueMakerDefaults(&queue_maker, device);
    // Meshes use ordinary depth tests without a queue Z-cull save/restore area.
    queue_maker.flags = DkQueueFlags_Graphics | DkQueueFlags_Compute | DkQueueFlags_DisableZcull;
    queue = dkQueueCreate(&queue_maker);
    trace("[WIND-NX] deko3d.queue.created\n");
    if (!queue)
    {
        goto fail;
    }
    command_memory = allocate(COMMAND_SIZE, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
    trace("[WIND-NX] deko3d.commands.allocated\n");
    data_memory = allocate(DATA_SIZE, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
    trace("[WIND-NX] deko3d.data.allocated\n");
    upload_memory = allocate(UPLOAD_SIZE, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
    descriptors = allocate((DESCRIPTORS + 2) * 32, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
    trace("[WIND-NX] deko3d.descriptors.allocated\n");
    indices = allocate(65532 / 4 * 6 * sizeof(uint16_t), DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
    if (!command_memory || !data_memory || !upload_memory || !descriptors || !indices)
    {
        goto fail;
    }
    trace("[WIND-NX] deko3d.memory.created\n");
    DkCmdBufMaker command_maker;
    dkCmdBufMakerDefaults(&command_maker, device);
    commands = dkCmdBufCreate(&command_maker);
    if (!commands)
    {
        goto fail;
    }
    dkCmdBufAddMemory(commands, command_memory, 0, COMMAND_SIZE);
    uint16_t *index = dkMemBlockGetCpuAddr(indices);
    for (int q = 0; q < 65532 / 4; q++)
    {
        uint16_t v = q * 4;
        *index++ = v;
        *index++ = v + 1;
        *index++ = v + 2;
        *index++ = v + 1;
        *index++ = v + 3;
        *index++ = v + 2;
    }
    DkSampler sampler;
    dkSamplerDefaults(&sampler);
    sampler.minFilter = DkFilter_Linear;
    sampler.magFilter = DkFilter_Linear;
    sampler.mipFilter = DkMipFilter_Linear;
    sampler.wrapMode[0] = sampler.wrapMode[1] = sampler.wrapMode[2] = DkWrapMode_ClampToEdge;
    DkSamplerDescriptor sampler_descriptor;
    dkSamplerDescriptorInitialize(&sampler_descriptor, &sampler);
    memcpy((char *)dkMemBlockGetCpuAddr(descriptors) + DESCRIPTORS * 32, &sampler_descriptor, 32);
    sampler.wrapMode[0] = sampler.wrapMode[1] = sampler.wrapMode[2] = DkWrapMode_Repeat;
    sampler.mipFilter = DkMipFilter_None;
    dkSamplerDescriptorInitialize(&sampler_descriptor, &sampler);
    memcpy((char *)dkMemBlockGetCpuAddr(descriptors) + (DESCRIPTORS + 1) * 32, &sampler_descriptor, 32);
    // Batch shaders declare a sampler even when TextureEnabled is zero. Keep
    // its descriptor valid for an untextured first draw, before any image binds.
    fallback_texture = wind_dk_texture_create(1, 1, 0, 0, 1);
    if (!fallback_texture)
    {
        goto fail;
    }
    sprite = wind_dk_program_create(sprite_vert, sizeof(sprite_vert), sprite_frag, sizeof(sprite_frag));
    if (!sprite)
    {
        goto fail;
    }
    trace("[WIND-NX] deko3d.shaders.created\n");
    NWindow *window = nwindowGetDefault();
    if (R_FAILED(nwindowSetDimensions(window, width, height)))
    {
        goto fail;
    }
    const DkImage *images[2];
    for (int i = 0; i < 2; i++)
    {
        if (!create_image(&frames[i], width, height, 0, DkImageFlags_UsageRender | DkImageFlags_UsagePresent, 1))
        {
            goto fail;
        }
        images[i] = &frames[i].image;
    }
    DkSwapchainMaker swap_maker;
    dkSwapchainMakerDefaults(&swap_maker, device, window, images, 2);
    swapchain = dkSwapchainCreate(&swap_maker);
    if (!swapchain || error_state)
    {
        goto fail;
    }
    trace("[WIND-NX] deko3d.ready=1\n");
    return 1;
fail:
    wind_dk_shutdown();
    return 0;
}

void wind_dk_shutdown(void)
{
    uniform_valid = false;
    if (queue)
    {
        submit_wait();
        dkQueueWaitIdle(queue);
    }
    wind_dk_program_destroy(sprite);
    sprite = NULL;
    wind_dk_program_destroy(mesh_program);
    mesh_program = NULL;
    wind_dk_program_destroy(instance_program);
    instance_program = NULL;
    wind_dk_program_destroy(skinned_program);
    skinned_program = NULL;
    wind_dk_texture_destroy(fallback_texture);
    fallback_texture = NULL;
    if (swapchain)
    {
        dkSwapchainDestroy(swapchain);
        swapchain = NULL;
    }
    for (int i = 0; i < 2; i++)
    {
        if (frames[i].depth_memory) dkMemBlockDestroy(frames[i].depth_memory);
        if (frames[i].memory)
        {
            dkMemBlockDestroy(frames[i].memory);
        }
        memset(&frames[i], 0, sizeof(Texture));
    }
    if (queue)
    {
        dkQueueDestroy(queue);
        queue = NULL;
    }
    if (commands)
    {
        dkCmdBufDestroy(commands);
        commands = NULL;
    }
    DkMemBlock *blocks[] = {&command_memory, &data_memory, &upload_memory, &descriptors, &indices, &palette_memory};
    for (unsigned i = 0; i < sizeof(blocks) / sizeof(blocks[0]); i++)
    {
        if (*blocks[i])
        {
            dkMemBlockDestroy(*blocks[i]);
            *blocks[i] = NULL;
        }
    }
    if (device)
    {
        dkDeviceDestroy(device);
        device = NULL;
    }
    memset(descriptor_used, 0, sizeof(descriptor_used));
    descriptors_dirty = false;
    textures_dirty = false;
    data_offset = upload_offset = palette_offset = command_count = 0;
    target = NULL;
    slot = -1;
}

static void resolve_color(Texture *texture)
{
    if (!texture || !texture->multisample_dirty) return;
    DkImageView source, destination;
    dkImageViewDefaults(&source, &texture->multisample_image);
    dkImageViewDefaults(&destination, &texture->image);
    dkCmdBufBarrier(commands, DkBarrier_Full, 0);
    dkCmdBufResolveImage(commands, &source, &destination);
    textures_dirty = true;
    texture->multisample_dirty = false;
}

void wind_dk_resolve_target(void)
{
    resolve_color(target);
}

void wind_dk_target(Texture *texture)
{
    if (!texture && slot < 0)
    {
        slot = dkQueueAcquireImage(queue, swapchain);
    }
    if (slot < 0 && !texture)
    {
        error_state = 1;
        return;
    }
    if (target != texture)
    {
        if (target && target->multisample_memory) resolve_color(target);
        dkCmdBufBarrier(commands, DkBarrier_Fragments, DkInvalidateFlags_Image);
    }
    bool change_samples = (target && target->multisample_memory) || (texture && texture->multisample_memory);
    target = texture;
    active_color_count = 1;
    Texture *image = texture ? texture : &frames[slot];
    DkImageView view, depth;
    dkImageViewDefaults(&view, image->multisample_memory ? &image->multisample_image : &image->image);
    if (image->depth_memory) dkImageViewDefaults(&depth, &image->depth_image);
    dkCmdBufBindRenderTarget(commands, &view, image->depth_memory ? &depth : NULL);
    if (change_samples)
    {
        DkMultisampleState state;
        dkMultisampleStateDefaults(&state);
        if (image->multisample_memory)
        {
            state.mode = state.rasterizerMode = DkMsMode_4x;
            dkMultisampleStateSetLocations(&state, NULL, 0);
        }
        dkCmdBufBindMultisampleState(commands, &state);
    }
    DkViewport viewport = {0, 0, image->width, image->height, 0, 1};
    dkCmdBufSetViewports(commands, 0, &viewport, 1);
    if (image->multisample_memory && !image->multisample_depth_initialized)
    {
        DkScissor scissor = {0, 0, image->width, image->height};
        dkCmdBufSetScissors(commands, 0, &scissor, 1);
        dkCmdBufClearDepthStencil(commands, true, 1.0f, 0, 0);
        image->multisample_depth_initialized = true;
    }
}

void wind_dk_targets(Texture *const *attachments, int count)
{
    if (count < 1 || count > 8) return;
    for (int i = 0; i < count; ++i)
        if (attachments[i]->multisample_memory) return;
    wind_dk_target(attachments[0]);
    DkImageView views[8], depth;
    const DkImageView *colors[8];
    dkCmdBufBarrier(commands, DkBarrier_Fragments, DkInvalidateFlags_Image);
    for (int i = 0; i < count; ++i)
    {
        dkImageViewDefaults(&views[i], &attachments[i]->image);
        colors[i] = &views[i];
    }
    if (target->depth_memory) dkImageViewDefaults(&depth, &target->depth_image);
    active_color_count = (unsigned)count;
    dkCmdBufBindRenderTargets(commands, colors, count, target->depth_memory ? &depth : NULL);
}

void wind_dk_scissor(int x, int y, int width, int height)
{
    DkScissor scissor = {x, y, width, height};
    dkCmdBufSetScissors(commands, 0, &scissor, 1);
}

void wind_dk_clear(float r, float g, float b, float a)
{
    dkCmdBufClearColorFloat(commands, 0, DkColorMask_RGBA, r, g, b, a);
    if (target && target->multisample_memory) target->multisample_dirty = true;
}

static int allocate_target_attachment(Texture *texture, DkImageFormat format, DkMsMode samples, DkMemBlock *memory, DkImage *image)
{
    DkImageLayoutMaker maker;
    dkImageLayoutMakerDefaults(&maker, device);
    maker.format = format;
    if (samples != DkMsMode_1x)
    {
        maker.type = DkImageType_2DMS;
        maker.msMode = samples;
    }
    maker.dimensions[0] = texture->width;
    maker.dimensions[1] = texture->height;
    maker.flags = DkImageFlags_UsageRender;
    DkImageLayout layout;
    dkImageLayoutInitialize(&layout, &maker);
    uint64_t size = dkImageLayoutGetSize(&layout);
    if (size > UINT32_MAX) return 0;
    *memory = allocate((uint32_t)size, DkMemBlockFlags_GpuCached | DkMemBlockFlags_Image);
    if (!*memory) return 0;
    dkImageInitialize(image, &layout, *memory, 0);
    return !error_state;
}

static int prepare_depth(void)
{
    if (!target && slot < 0) return 0;
    Texture *image = target ? target : &frames[slot];
    if (image->depth_memory) return 1;
    if (!allocate_target_attachment(image, DkImageFormat_ZF32, DkMsMode_1x, &image->depth_memory, &image->depth_image)) return 0;
    wind_dk_target(target);
    return !error_state;
}

int wind_dk_clear_depth(float depth)
{
    if (!prepare_depth()) return 0;
    dkCmdBufClearDepthStencil(commands, true, depth, 0, 0);
    return !error_state;
}

static Mesh *create_mesh(const void *vertices, uint32_t size, const uint32_t *elements, uint32_t count, uint32_t joints)
{
    if (!vertices || !size || size % (joints ? 72 : 48) || !elements || !count || count > UINT32_MAX / 4) return NULL;
    if (joints)
    {
        if (joints > MAX_SKIN_JOINTS) return NULL;
        if (!skinned_program) skinned_program = wind_dk_program_create(skin_vert, sizeof(skin_vert), mesh_frag, sizeof(mesh_frag));
        if (!skinned_program) return NULL;
        if (!palette_memory) palette_memory = allocate(PALETTE_SIZE, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
        if (!palette_memory) return NULL;
    }
    else
    {
        if (!mesh_program) mesh_program = wind_dk_program_create(mesh_vert, sizeof(mesh_vert), mesh_frag, sizeof(mesh_frag));
        if (!mesh_program) return NULL;
    }
    Mesh *mesh = calloc(1, sizeof(*mesh));
    if (!mesh) return NULL;
    uint32_t flags = DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached;
    mesh->vertices = allocate(size, flags);
    mesh->indices = allocate(count * sizeof(uint32_t), flags);
    if (!mesh->vertices || !mesh->indices)
    {
        if (mesh->vertices) dkMemBlockDestroy(mesh->vertices);
        if (mesh->indices) dkMemBlockDestroy(mesh->indices);
        free(mesh);
        return NULL;
    }
    mesh->vertex_size = size;
    mesh->index_count = count;
    mesh->joint_count = joints;
    memcpy(dkMemBlockGetCpuAddr(mesh->vertices), vertices, size);
    memcpy(dkMemBlockGetCpuAddr(mesh->indices), elements, count * sizeof(uint32_t));
    return mesh;
}

Mesh *wind_dk_mesh_create(const void *vertices, uint32_t size, const uint32_t *elements, uint32_t count)
{
    return create_mesh(vertices, size, elements, count, 0);
}

Mesh *wind_dk_mesh_create_skinned(const void *vertices, uint32_t size, const uint32_t *elements, uint32_t count, uint32_t joints)
{
    return joints ? create_mesh(vertices, size, elements, count, joints) : NULL;
}

void wind_dk_mesh_destroy(Mesh *mesh)
{
    if (!mesh) return;
    submit_wait();
    dkMemBlockDestroy(mesh->vertices);
    dkMemBlockDestroy(mesh->indices);
    free(mesh);
}

int wind_dk_mesh_update(Mesh *mesh, const void *vertices, uint32_t size)
{
    if (!mesh || mesh->joint_count || !vertices || size != mesh->vertex_size) return 0;
    // Present already retires the previous submission. Only an edit after drawing
    // this particular mesh in the current submission needs to retire its readers.
    if (mesh->last_draw_submission == current_submission) submit_wait();
    memcpy(dkMemBlockGetCpuAddr(mesh->vertices), vertices, size);
    return !error_state;
}

int wind_dk_vertices(const void *data, int size)
{
    if (size <= 0 || size > DATA_SIZE - 256 * 1024)
    {
        return 0;
    }
    // Finish the preceding managed batch before reusing its vertex allocation.
    submit_wait();
    data_offset = 0;
    uint32_t offset = reserve_data(size);
    memcpy((char *)dkMemBlockGetCpuAddr(data_memory) + offset, data, size);
    vertex_address = dkMemBlockGetGpuAddr(data_memory) + offset;
    vertex_size = size;
    return !error_state && !dkQueueIsInErrorState(queue);
}

static void record_draw(Texture *texture, Program *program, int primitive, int first, int count, int blend_mode,
                        const float *constants, const Mesh *mesh, const float *palette, Texture *const *samples, int sample_count, uint32_t instance_count)
{
    if (descriptors_dirty || textures_dirty)
    {
        uint32_t invalidate = descriptors_dirty ? DkInvalidateFlags_Descriptors : 0;
        if (textures_dirty)
        {
            invalidate |= DkInvalidateFlags_Image;
        }
        dkCmdBufBarrier(commands, textures_dirty ? DkBarrier_Full : DkBarrier_None, invalidate);
        descriptors_dirty = textures_dirty = false;
    }
    // Changed uniforms need a private snapshot until their commands finish.
    // Keep the vertex allocation alive when recycling the uniform tail.
    uint32_t palette_bytes = palette ? (instance_count ? instance_count : mesh->joint_count) * 64 : 0;
    uint32_t palette_span = (palette_bytes + DK_UNIFORM_BUF_ALIGNMENT - 1) & ~(DK_UNIFORM_BUF_ALIGNMENT - 1);
    if (command_count >= 512 || data_offset + 256 > DATA_SIZE || palette_offset > PALETTE_SIZE - palette_span)
    {
        submit_wait();
        data_offset = (vertex_size + 255) & ~255U;
    }
    bool uniforms_changed =
        !uniform_valid || memcmp((char *)dkMemBlockGetCpuAddr(data_memory) + uniform_offset, constants, 256) != 0;
    if (uniforms_changed)
    {
        uniform_offset = reserve_data(256);
        memcpy((char *)dkMemBlockGetCpuAddr(data_memory) + uniform_offset, constants, 256);
    }
    if (!program)
    {
        program = sprite;
    }
    const DkShader *shaders[] = {&program->shaders[0], &program->shaders[1]};
    dkCmdBufBindShaders(commands, DkStageFlag_GraphicsMask, shaders, 2);
    if (palette)
    {
        // Each queued instance keeps its own UBO slice. Both wrap and present wait for all readers.
        memcpy((char *)dkMemBlockGetCpuAddr(palette_memory) + palette_offset, palette, palette_bytes);
        dkCmdBufBindUniformBuffer(commands, DkStage_Vertex, 2, dkMemBlockGetGpuAddr(palette_memory) + palette_offset, palette_span);
        palette_offset += palette_span;
    }
    if (uniforms_changed)
    {
        DkGpuAddr uniforms = dkMemBlockGetGpuAddr(data_memory) + uniform_offset;
        dkCmdBufBindUniformBuffer(commands, DkStage_Vertex, 1, uniforms, 256);
        dkCmdBufBindUniformBuffer(commands, DkStage_Fragment, 1, uniforms, 256);
        uniform_valid = true;
    }
    DkRasterizerState rasterizer;
    dkRasterizerStateDefaults(&rasterizer);
    rasterizer.cullMode = DkFace_None;
    dkCmdBufBindRasterizerState(commands, &rasterizer);
    DkColorState color;
    dkColorStateDefaults(&color);
    bool blended_mesh = mesh && constants[24] < 0;
    color.blendEnableMask = mesh ? (blended_mesh ? 1 : 0) : (1u << active_color_count) - 1;
    dkCmdBufBindColorState(commands, &color);
    DkColorWriteState write;
    dkColorWriteStateDefaults(&write);
    dkCmdBufBindColorWriteState(commands, &write);
    DkBlendState blend;
    dkBlendStateDefaults(&blend);
    if (blend_mode == BLEND_SOURCE_ALPHA_DESTINATION_ALPHA) {
        dkBlendStateSetFactors(&blend, DkBlendFactor_One, DkBlendFactor_DstAlpha, DkBlendFactor_SrcAlpha,
                               DkBlendFactor_DstAlpha);
    } else {
        dkBlendStateSetFactors(&blend, blend_mode == BLEND_MULTIPLY ? DkBlendFactor_DstColor : DkBlendFactor_One,
                               blend_mode == BLEND_REPLACE ? DkBlendFactor_Zero :
                               blend_mode == BLEND_SCREEN ? DkBlendFactor_InvSrcColor : DkBlendFactor_InvSrcAlpha,
                               DkBlendFactor_One, blend_mode == BLEND_REPLACE ? DkBlendFactor_Zero : DkBlendFactor_InvSrcAlpha);
    }
    for (unsigned slot = 0; slot < (mesh ? 1u : active_color_count); ++slot)
        dkCmdBufBindBlendState(commands, slot, &blend);
    DkDepthStencilState depth;
    dkDepthStencilStateDefaults(&depth);
    depth.depthTestEnable = mesh != NULL;
    depth.depthWriteEnable = mesh != NULL && !blended_mesh;
    dkCmdBufBindDepthStencilState(commands, &depth);
    DkVtxAttribState attribs[5] = {{0, 0, 0, DkVtxAttribSize_2x32, DkVtxAttribType_Float, 0},
                                  {0, 0, 8, DkVtxAttribSize_2x32, DkVtxAttribType_Float, 0},
                                  {0, 0, 16, DkVtxAttribSize_4x8, DkVtxAttribType_Unorm, 0}};
    DkVtxBufferState buffer = {20, 0};
    if (mesh)
    {
        attribs[0].size = DkVtxAttribSize_3x32;
        attribs[1].offset = 24;
        attribs[2].offset = 32;
        attribs[2].size = DkVtxAttribSize_4x32;
        attribs[2].type = DkVtxAttribType_Float;
        attribs[3] = (DkVtxAttribState){0, 0, 12, DkVtxAttribSize_3x32, DkVtxAttribType_Float, 0};
        buffer.stride = 48;
    }
    bool skinned = palette && !instance_count;
    if (skinned)
    {
        attribs[3] = (DkVtxAttribState){0, 0, 48, DkVtxAttribSize_4x16, DkVtxAttribType_Uint, 0};
        attribs[4] = (DkVtxAttribState){0, 0, 56, DkVtxAttribSize_4x32, DkVtxAttribType_Float, 0};
        buffer.stride = 72;
    }
    dkCmdBufBindVtxAttribState(commands, attribs, skinned ? 5 : mesh ? 4 : 3);
    dkCmdBufBindVtxBufferState(commands, &buffer, 1);
    dkCmdBufBindVtxBuffer(commands, 0, mesh ? dkMemBlockGetGpuAddr(mesh->vertices) : vertex_address,
                          mesh ? mesh->vertex_size : vertex_size);
    Texture *sampled_texture = texture ? texture : fallback_texture;
    dkCmdBufBindImageDescriptorSet(commands, dkMemBlockGetGpuAddr(descriptors), DESCRIPTORS);
    dkCmdBufBindSamplerDescriptorSet(commands, dkMemBlockGetGpuAddr(descriptors) + DESCRIPTORS * 32, 2);
    dkCmdBufBindTexture(commands, DkStage_Fragment, 0, dkMakeTextureHandle(sampled_texture->descriptor, mesh ? 1 : 0));
    for (int i = 0; i < sample_count; ++i)
        dkCmdBufBindTexture(commands, DkStage_Fragment, i, dkMakeTextureHandle(samples[i]->descriptor, 0));
    if (mesh)
    {
        dkCmdBufBindIdxBuffer(commands, DkIdxFormat_Uint32, dkMemBlockGetGpuAddr(mesh->indices));
        dkCmdBufDrawIndexed(commands, DkPrimitive_Triangles, mesh->index_count, instance_count ? instance_count : 1, 0, 0, 0);
    }
    else if (primitive == 0)
    {
        dkCmdBufBindIdxBuffer(commands, DkIdxFormat_Uint16, dkMemBlockGetGpuAddr(indices));
        dkCmdBufDrawIndexed(commands, DkPrimitive_Triangles, count / 4 * 6, 1, first / 4 * 6, 0, 0);
    }
    else
    {
        dkCmdBufDraw(commands, primitive == 2 ? DkPrimitive_Lines : DkPrimitive_Triangles, count, 1, first, 0);
    }
    command_count++;
    if (target && target->multisample_memory) target->multisample_dirty = true;
}

void wind_dk_draw(Texture *texture, Program *program, int primitive, int first, int count, int blend_mode,
                  const float *constants)
{
    record_draw(texture, program, primitive, first, count, blend_mode, constants, NULL, NULL, NULL, 0, 0);
}

void wind_dk_draw_textures(Texture *texture, Program *program, int primitive, int first, int count, int blend_mode,
                           const float *constants, Texture *const *samples, int sample_count)
{
    if (sample_count < 0 || sample_count > 16) return;
    record_draw(texture, program, primitive, first, count, blend_mode, constants, NULL, NULL, samples, sample_count, 0);
}

int wind_dk_draw_mesh(Mesh *mesh, Texture *texture, const float *constants)
{
    if (!mesh || mesh->joint_count || !prepare_depth()) return 0;
    record_draw(texture, mesh_program, 0, 0, 0, 0, constants, mesh, NULL, NULL, 0, 0);
    mesh->last_draw_submission = current_submission;
    return !error_state;
}

int wind_dk_draw_mesh_instances(Mesh *mesh, Texture *texture, const float *constants, const float *worlds, uint32_t count)
{
    if (!mesh || mesh->joint_count || !worlds || !count || count > MAX_SKIN_JOINTS || !prepare_depth()) return 0;
    if (!instance_program) instance_program = wind_dk_program_create(instance_vert, sizeof(instance_vert), mesh_frag, sizeof(mesh_frag));
    if (!palette_memory) palette_memory = allocate(PALETTE_SIZE, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
    if (!instance_program || !palette_memory) return 0;
    record_draw(texture, instance_program, 0, 0, 0, 0, constants, mesh, worlds, NULL, 0, count);
    mesh->last_draw_submission = current_submission;
    return !error_state;
}

int wind_dk_draw_mesh_skinned(Mesh *mesh, Texture *texture, const float *constants, const float *palette, uint32_t joints)
{
    if (!mesh || !palette || !joints || mesh->joint_count != joints || !prepare_depth()) return 0;
    record_draw(texture, skinned_program, 0, 0, 0, 0, constants, mesh, palette, NULL, 0, 0);
    mesh->last_draw_submission = current_submission;
    return !error_state;
}

int wind_dk_present(void)
{
    if (slot < 0 || error_state)
    {
        return 0;
    }
    resolve_color(target);
    dkQueueSubmitCommands(queue, dkCmdBufFinishList(commands));
    dkQueuePresentImage(queue, swapchain, slot);
    dkQueueWaitIdle(queue);
    ++current_submission;
    release_large_uploads();
    uniform_valid = false;
    dkCmdBufClear(commands);
    dkCmdBufAddMemory(commands, command_memory, 0, COMMAND_SIZE);
    slot = -1;
    target = NULL;
    command_count = data_offset = upload_offset = palette_offset = 0;
    return !dkQueueIsInErrorState(queue);
}

int wind_dk_texture_upload(Texture *texture, int x, int y, int width, int height, const void *data, int size,
                           uint32_t format, uint32_t row_pitch, int level)
{
    if (!texture || level < 0 || level >= texture->levels) return 0;
    int mip_width = texture->width >> level, mip_height = texture->height >> level;
    if (mip_width < 1) mip_width = 1;
    if (mip_height < 1) mip_height = 1;
    if (!data || x < 0 || y < 0 || width <= 0 || height <= 0 || x > mip_width - width ||
        y > mip_height - height || size <= 0)
    {
        return 0;
    }
    TextureFormat source_format = texture_format(format);
    if (source_format.image_format == DkImageFormat_None)
    {
        return 0;
    }
    uint32_t bw = source_format.block_width, bh = source_format.block_height;
    uint32_t columns = ((uint32_t)width + bw - 1) / bw;
    uint32_t rows = ((uint32_t)height + bh - 1) / bh;
    uint32_t row_bytes = columns * source_format.bytes_per_block;
    if (!row_pitch)
    {
        row_pitch = row_bytes;
    }
    if (row_pitch < row_bytes || row_pitch % source_format.bytes_per_block || x % bw || y % bh ||
        (width % bw && x + width != mip_width) || (height % bh && y + height != mip_height))
    {
        return 0;
    }
    uint64_t required_size = (uint64_t)(rows - 1) * row_pitch + row_bytes;
    if (required_size > (uint32_t)size)
    {
        return 0;
    }
    uint32_t required = (uint32_t)required_size;

    if (source_format.image_format != texture->storage.image_format ||
        source_format.reverse_components != texture->storage.reverse_components)
    {
        // RGBA pixel edits promote a resource image only when it is actually
        // edited. Ordinary uploads and readback keep its native storage.
        if (format != 0 || level != 0)
        {
            return 0;
        }
        uint32_t decoded_size = (uint32_t)texture->width * texture->height * 4;
        void *decoded = malloc(decoded_size);
        if (!decoded)
        {
            return 0;
        }
        Texture replacement = {0};
        int success =
            wind_dk_texture_read(texture, decoded, decoded_size) &&
            create_image(&replacement, texture->width, texture->height, 0, 0, 1) &&
            wind_dk_texture_upload(&replacement, 0, 0, texture->width, texture->height, decoded, decoded_size, 0, 0, 0);
        free(decoded);
        if (!success)
        {
            if (replacement.memory)
            {
                dkMemBlockDestroy(replacement.memory);
            }
            return 0;
        }
        submit_wait();
        dkMemBlockDestroy(texture->memory);
        replacement.descriptor = texture->descriptor;
        *texture = replacement;
        update_texture_descriptor(texture);
    }
    // Keep texture transfers separate from vertices and constants. Small
    // resource tiles share one upload arena until its submission completes.
    bool temporary = required > UPLOAD_SIZE;
    uint32_t aligned = (required + 255) & ~255U;
    uint32_t staging_size = (required + DK_MEMBLOCK_ALIGNMENT - 1) & ~(DK_MEMBLOCK_ALIGNMENT - 1);
    if (command_count >= 512 || (!temporary && upload_offset > UPLOAD_SIZE - aligned) ||
        (temporary && large_upload_count && (large_upload_count == LARGE_UPLOAD_SLOTS ||
         (uint64_t)large_upload_bytes + staging_size > LARGE_UPLOAD_BUDGET)))
    {
        submit_wait();
    }
    uint32_t offset = temporary ? 0 : upload_offset;
    if (!temporary)
    {
        upload_offset += aligned;
    }
    DkMemBlock staging =
        temporary ? allocate(required, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached) : upload_memory;
    if (!staging && temporary && large_upload_count)
    {
        submit_wait();
        staging = allocate(required, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
    }
    if (!staging)
    {
        return 0;
    }
    unsigned char *destination = (unsigned char *)dkMemBlockGetCpuAddr(staging) + offset;
    memcpy(destination, data, required);
    DkImageView view;
    dkImageViewDefaults(&view, &texture->image);
    view.mipLevelOffset = (uint8_t)level;
    view.mipLevelCount = 1;
    DkImageRect rect = {x, y, 0, width, height, 1};
    // DkCopyBuf row length is in bytes, including padding between block rows.
    DkCopyBuf source = {dkMemBlockGetGpuAddr(staging) + offset, row_pitch, 0};
    dkCmdBufBarrier(commands, DkBarrier_Full, 0);
    dkCmdBufCopyBufferToImage(commands, &source, &view, &rect, 0);
    textures_dirty = true;
    command_count += 3;
    if (temporary)
    {
        large_uploads[large_upload_count++] = staging;
        large_upload_bytes += staging_size;
        if (staging_size > LARGE_UPLOAD_BUDGET) submit_wait();
    }
    return !error_state;
}

int wind_dk_texture_read(Texture *texture, void *data, int size)
{
    if (!texture)
    {
        if (slot < 0)
        {
            return 0;
        }
        texture = &frames[slot];
    }
    if (size < 0 || (uint64_t)texture->width * texture->height * 4 > (uint32_t)size)
    {
        return 0;
    }
    if (texture->multisample_memory) resolve_color(texture);
    if (texture->storage.image_format != DkImageFormat_RGBA8_Unorm || texture->storage.reverse_components)
    {
        // Convert packed, swizzled and compressed images only for a requested
        // RGBA readback. The source allocation and its descriptor stay intact.
        Texture *previous_target = target;
        Texture *copy = wind_dk_texture_create(texture->width, texture->height, 0, 1, 1);
        if (!copy)
        {
            return 0;
        }
        struct Vertex
        {
            float x, y, u, v;
            uint32_t color;
        } vertices[] = {
            {-1, -1, 0, 0, UINT32_MAX}, {1, -1, 1, 0, UINT32_MAX}, {-1, 1, 0, 1, UINT32_MAX}, {1, 1, 1, 1, UINT32_MAX}};
        wind_dk_vertices(vertices, sizeof(vertices));
        wind_dk_target(copy);
        wind_dk_scissor(0, 0, copy->width, copy->height);
        float constants[64] = {1};
        wind_dk_draw(texture, NULL, 0, 0, 4, BLEND_REPLACE, constants);
        int success = wind_dk_texture_read(copy, data, size);
        wind_dk_texture_destroy(copy);
        // An offscreen read during resource loading must not acquire a
        // presentation image when no screen frame has started yet.
        if (previous_target || slot >= 0)
        {
            wind_dk_target(previous_target);
        }
        return success;
    }
    DkMemBlock staging = allocate(size, DkMemBlockFlags_CpuUncached | DkMemBlockFlags_GpuCached);
    if (!staging)
    {
        return 0;
    }
    DkImageView view;
    dkImageViewDefaults(&view, &texture->image);
    DkImageRect rect = {0, 0, 0, texture->width, texture->height, 1};
    DkCopyBuf destination = {dkMemBlockGetGpuAddr(staging), 0, 0};
    dkCmdBufBarrier(commands, DkBarrier_Full, 0);
    dkCmdBufCopyImageToBuffer(commands, &view, &rect, &destination, 0);
    submit_wait();
    memcpy(data, dkMemBlockGetCpuAddr(staging), texture->width * texture->height * 4);
    dkMemBlockDestroy(staging);
    return !error_state;
}
