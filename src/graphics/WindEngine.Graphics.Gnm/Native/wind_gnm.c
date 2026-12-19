#include "wind_gnm.h"
#include "Shaders/sprite.h"
#include <orbis/GnmDriver.h>
#include <orbis/VideoOut.h>
#include <orbis/libkernel.h>
#include <stdlib.h>
#include <string.h>

enum
{
    PAGE = 16384,
    COMMAND_BYTES = 512 * 1024,
    VERTICES = 65536,
    CONSTANT_BYTES = 256,
    CONSTANT_CAPACITY = 1024,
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
    FORMAT_RGBA8 = 10,
    FORMAT_BC1 = 35,
    FORMAT_BC6 = 40,
    LINEAR_ALIGNED = 8,
    XYZW = 4 | (5 << 3) | (6 << 6) | (7 << 9),
    XYZ1 = 4 | (5 << 3) | (6 << 6) | (1 << 9),
    XY01 = 4 | (5 << 3) | (1 << 9),
    X001 = 4 | (1 << 9),
};
_Static_assert(sizeof(WindGnmVertex) == 32, "vertex ABI");
_Static_assert(sizeof(sprite_vs) <= 256 && sizeof(sprite_ps) <= 256, "shader slots");

typedef struct
{
    void *base;
    off_t offset;
    size_t bytes;
} Direct;

