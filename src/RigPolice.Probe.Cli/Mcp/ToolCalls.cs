using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace RigPolice.Probe.Cli.Mcp;

internal sealed class ToolCalls(TimeProvider time)
{
    public const int MaxPerMinute = 120;

    private readonly Queue<long> _started = new();

    public McpRequestHandler<CallToolRequestParams, CallToolResult> Wrap(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) => async (request, cancellationToken) =>
    {
        if (!TryStart())
            throw new McpException($"More than {MaxPerMinute} calls in a minute. Wait before the next call.");

        if (request.MatchedPrimitive is McpServerTool { ProtocolTool.InputSchema: var schema }
            && FindMistake(schema, request.Params?.Arguments ?? new Dictionary<string, JsonElement>()) is { } mistake)
            throw new McpException($"Wrong arguments: {mistake} Expected: {schema.GetRawText()}");

        try
        {
            return await next(request, cancellationToken);
        }
        catch (Exception exception) when (exception is not McpException && !cancellationToken.IsCancellationRequested)
        {
            throw new McpException(exception.Message);
        }
    };

    private bool TryStart()
    {
        lock (_started)
        {
            while (_started.TryPeek(out var oldest) && time.GetElapsedTime(oldest) >= TimeSpan.FromMinutes(1))
                _started.Dequeue();
            if (_started.Count >= MaxPerMinute)
                return false;

            _started.Enqueue(time.GetTimestamp());
            return true;
        }
    }

    private static string? FindMistake(JsonElement schema, IDictionary<string, JsonElement> arguments)
    {
        var properties = schema.GetProperty("properties");
        if (arguments.Keys.FirstOrDefault(name => !properties.TryGetProperty(name, out _)) is { } unknown)
            return $"there is no argument \"{unknown}\".";

        if (schema.TryGetProperty("required", out var required)
            && required.EnumerateArray().Select(r => r.GetString()!).FirstOrDefault(name => !arguments.ContainsKey(name)) is { } missing)
            return $"\"{missing}\" is required.";

        foreach (var (name, value) in arguments)
        {
            var type = properties.GetProperty(name).GetProperty("type");
            if (!HasType(value, type))
                return $"\"{name}\" has a wrong type, it must be {type}.";
        }

        return null;
    }

    private static bool HasType(JsonElement value, JsonElement type) => type.ValueKind == JsonValueKind.Array
        ? type.EnumerateArray().Any(t => HasType(value, t))
        : type.GetString() switch
        {
            "string" => value.ValueKind == JsonValueKind.String,
            "integer" => value.ValueKind == JsonValueKind.String
                ? int.TryParse(value.GetString(), out _)
                : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "null" => value.ValueKind == JsonValueKind.Null,
            _ => true,
        };
}
