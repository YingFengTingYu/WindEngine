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

static const char *names[] = {"rgba8888", "bc1", "bc2", "bc3", "bc4", "bc5", "bc6h-ufloat", "bc7", "bc6h-sfloat"};

// Construct constant-color blocks from endpoints and zero indices. No
// decompression or host-side image upload is involved in the comparison.
static uint32_t block(uint8_t *data, int format, int index)
{
    if (format == WIND_GNM_RGBA8)
    {
        const uint32_t colors[] = {0xff0000ff, 0xff00ff00, 0xffff0000, 0xffffffff};
        memcpy(data, &colors[index], 4);
        return colors[index];
    }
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

static void rectangle(WindGnmVertex *v, float x, float y, float width, float height, float u_scale, float v_scale)
{
    for (int i = 0; i < 6; ++i)
    {
        float u = i == 1 || i == 3 || i == 4, t = i == 2 || i == 4 || i == 5;
        v[i] = (WindGnmVertex){2.f * (x + u * width) / 1920 - 1, 1 - 2.f * (y + t * height) / 1080,
                             u * u_scale, t * v_scale, 1, 1, 1, 1};
    }
}

// Each mip has its own color. Enlarge the UV derivatives in powers of two
// to select distinct levels without changing the destination coverage.
static int mips(void)
{
    WindGnm *gpu;
    WindGnmVertex v[6];
    WindGnmImage *bg, *images[9], *bad;
    uint32_t *pixels, expected[9][4];
    int pitch, failures = 0;
    uint64_t bytes;
    REJECT(wind_gnm_open_display(1920, 720, &gpu));
    CHECK(wind_gnm_open_display(1920, 1080, &gpu));
    CHECK(wind_gnm_create_image(gpu, 1, 1, &bg));
    CHECK(wind_gnm_map(gpu, bg, &pixels, &pitch));
    *pixels = 0xff201008;
    rectangle(v, 0, 0, 1920, 1080, 1, 1);
    CHECK(wind_gnm_draw(gpu, NULL, bg, v, 6, WIND_GNM_COPY, 0));
    uint8_t data[16384];
    for (int f = 0; f <= 8; ++f)
    {
        int unit = f == 0 ? 4 : f == WIND_GNM_BC1 || f == WIND_GNM_BC4 ? 8 : 16;
        int dim = f == 0 ? 1 : 4;
        int offsets[7], offset = 3;
        memset(data, 0, sizeof(data));
        for (int i = 6; i >= 0; --i)
        {
            int width = 67 >> i, height = i == 6 ? 1 : 33 >> i;
            int count = ((width + dim - 1) / dim) * ((height + dim - 1) / dim);
            offsets[i] = offset;
            for (int b = 0; b < count; ++b)
            {
                expected[f][i % 4] = block(data + offset, f, i % 4);
                offset += unit;
            }
        }
        REJECT(wind_gnm_create_texture(gpu, 67, 33, f, data, offset - 1, offsets, 7, &bad, &bytes));
        REJECT(wind_gnm_create_texture(gpu, 67, 33, f, data, offset, (int[]){0, 1}, 2, &bad, &bytes));
        REJECT(wind_gnm_create_texture(gpu, 1, 1, f, data, offset, (int[]){0, 16}, 2, &bad, &bytes));
        CHECK(wind_gnm_create_texture(gpu, 67, 33, f, data, offset, offsets, 7, &images[f], &bytes));
        if (bytes != (f == 0 ? 49152 : 16384))
            return 4;
        memset(data, 0, sizeof(data));
        REJECT(wind_gnm_map(gpu, images[f], &pixels, &pitch));
        for (int i = 0; i < 7; ++i)
        {
            rectangle(v, 32 + 196 * i, 20 + 108 * f, 128, 80, (float)(128 << i) / 67, (float)(80 << i) / 33);
            CHECK(wind_gnm_draw(gpu, NULL, images[f], v, 6, WIND_GNM_COPY, 0));
        }
    }
    // Trilinear filtering between red and green. GFX texture derivatives
    // choose LOD log2(sqrt(2)) = 0.5. Small fixed-point errors are allowed.
    rectangle(v, 1430, 20, 100, 80, 141.421356f / 67, 0);
    CHECK(wind_gnm_draw(gpu, NULL, images[0], v, 6, WIND_GNM_COPY, 1));
    WindGnmRect rect = {1600, 900, 1710, 987};
    rectangle(v, 1536, 864, 384, 216, 1, 1);
    REJECT(wind_gnm_draw_batch(gpu, NULL, images[0], v, 6, WIND_GNM_COPY, 0, NULL, NULL, 0,
                               &(WindGnmRect){1600, 900, 1921, 950}));
    CHECK(wind_gnm_draw_batch(gpu, NULL, images[0], v, 6, WIND_GNM_COPY, 0, NULL, NULL, 0, &rect));
    rectangle(v, 1880, 1040, 40, 40, 80.f / 67, 80.f / 33);
    CHECK(wind_gnm_draw(gpu, NULL, images[0], v, 6, WIND_GNM_COPY, 0));
    CHECK(wind_gnm_map(gpu, NULL, &pixels, &pitch));
    for (int f = 0; f <= 8; ++f)
        for (int i = 0; i < 7; ++i)
        {
            char name[12];
            snprintf(name, sizeof(name), "mip%d", i);
            failures += compare(pixels, pitch, f, name, 96 + 196 * i, 60 + 108 * f, expected[f][i % 4]);
        }
    uint32_t tri = pixels[60 * pitch + 1480];
    printf("GNM trilinear actual=%08x\n", tri);
    if ((tri >> 16) != 0xff00 || abs((int)(tri & 255) - 128) > 4 || abs((int)((tri >> 8) & 255) - 128) > 4)
        ++failures;
    failures += compare(pixels, pitch, 0, "inside", 1600, 900, 0xff0000ff);
    failures += compare(pixels, pitch, 0, "inside", 1709, 986, 0xff0000ff);
    failures += compare(pixels, pitch, 0, "outside", 1599, 900, 0xff201008);
    failures += compare(pixels, pitch, 0, "outside", 1710, 986, 0xff201008);
    failures += compare(pixels, pitch, 0, "outside", 1709, 987, 0xff201008);
    failures += compare(pixels, pitch, 0, "reset", 1919, 1079, 0xff00ff00);
    if (!failures)
    {
        FILE *out = fopen("/data/gnm-mips.rgba", "wb");
        if (!out)
            return 6;
        for (int y = 0; y < 1080; ++y)
            if (fwrite(pixels + y * pitch, 4, 1920, out) != 1920)
                return 6;
        if (fclose(out))
            return 6;
    }
    CHECK(wind_gnm_present(gpu));
    CHECK(wind_gnm_close(gpu));
    if (failures)
        return 2;
    puts("GNM mips PASS 9 formats 70 samples 1920x1080");
    return 0;
}

int main(int argc, char **argv)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    if (argc == 2 && !strcmp(argv[1], "--mips"))
        return mips();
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
