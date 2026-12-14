#ifndef WINDENGINE_HAIKU_JOYSTICK_H
#define WINDENGINE_HAIKU_JOYSTICK_H

#include <Joystick.h>
#include <String.h>

#include <algorithm>
#include <array>
#include <cstdint>
#include <cstring>
#include <memory>
#include <new>

// BJoystick exposes raw axes, hats and numbered buttons; it doesn't assign
// SDL controller semantics. Pass raw snapshots to managed, configurable mapping.
struct wind_joystick {
    int32_t id, axis_count, hat_count, button_count;
    uint32_t buttons;
    int16_t axes[64];
    uint8_t hats[32];
    char port[128], name[128];
};
static_assert(sizeof(wind_joystick) == 436);

namespace {
class HaikuJoysticks {
public:
    int32_t Read(wind_joystick* output, int32_t capacity)
    {
        if (!output || capacity <= 0) return 0;
        int32_t count = 0;
        bigtime_t now = system_time();
        if (now >= nextScan) {
            Scan();
            nextScan = now + 1000000;
        }

        for (auto& device : devices) {
            if (!device.stick || count >= capacity) continue;
            status_t result = device.stick->Update();
            if (result == B_OK) {
                if ((device.state.axis_count && device.stick->GetAxisValues(device.state.axes) != B_OK)
                    || (device.state.hat_count && device.stick->GetHatValues(device.state.hats) != B_OK)) {
                    device = {};
                    continue;
                }
                device.state.buttons = device.stick->ButtonValues();
                device.sampled = true;
            } else if (result != B_WOULD_BLOCK && result != B_INTERRUPTED) {
                device = {};
                continue;
            }

            if (device.sampled) output[count++] = device.state;
        }
        return count;
    }

private:
    struct Device {
        std::unique_ptr<BJoystick> stick;
        wind_joystick state{};
        bool sampled = false;
    };

    bool HasPort(const char* port) const
    {
        for (const auto& d : devices)
            if (d.stick && std::strcmp(d.state.port, port) == 0) return true;
        return false;
    }

    void Scan()
    {
        if (inventory.RescanDevices() != B_OK) return;
        const int32_t ports = inventory.CountDevices();
        if (ports < 0) return;
        // A port can disappear before its current read fails. Don't allow a stale
        // descriptor to keep a slot occupied after the OS no longer lists it.
        for (auto& d : devices) {
            if (!d.stick) continue;
            bool present = false;
            for (int32_t i = 0; i < ports; i++) {
                char port[sizeof(wind_joystick::port)]{};
                if (inventory.GetDeviceName(i, port, sizeof(port)) == B_OK
                    && std::strcmp(d.state.port, port) == 0) {
                    present = true;
                    break;
                }
            }
            if (!present) d = {};
        }
        for (int32_t i = 0; i < ports; i++) {
            auto vacant = std::find_if(devices.begin(), devices.end(),
                [](const Device& d) { return !d.stick; });
            if (vacant == devices.end()) break;
            char port[sizeof(wind_joystick::port)]{};
            if (inventory.GetDeviceName(i, port, sizeof(port)) != B_OK || !port[0] || HasPort(port))
                continue;
            auto joystick = std::unique_ptr<BJoystick>(new (std::nothrow) BJoystick);
            if (!joystick || joystick->Open(port) < B_OK) continue;
            joystick->EnableCalibration();
            wind_joystick state{};
            state.axis_count = joystick->CountAxes();
            state.hat_count = joystick->CountHats();
            state.button_count = std::min<int32_t>(joystick->CountButtons(), 32);
            // Native reads write the entire axis/hat arrays. Reject any device
            // exceeding the memory supplied rather than handing it a short array.
            if (state.axis_count < 0 || state.axis_count > static_cast<int32_t>(std::size(state.axes))
                || state.hat_count < 0 || state.hat_count > static_cast<int32_t>(std::size(state.hats))
                || state.button_count < 0 || joystick->CountSticks() < 1)
                continue;
            state.id = nextId;
            // Overflow would require billions of successful USB opens in one
            // process. Clamp allocation by rejecting later devices in that case.
            if (nextId == INT32_MAX) break;
            ++nextId;
            BString label;
            joystick->GetControllerName(&label);
            strlcpy(state.port, port, sizeof(state.port));
            strlcpy(state.name, label.Length() > 0 ? label.String() : port, sizeof(state.name));
            vacant->state = state;
            vacant->stick = std::move(joystick);
        }
    }

    static constexpr size_t kPlayerLimit = 4;
    BJoystick inventory;
    std::array<Device, kPlayerLimit> devices{};
    bigtime_t nextScan = 0;
    int32_t nextId = 1;
};

int32_t haiku_read_joysticks(wind_joystick* output, int32_t capacity)
{
    // This ABI function is polled only on the managed game thread.
    static HaikuJoysticks joysticks;
    return joysticks.Read(output, capacity);
}
} // namespace
#endif
