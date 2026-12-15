// Test-only Wayland compositor. Generate the xdg-shell protocol with wayland-scanner.
#define _GNU_SOURCE
#include <assert.h>
#include <errno.h>
#include <fcntl.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <unistd.h>
#include <wayland-server.h>
#include "xdg-shell-server-protocol.h"
#include "fractional-scale-v1-server-protocol.h"
#include "viewporter-server-protocol.h"
#include "xdg-toplevel-icon-v1-server-protocol.h"
#include "xdg-foreign-unstable-v2-server-protocol.h"
#include "text-input-unstable-v3-server-protocol.h"

static struct wl_display *display;
static struct wl_resource *xdg, *top;
static bool title, app_id, requested_fullscreen, ever_unset, pong, ready, finish;
static int phase, next_destroy, frames;
static bool rendering, host_test, clipboard_test, ime_test, scale_test, fractional_test, typing_test, appearance_test;
static bool icon_applied, exported_parent;
static unsigned icon_mask;
static unsigned num_lock_mask;
static struct wl_event_source *typing_timer;
static int typing_stage;
static struct wl_resource *fractional_scale;
static int32_t viewport_width, viewport_height;
static struct wl_resource *normal_output, *scaled_output;
static bool display_test, expects_second;
static int current_scale = 1, scaled_frames;
static bool scaled_pointer_sent;
static struct wl_resource *pending_buffer, *frame_callback;

static struct wl_resource *pointer_resource, *keyboard_resource, *touch_resource, *seat_resource;
// Stable libxkbcommon ABI used to generate a real fixture keymap from system rules.
struct xkb_context;
struct xkb_keymap;
struct xkb_rule_names { const char *rules, *model, *layout, *variant, *options; };
extern struct xkb_context *xkb_context_new(int flags);
extern void xkb_context_unref(struct xkb_context *);
extern uint32_t xkb_keymap_mod_get_index(struct xkb_keymap *, const char *);
extern struct xkb_keymap *xkb_keymap_new_from_names(struct xkb_context *, const struct xkb_rule_names *, int flags);
extern char *xkb_keymap_get_as_string(struct xkb_keymap *, int format);
extern void xkb_keymap_unref(struct xkb_keymap *);
static struct wl_resource *window_surface, *cursor_surface, *cursor_buffer;
static bool pointer_entered, cursor_committed;
static int32_t cursor_x, cursor_y;
static void configure(int width, int height, bool fullscreen, unsigned serial);
static bool sent_pointer, pointer_released, keyboard_released, touch_released, seat_released;

static struct wl_resource *clip_device, *clip_source;
static bool clip_announced, clip_served, clip_received, clip_released;
static int clip_hung_fd = -1;
static unsigned clip_mimes;
static size_t clip_bytes;
static struct wl_event_source *clip_io, *clip_deadline;

static int clip_close(void *unused) {
    (void)unused;
    assert(clip_hung_fd >= 0);
    close(clip_hung_fd);
    finish = true;
    xdg_toplevel_send_close(top);
    return 0;
}

static void offer_receive(struct wl_client *c, struct wl_resource *res, const char *mime, int fd) {
    (void)c; (void)res;
    const char text[] = "另一应用的剪贴板 🌱";
    assert(!strcmp(mime, "text/plain;charset=utf-8"));
    if (clip_received) {
        assert(clip_hung_fd == -1);
        clip_hung_fd = fd; // Deliberately keep the write handle open, without any clipboard bytes.
        wl_event_source_timer_update(clip_deadline, 3100);
        return;
    }
    assert(!clip_served);
    clip_served = true;
    assert(write(fd, text, sizeof(text) - 1) == (ssize_t)sizeof(text) - 1);
    close(fd);
}
static void offer_release(struct wl_client *c, struct wl_resource *r) { (void)c; wl_resource_destroy(r); }
static const struct wl_data_offer_interface clip_offer_ops = {.receive = offer_receive, .destroy = offer_release};

static void clip_announce_offer(void) {
    struct wl_resource *offer = wl_resource_create(wl_resource_get_client(clip_device), &wl_data_offer_interface, 3, 0);
    assert(offer);
    wl_resource_set_implementation(offer, &clip_offer_ops, NULL, NULL);
    wl_data_device_send_data_offer(clip_device, offer);
    wl_data_offer_send_offer(offer, "text/html");
    wl_data_offer_send_offer(offer, "text/plain");
    wl_data_offer_send_offer(offer, "text/plain;charset=utf-8");
    wl_data_device_send_selection(clip_device, offer);
}

static void clip_focus(void) {
    if (!clipboard_test || !clip_device || !pointer_resource || !keyboard_resource ||
        !window_surface || !frames || clip_announced) return;
    clip_announced = true;
    struct wl_array pressed;
    wl_array_init(&pressed);
    wl_keyboard_send_enter(keyboard_resource, 299, window_surface, &pressed);
    wl_array_release(&pressed);
    wl_pointer_send_enter(pointer_resource, 200, window_surface, wl_fixed_from_int(43), wl_fixed_from_int(67));
    wl_pointer_send_button(pointer_resource, 301, 1, 0x110, WL_POINTER_BUTTON_STATE_PRESSED);
    wl_pointer_send_button(pointer_resource, 302, 2, 0x110, WL_POINTER_BUTTON_STATE_RELEASED);
    wl_pointer_send_frame(pointer_resource);
    clip_announce_offer();
}

static void clip_source_offer(struct wl_client *c, struct wl_resource *res, const char *mime) {
    (void)c; (void)res;
    if (!strcmp(mime, "text/plain;charset=utf-8")) clip_mimes |= 1;
    else if (!strcmp(mime, "UTF8_STRING")) clip_mimes |= 2;
    else if (!strcmp(mime, "text/plain")) clip_mimes |= 4;
    else assert(false);
}
static void clip_source_destroy(struct wl_client *c, struct wl_resource *res) {
    (void)c; assert(res == clip_source); clip_source = NULL; wl_resource_destroy(res);
}
static const struct wl_data_source_interface clip_source_ops = {
    .offer = clip_source_offer, .destroy = clip_source_destroy
};

