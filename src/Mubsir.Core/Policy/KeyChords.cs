using System.Text;

namespace Mubsir.Core.Policy;

public static class KeyChords
{
    private static readonly string[] ModifierOrder = ["ctrl", "shift", "alt", "win"];

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["control"] = "ctrl",
        ["ctl"] = "ctrl",
        ["strg"] = "ctrl",
        ["lctrl"] = "ctrl",
        ["rctrl"] = "ctrl",
        ["lshift"] = "shift",
        ["rshift"] = "shift",
        ["option"] = "alt",
        ["lalt"] = "alt",
        ["ralt"] = "alt",
        ["altgr"] = "alt",
        ["windows"] = "win",
        ["meta"] = "win",
        ["super"] = "win",
        ["cmd"] = "win",
        ["command"] = "win",
        ["lwin"] = "win",
        ["rwin"] = "win",
        ["winkey"] = "win",
        ["start"] = "win",
        ["return"] = "enter",
        ["numpadenter"] = "enter",
        ["enterkey"] = "enter",
        ["ret"] = "enter",
        ["esc"] = "escape",
        ["del"] = "delete",
        ["ins"] = "insert",
        ["bksp"] = "backspace",
        ["pgdn"] = "pagedown",
        ["pgdown"] = "pagedown",
        ["page_down"] = "pagedown",
        ["pgup"] = "pageup",
        ["page_up"] = "pageup",
        ["arrowleft"] = "left",
        ["leftarrow"] = "left",
        ["arrowright"] = "right",
        ["rightarrow"] = "right",
        ["arrowup"] = "up",
        ["uparrow"] = "up",
        ["arrowdown"] = "down",
        ["downarrow"] = "down",
        ["spacebar"] = "space",
        ["volume_up"] = "volumeup",
        ["volume_down"] = "volumedown",
        ["mute"] = "volumemute",
        ["volume_mute"] = "volumemute",
        ["playpause"] = "mediaplaypause",
        ["play_pause"] = "mediaplaypause",
        ["nexttrack"] = "medianext",
        ["prevtrack"] = "mediaprev",
        ["mediaprevious"] = "mediaprev",
        [","] = "comma",
    };

    public static readonly IReadOnlySet<string> Dangerous = new HashSet<string>(StringComparer.Ordinal) { "win+r", "win+x" };

    private static readonly HashSet<string> Navigation = new(StringComparer.Ordinal)
    {
        "up", "down", "left", "right", "pageup", "pagedown", "home", "end", "tab", "shift+tab", "escape",
        "ctrl+home", "ctrl+end",
    };

    private static readonly HashSet<string> SubmitChords = new(StringComparer.Ordinal)
    {
        "enter", "ctrl+enter", "alt+s", "ctrl+shift+enter",
    };

    private static readonly HashSet<string> NamedKeys = new(StringComparer.Ordinal)
    {
        "enter", "tab", "escape", "space", "backspace", "delete", "insert", "home", "end",
        "pageup", "pagedown", "left", "up", "right", "down",
        "volumemute", "volumedown", "volumeup", "medianext", "mediaprev", "mediastop", "mediaplaypause",
        "apps", "menu", "printscreen", "plus", "minus", "comma", "period", ".", "-", "=", "/", "[", "]",
        "\\", "'", "`",
    };

    /// <summary>Validate the single canonical chord before policy or native execution.</summary>
    public static bool IsValidChord(string chord)
    {
        var parts = chord.Split('+');
        if (parts.Length == 1 && ModifierOrder.Contains(parts[0]))
        {
            return true;
        }

        if (!parts.Take(parts.Length - 1).All(p => ModifierOrder.Contains(p)))
        {
            return false;
        }

        string key = parts[^1];
        return NamedKeys.Contains(key)
            || (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]))
            || (key.Length is >= 2 and <= 3 && key[0] == 'f'
                && int.TryParse(key.AsSpan(1), out int function) && function is >= 1 and <= 24);
    }

    public static List<string> Parse(string? keys)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(keys))
        {
            return result;
        }

        var s = keys.Trim().ToLowerInvariant()
            .Replace("page down", "pagedown").Replace("page up", "pageup")
            .Replace("left arrow", "left").Replace("right arrow", "right")
            .Replace("up arrow", "up").Replace("down arrow", "down");

        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsWhiteSpace(s[i]) && (NextNonSpace(s, i) == '+' || PrevNonSpace(sb) == '+'))
            {
                continue;
            }

            sb.Append(s[i]);
        }

        foreach (var part in sb.ToString().Split([' ', ';', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var chord = Normalize(part);
            if (chord.Length > 0)
            {
                result.Add(chord);
            }
        }

        return result;
    }

    public static string Normalize(string chord)
    {
        var c = chord.Trim().ToLowerInvariant();
        if (c.Length == 0)
        {
            return "";
        }

        bool plusKey = c == "+" || c.EndsWith("++", StringComparison.Ordinal);
        var parts = c.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var mods = new HashSet<string>(StringComparer.Ordinal);
        var keys = new List<string>();
        foreach (var raw in parts)
        {
            var p = Aliases.TryGetValue(raw, out var a) ? a : raw;
            if (Array.IndexOf(ModifierOrder, p) >= 0)
            {
                mods.Add(p);
            }
            else
            {
                keys.Add(p);
            }
        }

        if (plusKey)
        {
            keys.Add("plus");
        }

        var ordered = ModifierOrder.Where(mods.Contains).Concat(keys);
        return string.Join('+', ordered);
    }

    public static bool IsNavigation(string chord) => Navigation.Contains(chord);

    public static bool IsSubmit(string chord) => SubmitChords.Contains(chord);

    public static bool IsActivate(string chord) => chord is "enter" or "space";

    public static bool IsTyping(string chord)
    {
        var parts = chord.Split('+');
        var key = parts[^1];
        bool onlyShift = parts.Length == 1 || (parts.Length == 2 && parts[0] == "shift");
        return onlyShift && (key.Length == 1 || key is "space" or "plus");
    }

    private static char NextNonSpace(string s, int i)
    {
        for (int k = i + 1; k < s.Length; k++)
        {
            if (!char.IsWhiteSpace(s[k]))
            {
                return s[k];
            }
        }

        return '\0';
    }

    private static char PrevNonSpace(StringBuilder sb)
    {
        for (int k = sb.Length - 1; k >= 0; k--)
        {
            if (!char.IsWhiteSpace(sb[k]))
            {
                return sb[k];
            }
        }

        return '\0';
    }
}
