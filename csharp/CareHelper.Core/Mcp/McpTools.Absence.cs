using System.Text.Json.Nodes;
using CareHelper.Goodeos;

namespace CareHelper.Mcp;

public sealed partial class McpTools
{
    sealed record AbsAction(string Key, string Action, JsonObject Args);
    readonly Dictionary<string, AbsPerson> _absPeople = new();
    readonly Dictionary<string, AbsReport> _absReports = new();
    static string AbsKey(AbsPerson p) => $"{p.Name}|{p.Birth}";
    static bool IsAbs(string n) => n.StartsWith("a_");

    static object RepView(AbsReport r) => new
    {
        key = AbsKey(r.P), person = r.P, scare_error = r.ScareError, scare = r.Scare,
        rows = r.Rows.Select((x, i) => new { row = i, x.From, x.To, kind = x.Kind, reason = x.Reason, x.Seq }).ToList(),
        items = r.Items.Select((x, i) => new
        {
            item = i, goodeos = x.G, scare = x.S, x.Issues, results = x.Results, x.Same, x.NotInScare, x.NotInGoodeos, x.ReasonDiff,
        }).ToList(),
    };

    void AddAbsence()
    {
        Add("absence_find", "이름으로 맞광 대상자를 찾는다 (동명이인이면 여러 명). 결과의 key 로 absence_load",
            McpSchema.Of(P("names", "string[]", "어르신 이름들")), async a =>
            {
                var r = await _jobs.RunAsync("absence", IsAbs, Busy("absence"), () => _api.AbsFind(L(a, "names")));
                var f = r.Last<AbsFoundEv>("a_found");
                if (f == null) return r.View();
                lock (_absPeople)
                    foreach (var p in f.Found.Values.SelectMany(x => x)) _absPeople[AbsKey(p)] = p;
                return r.View(new { error = f.Error, found = f.Found.ToDictionary(k => k.Key, k => k.Value.Select(p => new { key = AbsKey(p), p }).ToList()) });
            });
        Add("absence_load", "고른 분들의 맞광 계약이력·장기부재 기간 실적·s-care 중지이력을 읽어 맞춰 본다 (읽기)",
            McpSchema.Of(P("keys", "string[]", "absence_find 의 key 들")), async a =>
            {
                List<AbsPerson> ps;
                lock (_absPeople) ps = L(a, "keys").Where(_absPeople.ContainsKey).Select(k => _absPeople[k]).ToList();
                if (ps.Count == 0) return new McpFail("먼저 absence_find 로 찾아 주세요.");
                var r = await _jobs.RunAsync("absence", IsAbs, Busy("absence"), () => _api.AbsLoad(ps));
                var reps = r.Events.Where(e => e.Name == "a_report").Select(e => (AbsReport)e.Data!).ToList();
                lock (_absReports) foreach (var x in reps) _absReports[AbsKey(x.P)] = x;
                return r.View(reps.Select(RepView).ToList());
            });
        Add("absence_plan",
            "한 분에 대한 고치기 계획을 만들고 확인번호를 준다. action: fix_reason{row,reason} · fix_period{row,from,to} · delete_results{item,results:[번호]} · " +
            "insert_goodeos{item} · add_new{from,to,reason,goodeos,scare} · fill_scare{row} · scare_resume{item}",
            McpSchema.Of(P("key", "string", "absence_load 의 key"), P("action", "string", "할 일"), P("args", "object", "할 일에 필요한 값")), a =>
            {
                AbsReport? rep;
                lock (_absReports) _absReports.TryGetValue(S(a, "key"), out rep);
                if (rep == null) return Task.FromResult<object?>(new McpFail("먼저 absence_load 로 읽어 주세요."));
                var args = a["args"] as JsonObject ?? new JsonObject();
                string act = S(a, "action");
                List<string> steps;
                string? refuse = null;
                switch (act)
                {
                    case "fix_reason":
                        (steps, refuse) = Absence.FixPlan(rep.Rows, rep.Rows[(int)args["row"]!], S(args, "reason"));
                        break;
                    case "fix_period":
                        var pp = Absence.PeriodPlan(rep.Rows, rep.Rows[(int)args["row"]!], S(args, "from"), S(args, "to"));
                        (steps, refuse) = (pp.Steps, pp.Refuse);
                        break;
                    case "add_new":
                        var ip = Absence.InsertPlan(rep.Rows, S(args, "from"), S(args, "to"), S(args, "reason"));
                        (steps, refuse) = (ip.Steps, ip.Refuse);
                        break;
                    case "delete_results":
                        var it = rep.Items[(int)args["item"]!];
                        steps = Ints(args, "results").Select(i => it.Results[i]).Select(x => $"실적 삭제: {x.Date} {x.Svc} {x.Start}~{x.End} {x.Worker}").ToList();
                        break;
                    case "insert_goodeos":
                        var s = rep.Items[(int)args["item"]!].S;
                        steps = new() { $"맞광에 장기부재 넣기: {s?.From}~{s?.To} {s?.Reason}" };
                        break;
                    case "fill_scare":
                        var g = rep.Rows[(int)args["row"]!];
                        steps = new() { $"s-care 중지이력 넣기: {g.From}~{g.To} {g.Reason}" };
                        break;
                    case "scare_resume":
                        var st = rep.Items[(int)args["item"]!].S;
                        steps = new() { $"s-care 재개 넣기: {st?.From}~{st?.To}" };
                        break;
                    default:
                        return Task.FromResult<object?>(new McpFail("모르는 action 이에요."));
                }
                if (refuse != null) return Task.FromResult<object?>(new McpFail(refuse));
                var id = _cf.Issue("absence_run", new AbsAction(S(a, "key"), act, args), $"{rep.P.Name} 장기부재 {act}: {string.Join(" / ", steps)}");
                return Task.FromResult<object?>(new { confirm_id = id, person = rep.P.Name, steps });
            });
        Add("absence_run", "absence_plan 으로 확인받은 고치기를 한다 (맞광·s-care 저장)", McpSchema.Of(ConfirmId, ConfirmText), async a =>
        {
            var (x, fail) = Confirmed<AbsAction>(a, "absence_run");
            if (fail != null) return fail;
            AbsReport rep;
            lock (_absReports) rep = _absReports[x!.Key];
            var g = x.Args;
            Func<string?> start = x.Action switch
            {
                "fix_reason" => () => _api.AbsFixGoodeos(rep, rep.Rows[(int)g["row"]!], S(g, "reason")),
                "fix_period" => () => _api.AbsFixPeriod(rep, rep.Rows[(int)g["row"]!], S(g, "from"), S(g, "to")),
                "add_new" => () => _api.AbsAddNew(rep, S(g, "from"), S(g, "to"), S(g, "reason"), (bool?)g["goodeos"] ?? true, (bool?)g["scare"] ?? false),
                "delete_results" => () => _api.AbsDeleteResults(rep, Ints(g, "results").Select(i => rep.Items[(int)g["item"]!].Results[i]).ToList()),
                "insert_goodeos" => () => _api.AbsInsertGoodeos(rep, rep.Items[(int)g["item"]!].S!),
                "fill_scare" => () => _api.AbsFillScare(rep, rep.Rows[(int)g["row"]!]),
                _ => () => _api.AbsScareResume(rep, rep.Items[(int)g["item"]!].S!),
            };
            var r = await _jobs.RunAsync("absence", IsAbs, Busy("absence"), start);
            var neu = r.Events.Where(e => e.Name == "a_report").Select(e => (AbsReport)e.Data!).LastOrDefault();
            if (neu != null) lock (_absReports) _absReports[AbsKey(neu.P)] = neu;
            return r.View(new { result = r.Last<AbsFixDoneEv>("a_fix_done"), report = neu == null ? null : RepView(neu) });
        });
    }
}
