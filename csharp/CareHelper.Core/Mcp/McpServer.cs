using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace CareHelper.Mcp;

/// <summary>이 PC 안에서만 여는 MCP 주소 (http://localhost:포트/mcp). 토큰이 맞아야 받는다.</summary>
public sealed class McpServer : IDisposable
{
    readonly McpRpc _rpc;
    readonly string _cfg;
    HttpListener? _http;

    public int Port { get; private set; }
    public string Token { get; }
    public string Url => $"http://localhost:{Port}/mcp";

    public string ClaudeAddCommand =>
        $"claude mcp add --scope user --transport http care-helper {Url} --header \"Authorization: Bearer {Token}\"";

    public McpServer(McpRpc rpc, string configPath, int basePort = 47821)
    {
        _rpc = rpc;
        _cfg = configPath;
        JsonObject? saved = null;
        try
        {
            if (File.Exists(_cfg)) saved = JsonNode.Parse(File.ReadAllText(_cfg)) as JsonObject;
        }
        catch
        {
        }
        Token = (string?)saved?["token"] is { Length: >= 32 } t ? t : Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        Port = (int?)saved?["port"] ?? basePort;
    }

    public void Start()
    {
        Exception? last = null;
        for (int p = Port; p < Port + 11; p++)
        {
            var h = new HttpListener();
            h.Prefixes.Add($"http://localhost:{p}/");
            try
            {
                h.Start();
            }
            catch (HttpListenerException e)
            {
                last = e;
                h.Close();
                continue;
            }
            _http = h;
            Port = p;
            Save();
            _ = Task.Run(LoopAsync);
            return;
        }
        throw new InvalidOperationException($"MCP 주소를 열지 못했어요: {last?.Message}");
    }

    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_cfg)!);
        File.WriteAllText(_cfg, new JsonObject { ["port"] = Port, ["token"] = Token }.ToJsonString());
    }

    async Task LoopAsync()
    {
        while (_http is { IsListening: true } h)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await h.GetContextAsync();
            }
            catch
            {
                return;
            }
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    async Task HandleAsync(HttpListenerContext ctx)
    {
        var res = ctx.Response;
        try
        {
            if (ctx.Request.Url?.AbsolutePath.TrimEnd('/') != "/mcp")
            {
                res.StatusCode = 404;
                return;
            }
            if (ctx.Request.Headers["Authorization"] != $"Bearer {Token}")
            {
                res.StatusCode = 401;
                return;
            }
            if (ctx.Request.HttpMethod != "POST")
            {
                res.StatusCode = 405;
                return;
            }
            string body;
            using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) body = await r.ReadToEndAsync();
            var answer = await _rpc.HandleAsync(body);
            if (answer == null)
            {
                res.StatusCode = 202;
                return;
            }
            var bytes = Encoding.UTF8.GetBytes(answer);
            res.StatusCode = 200;
            res.ContentType = "application/json; charset=utf-8";
            await res.OutputStream.WriteAsync(bytes);
        }
        catch
        {
            res.StatusCode = 500;
        }
        finally
        {
            try { res.Close(); } catch { }
        }
    }

    public void Dispose()
    {
        try { _http?.Stop(); _http?.Close(); } catch { }
        _http = null;
    }
}