static int clip_read(int fd, uint32_t mask, void *unused) {
    (void)mask; (void)unused;
    unsigned char bytes[4096];
    ssize_t count = read(fd, bytes, sizeof(bytes));
    if (count < 0 && (errno == EAGAIN || errno == EINTR)) return 0;
    assert(count >= 0);
    const unsigned char unit[] = "庄🌱z";
    for (ssize_t n = 0; n < count; ++n)
        assert(bytes[n] == unit[(clip_bytes++) % (sizeof(unit) - 1)]);
    if (count != 0) return 0;
    assert(clip_bytes == (sizeof(unit) - 1) * 20000);
    clip_received = true;
    puts("PASS fixture: native clipboard received 160000 UTF-8 bytes, verified each byte");
    wl_event_source_remove(clip_io);
    clip_io = NULL;
    close(fd);
    wl_data_device_send_selection(clip_device, NULL);
    wl_data_source_send_cancelled(clip_source);
    clip_announce_offer();
    return 0;
}
static void clip_set_selection(struct wl_client *c, struct wl_resource *r, struct wl_resource *source, uint32_t serial) {
    (void)c; (void)r;
    assert(source == clip_source && clip_served && serial == 302 && clip_mimes == 7);
    int fd[2];
    // First send to a disappearing peer; it must not kill or block the client.
    assert(pipe2(fd, O_CLOEXEC) == 0);
    close(fd[0]);
    wl_data_source_send_send(source, "UTF8_STRING", fd[1]);
    close(fd[1]);
    assert(pipe2(fd, O_CLOEXEC | O_NONBLOCK) == 0);
    wl_data_source_send_send(source, "text/plain;charset=utf-8", fd[1]);
    close(fd[1]);
    clip_io = wl_event_loop_add_fd(wl_display_get_event_loop(display), fd[0], WL_EVENT_READABLE, clip_read, NULL);
    assert(clip_io);
}
static void clip_release_device(struct wl_client *c, struct wl_resource *res) {
    (void)c; clip_released = true; clip_device = NULL; wl_resource_destroy(res);
}
static const struct wl_data_device_interface clip_device_ops = {
    .set_selection = clip_set_selection, .release = clip_release_device
};
static void clip_create_source(struct wl_client *c, struct wl_resource *r, uint32_t id) {
    assert(!clip_source);
    clip_source = wl_resource_create(c, &wl_data_source_interface, wl_resource_get_version(r), id);
    assert(clip_source);
    wl_resource_set_implementation(clip_source, &clip_source_ops, NULL, NULL);
}
static void clip_get_device(struct wl_client *c, struct wl_resource *r, uint32_t id, struct wl_resource *seat) {
    assert(seat && !clip_device);
    clip_device = wl_resource_create(c, &wl_data_device_interface, wl_resource_get_version(r), id);
    assert(clip_device);
    wl_resource_set_implementation(clip_device, &clip_device_ops, NULL, NULL);
    clip_focus();
}
static const struct wl_data_device_manager_interface clip_manager_ops = {
    .get_data_device = clip_get_device, .create_data_source = clip_create_source
};
static void clip_bind(struct wl_client *c, void *unused, uint32_t version, uint32_t id) {
    (void)unused;
    assert(version == 3);
    struct wl_resource *manager = wl_resource_create(c, &wl_data_device_manager_interface, version, id);
    assert(manager);
    wl_resource_set_implementation(manager, &clip_manager_ops, NULL, NULL);
}

static struct wl_resource *ime_resource;
static struct wl_event_source *ime_timer;
static bool ime_entered, ime_enabled, ime_sent_surrounding, ime_sent_caret, ime_sent_content, ime_destroyed;
static unsigned ime_commits;
static int ime_timer_step;

static void ime_focus(void) {
    if (!ime_test || !ime_resource || !keyboard_resource || !window_surface || !frames || ime_entered) return;
    ime_entered = true;
    struct wl_array pressed;
    wl_array_init(&pressed);
    wl_keyboard_send_enter(keyboard_resource, 599, window_surface, &pressed);
    wl_array_release(&pressed);
    zwp_text_input_v3_send_enter(ime_resource, window_surface);
}

static int ime_time(void *unused) {
    (void)unused;
    if (ime_timer_step == 1) {
        assert(ime_commits == 2);
        zwp_text_input_v3_send_done(ime_resource, 2);
    } else if (ime_timer_step == 2) {
        zwp_text_input_v3_send_leave(ime_resource, window_surface);
        zwp_text_input_v3_send_commit_string(ime_resource, "SHOULD NOT ARRIVE");
        zwp_text_input_v3_send_done(ime_resource, 1);
        ime_timer_step = 3;
        wl_event_source_timer_update(ime_timer, 150);
    } else if (ime_timer_step == 3) {
        finish = true;
        xdg_toplevel_send_close(top);
    }
    return 0;
}

static void ime_enable(struct wl_client *c, struct wl_resource *r) {
    (void)c; (void)r; ime_enabled = true;
}
static void ime_disable(struct wl_client *c, struct wl_resource *r) {
    (void)c; (void)r; ime_enabled = false;
}
static void ime_surrounding(struct wl_client *c, struct wl_resource *r, const char *text, int32_t cursor, int32_t anchor) {
    (void)c; (void)r;
    if (ime_commits < 2) assert(!strcmp(text, "A🌱旧Z") && cursor == 8 && anchor == 8);
    else if (ime_commits == 2) assert(!strcmp(text, "A🌱新") && cursor == 8 && anchor == 8);
    else assert(false); // A secure editor must not send surrounding data.
    ime_sent_surrounding = true;
}
static void ime_cause(struct wl_client *c, struct wl_resource *r, uint32_t cause) {
    (void)c; (void)r; assert(cause == 1 && ime_commits < 2);
}
static void ime_content(struct wl_client *c, struct wl_resource *r, uint32_t hints, uint32_t purpose) {
    (void)c; (void)r;
    if (ime_commits < 3) assert(hints == 0 && purpose == 0);
    else assert(hints == 0xc0 && purpose == 8);
    ime_sent_content = true;
}
static void ime_rectangle(struct wl_client *c, struct wl_resource *r, int32_t x, int32_t y, int32_t w, int32_t h) {
    (void)c; (void)r;
    if (ime_commits == 0) assert(x == 12 && y == 28 && w == 2 && h == 15);
    if (ime_commits == 1 || ime_commits == 2) assert(x == 42 && y == 58 && w == 2 && h == 14);
    ime_sent_caret = true;
}
static void ime_commit(struct wl_client *c, struct wl_resource *r) {
    (void)c;
    assert(ime_enabled && ime_sent_content && ime_sent_caret);
    ++ime_commits;
    if (ime_commits == 1) {
        assert(ime_sent_surrounding);
        wl_keyboard_send_key(keyboard_resource, 600, 1, 45, WL_KEYBOARD_KEY_STATE_PRESSED); // X, consumed by this batch
        wl_keyboard_send_key(keyboard_resource, 601, 1, 45, WL_KEYBOARD_KEY_STATE_RELEASED);
        zwp_text_input_v3_send_preedit_string(r, "水🌱", 3, 7);
        zwp_text_input_v3_send_done(r, 1);
    } else if (ime_commits == 2) {
        assert(ime_sent_surrounding);
        zwp_text_input_v3_send_delete_surrounding_text(r, 3, 1);
        zwp_text_input_v3_send_commit_string(r, "新");
        zwp_text_input_v3_send_done(r, 1); // Same editor, older serial: apply, but do not sync yet.
        ime_timer_step = 1;
        wl_event_source_timer_update(ime_timer, 100);
    } else if (ime_commits == 3) {
        assert(ime_sent_surrounding);
        zwp_text_input_v3_send_commit_string(r, "✓");
        zwp_text_input_v3_send_done(r, 3);
    } else if (ime_commits == 4) {
        assert(!ime_sent_surrounding);
        zwp_text_input_v3_send_preedit_string(r, "密", -1, -1);
        zwp_text_input_v3_send_done(r, 4);
        ime_timer_step = 2;
        wl_event_source_timer_update(ime_timer, 150);
    } else assert(false);
    ime_sent_surrounding = ime_sent_caret = ime_sent_content = false;
}
static void ime_resource_destroy(struct wl_client *c, struct wl_resource *r) {
    (void)c; ime_destroyed = true; ime_resource = NULL; wl_resource_destroy(r);
}
static const struct zwp_text_input_v3_interface ime_resource_ops = {
    .destroy = ime_resource_destroy, .enable = ime_enable, .disable = ime_disable,
    .set_surrounding_text = ime_surrounding, .set_text_change_cause = ime_cause,
    .set_content_type = ime_content, .set_cursor_rectangle = ime_rectangle, .commit = ime_commit
};
static void ime_get(struct wl_client *c, struct wl_resource *r, uint32_t id, struct wl_resource *seat) {
    (void)r; assert(seat);
    ime_resource = wl_resource_create(c, &zwp_text_input_v3_interface, 1, id);
    assert(ime_resource);
    wl_resource_set_implementation(ime_resource, &ime_resource_ops, NULL, NULL);
    ime_focus();
}
static const struct zwp_text_input_manager_v3_interface ime_manager_ops = {
    .get_text_input = ime_get, .destroy = offer_release
};
static void ime_bind(struct wl_client *c, void *unused, uint32_t version, uint32_t id) {
    (void)unused; assert(version == 1);
    struct wl_resource *manager = wl_resource_create(c, &zwp_text_input_manager_v3_interface, version, id);
    assert(manager);
    wl_resource_set_implementation(manager, &ime_manager_ops, NULL, NULL);
}

