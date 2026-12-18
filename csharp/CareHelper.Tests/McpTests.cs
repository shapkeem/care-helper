using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using CareHelper;
using CareHelper.Mcp;


public class McpEventsTests
{
    [Fact]
    public void SinceFiltersByMarkAndName()
    {
        var ev = new McpEvents();
        ev.Add("k_log", "a");
        int mark = ev.Mark;
        ev.Add("k_log", "b");
        ev.Add("conv_log", "c");
        var got = ev.Since(mark, n => n.StartsWith("k_"));
        Assert.Single(got);
        Assert.Equal("b", got[0].Data);
    }

    [Fact]
    public async Task WaitEndsOnEndEvent()
    {
        var ev = new McpEvents();
        int mark = ev.Mark;
        _ = Task.Run(async () => { await Task.Delay(150); ev.Add("k_done", null); });
        Assert.True(await ev.WaitAsync(mark, e => e.Name == "k_done", null, TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task WaitEndsWhenIdle()
    {
        var ev = new McpEvents();
        Assert.True(await ev.WaitAsync(ev.Mark, _ => false, () => true, TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task WaitTimesOut()
    {
        var ev = new McpEvents();
        Assert.False(await ev.WaitAsync(ev.Mark, _ => false, () => false, TimeSpan.FromMilliseconds(300)));
    }
}
public class McpConfirmTests
{
    [Fact]
    public void TakeNeedsSameToolConfirmTextAndOnlyOnce()
    {
        var c = new McpConfirm();
        var id = c.Issue("kakao_run", new List<int> { 1 }, "1건");
        Assert.NotNull(c.Take<List<int>>(id, "kakao_run", "").Error);          // 확인 문구 없음
        var ok = c.Take<List<int>>(id, "kakao_run", "진행");
        Assert.Null(ok.Error);
        Assert.Equal(new List<int> { 1 }, ok.Payload);
        Assert.NotNull(c.Take<List<int>>(id, "kakao_run", "진행").Error);      // 두 번은 안 됨
    }

    [Fact]
    public void TakeRefusesOtherToolAndExpired()
    {
        var c = new McpConfirm();
        var id = c.Issue("conv_upload", "파일", "파일");
        Assert.NotNull(c.Take<string>(id, "kakao_run", "진행").Error);
        var t = DateTime.Now;
        c.Now = () => t;
        var id2 = c.Issue("conv_upload", "파일", "파일");
        c.Now = () => t.AddMinutes(31);
        Assert.NotNull(c.Take<string>(id2, "conv_upload", "진행").Error);
    }

    [Fact]
    public void EditTakeNeedsNoConfirmText()
    {
        var c = new McpConfirm();
        var id = c.Issue("kakao_run", "x", "x");
        Assert.Null(c.Take<string>(id, "kakao_run", null, needConfirm: false).Error);
    }
}

public class McpRpcTests
{
    static McpRpc Rpc() => new(() => new List<McpTool>
    {
        new("echo", "되돌려 줌", McpSchema.Of(("text", "string", "글", true)), a => Task.FromResult<object?>(new { got = (string?)a["text"] })),
        new("bad", "실패", McpSchema.Of(), _ => Task.FromResult<object?>(new McpFail("안 돼요"))),
    });

    static JsonNode Call(string body) => JsonNode.Parse(Rpc().HandleAsync(body).Result!)!;

    [Fact]
    public void InitializeAndList()
    {
        var r = Call("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}""");
        Assert.Equal("care-helper", (string?)r["result"]!["serverInfo"]!["name"]);
        var l = Call("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        Assert.Equal(2, l["result"]!["tools"]!.AsArray().Count);
    }

    [Fact]
    public void CallToolReturnsTextAndErrors()
    {
        var r = Call("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"echo","arguments":{"text":"홍길순"}}}""");
        Assert.Contains("홍길순", (string?)r["result"]!["content"]![0]!["text"]);
        Assert.False((bool)r["result"]!["isError"]!);
        var b = Call("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"bad","arguments":{}}}""");
        Assert.True((bool)b["result"]!["isError"]!);
        var u = Call("""{"jsonrpc":"2.0","id":5,"method":"nope"}""");
        Assert.Equal(-32601, (int)u["error"]!["code"]!);
    }

    [Fact]
    public void NotificationGetsNoReply()
    {
        Assert.Null(Rpc().HandleAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""").Result);
    }
}

public class McpServerTests
{
    [Fact]
    public async Task NeedsTokenAndAnswers()
    {
        var cfg = Path.Combine(Path.GetTempPath(), $"mcp_{Guid.NewGuid():N}.json");
        var rpc = new McpRpc(() => new List<McpTool>());
        using var srv = new McpServer(rpc, cfg, 48100 + Random.Shared.Next(800));
        srv.Start();
        using var http = new HttpClient();
        var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", System.Text.Encoding.UTF8, "application/json");
        var no = await http.PostAsync(srv.Url, body);
        Assert.Equal(HttpStatusCode.Unauthorized, no.StatusCode);
        var req = new HttpRequestMessage(HttpMethod.Post, srv.Url)
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", srv.Token);
        var ok = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("\"result\"", await ok.Content.ReadAsStringAsync());
        // 다시 켜도 같은 토큰
        var token = srv.Token;
        srv.Dispose();
        using var again = new McpServer(rpc, cfg, srv.Port);
        Assert.Equal(token, again.Token);
        File.Delete(cfg);
    }
}
public class McpJobTests
{
    [Fact]
    public async Task JobReturnsEventsAndQuestion()
    {
        var ev = new McpEvents();
        bool busy = false;
        var jobs = new McpJobs(ev);
        var r = await jobs.RunAsync("kakao", n => n.StartsWith("k_"), () => busy, () =>
        {
            busy = true;
            _ = Task.Run(async () =>
            {
                await Task.Delay(100);
                ev.Add("k_log", "읽는 중");
                ev.Add("k_question", new QuestionEv("서비스 종류?", new() { ("방문", "") }));
            });
            return null;
        }, TimeSpan.FromSeconds(3));
        Assert.Equal("question", r.State);
        Assert.NotNull(r.JobId);
        Assert.Contains(r.Events, e => e.Name == "k_log");
    }

    [Fact]
    public async Task JobStartErrorIsReturned()
    {
        var jobs = new McpJobs(new McpEvents());
        var r = await jobs.RunAsync("kakao", _ => true, () => false, () => "이미 진행 중이에요.", TimeSpan.FromSeconds(1));
        Assert.Equal("refused", r.State);
        Assert.Equal("이미 진행 중이에요.", r.Error);
    }
}
