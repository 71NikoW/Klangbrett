namespace KlangBrett;

internal static class KeyText
{
    public static string Format(Keys k)
    {
        if ((k & Keys.KeyCode) == Keys.None) return "";
        var parts = new List<string>();
        if ((k & Keys.Control) != 0) parts.Add("Strg");
        if ((k & Keys.Shift) != 0) parts.Add("Umschalt");
        if ((k & Keys.Alt) != 0) parts.Add("Alt");
        parts.Add(Name(k & Keys.KeyCode));
        return string.Join(" + ", parts);
    }

    public static bool IsModifierKey(Keys code) => code is Keys.ShiftKey or Keys.ControlKey or Keys.Menu
        or Keys.LShiftKey or Keys.RShiftKey or Keys.LControlKey or Keys.RControlKey
        or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin;

    private static string Name(Keys c)
    {
        if (c >= Keys.NumPad0 && c <= Keys.NumPad9) return "Num " + (c - Keys.NumPad0);
        if (c >= Keys.D0 && c <= Keys.D9) return ((int)(c - Keys.D0)).ToString();
        if (c >= Keys.A && c <= Keys.Z) return c.ToString();
        if (c >= Keys.F1 && c <= Keys.F24) return c.ToString();
        switch (c)
        {
            case Keys.Multiply: return "Num *";
            case Keys.Add: return "Num +";
            case Keys.Subtract: return "Num -";
            case Keys.Divide: return "Num /";
            case Keys.Decimal: return "Num ,";
            case Keys.XButton1: return "Maustaste 4";
            case Keys.XButton2: return "Maustaste 5";
            case Keys.MButton: return "Mittlere Maustaste";
            case Keys.Space: return "Leertaste";
            case Keys.Enter: return "Enter";
            case Keys.Escape: return "Esc";
            case Keys.Back: return "Rücktaste";
            case Keys.Tab: return "Tab";
            case Keys.CapsLock: return "Feststelltaste";
            case Keys.PageUp: return "Bild ↑";
            case Keys.PageDown: return "Bild ↓";
            case Keys.Delete: return "Entf";
            case Keys.Insert: return "Einfg";
            case Keys.Home: return "Pos1";
            case Keys.End: return "Ende";
            case Keys.Left: return "←";
            case Keys.Right: return "→";
            case Keys.Up: return "↑";
            case Keys.Down: return "↓";
            case Keys.Pause: return "Pause";
            case Keys.Scroll: return "Rollen";
            case Keys.NumLock: return "Num-Lock";
            case Keys.PrintScreen: return "Druck";
            case Keys.ShiftKey: return "Umschalt";
            case Keys.LShiftKey: return "Umschalt links";
            case Keys.RShiftKey: return "Umschalt rechts";
            case Keys.ControlKey: return "Strg";
            case Keys.LControlKey: return "Strg links";
            case Keys.RControlKey: return "Strg rechts";
            case Keys.Menu: return "Alt";
            case Keys.LMenu: return "Alt links";
            case Keys.RMenu: return "Alt Gr";
        }
        try
        {
            uint ch = Native.MapVirtualKey((uint)c, 2) & 0x7FFF;
            if (ch > 32) return char.ToUpperInvariant((char)ch).ToString();
        }
        catch { /* ignorieren */ }
        return c.ToString();
    }
}