static void expect_color(struct wl_shm_buffer *image, int x, int y, uint32_t expected) {
    uint32_t color;
    const unsigned char *pixels = wl_shm_buffer_get_data(image);
    memcpy(&color, pixels + y * wl_shm_buffer_get_stride(image) + x * 4, sizeof color);
    assert(color == expected);
}
static void expect_appearance_buffer(struct wl_resource *buf, int width) {
    struct wl_shm_buffer *image = wl_shm_buffer_get(buf);
    assert(image && wl_shm_buffer_get_format(image) == WL_SHM_FORMAT_ARGB8888);
    assert(wl_shm_buffer_get_width(image) == width && wl_shm_buffer_get_height(image) == width);
    wl_shm_buffer_begin_access(image);
    expect_color(image, 0, 0, 0xffff0000);
    expect_color(image, width - 1, 0, 0x80008000);
    expect_color(image, 0, width - 1, 0xff0000ff);
    expect_color(image, width - 1, width - 1, 0);
    wl_shm_buffer_end_access(image);
}
static void icon_add(struct wl_client *c, struct wl_resource *icon, struct wl_resource *buf, int32_t scale) {
    (void)c; (void)icon; assert(scale == 1);
    int width = wl_shm_buffer_get_width(wl_shm_buffer_get(buf));
    assert(width == 2 || width == 4);
    expect_appearance_buffer(buf, width);
    icon_mask |= width;
}
static void icon_create(struct wl_client *c, struct wl_resource *manager, uint32_t id) {
    (void)manager;
    struct wl_resource *icon = wl_resource_create(c, &xdg_toplevel_icon_v1_interface, 1, id);
    static const struct xdg_toplevel_icon_v1_interface ops = {.destroy = offer_release, .add_buffer = icon_add};
    assert(icon); wl_resource_set_implementation(icon, &ops, NULL, NULL);
}
static void icon_set(struct wl_client *c, struct wl_resource *manager, struct wl_resource *target, struct wl_resource *icon) {
    (void)c; (void)manager; assert(target == top && icon && icon_mask == 6);
    icon_applied = true;
}
static void bind_icon_manager(struct wl_client *c, void *data, uint32_t version, uint32_t id) {
    (void)data; assert(version == 1);
    struct wl_resource *manager = wl_resource_create(c, &xdg_toplevel_icon_manager_v1_interface, 1, id);
    static const struct xdg_toplevel_icon_manager_v1_interface ops = {.destroy = offer_release, .create_icon = icon_create, .set_icon = icon_set};
    assert(manager); wl_resource_set_implementation(manager, &ops, NULL, NULL);
    xdg_toplevel_icon_manager_v1_send_icon_size(manager, 2);
    xdg_toplevel_icon_manager_v1_send_icon_size(manager, 4);
    xdg_toplevel_icon_manager_v1_send_done(manager);
}
static void export_parent(struct wl_client *c, struct wl_resource *manager, uint32_t id, struct wl_resource *parent) {
    (void)manager; assert(parent);
    struct wl_resource *exported = wl_resource_create(c, &zxdg_exported_v2_interface, 1, id);
    static const struct zxdg_exported_v2_interface ops = {.destroy = offer_release};
    assert(exported); wl_resource_set_implementation(exported, &ops, NULL, NULL);
    zxdg_exported_v2_send_handle(exported, "wind_fixture_parent");
    exported_parent = true;
}
static void bind_exporter(struct wl_client *c, void *data, uint32_t version, uint32_t id) {
    (void)data; assert(version == 1);
    struct wl_resource *manager = wl_resource_create(c, &zxdg_exporter_v2_interface, 1, id);
    static const struct zxdg_exporter_v2_interface ops = {.destroy = offer_release, .export_toplevel = export_parent};
    assert(manager); wl_resource_set_implementation(manager, &ops, NULL, NULL);
}

