#include "host.h"
#include "mono-host.h"
#include "joystick.h"
#include "microphone.h"

#include <Alert.h>
#include <Application.h>
#include <Bitmap.h>
#include <Clipboard.h>
#include <Cursor.h>
#include <Entry.h>
#include <FilePanel.h>
#include <FindDirectory.h>
#include <GLView.h>
#include <Input.h>
#include <InterfaceDefs.h>
#include <Message.h>
#include <Notification.h>
#include <Path.h>
#include <Roster.h>
#include <Screen.h>
#include <SoundPlayer.h>
#include <Window.h>
#include <GL/gl.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <cctype>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <dlfcn.h>
#include <fstream>
#include <memory>
#include <mutex>
#include <new>
#include <string>
#include <thread>

namespace {
constexpr uint32 kResize = 'weRS', kFullscreen = 'weFS', kImeSync = 'weIM';
constexpr int kClose = 1, kActive = 2, kFull = 4, kHidden = 8;
static_assert(sizeof(wind_event) == 96);
static_assert(sizeof(wind_haiku_v1) == 8 + 26 * sizeof(void*));

std::mutex eventLock;
std::array<wind_event, 1024> input;
std::array<std::string, input.size()> inputText;
std::string eventText;
struct ImeState {
    int32 generation{0};
    int32 x{0}, y{0}, height{1};
};
std::mutex imeLock;
ImeState imeState;

ImeState get_ime_state()
{
    std::lock_guard<std::mutex> lock(imeLock);
    return imeState;
}
size_t readIndex = 0, eventCount = 0;
std::atomic<int32_t> clientWidth{1}, clientHeight{1}, displayWidth{1}, displayHeight{1};
std::atomic<int32_t> state{kHidden};
void* glLibrary = nullptr;

void queue(wind_event event, std::string text = {})
{
    std::lock_guard<std::mutex> lock(eventLock);
    if (eventCount == input.size()) {
        // Never lose a release and leave a button stuck after an overrun.
        readIndex = 0;
        eventCount = 1;
        input[0] = {5};
        for (auto& discarded : inputText) discarded = {};
    }
    size_t slot = (readIndex + eventCount) % input.size();
    input[slot] = event;
    inputText[slot] = std::move(text);
    ++eventCount;
}

int32_t poll(wind_event* event)
{
    std::lock_guard<std::mutex> lock(eventLock);
    if (eventCount == 0) return 0;
    *event = input[readIndex];
    eventText = std::move(inputText[readIndex]);
    readIndex = (readIndex + 1) % input.size();
    --eventCount;
    return 1;
}

int32_t read_ime(char* bytes, int32_t capacity)
{
    // The managed poller reads this immediately after poll(), on the same thread.
    std::lock_guard<std::mutex> lock(eventLock);
    int32 size = static_cast<int32>(eventText.size());
    if (bytes && capacity >= size && size > 0) std::memcpy(bytes, eventText.data(), size);
    return size;
}

int32_t status(int32_t* width, int32_t* height, int32_t* screenWidth, int32_t* screenHeight)
{
    *width = clientWidth.load();
    *height = clientHeight.load();
    *screenWidth = displayWidth.load();
    *screenHeight = displayHeight.load();
    return state.load();
}

int logical_key(const BMessage& message)
{
    int32 character = 0, scan = 0;
    message.FindInt32("raw_char", &character);
    message.FindInt32("key", &scan);
    // Haiku's raw (unshifted) key value follows the system layout, unlike committed bytes.
    if (character >= 'a' && character <= 'z') return character - 'a' + 'A';
    if (character >= 'A' && character <= 'Z') return character;
    if (character >= '0' && character <= '9') return character;
    if (scan >= 2 && scan <= 13) return 112 + scan - 2; // physical F1..F12
    switch (character) {
        case B_BACKSPACE: return 8;
        case B_TAB: return 9;
        case B_ENTER: return 13;
        case B_ESCAPE: return 27;
        case ' ': return 32;
        case B_PAGE_UP: return 33;
        case B_PAGE_DOWN: return 34;
        case B_END: return 35;
        case B_HOME: return 36;
        case B_LEFT_ARROW: return 37;
        case B_UP_ARROW: return 38;
        case B_RIGHT_ARROW: return 39;
        case B_DOWN_ARROW: return 40;
        case B_INSERT: return 45;
        case B_DELETE: return 46;
        case ';': return 186;
        case '=': return 187;
        case ',': return 188;
        case '-': return 189;
        case '.': return 190;
        case '/': return 191;
        case '`': return 192;
        case '[': return 219;
        case '\\': return 220;
        case ']': return 221;
        case '\'': return 222;
        default: return 0;
    }
}

class GameView final : public BGLView {
public:
    explicit GameView(BRect rect)
        : BGLView(rect, "WindEngine GL", B_FOLLOW_ALL, B_WILL_DRAW | B_FRAME_EVENTS,
            BGL_RGB | BGL_ALPHA | BGL_DEPTH | BGL_STENCIL | BGL_DOUBLE) {}

