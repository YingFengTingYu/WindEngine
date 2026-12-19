#pragma once
#include <stdint.h>

// Each device and its images belong to one render thread. A null destination
// means the current back buffer. All operations return zero or an error code.
typedef struct WindGnm WindGnm;
typedef struct WindGnmImage WindGnmImage;
typedef struct WindGnmProgram WindGnmProgram;
typedef struct WindGnmMesh WindGnmMesh;
typedef struct WindGnmBuffer WindGnmBuffer;
typedef struct
{
    uint32_t kind, slot;
    void *resource;
} WindGnmBinding;
typedef struct
{
    float position[3], normal[3], uv[2], color[4];
} WindGnmMeshVertex;
typedef struct
{
    uint16_t joints[4];
    float weights[4];
} WindGnmSkinWeights;
typedef struct
{
    float x, y, u, v; // clip coordinates and normalized texture coordinates
    float r, g, b, a; // premultiplied
} WindGnmVertex;
typedef struct
{
    int32_t left, top, right, bottom; // physical pixels, right and bottom exclusive
} WindGnmRect;

enum
{
    WIND_GNM_WIDTH = 1280,
    WIND_GNM_HEIGHT = 720,
    WIND_GNM_MAX_JOINTS = 256,
    WIND_GNM_MAX_INSTANCES = 256
};
enum
{
    WIND_GNM_RGBA8 = 0,
    WIND_GNM_BC1,
    WIND_GNM_BC2,
    WIND_GNM_BC3,
    WIND_GNM_BC4,
    WIND_GNM_BC5,
    WIND_GNM_BC6H_UFLOAT,
    WIND_GNM_BC7,
    WIND_GNM_BC6H_SFLOAT
};
enum
{
    WIND_GNM_COPY = -1,
    WIND_GNM_NORMAL,
    WIND_GNM_ADDITIVE,
    WIND_GNM_MULTIPLY,
    WIND_GNM_SCREEN,
    WIND_GNM_SOURCE_DEST_ALPHA
};

int wind_gnm_open(WindGnm **result);
int wind_gnm_open_display(int width, int height, WindGnm **result);
int wind_gnm_close(WindGnm *device);
// The direct heap is shared with CPU allocations. The second value is the
// largest contiguous range at 16 KiB alignment, not the sum of free ranges.
int wind_gnm_direct_memory(uint64_t *capacity, uint64_t *largest);
int wind_gnm_create_image(WindGnm *device, int width, int height, WindGnmImage **result);
// A sampled linear resolve plus four-sample color and D32 attachments.
int wind_gnm_create_scene(WindGnm *device, int width, int height, WindGnmImage **result, uint64_t *resolve_bytes);
// Immutable, sampled only. Supply exactly one tightly packed mip in complete
// 4x4 blocks. Width and height are the logical dimensions in texels.
int wind_gnm_create_bc(WindGnm *device, int width, int height, int format, const void *blocks, int byte_count,
                       WindGnmImage **result, uint64_t *storage_bytes);
// Immutable sampled texture. Offsets are in bytes, in descending resolution order.
// Each mip is tightly packed, but the mip ranges may be in any physical order.
int wind_gnm_create_texture(WindGnm *device, int width, int height, int format, const void *data, int byte_count,
                            const int *offsets, int levels, WindGnmImage **result, uint64_t *storage_bytes);
int wind_gnm_free_image(WindGnm *device, WindGnmImage *image);
int wind_gnm_create_mesh(WindGnm *device, const WindGnmMeshVertex *vertices, int vertex_count,
                         const uint32_t *indices, int index_count, WindGnmMesh **result);
// Immutable bind vertices and one set of weights per vertex. All four
// palette indices must be valid, including those with zero influence.
int wind_gnm_create_skinned_mesh(WindGnm *device, const WindGnmMeshVertex *vertices, int vertex_count,
                                 const uint32_t *indices, int index_count, const WindGnmSkinWeights *weights,
                                 int joint_count, WindGnmMesh **result);
int wind_gnm_update_mesh(WindGnm *device, WindGnmMesh *mesh, const WindGnmMeshVertex *vertices, int vertex_count);
int wind_gnm_free_mesh(WindGnm *device, WindGnmMesh *mesh);
// The 28 floats are matrix rows, tint, atlas offset and scale, then alpha
// threshold, prepared fog flag and half-texel insets (zero for full textures).
int wind_gnm_draw_mesh(WindGnm *device, WindGnmImage *target, WindGnmImage *texture, WindGnmMesh *mesh,
                       const float *constants);
// Matrix tables are copied on submission. Rows are contiguous in memory.
int wind_gnm_draw_skinned_mesh(WindGnm *device, WindGnmImage *target, WindGnmImage *texture, WindGnmMesh *mesh,
                               const float *constants, const float *palette, int joint_count);
int wind_gnm_draw_instances(WindGnm *device, WindGnmImage *target, WindGnmImage *texture, WindGnmMesh *mesh,
                            const float *constants, const float *worlds, int instance_count);
int wind_gnm_clear_depth(WindGnm *device, WindGnmImage *target, WindGnmImage *white, float depth);
enum
{
    WIND_GNM_CONSTANT = 1,
    WIND_GNM_STORAGE,
    WIND_GNM_RW_STORAGE,
    WIND_GNM_RW_IMAGE
};
int wind_gnm_create_buffer(WindGnm *device, int byte_count, WindGnmBuffer **result);
int wind_gnm_create_compute(WindGnm *device, const void *program, int byte_count, WindGnmBuffer **result);
int wind_gnm_free_buffer(WindGnm *device, WindGnmBuffer *buffer);
int wind_gnm_transfer_buffer(WindGnm *device, WindGnmBuffer *buffer, void *data, int byte_count, int write);
int wind_gnm_dispatch(WindGnm *device, WindGnmBuffer *program, const WindGnmBinding *bindings, int count,
                      uint32_t x, uint32_t y, uint32_t z);
// The returned RGBA8 pointer is valid until the next draw or disposal.
// The pitch is in pixels, including row padding.
int wind_gnm_map(WindGnm *device, WindGnmImage *image, uint32_t **address, int *pitch);
int wind_gnm_draw(WindGnm *device, WindGnmImage *target, WindGnmImage *texture, const WindGnmVertex *vertices,
                  int count, int blend, int linear);
// WindFX gfx700-sprite uses the built-in vertex fetch and one private fragment program.
int wind_gnm_create_program(WindGnm *device, const void *vs, int vs_bytes, const void *ps, int ps_bytes,
                            WindGnmProgram **result);
int wind_gnm_free_program(WindGnm *device, WindGnmProgram *program);
int wind_gnm_draw_effect(WindGnm *device, WindGnmImage *target, WindGnmImage *texture, const WindGnmVertex *vertices,
                         int count, int blend, int linear, WindGnmProgram *program, const float *constants,
                         int constant_bytes);
int wind_gnm_draw_batch(WindGnm *device, WindGnmImage *target, WindGnmImage *texture, const WindGnmVertex *vertices,
                        int count, int blend, int linear, WindGnmProgram *program, const float *constants,
                        int constant_bytes, const WindGnmRect *scissor);
int wind_gnm_draw_material(WindGnm *device, WindGnmImage *target, WindGnmImage *texture, const WindGnmVertex *vertices,
                           int count, int blend, int linear, WindGnmProgram *program, const float *constants,
                           int constant_bytes, const WindGnmRect *scissor, WindGnmImage *detail, WindGnmImage *second);
int wind_gnm_finish(WindGnm *device);
int wind_gnm_present(WindGnm *device);
