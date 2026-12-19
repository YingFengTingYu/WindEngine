#include "wind_gnm.h"
#include "Shaders/sprite.h"
#include <orbis/GnmDriver.h>
#include <orbis/VideoOut.h>
#include <orbis/libkernel.h>
#include <orbis/_types/errors.h>
#include <stdlib.h>
#include <string.h>

enum
{
    PAGE = 16384,
    COMMAND_BYTES = 512 * 1024,
    VERTICES = 65536,
    CONSTANT_BYTES = 256,
    SPRITE_BYTES = CONSTANT_BYTES + 64,
    CONSTANT_CAPACITY = 1024,
    MAX_MIPS = 13, // 4096 .. 1
    WAIT_US = 5000000,
    INVALID_ARGUMENT = -1,
    OUT_OF_MEMORY = -2,
    GPU_TIMEOUT = -3,
    FLIP_TIMEOUT = -4,
    BAD_DRAW_STATE = -5,
    BAD_GPU_ADDRESS = -6,
    BAD_FLIP = -7,
    PKT_SET_CONTEXT_REG = 0x69,
    PKT_SET_SH_REG = 0x76,
    PKT_SET_UCONFIG_REG = 0x79,
    PKT_EVENT_WRITE_EOP = 0x47,
    PKT_ACQUIRE_MEM = 0x58,
    PKT_NUM_INSTANCES = 0x2f,
    FORMAT_RGBA8 = 10,
    FORMAT_BC1 = 35,
    FORMAT_BC6 = 40,
    LINEAR_ALIGNED = 8,
    THIN_2D = 14,
    DEPTH_2D_256 = 2,
    DEPTH_2D_1K = 4,
    XYZW = 4 | (5 << 3) | (6 << 6) | (7 << 9),
    XYZ1 = 4 | (5 << 3) | (6 << 6) | (1 << 9),
    XY01 = 4 | (5 << 3) | (1 << 9),
    X001 = 4 | (1 << 9),
};
_Static_assert(sizeof(WindGnmVertex) == 32, "vertex ABI");
_Static_assert(sizeof(WindGnmMeshVertex) == 48, "mesh ABI");
_Static_assert(sizeof(WindGnmSkinWeights) == 24, "skin weights ABI");
_Static_assert(sizeof(sprite_vs) <= 256 && sizeof(sprite_ps) <= 256, "shader slots");
_Static_assert(sizeof(mesh_vs) <= 512 && sizeof(mesh_ps) <= 512, "mesh shader slots");
enum
{
    VS_SPRITE,
    VS_MESH,
    VS_SKINNED,
    VS_INSTANCED,
    SKINNED_OFFSET = 2304,
    INSTANCED_OFFSET = 4096
};
_Static_assert(SKINNED_OFFSET + sizeof(skinned_vs) <= INSTANCED_OFFSET &&
               INSTANCED_OFFSET + sizeof(instanced_vs) <= PAGE, "transformed vertex shader slots");

typedef struct
{
    void *base;
    off_t offset;
    size_t bytes;
} Direct;

struct WindGnmImage
{
    Direct memory, multisample, depth;
    uint32_t width, height, pitch;
    uint32_t data_format, number_format, swizzle, last_level;
    WindGnm *owner;
    WindGnmImage *next;
    uint64_t used;
};

struct WindGnmProgram
{
    Direct memory;
    WindGnm *owner;
    WindGnmProgram *next;
    uint32_t resources, constant_bytes;
    int table, dual;
    uint64_t used;
};

struct WindGnmMesh
{
    Direct memory;
    WindGnm *owner;
    WindGnmMesh *next;
    int vertex_count, index_count, joint_count;
    uint64_t used;
};

struct WindGnmBuffer
{
    Direct memory;
    WindGnm *owner;
    WindGnmBuffer *next;
    int bytes;
    uint32_t layout, resources, x, y, z;
};

struct WindGnm
{
    int video, group, current, error, in_flight;
    uint64_t submitted, presented;
    Direct work;
    volatile uint64_t *fence;
    uint32_t *commands, *cursor;
    WindGnmVertex *vertices;
    uint32_t vertex_count;
    uint8_t *constants;
    uint32_t constant_count;
    WindGnmMesh *meshes;
    WindGnmBuffer *buffers;
    int mesh_mode;
    WindGnmProgram *programs, *active;
    WindGnmImage display[2], readback, *images, *target, *second;
};

static int release(Direct *memory)
{
    if (!memory->base)
        return 0;
    int status = sceKernelMunmap(memory->base, memory->bytes);
    if (status)
        return status;
    memory->base = NULL;
    return sceKernelReleaseDirectMemory(memory->offset, memory->bytes);
}

static int allocate_aligned(Direct *memory, size_t bytes, size_t alignment)
{
    memory->bytes = (bytes + PAGE - 1) & ~(size_t)(PAGE - 1);
    int status = sceKernelAllocateDirectMemory(0, sceKernelGetDirectMemorySize(), memory->bytes, alignment,
                                               ORBIS_KERNEL_WC_GARLIC, &memory->offset);
    if (status)
        return status;
    status = sceKernelMapDirectMemory(&memory->base, memory->bytes, ORBIS_KERNEL_PROT_CPU_RW | ORBIS_KERNEL_PROT_GPU_RW,
                                      0, memory->offset, alignment);
    if (status)
    {
        memory->base = NULL;
        sceKernelReleaseDirectMemory(memory->offset, memory->bytes);
        return status;
    }
    if (((uintptr_t)memory->base + memory->bytes - 1) >> 40)
    {
        release(memory);
        return BAD_GPU_ADDRESS;
    }
    return 0;
}

static int allocate(Direct *memory, size_t bytes)
{
    return allocate_aligned(memory, bytes, PAGE);
}

