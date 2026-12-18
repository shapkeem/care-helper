using System.Text.Json.Nodes;
using CareHelper.Plan;

namespace CareHelper.Mcp;

public sealed partial class McpTools
{
    static bool IsConv(string n) => n.StartsWith("conv_");

    object ConvView(JobResult r) => r.View(new
    {
        done = r.Last<ConvDoneEv>("conv_done"),
        review = r.State == "question" ? r.Events.LastOrDefault(e => e.Name == "conv_review")?.Data : null,
        errors = r.State == "question" ? r.Events.LastOrDefault(e => e.Name == "conv_errors")?.Data : null,
        warns = r.Last<List<string>>("conv_warn"),
    });

    void AddConv()
    {
        Add("conv_info", "제공계획서 작업전/작업후 폴더, 원본 수, 명단 날짜, 올릴 파일", McpSchema.Of(), _ =>
        {
            var up = _api.ConvUploadInfo();
            return Task.FromResult<object?>(new { info = _api.GetConvInfo(), upload_file = up.File, upload_rows = up.Rows, upload_error = up.Error });
        });
        Add("conv_start", "제공계획서 변환 시작 (파일만 만든다, 사이트 저장 없음). 수정 제안(review)·오류(errors)가 나오면 question 상태로 멈춘다",
            McpSchema.Of(), async _ => ConvView(await _jobs.RunAsync("conv", IsConv, Busy("conv"), _api.ConvStart)));
        Add("conv_review_answer", "변환의 수정 제안에 답한다. apply: {pid: 넣을 값} (체크한 것만). 모두 건너뛰려면 apply 를 빈 객체로",
            McpSchema.Of(P("job_id", "string", "conv_start 의 작업 번호"), P("apply", "object", "{\"pid\": \"값\"}")), async a =>
            {
                var apply = new Dictionary<int, string>();
                if (a["apply"] is JsonObject o)
                    foreach (var (k, v) in o)
                    {
                        var pid = int.Parse(k);
                        var val = (string?)v ?? "";
                        if (_api.ConvCheckValue(pid, val) is string bad) return new McpFail($"{pid}: {bad}");
                        apply[pid] = val;
                    }
                _api.ConvReviewDone(apply);
                _api.Emit("conv_answered", null);
                return ConvView(await _jobs.ContinueAsync(S(a, "job_id")));
            });
        Add("conv_errors_answer",
            "변환 오류 파일에 답한다. files: [{id, how: merge(오류 줄 빼고 합침)|separate(따로 뺌), fixes: {오류번호: 값}}]. " +
            "값에 '그대로 하기'(기간 밖 날짜 그대로)·'이 줄 지우기'(똑같은 일정 두 번) 도 쓸 수 있다",
            McpSchema.Of(P("job_id", "string", "conv_start 의 작업 번호"), P("files", "array", "파일별 답")), async a =>
            {
                var ans = new Dictionary<int, ErrorAnswer>();
                var bad = new List<string>();
                foreach (var f in (a["files"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    int fid = (int)f["id"]!;
                    var ea = new ErrorAnswer { How = (string?)f["how"] == "merge" ? "merge" : "separate" };
                    if (f["fixes"] is JsonObject fx)
                        foreach (var (k, v) in fx)
                        {
                            int n = int.Parse(k);
                            var t = (string?)v ?? "";
                            if (_api.ConvCheckFix(fid, n, t) is string p) bad.Add($"파일 {fid} 오류 {n}: {p}");
                            else ea.Fixes[n] = t;
                        }
                    ans[fid] = ea;
                }
                if (bad.Count > 0) return new McpFail(string.Join("\n", bad));
                _api.ConvErrorsDone(ans);
                _api.Emit("conv_answered", null);
                return ConvView(await _jobs.ContinueAsync(S(a, "job_id")));
            });
        Add("conv_refresh_lists", "변환용 대상자·생활지원사 명단을 새로 받는다", McpSchema.Of(), async _ =>
            (await _jobs.RunAsync("lists", n => n == "conv_lists_done" || n == "conv_log", Busy("lists"), _api.ConvRefreshLists)).View());
        Add("conv_upload_preview", "올릴 파일 이름·줄 수를 보여 주고 확인번호를 만든다", McpSchema.Of(), _ =>
        {
            var (file, rows, err) = _api.ConvUploadInfo();
            if (err != null) return Task.FromResult<object?>(new McpFail(err));
            var id = _cf.Issue("conv_upload", file!, $"제공계획서 업로드 {file} ({rows}줄)");
            return Task.FromResult<object?>(new { confirm_id = id, file, rows, note = "올릴 줄의 지원사·날짜에 이미 있는 일정은 먼저 지우고 올려요." });
        });
        Add("conv_upload", "확인받은 파일을 맞광 일정실적업로드로 올린다 (그날 기존 일정을 지우고 올림)", McpSchema.Of(ConfirmId, ConfirmText), async a =>
        {
            var (file, fail) = Confirmed<string>(a, "conv_upload");
            if (fail != null) return fail;
            if (_api.ConvUploadInfo().File != file) return new McpFail("확인받은 뒤 올릴 파일이 바뀌었어요. 미리보기를 다시 해 주세요.");
            var r = await _jobs.RunAsync("conv", IsConv, Busy("conv"), () => _api.ConvUpload());
            return r.View(r.Last<UploadDoneEv>("conv_upload_done"));
        });
        Add("conv_delete_files", "이번 변환의 원본·결과 파일을 휴지통으로 (되돌릴 수 있음)", McpSchema.Of(ConfirmText), a =>
        {
            if (S(a, "confirm").Trim().Length == 0) return Task.FromResult<object?>(new McpFail("직원 확인(confirm)이 필요해요."));
            var m = _api.ConvDelete();
            WriteLog("conv_delete_files", S(a, "confirm"), m);
            return Task.FromResult<object?>(m);
        });
        Add("conv_clear_leftovers", "작업후 폴더의 이전 변환 파일을 휴지통으로", McpSchema.Of(ConfirmText), a =>
        {
            if (S(a, "confirm").Trim().Length == 0) return Task.FromResult<object?>(new McpFail("직원 확인(confirm)이 필요해요."));
            var m = _api.ConvClearLeftovers();
            WriteLog("conv_clear_leftovers", S(a, "confirm"), m);
            return Task.FromResult<object?>(m);
        });
    }
}
