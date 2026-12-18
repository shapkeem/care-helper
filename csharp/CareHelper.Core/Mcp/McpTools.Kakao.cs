using System.Text.Json.Nodes;
using CareHelper.Kakao;

namespace CareHelper.Mcp;

public sealed partial class McpTools
{
    static bool IsKakao(string n) => n.StartsWith("k_") && !n.StartsWith("k_today") && n != "k_month_done" && n != "k_lists_done";

    static object RowView(ReviewRow r) => new
    {
        id = r.Id, ic = r.Ic, person = r.Person, date = r.Date, time = r.Time, kind = r.Kind, action = r.Action,
        status = r.Status, note = r.Note, @checked = r.Checked, source = r.Source,
    };

    object KakaoTable(List<ReviewRow> rows)
    {
        var id = _cf.Issue("kakao_run", rows, $"카톡 요청 {rows.Count(r => r.Checked)}건 처리");
        return new { confirm_id = id, rows = rows.Select(RowView).ToList() };
    }

    void AddKakao()
    {
        Add("kakao_read", "카톡 글을 읽어 할 일 표를 만든다 (사이트에 저장 안 함). 표를 직원에게 보여 주고 '진행'이면 kakao_run",
            McpSchema.Of(P("text", "string", "생활지원사가 보낸 카톡 글 (여러 개 붙여도 됨)")), async a =>
            {
                var r = await _jobs.RunAsync("kakao", IsKakao, Busy("kakao"), () => _api.KakaoStart(S(a, "text")));
                var rows = r.Last<KakaoRows>("k_rows");
                if (r.State != "done" || rows == null) return r.View();
                return r.View(KakaoTable(rows.Rows.Select(x => x.Clone()).ToList()));
            });
        Add("kakao_edit", "kakao_read 표의 줄을 고친다 (저장 안 함). 새 confirm_id 를 준다. field: ic · person · date · time · kind · action · checked",
            McpSchema.Of(ConfirmId, P("id", "integer", "줄 번호"), P("field", "string", "고칠 칸"), P("value", "string", "새 값")), a =>
            {
                var (rows, _, err) = _cf.Take<List<ReviewRow>>(S(a, "confirm_id"), "kakao_run", null, needConfirm: false);
                if (err != null) return Task.FromResult<object?>(new McpFail(err));
                var row = rows!.FirstOrDefault(x => x.Id == (int)a["id"]!);
                if (row == null) return Task.FromResult<object?>(new McpFail("그 줄이 없어요."));
                var v = S(a, "value");
                switch (S(a, "field"))
                {
                    case "ic": row.Ic = v; break;
                    case "person": row.Person = v; break;
                    case "date": row.Date = v; break;
                    case "time": row.Time = v; break;
                    case "kind": row.Kind = v; break;
                    case "action": row.Action = v; break;
                    case "checked": row.Checked = v == "true"; break;
                    default: return Task.FromResult<object?>(new McpFail("그 칸은 고칠 수 없어요."));
                }
                return Task.FromResult<object?>(KakaoTable(rows));
            });
        Add("kakao_run", "확인받은 표대로 맞광에 일정 등록·수정·삭제·실적·대직을 한다", McpSchema.Of(ConfirmId, ConfirmText), async a =>
        {
            var (rows, fail) = Confirmed<List<ReviewRow>>(a, "kakao_run");
            if (fail != null) return fail;
            var r = await _jobs.RunAsync("kakao", IsKakao, Busy("kakao"), () => _api.KakaoRun(rows!));
            return r.View(r.Events.Where(e => e.Name == "k_row").Select(e => e.Data).ToList());
        });
        Add("kakao_refresh_lists", "맞광 대상자·생활지원사 명단을 새로 받는다 (담당이 바뀌었을 때)", McpSchema.Of(), async _ =>
            (await _jobs.RunAsync("lists", n => n == "k_lists_done" || n == "k_log", Busy("lists"), _api.KakaoRefreshLists)).View());
    }
}