static int free_storage(WindGnmImage *img)
{
    int z = release(&img->depth);
    int color = release(&img->multisample);
    int linear = release(&img->memory);
    return z ? z : color ? color : linear;
}

static int create_storage(WindGnm *g, WindGnmImage *img, int width, int height)
{
    if (width < 1 || height < 1 || width > 16384 || height > 16384)
        return INVALID_ARGUMENT;
    img->owner = g;
    img->width = width;
    img->height = height;
    img->pitch = (width + 63u) & ~63u;
    img->data_format = FORMAT_RGBA8;
    img->swizzle = XYZW;
    return allocate(&img->memory, (size_t)img->pitch * height * 4u);
}

int wind_gnm_create_image(WindGnm *g, int width, int height, WindGnmImage **result)
{
    if (!g || !result)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    *result = NULL;
    WindGnmImage *img = calloc(1, sizeof(*img));
    if (!img)
        return OUT_OF_MEMORY;
    int status = create_storage(g, img, width, height);
    if (status)
    {
        free(img);
        return status;
    }
    img->next = g->images;
    g->images = img;
    *result = img;
    return 0;
}

// 128x64 macro tiles for the 32-bit color surface. D32 uses the same
// padded pitch and slice. No HTILE, FMASK or CMASK compression.
static uint32_t tile_pitch(const WindGnmImage *img)
{
    return (img->width + 127u) & ~127u;
}

static uint32_t tile_height(const WindGnmImage *img)
{
    return (img->height + 63u) & ~63u;
}

static int create_depth(WindGnmImage *img)
{
    if (img->depth.base)
        return 0;
    size_t samples = img->multisample.base ? 4 : 1;
    size_t size = tile_pitch(img) * tile_height(img) * samples * 4;
    return allocate_aligned(&img->depth, size, 128 * 64 * 4 * samples);
}

int wind_gnm_create_scene(WindGnm *g, int width, int height, WindGnmImage **result, uint64_t *resolve_bytes)
{
    if (!g || !result || !resolve_bytes || width < 1 || height < 1 || width > 4096 || height > 4096)
        return INVALID_ARGUMENT;
    *result = NULL;
    *resolve_bytes = 0;
    if (g->error)
        return g->error;
    WindGnmImage *img = calloc(1, sizeof(*img));
    if (!img)
        return OUT_OF_MEMORY;
    img->owner = g;
    img->width = width;
    img->height = height;
    img->pitch = tile_pitch(img);
    img->data_format = FORMAT_RGBA8;
    img->swizzle = XYZW;
    size_t bytes = img->pitch * tile_height(img) * 4;
    int status = allocate(&img->memory, bytes);
    if (!status)
        status = allocate_aligned(&img->multisample, 4 * bytes, 128 * 64 * 4 * 4);
    if (!status)
        status = create_depth(img);
    if (status)
    {
        free_storage(img);
        free(img);
        return (uint32_t)status == ORBIS_KERNEL_ERROR_ENOMEM ? OUT_OF_MEMORY : status;
    }
    img->next = g->images;
    g->images = img;
    *result = img;
    *resolve_bytes = bytes;
    return 0;
}

typedef struct
{
    uint32_t row_bytes, rows, pitch, size;
} Mip;

static uint32_t padded(uint32_t n)
{
    uint32_t size = 1;
    while (size < n)
        size <<= 1;
    return size;
}

static uint32_t unit_size(int format)
{
    if (format == WIND_GNM_RGBA8)
        return 4;
    return format == WIND_GNM_BC1 || format == WIND_GNM_BC4 ? 8 : 16;
}

int wind_gnm_create_bc(WindGnm *g, int width, int height, int format, const void *blocks, int byte_count,
                       WindGnmImage **result, uint64_t *storage_bytes)
{
    const int offset = 0;
    if (!result || !storage_bytes)
        return INVALID_ARGUMENT;
    *result = NULL;
    *storage_bytes = 0;
    if (width < 1 || width > 4096 || height < 1 || height > 4096 || format < WIND_GNM_BC1 ||
        format > WIND_GNM_BC6H_SFLOAT || byte_count != (int)(((width + 3) / 4) * ((height + 3) / 4) * unit_size(format)))
        return INVALID_ARGUMENT;
    return wind_gnm_create_texture(g, width, height, format, blocks, byte_count, &offset, 1, result, storage_bytes);
}

