using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace CareHelper.Browser;

/// <summary>자동화용 크롬이 얼어 있는지 보고 (탭이 스크립트를 못 돌리면 Playwright 연결이 3분 기다리다 실패한다), 끌 때 쓴다.</summary>
public static class ChromeHealth
{
    /// <summary>탭마다 '1'을 계산시켜 본다. 하나라도 8초 안에 답이 없으면 false. 확인 자체를 못 하면 true (멈췄다고 단정하지 않음).</summary>
    public static async Task<bool> RespondsAsync(string cdpUrl)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var list = JsonDocument.Parse(await http.GetStringAsync(cdpUrl + "/json"));
            foreach (var p in list.RootElement.EnumerateArray())
            {
                if (p.GetProperty("type").GetString() != "page" || !p.TryGetProperty("webSocketDebuggerUrl", out var wsUrl)) continue;
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                using var ws = new ClientWebSocket();
                try
                {
                    await ws.ConnectAsync(new Uri(wsUrl.GetString()!), cts.Token);
                    var msg = Encoding.UTF8.GetBytes("{\"id\":1,\"method\":\"Runtime.evaluate\",\"params\":{\"expression\":\"1\"}}");
                    await ws.SendAsync(msg, WebSocketMessageType.Text, true, cts.Token);
                    var buf = new byte[8192];
                    while (true)
                    {
                        var r = await ws.ReceiveAsync(buf, cts.Token);
                        if (Encoding.UTF8.GetString(buf, 0, r.Count).Contains("\"id\":1")) break;
                    }
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }
            return true;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>그 포트를 잡고 있는 크롬을 끈다 (적어 둔 번호는 크롬이 다시 뜨면 달라져서 포트로 찾는다).</summary>
    public static void KillPortOwner(int port, Process? fallback = null)
    {
        var pid = PortOwner(port);
        if (pid == 0 && fallback is { HasExited: false }) pid = fallback.Id;
        if (pid == 0) return;
        try
        {
            using var proc = Process.GetProcessById(pid);
            if (!proc.ProcessName.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return;
            using var k = Process.Start(new ProcessStartInfo("taskkill", $"/F /T /PID {pid}")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true });
            k?.WaitForExit(5000);
        }
        catch
        {
        }
    }

    /// <summary>127.0.0.1:port 를 듣고 있는 프로세스 번호 (netstat). 못 찾으면 0.</summary>
    public static int PortOwner(int port)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("netstat", "-ano -p TCP")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            foreach (var line in text.Split('\n'))
            {
                var t = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (t.Length >= 5 && t[1].EndsWith(":" + port) && t[3] == "LISTENING" && int.TryParse(t[4], out var pid)) return pid;
            }
        }
        catch
        {
        }
        return 0;
    }
}
