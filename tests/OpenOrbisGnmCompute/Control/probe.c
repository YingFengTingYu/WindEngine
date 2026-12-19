#include "wind_gnm.h"
#include "shaders.h"
#include <stdio.h>

#define CHECK(expr)                                                                                                    \
    do                                                                                                                 \
    {                                                                                                                  \
        int e = (expr);                                                                                                \
        if (e)                                                                                                         \
        {                                                                                                              \
            printf("GNM compute FAIL %s code=%08x\n", #expr, e);                                                       \
            return 1;                                                                                                  \
        }                                                                                                              \
    } while (0)

static int draw(WindGnm *g, WindGnmImage *dst, WindGnmImage *src, int right)
{
    WindGnmVertex v[6];
    for (int i = 0; i < 6; ++i)
    {
        float u = i == 1 || i == 3 || i == 4, t = i == 2 || i == 4 || i == 5;
        v[i] = (WindGnmVertex){u - 1 + right, 1 - 2 * t, u, t, 1, 1, 1, 1};
    }
    return wind_gnm_draw(g, dst, src, v, 6, WIND_GNM_COPY, 0);
}

int main(void)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    WindGnm *g;
    WindGnmBuffer *a, *b, *constant, *twice, *paint;
    WindGnmImage *texture, *result;
    CHECK(wind_gnm_open(&g));
    CHECK(wind_gnm_create_compute(g, double_cs, sizeof(double_cs), &twice));
    CHECK(wind_gnm_create_compute(g, paint_cs, sizeof(paint_cs), &paint));
    uint32_t parameters[4] = {129, 0, 0, 0}, values[192], output[192];
    for (int i = 0; i < 192; ++i)
        values[i] = i + 1;
    CHECK(wind_gnm_create_buffer(g, sizeof(values), &a));
    CHECK(wind_gnm_create_buffer(g, sizeof(values), &b));
    CHECK(wind_gnm_create_buffer(g, sizeof(parameters), &constant));
    CHECK(wind_gnm_transfer_buffer(g, a, values, sizeof(values), 1));
    CHECK(wind_gnm_transfer_buffer(g, constant, parameters, sizeof(parameters), 1));
    CHECK(wind_gnm_create_image(g, 4, 4, &texture));
    CHECK(wind_gnm_create_image(g, 8, 4, &result));
    WindGnmBinding first[] = {{WIND_GNM_RW_STORAGE, 2, b}, {WIND_GNM_CONSTANT, 0, constant}, {WIND_GNM_STORAGE, 1, a}};
    WindGnmBinding second[] = {{WIND_GNM_STORAGE, 1, b}, {WIND_GNM_RW_STORAGE, 2, a}, {WIND_GNM_CONSTANT, 0, constant}};
    WindGnmBinding fill[] = {{WIND_GNM_RW_IMAGE, 1, texture}, {WIND_GNM_STORAGE, 0, b}};
    if (wind_gnm_dispatch(g, twice, first, 2, 3, 1, 1) != -1 || wind_gnm_dispatch(g, twice, first, 3, 0, 1, 1) != -1)
        return 2;
    puts("GNM compute dispatching");
    CHECK(wind_gnm_dispatch(g, twice, first, 3, 3, 1, 1));
    CHECK(wind_gnm_dispatch(g, paint, fill, 2, 1, 1, 1));
    CHECK(draw(g, result, texture, 0));
    CHECK(wind_gnm_dispatch(g, twice, second, 3, 3, 1, 1));
    fill[1].resource = a;
    CHECK(wind_gnm_dispatch(g, paint, fill, 2, 1, 1, 1));
    CHECK(draw(g, result, texture, 1));
    CHECK(wind_gnm_transfer_buffer(g, a, output, sizeof(output), 0));
    printf("GNM compute buffers first=%u last=%u guard=%u\n", output[0], output[128], output[129]);
    uint32_t *pixels;
    int pitch;
    CHECK(wind_gnm_map(g, result, &pixels, &pitch));
    printf("GNM compute pixels left=%08x right=%08x\n", pixels[0], pixels[7]);
    for (int y = 0; y < 4; ++y)
        for (int x = 0; x < 8; ++x)
            if (pixels[y * pitch + x] != (x < 4 ? 0xff0000ff : 0xff00ff00))
                return 3;
    for (int i = 0; i < 192; ++i)
        if (output[i] != (i < 129 ? 4 : 1) * values[i])
            return 4;
    CHECK(wind_gnm_free_buffer(g, twice));
    CHECK(wind_gnm_free_buffer(g, paint));
    CHECK(wind_gnm_free_buffer(g, constant));
    CHECK(wind_gnm_free_buffer(g, b));
    CHECK(wind_gnm_free_buffer(g, a));
    CHECK(wind_gnm_close(g));
    puts("GNM compute PASS");
    return 0;
}
