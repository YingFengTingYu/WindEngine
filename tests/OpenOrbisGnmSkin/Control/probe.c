#include "wind_gnm.h"
#include <stdio.h>
#include <string.h>

#define CHECK(expr)                                                                             \
    do                                                                                          \
    {                                                                                           \
        int status = (expr);                                                                    \
        if (status)                                                                             \
        {                                                                                       \
            printf("GNM skin FAIL %s code=%08x\n", #expr, status);                              \
            return 1;                                                                           \
        }                                                                                       \
    } while (0)

typedef struct { float m[16]; } Matrix;
static const uint32_t order[] = {0, 1, 2, 1, 3, 2};
static const WindGnmMeshVertex quad[] = {
    {.position = {-2, -2, 0.5f}, .color = {1, 1, 1, 1}},
    {.position = { 2, -2, 0.5f}, .color = {1, 1, 1, 1}},
    {.position = {-2,  2, 0.5f}, .color = {1, 1, 1, 1}},
    {.position = { 2,  2, 0.5f}, .color = {1, 1, 1, 1}}
};

static Matrix transform(float x, float y, float sx, float sy, float z)
{
    return (Matrix){{sx, 0, 0, 0, 0, sy, 0, 0, 0, 0, 1, 0, x, y, z, 1}};
}

static int start(WindGnm *g, WindGnmImage *white, WindGnmImage **target, int samples, int w, int h, float *c)
{
    uint64_t size;
    if (samples == 4)
        CHECK(wind_gnm_create_scene(g, w, h, target, &size));
    else
        CHECK(wind_gnm_create_image(g, w, h, target));
    WindGnmVertex bg[] = {{-1, -1, 0, 0, 0, 0, 0, 1}, {-1, 3, 0, 0, 0, 0, 0, 1}, {3, -1, 0, 0, 0, 0, 0, 1}};
    CHECK(wind_gnm_draw(g, *target, white, bg, 3, WIND_GNM_COPY, 0));
    CHECK(wind_gnm_clear_depth(g, *target, white, 1));
    Matrix vp = transform(-1, 1, 2.f / w, -2.f / h, 0);
    memcpy(c, vp.m, sizeof(vp));
    c[19] = c[22] = c[23] = 1;
    return 0;
}

static int skin(WindGnm *g, WindGnmImage *white, int samples)
{
    WindGnmImage *dst;
    float c[28] = {0};
    CHECK(start(g, white, &dst, samples, 128, 64, c));
    WindGnmSkinWeights weights[] = {
        {{3, 29, 142, 255}, {.125f, .125f, .375f, .375f}},
        {{3, 29, 142, 255}, {.375f, .125f, .125f, .375f}},
        {{3, 29, 142, 255}, {.125f, .375f, .375f, .125f}},
        {{3, 29, 142, 255}, {.375f, .375f, .125f, .125f}}
    };
    WindGnmMesh *mesh;
    if (!wind_gnm_create_skinned_mesh(g, quad, 4, order, 6, weights, 255, &mesh))
        return 2;
    CHECK(wind_gnm_create_skinned_mesh(g, quad, 4, order, 6, weights, 256, &mesh));
    memset(weights, 0, sizeof(weights));
    Matrix palette[256] = {0};
    if (!wind_gnm_draw_mesh(g, dst, white, mesh, c) ||
        !wind_gnm_draw_skinned_mesh(g, dst, white, mesh, c, palette[0].m, 255) ||
        !wind_gnm_update_mesh(g, mesh, quad, 4))
        return 3;
    // Four influences deform the square into a 14 x 12 rectangle. Reusing
    // one palette for 32 draws forces the constant arena to retire twice.
    for (int n = 0; n < 32; ++n)
    {
        int x = 8 + 16 * (n % 8), y = 8 + 16 * (n / 8);
        // Alternate a quarter turn before scaling. The rectangle's footprint
        // stays the same, but every other draw depends on off-diagonal terms.
        int joints[] = {3, 29, 142, 255};
        int offsets[][2] = {{16, 0}, {0, 16}, {-16, 0}, {0, -16}};
        for (int j = 0; j < 4; ++j)
        {
            int k = (j + n % 2) % 4;
            Matrix m = transform(x + offsets[k][0], y + offsets[k][1], 1.5f, 1, -.25f);
            if (n % 2)
            {
                m.m[0] = m.m[5] = 0;
                m.m[1] = 1;
                m.m[4] = -1.5f;
            }
            palette[joints[j]] = m;
        }
        for (int k = 0; k < 3; ++k)
            c[16 + k] = ((1 + n % 7) >> k) & 1;
        CHECK(wind_gnm_draw_skinned_mesh(g, dst, white, mesh, c, palette[0].m, 256));
    }
    memset(palette, 0, sizeof(palette));
    // A farther white draw must lose to the first palette even after a flush.
    WindGnmMesh *plain;
    CHECK(wind_gnm_create_mesh(g, quad, 4, order, 6, &plain));
    Matrix farther = transform(-.875f, .75f, 2.f / 128, -2.f / 64, 0);
    memcpy(c, farther.m, sizeof(farther));
    c[16] = c[17] = c[18] = 1;
    CHECK(wind_gnm_draw_mesh(g, dst, white, plain, c));
    CHECK(wind_gnm_free_mesh(g, mesh));
    CHECK(wind_gnm_free_mesh(g, plain));
    uint32_t *data;
    int pitch;
    CHECK(wind_gnm_map(g, dst, &data, &pitch));
    int covered = 0, errors = 0;
    for (int y = 0; y < 64; ++y)
        for (int x = 0; x < 128; ++x)
        {
            int tile = (y / 16) * 8 + x / 16;
            int color = 1 + tile % 7;
            int inside = x % 16 >= 1 && x % 16 < 15 && y % 16 >= 2 && y % 16 < 14;
            uint32_t expected = 0xff000000;
            if (inside)
                for (int k = 0; k < 3; ++k)
                    if (color & (1 << k))
                        expected |= 255u << (k * 8);
            uint32_t actual = data[y * pitch + x];
            covered += actual != 0xff000000;
            errors += expected != actual;
        }
    printf("GNM skin %dx joints=256 draws=32 covered=%d first=%08x last=%08x errors=%d\n",
           samples, covered, data[8 * pitch + 8], data[56 * pitch + 120], errors);
    CHECK(wind_gnm_free_image(g, dst));
    return errors ? 4 : 0;
}

static int instances(WindGnm *g, WindGnmImage *white, int samples)
{
    WindGnmImage *dst;
    float c[28] = {0};
    CHECK(start(g, white, &dst, samples, 272, 256, c));
    WindGnmMesh *mesh;
    CHECK(wind_gnm_create_mesh(g, quad, 4, order, 6, &mesh));
    Matrix worlds[257];
    for (int i = 0; i < 256; ++i)
        worlds[i] = transform(8 + 16 * (i % 16), 8 + 16 * (i / 16), 2, 3, 0);
    worlds[256] = transform(264, 8, 2, 3, 0);
    c[17] = 1;
    if (!wind_gnm_draw_instances(g, dst, white, mesh, c, worlds[0].m, 257))
        return 5;
    CHECK(wind_gnm_draw_instances(g, dst, white, mesh, c, worlds[0].m, 256));
    CHECK(wind_gnm_draw_instances(g, dst, white, mesh, c, worlds[256].m, 1));
    c[17] = 0;
    c[18] = 1;
    worlds[0] = transform(264, 40, 2, 3, 0);
    worlds[1] = transform(264, 56, 2, 3, 0);
    CHECK(wind_gnm_draw_instances(g, dst, white, mesh, c, worlds[0].m, 2));
    // If NUM_INSTANCES leaks, this half-transparent red draw is applied twice.
    Matrix single = transform(264.f / 136 - 1, 1 - 24.f / 128, 2.f / 136, -3.f / 128, 0);
    memcpy(c, single.m, sizeof(single));
    c[16] = 1;
    c[18] = 0;
    c[19] = .5f;
    c[24] = -1;
    CHECK(wind_gnm_draw_mesh(g, dst, white, mesh, c));
    CHECK(wind_gnm_free_mesh(g, mesh));
    uint32_t *data;
    int pitch;
    CHECK(wind_gnm_map(g, dst, &data, &pitch));
    int errors = 0, green = 0;
    for (int y = 0; y < 256; ++y)
        for (int x = 0; x < 272; ++x)
        {
            uint32_t actual = data[y * pitch + x];
            green += actual == 0xff00ff00;
            int inside = x % 16 >= 4 && x % 16 < 12 && y % 16 >= 2 && y % 16 < 14;
            if (!inside)
                errors += actual != 0xff000000;
            else if (x < 256 || y < 16)
                errors += actual != 0xff00ff00;
            else if (y < 32)
                errors += actual != 0xff000080 && actual != 0xff00007f;
            else
                errors += actual != (y < 64 ? 0xffff0000 : 0xff000000);
        }
    printf("GNM instances %dx green=%d last=%08x reset=%08x errors=%d\n",
           samples, green, data[8 * pitch + 264], data[24 * pitch + 264], errors);
    CHECK(wind_gnm_free_image(g, dst));
    return errors ? 6 : 0;
}

int main(void)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    WindGnm *g;
    WindGnmImage *white;
    uint32_t *pixels;
    int pitch;
    CHECK(wind_gnm_open(&g));
    CHECK(wind_gnm_create_image(g, 1, 1, &white));
    CHECK(wind_gnm_map(g, white, &pixels, &pitch));
    *pixels = 0xffffffff;
    CHECK(skin(g, white, 1));
    CHECK(instances(g, white, 1));
    CHECK(skin(g, white, 4));
    CHECK(instances(g, white, 4));
    CHECK(wind_gnm_close(g));
    puts("GNM skin PASS");
    return 0;
}
