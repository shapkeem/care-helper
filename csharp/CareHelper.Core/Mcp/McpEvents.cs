namespace CareHelper.Mcp;

public sealed record McpEvent(int Seq, string Name, object? Data);

/// <summary>Api 가 화면에 보내는 알림을 MCP 도구 결과용으로도 쌓아 둔다 (최근 5000개).</summary>
public sealed class McpEvents
{
    const int Keep = 5000;
    readonly object _gate = new();
    readonly List<McpEvent> _all = new();
    int _seq;

    public int Mark { get { lock (_gate) return _seq; } }

    public void Add(string name, object? data)
    {
        lock (_gate)
        {
            _all.Add(new McpEvent(++_seq, name, data));
            if (_all.Count > Keep) _all.RemoveRange(0, _all.Count - Keep);
        }
    }

    public List<McpEvent> Since(int mark, Func<string, bool>? filter = null)
    {
        lock (_gate) return _all.Where(e => e.Seq > mark && (filter == null || filter(e.Name))).ToList();
    }

    /// <summary>isEnd 인 알림이 오거나, idle 이 0.4초 넘게 참이면 true. timeout 이 지나면 false.</summary>
    public async Task<bool> WaitAsync(int mark, Func<McpEvent, bool> isEnd, Func<bool>? idle, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        DateTime? idleSince = null;
        while (true)
        {
            if (Since(mark).Any(isEnd)) return true;
            if (idle != null && idle())
            {
                idleSince ??= DateTime.UtcNow;
                if (DateTime.UtcNow - idleSince > TimeSpan.FromMilliseconds(400)) return true;
            }
            else idleSince = null;
            if (DateTime.UtcNow > end) return false;
            await Task.Delay(100);
        }
    }
}