    void MouseDown(BPoint point) override
    {
        SetMouseEventMask(B_POINTER_EVENTS, B_LOCK_WINDOW_FOCUS);
        SavePointer(point);
    }
    void MouseUp(BPoint point) override { SavePointer(point); }
    void MouseMoved(BPoint point, uint32, const BMessage*) override { SavePointer(point); }

    void KeyDown(const char* bytes, int32 count) override { Key(true, bytes, count); }
    void KeyUp(const char* bytes, int32 count) override { Key(false, bytes, count); }

    void MessageReceived(BMessage* message) override
    {
        if (message->what != B_INPUT_METHOD_EVENT) {
            BGLView::MessageReceived(message);
            return;
        }
        ImeState target = get_ime_state();
        int32 opcode = message->GetInt32("be:opcode", -1);
        if (opcode == B_INPUT_METHOD_STARTED) {
            CancelIme();
            BMessenger received;
            if (message->FindMessenger("be:reply_to", &received) != B_OK) return;
            method = received;
            imeGeneration = target.generation;
            if (!imeGeneration) CancelIme();
            return;
        }
        if (imeGeneration == 0) return;
        if (imeGeneration != target.generation) { CancelIme(); return; }
        switch (opcode) {
            case B_INPUT_METHOD_CHANGED: {
                const char* text = message->GetString("be:string", "");
                size_t size = std::strlen(text);
                // Report a clear rather than produce invalid partial text if the add-on floods us.
                if (size > 16384) { CancelIme(); break; }
                bool confirmed = message->GetBool("be:confirmed", false);
                wind_event event = {confirmed ? 7 : 6, imeGeneration};
                event.buttons = message->GetInt32("be:selection", 0);
                event.count = event.buttons;
                message->FindInt32("be:selection", 1, &event.count);
                queue(event, std::string(text, size));
                preeditCharacters = 0;
                if (!confirmed)
                    for (size_t i = 0; i < size; ++i)
                        if ((static_cast<uint8_t>(text[i]) & 0xc0) != 0x80) ++preeditCharacters;
                break;
            }
            case B_INPUT_METHOD_LOCATION_REQUEST: {
                BMessage reply(B_INPUT_METHOD_EVENT);
                reply.AddInt32("be:opcode", B_INPUT_METHOD_LOCATION_REQUEST);
                BPoint cursor = ConvertToScreen(BPoint(target.x, target.y));
                // The renderer owns exact glyph positions. Give the candidate UI the game caret anchor.
                for (int32 i = 0; i < std::max(1, preeditCharacters); ++i) {
                    if (reply.AddPoint("be:location_reply", cursor) != B_OK
                        || reply.AddFloat("be:height_reply", std::max(1, target.height)) != B_OK) break;
                }
                method.SendMessage(&reply, static_cast<BHandler*>(nullptr), 0);
                break;
            }
            case B_INPUT_METHOD_STOPPED:
                ClearIme();
                break;
        }
    }

    void SyncIme()
    {
        const int32 generation = get_ime_state().generation;
        if (imeGeneration && imeGeneration != generation) CancelIme();
        // Haiku only sends inline input-method messages to views with this flag.
        const uint32 flags = Flags();
        const uint32 updated = generation ? flags | B_INPUT_METHOD_AWARE : flags & ~B_INPUT_METHOD_AWARE;
        if (updated != flags) SetFlags(updated);
    }

    void CancelIme()
    {
        if (method.IsValid()) {
            BMessage stop(B_INPUT_METHOD_EVENT);
            stop.AddInt32("be:opcode", B_INPUT_METHOD_STOPPED);
            method.SendMessage(&stop, static_cast<BHandler*>(nullptr), 0);
        }
        ClearIme();
    }

private:
    void ClearIme()
    {
        if (imeGeneration) queue({8, imeGeneration});
        imeGeneration = preeditCharacters = 0;
        method = BMessenger();
    }
    BMessenger method;
    int32 imeGeneration = 0, preeditCharacters = 0;


private:
    void SavePointer(BPoint point)
    {
        int32 buttons;
        if (Window()->CurrentMessage()->FindInt32("buttons", &buttons) == B_OK) lastButtons = buttons;
        // Haiku uses button bits 1=primary, 2=secondary, 4=tertiary.
        queue({3, 0, lastButtons, 0, point.x, point.y});
    }
    void Key(bool down, const char* bytes, int32 count)
    {
        const BMessage& message = *Window()->CurrentMessage();
        int32 mods = 0;
        message.FindInt32("modifiers", &mods);
        wind_event event = {down ? 1 : 2, logical_key(message)};
        if (down && !imeGeneration && count > 0 && count <= static_cast<int32>(sizeof(event.utf8))
            && !(mods & (B_COMMAND_KEY | B_CONTROL_KEY))) {
            std::memcpy(event.utf8, bytes, count);
            event.count = count;
        }
        queue(event);
    }
    int32 lastButtons = 0;
};

class GameWindow final : public BWindow {
public:
    GameWindow(const char* title, int32_t width, int32_t height)
        : BWindow(BRect(80, 80, 80 + width - 1, 80 + height - 1), title, B_TITLED_WINDOW, 0)
    {
        view = new GameView(Bounds());
        AddChild(view);
        view->MakeFocus(true);
        SetSizeLimits(63, 16383, 63, 16383);
        UpdateGeometry();
    }

