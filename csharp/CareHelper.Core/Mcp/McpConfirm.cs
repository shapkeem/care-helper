using System.Security.Cryptography;

namespace CareHelper.Mcp;

/// <summary>미리보기 도구가 만든 내용에 확인번호를 붙여 둔다. 저장 도구는 이 번호의 내용만 저장한다 (한 번, 30분).</summary>
public sealed class McpConfirm
{
    sealed record Entry(string Tool, object Payload, string Summary, DateTime At);

    public static readonly TimeSpan Life = TimeSpan.FromMinutes(30);
    public Func<DateTime> Now = () => DateTime.Now;
    readonly object _gate = new();
    readonly Dictionary<string, Entry> _m = new();

    public string Issue(string tool, object payload, string summary)
    {
        const string abc = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        lock (_gate)
        {
            string id;
            do id = new string(Enumerable.Range(0, 6).Select(_ => abc[RandomNumberGenerator.GetInt32(abc.Length)]).ToArray());
            while (_m.ContainsKey(id));
            _m[id] = new Entry(tool, payload, summary, Now());
            return id;
        }
    }

    public (T? Payload, string? Summary, string? Error) Take<T>(string? id, string tool, string? confirm, bool needConfirm = true) where T : class
    {
        if (needConfirm && string.IsNullOrWhiteSpace(confirm))
            return (null, null, "직원이 '진행'이라고 확인한 내용을 confirm 에 넣어야 해요. 표를 보여 주고 확인을 받아 주세요.");
        Entry? e;
        lock (_gate)
        {
            if (id == null || !_m.Remove(id.Trim().ToUpperInvariant(), out e))
                return (null, null, "확인번호가 없거나 이미 썼어요. 미리보기 도구를 다시 불러 표를 보여 주세요.");
        }
        if (e.Tool != tool) return (null, null, $"이 확인번호는 {e.Tool} 용이에요.");
        if (Now() - e.At > Life) return (null, null, "확인번호가 30분이 지나 만료됐어요. 미리보기를 다시 해 주세요.");
        if (e.Payload is not T t) return (null, null, "확인번호의 내용이 이 도구와 맞지 않아요.");
        return (t, e.Summary, null);
    }
}