static void get_fractional_scale(struct wl_client *c, struct wl_resource *r, uint32_t id, struct wl_resource *surface) {
    (void)r; assert(surface);
    fractional_scale = wl_resource_create(c, &wp_fractional_scale_v1_interface, 1, id);
    static const struct wp_fractional_scale_v1_interface ops = {.destroy = offer_release};
    assert(fractional_scale); wl_resource_set_implementation(fractional_scale, &ops, NULL, NULL);
}
static void get_viewport(struct wl_client *c, struct wl_resource *r, uint32_t id, struct wl_resource *surface);
static void viewport_destination(struct wl_client *c, struct wl_resource *r, int32_t w, int32_t h) {
    (void)c; (void)r; viewport_width = w; viewport_height = h;
}
static void get_viewport(struct wl_client *c, struct wl_resource *r, uint32_t id, struct wl_resource *surface) {
    (void)r; assert(surface);
    struct wl_resource *viewport = wl_resource_create(c, &wp_viewport_interface, 1, id);
    static const struct wp_viewport_interface ops = {.destroy = offer_release, .set_destination = viewport_destination};
    assert(viewport); wl_resource_set_implementation(viewport, &ops, NULL, NULL);
}
static void bind_fractional(struct wl_client *c, void *data, uint32_t version, uint32_t id) {
    (void)data; assert(version == 1);
    struct wl_resource *manager = wl_resource_create(c, &wp_fractional_scale_manager_v1_interface, 1, id);
    static const struct wp_fractional_scale_manager_v1_interface ops = {.destroy = offer_release, .get_fractional_scale = get_fractional_scale};
    assert(manager); wl_resource_set_implementation(manager, &ops, NULL, NULL);
}
static void bind_viewporter(struct wl_client *c, void *data, uint32_t version, uint32_t id) {
    (void)data; assert(version == 1);
    struct wl_resource *manager = wl_resource_create(c, &wp_viewporter_interface, 1, id);
    static const struct wp_viewporter_interface ops = {.destroy = offer_release, .get_viewport = get_viewport};
    assert(manager); wl_resource_set_implementation(manager, &ops, NULL, NULL);
}

static void scale_focus(void) {
    if (!scale_test || scaled_pointer_sent || !pointer_resource || scaled_frames != 1) return;
    scaled_pointer_sent = true;
    wl_pointer_send_enter(pointer_resource, 200, window_surface, wl_fixed_from_double(43.5), wl_fixed_from_int(67));
    wl_pointer_send_frame(pointer_resource);
}
static void scale_release(struct wl_client *c, struct wl_resource *r) { (void)c; wl_resource_destroy(r); }
static const struct wl_output_interface scale_output_ops = {.release = scale_release};
static void scale_bind(struct wl_client *c, void *data, uint32_t version, uint32_t id) {
    bool large = data != NULL;
    assert(version == 4);
    struct wl_resource *out = wl_resource_create(c, &wl_output_interface, version, id);
    assert(out);
    wl_resource_set_implementation(out, &scale_output_ops, NULL, NULL);
    if (large) scaled_output = out; else normal_output = out;
    wl_output_send_geometry(out, large ? 1280 : 0, 0, 300, 150, WL_OUTPUT_SUBPIXEL_UNKNOWN,
        "WindEngine", "Fixture", large ? WL_OUTPUT_TRANSFORM_90 : WL_OUTPUT_TRANSFORM_NORMAL);
    wl_output_send_mode(out, WL_OUTPUT_MODE_CURRENT, large ? 1920 : 1280, large ? 1080 : 800, display_test ? (large ? 59940 : 0) : 60000);
    wl_output_send_scale(out, large ? 2 : 1);
    wl_output_send_name(out, large ? "fixture-2x" : "fixture-1x");
    wl_output_send_description(out, large ? "Fixture output 2" : "Fixture output 1");
    wl_output_send_done(out);
}

static void type_key(uint32_t raw) {
    wl_keyboard_send_key(keyboard_resource, 450, 1, raw, WL_KEYBOARD_KEY_STATE_PRESSED);
    wl_keyboard_send_key(keyboard_resource, 451, 2, raw, WL_KEYBOARD_KEY_STATE_RELEASED);
}
static int typing_tick(void *unused) {
    (void)unused;
    if (typing_stage == 0 && keyboard_resource && window_surface && frames) {
        struct wl_array pressed;
        wl_array_init(&pressed);
        wl_keyboard_send_enter(keyboard_resource, 410, window_surface, &pressed);
        wl_array_release(&pressed);
        wl_keyboard_send_modifiers(keyboard_resource, 411, 0, 0, num_lock_mask, 1); // US, Num Lock on
        type_key(21); // y in US
        type_key(79); // KP1
        wl_keyboard_send_modifiers(keyboard_resource, 412, 0, 0, 0, 0); // German
        type_key(13); // dead acute
        type_key(30); // a
        wl_keyboard_send_key(keyboard_resource, 452, 3, 18, WL_KEYBOARD_KEY_STATE_PRESSED); // hold e
        ++typing_stage;
        wl_event_source_timer_update(typing_timer, 340);
    } else if (typing_stage == 0) {
        wl_event_source_timer_update(typing_timer, 20);
    } else if (typing_stage == 1) {
        wl_keyboard_send_key(keyboard_resource, 453, 4, 18, WL_KEYBOARD_KEY_STATE_RELEASED);
        type_key(21); // z in German; repeat must not continue after this
        ++typing_stage;
        wl_event_source_timer_update(typing_timer, 150);
    } else {
        finish = true;
        xdg_toplevel_send_close(top);
    }
    return 0;
}