struct WindGnmImage
{
    Direct memory;
    uint32_t width, height, pitch;
    uint32_t data_format, number_format, swizzle;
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
    uint64_t used;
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
    WindGnmProgram *programs, *active;
    WindGnmImage display[2], *images, *target;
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

static int allocate(Direct *memory, size_t bytes)
{
    memory->bytes = (bytes + PAGE - 1) & ~(size_t)(PAGE - 1);
    int status = sceKernelAllocateDirectMemory(0, sceKernelGetDirectMemorySize(), memory->bytes, PAGE,
                                               ORBIS_KERNEL_WC_GARLIC, &memory->offset);
    if (status)
        return status;
    status = sceKernelMapDirectMemory(&memory->base, memory->bytes, ORBIS_KERNEL_PROT_CPU_RW | ORBIS_KERNEL_PROT_GPU_RW,
                                      0, memory->offset, PAGE);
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

int wind_gnm_create_bc(WindGnm *g, int width, int height, int format, const void *blocks, int byte_count,
                       WindGnmImage **result, uint64_t *storage_bytes)
{
    if (!result || !storage_bytes)
        return INVALID_ARGUMENT;
    *result = NULL;
    *storage_bytes = 0;
    if (!g || !blocks || width < 1 || width > 4096 || height < 1 || height > 4096 || format < WIND_GNM_BC1 ||
        format > WIND_GNM_BC6H_SFLOAT)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;

    const uint32_t block_bytes = format == WIND_GNM_BC1 || format == WIND_GNM_BC4 ? 8u : 16u;
    const uint32_t cols = (width + 3u) / 4, rows = (height + 3u) / 4;
    const uint32_t row_bytes = cols * block_bytes;
    if (byte_count != (int)(row_bytes * rows))
        return INVALID_ARGUMENT;

    // Linear-aligned GFX7 surfaces use 8-block row and 64-block slice
    // granularity for both 64-bit and 128-bit BC blocks. T# pitch is in texels.
    uint32_t stride = (cols + 7u) & ~7u;
    while ((stride * rows) % 64)
        stride += 8;
    WindGnmImage *img = calloc(1, sizeof(*img));
    if (!img)
        return OUT_OF_MEMORY;
    int status = allocate(&img->memory, (size_t)stride * rows * block_bytes);
    if (status)
    {
        free(img);
        return status;
    }
    uint8_t *dst = img->memory.base;
    const uint8_t *src = blocks;
    for (uint32_t y = 0; y < rows; ++y)
    {
        memcpy(dst, src, row_bytes);
        memset(dst + row_bytes, 0, stride * block_bytes - row_bytes);
        dst += stride * block_bytes;
        src += row_bytes;
    }

    img->owner = g;
    img->width = width;
    img->height = height;
    img->pitch = stride * 4;
    // DATA_FORMAT BC1..BC7 is contiguous. BC6 uses NUM_FORMAT UNORM
    // for unsigned float and SNORM for signed float on this generation.
    img->data_format = format == WIND_GNM_BC6H_SFLOAT ? FORMAT_BC6 : FORMAT_BC1 + format - 1;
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
    if (memcmp(header, "GPS1", 4) || resource > 0x3ff || constants > CONSTANT_BYTES || constants % 16 ||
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

int wind_gnm_open(WindGnm **result)
{
    if (!result)
        return INVALID_ARGUMENT;
    *result = NULL;
    WindGnm *g = calloc(1, sizeof(*g));
    if (!g)
        return OUT_OF_MEMORY;
    g->video = g->group = -1;
    // Isolate the completion label from shader, command and buffer cache pages.
    int status = allocate(&g->work, 2 * PAGE + COMMAND_BYTES + VERTICES * sizeof(WindGnmVertex) +
                                        CONSTANT_BYTES * CONSTANT_CAPACITY);
    if (status)
        goto fail;
    uint8_t *base = g->work.base;
    memcpy(base, sprite_vs, sizeof(sprite_vs));
    memcpy(base + 256, sprite_ps, sizeof(sprite_ps));
    g->fence = (volatile uint64_t *)(base + PAGE);
    *g->fence = 0;
    g->commands = g->cursor = (uint32_t *)(base + 2 * PAGE);
    g->vertices = (WindGnmVertex *)(base + 2 * PAGE + COMMAND_BYTES);
    g->constants = (uint8_t *)(g->vertices + VERTICES);
    void *addresses[2];
    for (int i = 0; i < 2; ++i)
    {
        status = create_storage(g, &g->display[i], WIND_GNM_WIDTH, WIND_GNM_HEIGHT);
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
                                  ORBIS_VIDEO_OUT_ASPECT_RATIO_16_9, WIND_GNM_WIDTH, WIND_GNM_HEIGHT,
                                  g->display[0].pitch);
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
    // The built-in PS uses T# + S# in s[0:11]. WindFX also has a V# in
    // s[12:15] for its float4 constants. The primitive mask follows these SGPRs.
    uintptr_t address = program ? (uintptr_t)program->memory.base : (uintptr_t)g->work.base + 256;
    uint32_t resources = program ? program->resources : 0x42;
    uint32_t ps[] = {address >> 8, 0, 0x000c0000u | resources, (program ? 16 : 12) << 1, 0, 4, 2, 2, 2, 1 << 24,
                     0x10,         15};
    int status = sceGnmSetPsShader350(g->cursor, 40, ps);
    if (status)
        return g->error = status;
    g->cursor += 40;
    CTX(0x28644, 0, 1); // UV = PARAM0, color = PARAM1
    g->active = program;
    return 0;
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
    uint32_t pitch = dst->pitch / 8 - 1;
    uint32_t extent = dst->width | (dst->height << 16);
    // CB_COLOR0: linear RGBA8 UNORM, normalized clamp and SIMPLE_FLOAT.
    CTX(0x28c60, (uintptr_t)dst->memory.base >> 8, pitch | (pitch << 20), dst->pitch * dst->height / 64 - 1, 0,
        (FORMAT_RGBA8 << 2) | (1u << 15) | (1u << 17), LINEAR_ALIGNED | (LINEAR_ALIGNED << 5), 0, 0, 0, 0, 0, 0, 0, 0);
    WORDS(pm4(0x10, 1), extent); // GNM NOP carries the real surface dimensions
    CTX(0x28238, 15);
    CTX(0x28030, 0, extent);
    CTX(0x282d0, 0, bits(1.0f));
    float x = 0.5f * dst->width, y = 0.5f * dst->height;
    CTX(0x2843c, bits(x), bits(x), bits(-y), bits(y), bits(0.5f), bits(0.5f));
    uint32_t shader = (uintptr_t)g->work.base >> 8;
    // The shared vertex fetch uses four user SGPRs (one V#).
    uint32_t vs[] = {shader, 0, 0x000c0002, 4 << 1, 1 << 1, 4, 0};
    int status = sceGnmSetVsShader(g->cursor, 29, vs, 0);
    if (status)
        return g->error = status;
    g->cursor += 29;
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

int wind_gnm_draw(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, const WindGnmVertex *vertices, int count, int mode,
                  int linear)
{
    return wind_gnm_draw_effect(g, dst, src, vertices, count, mode, linear, NULL, NULL, 0);
}

int wind_gnm_draw_effect(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, const WindGnmVertex *vertices, int count,
                         int mode, int linear, WindGnmProgram *program, const float *constants, int constant_bytes)
{
    if (program &&
        (program->owner != g || constant_bytes != (int)program->constant_bytes || (!constants && constant_bytes)))
        return INVALID_ARGUMENT;
    if (!g || !vertices || !src || src->owner != g || (dst && (dst->owner != g || dst->data_format != FORMAT_RGBA8)) ||
        src == dst || count <= 0 || count > VERTICES || count % 3 || mode < -1 || mode > WIND_GNM_SOURCE_DEST_ALPHA)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    if (!dst)
        dst = &g->display[g->current];
    if ((g->target && dst != g->target) || g->vertex_count + count > VERTICES ||
        g->cursor - g->commands + 128 > COMMAND_BYTES / 4 || (program && g->constant_count == CONSTANT_CAPACITY))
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
    uintptr_t v = (uintptr_t)gpu, t = (uintptr_t)src->memory.base;
    // SPI_SHADER_USER_DATA_VS_0: float4 vertex buffer, stride 32.
    WORDS(pm4(PKT_SET_SH_REG, 5), (0xb130 - 0xb000) / 4, v, (v >> 32) | (32u << 16), count,
          XYZW | (7u << 12) | (14u << 15) | (4u << 27));
    // SPI_SHADER_USER_DATA_PS_0: one linear 2D RGBA or BC texture and a
    // clamp-to-edge sampler. Both point and bilinear modes sample level 0.
    WORDS(pm4(PKT_SET_SH_REG, 13), (0xb030 - 0xb000) / 4, t >> 8,
          (src->data_format << 20) | (src->number_format << 26) | (1u << 30),
          (src->width - 1u) | ((src->height - 1u) << 14) | (7u << 28),
          src->swizzle | (LINEAR_ALIGNED << 20) | (1u << 26) | (9u << 28), (src->pitch - 1u) << 13, 0, 0, 0,
          2u | (2u << 3) | (2u << 6), 0, linear ? (5u << 20) : 0, 0);
    if (program)
    {
        if (constant_bytes)
        {
            // Each batch keeps immutable bytes until the EOP fence completes.
            uint8_t *data = g->constants + CONSTANT_BYTES * g->constant_count++;
            memcpy(data, constants, (size_t)constant_bytes);
            uintptr_t address = (uintptr_t)data;
            WORDS(pm4(PKT_SET_SH_REG, 5), (0xb060 - 0xb000) / 4, address, address >> 32, constant_bytes,
                  XYZW | (7u << 12) | (14u << 15) | (4u << 27));
        }
        program->used = g->submitted + 1;
    }
    CTX(0x28780, blending(mode));
    int status = sceGnmDrawIndexAuto(g->cursor, 7, count, (OrbisGnmDrawFlags){0});
    if (status)
        return g->error = status;
    g->cursor += 7;
    src->used = dst->used = g->submitted + 1;
    return 0;
}

int wind_gnm_finish(WindGnm *g)
{
    if (!g)
        return INVALID_ARGUMENT;
    if (g->error)
        return g->error;
    if (!g->target)
        return 0;
    // FLUSH_AND_INV_CB_DATA_TS, write 64 bits without an IRQ. Selector 3
    // is not accepted by the EVENT_WRITE_EOP path in shadPS4 0.21.0.
    uintptr_t label = (uintptr_t)g->fence;
    uint64_t serial = ++g->submitted;
    WORDS(pm4(PKT_EVENT_WRITE_EOP, 5), 0x2d | (5u << 8), label, (label >> 32) | (2u << 29), serial, serial >> 32);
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
    g->target = NULL;
    return 0;
}

int wind_gnm_map(WindGnm *g, WindGnmImage *img, uint32_t **address, int *pitch)
{
    if (!g || !address || !pitch || (img && (img->owner != g || img->data_format != FORMAT_RGBA8)))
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
    int status = release(&img->memory);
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
        record(&status, release(&img->memory));
        free(img);
    }
    for (int i = 0; i < 2; ++i)
        record(&status, release(&g->display[i].memory));
    record(&status, release(&g->work));
    free(g);
    return status;
}
