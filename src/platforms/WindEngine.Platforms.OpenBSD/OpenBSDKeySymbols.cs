using WindEngine.Input;
namespace WindEngine.Platforms.OpenBSD;

// X11 and XKB expose the same keysym namespace. The platform event sources stay separate.
internal static class OpenBSDKeySymbols
{
    internal static bool IsKeypad(nuint symbol) => symbol is >= 0xFF80 and <= 0xFFBD;

    internal static KeyCode Map(nuint symbol)
    {
        if (symbol is >= (nuint)'a' and <= (nuint)'z') return (KeyCode)(symbol - 32);
        if (symbol is >= (nuint)'A' and <= (nuint)'Z' or >= (nuint)'0' and <= (nuint)'9') return (KeyCode)symbol;
        if (symbol is >= 0xFFBE and <= 0xFFD5) return (KeyCode)((int)KeyCode.F1 + (int)(symbol - 0xFFBE));
        if (symbol is >= 0xFFB0 and <= 0xFFB9) return (KeyCode)((int)KeyCode.Numpad0 + (int)(symbol - 0xFFB0));
        return symbol switch
        {
            0xFF08 => KeyCode.Back, 0xFF09 or 0xFE20 => KeyCode.Tab, 0xFF0D or 0xFF8D => KeyCode.Return,
            0xFF1B => KeyCode.Escape, 0x20 => KeyCode.Space, 0xFFFF or 0xFF9F => KeyCode.Delete,
            0xFF63 or 0xFF9E => KeyCode.Insert,
            0xFF50 or 0xFF95 => KeyCode.Home, 0xFF57 or 0xFF9C => KeyCode.End,
            0xFF51 or 0xFF96 => KeyCode.Left, 0xFF52 or 0xFF97 => KeyCode.Up,
            0xFF53 or 0xFF98 => KeyCode.Right, 0xFF54 or 0xFF99 => KeyCode.Down,
            0xFF55 or 0xFF9A => KeyCode.Prior, 0xFF56 or 0xFF9B => KeyCode.Next,
            0xFFE1 or 0xFFE2 => KeyCode.Shift, 0xFFE3 or 0xFFE4 => KeyCode.Control,
            0xFFE9 or 0xFFEA => KeyCode.Menu, 0xFFE5 => KeyCode.Capital,
            0xFF7F => KeyCode.Numlock, 0xFF14 => KeyCode.Scroll, 0xFF13 => KeyCode.Pause,
            0xFFEB => KeyCode.Lwin, 0xFFEC => KeyCode.Rwin,
            0xFFAA => KeyCode.Multiply, 0xFFAB => KeyCode.Add, 0xFFAD => KeyCode.Subtract,
            0xFFAE => KeyCode.Decimal, 0xFFAF => KeyCode.Divide,
            _ => KeyCode.Unknown
        };
    }
}