static void send_keyboard(void) {
    struct wl_array pressed;
    wl_array_init(&pressed);
    *(uint32_t *)wl_array_add(&pressed, sizeof(uint32_t)) = 42; // evdev KEY_LEFTSHIFT
    wl_keyboard_send_enter(keyboard_resource, 209, window_surface, &pressed);
    wl_keyboard_send_modifiers(keyboard_resource, 210, 1, 0, 0, 0);
    wl_keyboard_send_key(keyboard_resource, 211, 5, 21, WL_KEYBOARD_KEY_STATE_PRESSED); // KEY_Y -> Z in German
    wl_keyboard_send_key(keyboard_resource, 212, 6, 21, WL_KEYBOARD_KEY_STATE_RELEASED);
    wl_keyboard_send_key(keyboard_resource, 213, 7, 44, WL_KEYBOARD_KEY_STATE_PRESSED); // KEY_Z -> Y in German
    wl_keyboard_send_leave(keyboard_resource, 214, window_surface);
    pressed.size = 0;
    wl_keyboard_send_enter(keyboard_resource, 215, window_surface, &pressed);
    wl_keyboard_send_modifiers(keyboard_resource, 216, 0, 0, 0, 0);
    wl_keyboard_send_key(keyboard_resource, 217, 8, 30, WL_KEYBOARD_KEY_STATE_PRESSED); // KEY_A
    wl_keyboard_send_key(keyboard_resource, 218, 9, 26, WL_KEYBOARD_KEY_STATE_PRESSED); // KEY_LEFTBRACE -> ü
    wl_keyboard_send_key(keyboard_resource, 219, 9, 26, WL_KEYBOARD_KEY_STATE_RELEASED);
    wl_keyboard_send_key(keyboard_resource, 224, 10, 56, WL_KEYBOARD_KEY_STATE_PRESSED); // KEY_LEFTALT
    wl_keyboard_send_modifiers(keyboard_resource, 225, 8, 0, 0, 0); // Mod1
    wl_keyboard_send_key(keyboard_resource, 226, 11, 45, WL_KEYBOARD_KEY_STATE_PRESSED); // Alt+X: no text
    wl_array_release(&pressed);
}
static void send_touch(void) {
    wl_touch_send_down(touch_resource, 220, 9, window_surface, 11, wl_fixed_from_int(22), wl_fixed_from_int(33));
    wl_touch_send_down(touch_resource, 221, 9, window_surface, 12, wl_fixed_from_int(141), wl_fixed_from_int(88));
    wl_touch_send_frame(touch_resource);
    wl_touch_send_motion(touch_resource, 10, 11, wl_fixed_from_double(24.25), wl_fixed_from_int(35));
    wl_touch_send_up(touch_resource, 222, 10, 12);
    wl_touch_send_frame(touch_resource);
    wl_touch_send_cancel(touch_resource);
    wl_touch_send_down(touch_resource, 223, 11, window_surface, 13, wl_fixed_from_int(52), wl_fixed_from_int(23));
    wl_touch_send_frame(touch_resource);
}
static void send_pointer(void) {
    if (!host_test || !pointer_resource || !keyboard_resource || !touch_resource || !window_surface || !frames) return;
    if (!pointer_entered) {
        pointer_entered = true;
        wl_pointer_send_enter(pointer_resource, 200, window_surface,
            wl_fixed_from_double(43.5), wl_fixed_from_int(67));
        wl_pointer_send_frame(pointer_resource);
    }
    if (sent_pointer || !cursor_committed) return;
    sent_pointer = true;
    wl_pointer_send_button(pointer_resource, 201, 1, 0x110, WL_POINTER_BUTTON_STATE_PRESSED);
    wl_pointer_send_frame(pointer_resource);
    wl_pointer_send_motion(pointer_resource, 2, wl_fixed_from_int(475), wl_fixed_from_int(310));
    wl_pointer_send_button(pointer_resource, 202, 2, 0x110, WL_POINTER_BUTTON_STATE_RELEASED);
    wl_pointer_send_frame(pointer_resource);
    wl_pointer_send_axis_source(pointer_resource, WL_POINTER_AXIS_SOURCE_WHEEL);
    wl_pointer_send_axis_value120(pointer_resource, WL_POINTER_AXIS_VERTICAL_SCROLL, -120);
    wl_pointer_send_axis(pointer_resource, 3, WL_POINTER_AXIS_VERTICAL_SCROLL, wl_fixed_from_int(-4));
    wl_pointer_send_axis_value120(pointer_resource, WL_POINTER_AXIS_HORIZONTAL_SCROLL, 60);
    wl_pointer_send_axis(pointer_resource, 3, WL_POINTER_AXIS_HORIZONTAL_SCROLL, wl_fixed_from_int(5));
    wl_pointer_send_frame(pointer_resource);
    wl_pointer_send_button(pointer_resource, 203, 4, 0x111, WL_POINTER_BUTTON_STATE_PRESSED);
    wl_pointer_send_leave(pointer_resource, 204, window_surface);
    wl_pointer_send_frame(pointer_resource);
    wl_pointer_send_enter(pointer_resource, 205, window_surface, wl_fixed_from_int(20), wl_fixed_from_int(22));
    wl_pointer_send_button(pointer_resource, 206, 5, 0x112, WL_POINTER_BUTTON_STATE_PRESSED);
    wl_pointer_send_frame(pointer_resource);
    send_keyboard();
    send_touch();
    wl_seat_send_capabilities(seat_resource, 0);
}

static void pointer_release(struct wl_client *c, struct wl_resource *res) {
    (void)c; pointer_released = true; pointer_resource = NULL; wl_resource_destroy(res);
}
static void set_cursor(struct wl_client *c, struct wl_resource *res, uint32_t serial,
                       struct wl_resource *surface, int32_t x, int32_t y) {
    (void)c; (void)res; assert(serial == 200 && surface && surface != window_surface);
    cursor_surface = surface;
    cursor_x = x;
    cursor_y = y;
}
static const struct wl_pointer_interface pointer_ops = {.release = pointer_release, .set_cursor = set_cursor};
static void get_pointer(struct wl_client *c, struct wl_resource *res, uint32_t id) {
    pointer_resource = wl_resource_create(c, &wl_pointer_interface, wl_resource_get_version(res), id);
    assert(pointer_resource);
    wl_resource_set_implementation(pointer_resource, &pointer_ops, NULL, NULL);
    send_pointer();
    clip_focus();
    ime_focus();
    scale_focus();
}
static void keyboard_release(struct wl_client *c, struct wl_resource *res) {
    (void)c; keyboard_released = true; keyboard_resource = NULL; wl_resource_destroy(res);
}
static const struct wl_keyboard_interface keyboard_ops = {.release = keyboard_release};
static void get_keyboard(struct wl_client *c, struct wl_resource *res, uint32_t id) {
    keyboard_resource = wl_resource_create(c, &wl_keyboard_interface, wl_resource_get_version(res), id);
    assert(keyboard_resource);
    wl_resource_set_implementation(keyboard_resource, &keyboard_ops, NULL, NULL);
    struct xkb_rule_names names = {.rules = "evdev", .model = "pc105", .layout = typing_test ? "de,us" : "de"};
    struct xkb_context *context = xkb_context_new(0);
    assert(context);
    struct xkb_keymap *map = xkb_keymap_new_from_names(context, &names, 0);
    assert(map);
    if (typing_test) { uint32_t index = xkb_keymap_mod_get_index(map, "Mod2"); assert(index < 32); num_lock_mask = 1u << index; }
    char *text = xkb_keymap_get_as_string(map, 1);
    assert(text);
    size_t size = strlen(text) + 1;
    int fd = memfd_create("wind-fixture-de-keymap", MFD_CLOEXEC);
    assert(fd >= 0 && write(fd, text, size) == (ssize_t)size);
    wl_keyboard_send_keymap(keyboard_resource, WL_KEYBOARD_KEYMAP_FORMAT_XKB_V1, fd, (uint32_t)size);
    wl_keyboard_send_repeat_info(keyboard_resource, 25, typing_test ? 100 : 500);
    close(fd);
    free(text);
    xkb_keymap_unref(map);
    xkb_context_unref(context);
    send_pointer();
    clip_focus();
    ime_focus();
    scale_focus();
}
static void touch_release(struct wl_client *c, struct wl_resource *res) {
    (void)c; touch_released = true; touch_resource = NULL; wl_resource_destroy(res);
}
static const struct wl_touch_interface touch_ops = {.release = touch_release};
static void get_touch(struct wl_client *c, struct wl_resource *res, uint32_t id) {
    touch_resource = wl_resource_create(c, &wl_touch_interface, wl_resource_get_version(res), id);
    assert(touch_resource);
    wl_resource_set_implementation(touch_resource, &touch_ops, NULL, NULL);
    send_pointer();
    clip_focus();
    ime_focus();
    scale_focus();
}
static void seat_release(struct wl_client *c, struct wl_resource *res) {
    (void)c; seat_released = true; seat_resource = NULL; wl_resource_destroy(res);
}
static const struct wl_seat_interface seat_ops = {.get_pointer = get_pointer, .get_keyboard = get_keyboard, .get_touch = get_touch, .release = seat_release};
static void bind_seat(struct wl_client *c, void *data, uint32_t version, uint32_t id) {
    (void)data; assert(version == 8);
    seat_resource = wl_resource_create(c, &wl_seat_interface, version, id);
    assert(seat_resource);
    wl_resource_set_implementation(seat_resource, &seat_ops, NULL, NULL);
    wl_seat_send_name(seat_resource, "wind-fixture-seat");
    wl_seat_send_capabilities(seat_resource, scale_test ? WL_SEAT_CAPABILITY_POINTER :
        WL_SEAT_CAPABILITY_POINTER | WL_SEAT_CAPABILITY_KEYBOARD | ((clipboard_test || ime_test) ? 0 : WL_SEAT_CAPABILITY_TOUCH));
}

