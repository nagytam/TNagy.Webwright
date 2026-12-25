using System.Text;
using System.Threading.Channels;
using TNagy.Webwright.Internal.Cdp;

namespace TNagy.Webwright.Tests.Infrastructure;

/// <summary>
/// In-memory <see cref="ICdpTransport"/>. The test plays the browser: it reads what the client sent and writes replies or events.
/// </summary>
public sealed class FakeTransport : ICdpTransport
{
    private readonly Channel<string> _toBrowser = Channel.CreateUnbounded<string>();
    private readonly Channel<string> _fromBrowser = Channel.CreateUnbounded<string>();

    public Task SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        _toBrowser.Writer.TryWrite(Encoding.UTF8.GetString(message.Span));
        return Task.CompletedTask;
    }

    public async ValueTask<ReadOnlyMemory<byte>?> ReceiveAsync(CancellationToken cancellationToken)
    {
        try
        {
            return Encoding.UTF8.GetBytes(await _fromBrowser.Reader.ReadAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }

    public ValueTask DisposeAsync()
    {
        _fromBrowser.Writer.TryComplete();
        _toBrowser.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    /// <summary>Waits for the next message the client sent.</summary>
    public async Task<string> NextSentAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        return await _toBrowser.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
    }

    /// <summary>Sends a raw message to the client, as the browser would.</summary>
    public void Push(string json) => _fromBrowser.Writer.TryWrite(json);

    /// <summary>Simulates the browser closing the socket.</summary>
    public void Close() => _fromBrowser.Writer.TryComplete();
}
