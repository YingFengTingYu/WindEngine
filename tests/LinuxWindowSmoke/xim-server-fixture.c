// Minimal XIM test server. It runs on the test display only, never inside a game.
#include <xcb/xcb.h>
#include <xcb-imdkit/encoding.h>
#include <xcb-imdkit/imdkit.h>
#include <xcb-imdkit/ximproto.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static xcb_connection_t *connection;

static xcb_keysym_t symbol(xcb_keycode_t key) {
    xcb_get_keyboard_mapping_reply_t *map = xcb_get_keyboard_mapping_reply(
        connection, xcb_get_keyboard_mapping(connection, key, 1), NULL);
    xcb_keysym_t result = map && map->keysyms_per_keycode
        ? xcb_get_keyboard_mapping_keysyms(map)[0] : 0;
    free(map);
    return result;
}

static void draw(xcb_im_t *im, xcb_im_input_context_t *ic, const char *text,
                 unsigned first, unsigned length, unsigned caret) {
    size_t bytes = 0;
    char *encoded = xcb_utf8_to_compound_text(text, strlen(text), &bytes);
    if (!encoded) abort();
    xcb_im_preedit_draw_fr_t data = {
        .caret = caret, .chg_first = first, .chg_length = length,
        .status = 2, // string is present, no feedback array
        .length_of_preedit_string = (uint16_t)bytes, .preedit_string = (void *)encoded
    };
    xcb_im_preedit_draw_callback(im, ic, &data);
    free(encoded);
}

static void callback(xcb_im_t *im, xcb_im_client_t *client, xcb_im_input_context_t *ic,
                     const xcb_im_packet_header_fr_t *header, void *frame, void *arg, void *user) {
    (void)client; (void)frame; (void)user;
    if (header->major_opcode == XCB_XIM_CREATE_IC)
        printf("style:%x\n", xcb_im_input_context_get_input_style(ic));
    if (header->major_opcode == XCB_XIM_SET_IC_VALUES &&
        (xcb_im_input_context_get_preedit_attr_mask(ic) & XCB_XIM_XNSpotLocation_MASK)) {
        const xcb_point_t spot = xcb_im_input_context_get_preedit_attr(ic)->spot_location;
        printf("spot:%d:%d\n", spot.x, spot.y);
    }

    if (header->major_opcode != XCB_XIM_FORWARD_EVENT) return;
    xcb_key_press_event_t *event = arg;
    xcb_keysym_t key = symbol(event->detail);
    bool callbacks = xcb_im_input_context_get_input_style(ic) & XCB_IM_PreeditCallbacks;
    if (!callbacks || (key != 'q' && key != 'w' && key != 'e' && key != 'r')) {
        xcb_im_forward_event(im, ic, event);
        return;
    }
    if ((event->response_type & 0x7f) != XCB_KEY_PRESS) return;
    if (key == 'q') {
        xcb_im_preedit_start_callback(im, ic);
        draw(im, ic, "水🌱", 0, 0, 2);
    } else if (key == 'w') {
        draw(im, ic, "界", 1, 1, 2);
    } else if (key == 'e') {
        xcb_im_preedit_caret_fr_t move = { .position = 1, .direction = 10, .style = 1 };
        xcb_im_preedit_caret_callback(im, ic, &move);
    } else {
        xcb_im_preedit_done_callback(im, ic);
        size_t bytes = 0;
        char *encoded = xcb_utf8_to_compound_text("水界", strlen("水界"), &bytes);
        if (!encoded) abort();
        xcb_im_commit_string(im, ic, XCB_XIM_LOOKUP_CHARS, encoded, bytes, 0);
        free(encoded);
    }
}

int main(int argc, char **argv) {
    if (argc != 2) return 2;
    setvbuf(stdout, NULL, _IOLBF, 0);
    int screen_number;
    connection = xcb_connect(NULL, &screen_number);
    if (!connection || xcb_connection_has_error(connection)) return 1;
    xcb_screen_iterator_t it = xcb_setup_roots_iterator(xcb_get_setup(connection));
    while (screen_number-- > 0 && it.rem) xcb_screen_next(&it);
    if (!it.rem) return 1;
    xcb_window_t window = xcb_generate_id(connection);
    xcb_create_window(connection, XCB_COPY_FROM_PARENT, window, it.data->root, 0, 0, 1, 1, 0,
                      XCB_WINDOW_CLASS_INPUT_OUTPUT, it.data->root_visual, 0, NULL);
    xcb_compound_text_init();
    uint32_t style = !strcmp(argv[1], "callbacks") ? XCB_IM_PreeditCallbacks | XCB_IM_StatusNothing
                                                   : XCB_IM_PreeditPosition | XCB_IM_StatusNothing;
    xcb_im_styles_t styles = {1, &style};
    char *supported[] = {"COMPOUND_TEXT"};
    xcb_im_encodings_t encodings = {1, supported};
    xcb_im_t *im = xcb_im_create(connection, 0, window, "windengine_fixture", XCB_IM_ALL_LOCALES,
                                &styles, NULL, NULL, &encodings, 0, callback, NULL);
    if (!im) return 1;
    xcb_im_set_use_sync_mode(im, false);
    xcb_im_set_use_sync_event(im, false);
    if (!xcb_im_open_im(im)) return 1;
    xcb_flush(connection);
    puts("ready");
    xcb_generic_event_t *event;
    while ((event = xcb_wait_for_event(connection))) {
        xcb_im_filter_event(im, event);
        xcb_flush(connection);
        free(event);
    }
    xcb_im_close_im(im);
    xcb_im_destroy(im);
    xcb_disconnect(connection);
    return 0;
}
