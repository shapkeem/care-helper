using System.Text.Json.Nodes;
using CareHelper.Browser;
using CareHelper.Goodeos;

namespace CareHelper;

public sealed record MatchDoneEv(List<MatchResult> Results, string? Error);

/// <summary>신규 매칭 화면이 부르는 기능. 읽기만 한다 (맞광에 배정하지 않음).</summary>
public sealed partial class Api
{
    public static readonly string[] MatchExcludeDefault = { };

    public List<string> MatchExclude()
    {
        var s = Settings.Load();
        if (s["match_exclude"] is JsonArray a) return a.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList();
        return MatchExcludeDefault.ToList();
    }

    public void MatchSaveExclude(List<string> names) =>
        Settings.Save(("match_exclude", new JsonArray(names.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray())));

    /// <summary>붙여 넣은 글의 신규 어르신마다 후보 지원사를 찾는다. 끝나면 m_done(MatchDoneEv).</summary>
    public string? MatchRun(string text)
    {
        var news = Matching.Parse(text);
        if (news.Count == 0) return "이름과 주소를 찾지 못했어요. 이름 한 줄, 주소 한 줄씩 넣어 주세요.";
        if (B["match"].V) return "매칭 작업이 이미 진행 중이에요. 끝난 뒤에 눌러 주세요.";
        B["match"].V = true;
        var excl = MatchExclude();
        Thread(async () =>
        {
            MatchDoneEv ev;
            try
            {
                await using var pw = await GoodeosChrome.OpenSessionAsync();
                var page = await GoodeosChrome.GetPageAsync(pw);
                try
                {
                    _emit("m_log", "맞광에서 지원사별 담당 어르신을 읽는 중...");
                    var clients = await Matching.LoadClientsAsync(page);
                    var results = new List<MatchResult>();
                    var want = new Dictionary<int, (double X, double Y, List<string> W)>();
                    for (int i = 0; i < news.Count; i++)
                    {
                        var n = news[i];
                        var old = Matching.FindExisting(n, clients);
                        if (old != null)
                        {
                            results.Add(new MatchResult(n, old.X, old.Y, old.Worker, null, new()));
                            continue;
                        }
                        (double X, double Y)? at = null;
                        var same = clients.FirstOrDefault(c => c.X != null && c.Y != null &&
                                                               Matching.RoadAddr(c.Addr).Replace(" ", "") == Matching.RoadAddr(n.Addr).Replace(" ", ""));
                        if (same != null) at = (same.X!.Value, same.Y!.Value);
                        else
                        {
                            _emit("m_log", $"{n.Name}: 카카오맵에서 주소 위치 찾는 중...");
                            try { at = await Matching.GeocodeAsync(n.Addr); }
                            catch (Exception e) { _emit("m_log", $"{n.Name}: 카카오 주소 검색 오류 ({FirstLine(e)})"); }
                        }
                        if (at == null)
                        {
                            results.Add(new MatchResult(n, null, null, null, "주소 위치를 찾지 못했어요. 주소를 확인해 주세요.", new()));
                            continue;
                        }
                        results.Add(new MatchResult(n, at.Value.X, at.Value.Y, null, null, new()));
                        want[i] = (at.Value.X, at.Value.Y, Matching.NearWorkers(at.Value.X, at.Value.Y, clients, excl));
                    }
                    var workers = want.Values.SelectMany(v => v.W).Distinct().ToList();
                    var to = DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
                    var from = to.AddDays(-(Matching.PastDays - 1));
                    var visits = new Dictionary<string, List<MatchVisit>>();
                    if (workers.Count > 0)
                    {
                        _emit("m_log", $"후보 지원사 {workers.Count}명의 지난 4주({from:MM'/'dd}~{to:MM'/'dd}) 방문 기록을 읽는 중...");
                        visits = await Matching.LoadVisitsAsync(page, workers, from, to);
                    }
                    foreach (var (i, w) in want)
                    {
                        var targets = Matching.WalkTargets(w.X, w.Y, w.W, clients);
                        _emit("m_log", $"{news[i].Name}: 티맵에서 걷는 거리 재는 중 ({targets.Count}곳)...");
                        var walks = new Dictionary<string, Walk>();
                        string? walkErr = null;
                        await Task.WhenAll(targets.Select(async t =>
                        {
                            Walk wk;
                            try { wk = await Matching.WalkAsync(w.X, w.Y, t.X, t.Y); }
                            catch (Exception e)
                            {
                                walkErr ??= FirstLine(e);
                                wk = new Walk((int)Math.Round(Matching.Dist(w.X, w.Y, t.X, t.Y)), 0);
                            }
                            lock (walks) walks[Matching.Key(t.X, t.Y)] = wk;
                        }));
                        if (walkErr != null) _emit("m_log", $"{news[i].Name}: 걷는 거리를 일부 못 받아 그 집은 직선거리로 셌어요 ({walkErr})");
                        results[i] = results[i] with { Rows = Matching.Score(w.X, w.Y, w.W, clients, visits, walks) };
                    }
                    ev = new MatchDoneEv(results, null);
                }
                finally
                {
                    await Pw.CloseQuietly(page);
                }
            }
            catch (Exception e)
            {
                ev = new MatchDoneEv(new(), $"맞광에서 읽지 못했어요: {FirstLine(e)}");
            }
            finally
            {
                B["match"].V = false;
                GoodeosChrome.ScheduleClose();
            }
            _emit("m_done", ev);
        });
        return null;
    }
}