    bool QuitRequested() override
    {
        state.fetch_or(kClose);
        return false; // Keep GL alive until the managed worker has disposed the game.
    }
    void WindowActivated(bool active) override
    {
        if (active) state.fetch_or(kActive);
        else {
            state.fetch_and(~kActive);
            view->CancelIme();
            queue({5});
            lastModifiers = 0;
        }
        BWindow::WindowActivated(active);
    }
    void Minimize(bool minimize) override
    {
        if (minimize) state.fetch_or(kHidden);
        else state.fetch_and(~kHidden);
        BWindow::Minimize(minimize);
    }
    void FrameResized(float width, float height) override
    {
        UpdateGeometry();
        BWindow::FrameResized(width, height);
    }
    void ScreenChanged(BRect frame, color_space mode) override
    {
        UpdateGeometry();
        BWindow::ScreenChanged(frame, mode);
    }
    void DispatchMessage(BMessage* message, BHandler* target) override
    {
        switch (message->what) {
            case B_MOUSE_WHEEL_CHANGED: {
                wind_event event = {4};
                message->FindFloat("be:wheel_delta_y", &event.vertical);
                message->FindFloat("be:wheel_delta_x", &event.horizontal);
                event.vertical = -event.vertical;
                event.horizontal = -event.horizontal;
                queue(event);
                return;
            }
            case B_MODIFIERS_CHANGED: {
                int32 modifiers = 0;
                if (message->FindInt32("modifiers", &modifiers) == B_OK) {
                    TrackModifiers(modifiers);
                }
                break;
            }
            case B_UNMAPPED_KEY_DOWN:
            case B_UNMAPPED_KEY_UP:
                queue({message->what == B_UNMAPPED_KEY_DOWN ? 1 : 2, logical_key(*message)});
                break;
        }
        BWindow::DispatchMessage(message, target);
    }

