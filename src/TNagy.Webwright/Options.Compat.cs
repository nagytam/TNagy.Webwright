namespace TNagy.Webwright;

/// <summary>A modifier key for pointer actions. Use <see cref="ModifierKeys"/> to combine them with the library's <see cref="KeyModifiers"/>.</summary>
public enum KeyboardModifier
{
    /// <summary>The Alt key.</summary>
    Alt,
    /// <summary>The Control key.</summary>
    Control,
    /// <summary>Meta (Command) on macOS, Control elsewhere.</summary>
    ControlOrMeta,
    /// <summary>The Command or Windows key.</summary>
    Meta,
    /// <summary>The Shift key.</summary>
    Shift,
}

/// <summary>
/// A set of modifier keys. Accepts the library's <see cref="KeyModifiers"/> flags, a single <see cref="KeyboardModifier"/>,
/// or a list of them, so both <c>Modifiers = KeyModifiers.Shift</c> and <c>Modifiers = new[] { KeyboardModifier.Shift }</c> work.
/// </summary>
public readonly record struct ModifierKeys(KeyModifiers Value)
{
    /// <summary>Wraps the library's flags.</summary>
    public static implicit operator ModifierKeys(KeyModifiers value) => new(value);

    /// <summary>Wraps one Playwright modifier.</summary>
    public static implicit operator ModifierKeys(KeyboardModifier value) => new(Convert(value));

    /// <summary>Wraps a list of Playwright modifiers.</summary>
    public static implicit operator ModifierKeys(KeyboardModifier[] values) => FromSequence(values);

    /// <summary>Wraps a list of Playwright modifiers.</summary>
    public static implicit operator ModifierKeys(List<KeyboardModifier> values) => FromSequence(values);

    internal static ModifierKeys FromSequence(IEnumerable<KeyboardModifier> values)
    {
        var flags = KeyModifiers.None;
        foreach (var value in values)
        {
            flags |= Convert(value);
        }

        return new ModifierKeys(flags);
    }

    private static KeyModifiers Convert(KeyboardModifier value) => value switch
    {
        KeyboardModifier.Alt => KeyModifiers.Alt,
        KeyboardModifier.Control => KeyModifiers.Control,
        KeyboardModifier.ControlOrMeta => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control,
        KeyboardModifier.Meta => KeyModifiers.Meta,
        KeyboardModifier.Shift => KeyModifiers.Shift,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };
}

/// <summary>What an element selector waits for. The same states as <see cref="WaitForState"/>, under Playwright's name.</summary>
public enum WaitForSelectorState
{
    /// <summary>Present in the DOM.</summary>
    Attached,
    /// <summary>Removed from the DOM.</summary>
    Detached,
    /// <summary>Present and rendered.</summary>
    Visible,
    /// <summary>Not rendered, or not present.</summary>
    Hidden,
}

/// <summary>
/// The state to wait for. Accepts the library's <see cref="WaitForState"/> or Playwright's <see cref="WaitForSelectorState"/>;
/// both name the same four states.
/// </summary>
public readonly record struct SelectorState(WaitForState Value)
{
    /// <summary>Wraps the library's state.</summary>
    public static implicit operator SelectorState(WaitForState value) => new(value);

    /// <summary>Wraps Playwright's state.</summary>
    public static implicit operator SelectorState(WaitForSelectorState value) => new((WaitForState)(int)value);
}

/// <summary>Dialog types, as <see cref="Dialog.Type"/> reports them.</summary>
public static class DialogType
{
    /// <summary>An alert dialog.</summary>
    public const string Alert = "alert";
    /// <summary>A prompt dialog.</summary>
    public const string Prompt = "prompt";
    /// <summary>A confirm dialog.</summary>
    public const string Confirm = "confirm";
    /// <summary>A beforeunload dialog.</summary>
    public const string BeforeUnload = "beforeunload";
}

/// <summary>Whether an element action scrolls the element into view first.</summary>
public enum ScrollMode
{
    /// <summary>Scroll the element into view when needed (default).</summary>
    Auto,
    /// <summary>Do not scroll. The element must already be in the viewport to be hit.</summary>
    None,
}

/// <summary>When <see cref="HttpCredentials"/> are sent.</summary>
public enum HttpCredentialsSend
{
    /// <summary>Only in answer to a 401 challenge (default).</summary>
    Unauthorized,
    /// <summary>On every request to the origin, before the server asks.</summary>
    Always,
}

/// <summary>A client certificate for TLS client authentication. See <see cref="BrowserNewContextOptions.ClientCertificates"/>.</summary>
public sealed record ClientCertificate
{
    /// <summary>The origin the certificate is for, such as https://example.com.</summary>
    public required string Origin { get; init; }

    /// <summary>A PEM certificate file.</summary>
    public string? CertPath { get; init; }

    /// <summary>A PEM private key file.</summary>
    public string? KeyPath { get; init; }

    /// <summary>A PKCS#12 file with the certificate and key.</summary>
    public string? PfxPath { get; init; }

    /// <summary>The passphrase of the key or PKCS#12 file.</summary>
    public string? Passphrase { get; init; }
}
