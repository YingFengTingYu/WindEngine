#include "wind_gnm.h"
#include "Shaders/sprite.h"
#include "shaders.h"
#include <stdio.h>

#define CHECK(expr)                           \
    do                                        \
    {                                         \
        int ret = (expr);                     \
        if (ret)                              \
        {                                     \
            printf("GNM targets FAIL %s=%08x\n", #expr, ret); \
            return 1;                         \
        }                                     \
    } while (0)

int main(void)
{
    setvbuf(stdout, NULL, _IONBF, 0);
    WindGnm *gpu;
    WindGnmProgram *ps;
    WindGnmImage *source, *detail, *first, *second;
    uint32_t *data;
    int pitch;
    CHECK(wind_gnm_open(&gpu));
    CHECK(wind_gnm_create_program(gpu, sprite_vs, sizeof(sprite_vs), dual_ps, sizeof(dual_ps), &ps));
    CHECK(wind_gnm_create_image(gpu, 1, 1, &source));
    CHECK(wind_gnm_create_image(gpu, 1, 1, &detail));
    CHECK(wind_gnm_create_image(gpu, 4, 2, &first));
    CHECK(wind_gnm_create_image(gpu, 4, 2, &second));
    CHECK(wind_gnm_map(gpu, source, &data, &pitch));
    *data = 0xff000000;
    CHECK(wind_gnm_map(gpu, detail, &data, &pitch));
    *data = 0xff00ff00;
    for (int i = 0; i < 2; ++i)
    {
        WindGnmVertex v[6];
        for (int j = 0; j < 6; ++j)
        {
            float u = j == 1 || j == 3 || j == 4, t = j == 2 || j == 4 || j == 5;
            v[j] = (WindGnmVertex){u - 1 + i, 1 - 2 * t, u, t, 1, 1, 1, 1};
        }
        CHECK(wind_gnm_draw_material(gpu, first, i ? detail : source, v, 6, WIND_GNM_NORMAL, 0, ps, NULL, 0,
                                     NULL, i ? source : detail, second));
    }
    CHECK(wind_gnm_map(gpu, first, &data, &pitch));
    unsigned left = data[0], right = data[3];
    CHECK(wind_gnm_map(gpu, second, &data, &pitch));
    printf("GNM targets primary=%08x/%08x secondary=%08x/%08x\n", left, right, data[0], data[3]);
    if (left != 0xff000000 || right != 0xff00ff00 || data[0] != right || data[3] != left)
        return 2;
    CHECK(wind_gnm_close(gpu));
    puts("GNM targets PASS");
    return 0;
}