    void MessageReceived(BMessage* message) override
    {
        if (message->what == kResize) {
            ResizeTo(message->GetInt32("width", 1) - 1, message->GetInt32("height", 1) - 1);
        } else if (message->what == kFullscreen) {
            SetFullscreen(message->GetBool("enabled", false));
        } else if (message->what == kImeSync) {
            view->SyncIme();
        } else BWindow::MessageReceived(message);
    }
    GameView* view;

private:
    void TrackModifiers(int32 modifiers)
    {
        auto edge = [=](int32 mask, int key) {
            if (!!(lastModifiers & mask) != !!(modifiers & mask))
                queue({(modifiers & mask) ? 1 : 2, key});
        };
        edge(B_SHIFT_KEY, 16);
        edge(B_CONTROL_KEY | B_COMMAND_KEY, 17); // Engine shortcuts accept Haiku's Command key.
        edge(B_OPTION_KEY, 18);
        lastModifiers = modifiers;
    }
    void UpdateGeometry()
    {
        BRect bounds = Bounds();
        BScreen screen(this);
        BRect display = screen.IsValid() ? screen.Frame() : bounds;
        clientWidth.store(bounds.IntegerWidth() + 1);
        clientHeight.store(bounds.IntegerHeight() + 1);
        displayWidth.store(display.IntegerWidth() + 1);
        displayHeight.store(display.IntegerHeight() + 1);
    }
    void SetFullscreen(bool enabled)
    {
        if (enabled == !!(state.load() & kFull)) return;
        if (enabled) {
            BScreen screen(this);
            if (!screen.IsValid()) return;
            restore = Frame();
            BRect frame = screen.Frame();
            SetLook(B_NO_BORDER_WINDOW_LOOK);
            MoveTo(frame.LeftTop());
            ResizeTo(frame.Width(), frame.Height());
            state.fetch_or(kFull);
        } else {
            SetLook(B_TITLED_WINDOW_LOOK);
            MoveTo(restore.LeftTop());
            ResizeTo(restore.Width(), restore.Height());
            state.fetch_and(~kFull);
        }
    }
    BRect restore;
    int32 lastModifiers = 0;
};

GameWindow* game = nullptr;

int32_t open_window(const char* title, int32_t width, int32_t height)
{
    if (game || width < 1 || height < 1 || width > 16384 || height > 16384) return -1;
    game = new (std::nothrow) GameWindow(title, width, height);
    if (!game) return -1;
    state.fetch_and(~kHidden);
    game->Show();
    game->Activate(true);
    return 0;
}
void* native_window() { return game; }
int32_t lock_gl()
{
    // App Server drawing/resize callbacks acquire the window looper before the BGLView.
    // SwapBuffers can acquire the looper internally, so take the same lock order here.
    if (!game->Lock()) return -1;
    game->view->LockGL();
    static bool validated = false;
    if (validated) return 0;
    const auto* version = reinterpret_cast<const char*>(glGetString(GL_VERSION));
    int major = 0, minor = 0;
    if (version && std::sscanf(version, "%d.%d", &major, &minor) == 2
        && (major > 1 || (major == 1 && minor >= 1))) {
        validated = true;
        return 0;
    }
    std::fprintf(stderr, "WindEngine requires desktop OpenGL 1.1+; Haiku provided %s.\n",
        version ? version : "(no context)");
    game->view->UnlockGL();
    game->Unlock();
    return -1;
}
void unlock_gl()
{
    game->view->UnlockGL();
    game->Unlock();
}
void swap() { game->view->SwapBuffers(); }
int32_t has_retrace()
{
    if (!game) return 0;
    BScreen screen(game);
    if (!screen.IsValid()) return 0;
    status_t result = screen.WaitForRetrace(0);
    return result == B_OK || result == B_WOULD_BLOCK || result == B_TIMED_OUT;
}
void swap_synced()
{
    // The renderer's SwapBuffers(true) may wait indefinitely if a display disappears.
    BScreen screen(game);
    if (screen.IsValid()) screen.WaitForRetrace(25000);
    swap();
}

void* gl_proc(const char* name)
{
    // Haiku's libGL exports the GL dispatch stubs; it does not provide GLX/EGL.
    return dlsym(glLibrary, name);
}

void resize_window(int32_t width, int32_t height)
{
    if (width < 1 || height < 1 || width > 16384 || height > 16384 || (state.load() & kFull)) return;
    BMessage request(kResize);
    request.AddInt32("width", width);
    request.AddInt32("height", height);
    game->PostMessage(&request);
}
void fullscreen_window(int32_t enabled)
{
    BMessage request(kFullscreen);
    request.AddBool("enabled", enabled != 0);
    game->PostMessage(&request);
}
void set_ime(int32_t generation, int32_t x, int32_t y, int32_t height, int32_t reset)
{
    {
        std::lock_guard<std::mutex> lock(imeLock);
        imeState = {generation, x, y, std::clamp<int32>(height, 1, 16383)};
    }
    if (reset && game) game->PostMessage(kImeSync);
}

std::unique_ptr<BCursor> customCursor;

void set_cursor(int32_t kind)
{
    BCursor cursor(kind == 1 ? B_CURSOR_ID_FOLLOW_LINK : kind == 2 ? B_CURSOR_ID_I_BEAM : B_CURSOR_ID_SYSTEM_DEFAULT);
    be_app->SetCursor(&cursor, true);
    customCursor.reset();
}

int32_t set_custom_cursor(const uint8_t* rgba, int32_t width, int32_t height, int32_t x, int32_t y)
{
    if (!be_app || !rgba || width < 1 || height < 1 || width > 256 || height > 256
        || x < 0 || y < 0 || x >= width || y >= height) return 0;
    BBitmap bitmap(BRect(0, 0, width - 1, height - 1), B_RGBA32);
    if (bitmap.InitCheck() != B_OK) return 0;
    auto bits = static_cast<uint8_t*>(bitmap.Bits());
    // Haiku's B_RGBA32 has byte order B,G,R,A regardless of the engine's RGBA source.
    for (int row = 0; row < height; ++row) {
        uint8_t* dst = bits + row * bitmap.BytesPerRow();
        for (int column = 0; column < width; ++column, rgba += 4, dst += 4) {
            dst[0] = rgba[2]; dst[1] = rgba[1]; dst[2] = rgba[0]; dst[3] = rgba[3];
        }
    }
    std::unique_ptr<BCursor> cursor(new (std::nothrow) BCursor(&bitmap, BPoint(x, y)));
    if (!cursor || cursor->InitCheck() != B_OK) return 0;
    be_app->SetCursor(cursor.get(), true);
    customCursor = std::move(cursor);
    return 1;
}

int32_t read_clipboard(char* destination, int32_t capacity)
{
    if (!be_clipboard->Lock()) return -1;
    const void* data = nullptr;
    ssize_t bytes = 0;
    BMessage* message = be_clipboard->Data();
    if (message && message->FindData("text/plain", B_MIME_TYPE, &data, &bytes) == B_OK && bytes <= INT32_MAX) {
        if (bytes > 0 && static_cast<const char*>(data)[bytes - 1] == '\0') --bytes;
        if (destination && bytes <= capacity && bytes > 0) std::memcpy(destination, data, bytes);
    } else bytes = 0;
    be_clipboard->Unlock();
    return static_cast<int32_t>(bytes);
}
int32_t write_clipboard(const char* source, int32_t bytes)
{
    if (!be_clipboard->Lock()) return -1;
    status_t result = be_clipboard->Clear();
    BMessage* data = be_clipboard->Data();
    if (result == B_OK && data && bytes > 0) result = data->AddData("text/plain", B_MIME_TYPE, source, bytes);
    if (result == B_OK) result = be_clipboard->Commit();
    be_clipboard->Unlock();
    return result;
}

constexpr size_t ringSize = 480 * 2 * 4; // 40 ms at 48 kHz stereo, measured in samples.
std::array<int16_t, ringSize> samples;
std::mutex sampleLock;
size_t sampleHead = 0, sampleCount = 0;
BSoundPlayer* sound = nullptr;

void consume_audio(void*, void* destination, size_t bytes, const media_raw_audio_format&)
{
    std::memset(destination, 0, bytes);
    std::unique_lock<std::mutex> lock(sampleLock, std::try_to_lock);
    if (!lock) return; // Never make the Media Kit callback wait on managed code.
    size_t count = std::min(bytes / sizeof(int16_t), sampleCount);
    auto* output = static_cast<int16_t*>(destination);
    for (size_t i = 0; i < count; ++i) output[i] = samples[(sampleHead + i) % ringSize];
    sampleHead = (sampleHead + count) % ringSize;
    sampleCount -= count;
}

int32_t audio(int32_t operation, int16_t* source, int32_t count)
{
    switch (operation) {
        case 0: {
            if (sound) return 0;
            sampleHead = sampleCount = 0;
            media_raw_audio_format format = media_raw_audio_format::wildcard;
            format.frame_rate = 48000;
            format.channel_count = 2;
            format.format = media_raw_audio_format::B_AUDIO_SHORT;
            format.byte_order = B_MEDIA_HOST_ENDIAN;
            format.buffer_size = 480 * 2 * sizeof(int16_t);
            sound = new (std::nothrow) BSoundPlayer(&format, "WindEngine", consume_audio);
            if (!sound) return -1;
            if (sound->InitCheck() != B_OK || sound->Start() != B_OK) {
                delete sound;
                sound = nullptr;
                return -1;
            }
            sound->SetHasData(true);
            return 0;
        }
        case 1: {
            if (!sound || count < 0 || count % 2 != 0) return -1;
            std::lock_guard<std::mutex> lock(sampleLock);
            size_t written = std::min(static_cast<size_t>(count), ringSize - sampleCount);
            for (size_t i = 0; i < written; ++i) samples[(sampleHead + sampleCount + i) % ringSize] = source[i];
            sampleCount += written;
            return static_cast<int32_t>(written);
        }
        case 2:
            if (sound) {
                sound->SetHasData(false);
                sound->Stop(true, false);
                delete sound;
                sound = nullptr;
            }
            return 0;
        default: return -1;
    }
}

int32_t directory(int32_t kind, char* destination, int32_t capacity)
{
    BPath path;
    if (find_directory(kind == 0 ? B_USER_SETTINGS_DIRECTORY : B_USER_CACHE_DIRECTORY, &path, true) != B_OK)
        return -1;
    size_t length = std::strlen(path.Path());
    if (length > static_cast<size_t>(capacity)) return -1;
    std::memcpy(destination, path.Path(), length);
    return static_cast<int32_t>(length);
}

constexpr uint32 kPanelStart = 'wePS', kPanelResult = 'wePR', kError = 'weER';
std::mutex panelLock;
int32 activePanelId = 0, nextPanelId = 0;
int32 panelResult = 0; // 0 pending, -1 cancel, -2 failure; positive = path size
std::string panelPath;

void finish_panel(int32 id, int32 result, const char* path = nullptr)
{
    std::lock_guard<std::mutex> lock(panelLock);
    if (activePanelId != id || panelResult != 0) return;
    if (path && *path) {
        panelPath.assign(path);
        panelResult = static_cast<int32>(panelPath.size());
    } else panelResult = result;
}

int32 begin_file_panel(int32 save, const char* name)
{
    if (!be_app || (state.load() & kClose)) return 0;
    int32 id;
    {
        std::lock_guard<std::mutex> lock(panelLock);
        if (activePanelId != 0) return 0;
        if (nextPanelId == INT32_MAX) nextPanelId = 0;
        activePanelId = id = ++nextPanelId;
        panelResult = 0;
        panelPath.clear();
    }
    BMessage message(kPanelStart);
    if (message.AddInt32("id", id) == B_OK && message.AddBool("save", save != 0) == B_OK
        && (!name || message.AddString("name", name) == B_OK) && be_app->PostMessage(&message) == B_OK)
        return id;
    std::lock_guard<std::mutex> lock(panelLock);
    activePanelId = 0;
    return 0;
}

int32 read_file_panel(int32 id, char* bytes, int32 capacity)
{
    std::lock_guard<std::mutex> lock(panelLock);
    if (id != activePanelId) return -2;
    if (panelResult == 0) return 0;
    if (panelResult > 0) {
        if (!bytes || capacity < panelResult) return panelResult;
        std::memcpy(bytes, panelPath.data(), panelPath.size());
    }
    activePanelId = 0;
    return panelResult;
}

int32 desktop_action(int32 action, const char* title, const char* body)
{
    if (!be_app || !title) return 0;
    if (action == 0) {
        const char* type = std::strncmp(title, "https:", 6) == 0
            ? "application/x-vnd.Be.URL.https" : "application/x-vnd.Be.URL.http";
        const char* args[] = {title};
        status_t result = be_roster->Launch(type, 1, args);
        return result == B_OK || result == B_ALREADY_RUNNING;
    }
    BMessage message(kError);
    return body && message.AddString("title", title) == B_OK && message.AddString("body", body) == B_OK
        && be_app->PostMessage(&message) == B_OK;
}

int32 notify(const char* group, const char* id, const char* title, const char* body)
{
    if (state.load() & kClose) return 0;
    if (!group) return BMessenger("application/x-vnd.Haiku-notification_server").IsValid();
    if (!id || !title || !body) return 0;
    BNotification message(B_INFORMATION_NOTIFICATION);
    message.SetGroup(group);
    message.SetMessageID(id);
    message.SetTitle(title);
    message.SetContent(body);
    return message.Send() == B_OK;
}

const wind_haiku_v1 services = {1, sizeof(wind_haiku_v1), open_window, poll, status,
    lock_gl, unlock_gl, swap, gl_proc, resize_window, fullscreen_window,
    read_clipboard, write_clipboard, set_cursor, native_window, audio, directory,
    begin_file_panel, read_file_panel, desktop_action, notify, haiku_read_joysticks, microphone, set_custom_cursor, set_ime, read_ime, has_retrace, swap_synced};

using fxr_context = void*;
using initialize = int32_t (*)(const char*, const void*, fxr_context*);
using get_delegate = int32_t (*)(fxr_context, int32_t, void**);
using close_fxr = int32_t (*)(fxr_context);
using load_assembly = int32_t (*)(const char*, const char*, const char*, const char*, void*, void**);
using run_game = int32_t (*)(const wind_haiku_v1*);

run_game load_game(char** argv)
{
    // hostfxr 5+ supports UnmanagedCallersOnly via sentinel -1.
    void* fxr = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
    if (!fxr) { std::fprintf(stderr, "Cannot open .NET hostfxr: %s\n", dlerror()); return nullptr; }
    auto init = reinterpret_cast<initialize>(dlsym(fxr, "hostfxr_initialize_for_runtime_config"));
    auto get = reinterpret_cast<get_delegate>(dlsym(fxr, "hostfxr_get_runtime_delegate"));
    auto close = reinterpret_cast<close_fxr>(dlsym(fxr, "hostfxr_close"));
    if (!init || !get || !close) return nullptr;
    fxr_context context = nullptr;
    int32_t rc = init(argv[2], nullptr, &context);
    if (rc < 0 || !context) {
        std::fprintf(stderr, "Cannot initialize .NET runtime: 0x%08x\n", static_cast<unsigned>(rc));
        return nullptr;
    }
    void* loader = nullptr;
    rc = get(context, 5 /* hdt_load_assembly_and_get_function_pointer */, &loader);
    close(context);
    if (rc < 0 || !loader) {
        std::fprintf(stderr, "Cannot obtain .NET hosting delegate: 0x%08x\n", static_cast<unsigned>(rc));
        return nullptr;
    }
    void* run = nullptr;
    rc = reinterpret_cast<load_assembly>(loader)(argv[3], argv[4], argv[5],
        reinterpret_cast<const char*>(intptr_t{-1}), nullptr, &run);
    if (rc < 0 || !run) std::fprintf(stderr, "Cannot load managed entrypoint: 0x%08x\n", static_cast<unsigned>(rc));
    return reinterpret_cast<run_game>(run);
}

class ImeSmokeReceiver final : public BLooper {
public:
    void MessageReceived(BMessage* message) override
    {
        BPoint spot;
        float height;
        if (message->what == B_INPUT_METHOD_EVENT
            && message->FindPoint("be:location_reply", &spot) == B_OK
            && message->FindFloat("be:height_reply", &height) == B_OK
            && spot.x > 30 && spot.y > 45 && height == 18)
            positioned.store(true);
    }
    std::atomic<bool> positioned{false};
};

bool smoke_input()
{
    constexpr int32 generation = 23;
    set_ime(generation, 30, 45, 18, 1);
    auto receiver = new ImeSmokeReceiver;
    receiver->Run();
    BMessenger sender(game->view);
    BMessage start(B_INPUT_METHOD_EVENT);
    start.AddInt32("be:opcode", B_INPUT_METHOD_STARTED);
    start.AddMessenger("be:reply_to", BMessenger(receiver));
    BMessage preedit(B_INPUT_METHOD_EVENT);
    preedit.AddInt32("be:opcode", B_INPUT_METHOD_CHANGED);
    preedit.AddString("be:string", "A😀中");
    preedit.AddInt32("be:selection", 1);
    preedit.AddInt32("be:selection", 5);
    BMessage location(B_INPUT_METHOD_EVENT);
    location.AddInt32("be:opcode", B_INPUT_METHOD_LOCATION_REQUEST);
    BMessage commit(B_INPUT_METHOD_EVENT);
    commit.AddInt32("be:opcode", B_INPUT_METHOD_CHANGED);
    commit.AddString("be:string", "中");
    commit.AddBool("be:confirmed", true);
    BMessage stop(B_INPUT_METHOD_EVENT);
    stop.AddInt32("be:opcode", B_INPUT_METHOD_STOPPED);
    for (BMessage* msg : {&start, &preedit, &location, &commit, &stop})
        sender.SendMessage(msg, static_cast<BHandler*>(nullptr), 500000);
    bool mark = false, committed = false, stopped = false;
    for (int tries = 0; tries < 400 && !(mark && committed && stopped && receiver->positioned.load()); ++tries) {
        wind_event event{};
        while (poll(&event)) {
            if (event.key != generation) continue;
            char text[16]{};
            int count = read_ime(text, sizeof(text) - 1);
            if (event.kind == 6 && count == 8 && event.buttons == 1 && event.count == 5
                && std::strcmp(text, "A😀中") == 0) mark = true;
            if (event.kind == 7 && count == 3 && std::strcmp(text, "中") == 0) committed = true;
            if (event.kind == 8) stopped = true;
        }
        snooze(10000);
    }
    bool position = receiver->positioned.load();
    if (receiver->Lock()) receiver->Quit();
    set_ime(0, 0, 0, 0, 1);
    uint8_t rgba[] = {255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 255, 0, 0, 0, 0};
    bool cursor = set_custom_cursor(rgba, 2, 2, 1, 0) != 0;
    set_cursor(0);
    wind_joystick joysticks[4]{};
    int32 pads = haiku_read_joysticks(joysticks, 4);
    std::printf("Haiku input smoke: preedit=%d commit=%d stop=%d caret=%d cursor=%d gamepads=%d\n",
        mark, committed, stopped, position, cursor, pads);
    std::printf("Haiku screen retrace available: %d\n", has_retrace());
    int32 rate = microphone(3, nullptr, 0) > 0 ? microphone(0, nullptr, 0) : 0;
    int32 received = 0, peak = 0, readErrors = 0;
    if (rate > 0) {
        int16_t mono[1024]{};
        for (int i = 0; i < 120; ++i) {
            snooze(25000);
            int32 count = microphone(1, mono, 1024);
            if (count < 0) { ++readErrors; continue; }
            received += count;
            for (int32 j = 0; j < count; ++j) peak = std::max(peak, std::abs(static_cast<int32>(mono[j])));
        }
        microphone(2, nullptr, 0);
    }
    std::printf("Haiku microphone smoke: rate=%d frames=%d peak=%d errors=%d\n", rate, received, peak, readErrors);
    return mark && committed && stopped && position && cursor && pads >= 0 && pads <= 4;
}

int smoke(bool includeInput)
{
    if (open_window("WindEngine Haiku native smoke", 640, 360) != 0 || lock_gl() != 0) return 1;
    std::printf("Haiku OpenGL %s (%s)\n", glGetString(GL_VERSION), glGetString(GL_RENDERER));
    glClearColor(0.125f, 0.25f, 0.5f, 1.0f);
    glClear(GL_COLOR_BUFFER_BIT);
    uint8_t pixel[4] = {};
    glReadPixels(20, 20, 1, 1, GL_RGBA, GL_UNSIGNED_BYTE, pixel);
    swap();
    unlock_gl();
    bool pass = pixel[0] >= 30 && pixel[0] <= 34 && pixel[1] >= 62 && pixel[1] <= 66
        && pixel[2] >= 126 && pixel[2] <= 130 && pixel[3] == 255;
    std::printf("Haiku GL readback: %d %d %d %d (%s)\n", pixel[0], pixel[1], pixel[2], pixel[3],
        pass ? "PASS" : "FAIL");
    char data[4096], cache[4096];
    pass = directory(0, data, sizeof(data)) > 0 && directory(1, cache, sizeof(cache)) > 0 && pass;
    if (includeInput) pass = smoke_input() && pass;
    return pass ? 0 : 1;
}

class Launcher final : public BApplication {
public:
    Launcher(const char* signature, char** arguments, bool nativeSmoke, bool monoMode)
        : BApplication(signature), args(arguments), nativeSmoke(nativeSmoke), monoMode(monoMode) {}