int wind_gnm_create_texture(WindGnm *g, int width, int height, int format, const void *data, int byte_count,
                            const int *offsets, int levels, WindGnmImage **result, uint64_t *storage_bytes)
{
    if (!result || !storage_bytes)
        return INVALID_ARGUMENT;
    *result = NULL;
    *storage_bytes = 0;
    if (!g || !data || !offsets || width < 1 || width > 4096 || height < 1 || height > 4096 ||
        format < WIND_GNM_RGBA8 || format > WIND_GNM_BC6H_SFLOAT || levels < 1 || levels > MAX_MIPS)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;

    // T# pitch counts texels. The GFX7 linear-aligned layout is computed
    // separately for each mip in pixels (RGBA) or 4x4 blocks (BC). Mipmapped
    // images enable POW2_PAD in T#. Padding never changes the logical extent.
    const uint32_t unit = unit_size(format);
    const uint32_t block = format == WIND_GNM_RGBA8 ? 1 : 4;
    const uint32_t align = block == 1 ? 16 : 8;
    uint32_t base_pitch = width;
    size_t total = 0;
    Mip mips[MAX_MIPS];
    for (int i = 0; i < levels; i++)
    {
        uint32_t w = width >> i, h = height >> i;
        if (!(w | h))
            return INVALID_ARGUMENT;
        uint32_t cols = ((w ? w : 1) + block - 1) / block;
        uint32_t rows = ((h ? h : 1) + block - 1) / block;
        uint32_t row_bytes = cols * unit;
        int length = (int)(row_bytes * rows);
        if (offsets[i] < 0 || length > byte_count || offsets[i] > byte_count - length)
            return INVALID_ARGUMENT;
        for (int j = 0; j < i; ++j)
            if (offsets[j] < offsets[i] + length && offsets[i] < offsets[j] + (int)(mips[j].row_bytes * mips[j].rows))
                return INVALID_ARGUMENT;

        uint32_t pitch = ((base_pitch >> i) + block - 1) / block;
        if (levels > 1)
        {
            pitch = padded(pitch);
            h = padded(rows);
        }
        else
            h = rows;
        pitch = (pitch + align - 1) & ~(align - 1);
        while ((pitch * h) % 64)
            pitch += align;
        if (!i)
            base_pitch = pitch * block;
        mips[i] = (Mip){row_bytes, rows, pitch * unit, pitch * unit * h};
        total += mips[i].size;
    }

    WindGnmImage *img = calloc(1, sizeof(*img));
    if (!img)
        return OUT_OF_MEMORY;
    int status = allocate(&img->memory, total);
    if (status)
    {
        free(img);
        return status;
    }
    uint8_t *dst = img->memory.base;
    for (int i = 0; i < levels; ++i)
    {
        const Mip *m = &mips[i];
        const uint8_t *src = (const uint8_t *)data + offsets[i];
        for (uint32_t y = 0; y < m->rows; ++y)
        {
            memcpy(dst + y * m->pitch, src + y * m->row_bytes, m->row_bytes);
            memset(dst + y * m->pitch + m->row_bytes, 0, m->pitch - m->row_bytes);
        }
        memset(dst + m->rows * m->pitch, 0, m->size - m->rows * m->pitch);
        dst += m->size;
    }

    img->owner = g;
    img->width = width;
    img->height = height;
    img->pitch = base_pitch;
    img->last_level = levels - 1;
    // BC6 uses NUM_FORMAT UNORM for unsigned float and SNORM for signed float.
    img->data_format = format == WIND_GNM_RGBA8          ? FORMAT_RGBA8
                       : format == WIND_GNM_BC6H_SFLOAT ? FORMAT_BC6
                                                        : FORMAT_BC1 + format - 1;
    img->number_format = format == WIND_GNM_BC6H_SFLOAT;
    img->swizzle = format == WIND_GNM_BC4           ? X001
                   : format == WIND_GNM_BC5         ? XY01
                   : img->data_format == FORMAT_BC6 ? XYZ1
                                                    : XYZW;
    img->next = g->images;
    g->images = img;
    *result = img;
    *storage_bytes = img->memory.bytes;
    return 0;
}

static uint32_t word(const uint8_t *p)
{
    uint32_t n;
    memcpy(&n, p, sizeof(n));
    return n;
}

int wind_gnm_create_program(WindGnm *g, const void *vs, int vs_bytes, const void *ps, int ps_bytes,
                            WindGnmProgram **result)
{
    if (!g || !vs || !ps || !result || vs_bytes != sizeof(sprite_vs) || memcmp(vs, sprite_vs, sizeof(sprite_vs)) ||
        ps_bytes < 60 || ps_bytes > 16 + PAGE)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    *result = NULL;
    const uint8_t *header = ps, *code = header + 16, *footer = header + ps_bytes - 28;
    uint32_t resource = word(header + 4), constants = word(header + 8), size = word(header + 12);
    uint32_t layout = resource >> 16;
    resource &= 0xffff;
    if (memcmp(header, layout ? "GPS2" : "GPS1", 4) || layout > 3 || resource > 0x3ff ||
        constants > CONSTANT_BYTES || constants % 16 ||
        size != (uint32_t)(ps_bytes - 16) || word(code) != 0xbeeb03ffu || word(code + 4) != (size - 36) / 8 ||
        (size - 36) % 8 || memcmp(footer, "OrbShdr", 7) || footer[7] != 7 ||
        word(footer + 8) != (((size - 28) << 8) | 1u))
        return INVALID_ARGUMENT;
    // Like other native WindFX variants, shader assets must come from a trusted producer.
    WindGnmProgram *program = calloc(1, sizeof(*program));
    if (!program)
        return OUT_OF_MEMORY;
    int status = allocate(&program->memory, size);
    if (status)
    {
        free(program);
        return status;
    }
    memcpy(program->memory.base, code, size);
    program->owner = g;
    program->resources = resource;
    program->table = layout & 1;
    program->dual = layout >> 1;
    program->constant_bytes = constants;
    program->next = g->programs;
    g->programs = program;
    *result = program;
    return 0;
}

int wind_gnm_free_program(WindGnm *g, WindGnmProgram *program)
{
    if (!g || !program)
        return INVALID_ARGUMENT;
    WindGnmProgram **slot = &g->programs;
    while (*slot && *slot != program)
        slot = &(*slot)->next;
    if (!*slot)
        return INVALID_ARGUMENT;
    if (program->used > g->submitted || g->error)
    {
        int status = wind_gnm_finish(g);
        if (status)
            return status;
    }
    int status = release(&program->memory);
    *slot = program->next;
    free(program);
    return status;
}

