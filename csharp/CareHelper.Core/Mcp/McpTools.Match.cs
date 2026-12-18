namespace CareHelper.Mcp;

public sealed partial class McpTools
{
    void AddMatch()
    {
        Add("match_run", "신규 어르신마다 담당이 적고 동선 좋은 생활지원사 후보를 찾는다 (읽기, 배정 안 함)",
            McpSchema.Of(P("text", "string", "이름 한 줄, 주소 한 줄씩")), async a =>
            {
                var r = await _jobs.RunAsync("match", n => n.StartsWith("m_"), Busy("match"), () => _api.MatchRun(S(a, "text")),
                                             TimeSpan.FromMinutes(5));
                return r.View(r.Last<MatchDoneEv>("m_done"));
            });
        Add("match_set_exclude", "매칭 후보에서 뺄 생활지원사 이름들 저장 (설정만 바뀜)", McpSchema.Of(P("names", "string[]", "뺄 이름들")), a =>
        {
            _api.MatchSaveExclude(L(a, "names"));
            WriteLog("match_set_exclude", "직원 요청", "매칭 제외 명단 변경");
            return Task.FromResult<object?>(new { exclude = _api.MatchExclude() });
        });
    }
}
