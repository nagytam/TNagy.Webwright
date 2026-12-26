using System.Text;
using System.Text.Json;

namespace TNagy.Webwright;

/// <summary>
/// Timing of a request. <see cref="StartTime"/> is milliseconds since the Unix epoch; the other values are milliseconds
/// after it, or -1 when the phase did not happen (for example a reused connection has no DNS or connect phase).
/// </summary>
public sealed record RequestTimingResult(
    double StartTime,
    double DomainLookupStart,
    double DomainLookupEnd,
    double ConnectStart,
    double SecureConnectionStart,
    double ConnectEnd,
    double RequestStart,
    double ResponseStart,
    double ResponseEnd);

/// <summary>Sizes of a request and its response, in bytes. Header sizes are estimated from the header names and values.</summary>
public sealed record RequestSizesResult(long RequestBodySize, long RequestHeadersSize, long ResponseBodySize, long ResponseHeadersSize);

public sealed partial class Request
{
    /// <summary>
    /// Timing of the request so far. Phases that have not happened yet are -1, and <see cref="RequestTimingResult.ResponseEnd"/>
    /// stays -1 until the request ends.
    /// </summary>
    public RequestTimingResult Timing
    {
        get
        {
            var timing = ResponseTiming;
            double Phase(string name) =>
                timing is { } t && t.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.GetDouble() >= 0
                    ? value.GetDouble()
                    : -1;

            var responseEnd = EndTimestamp > 0 && Timestamp > 0 ? (EndTimestamp - Timestamp) * 1000 : -1;
            return new RequestTimingResult(
                StartTime: WallTime * 1000,
                DomainLookupStart: Phase("dnsStart"),
                DomainLookupEnd: Phase("dnsEnd"),
                ConnectStart: Phase("connectStart"),
                SecureConnectionStart: Phase("sslStart"),
                ConnectEnd: Phase("connectEnd"),
                RequestStart: Phase("sendStart"),
                ResponseStart: Phase("receiveHeadersEnd"),
                ResponseEnd: responseEnd);
        }
    }

    /// <summary>
    /// Sizes of the request and its response. Waits for the request to end. The body of the response is the encoded
    /// length the browser reported, less the estimated size of its headers.
    /// </summary>
    public async Task<RequestSizesResult> SizesAsync(CancellationToken cancellationToken = default)
    {
        await WaitForEndAsync(cancellationToken).ConfigureAwait(false);

        var requestHeaders = HeaderBytes(CurrentHeaders);
        var requestLine = Uri.TryCreate(Url, UriKind.Absolute, out var uri)
            ? $"{Method} {uri.PathAndQuery} HTTP/1.1\r\n"
            : $"{Method} {Url} HTTP/1.1\r\n";
        var requestHeadersSize = Encoding.UTF8.GetByteCount(requestLine) + requestHeaders;
        var requestBodySize = PostDataBytes?.Length ?? 0;

        long responseHeadersSize = 0;
        if (Response is { } response)
        {
            var headers = ExtraResponseHeaders ?? new Dictionary<string, string>(response.Headers);
            responseHeadersSize = Encoding.UTF8.GetByteCount($"HTTP/1.1 {response.Status} {response.StatusText}\r\n") + HeaderBytes(headers);
        }

        var responseBodySize = Math.Max(0, (long)EncodedDataLength - responseHeadersSize);
        return new RequestSizesResult(requestBodySize, requestHeadersSize, responseBodySize, responseHeadersSize);
    }

    /// <summary>The CDP timing object of the response, relative to the request's start.</summary>
    internal JsonElement? ResponseTiming { get; set; }

    /// <summary>The encoded size of the response, headers included, once the request has finished.</summary>
    internal double EncodedDataLength { get; set; }

    private static long HeaderBytes(IEnumerable<KeyValuePair<string, string>> headers) =>
        headers.Sum(pair => (long)Encoding.UTF8.GetByteCount($"{pair.Key}: {pair.Value}\r\n")) + 2;
}