int wind_gnm_direct_memory(uint64_t *capacity, uint64_t *largest)
{
    if (!capacity || !largest)
        return INVALID_ARGUMENT;
    *capacity = sceKernelGetDirectMemorySize();
    *largest = 0;
    if (!*capacity || *capacity > INT64_MAX)
        return INVALID_ARGUMENT;

    // The v0.5.4 header declares the two output addresses as 64-bit integers.
    // Keep its declaration and pass their actual addresses in the SysV slots.
    _Static_assert(sizeof(off_t) == sizeof(void *) && sizeof(size_t) == sizeof(void *), "direct memory ABI");
    uint64_t base = UINT64_MAX, size = UINT64_MAX;
    int status = sceKernelAvailableDirectMemorySize(0, (off_t)*capacity, PAGE,
                                                    (off_t)(uintptr_t)&base, (size_t)(uintptr_t)&size);
    if ((uint32_t)status == ORBIS_KERNEL_ERROR_ENOMEM)
        return 0; // No free page fits the alignment.
    if (status)
        return status;
    if (!size || base >= *capacity || size > *capacity - base || (base & (PAGE - 1)) != 0)
        return BAD_GPU_ADDRESS;
    *largest = size;
    return 0;
}

int wind_gnm_open(WindGnm **result)
{
    return wind_gnm_open_display(WIND_GNM_WIDTH, WIND_GNM_HEIGHT, result);
}

int wind_gnm_open_display(int width, int height, WindGnm **result)
{
    if (!result || !((width == 1280 && height == 720) || (width == 1920 && height == 1080)))
        return INVALID_ARGUMENT;
    *result = NULL;
    WindGnm *g = calloc(1, sizeof(*g));
    if (!g)
        return OUT_OF_MEMORY;
    g->video = g->group = -1;
    // Isolate the completion label from shader, command and buffer cache pages.
    int status = allocate(&g->work, 2 * PAGE + COMMAND_BYTES + VERTICES * sizeof(WindGnmVertex) +
                                        SPRITE_BYTES * CONSTANT_CAPACITY);
    if (status)
        goto fail;
    uint8_t *base = g->work.base;
    memcpy(base, sprite_vs, sizeof(sprite_vs));
    memcpy(base + 256, sprite_ps, sizeof(sprite_ps));
    // A single oversized triangle covers the entire viewport for color resolves.
    const WindGnmVertex triangle[3] = {{.x = -1, .y = -1}, {.x = -1, .y = 3}, {.x = 3, .y = -1}};
    memcpy(base + 512, triangle, sizeof(triangle));
    memcpy(base + 1024, mesh_vs, sizeof(mesh_vs));
    memcpy(base + 1536, mesh_ps, sizeof(mesh_ps));
    memcpy(base + SKINNED_OFFSET, skinned_vs, sizeof(skinned_vs));
    memcpy(base + INSTANCED_OFFSET, instanced_vs, sizeof(instanced_vs));
    const WindGnmMeshVertex depth_triangle[3] = {
        {.position = {-1, -1, 0}}, {.position = {-1, 3, 0}}, {.position = {3, -1, 0}}};
    memcpy(base + 2048, depth_triangle, sizeof(depth_triangle));
    g->fence = (volatile uint64_t *)(base + PAGE);
    *g->fence = 0;
    g->commands = g->cursor = (uint32_t *)(base + 2 * PAGE);
    g->vertices = (WindGnmVertex *)(base + 2 * PAGE + COMMAND_BYTES);
    g->constants = (uint8_t *)(g->vertices + VERTICES);
    void *addresses[2];
    for (int i = 0; i < 2; ++i)
    {
        status = create_storage(g, &g->display[i], width, height);
        if (status)
            goto fail;
        addresses[i] = g->display[i].memory.base;
    }
    g->video = sceVideoOutOpen(ORBIS_VIDEO_USER_MAIN, ORBIS_VIDEO_OUT_BUS_MAIN, 0, NULL);
    if (g->video < 0)
    {
        status = g->video;
        goto fail;
    }
    OrbisVideoOutBufferAttribute attr;
    sceVideoOutSetBufferAttribute(&attr, ORBIS_VIDEO_OUT_PIXEL_FORMAT_A8B8G8R8_SRGB, ORBIS_VIDEO_OUT_TILING_MODE_LINEAR,
                                  ORBIS_VIDEO_OUT_ASPECT_RATIO_16_9, width, height, g->display[0].pitch);
    g->group = sceVideoOutRegisterBuffers(g->video, 0, addresses, 2, &attr);
    if (g->group < 0)
    {
        status = g->group;
        goto fail;
    }
    *result = g;
    return 0;
fail:
    wind_gnm_close(g);
    return status;
}

static uint32_t pm4(unsigned opcode, unsigned payload)
{
    return 0xc0000000u | ((payload - 1u) << 16) | (opcode << 8);
}

static void emit(WindGnm *g, const uint32_t *words, size_t count)
{
    memcpy(g->cursor, words, count * sizeof(uint32_t));
    g->cursor += count;
}

// PM4 register offsets are dwords relative to the corresponding register bank.
#define WORDS(...)                                                                                                     \
    do                                                                                                                 \
    {                                                                                                                  \
        const uint32_t data[] = {__VA_ARGS__};                                                                         \
        emit(g, data, sizeof(data) / 4);                                                                               \
    } while (0)
#define CTX(reg, ...)                                                                                                  \
    do                                                                                                                 \
    {                                                                                                                  \
        const uint32_t values[] = {__VA_ARGS__};                                                                       \
        WORDS(pm4(PKT_SET_CONTEXT_REG, 1 + sizeof(values) / 4), ((reg) - 0x28000) / 4);                                \
        emit(g, values, sizeof(values) / 4);                                                                           \
    } while (0)

static uint32_t bits(float f)
{
    uint32_t u;
    memcpy(&u, &f, sizeof(u));
    return u;
}