static void configure(int width, int height, bool fullscreen, unsigned serial) {
    struct wl_array states;
    wl_array_init(&states);
    *(uint32_t *)wl_array_add(&states, sizeof(uint32_t)) = XDG_TOPLEVEL_STATE_ACTIVATED;
    if (fullscreen) *(uint32_t *)wl_array_add(&states, sizeof(uint32_t)) = XDG_TOPLEVEL_STATE_FULLSCREEN;
    xdg_toplevel_send_configure(top, width, height, &states);
    xdg_surface_send_configure(xdg, serial);
    wl_array_release(&states);
}

static void destroy(struct wl_client *client, struct wl_resource *res) {
    (void)client;
    if (res == cursor_surface) {
        cursor_surface = NULL;
        wl_resource_destroy(res);
        return;
    }
    const char *expected[] = {"xdg_toplevel", "xdg_surface", "wl_surface", "xdg_wm_base"};
    assert(next_destroy < 4 && !strcmp(wl_resource_get_class(res), expected[next_destroy++]));
    wl_resource_destroy(res);
    if (next_destroy == 4) {
        assert(finish && pong);
        if (typing_test) {
            assert(typing_stage == 2 && phase == 1);
            puts("PASS fixture: group switch, Num Lock, composition, printable repeat and release");
        } else if (clipboard_test) {
            assert(clip_announced && clip_served && clip_received && clip_released && !clip_source);
        } else if (scale_test) {
            assert(scaled_frames == (fractional_test ? 4 : 3) && scaled_pointer_sent && phase == 3);
            puts(fractional_test ? "PASS fixture: 403x253 at 125%, 483x303 at 150%, 322x202 at 100%, viewport stays logical" :
                "PASS fixture: 320x200 -> 640x480 at 2x -> 320x200 at 1x");
        } else if (ime_test) {
            assert(ime_entered && ime_commits == 4 && ime_destroyed);
            puts("PASS fixture: text-input-v3 surrounding offsets, moving cursor, serial gate and secure hints");
        } else assert(ever_unset && phase == 3 && (!rendering || frames == 2));
        if (appearance_test) {
            assert(icon_applied && exported_parent);
            puts("PASS fixture: native 2x2/4x4 premultiplied icons and Wayland foreign window handle");
        }
        if (host_test) {
            assert(sent_pointer && pointer_released && keyboard_released && touch_released && seat_released);
            puts("PASS fixture: pointer, German keyboard map and two contacts, capability removal and proxy releases");
        }
        puts("PASS fixture: title/app ID, no-buffer commit, ping/pong, fullscreen/restore, all ACKs, close and destroy order");
        wl_display_terminate(display);
    }
}

