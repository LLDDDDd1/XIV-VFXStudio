using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VfxEditor.Automation;

public static class Wire {
    public const int MaxMessageBytes = 4 * 1024 * 1024;
    public const string PipePrefix = "VfxEditor.Ai.";
    public static readonly JsonSerializerOptions Json = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task<JsonObject> ReadAsync(Stream stream, CancellationToken token) {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        var size = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header);
        if(size <= 0 || size > MaxMessageBytes) throw new InvalidDataException("Invalid bridge message length / 接口消息长度无效");
        var bytes = new byte[size];
        await stream.ReadExactlyAsync(bytes, token);
        return JsonNode.Parse(bytes) as JsonObject ?? throw new InvalidDataException("Expected JSON object / 需要 JSON 对象");
    }

    public static async Task WriteAsync(Stream stream, JsonObject value, CancellationToken token) {
        var bytes = Encoding.UTF8.GetBytes(value.ToJsonString(Json));
        if(bytes.Length > MaxMessageBytes) throw new InvalidDataException("Response too large; narrow the query / 响应过大，请缩小查询范围");
        var header = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(bytes, token);
        await stream.FlushAsync(token);
    }

    public static JsonObject Error(string code, string message) => new() { ["ok"] = false, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
    public static JsonObject Success(object? value) => new() { ["ok"] = true, ["data"] = JsonSerializer.SerializeToNode(value, Json) };
}

/// <summary>Local, same-user editor bridge. Each request has a deadline, including framework dispatch.</summary>
public sealed class BridgeServer : IDisposable {
    private readonly CancellationTokenSource stop = new();
    private readonly Func<string, JsonObject, CancellationToken, Task<JsonObject>> handler;
    private readonly Action<Exception>? onError;
    public string PipeName { get; }
    public Task Completion { get; }

    public BridgeServer(Func<string, JsonObject, CancellationToken, Task<JsonObject>> handler, Action<Exception>? onError = null, string? pipeName = null) {
        this.handler = handler;
        this.onError = onError;
        PipeName = pipeName ?? Wire.PipePrefix + Environment.ProcessId;
        Completion = Task.Run(ListenAsync);
    }

    private async Task ListenAsync() {
        while(!stop.IsCancellationRequested) {
            try {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                var request = await Wire.ReadAsync(pipe, deadline.Token);
                JsonObject response;
                try {
                    var method = request["method"]?.GetValue<string>() ?? throw new ArgumentException("Missing method / 缺少方法");
                    response = await handler(method, request["arguments"] as JsonObject ?? new(), deadline.Token).WaitAsync(deadline.Token);
                }
                catch(Exception ex) when(ex is not OperationCanceledException) { response = Wire.Error("request_failed", ex.Message); }
                await Wire.WriteAsync(pipe, response, deadline.Token);
            }
            catch(OperationCanceledException) when(stop.IsCancellationRequested) { break; }
            catch(Exception ex) {
                onError?.Invoke(ex);
                try { await Task.Delay(100, stop.Token); }
                catch(OperationCanceledException) { break; }
            }
        }
    }

    public void Dispose() {
        stop.Cancel();
        // Never block the game's framework thread waiting for framework work.
    }
}

public static class BridgeClient {
    public static async Task<JsonObject> QueryAsync(string pipeName, string method, JsonObject arguments, CancellationToken token = default) {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(2000, deadline.Token);
        await Wire.WriteAsync(pipe, new() { ["method"] = method, ["arguments"] = arguments.DeepClone() }, deadline.Token);
        return await Wire.ReadAsync(pipe, deadline.Token);
    }
}
