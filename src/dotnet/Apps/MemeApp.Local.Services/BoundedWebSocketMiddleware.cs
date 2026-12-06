using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace MemeApp.Local.Services;

// Defense in depth for the test host: limit each reassembled inbound WebSocket message
// before Fusion deserializes it. This is not a complete resource or authentication policy.
public static class BoundedWebSocketMiddleware
{
    public static IApplicationBuilder UseBoundedWebSockets(this IApplicationBuilder app, long maxMessageBytes, Action? onRejected = null)
    {
        if (maxMessageBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxMessageBytes));
        return app.Use(async (context, next) =>
        {
            var original = context.Features.Get<IHttpWebSocketFeature>();
            if (original is not null && original.IsWebSocketRequest)
                context.Features.Set<IHttpWebSocketFeature>(new BoundedFeature(original, maxMessageBytes, onRejected));
            await next();
        });
    }

    private sealed class BoundedFeature(IHttpWebSocketFeature inner, long maxBytes, Action? onRejected) : IHttpWebSocketFeature
    {
        public bool IsWebSocketRequest => inner.IsWebSocketRequest;
        public async Task<WebSocket> AcceptAsync(WebSocketAcceptContext context)
            => new BoundedSocket(await inner.AcceptAsync(context), maxBytes, onRejected);
    }

    private sealed class BoundedSocket(WebSocket inner, long maxBytes, Action? onRejected) : WebSocket
    {
        private long _messageBytes;
        public override WebSocketCloseStatus? CloseStatus => inner.CloseStatus;
        public override string? CloseStatusDescription => inner.CloseStatusDescription;
        public override WebSocketState State => inner.State;
        public override string? SubProtocol => inner.SubProtocol;
        public override void Abort() => inner.Abort();
        public override void Dispose() => inner.Dispose();
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
            => inner.CloseAsync(closeStatus, statusDescription, cancellationToken);
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
            => inner.CloseOutputAsync(closeStatus, statusDescription, cancellationToken);
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
            => inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            var result = await inner.ReceiveAsync(buffer, cancellationToken);
            if (result.Count > maxBytes - _messageBytes)
            {
                inner.Abort();
                onRejected?.Invoke();
                throw new WebSocketException("Inbound WebSocket message exceeds the configured limit.");
            }
            _messageBytes += result.Count;
            if (result.EndOfMessage)
                _messageBytes = 0;
            return result;
        }
    }
}