static void attach(struct wl_client *client, struct wl_resource *surface,
                   struct wl_resource *buffer, int32_t x, int32_t y) {
    (void)client; (void)surface; (void)x; (void)y;
    if (surface == cursor_surface) cursor_buffer = buffer;
    else pending_buffer = buffer;
}
static void frame(struct wl_client *client, struct wl_resource *surface, uint32_t id) {
    (void)surface; assert(!frame_callback);
    frame_callback = wl_resource_create(client, &wl_callback_interface, 1, id);
    assert(frame_callback);
}
static void damage(struct wl_client *c, struct wl_resource *res, int32_t x, int32_t y, int32_t w, int32_t h) {
    (void)c; (void)res; (void)x; (void)y; (void)w; (void)h;
}
static void opaque(struct wl_client *c, struct wl_resource *res, struct wl_resource *region) {
    (void)c; (void)res; (void)region;
}
static void commit(struct wl_client *client, struct wl_resource *surface) {
    (void)client;
    if (surface == cursor_surface) {
        assert((clipboard_test || !cursor_committed) && cursor_buffer);
        struct wl_shm_buffer *image = wl_shm_buffer_get(cursor_buffer);
        assert(image && wl_shm_buffer_get_format(image) == WL_SHM_FORMAT_ARGB8888);
        int width = wl_shm_buffer_get_width(image), height = wl_shm_buffer_get_height(image);
        assert(cursor_x >= 0 && cursor_x < width && cursor_y >= 0 && cursor_y < height);
        if (appearance_test) {
            assert(width == 2 && height == 2 && cursor_x == 1 && cursor_y == 0);
            expect_appearance_buffer(cursor_buffer, 2);
        }
        const unsigned char *bytes = wl_shm_buffer_get_data(image);
        int pitch = wl_shm_buffer_get_stride(image);
        bool visible = false;
        wl_shm_buffer_begin_access(image);
        for (int y = 0; y < height; ++y)
            for (int x = 0; x < width; ++x) {
                uint32_t pixel;
                memcpy(&pixel, bytes + y * pitch + x * 4, 4);
                visible |= pixel >> 24 != 0;
            }
        wl_shm_buffer_end_access(image);
        assert(visible);
        wl_buffer_send_release(cursor_buffer);
        cursor_buffer = NULL;
        cursor_committed = true;
        printf("PASS fixture: real system cursor %dx%d, hotspot %d,%d with pointer-enter serial\n",
               width, height, cursor_x, cursor_y);
        send_pointer();
        if (!clipboard_test && !scale_test) configure(640, 480, true, 102);
        return;
    }
    if (!ready) {
        assert(title && app_id && requested_fullscreen && phase == 0 && !pending_buffer);
        ready = true;
        window_surface = surface;
        configure(0, 0, true, 101);
        return;
    }
    if (!pending_buffer) return;
    assert(rendering && (clipboard_test || ime_test || scale_test || typing_test || host_test || ((frames == 0 || frames == 1) && phase == frames + 1)));
    struct wl_shm_buffer *buffer = wl_shm_buffer_get(pending_buffer);
    assert(buffer);
    int32_t w = wl_shm_buffer_get_width(buffer), h = wl_shm_buffer_get_height(buffer);
    if (fractional_test) {
        assert(current_scale == 1);
        uint32_t rgb;
        wl_shm_buffer_begin_access(buffer);
        const unsigned char *middle = wl_shm_buffer_get_data(buffer);
        middle += (h / 2) * wl_shm_buffer_get_stride(buffer) + (w / 2) * 4;
        memcpy(&rgb, middle, sizeof(rgb));
        wl_shm_buffer_end_access(buffer);
        assert((rgb & 0xffffff) == 0x154383);
        if (scaled_frames == 0) {
            assert(w == 320 && h == 200 && fractional_scale);
            ++scaled_frames;
            wp_fractional_scale_v1_send_preferred_scale(fractional_scale, 150);
            configure(322, 202, true, 102);
            scale_focus();
        } else if (scaled_frames == 1 && w == 403 && h == 253) {
            assert(viewport_width == 322 && viewport_height == 202 && phase == 2);
            ++scaled_frames;
            wp_fractional_scale_v1_send_preferred_scale(fractional_scale, 180);
            configure(322, 202, false, 103);
        } else if (scaled_frames == 2 && w == 483 && h == 303) {
            assert(viewport_width == 322 && viewport_height == 202 && phase == 3);
            ++scaled_frames;
            wp_fractional_scale_v1_send_preferred_scale(fractional_scale, 120);
        } else if (scaled_frames == 3 && w == 322 && h == 202) {
            assert(viewport_width == 322 && viewport_height == 202 && phase == 3);
            ++scaled_frames;
            finish = true;
            xdg_toplevel_send_close(top);
        }
        ++frames;
        wl_buffer_send_release(pending_buffer);
        pending_buffer = NULL;
        if (frame_callback) {
            wl_callback_send_done(frame_callback, 16 * frames);
            wl_resource_destroy(frame_callback);
            frame_callback = NULL;
        }
        return;
    }
    if (scale_test) {
        if (scaled_frames == 0 && normal_output && scaled_output) {
            assert(w == 320 && h == 200 && current_scale == 1 && phase == 1);
            ++scaled_frames;
            wl_surface_send_enter(window_surface, normal_output);
            wl_surface_send_enter(window_surface, scaled_output);
            configure(320, 240, true, 102);
            scale_focus();
        } else if (scaled_frames == 1 && w == 640 && h == 480) {
            assert(current_scale == 2 && phase == 2);
            ++scaled_frames;
            wl_surface_send_leave(window_surface, scaled_output);
            configure(320, 200, false, 103);
            if (pointer_resource) {
                wl_pointer_send_motion(pointer_resource, 20, wl_fixed_from_int(45), wl_fixed_from_int(70));
                wl_pointer_send_frame(pointer_resource);
            }
        } else if (scaled_frames == 2 && w == 320 && h == 200 && current_scale == 1 && phase == 3) {
            ++scaled_frames;
            finish = true;
            xdg_toplevel_send_close(top);
        }
        ++frames;
        wl_buffer_send_release(pending_buffer);
        pending_buffer = NULL;
        if (frame_callback) {
            wl_callback_send_done(frame_callback, 16 * frames);
            wl_resource_destroy(frame_callback);
            frame_callback = NULL;
        }
        return;
    }
    if (typing_test || clipboard_test || ime_test) {
        assert(w == 320 && h == 200 && phase == 1);
        ++frames;
        clip_focus();
        ime_focus();
        wl_buffer_send_release(pending_buffer);
        pending_buffer = NULL;
        if (frame_callback) {
            wl_callback_send_done(frame_callback, 16 * frames);
            wl_resource_destroy(frame_callback);
            frame_callback = NULL;
        }
        return;
    }
    bool initial = w == 320 && h == 200, enlarged = w == 640 && h == 480;
    assert(initial || enlarged);
    bool next_frame = frames == 0 ? initial : frames == 1 && enlarged;
    assert(host_test || next_frame);
    if (next_frame) assert(phase == frames + 1);
    uint32_t format = wl_shm_buffer_get_format(buffer);
    assert(format == WL_SHM_FORMAT_XRGB8888 || format == WL_SHM_FORMAT_ARGB8888);
    wl_shm_buffer_begin_access(buffer);
    const unsigned char *pixel = wl_shm_buffer_get_data(buffer);
    pixel += (h / 2) * wl_shm_buffer_get_stride(buffer) + (w / 2) * 4;
    uint32_t packed;
    memcpy(&packed, pixel, sizeof(packed));
    wl_shm_buffer_end_access(buffer);
    assert((packed & 0xffffff) == 0x154383);
    if (next_frame) {
        printf("PASS fixture: Wayland SHM received app frame %dx%d, RGB=154383\n", w, h);
        fflush(stdout);
    }
    wl_buffer_send_release(pending_buffer);
    pending_buffer = NULL;
    if (frame_callback) {
        wl_callback_send_done(frame_callback, 100 + frames * 16);
        wl_resource_destroy(frame_callback);
        frame_callback = NULL;
    }
    if (next_frame) {
        if (++frames == 1) {
            send_pointer();
            if (!host_test) configure(640, 480, true, 102);
        }
        if (frames == 2 && ever_unset) configure(320, 200, false, 103);
    }
}
static void buffer_scale(struct wl_client *c, struct wl_resource *surface, int32_t value) {
    (void)c; assert(scale_test && surface == window_surface && (value == 1 || value == 2));
    current_scale = value;
}
static const struct wl_surface_interface surface_ops = {
    .set_buffer_scale = buffer_scale,
    .destroy = destroy, .attach = attach, .damage = damage, .frame = frame,
    .set_opaque_region = opaque, .commit = commit, .damage_buffer = damage
};
static void region_destroy(struct wl_client *c, struct wl_resource *r) { (void)c; wl_resource_destroy(r); }
static const struct wl_region_interface region_ops = {.destroy = region_destroy, .add = damage, .subtract = damage};
static void create_region(struct wl_client *c, struct wl_resource *r, uint32_t id) {
    (void)r;
    struct wl_resource *region = wl_resource_create(c, &wl_region_interface, 1, id);
    assert(region);
    wl_resource_set_implementation(region, &region_ops, NULL, NULL);
}
static void create_surface(struct wl_client *client, struct wl_resource *parent, uint32_t id) {
    struct wl_resource *surface = wl_resource_create(client, &wl_surface_interface,
        wl_resource_get_version(parent), id);
    assert(surface);
    wl_resource_set_implementation(surface, &surface_ops, NULL, NULL);
}
static const struct wl_compositor_interface compositor_ops = {.create_surface = create_surface, .create_region = create_region};

