using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace CareHelper.Mcp;

public sealed record McpTool(string Name, string Description, JsonObject InputSchema, Func<JsonObject, Task<object?>> Run);

/// <summary>도구가 이걸 돌려주면 isError=true 로 알린다.</summary>
public sealed record McpFail(string Message);

public static class McpJson
{
    public static readonly JsonSerializerOptions Opts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        IncludeFields = true,
    };

    public static string Text(object? o) => o is string s ? s : JsonSerializer.Serialize(o, Opts);
}

public static class McpSchema
{
    public static JsonObject Of(params (string Name, string Type, string Desc, bool Required)[] ps)
    {
        var props = new JsonObject();
        var req = new JsonArray();
        foreach (var (n, t, d, r) in ps)
        {
            var p = new JsonObject { ["description"] = d };
            if (t.EndsWith("[]"))
            {
                p["type"] = "array";
                p["items"] = new JsonObject { ["type"] = t[..^2] };
            }
            else p["type"] = t;
            props[n] = p;
            if (r) req.Add(n);
        }
        return new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = req };
    }
}

/// <summary>MCP JSON-RPC (initialize · ping · tools/list · tools/call).</summary>
public sealed class McpRpc
{
    public const string Protocol = "2025-06-18";
    public const string Instructions =
        "맞춤돌봄도우미(맞돌도우미) 프로그램 도구. 저장·수정·삭제 도구는 먼저 미리보기 도구로 표를 만들어 직원에게 보여 주고, " +
        "직원이 '진행'이라고 하면 그 confirm_id 와 확인 내용(confirm)을 넣어 부른다. 어르신 개인정보는 이 PC 밖으로 보내지 않는다.";

    readonly Func<IReadOnlyList<McpTool>> _tools;

    public McpRpc(Func<IReadOnlyList<McpTool>> tools) => _tools = tools;

    public async Task<string?> HandleAsync(string body)
    {
        JsonObject? req;
        try
        {
            req = JsonNode.Parse(body) as JsonObject;
        }
        catch (JsonException)
        {
            return Error(null, -32700, "JSON 을 읽지 못했어요.");
        }
        if (req == null) return Error(null, -32600, "요청 형식이 아니에요.");
        var id = req["id"]?.DeepClone();
        var method = (string?)req["method"] ?? "";
        if (id == null) return null; // 알림(notification)은 답하지 않는다
        var prm = req["params"] as JsonObject ?? new JsonObject();
        switch (method)
        {
            case "initialize":
                return Ok(id, new JsonObject
                {
                    ["protocolVersion"] = (string?)prm["protocolVersion"] ?? Protocol,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "care-helper", ["version"] = AppInfo.AppVersion },
                    ["instructions"] = Instructions,
                });
            case "ping":
                return Ok(id, new JsonObject());
            case "tools/list":
                var arr = new JsonArray();
                foreach (var t in _tools())
                    arr.Add(new JsonObject
                    {
                        ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.InputSchema.DeepClone(),
                    });
                return Ok(id, new JsonObject { ["tools"] = arr });
            case "tools/call":
                var name = (string?)prm["name"] ?? "";
                var tool = _tools().FirstOrDefault(t => t.Name == name);
                if (tool == null) return Error(id, -32602, $"'{name}' 도구가 없어요.");
                var args = prm["arguments"] as JsonObject ?? new JsonObject();
                object? res;
                bool isErr = false;
                try
                {
                    res = await tool.Run(args);
                    if (res is McpFail f)
                    {
                        res = f.Message;
                        isErr = true;
                    }
                }
                catch (Exception e)
                {
                    res = $"도구 실행 중 문제가 생겼어요: {e.Message}";
                    isErr = true;
                }
                return Ok(id, new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = McpJson.Text(res) }),
                    ["isError"] = isErr,
                });
            default:
                return Error(id, -32601, $"'{method}' 는 지원하지 않아요.");
        }
    }

    static string Ok(JsonNode id, JsonNode result) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString(McpJson.Opts);

    static string Error(JsonNode? id, int code, string msg) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = msg } }
            .ToJsonString(McpJson.Opts);
}
