namespace TNagy.Webwright.Internal;

/// <summary>How a key is reported to the browser in Input.dispatchKeyEvent.</summary>
internal readonly record struct KeyDefinition(string Key, string Code, int KeyCode, string? Text, KeyModifiers Modifier);

/// <summary>Maps key names (Playwright conventions) to protocol key definitions.</summary>
internal static class KeyDefinitions
{
    private static readonly Dictionary<string, KeyDefinition> Named = new(StringComparer.OrdinalIgnoreCase);

    static KeyDefinitions()
    {
        Add("Backspace", "Backspace", 8);
        Add("Tab", "Tab", 9);
        Add("Enter", "Enter", 13, "\r");
        Add("Shift", "ShiftLeft", 16, modifier: KeyModifiers.Shift);
        Add("Control", "ControlLeft", 17, modifier: KeyModifiers.Control);
        Add("Alt", "AltLeft", 18, modifier: KeyModifiers.Alt);
        Add("Pause", "Pause", 19);
        Add("Escape", "Escape", 27);
        Add("Space", "Space", 32, " ");
        Add("PageUp", "PageUp", 33);
        Add("PageDown", "PageDown", 34);
        Add("End", "End", 35);
        Add("Home", "Home", 36);
        Add("ArrowLeft", "ArrowLeft", 37);
        Add("ArrowUp", "ArrowUp", 38);
        Add("ArrowRight", "ArrowRight", 39);
        Add("ArrowDown", "ArrowDown", 40);
        Add("Insert", "Insert", 45);
        Add("Delete", "Delete", 46);
        Add("Meta", "MetaLeft", 91, modifier: KeyModifiers.Meta);

        for (var i = 1; i <= 12; i++)
        {
            Add($"F{i}", $"F{i}", 111 + i);
        }

        // Common aliases.
        Alias("Esc", "Escape");
        Alias("Ctrl", "Control");
        Alias("Return", "Enter");
        Alias("Del", "Delete");
        Alias("Option", "Alt");
        Alias("Command", "Meta");
        Alias("Cmd", "Meta");
    }

    /// <summary>Returns true when the character has a key definition, so it can be typed as a key press.</summary>
    public static bool HasDefinition(char character) => character == '\n' || character == '\r' || character == '\t' || (character >= ' ' && character <= '~');

    /// <summary>Resolves a key name or a single character. Throws for unknown names.</summary>
    public static KeyDefinition Resolve(string name)
    {
        if (Named.TryGetValue(name, out var definition))
        {
            return definition;
        }

        if (name.Length == 1)
        {
            return ForCharacter(name[0]);
        }

        throw new ArgumentException($"Unknown key \"{name}\".", nameof(name));
    }

    private static KeyDefinition ForCharacter(char character)
    {
        if (character == ' ')
        {
            return Named["Space"];
        }

        if (character == '\n')
        {
            return Named["Enter"];
        }

        if (character == '\t')
        {
            return Named["Tab"];
        }

        if (char.IsAsciiLetter(character))
        {
            var upper = char.ToUpperInvariant(character);
            return new KeyDefinition(character.ToString(), $"Key{upper}", upper, character.ToString(), KeyModifiers.None);
        }

        if (char.IsAsciiDigit(character))
        {
            return new KeyDefinition(character.ToString(), $"Digit{character}", character, character.ToString(), KeyModifiers.None);
        }

        return new KeyDefinition(character.ToString(), string.Empty, 0, character.ToString(), KeyModifiers.None);
    }

    private static void Add(string name, string code, int keyCode, string? text = null, KeyModifiers modifier = KeyModifiers.None) =>
        Named[name] = new KeyDefinition(name, code, keyCode, text, modifier);

    private static void Alias(string alias, string target) => Named[alias] = Named[target];
}