static void set_title(struct wl_client *c, struct wl_resource *res, const char *value) {
    (void)c; (void)res; assert(!strcmp(value, "WindEngine 窗口")); title = true;
}
static void set_app_id(struct wl_client *c, struct wl_resource *res, const char *value) {
    (void)c; (void)res; assert(!strcmp(value, "org.windengine.smoke")); app_id = true;
}
static void set_fullscreen(struct wl_client *c, struct wl_resource *res, struct wl_resource *output) {
    (void)c; (void)res;
    assert(!requested_fullscreen);
    if (display_test) {
        assert(normal_output && scaled_output);
        assert(output == (expects_second ? scaled_output : NULL));
        puts(expects_second ? "PASS compositor: fullscreen targeted output 2" : "PASS compositor: missing name used default");
    } else assert(!output);
    requested_fullscreen = true;
}
static void unset_fullscreen(struct wl_client *c, struct wl_resource *res) {
    (void)c; (void)res; assert(requested_fullscreen && !ever_unset && phase >= 1); ever_unset = true;
    if (phase == 2 && (!rendering || frames == 2)) configure(320, 200, false, 103);
}
static const struct xdg_toplevel_interface top_ops = {
    .destroy = destroy, .set_title = set_title, .set_app_id = set_app_id,
    .set_fullscreen = set_fullscreen, .unset_fullscreen = unset_fullscreen
};
static void get_toplevel(struct wl_client *client, struct wl_resource *res, uint32_t id) {
    (void)res; assert(!top);
    top = wl_resource_create(client, &xdg_toplevel_interface, 1, id);
    assert(top);
    wl_resource_set_implementation(top, &top_ops, NULL, NULL);
}
static void ack_configure(struct wl_client *c, struct wl_resource *res, uint32_t serial) {
    (void)c; (void)res; assert(ready && serial == 101u + phase);
    ++phase;
    if (phase == 1 && !rendering) configure(640, 480, true, 102);
    if (phase == 2 && ever_unset && (!rendering || frames == 2)) configure(320, 200, false, 103);
    if (phase == 3 && !scale_test) { finish = true; xdg_toplevel_send_close(top); }
}
static const struct xdg_surface_interface xdg_ops = {
    .destroy = destroy, .get_toplevel = get_toplevel, .ack_configure = ack_configure
};
static void get_shell_surface(struct wl_client *client, struct wl_resource *res, uint32_t id, struct wl_resource *surface) {
    (void)res; assert(surface && !xdg);
    xdg = wl_resource_create(client, &xdg_surface_interface, 1, id);
    assert(xdg);
    wl_resource_set_implementation(xdg, &xdg_ops, NULL, NULL);
}
static void got_pong(struct wl_client *c, struct wl_resource *r, uint32_t serial) {
    (void)c; (void)r; assert(!pong && serial == 408); pong = true;
}
static const struct xdg_wm_base_interface shell_ops = {
    .destroy = destroy, .get_xdg_surface = get_shell_surface, .pong = got_pong
};
static void bind_compositor(struct wl_client *client, void *data, uint32_t version, uint32_t id) {
    (void)data; assert(version == 4);
    struct wl_resource *res = wl_resource_create(client, &wl_compositor_interface, version, id);
    assert(res); wl_resource_set_implementation(res, &compositor_ops, NULL, NULL);
}
static void bind_shell(struct wl_client *client, void *data, uint32_t version, uint32_t id) {
    (void)data; assert(version == 1);
    struct wl_resource *res = wl_resource_create(client, &xdg_wm_base_interface, version, id);
    assert(res); wl_resource_set_implementation(res, &shell_ops, NULL, NULL);
    xdg_wm_base_send_ping(res, 408);
}
int main(int argc, char **argv) {
    assert(argc == 2 || argc == 3);
    display = wl_display_create();
    assert(display);
    assert(wl_global_create(display, &wl_compositor_interface, 4, NULL, bind_compositor));
    appearance_test = argc == 3 && !strcmp(argv[2], "--appearance");
    if (appearance_test) {
        assert(wl_global_create(display, &xdg_toplevel_icon_manager_v1_interface, 1, NULL, bind_icon_manager));
        assert(wl_global_create(display, &zxdg_exporter_v2_interface, 1, NULL, bind_exporter));
    }
    host_test = appearance_test || (argc == 3 && !strcmp(argv[2], "--host"));
    clipboard_test = argc == 3 && !strcmp(argv[2], "--clipboard");
    if (clipboard_test) {
        clip_deadline = wl_event_loop_add_timer(wl_display_get_event_loop(display), clip_close, NULL);
        assert(clip_deadline);
        assert(wl_global_create(display, &wl_data_device_manager_interface, 3, NULL, clip_bind));
    }
    ime_test = argc == 3 && !strcmp(argv[2], "--ime");
    if (ime_test) {
        ime_timer = wl_event_loop_add_timer(wl_display_get_event_loop(display), ime_time, NULL);
        assert(ime_timer);
        assert(wl_global_create(display, &zwp_text_input_manager_v3_interface, 1, NULL, ime_bind));
    }
    fractional_test = argc == 3 && !strcmp(argv[2], "--fractional");
    scale_test = fractional_test || (argc == 3 && !strcmp(argv[2], "--scale"));
    if (fractional_test) {
        assert(wl_global_create(display, &wp_fractional_scale_manager_v1_interface, 1, NULL, bind_fractional));
        assert(wl_global_create(display, &wp_viewporter_interface, 1, NULL, bind_viewporter));
    } else if (scale_test) {
        assert(wl_global_create(display, &wl_output_interface, 4, NULL, scale_bind));
        assert(wl_global_create(display, &wl_output_interface, 4, &scale_test, scale_bind));
    }
    typing_test = argc == 3 && !strcmp(argv[2], "--typing");
    if (typing_test) {
        typing_timer = wl_event_loop_add_timer(wl_display_get_event_loop(display), typing_tick, NULL);
        assert(typing_timer); wl_event_source_timer_update(typing_timer, 20);
    }
    rendering = clipboard_test || ime_test || scale_test || typing_test || host_test || (argc == 3 && !strcmp(argv[2], "--egl"));
    display_test = argc == 3 && (!strcmp(argv[2], "--display-second") || !strcmp(argv[2], "--display-missing"));
    expects_second = display_test && !strcmp(argv[2], "--display-second");
    if (display_test) {
        assert(wl_global_create(display, &wl_output_interface, 4, NULL, scale_bind));
        assert(wl_global_create(display, &wl_output_interface, 4, &display_test, scale_bind));
    }
    if (argc == 2 || rendering || display_test) assert(wl_global_create(display, &xdg_wm_base_interface, 1, NULL, bind_shell));
    if (rendering) assert(wl_display_init_shm(display) == 0);
    if (host_test || clipboard_test || ime_test || scale_test || typing_test) assert(wl_global_create(display, &wl_seat_interface, 8, NULL, bind_seat));
    assert(wl_client_create(display, atoi(argv[1])));
    wl_display_run(display);
    if (clip_deadline) wl_event_source_remove(clip_deadline);
    if (ime_timer) wl_event_source_remove(ime_timer);
    if (typing_timer) wl_event_source_remove(typing_timer);
    wl_display_destroy_clients(display);
    wl_display_destroy(display);
}
