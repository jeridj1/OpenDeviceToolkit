using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace OpenDeviceToolkit.Core.Ai.Web;

/// <summary>
/// A deliberately small Chrome DevTools Protocol client: JSON requests over a
/// page's WebSocket, one command at a time. Events are skipped. This is enough
/// to drive a web chat (navigate, type, click, read text) without shipping a
/// browser automation runtime, and it uses only the .NET base class library.
/// </summary>
public sealed class CdpClient : IAsyncDisposable
{
    private const int ReceiveBufferSize = 64 * 1024;

    private readonly ClientWebSocket _socket;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _nextId;
    private bool _disposed;

    private CdpClient(ClientWebSocket socket) => _socket = socket;

    public bool IsOpen => !_disposed && _socket.State == WebSocketState.Open;

    public static async Task<CdpClient> ConnectAsync(Uri webSocketUri, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        if (webSocketUri is null)
            throw new ArgumentNullException(nameof(webSocketUri));

        var socket = new ClientWebSocket();
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout ?? TimeSpan.FromSeconds(20));

        try
        {
            await socket.ConnectAsync(webSocketUri, timeoutSource.Token).ConfigureAwait(false);
            return new CdpClient(socket);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Sends one command and returns its result object.</summary>
    public async Task<JsonElement> SendAsync(string method, object? parameters = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(method))
            throw new ArgumentException("A DevTools method name is required.", nameof(method));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_socket.State != WebSocketState.Open)
                throw new InvalidOperationException("The browser DevTools connection is closed.");

            var id = ++_nextId;
            var payload = JsonSerializer.Serialize(new
            {
                id,
                method,
                @params = parameters ?? new { }
            });

            await _socket.SendAsync(
                new ArraySegment<byte>(Encoding.UTF8.GetBytes(payload)),
                WebSocketMessageType.Text,
                endOfMessage: true,
                cancellationToken).ConfigureAwait(false);

            var buffer = new byte[ReceiveBufferSize];
            using var message = new MemoryStream();

            while (true)
            {
                message.SetLength(0);
                WebSocketReceiveResult received;
                do
                {
                    received = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken).ConfigureAwait(false);
                    if (received.MessageType == WebSocketMessageType.Close)
                        throw new InvalidOperationException("The browser closed the DevTools connection.");

                    message.Write(buffer, 0, received.Count);
                }
                while (!received.EndOfMessage);

                using var document = JsonDocument.Parse(message.ToArray());
                var root = document.RootElement;

                // Not our reply: a DevTools event. Ignore it.
                if (!root.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var replyId) || replyId != id)
                    continue;

                if (root.TryGetProperty("error", out var error))
                {
                    var text = error.TryGetProperty("message", out var messageElement)
                        ? messageElement.GetString()
                        : error.ToString();
                    throw new InvalidOperationException($"DevTools rejected '{method}': {text}");
                }

                return root.TryGetProperty("result", out var result) ? result.Clone() : default;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Evaluates JavaScript and returns the raw by-value result.</summary>
    public async Task<JsonElement?> EvaluateValueAsync(string expression, CancellationToken cancellationToken = default)
    {
        var response = await SendAsync("Runtime.evaluate", new
        {
            expression,
            returnByValue = true,
            awaitPromise = true
        }, cancellationToken).ConfigureAwait(false);

        if (response.ValueKind != JsonValueKind.Object)
            return null;

        if (response.TryGetProperty("exceptionDetails", out _))
            return null;

        if (!response.TryGetProperty("result", out var result))
            return null;

        return result.TryGetProperty("value", out var value) ? value : null;
    }

    public async Task<string?> EvaluateStringAsync(string expression, CancellationToken cancellationToken = default)
    {
        var value = await EvaluateValueAsync(expression, cancellationToken).ConfigureAwait(false);
        if (value is not { } element)
            return null;

        // JavaScript null/undefined must stay null: callers use null to mean
        // "nothing matched", and an empty string would be treated as success.
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Null => null,
            JsonValueKind.Undefined => null,
            _ => element.ToString()
        };
    }

    public async Task<int?> EvaluateIntAsync(string expression, CancellationToken cancellationToken = default)
    {
        var value = await EvaluateValueAsync(expression, cancellationToken).ConfigureAwait(false);
        if (value is not { } element)
            return null;

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var number))
            return number;

        return int.TryParse(element.ToString(), out var parsed) ? parsed : null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // The browser may already be gone; nothing useful to do.
        }

        _socket.Dispose();
        _gate.Dispose();
    }
}
