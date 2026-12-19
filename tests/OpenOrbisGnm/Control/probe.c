#include "wind_gnm.h"
#include <orbis/libkernel.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>

#define CHECK(call)                                                                                                    \
    do                                                                                                                 \
    {                                                                                                                  \
        int code = (call);                                                                                             \
        if (code)                                                                                                      \
        {                                                                                                              \
            printf("GNM FAIL line=%d call=%s code=%08x\n", __LINE__, #call, code);                                     \
            return 1;                                                                                                  \
        }                                                                                                              \
    } while (0)
#define RGBA(r, g, b, a) (((uint32_t)(a) << 24) | ((b) << 16) | ((g) << 8) | (r))

static void quad(WindGnmVertex *v, int x, int y, int width, int height, uint32_t rgba)
{
    for (int i = 0; i < 6; ++i)
    {
        float u = (i == 1 || i == 3 || i == 4), t = (i == 2 || i == 4 || i == 5);
        v[i] = (WindGnmVertex){2.0f * (x + u * width) / WIND_GNM_WIDTH - 1,
                               1 - 2.0f * (y + t * height) / WIND_GNM_HEIGHT,
                               u,
                               t,
                               (rgba & 255) / 255.f,
                               ((rgba >> 8) & 255) / 255.f,
                               ((rgba >> 16) & 255) / 255.f,
                               (rgba >> 24) / 255.f};
    }
}

static int compare(const uint32_t *pixels, int stride, const char *name, int x, int y, uint32_t expected)
{
    uint32_t got = pixels[y * stride + x];
    printf("GNM %s x=%d y=%d expected=%08x actual=%08x\n", name, x, y, expected, got);
    for (int shift = 0; shift < 32; shift += 8)
        if (abs((int)((expected >> shift) & 255u) - (int)((got >> shift) & 255u)) > 1)
            return 1;
    return 0;
}

int main(void)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    puts("GNM probe entered");
    WindGnm *gpu;
    WindGnmImage *white, *pattern, *target, *dynamic;
    int pitch;
    uint32_t *p;
    CHECK(wind_gnm_open(&gpu));
    puts("GNM opened");
    CHECK(wind_gnm_create_image(gpu, 1, 1, &white));
    CHECK(wind_gnm_map(gpu, white, &p, &pitch));
    *p = 0xffffffffu;
    CHECK(wind_gnm_create_image(gpu, 2, 2, &pattern));
    CHECK(wind_gnm_map(gpu, pattern, &p, &pitch));
    p[0] = 0xff0000ffu;
    p[1] = 0xff00ff00u;
    p[pitch] = 0xffff0000u;
    p[pitch + 1] = 0xffffffffu;
    CHECK(wind_gnm_create_image(gpu, 123, 97, &target));
    CHECK(wind_gnm_create_image(gpu, 5, 3, &dynamic));
    WindGnmVertex v[18] = {0};
    if (wind_gnm_draw(gpu, target, target, v, 6, WIND_GNM_NORMAL, 0) == 0 ||
        wind_gnm_draw(gpu, NULL, white, v, 4, WIND_GNM_NORMAL, 0) == 0 ||
        wind_gnm_draw(gpu, NULL, white, v, 6, 777, 0) == 0)
    {
        puts("GNM FAIL accepted invalid state");
        return 3;
    }
    puts("GNM allocated and rejected invalid states");
    int failures = 0;
    for (unsigned frame = 0; frame < 3; ++frame)
    {
        const uint32_t bg = RGBA(32, 64, 96, 255), fore = RGBA(128, 32, 0, 128);
        quad(v, 0, 0, WIND_GNM_WIDTH, WIND_GNM_HEIGHT, 0xffffffffu);
        for (int i = 0; i < 6; ++i)
            v[i].u = 1 - v[i].u;
        CHECK(wind_gnm_draw(gpu, target, pattern, v, 6, WIND_GNM_COPY, 0));
        // Sample the offscreen image without reading it on the CPU.
        quad(v, 0, 0, 1280, 720, bg);
        CHECK(wind_gnm_draw(gpu, NULL, white, v, 6, WIND_GNM_COPY, 0));
        // Force a vertex ring rollover with a maximum-size batch. The
        // last quad has a visible color. Earlier triangles are degenerate.
        if (frame == 2)
        {
            WindGnmVertex *large = calloc(65535, sizeof(*large));
            if (!large)
                return 7;
            quad(large + 65529, 600, 620, 50, 45, 0xffd0b070u);
            CHECK(wind_gnm_draw(gpu, NULL, white, large, 65535, WIND_GNM_NORMAL, 0));
            free(large);
        }
        quad(v, 40, 40, 320, 320, 0xffffffffu);
        quad(v + 6, 40, 410, 160, 160, 0xffffffffu);
        quad(v + 12, 220, 410, 140, 160, 0xffffffffu);
        CHECK(wind_gnm_draw(gpu, NULL, pattern, v, 18, WIND_GNM_NORMAL, 0));
        quad(v, 400, 40, 321, 321, 0xffffffffu);
        CHECK(wind_gnm_draw(gpu, NULL, pattern, v, 6, WIND_GNM_NORMAL, 1));
        quad(v, 780, 40, 410, 140, fore);
        CHECK(wind_gnm_draw(gpu, NULL, white, v, 6, WIND_GNM_NORMAL, 0));
        quad(v, 780, 210, 410, 140, fore);
        CHECK(wind_gnm_draw(gpu, NULL, white, v, 6, WIND_GNM_ADDITIVE, 0));
        quad(v, 780, 380, 410, 140, fore);
        CHECK(wind_gnm_draw(gpu, NULL, white, v, 6, WIND_GNM_SCREEN, 0));
        uint32_t color = RGBA(25, 70 * frame, 210, 255);
        quad(v, 400, 420, 280, 240, color);
        CHECK(wind_gnm_draw(gpu, NULL, white, v, 3, WIND_GNM_NORMAL, 0));
        quad(v, 920, 545, 246, 150, 0xffffffffu);
        CHECK(wind_gnm_draw(gpu, NULL, target, v, 6, WIND_GNM_NORMAL, 0));
        quad(v, 790, 545, 100, 60, fore);
        CHECK(wind_gnm_draw(gpu, NULL, white, v, 6, WIND_GNM_MULTIPLY, 0));
        quad(v, 790, 625, 100, 60, fore);
        CHECK(wind_gnm_draw(gpu, NULL, white, v, 6, WIND_GNM_SOURCE_DEST_ALPHA, 0));
        for (int edit = 0; edit < 2; ++edit)
        {
            CHECK(wind_gnm_map(gpu, dynamic, &p, &pitch));
            for (int iy = 0; iy < 3; ++iy)
                for (int ix = 0; ix < 5; ++ix)
                    p[iy * pitch + ix] = RGBA(200 - 99 * edit, 22 * frame, 25 * iy, 255);
            quad(v, 40 + 175 * edit, 600, 150, 90, 0xffffffffu);
            CHECK(wind_gnm_draw(gpu, NULL, dynamic, v, 6, WIND_GNM_NORMAL, 0));
        }
        printf("GNM submit frame=%u\n", frame);
        CHECK(wind_gnm_map(gpu, NULL, &p, &pitch));
        printf("GNM completed frame=%u pitch=%d\n", frame, pitch);
        failures += compare(p, pitch, "background", 20, 20, bg);
        failures += compare(p, pitch, "point-red", 100, 100, 0xff0000ffu);
        failures += compare(p, pitch, "point-green", 290, 100, 0xff00ff00u);
        failures += compare(p, pitch, "point-blue", 100, 290, 0xffff0000u);
        failures += compare(p, pitch, "point-white", 290, 290, 0xffffffffu);
        failures += compare(p, pitch, "batch2", 60, 540, 0xffff0000u);
        failures += compare(p, pitch, "batch3", 300, 440, 0xff00ff00u);
        failures += compare(p, pitch, "bilinear", 560, 200, 0xff808080u);
        failures += compare(p, pitch, "normal", 820, 90, RGBA(144, 64, 48, 255));
        failures += compare(p, pitch, "additive", 820, 280, RGBA(160, 96, 96, 255));
        failures += compare(p, pitch, "screen", 820, 450, RGBA(144, 88, 96, 255));
        failures += compare(p, pitch, "inside", 430, 440, color);
        failures += compare(p, pitch, "outside", 655, 630, bg);
        if (frame == 2)
            failures += compare(p, pitch, "vertex-rollover", 625, 640, 0xffd0b070u);
        failures += compare(p, pitch, "offscreen-green", 945, 565, 0xff00ff00u);
        failures += compare(p, pitch, "offscreen-red", 1100, 565, 0xff0000ffu);
        failures += compare(p, pitch, "offscreen-blue", 1100, 670, 0xffff0000u);
        failures += compare(p, pitch, "multiply", 800, 560, RGBA(32, 40, 48, 255));
        failures += compare(p, pitch, "source-dest", 800, 650, RGBA(160, 96, 96, 255));
        failures += compare(p, pitch, "before-update", 100, 670, RGBA(200, 22 * frame, 50, 255));
        failures += compare(p, pitch, "after-update", 250, 670, RGBA(101, 22 * frame, 50, 255));
        if (frame == 2 && !failures)
        {
            FILE *out = fopen("/data/gnm-backbuffer.rgba", "wb");
            if (!out)
            {
                puts("GNM FAIL open readback");
                return 4;
            }
            for (int row = 0; row < WIND_GNM_HEIGHT; ++row)
                if (fwrite(p + row * pitch, 4, WIND_GNM_WIDTH, out) != WIND_GNM_WIDTH)
                    return 5;
            if (fclose(out))
                return 6;
        }
        CHECK(wind_gnm_present(gpu));
        printf("GNM flip frame=%u confirmed\n", frame);
        if (failures)
            break;
    }
    CHECK(wind_gnm_free_image(gpu, target));
    CHECK(wind_gnm_free_image(gpu, dynamic));
    CHECK(wind_gnm_free_image(gpu, pattern));
    CHECK(wind_gnm_free_image(gpu, white));
    CHECK(wind_gnm_close(gpu));
    if (failures)
    {
        printf("GNM FAIL pixel mismatches=%d\n", failures);
        return 2;
    }
    puts("GNM PASS 61 samples 3 flips");
    return 0;
}
