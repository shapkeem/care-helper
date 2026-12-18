using CareHelper.Goodeos;

namespace CareHelper.Mcp;

public sealed partial class McpTools
{
    static bool IsToday(string n) => n.StartsWith("k_today") || n == "r_log" || n == "k_month_done";
    static bool IsDaily(string n) => n.StartsWith("check_") || n == "progress" || n.StartsWith("fill_");

    void AddToday()
    {
        Add("today_scan", "그날(기본 오늘) 끝난 일정 중 실적이 없거나 10분 넘게 다른 줄을 찾는다 (읽기)",
            McpSchema.Of(P("date", "string", "YYYY-MM-DD (비우면 오늘)", false)), async a =>
            {
                DateOnly? d = S(a, "date") is { Length: > 0 } s ? DateOnly.Parse(s) : null;
                var r = await _jobs.RunAsync("today", IsToday, Busy("today"), () => _api.TodayScan(d));
                var rows = r.Last<List<TodayRow>>("k_today");
                if (r.State != "done" || rows == null) return r.View();
                var id = _cf.Issue("today_fill", rows.Select(x => x.Id).ToList(), $"실적 {rows.Count}건 일정 시간으로 넣기");
                return r.View(new { confirm_id = id, rows });
            });
        Add("today_fill", "today_scan 의 줄에 일정 시간 그대로 실적을 넣는다. ids 를 주면 그 줄만",
            McpSchema.Of(ConfirmId, ConfirmText, P("ids", "integer[]", "넣을 줄 번호 (비우면 전부)", false)), async a =>
            {
                var (all, fail) = Confirmed<List<int>>(a, "today_fill");
                if (fail != null) return fail;
                var ids = Ints(a, "ids");
                if (ids.Count == 0) ids = all!;
                if (ids.Except(all!).Any()) return new McpFail("확인받은 표에 없는 줄 번호가 있어요.");
                var r = await _jobs.RunAsync("today", IsToday, Busy("today"), () => _api.TodayFill(ids));
                return r.View(r.Last<MsgEv>("k_today_done"));
            });
        Add("today_month_plan", "그 달 1일~오늘 끝난 일정 중 실적이 없거나 1분이라도 다른 것을 일정 시간으로 넣는 작업의 확인번호를 만든다",
            McpSchema.Of(P("date", "string", "그 달의 아무 날 YYYY-MM-DD")), a =>
            {
                var d = DateOnly.Parse(S(a, "date"));
                var id = _cf.Issue("today_month_fix", (object)d.ToString("yyyy-MM-dd"), $"{d.Month}월 전체 실적 점검·넣기");
                return Task.FromResult<object?>(new { confirm_id = id, plan = $"{d.Month}월 1일~오늘 끝난 일정 중 실적이 없거나 다른 것을 일정 시간으로 넣어요." });
            });
        Add("today_month_fix", "today_month_plan 으로 확인받은 달 전체 실적 점검·넣기", McpSchema.Of(ConfirmId, ConfirmText), async a =>
        {
            var (d, fail) = Confirmed<string>(a, "today_month_fix");
            if (fail != null) return fail;
            var r = await _jobs.RunAsync("today", IsToday, Busy("today"), () => _api.TodayMonthFix(DateOnly.Parse(d!)));
            return r.View(r.Last<MsgEv>("k_month_done"));
        });
        Add("daily_check", "일일실적 점검: 오늘 실적이 없는 이용자·장기부재인데 실적 있는 사람 (읽기)", McpSchema.Of(), async _ =>
        {
            var r = await _jobs.RunAsync("daily", IsDaily, Busy("daily"), _api.Check);
            var d = r.Last<CheckDoneEv>("check_done");
            if (r.State != "done" || d == null) return r.View(r.Events.LastOrDefault(e => e.Name == "check_error")?.Data);
            var missing = d.Rows.Where(x => x.Kind == "missing").Select(x => x.Idx).ToList();
            var id = _cf.Issue("daily_fill", missing, $"오늘 실적 없는 {missing.Count}명 실적 넣기");
            return r.View(new { confirm_id = id, result = d });
        });
        Add("daily_fill", "daily_check 의 실적 없는 사람에게 실적을 넣는다. idx 를 주면 그 사람만",
            McpSchema.Of(ConfirmId, ConfirmText, P("idx", "integer[]", "넣을 사람 번호 (비우면 전부)", false)), async a =>
            {
                var (all, fail) = Confirmed<List<int>>(a, "daily_fill");
                if (fail != null) return fail;
                var idx = Ints(a, "idx");
                if (idx.Except(all!).Any()) return new McpFail("확인받은 표에 없는 번호가 있어요.");
                if (idx.Count == 0)
                {
                    var r = await _jobs.RunAsync("daily", IsDaily, Busy("daily"), () => _api.FillAll() is string s ? s : null);
                    return r.View(r.Events.Where(e => e.Name == "fill_done" || e.Name == "fill_all_done").Select(e => e.Data).ToList());
                }
                var done = new List<object?>();
                foreach (var i in idx)
                {
                    var r = await _jobs.RunAsync("daily", IsDaily, Busy("daily"), () => _api.Fill(i));
                    done.Add(r.Last<FillDoneEv>("fill_done") ?? (object?)r.Error);
                }
                return new { state = "done", data = done };
            });
    }
}
