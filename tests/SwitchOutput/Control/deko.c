// Exercise the production Deko3D bridge without the managed host or the CLR.
#include "deko3d.c"

int main(void)
{
    const int w = 1920, h = 1080;
    if (!wind_dk_init(w, h)) return 1;
    uint32_t *pixels = calloc(w * h, sizeof(*pixels));
    if (!pixels) return 2;
    wind_dk_target(NULL);
    wind_dk_scissor(0, 0, w, h);
    wind_dk_clear(0, 0, 1, 1);
    wind_dk_scissor(0, h - h / 4, w / 4, h / 4);
    wind_dk_clear(1, 0, 0, 1);
    if (!wind_dk_texture_read(NULL, pixels, w * h * sizeof(*pixels))) return 3;
    const int flip = wind_dk_present();
    char line[140];
    snprintf(line, sizeof(line), "[NATIVE-DK] size=%dx%d firstRow=%08x lastRow=%08x flip=%d\n",
             frames[0].width, frames[0].height, pixels[0], pixels[w * (h - 1)], flip);
    trace(line);
    const int ok = frames[0].width == w && frames[0].height == h &&
                   pixels[0] == 0xffff0000 && pixels[w * (h - 1)] == 0xff0000ff && flip;
    wind_dk_shutdown();
    free(pixels);
    return ok ? 0 : 4;
}
