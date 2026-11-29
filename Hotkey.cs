namespace Cropodile;

// A key with modifiers, e.g. Shift+Alt+S. Stored in the config as text ("Shift+Alt+S", "Ctrl+PrintScreen"); empty = off.
readonly record struct Hotkey(Keys Key, bool Ctrl, bool Shift, bool Alt, bool Win)
{
    public static readonly Hotkey None = default;
    public bool IsNone => Key == Keys.None;

    public uint Modifiers => (Ctrl ? Native.MOD_CONTROL : 0) | (Shift ? Native.MOD_SHIFT : 0) | (Alt ? Native.MOD_ALT : 0) | (Win ? Native.MOD_WIN : 0);

    public override string ToString()
    {
        if (IsNone) return "";
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Shift) parts.Add("Shift");
        if (Alt) parts.Add("Alt");
        if (Win) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join("+", parts);
    }

    public string Display => IsNone ? "Off" : ToString().Replace("PrintScreen", "PrtSc");

    static string KeyName(Keys k) => k switch
    {
        Keys.Snapshot => "PrintScreen",
        Keys.Scroll => "ScrollLock",
        Keys.Next => "PageDown",
        Keys.Prior => "PageUp",
        Keys.Return => "Enter",
        Keys.Capital => "CapsLock",
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (k - Keys.D0))).ToString(),
        Keys.Oemtilde => "`",
        Keys.OemMinus => "-",
        Keys.Oemplus => "=",
        Keys.OemOpenBrackets => "[",
        Keys.Oem6 => "]",
        Keys.Oem5 => "\\",
        Keys.Oem1 => ";",
        Keys.Oem7 => "'",
        Keys.Oemcomma => ",",
        Keys.OemPeriod => ".",
        Keys.OemQuestion => "/",
        _ => k.ToString(),
    };

    static readonly Dictionary<string, Keys> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PrintScreen"] = Keys.Snapshot, ["PrtSc"] = Keys.Snapshot, ["Print Screen"] = Keys.Snapshot,
        ["ScrollLock"] = Keys.Scroll, ["PageDown"] = Keys.Next, ["PageUp"] = Keys.Prior, ["Enter"] = Keys.Return,
        ["CapsLock"] = Keys.Capital, ["`"] = Keys.Oemtilde, ["-"] = Keys.OemMinus, ["="] = Keys.Oemplus, ["["] = Keys.OemOpenBrackets,
        ["]"] = Keys.Oem6, ["\\"] = Keys.Oem5, [";"] = Keys.Oem1, ["'"] = Keys.Oem7, [","] = Keys.Oemcomma, ["."] = Keys.OemPeriod,
        ["/"] = Keys.OemQuestion,
    };

    // "Shift+Alt+S" (also ShareX's "S, Shift, Alt"). Returns null for text that is not a hotkey.
    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return None;
        bool ctrl = false, shift = false, alt = false, win = false;
        Keys key = Keys.None;
        foreach (var raw in text.Split(['+', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": ctrl = true; continue;
                case "shift": shift = true; continue;
                case "alt": alt = true; continue;
                case "win" or "windows": win = true; continue;
            }
            if (key != Keys.None) return null;
            if (Names.TryGetValue(raw, out var named)) key = named;
            else if (raw.Length == 1 && char.IsAsciiDigit(raw[0])) key = Keys.D0 + (raw[0] - '0');
            else if (Enum.TryParse<Keys>(raw, true, out var k) && (k & Keys.KeyCode) == k && !IsModifierKey(k)) key = k;
            else return null;
        }
        return key == Keys.None ? null : new Hotkey(key, ctrl, shift, alt, win);
    }

    public static bool IsModifierKey(Keys k) => k is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey or Keys.ShiftKey or
        Keys.LShiftKey or Keys.RShiftKey or Keys.Menu or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin;
}