    void ReadyToRun() override
    {
        worker = std::thread([this] {
            if (nativeSmoke) result = smoke(args[2] != nullptr);
            else if (monoMode) result = wind_haiku_run_mono(args[2], args[3], &services, args[4]);
            else {
                auto entry = load_game(args);
                result = entry ? entry(&services) : 1;
            }
            done.store(true);
            PostMessage(B_QUIT_REQUESTED);
        });
    }

    void MessageReceived(BMessage* message) override
    {
        switch (message->what) {
            case kPanelStart: {
                int32 id = message->GetInt32("id", 0);
                if (state.load() & kClose) { finish_panel(id, -1); break; }
                delete panel;
                panel = nullptr;
                bool save = message->GetBool("save", false);
                BMessenger receiver(this);
                BMessage result(kPanelResult);
                // Haiku clones this message for both selection and B_CANCEL.
                if (result.AddInt32("wind:request", id) != B_OK) { finish_panel(id, -2); break; }
                panel = new (std::nothrow) BFilePanel(save ? B_SAVE_PANEL : B_OPEN_PANEL, &receiver,
                    nullptr, B_FILE_NODE | B_SYMLINK_NODE, false, &result);
                if (!panel || !panel->Window()) { finish_panel(id, -2); break; }
                if (save) panel->SetSaveText(message->GetString("name", "Untitled"));
                panel->Show();
                break;
            }
            case kPanelResult: {
                int32 id = message->GetInt32("wind:request", 0);
                entry_ref ref;
                BPath path;
                const char* name = nullptr;
                if (message->FindRef("refs", &ref) == B_OK) {
                    BEntry entry(&ref, true);
                    if (entry.IsFile() && entry.GetPath(&path) == B_OK) {
                        finish_panel(id, -2, path.Path());
                        break;
                    }
                } else if (message->FindRef("directory", &ref) == B_OK
                    && message->FindString("name", &name) == B_OK) {
                    BEntry entry(&ref, true);
                    if (entry.IsDirectory() && entry.GetPath(&path) == B_OK && path.Append(name) == B_OK) {
                        finish_panel(id, -2, path.Path());
                        break;
                    }
                }
                finish_panel(id, -2);
                break;
            }
            case B_CANCEL:
                finish_panel(message->GetInt32("wind:request", 0), -1);
                break;
            case kError: {
                auto alert = new (std::nothrow) BAlert(message->GetString("title", "Error"),
                    message->GetString("body", ""), "OK", nullptr, nullptr, B_WIDTH_AS_USUAL, B_STOP_ALERT);
                if (alert) alert->Go(static_cast<BInvoker*>(nullptr));
                break;
            }
            default: BApplication::MessageReceived(message); break;
        }
    }

