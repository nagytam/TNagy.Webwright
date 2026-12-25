using TNagy.Webwright.Internal;

namespace TNagy.Webwright;

/// <summary>Sends keyboard input to the focused element of a page.</summary>
public sealed class Keyboard : IKeyboard
{
    private readonly Page _page;
    private KeyModifiers _modifiers;

    internal Keyboard(Page page) => _page = page;

    /// <summary>Modifier keys currently held down through this keyboard.</summary>
    public KeyModifiers Modifiers => _modifiers;

    /// <summary>Presses a key without releasing it. Names follow Playwright: "Enter", "Shift", "ArrowLeft", "a", "A", ...</summary>
    public async Task DownAsync(string key, CancellationToken cancellationToken = default)
    {
        var definition = KeyDefinitions.Resolve(key);
        if (definition.Key == "Escape" && _page.Mouse.IsDragging)
        {
            await _page.Mouse.CancelDragAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (definition.Modifier != KeyModifiers.None)
        {
            _modifiers |= definition.Modifier;
        }

        await DispatchAsync("keyDown", definition, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Releases a key pressed with <see cref="DownAsync"/>.</summary>
    public async Task UpAsync(string key, CancellationToken cancellationToken = default)
    {
        var definition = KeyDefinitions.Resolve(key);
        await DispatchAsync("keyUp", definition, cancellationToken).ConfigureAwait(false);
        if (definition.Modifier != KeyModifiers.None)
        {
            _modifiers &= ~definition.Modifier;
        }
    }

    /// <summary>
    /// Presses and releases a key or chord, e.g. "Enter" or "Control+Shift+ArrowLeft".
    /// Modifiers are held for the duration of the main key.
    /// </summary>
    public Task PressAsync(string keyOrChord, CancellationToken cancellationToken = default) =>
        PressAsync(keyOrChord, 0, cancellationToken);

    /// <summary>
    /// Like <see cref="PressAsync(string, CancellationToken)"/>, but waits <paramref name="delayMs"/> milliseconds
    /// between pressing the main key and releasing it.
    /// </summary>
    public async Task PressAsync(string keyOrChord, double delayMs, CancellationToken cancellationToken = default)
    {
        var parts = keyOrChord.Split('+');
        var key = parts[^1].Length == 0 && parts.Length > 1 ? "+" : parts[^1];
        var modifiers = parts.Length > 1 ? parts[..^1] : Array.Empty<string>();

        foreach (var modifier in modifiers)
        {
            await DownAsync(modifier, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await DownAsync(key, cancellationToken).ConfigureAwait(false);
            if (delayMs > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken).ConfigureAwait(false);
            }

            await UpAsync(key, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Not cancellable: a modifier left down would affect everything typed afterwards.
            for (var i = modifiers.Length - 1; i >= 0; i--)
            {
                await UpAsync(modifiers[i], CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Types text one character at a time, pressing keys for characters that have a key definition and inserting the rest.</summary>
    public async Task TypeAsync(string text, double delayMs = 0, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);

        // By code point: the two halves of a surrogate pair are not characters on their own.
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.IsBmp && KeyDefinitions.HasDefinition((char)rune.Value))
            {
                await PressAsync(rune.Value == '\n' ? "Enter" : rune.ToString(), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await InsertTextAsync(rune.ToString(), cancellationToken).ConfigureAwait(false);
            }

            if (delayMs > 0)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Inserts text without generating key events.</summary>
    public Task InsertTextAsync(string text, CancellationToken cancellationToken = default) =>
        _page.Session.SendAsync("Input.insertText", new { text }, cancellationToken);

    private Task DispatchAsync(string type, KeyDefinition definition, CancellationToken cancellationToken)
    {
        // Chrome does not produce text while Control, Alt or Meta are held (shortcuts such as Ctrl+A).
        var shortcut = (_modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != KeyModifiers.None;
        var key = definition.Key;
        var text = type == "keyDown" && !shortcut ? definition.Text : null;
        if ((_modifiers & KeyModifiers.Shift) != KeyModifiers.None && key.Length == 1 && char.IsAsciiLetterLower(key[0]))
        {
            key = char.ToUpperInvariant(key[0]).ToString();
            text = type == "keyDown" && !shortcut ? key : text;
        }
        var eventType = type == "keyDown" && text is null ? "rawKeyDown" : type;

        return _page.Session.SendAsync(
            "Input.dispatchKeyEvent",
            new
            {
                type = eventType,
                key,
                code = definition.Code,
                windowsVirtualKeyCode = definition.KeyCode,
                nativeVirtualKeyCode = definition.KeyCode,
                text,
                unmodifiedText = text,
                modifiers = (int)_modifiers,
                autoRepeat = false,
                location = 0,
            },
            cancellationToken);
    }
}
