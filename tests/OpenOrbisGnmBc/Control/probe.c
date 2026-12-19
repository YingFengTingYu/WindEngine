#include "wind_gnm.h"
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define CHECK(expr)                                                                                                    \
    do                                                                                                                 \
    {                                                                                                                  \
        int e = (expr);                                                                                                \
        if (e)                                                                                                         \
        {                                                                                                              \
            printf("GNM BC FAIL %s code=%08x\n", #expr, e);                                                            \
            return 1;                                                                                                  \
        }                                                                                                              \
    } while (0)
#define REJECT(expr)                                                                                                   \
    do                                                                                                                 \
    {                                                                                                                  \
        if ((expr) != -1)                                                                                              \
        {                                                                                                              \
            printf("GNM BC FAIL accepted %s\n", #expr);                                                                \
            return 3;                                                                                                  \
        }                                                                                                              \
    } while (0)
#define RGBA(r, g, b, a) ((uint32_t)(r) | ((uint32_t)(g) << 8) | ((uint32_t)(b) << 16) | ((uint32_t)(a) << 24))

static const char *names[] = {"", "bc1", "bc2", "bc3", "bc4", "bc5", "bc6h-ufloat", "bc7", "bc6h-sfloat"};

// Construct constant-color blocks from endpoints and zero indices. No
// decompression or host-side image upload is involved in the comparison.
static uint32_t block(uint8_t *data, int format, int index)
{
    if (format <= WIND_GNM_BC3)
    {
        const uint16_t endpoints[] = {0xf800, 0x07e0, 0x001f, 0xffff};
        const uint32_t rgb[] = {255, 255 << 8, 255 << 16, 0xffffff};
        uint8_t alpha = 255;
        if (format == WIND_GNM_BC1 && index == 3)
        {
            // In BC1's three-color mode, selector 3 is transparent.
            memset(data + 2, 255, 6);
            return 0;
        }
        if (format == WIND_GNM_BC2)
        {
            alpha = (8 + index) * 17;
            memset(data, alpha, 8);
            data += 8;
        }
        else if (format == WIND_GNM_BC3)
        {
            alpha = 131 + index * 32;
            data[0] = alpha;
            data += 8;
        }
        memcpy(data, &endpoints[index], 2);
        return rgb[index] | ((uint32_t)alpha << 24);
    }
    if (format == WIND_GNM_BC4 || format == WIND_GNM_BC5)
    {
        uint8_t red = 32 + 48 * index;
        uint8_t green = 0;
        data[0] = red;
        if (format == WIND_GNM_BC5)
            data[8] = green = 224 - 32 * index;
        return RGBA(red, green, 0, 255);
    }
    if (format == WIND_GNM_BC7)
    {
        // BC7 mode 6 has two 7-bit endpoints per channel and shared per-endpoint p-bits.
        const uint32_t colors[] = {RGBA(64, 96, 128, 192), RGBA(192, 64, 96, 208), RGBA(96, 128, 64, 224),
                                   RGBA(32, 48, 128, 240)};
        uint64_t bits = 64;
        for (unsigned c = 0; c < 4; ++c)
        {
            uint64_t x = (colors[index] >> (8 * c + 1)) & 127;
            bits |= (x | (x << 7)) << (7 + 14 * c);
        }
        memcpy(data, &bits, 8);
        return colors[index];
    }
    // BC6H mode 00011 uses two untransformed 10-bit RGB endpoints.
    const int code[2][3] = {{462, 429, 396}, {198, 231, 214}};
    const int reference[2][3] = {{128, 64, 32}, {32, 130, 63}};
    int sign = format == WIND_GNM_BC6H_SFLOAT;
    uint64_t bits = 3;
    uint32_t rgba = 0xff000000;
    for (int c = 0; c < 3; ++c)
    {
        int lane = (index + c) % 3;
        uint64_t x = index == 3 ? 0 : code[sign][lane];
        bits |= (x | (x << 30)) << (5 + 10 * c);
        if (index != 3)
            rgba |= reference[sign][lane] << (8 * c);
    }
    memcpy(data, &bits, 8);
    return rgba;
}

static void quad(WindGnmVertex *v, int x, int y, int width, int height)
{
    for (int i = 0; i < 6; ++i)
    {
        float u = i == 1 || i == 3 || i == 4, t = i == 2 || i == 4 || i == 5;
        v[i] = (WindGnmVertex){
            2.f * (x + u * width) / WIND_GNM_WIDTH - 1, 1 - 2.f * (y + t * height) / WIND_GNM_HEIGHT, u, t, 1, 1, 1, 1};
    }
}

static int compare(const uint32_t *pixels, int pitch, int format, const char *name, int x, int y, uint32_t expected)
{
    uint32_t actual = pixels[y * pitch + x];
    printf("GNM BC %s %s x=%d y=%d expected=%08x actual=%08x\n", names[format], name, x, y, expected, actual);
    for (int shift = 0; shift < 32; shift += 8)
        if (abs((int)((expected >> shift) & 255) - (int)((actual >> shift) & 255)) > 1)
            return 1;
    return 0;
}

int main(void)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    WindGnm *gpu;
    WindGnmImage *white, *textures[8][3], *bad;
    WindGnmVertex v[6];
    uint32_t *pixels, expected[8][4];
    int pitch;
    uint64_t storage;
    puts("GNM BC control entered");
    CHECK(wind_gnm_open(&gpu));
    CHECK(wind_gnm_create_image(gpu, 1, 1, &white));
    CHECK(wind_gnm_map(gpu, white, &pixels, &pitch));
    *pixels = 0xff201008;
    quad(v, 0, 0, WIND_GNM_WIDTH, WIND_GNM_HEIGHT);
    CHECK(wind_gnm_draw(gpu, NULL, white, v, 6, WIND_GNM_COPY, 0));
    REJECT(wind_gnm_create_bc(gpu, 1, 1, 0, pixels, 8, &bad, &storage));
    REJECT(wind_gnm_create_bc(gpu, 1, 1, 9, pixels, 16, &bad, &storage));
    REJECT(wind_gnm_create_bc(gpu, 0, 1, 1, pixels, 8, &bad, &storage));
    REJECT(wind_gnm_create_bc(gpu, 4097, 1, 1, pixels, 8, &bad, &storage));
    REJECT(wind_gnm_create_bc(gpu, 1, 1, 1, NULL, 8, &bad, &storage));
    for (int f = 1; f <= 8; ++f)
    {
        WindGnmImage **images = textures[f - 1];
        uint8_t blocks[64] = {0};
        int bytes = f == WIND_GNM_BC1 || f == WIND_GNM_BC4 ? 8 : 16;
        for (int i = 0; i < 4; ++i)
            expected[f - 1][i] = block(blocks + i * bytes, f, i);
        REJECT(wind_gnm_create_bc(gpu, 5, 7, f, blocks, 4 * bytes - 1, &bad, &storage));
        REJECT(wind_gnm_create_bc(gpu, 5, 7, f, blocks, 4 * bytes + 1, &bad, &storage));
        if (bad || storage)
            return 3;
        CHECK(wind_gnm_create_bc(gpu, 5, 7, f, blocks, 4 * bytes, &images[0], &storage));
        if (storage != 16384)
            return 4;
        REJECT(wind_gnm_map(gpu, images[0], &pixels, &pitch));
        REJECT(wind_gnm_draw(gpu, images[0], white, v, 6, WIND_GNM_COPY, 0));
        CHECK(wind_gnm_create_bc(gpu, 1, 1, f, blocks, bytes, &images[1], &storage));
        if (storage != 16384)
            return 4;
        // The last 4x4 block covers only one column and three rows.
        uint8_t *large = calloc(65 * 33, bytes);
        if (!large)
            return 5;
        memcpy(large + (65 * 33 - 1) * bytes, blocks + 2 * bytes, bytes);
        CHECK(wind_gnm_create_bc(gpu, 257, 131, f, large, 65 * 33 * bytes, &images[2], &storage));
        free(large);
        if (storage != (bytes == 8 ? 49152 : 81920))
            return 4;
        printf("GNM BC %s storage=%llu rejected invalid size, map and target\n", names[f], (unsigned long long)storage);

        int y = 10 + (f - 1) * 88;
        quad(v, 16, y, 200, 70);
        CHECK(wind_gnm_draw(gpu, NULL, images[0], v, 6, WIND_GNM_COPY, 0));
        quad(v, 240, y, 200, 70);
        for (int i = 0; i < 6; ++i)
        {
            v[i].u = 4.f / 5;
            v[i].v = 4.f / 7;
        }
        CHECK(wind_gnm_draw(gpu, NULL, images[0], v, 6, WIND_GNM_COPY, 1));
        quad(v, 464, y, 200, 70);
        CHECK(wind_gnm_draw(gpu, NULL, images[1], v, 6, WIND_GNM_COPY, 1));
        quad(v, 688, y, 200, 70);
        for (int i = 0; i < 6; ++i)
        {
            v[i].u = 256.5f / 257;
            v[i].v = 130.5f / 131;
        }
        CHECK(wind_gnm_draw(gpu, NULL, images[2], v, 6, WIND_GNM_COPY, 0));
    }
    CHECK(wind_gnm_map(gpu, NULL, &pixels, &pitch));
    int failures = 0;
    for (int f = 1; f <= 8; ++f)
    {
        uint32_t *color = expected[f - 1];
        int y = 10 + (f - 1) * 88;
        failures += compare(pixels, pitch, f, "top-left", 20, y + 1, color[0]);
        failures += compare(pixels, pitch, f, "top-right", 213, y + 1, color[1]);
        failures += compare(pixels, pitch, f, "bottom-left", 20, y + 68, color[2]);
        failures += compare(pixels, pitch, f, "bottom-right", 213, y + 68, color[3]);
        uint32_t mean = 0;
        for (int shift = 0; shift < 32; shift += 8)
        {
            unsigned sum = 2;
            for (int i = 0; i < 4; ++i)
                sum += (color[i] >> shift) & 255;
            mean |= (sum / 4) << shift;
        }
        failures += compare(pixels, pitch, f, "linear", 300, y + 40, mean);
        failures += compare(pixels, pitch, f, "tiny", 580, y + 30, color[0]);
        failures += compare(pixels, pitch, f, "padded", 800, y + 40, color[2]);
    }
    if (!failures)
    {
        FILE *out = fopen("/data/gnm-bc.rgba", "wb");
        if (!out)
            return 6;
        for (int y = 0; y < WIND_GNM_HEIGHT; ++y)
            if (fwrite(pixels + y * pitch, 4, WIND_GNM_WIDTH, out) != WIND_GNM_WIDTH)
                return 6;
        if (fclose(out))
            return 6;
    }
    CHECK(wind_gnm_present(gpu));
    for (int f = 0; f < 8; ++f)
        for (int i = 0; i < 3; ++i)
            CHECK(wind_gnm_free_image(gpu, textures[f][i]));
    CHECK(wind_gnm_free_image(gpu, white));
    CHECK(wind_gnm_close(gpu));
    if (failures)
    {
        printf("GNM BC FAIL pixel mismatches=%d\n", failures);
        return 2;
    }
    puts("GNM BC PASS 8 formats 56 samples 1 flip");
    return 0;
}
