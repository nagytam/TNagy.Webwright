using System.Text.Json;

namespace TNagy.Webwright.Internal;

/// <summary>Turns elements into locator steps, entering frames as needed.</summary>
internal static class LocatorGenerator
{
    /// <summary>The steps from the main frame to the document of <paramref name="frame"/>.</summary>
    public static async Task<IReadOnlyList<LocatorStep>> FrameStepsAsync(Frame frame, CancellationToken cancellationToken)
    {
        if (frame.IsMainFrame)
        {
            return [];
        }

        var parent = frame.ParentFrame ?? throw new WebwrightException("The frame has been detached.");
        var owner = await frame.OwnerElementAsync(cancellationToken).ConfigureAwait(false);
        var generated = await parent.CallFunctionAsync(
            owner, "function(){ return JSON.stringify(window.__webwright.generate(this)); }", [], returnByValue: true, cancellationToken).ConfigureAwait(false);
        return
        [
            .. await FrameStepsAsync(parent, cancellationToken).ConfigureAwait(false),
            .. Parse(generated.GetProperty("value").GetString()!),
            new LocatorStep(LocatorStep.ContentFrameKind),
        ];
    }

    public static List<LocatorStep> Parse(string json) => JsonSerializer.Deserialize<List<LocatorStep>>(json, Json.Options)!;
}