static int bind_fragment(WindGnm *g, WindGnmProgram *program)
{
    // The built-in PS uses T# + S# in s[0:11]. WindFX s[12:15] holds a
    // constant V# or a pointer to an extended descriptor table.
    uintptr_t address = program ? (uintptr_t)program->memory.base : (uintptr_t)g->work.base + 256;
    // 12 VGPRs, 16 SGPRs including the saved EXEC pair, plus VCC.
    uint32_t resources = program ? program->resources : 0x82;
    uint32_t ps[] = {address >> 8, 0, 0x000c0000u | resources, (program ? 16 : 12) << 1, 0, 4, 2, 2, 2, 1 << 24,
                     0x10,         15};
    if (program && program->dual)
    {
        ps[5] = 0x44; // SPI_SHADER_COL_FORMAT, FP16_ABGR for MRT0 and MRT1
        ps[11] = 0xff;
    }
    int status = sceGnmSetPsShader350(g->cursor, 40, ps);
    if (status)
        return g->error = status;
    g->cursor += 40;
    CTX(0x28644, 0, 1); // UV = PARAM0, color = PARAM1
    g->active = program;
    return 0;
}

static int bind_vertex(WindGnm *g, int mode)
{
    // User V# descriptors: vertex stream, material, matrices, weights.
    // Both transform variants use v0..43. For instancing, VGPR_COMP_CNT=3
    // supplies v3 with the plain instance ID, independent of the step rates.
    static const struct { uint32_t offset, rsrc1, user_sgprs; } modes[] = {
        [VS_SPRITE] = {0, 0x000c0002, 4},
        [VS_MESH] = {1024, 0x000c00c4, 8},
        [VS_SKINNED] = {SKINNED_OFFSET, 0x000c00ca, 16},
        [VS_INSTANCED] = {INSTANCED_OFFSET, 0x030c00ca, 12},
    };
    uint32_t shader = ((uintptr_t)g->work.base + modes[mode].offset) >> 8;
    uint32_t vs[] = {shader, 0, modes[mode].rsrc1, modes[mode].user_sgprs << 1, (mode ? 2 : 1) << 1, 4, 0};
    int status = sceGnmSetVsShader(g->cursor, 29, vs, 0);
    if (status)
        return g->error = status;
    g->cursor += 29;
    return 0;
}

static void bind_color(WindGnm *g, WindGnmImage *img, int slot)
{
    const int msaa = !slot && img->multisample.base != NULL;
    uintptr_t address = msaa ? (uintptr_t)img->multisample.base : (uintptr_t)img->memory.base;
    uint32_t pitch = img->pitch / 8 - 1;
    uint32_t rows = msaa ? tile_height(img) : img->height;
    uint32_t tile = msaa ? THIN_2D : LINEAR_ALIGNED;
    uint32_t samples = msaa ? (2u << 12) | (2u << 15) : 0;
    // CB_COLOR1 is either the second color output or the single-sample resolve.
    CTX((slot ? 0x28c9c : 0x28c60), address >> 8, pitch | (pitch << 20), img->pitch * rows / 64 - 1, 0,
        (FORMAT_RGBA8 << 2) | (1u << 15) | (1u << 17), tile | (tile << 5) | samples, 0, 0, 0, 0, 0, 0, 0, 0);
    WORDS(pm4(0x10, 1), img->width | (img->height << 16));
}

static void bind_depth(WindGnm *g, WindGnmImage *img)
{
    if (!img->depth.base)
    {
        CTX(0x28040, 0, 0);
        return;
    }
    const int msaa = img->multisample.base != NULL;
    const uint32_t pitch = tile_pitch(img), rows = tile_height(img);
    const uint32_t base = (uintptr_t)img->depth.base >> 8;
    const uint32_t tile = msaa ? DEPTH_2D_1K : DEPTH_2D_256;
    // DB_Z_INFO through DB_DEPTH_SLICE, Z32_FLOAT with no stencil or HTILE.
    CTX(0x28040, 3u | (msaa ? 2u << 2 : 0) | (tile << 13) | (tile << 20) | (1u << 31),
        0, base, 0, base, 0, (pitch / 8 - 1) | ((rows / 8 - 1) << 11), pitch * rows / 64 - 1);
    CTX(0x2803c, 0); // DB_DEPTH_INFO
    CTX(0x28008, 0); // DB_DEPTH_VIEW
    CTX(0x28014, 0); // DB_HTILE_DATA_BASE
    CTX(0x28abc, 0); // DB_HTILE_SURFACE
    WORDS(pm4(0x10, 1), img->width | (img->height << 16));
}

static void sample_state(WindGnm *g, int msaa)
{
    // Four samples per pixel. Each byte is a signed Y:X pair in sixteenths
    // from the pixel center: (-2,-6), (6,-2), (-6,2), (2,6).
    uint32_t pattern = msaa ? 0x622ae6aeu : 0;
    CTX(0x28a48, msaa ? 1 : 0); // PA_SC_MODE_CNTL_0
    CTX(0x28804, (1u << 16) | (msaa ? 2u | (2u << 8) | (2u << 12) : 0)); // DB_EQAA
    CTX(0x28bd4, 0x32103210u, 0x32103210u);
    CTX(0x28be0, msaa ? 2u | (6u << 13) | (2u << 20) : 0); // PA_SC_AA_CONFIG
    CTX(0x28bf8, pattern, 0, 0, 0, pattern, 0, 0, 0, pattern, 0, 0, 0, pattern, 0, 0, 0, ~0u, ~0u);
}

