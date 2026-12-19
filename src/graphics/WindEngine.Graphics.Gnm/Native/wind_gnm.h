#pragma once
#include <stdint.h>

// Each device and its images belong to one render thread. A null destination
// means the current back buffer. All operations return zero or an error code.
typedef struct WindGnm WindGnm;
typedef struct WindGnmImage WindGnmImage;
typedef struct WindGnmProgram WindGnmProgram;
typedef struct
{
    float x, y, u, v; // clip coordinates and normalized texture coordinates
    float r, g, b, a; // premultiplied
} WindGnmVertex;

enum
{
    WIND_GNM_WIDTH = 1280,
    WIND_GNM_HEIGHT = 720
};
enum
{
    WIND_GNM_BC1 = 1,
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
int wind_gnm_close(WindGnm *device);
int wind_gnm_create_image(WindGnm *device, int width, int height, WindGnmImage **result);
// Immutable, sampled only. Supply exactly one tightly packed mip in complete
// 4x4 blocks. Width and height are the logical dimensions in texels.
int wind_gnm_create_bc(WindGnm *device, int width, int height, int format, const void *blocks, int byte_count,
                       WindGnmImage **result, uint64_t *storage_bytes);
int wind_gnm_free_image(WindGnm *device, WindGnmImage *image);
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
int wind_gnm_finish(WindGnm *device);
int wind_gnm_present(WindGnm *device);
