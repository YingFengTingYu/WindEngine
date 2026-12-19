#include "wind_gnm.h"
#include <stdio.h>
#include <stdlib.h>

#define CHECK(expr)                                                                                                    \
    do                                                                                                                 \
    {                                                                                                                  \
        int e = (expr);                                                                                                \
        if (e)                                                                                                         \
        {                                                                                                              \
            printf("GNM scene FAIL %s code=%08x\n", #expr, e);                                                         \
            return 1;                                                                                                  \
        }                                                                                                              \
    } while (0)

static void quad(WindGnmVertex v[6], float rgb)
{
    for (int i = 0; i < 6; ++i)
    {
        float u = i == 1 || i == 3 || i == 4, t = i == 2 || i == 4 || i == 5;
        v[i] = (WindGnmVertex){2 * u - 1, 1 - 2 * t, u, t, rgb, rgb, rgb, 1};
    }
}

static int triangle(WindGnm *gpu, WindGnmImage *dst, WindGnmImage *white, int width, int height, int mirror)
{
    WindGnmVertex v[6];
    quad(v, 0);
    CHECK(wind_gnm_draw(gpu, dst, white, v, 6, WIND_GNM_COPY, 0));
    int x[] = {1, width - 2, 3}, y[] = {1, 3, height - 2};
    for (int i = 0; i < 3; ++i)
    {
        int u = mirror ? width - 1 - x[i] : x[i];
        v[i] = (WindGnmVertex){2.f * u / width - 1, 1 - 2.f * y[i] / height, 0, 0, 1, 1, 1, 1};
    }
    return wind_gnm_draw(gpu, dst, white, v, 3, WIND_GNM_COPY, 0);
}

static int scene(WindGnm *gpu, WindGnmImage *white, int width, int height)
{
    WindGnmImage *single, *ms, *sample;
    uint64_t resolve_bytes;
    CHECK(wind_gnm_create_image(gpu, width, height, &single));
    CHECK(wind_gnm_create_scene(gpu, width, height, &ms, &resolve_bytes));
    CHECK(wind_gnm_create_image(gpu, width, height, &sample));
    printf("GNM scene %dx%d storage=%llu\n", width, height, (unsigned long long)resolve_bytes);
    CHECK(triangle(gpu, single, white, width, height, 0));
    CHECK(triangle(gpu, ms, white, width, height, 0));
    uint32_t *baseline, *pixels, *result;
    int stride, pitch, dest;
    CHECK(wind_gnm_map(gpu, ms, &pixels, &pitch));
    CHECK(wind_gnm_map(gpu, single, &baseline, &stride));

    int partial[2] = {0};
    for (int y = 0; y < height; ++y)
        for (int x = 0; x < width; ++x)
        {
            unsigned a = baseline[y * stride + x], b = pixels[y * pitch + x];
            partial[0] += a != 0xff000000 && a != 0xffffffff;
            partial[1] += b != 0xff000000 && b != 0xffffffff;
        }
    printf("GNM scene %dx%d partial=%d/%d center=%08x last=%08x\n", width, height, partial[0], partial[1],
           pixels[6 * pitch + 6], pixels[(height - 1) * pitch + width - 1]);
    if (partial[0] || partial[1] < height || pixels[6 * pitch + 6] != 0xffffffff ||
        pixels[(height - 1) * pitch + width - 1] != 0xff000000)
        return 2;

    CHECK(triangle(gpu, ms, white, width, height, 1));
    WindGnmVertex v[6];
    quad(v, 1);
    CHECK(wind_gnm_draw(gpu, sample, ms, v, 6, WIND_GNM_COPY, 0));
    CHECK(wind_gnm_map(gpu, sample, &result, &dest));
    CHECK(wind_gnm_map(gpu, ms, &pixels, &pitch));
    printf("GNM scene %dx%d mirror=%08x/%08x sample=%08x/%08x\n", width, height,
           pixels[height / 2 * pitch + 3], pixels[height / 2 * pitch + width - 5],
           result[height / 2 * dest + 3], result[height / 2 * dest + width - 5]);
    if (pixels[height / 2 * pitch + 3] != 0xff000000 || pixels[height / 2 * pitch + width - 5] != 0xffffffff)
        return 3;
    for (int y = 0; y < height; ++y)
        for (int x = 0; x < width; ++x)
            if (pixels[y * pitch + x] != result[y * dest + x])
                return 4;
    CHECK(wind_gnm_free_image(gpu, sample));
    CHECK(wind_gnm_free_image(gpu, ms));
    CHECK(wind_gnm_free_image(gpu, single));
    return 0;
}

static int depth(WindGnm *gpu, WindGnmImage *white, int msaa)
{
    WindGnmImage *dst;
    uint64_t storage;
    if (msaa)
        CHECK(wind_gnm_create_scene(gpu, 64, 64, &dst, &storage));
    else
        CHECK(wind_gnm_create_image(gpu, 64, 64, &dst));
    WindGnmVertex v[6];
    quad(v, 0);
    CHECK(wind_gnm_draw(gpu, dst, white, v, 6, WIND_GNM_COPY, 0));
    WindGnmMeshVertex vertices[] = {
        {.position = {-0.9f, -0.9f, 0.5f}, .color = {1, 1, 1, 1}},
        {.position = {0.9f, -0.9f, 0.5f}, .color = {1, 1, 1, 1}},
        {.position = {0, 0.9f, 0.5f}, .color = {1, 1, 1, 1}}};
    WindGnmMesh *mesh;
    CHECK(wind_gnm_create_mesh(gpu, vertices, 3, (uint32_t[]){0, 1, 2}, 3, &mesh));
    CHECK(wind_gnm_clear_depth(gpu, dst, white, 1));
    float c[28] = {[0] = 1, [5] = 1, [10] = 1, [14] = -0.2f, [15] = 1, [16] = 1, [19] = 1, [22] = 1, [23] = 1};
    CHECK(wind_gnm_draw_mesh(gpu, dst, white, mesh, c));
    c[14] = 0.2f;
    c[16] = 0;
    c[17] = 1;
    CHECK(wind_gnm_draw_mesh(gpu, dst, white, mesh, c));
    uint32_t *pixels;
    int pitch;
    CHECK(wind_gnm_map(gpu, dst, &pixels, &pitch));
    printf("GNM depth %dx opaque=%08x corner=%08x\n", msaa ? 4 : 1, pixels[32 * pitch + 32], pixels[0]);
    if (pixels[32 * pitch + 32] != 0xff0000ff || pixels[0] != 0xff000000)
        return 5;
    // A depth-only clear must preserve the previous color. Reject a farther
    // fragment and a nearer masked fragment, then blend blue at z=.2.
    CHECK(wind_gnm_clear_depth(gpu, dst, white, .25f));
    CHECK(wind_gnm_draw_mesh(gpu, dst, white, mesh, c));
    c[14] = -.4f;
    c[19] = .25f;
    c[24] = .5f;
    CHECK(wind_gnm_draw_mesh(gpu, dst, white, mesh, c));
    c[14] = -.3f;
    c[17] = 0;
    c[18] = 1;
    c[19] = .5f;
    c[24] = -1;
    CHECK(wind_gnm_draw_mesh(gpu, dst, white, mesh, c));
    CHECK(wind_gnm_map(gpu, dst, &pixels, &pitch));
    uint32_t mixed = pixels[32 * pitch + 32];
    printf("GNM depth %dx blend=%08x\n", msaa ? 4 : 1, mixed);
    if ((mixed & 0xff00ff00) != 0xff000000 || abs((int)(mixed & 255) - 128) > 1 ||
        abs((int)((mixed >> 16) & 255) - 128) > 1)
        return 6;
    // z=.225 would fail if the blended draw had modified depth.
    c[14] = -.275f;
    c[17] = c[19] = 1;
    c[18] = c[24] = 0;
    CHECK(wind_gnm_draw_mesh(gpu, dst, white, mesh, c));
    for (int i = 0; i < 3; ++i)
        vertices[i].position[0] += 3;
    CHECK(wind_gnm_update_mesh(gpu, mesh, vertices, 3));
    c[14] = -.49f;
    c[17] = 0;
    c[18] = 1;
    CHECK(wind_gnm_draw_mesh(gpu, dst, white, mesh, c));
    CHECK(wind_gnm_free_mesh(gpu, mesh));
    CHECK(wind_gnm_map(gpu, dst, &pixels, &pitch));
    printf("GNM depth %dx after-update=%08x\n", msaa ? 4 : 1, pixels[32 * pitch + 32]);
    if (pixels[32 * pitch + 32] != 0xff00ff00)
        return 7;

    // Sample exactly on a repeated atlas seam. Only the correct half-texel
    // clamp selects the red texel without bleeding from a blue neighbor.
    WindGnmImage *atlas;
    CHECK(wind_gnm_create_image(gpu, 4, 2, &atlas));
    CHECK(wind_gnm_map(gpu, atlas, &pixels, &pitch));
    for (int i = 0; i < 8; ++i)
        pixels[(i >> 2) * pitch + i % 4] = i == 1 ? 0xff0000ff : 0xffff0000;
    for (int i = 0; i < 3; ++i)
    {
        vertices[i].position[0] -= 3;
        vertices[i].normal[1] = 1;
        vertices[i].uv[0] = 1;
        vertices[i].uv[1] = -1;
    }
    CHECK(wind_gnm_create_mesh(gpu, vertices, 3, (uint32_t[]){2, 1, 0}, 3, &mesh));
    CHECK(wind_gnm_clear_depth(gpu, dst, white, 1));
    c[14] = 0;
    c[16] = c[17] = 1;
    c[20] = c[27] = 0.25f;
    c[22] = c[23] = 0.5f;
    c[26] = 0.125f;
    CHECK(wind_gnm_draw_mesh(gpu, dst, atlas, mesh, c));
    CHECK(wind_gnm_map(gpu, dst, &pixels, &pitch));
    uint32_t unlit = pixels[32 * pitch + 32];
    c[25] = 1;
    CHECK(wind_gnm_draw_mesh(gpu, dst, atlas, mesh, c));
    CHECK(wind_gnm_map(gpu, dst, &pixels, &pitch));
    uint32_t fog = pixels[32 * pitch + 32];
    printf("GNM static %dx atlas=%08x fog=%08x\n", msaa ? 4 : 1, unlit, fog);
    if (unlit != 0xff0000ff || fog != 0xff00ffff)
        return 8;
    CHECK(wind_gnm_free_mesh(gpu, mesh));
    CHECK(wind_gnm_free_image(gpu, atlas));
    CHECK(wind_gnm_free_image(gpu, dst));
    return 0;
}

int main(void)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    WindGnm *gpu;
    WindGnmImage *white;
    uint32_t *pixels;
    int pitch;
    CHECK(wind_gnm_open(&gpu));
    uint64_t total, largest;
    CHECK(wind_gnm_direct_memory(&total, &largest));
    if (!total || !largest || largest > total || (largest & 16383))
        return 9;
    puts("GNM direct memory OK");
    CHECK(wind_gnm_create_image(gpu, 1, 1, &white));
    CHECK(wind_gnm_map(gpu, white, &pixels, &pitch));
    *pixels = 0xffffffff;
    CHECK(scene(gpu, white, 41, 27));
    CHECK(scene(gpu, white, 23, 19));
    CHECK(scene(gpu, white, 257, 131));
    CHECK(depth(gpu, white, 0));
    CHECK(depth(gpu, white, 1));
    CHECK(wind_gnm_close(gpu));
    puts("GNM scene PASS");
    return 0;
}