    bool QuitRequested() override
    {
        state.fetch_or(kClose);
        if (!done.load()) return false;
        worker.join();
        microphone(2, nullptr, 0);
        customCursor.reset();
        delete panel;
        panel = nullptr;
        if (game && game->Lock()) game->Quit();
        game = nullptr;
        return true;
    }
    int result = 1;
private:
    BFilePanel* panel = nullptr;
    char** args;
    bool nativeSmoke;
    bool monoMode;
    std::thread worker;
    std::atomic<bool> done{false};
};
}

int main(int argc, char** argv)
{
    bool nativeSmoke = argc > 1 && std::strcmp(argv[1], "--native-smoke") == 0;
    bool monoMode = argc > 1 && std::strcmp(argv[1], "--mono") == 0;
    if ((nativeSmoke && argc != 2 && !(argc == 3 && std::strcmp(argv[2], "--input") == 0))
        || (monoMode && argc != 4 && argc != 5)
        || (!nativeSmoke && !monoMode && argc != 6)) {
        std::fprintf(stderr, "Usage: %s /absolute/libhostfxr.so /absolute/Game.runtimeconfig.json /absolute/Game.dll 'Type, Game' Method\n", argv[0]);
        std::fprintf(stderr, "   or: %s --mono /absolute/libmonosgen-2.0.so.1 /absolute/Game.Mono.exe [argument]\n", argv[0]);
        std::fprintf(stderr, "   or: %s --native-smoke [--input]\n", argv[0]);
        return 2;
    }
    glLibrary = dlopen("libGL.so", RTLD_NOW | RTLD_LOCAL);
    if (!glLibrary) {
        std::fprintf(stderr, "Cannot open Haiku OpenGL Kit: %s\n", dlerror());
        return 1;
    }
    // Both CLI forms pass the absolute game assembly at argv[3]. Keep older raw builds runnable.
    std::string signature = "application/x-vnd.WindEngine-Smoke";
    if (!nativeSmoke) {
        std::string assembly(argv[3]);
        auto slash = assembly.find_last_of('/');
        std::ifstream metadata(assembly.substr(0, slash + 1) + "haiku/application.info");
        if (metadata) {
            if (!std::getline(metadata, signature) || signature.rfind("application/x-vnd.", 0) != 0 ||
                signature.size() > 127 || signature.find_first_of("\r\t ") != std::string::npos) {
                std::fprintf(stderr, "Invalid Haiku application signature\n");
                return 2;
            }
        } else {
            auto name = assembly.substr(slash + 1, 90);
            for (char& ch : name)
                if (!std::isalnum(static_cast<unsigned char>(ch)) && ch != '.') ch = '-';
            signature = "application/x-vnd." + name;
        }
    }
    Launcher app(signature.c_str(), argv, nativeSmoke, monoMode);
    app.Run();
    return app.result;
}