static int begin(WindGnm *g, WindGnmImage *dst, WindGnmProgram *program)
{
    int n = sceGnmDrawInitDefaultHardwareState350(g->commands, 256);
    if (n < 1 || n > 256)
        return g->error = BAD_DRAW_STATE;
    g->cursor = g->commands + n;
    // Write back/invalidate L2 and invalidate vector and scalar caches.
    WORDS(pm4(PKT_ACQUIRE_MEM, 6), (1u << 18) | (3u << 22) | (1u << 27), ~0u, 0xffu, 0, 0, 10);
    CTX(0x28814, (2u << 5) | (2u << 8)); // solid fill on both faces
    uint32_t extent = dst->width | (dst->height << 16);
    bind_color(g, dst, 0);
    bind_depth(g, dst);
    sample_state(g, dst->multisample.base != NULL);
    CTX(0x28800, 0); // 2D batches neither read nor write depth
    CTX(0x28808, (0xccu << 16) | (1u << 4)); // CB_NORMAL, ROP3_COPY
    CTX(0x28238, 15);
    CTX(0x28030, 0, extent);
    CTX(0x282d0, 0, bits(1.0f));
    float x = 0.5f * dst->width, y = 0.5f * dst->height;
    CTX(0x2843c, bits(x), bits(x), bits(-y), bits(y), bits(0.5f), bits(0.5f));
    int status = bind_vertex(g, VS_SPRITE);
    if (status)
        return status;
    status = bind_fragment(g, program);
    if (status)
        return status;
    WORDS(pm4(PKT_SET_UCONFIG_REG, 2), (0x30908 - 0x30000) / 4, 4); // triangle list
    g->target = dst;
    return 0;
}

static uint32_t blending(int mode)
{
    enum
    {
        ZERO = 0,
        ONE = 1,
        INV_SRC_RGB = 3,
        SRC_A = 4,
        INV_SRC_A = 5,
        DST_A = 6,
        DST_RGB = 8
    };
    unsigned src = ONE, dst = INV_SRC_A, asrc = ONE, adst = INV_SRC_A;
    switch (mode)
    {
    case WIND_GNM_COPY:
        return 0;
    case WIND_GNM_NORMAL:
        break;
    case WIND_GNM_ADDITIVE:
        dst = ONE;
        asrc = ZERO;
        adst = ONE;
        break;
    case WIND_GNM_MULTIPLY:
        src = DST_RGB;
        break;
    case WIND_GNM_SCREEN:
        dst = INV_SRC_RGB;
        break;
    case WIND_GNM_SOURCE_DEST_ALPHA:
        dst = adst = DST_A;
        asrc = SRC_A;
        break;
    }
    return (3u << 29) | src | (dst << 8) | (asrc << 16) | (adst << 24);
}

static void texture_descriptor(uint32_t *out, WindGnmImage *src, int linear, int repeat)
{
    uintptr_t t = (uintptr_t)src->memory.base;
    const uint32_t address_mode = repeat ? 0 : (2u | (2u << 3) | (2u << 6));
    // S# MAX_LOD is 4.8 fixed point. Match the mip filter to the XY filter.
    const uint32_t last = src->last_level;
    const uint32_t levels = last ? (last << 16) | (1u << 25) : 0;
    const uint32_t mip_filter = last ? (linear ? 2u : 1u) << 26 : 0;
    const uint32_t descriptor[12] = {t >> 8,
          (src->data_format << 20) | (src->number_format << 26) | (1u << 30),
          (src->width - 1u) | ((src->height - 1u) << 14) | (7u << 28),
          src->swizzle | levels | (LINEAR_ALIGNED << 20) | (1u << 26) | (9u << 28), (src->pitch - 1u) << 13, 0, 0, 0,
          address_mode, last << 20, (linear ? (5u << 20) : 0) | mip_filter, 0};
    memcpy(out, descriptor, sizeof(descriptor));
}

static void bind_texture(WindGnm *g, WindGnmImage *src, int linear, int repeat)
{
    uint32_t descriptor[12];
    texture_descriptor(descriptor, src, linear, repeat);
    WORDS(pm4(PKT_SET_SH_REG, 13), (0xb030 - 0xb000) / 4);
    emit(g, descriptor, 12);
}

#include "wind_gnm_mesh.inc"

int wind_gnm_draw(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, const WindGnmVertex *vertices, int count, int mode,
                  int linear)
{
    return wind_gnm_draw_effect(g, dst, src, vertices, count, mode, linear, NULL, NULL, 0);
}

int wind_gnm_draw_effect(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, const WindGnmVertex *vertices, int count,
                         int mode, int linear, WindGnmProgram *program, const float *constants, int constant_bytes)
{
    return wind_gnm_draw_batch(g, dst, src, vertices, count, mode, linear, program, constants, constant_bytes, NULL);
}

int wind_gnm_draw_batch(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, const WindGnmVertex *vertices, int count,
                        int mode, int linear, WindGnmProgram *program, const float *constants, int constant_bytes,
                        const WindGnmRect *scissor)
{
    return wind_gnm_draw_material(g, dst, src, vertices, count, mode, linear, program, constants, constant_bytes,
                                  scissor, NULL, NULL);
}

