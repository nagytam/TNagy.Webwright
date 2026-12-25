namespace TNagy.Webwright;

/// <summary>Sends keyboard input to the focused element.</summary>
public interface IKeyboard
{
    /// <summary>The modifier keys currently held down.</summary>
    KeyModifiers Modifiers { get; }

    /// <summary>Presses a key down and keeps it down.</summary>
    Task DownAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Releases a key.</summary>
    Task UpAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Presses and releases a key or chord, such as <c>Control+A</c>.</summary>
    Task PressAsync(string keyOrChord, CancellationToken cancellationToken = default);

    /// <summary>Types text one key at a time, waiting <paramref name="delayMs"/> between keys.</summary>
    Task TypeAsync(string text, double delayMs = 0, CancellationToken cancellationToken = default);

    /// <summary>Inserts text without key events.</summary>
    Task InsertTextAsync(string text, CancellationToken cancellationToken = default);
}
