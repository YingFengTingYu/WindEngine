using OpenOrbis;
using WindEngine.Input;

namespace WindEngine.Platforms.PS4.Homebrew;

/// <summary>Each controller owns its two hardware contacts. Retain IDs across order changes.</summary>
internal sealed class PS4Touchpad(int width, int height)
{
    private const int PerPort = Pad.ORBIS_PAD_MAX_TOUCH_NUM;
    private readonly record struct Contact(int Id, InputPoint Position);
    private readonly Contact?[] contacts = new Contact?[InputGamePadFrame.Capacity * PerPort];
    internal List<InputTouch> Events { get; } = new(InputGamePadFrame.Capacity * PerPort * 2);

    internal void BeginFrame() => Events.Clear();

    internal void Reset()
    {
        Events.Clear();
        Array.Clear(contacts);
    }

    internal void Cancel(int slot)
    {
        for (int i = 0; i < PerPort; ++i) Release(slot * PerPort + i, InputTouchState.Invalid);
    }

    private void Release(int index, InputTouchState state)
    {
        if (contacts[index] is not Contact last) return;
        Events.Add(new(last.Id, last.Position, last.Position, true, state));
        contacts[index] = null;
    }

    internal void Update(int slot, in OrbisPadTouchData data, int panelWidth, int panelHeight)
    {
        int count = data.fingers;
        if (count > PerPort || panelWidth < 1 || panelHeight < 1 ||
            (count == 2 && data.touch[0].finger == data.touch[1].finger))
        {
            Cancel(slot);
            return;
        }
        int start = slot * PerPort;
        int prefix = slot << 8;
        for (int i = start; i < start + PerPort; ++i)
        {
            if (contacts[i] is not Contact last) continue;
            bool present = false;
            for (int j = 0; j < count; ++j)
                if (last.Id == (prefix | data.touch[j].finger)) present = true;
            if (!present) Release(i, InputTouchState.Released);
        }
        for (int j = 0; j < count; ++j)
        {
            var point = data.touch[j];
            int id = prefix | point.finger;
            var position = new InputPoint(Scale(point.x, panelWidth, width), Scale(point.y, panelHeight, height));
            int index = start;
            if (contacts[start + 1]?.Id == id || contacts[start] is Contact first && first.Id != id) index++;
            if (contacts[index] is Contact old)
            {
                if (old.Position != position)
                    Events.Add(new(id, position, old.Position, true, InputTouchState.Moved));
            }
            else Events.Add(new(id, position, default, false, InputTouchState.Pressed));
            contacts[index] = new(id, position);
        }

        static float Scale(int value, int source, int output) =>
            Math.Min(output - 1, value * (float)output / source);
    }
}
