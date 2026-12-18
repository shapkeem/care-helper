using CareHelper.Scare;

namespace CareHelper.Mcp;

public sealed partial class McpTools
{
    sealed record ScareJob(string Text, string Group, string Planner, bool Other);
    sealed record CounselJob(List<(string Name, string Hour)> Rows, string Counselor);
    List<DocPerson> _docs = new();

    void AddScare()
    {
        Add("scare_open", "s-care 크롬을 열고 로그인 상태 확인", McpSchema.Of(), async _ =>
            (await _jobs.RunAsync("scare", n => n == "s_msg", Busy("scare"), _api.ScareOpen)).View());
        Add("scare_plan_preview", "서비스 제공계획 입력할 어르신 목록을 보여 주고 확인번호를 만든다 (저장 안 함)",
            McpSchema.Of(P("text", "string", "어르신 이름들"), P("group", "string", "일반 또는 중점", false),
                         P("planner", "string", "계획자 이름 (비우면 저장된 값)", false), P("other", "boolean", "다른 기관 계획자", false)), a =>
            {
                var (sp, so, sg) = _api.ScareInfo();
                var job = new ScareJob(S(a, "text"), S(a, "group") is { Length: > 0 } g ? g : sg,
                                       S(a, "planner") is { Length: > 0 } p ? p : sp, (bool?)a["other"] ?? so);
                List<(string, string)> people;
                try
                {
                    people = ScarePlan.ParsePeople(job.Text, job.Group);
                }
                catch (ArgumentException e)
                {
                    return Task.FromResult<object?>(new McpFail(e.Message));
                }
                if (job.Planner.Length == 0) return Task.FromResult<object?>(new McpFail("계획자 이름이 필요해요."));
                var id = _cf.Issue("scare_plan_run", job, $"s-care 서비스 제공계획 {people.Count}명 입력 (계획자 {job.Planner})");
                return Task.FromResult<object?>(new { confirm_id = id, planner = job.Planner, other = job.Other,
                                                      people = people.Select(x => new { name = x.Item1, group = x.Item2 }).ToList() });
            });
        Add("scare_plan_run", "확인받은 어르신들의 서비스 제공계획을 s-care 에 입력", McpSchema.Of(ConfirmId, ConfirmText), async a =>
        {
            var (j, fail) = Confirmed<ScareJob>(a, "scare_plan_run");
            if (fail != null) return fail;
            string? err = null;
            var r = await _jobs.RunAsync("scare", n => n.StartsWith("s_"), Busy("scare"), () =>
            {
                err = _api.ScareStart(j!.Text, j.Group, j.Planner, j.Other).Error;
                return err;
            });
            return r.View(new { rows = r.Events.Where(e => e.Name == "s_row").Select(e => e.Data).ToList(), done = r.Last<DoneEv>("s_done") });
        });
        Add("counsel_add_files", "상담지 엑셀(파일 또는 폴더 경로)을 읽어 목록에 넣는다", McpSchema.Of(P("paths", "string[]", "파일·폴더 경로")), a =>
        {
            var (rows, errors) = _api.CounselAdd(L(a, "paths"));
            return Task.FromResult<object?>(new { rows, errors });
        });
        Add("counsel_rows", "읽어 둔 상담지 목록", McpSchema.Of(), _ => Task.FromResult<object?>(_api.CounselRows()));
        Add("counsel_remove", "상담지 목록에서 뺀다 (name 비우면 전부)", McpSchema.Of(P("name", "string", "어르신 이름", false)), a =>
            Task.FromResult<object?>(_api.CounselRemove(S(a, "name") is { Length: > 0 } n ? n : null)));
        Add("counsel_preview", "상담지 입력 내용(어르신·시각·상담자)을 보여 주고 확인번호를 만든다",
            McpSchema.Of(P("hours", "object", "{\"이름\": \"시각 예 10\"} (목록 순서대로)"), P("counselor", "string", "상담자 (비우면 저장된 값)", false)), a =>
            {
                var hours = a["hours"] as System.Text.Json.Nodes.JsonObject ?? new();
                var rows = _api.CounselRows().Select(r => (r.Name, Hour: (string?)hours[r.Name] ?? "")).ToList();
                if (rows.Any(r => r.Hour.Length == 0)) return Task.FromResult<object?>(new McpFail("모든 어르신의 상담 시각이 필요해요."));
                var c = S(a, "counselor") is { Length: > 0 } x ? x : _api.CounselorSaved();
                if (c.Length == 0) return Task.FromResult<object?>(new McpFail("상담자 이름이 필요해요."));
                var id = _cf.Issue("counsel_run", new CounselJob(rows, c), $"s-care 상담지 {rows.Count}명 입력 (상담자 {c})");
                return Task.FromResult<object?>(new { confirm_id = id, counselor = c, rows = rows.Select(r => new { r.Name, r.Hour }).ToList() });
            });
        Add("counsel_run", "확인받은 상담지를 s-care 에 입력", McpSchema.Of(ConfirmId, ConfirmText), async a =>
        {
            var (j, fail) = Confirmed<CounselJob>(a, "counsel_run");
            if (fail != null) return fail;
            var r = await _jobs.RunAsync("scare", n => n.StartsWith("cs_"), Busy("scare"), () => _api.CounselStart(j!.Rows, j.Counselor).Error);
            return r.View(new { rows = r.Events.Where(e => e.Name == "cs_row").Select(e => e.Data).ToList(), done = r.Last<DoneEv>("cs_done") });
        });
        Add("docs_info", "서류 저장 폴더와 받을 서류 종류", McpSchema.Of(), _ =>
        {
            var (root, kinds) = _api.DocsInfo();
            return Task.FromResult<object?>(new { root, kinds, all_kinds = ScareDocs.Kinds });
        });
        Add("docs_load", "s-care 서비스상태관리 명단을 받는다 (읽기)", McpSchema.Of(), async _ =>
        {
            var r = await _jobs.RunAsync("scare", n => n.StartsWith("d_"), Busy("scare"), _api.DocsLoad);
            var list = r.Last<List<DocPerson>>("d_list");
            if (list != null) _docs = list;
            return r.View(list?.Select((p, i) => new { idx = i, p }).ToList());
        });
        Add("docs_download", "고른 어르신의 서류를 PDF 로 내려받는다 (사이트는 안 바뀜, 파일만 생김)",
            McpSchema.Of(P("idx", "integer[]", "docs_load 의 번호들"), P("kinds", "string[]", "받을 서류 (비우면 저장된 값)", false),
                         P("root", "string", "저장 폴더 (비우면 저장된 값)", false)), async a =>
            {
                var (root0, kinds0) = _api.DocsInfo();
                var people = Ints(a, "idx").Where(i => i >= 0 && i < _docs.Count).Select(i => _docs[i]).ToList();
                var kinds = L(a, "kinds") is { Count: > 0 } k ? k : kinds0;
                var root = S(a, "root") is { Length: > 0 } rt ? rt : root0;
                var r = await _jobs.RunAsync("scare", n => n.StartsWith("d_"), Busy("scare"), () => _api.DocsStart(people, kinds, root));
                return r.View(new { rows = r.Events.Where(e => e.Name == "d_row").Select(e => e.Data).ToList(), done = r.Last<DoneEv>("d_done") });
            });
    }
}