int wind_gnm_draw_material(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, const WindGnmVertex *vertices, int count,
                           int mode, int linear, WindGnmProgram *program, const float *constants, int constant_bytes,
                           const WindGnmRect *scissor, WindGnmImage *detail, WindGnmImage *second)
{
    if (program &&
        (program->owner != g || constant_bytes != (int)program->constant_bytes || (!constants && constant_bytes)))
        return INVALID_ARGUMENT;
    if (!g || !vertices || !src || src->owner != g ||
        (dst && (dst->owner != g || dst->data_format != FORMAT_RGBA8 || dst->last_level)) ||
        src == dst || count <= 0 || count > VERTICES || count % 3 || mode < -1 || mode > WIND_GNM_SOURCE_DEST_ALPHA)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    if (!dst)
        dst = &g->display[g->current];
    if (!!detail != (program && program->table) || !!second != (program && program->dual) ||
        (detail && (detail->owner != g || detail == dst || detail == second)) ||
        (second && (second->owner != g || src == second || dst == second || dst->multisample.base ||
                    second->multisample.base || second->last_level || second->data_format != FORMAT_RGBA8 ||
                    dst->width != second->width || dst->height != second->height)))
        return INVALID_ARGUMENT;
    if (scissor && (scissor->left < 0 || scissor->top < 0 || scissor->right <= scissor->left ||
                    scissor->bottom <= scissor->top || scissor->right > (int)dst->width ||
                    scissor->bottom > (int)dst->height))
        return INVALID_ARGUMENT;
    if (g->mesh_mode || (g->target && (dst != g->target || second != g->second)) || g->vertex_count + count > VERTICES ||
        g->cursor - g->commands + 384 > COMMAND_BYTES / 4 || (program && g->constant_count == CONSTANT_CAPACITY))
    {
        int status = wind_gnm_finish(g);
        if (status)
            return status;
    }
    if (!g->target)
    {
        int status = begin(g, dst, program);
        if (status)
            return status;
        if (second)
        {
            bind_color(g, second, 1);
            CTX(0x28238, 0xff);
            g->second = second;
        }
    }
    else if (g->active != program)
    {
        int status = bind_fragment(g, program);
        if (status)
            return status;
    }
    WindGnmVertex *gpu = g->vertices + g->vertex_count;
    memcpy(gpu, vertices, (size_t)count * sizeof(*vertices));
    g->vertex_count += count;
    uintptr_t v = (uintptr_t)gpu;
    // SPI_SHADER_USER_DATA_VS_0: float4 vertex buffer, stride 32.
    WORDS(pm4(PKT_SET_SH_REG, 5), (0xb130 - 0xb000) / 4, v, (v >> 32) | (32u << 16), count,
          XYZW | (7u << 12) | (14u << 15) | (4u << 27));
    bind_texture(g, src, linear, 0);
    if (program)
    {
        if (constant_bytes || detail)
        {
            // The second T# + S# and optional constant V# are fetched by
            // scalar loads from an immutable per-batch descriptor table.
            uint8_t *data = g->constants + SPRITE_BYTES * g->constant_count++;
            if (constant_bytes)
                memcpy(data, constants, (size_t)constant_bytes);
            uintptr_t address = (uintptr_t)data;
            uint32_t descriptor[4] = {address, address >> 32, constant_bytes, XYZW | (7u << 12) | (14u << 15) | (4u << 27)};
            if (detail)
            {
                uint32_t *table = (uint32_t *)(data + CONSTANT_BYTES);
                texture_descriptor(table, detail, linear, 0);
                memcpy(table + 12, descriptor, sizeof(descriptor));
                address = (uintptr_t)table;
                descriptor[0] = address;
                descriptor[1] = address >> 32;
                descriptor[2] = descriptor[3] = 0;
            }
            WORDS(pm4(PKT_SET_SH_REG, 5), (0xb060 - 0xb000) / 4);
            emit(g, descriptor, 4);
        }
        program->used = g->submitted + 1;
    }
    // PA_SC_SCREEN_SCISSOR_TL/BR are sticky across draws in a command buffer.
    CTX(0x28030, scissor ? scissor->left | (scissor->top << 16) : 0,
        scissor ? (uint32_t)(scissor->right | (scissor->bottom << 16)) : dst->width | (dst->height << 16));
    CTX(0x28780, blending(mode), second ? blending(mode) : 0);
    int status = sceGnmDrawIndexAuto(g->cursor, 7, count, (OrbisGnmDrawFlags){0});
    if (status)
        return g->error = status;
    g->cursor += 7;
    src->used = dst->used = g->submitted + 1;
    if (detail)
        detail->used = g->submitted + 1;
    if (second)
        second->used = g->submitted + 1;
    return 0;
}

static int resolve_color(WindGnm *g)
{
    WindGnmImage *dst = g->target;
    if ((g->mesh_mode && bind_vertex(g, VS_SPRITE)) || ((g->mesh_mode || g->active) && bind_fragment(g, NULL)))
        return g->error;
    WORDS(pm4(0x46, 1), 0x31); // FLUSH_AND_INV_CB_PIXEL_DATA
    bind_color(g, dst, 1);
    CTX(0x28030, 0, dst->width | (dst->height << 16));
    CTX(0x28800, 0);
    CTX(0x28808, (0xccu << 16) | (3u << 4)); // CB_RESOLVE
    CTX(0x28780, 0);
    CTX(0x28238, 15);
    uintptr_t v = (uintptr_t)g->work.base + 512;
    WORDS(pm4(PKT_SET_SH_REG, 5), (0xb130 - 0xb000) / 4, v, (v >> 32) | (32u << 16), 3,
          XYZW | (7u << 12) | (14u << 15) | (4u << 27));
    int status = sceGnmDrawIndexAuto(g->cursor, 7, 3, (OrbisGnmDrawFlags){0});
    if (status)
        return g->error = status;
    g->cursor += 7;
    return 0;
}

static int submit(WindGnm *g, uint32_t event);

int wind_gnm_finish(WindGnm *g)
{
    if (!g)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    if (!g->target)
        return 0;
    if (g->mesh_mode)
        WORDS(pm4(0x46, 1), 0x2a); // DB_CACHE_FLUSH_AND_INV
    if (g->target->multisample.base && resolve_color(g))
        return g->error;
    return submit(g, 0x2d); // FLUSH_AND_INV_CB_DATA_TS
}

