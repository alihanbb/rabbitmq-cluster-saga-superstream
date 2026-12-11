using System.Buffers;
using System.Diagnostics;
using System.Text.Json;
using RabbitMQ.Stream.Client;

namespace Shop.Infrastructure.Streams;

public sealed record OrderEventEnvelope(
    Guid MessageId,
    string EventType,
    Guid OrderId,
    DateTime SentTime,
    JsonElement Message,
    ActivityContext Parent,
    string Raw);
{
    public static OrderEventEnvelope Parse(Message message)
    {
        var raw = message.Data.Contents.ToArray();
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        var messageType = root.GetProperty("messageType")[0].GetString() ?? "";
        var body = root.GetProperty("message").Clone();

        return new OrderEventEnvelope(
            root.GetProperty("messageId").GetGuid(),
            messageType[(messageType.LastIndexOf(':') + 1)..],
            body.GetProperty("orderId").GetGuid(),
            root.TryGetProperty("sentTime", out var sent) ? sent.GetDateTime().ToUniversalTime() : DateTime.UtcNow,
            body,
            ReadTraceParent(root, message),
            System.Text.Encoding.UTF8.GetString(raw));
    }

    private static readonly string[] TraceHeaders = ["MT-Activity-Id", "traceparent"];

    private static ActivityContext ReadTraceParent(JsonElement root, Message message)
    {
        string? traceParent = null;
        if (root.TryGetProperty("headers", out var headers) && headers.ValueKind == JsonValueKind.Object)
        {
            foreach (var name in TraceHeaders)
                if (headers.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                {
                    traceParent = value.GetString();
                    break;
                }
        }

        if (traceParent is null && message.ApplicationProperties is { } props)
        {
            foreach (var name in TraceHeaders)
                if (props.TryGetValue(name, out var value) && value is not null)
                {
                    traceParent = value is byte[] bytes ? System.Text.Encoding.UTF8.GetString(bytes) : value.ToString();
                    break;
                }
        }

        return traceParent is not null && ActivityContext.TryParse(traceParent, null, out var ctx) ? ctx : default;
    }
}