static int submit(WindGnm *g, uint32_t event)
{
    // Write 64 bits without an IRQ. Selector 3 is not accepted by the
    // EVENT_WRITE_EOP path in shadPS4 0.21.0.
    uintptr_t label = (uintptr_t)g->fence;
    uint64_t serial = ++g->submitted;
    WORDS(pm4(PKT_EVENT_WRITE_EOP, 5), event | (5u << 8), label, (label >> 32) | (2u << 29), serial, serial >> 32);
    void *dcb = g->commands;
    uint32_t bytes = (uint32_t)(g->cursor - g->commands) * 4;
    __asm__ volatile("sfence" ::: "memory");
    int status = sceGnmSubmitCommandBuffers(1, &dcb, &bytes, NULL, NULL);
    if (status)
        return g->error = status;
    g->in_flight = 1;
    status = sceGnmSubmitDone();
    uint64_t start = sceKernelGetProcessTime();
    while (*g->fence != serial)
    {
        if (sceKernelGetProcessTime() - start >= WAIT_US)
            return g->error = GPU_TIMEOUT;
        sceKernelUsleep(100);
    }
    __asm__ volatile("lfence" ::: "memory");
    g->in_flight = 0;
    if (status)
        return g->error = status;
    g->cursor = g->commands;
    g->vertex_count = 0;
    g->constant_count = 0;
    g->active = NULL;
    g->mesh_mode = 0;
    g->target = g->second = NULL;
    return 0;
}

#include "wind_gnm_compute.inc"

int wind_gnm_map(WindGnm *g, WindGnmImage *img, uint32_t **address, int *pitch)
{
    if (!g || !address || !pitch || (img && (img->owner != g || img->data_format != FORMAT_RGBA8 || img->last_level)))
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    if (!img)
        img = &g->display[g->current];
    if (img->used > g->submitted)
    {
        int status = wind_gnm_finish(g);
        if (status)
            return status;
    }
    if (img->multisample.base)
    {
        // The emulator only schedules linear readback for a draw attachment.
        // Resolve still feeds GPU consumers directly. For CPU reads copy it
        // through a point-sampled, single-sample draw into a staging image.
        WindGnmImage *stage = &g->readback;
        if (!stage->memory.base || stage->width != img->width || stage->height != img->height)
        {
            int status = free_storage(stage);
            if (status)
                return status;
            status = create_storage(g, stage, img->width, img->height);
            if (status)
                return status;
        }
        const WindGnmVertex triangle[] = {
            {-1, 1, 0, 0, 1, 1, 1, 1}, {3, 1, 2, 0, 1, 1, 1, 1}, {-1, -3, 0, 2, 1, 1, 1, 1}};
        int status = wind_gnm_draw(g, stage, img, triangle, 3, WIND_GNM_COPY, 0);
        if (!status)
            status = wind_gnm_finish(g);
        if (status)
            return status;
        img = stage;
    }
    *address = img->memory.base;
    *pitch = img->pitch;
    return 0;
}

int wind_gnm_free_image(WindGnm *g, WindGnmImage *img)
{
    if (!g || !img)
        return INVALID_ARGUMENT;
    WindGnmImage **slot = &g->images;
    while (*slot && *slot != img)
        slot = &(*slot)->next;
    if (!*slot)
        return INVALID_ARGUMENT;
    if (img->used > g->submitted || g->error)
    {
        int status = wind_gnm_finish(g);
        if (status)
            return status;
    }
    int status = free_storage(img);
    *slot = img->next;
    free(img);
    return status;
}

int wind_gnm_present(WindGnm *g)
{
    int status = wind_gnm_finish(g);
    if (status)
        return status;
    status = sceVideoOutSubmitFlip(g->video, g->current, ORBIS_VIDEO_OUT_FLIP_VSYNC, ++g->presented);
    if (status)
        return g->error = status;
    uint64_t start = sceKernelGetProcessTime();
    OrbisVideoOutFlipStatus s;
    for (;;)
    {
        status = sceVideoOutGetFlipStatus(g->video, &s);
        if (status)
            return g->error = status;
        if ((uint64_t)s.flipArg == g->presented)
            break;
        if (sceKernelGetProcessTime() - start >= WAIT_US)
            return g->error = FLIP_TIMEOUT;
        sceKernelUsleep(300);
    }
    if (s.currentBuffer != g->current)
        return g->error = BAD_FLIP;
    g->current ^= 1;
    return 0;
}

static void record(int *first, int status)
{
    if (!*first && status)
        *first = status;
}

int wind_gnm_close(WindGnm *g)
{
    if (!g)
        return INVALID_ARGUMENT;
    int status = wind_gnm_finish(g);
    // On a hung GPU there is no proof that command, vertex or image memory
    // has stopped being used. Keep those mappings until process teardown.
    if (g->in_flight && *g->fence != g->submitted)
        return GPU_TIMEOUT;
    if (g->group >= 0)
        record(&status, sceVideoOutUnregisterBuffers(g->video, g->group));
    if (g->video >= 0)
        record(&status, sceVideoOutClose(g->video));
    while (g->buffers)
    {
        WindGnmBuffer *buffer = g->buffers;
        g->buffers = buffer->next;
        record(&status, release(&buffer->memory));
        free(buffer);
    }
    while (g->meshes)
    {
        WindGnmMesh *mesh = g->meshes;
        g->meshes = mesh->next;
        record(&status, release(&mesh->memory));
        free(mesh);
    }
    while (g->programs)
    {
        WindGnmProgram *program = g->programs;
        g->programs = program->next;
        record(&status, release(&program->memory));
        free(program);
    }
    while (g->images)
    {
        WindGnmImage *img = g->images;
        g->images = img->next;
        record(&status, free_storage(img));
        free(img);
    }
    for (int i = 0; i < 2; ++i)
        record(&status, free_storage(&g->display[i]));
    record(&status, free_storage(&g->readback));
    record(&status, release(&g->work));
    free(g);
    return status;
}
