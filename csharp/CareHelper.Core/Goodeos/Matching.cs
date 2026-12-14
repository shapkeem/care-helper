using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using CareHelper.Browser;
using Microsoft.Playwright;

namespace CareHelper.Goodeos;

/// <summary>맞광 '주소별 지원사배정'의 어르신 한 분 (좌표는 맞광 지도 기능이 가진 값).</summary>
public sealed record MatchClient(string Name, string Addr, string Worker, double? X, double? Y);

/// <summary>매칭할 신규 어르신 (붙여 넣은 글에서 이름·주소).</summary>
public sealed record MatchNew(string Name, string Addr);

/// <summary>지원사가 실제로 다녀온 집 한 번 (전화 제외, 같은 날 같은 집은 한 번).</summary>
public sealed record MatchVisit(DateOnly Day, string Person, string End);

/// <summary>후보 지원사 한 줄.</summary>
/// <summary>Nearest·NearSec·Within300·Trips는 모두 걷는 거리(티맵 보행자 경로) 기준.</summary>
public sealed record MatchRow(string Worker, int Count, int Nearest, int NearSec, double NearX, double NearY, int Within300,
                              int Trips150, int Trips300, int NearDays, string Dows, int WorkDays, int EarlyDays, int Rank);

/// <summary>걷는 거리(m)와 시간(초).</summary>
public readonly record struct Walk(int M, int S);

public sealed record MatchResult(MatchNew New, double? X, double? Y, string? Already, string? Error, List<MatchRow> Rows);

/// <summary>신규 어르신 생활지원사 매칭: 담당 인원이 적고 동선이 좋은 지원사 찾기.
/// 담당 인원·좌표는 맞광 주소별 지원사배정, 동선은 지난 4주 실제 방문(실적 있음), 신규 어르신 위치는 맞광 좌표 또는 카카오 주소 검색.</summary>
public static class Matching
{
    const string KakaoKey = "6734a67bb857f5b38de94ae4656518e1";
    const string TmapKey = "yXtMyB87ZjamevG79QBk3ado5TF6riLe14LlXgYV";
    public const int Candidates = 8;   // 새 어르신마다 보여 줄 후보 수 (가까운 순)
    public const int PastDays = 28;    // 지난 몇 일 실적을 볼지
    public const int NearM = 300;      // 걸어서 이 거리 안이면 '근처'
    public const int CloseM = 150;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    // ---------------------------------------------------------------- 붙여 넣은 글 읽기
    static readonly Regex NameLine = new(@"^[가-힣]{2,5}[A-Za-z0-9]?$");
    static readonly Regex AddrLine = new(@"(부산|수영구|광역시|[가-힣0-9]+(로|길)\s*\d)");

    /// <summary>이름 줄(한글 2~5자) 다음에 오는 첫 주소 줄을 그분 주소로 본다. 생년월일·전화 줄은 무시.</summary>
    public static List<MatchNew> Parse(string text)
    {
        var list = new List<MatchNew>();
        string? name = null;
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (NameLine.IsMatch(line))
            {
                name = line;
                continue;
            }
            if (name != null && AddrLine.IsMatch(line) && !Regex.IsMatch(line, @"^\d[\d\-\s]+$"))
            {
                list.Add(new MatchNew(name, line));
                name = null;
            }
        }
        return list;
    }

    /// <summary>"부산광역시 수영구 장대골로39번길 11, 902호 (광안동, …)" → "부산광역시 수영구 장대골로39번길 11"</summary>
    public static string RoadAddr(string addr)
    {
        var a = addr ?? "";
        var cut = a.IndexOfAny(new[] { ',', '(' });
        if (cut > 0) a = a[..cut];
        a = Regex.Replace(a, @"\s+\d+(-\d+)?호.*$", "");
        a = Regex.Replace(a, @"\s+", " ").Trim();
        return a.Replace("부산광역시", "부산").Replace("부산시", "부산");
    }

    // ---------------------------------------------------------------- 맞광
    /// <summary>주소별 지원사배정의 모든 어르신 (이름·주소·담당·좌표).</summary>
    public static async Task<List<MatchClient>> LoadClientsAsync(IPage page)
    {
        await page.GotoAsync(Work.Site + "/person/ic_addr.php");
        await page.WaitForLoadStateAsync();
        var raw = await page.EvaluateAsync<JsonElement>(@"async () => {
            let txt = null;
            for (let i = 0; txt === null; i++) {
                try { txt = await (await fetch('./ic_addr_search.php', {method: 'POST', body: new URLSearchParams({addr: ''})})).text(); }
                catch (e) { if (i >= 2) throw e; await new Promise(r => setTimeout(r, 1500)); }
            }
            const obj = JSON.parse(txt);
            const ta = document.createElement('textarea');
            const out = [];
            for (const m of (obj.BODY || '').matchAll(/ShowMap\('([^']*)'/g)) {
                ta.innerHTML = m[1];
                for (const one of ta.value.split('?')) {
                    const p = {};
                    for (const kv of one.split('&')) { const i = kv.indexOf('='); if (i > 0) p[kv.slice(0, i)] = kv.slice(i + 1); }
                    out.push([p.title || '', p.addr || '', p.ic_name || '', p.x || '', p.y || '']);
                }
            }
            return out;
        }");
        var list = new List<MatchClient>();
        foreach (var r in raw.EnumerateArray())
        {
            var v = r.Strings();
            if (v.Count < 5 || v[0].Length == 0) continue;
            list.Add(new MatchClient(v[0].Trim(), v[1].Trim(), v[2].Trim(), Num(v[3]), Num(v[4])));
        }
        if (list.Count == 0) throw new InvalidOperationException("맞광 주소별 지원사배정에서 어르신을 읽지 못했어요.");
        return list;
    }

    /// <summary>경도(124~132)나 위도(33~39) 숫자만. 맞광이 가린 값(129.****)은 null.</summary>
    static double? Num(string s)
    {
        if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return null;
        return d is > 124 and < 132 or > 33 and < 39 ? d : null;
    }

    /// <summary>지원사마다 from~to 실제로 다녀온 집 (실적 있음, 전화 제외, 같은 날 같은 집은 한 번).</summary>
    public static async Task<Dictionary<string, List<MatchVisit>>> LoadVisitsAsync(IPage page, ICollection<string> workers, DateOnly from, DateOnly to)
    {
        await page.GotoAsync(TodayResults.IcRstUrl);
        await page.WaitForLoadStateAsync();
        var months = new List<(int Y, int M)>();
        for (var d = from; d <= to; d = d.AddDays(1))
            foreach (var ym in new[] { (d.Year, d.Month), Work.PlanMonth(d) })
                if (!months.Contains(ym)) months.Add(ym);
        var raw = await page.EvaluateAsync<JsonElement>(@"async (a) => {
            const post = async (url, data) => {
                for (let i = 0; ; i++) {
                    try { return await (await fetch(url, {method: 'POST', body: new URLSearchParams(data)})).text(); }
                    catch (e) { if (i >= 2) throw e; await new Promise(r => setTimeout(r, 1500)); }
                }
            };
            const wk = [...document.querySelectorAll('.btn-weekly')].find(b => b.getAttribute('to_dt'));
            const ics = JSON.parse(await post('../worklog/ic_find.php', {year: a.months[a.months.length - 1][0], month: a.months[a.months.length - 1][1],
                week_index: wk ? wk.getAttribute('week_index') : '1', date: wk ? wk.getAttribute('to_dt') : a.to, sw_cd: '', ic_cd: ''}));
            const out = [];
            for (const sw of Object.keys(ics)) for (const ic of Object.keys(ics[sw])) {
                if (!a.workers.includes(ics[sw][ic])) continue;
                for (const [y, m] of a.months) {
                    const h = await post('./ic_rst_new_search.php', {year: y, month: m, week_index: '0', sw_cd: sw, ic_cd: ic});
                    const d = new DOMParser().parseFromString('<table><tbody>' + h + '</tbody></table>', 'text/html');
                    for (const tr of d.querySelectorAll('tr[date]')) {
                        const dt = tr.getAttribute('date');
                        if (dt < a.from || dt > a.to) continue;
                        const c = [...tr.cells].map(x => x.innerText.trim());
                        const f = tr.querySelector('#from_time'), t = tr.querySelector('#to_time');
                        if (!f || !t || !f.value || !t.value) continue;
                        out.push([ics[sw][ic], dt, c[3] || '', c[7] || '', t.value]);
                    }
                }
            }
            return out;
        }", new { from = from.ToString("yyyyMMdd"), to = to.ToString("yyyyMMdd"), workers = workers.ToArray(),
                  months = months.Select(x => new[] { x.Y, x.M }).ToArray() });
        var res = workers.ToDictionary(w => w, _ => new List<MatchVisit>());
        var seen = new HashSet<string>();
        foreach (var r in raw.EnumerateArray())
        {
            var v = r.Strings();
            if (v.Count < 5 || v[1].Length != 8) continue;
            if (v[3].Contains("전화") || v[3].Contains("19101")) continue;
            var day = new DateOnly(int.Parse(v[1][..4]), int.Parse(v[1][4..6]), int.Parse(v[1][6..]));
            var end = new string(v[4].Where(char.IsDigit).ToArray());
            if (end.Length < 4) continue;
            if (!res.TryGetValue(v[0], out var list)) continue;
            if (!seen.Add($"{v[0]}|{v[1]}|{v[2]}"))
            {
                var i = list.FindIndex(x => x.Day == day && x.Person == v[2]);
                if (i >= 0 && string.CompareOrdinal(end[..4], list[i].End) > 0) list[i] = list[i] with { End = end[..4] };
                continue;
            }
            list.Add(new MatchVisit(day, v[2], end[..4]));
        }
        return res;
    }

    // ---------------------------------------------------------------- 카카오
    /// <summary>카카오 주소 검색으로 (경도, 위도). 못 찾으면 null.</summary>
    public static async Task<(double X, double Y)?> GeocodeAsync(string addr)
    {
        foreach (var q in new[] { RoadAddr(addr), addr })
        {
            if (string.IsNullOrWhiteSpace(q)) continue;
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://dapi.kakao.com/v2/local/search/address.json?query=" + Uri.EscapeDataString(q));
            req.Headers.Authorization = new AuthenticationHeaderValue("KakaoAK", KakaoKey);
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) continue;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            foreach (var d in doc.RootElement.GetProperty("documents").EnumerateArray())
            {
                var x = Num(d.GetProperty("x").GetString() ?? "");
                var y = Num(d.GetProperty("y").GetString() ?? "");
                if (x != null && y != null) return (x.Value, y.Value);
            }
        }
        return null;
    }

    /// <summary>카카오맵 도보 길찾기 주소 (이름·주소 없이 좌표만).</summary>
    public static string WalkUrl(double x1, double y1, double x2, double y2) =>
        FormattableString.Invariant($"https://map.kakao.com/link/by/walk/출발,{y1},{x1}/도착,{y2},{x2}");

    // ---------------------------------------------------------------- 티맵 보행자 경로
    static readonly Dictionary<string, (Walk W, DateTime At)> WalkCache = new();
    static readonly SemaphoreSlim WalkGate = new(3);

    public static string Key(double x, double y) => FormattableString.Invariant($"{x:F6},{y:F6}");

    /// <summary>티맵 보행자 경로로 걷는 거리·시간. 같은 자리(10m 안)는 0. 결과는 메모리에만 잠깐 (티맵 약관: 24시간 넘게 저장 금지).</summary>
    public static async Task<Walk> WalkAsync(double x1, double y1, double x2, double y2)
    {
        var straight = Dist(x1, y1, x2, y2);
        if (straight < 10) return new Walk((int)Math.Round(straight), 0);
        var key = Key(x1, y1) + "|" + Key(x2, y2);
        lock (WalkCache)
            if (WalkCache.TryGetValue(key, out var hit) && DateTime.Now - hit.At < TimeSpan.FromHours(12)) return hit.W;
        await WalkGate.WaitAsync();
        try
        {
            for (int i = 0; ; i++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "https://apis.openapi.sk.com/tmap/routes/pedestrian?version=1&format=json");
                req.Headers.Add("appKey", TmapKey);
                req.Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["startX"] = x1.ToString("F7", System.Globalization.CultureInfo.InvariantCulture),
                    ["startY"] = y1.ToString("F7", System.Globalization.CultureInfo.InvariantCulture),
                    ["endX"] = x2.ToString("F7", System.Globalization.CultureInfo.InvariantCulture),
                    ["endY"] = y2.ToString("F7", System.Globalization.CultureInfo.InvariantCulture),
                    ["startName"] = "출발", ["endName"] = "도착",
                    ["reqCoordType"] = "WGS84GEO", ["resCoordType"] = "WGS84GEO",
                });
                using var resp = await Http.SendAsync(req);
                var body = await resp.Content.ReadAsStringAsync();
                if ((int)resp.StatusCode == 429 && i < 3) { await Task.Delay(1000 * (i + 1)); continue; }
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"티맵 보행자 경로 오류 {(int)resp.StatusCode}: {body[..Math.Min(body.Length, 120)]}");
                using var doc = JsonDocument.Parse(body);
                var pr = doc.RootElement.GetProperty("features")[0].GetProperty("properties");
                var w = new Walk(pr.GetProperty("totalDistance").GetInt32(), pr.GetProperty("totalTime").GetInt32());
                lock (WalkCache) WalkCache[key] = (w, DateTime.Now);
                return w;
            }
        }
        finally
        {
            WalkGate.Release();
        }
    }

    /// <summary>걷는 거리를 물어볼 집들: 직선 NearM 안의 모든 집 (걷는 길은 직선보다 짧을 수 없으니 그 밖은 '근처'가 될 수 없음)
    /// + 후보마다 직선으로 가장 가까운 담당 집 2곳 (가까운 집 칸).</summary>
    public static List<(double X, double Y)> WalkTargets(double x, double y, List<string> workers, List<MatchClient> clients)
    {
        var list = new List<(double X, double Y)>();
        var seen = new HashSet<string>();
        void Add(double cx, double cy) { if (seen.Add(Key(cx, cy))) list.Add((cx, cy)); }
        foreach (var c in clients)
            if (c.X != null && c.Y != null && Dist(x, y, c.X.Value, c.Y.Value) <= NearM) Add(c.X.Value, c.Y.Value);
        foreach (var w in workers)
            foreach (var c in clients.Where(c => c.Worker == w && c.X != null && c.Y != null)
                                     .OrderBy(c => Dist(x, y, c.X!.Value, c.Y!.Value)).Take(2))
                Add(c.X!.Value, c.Y!.Value);
        return list;
    }

    // ---------------------------------------------------------------- 계산
    public static double Dist(double x1, double y1, double x2, double y2)
    {
        var dx = (x1 - x2) * Math.Cos(y1 * Math.PI / 180) * 111320;
        var dy = (y1 - y2) * 110540;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public static bool Excluded(string worker, IEnumerable<string> excl) =>
        excl.Any(e => e.Length > 0 && worker.StartsWith(e, StringComparison.Ordinal));

    /// <summary>이미 맞광에 있는 분인지: 이름이 같고 도로명 주소가 같으면.</summary>
    public static MatchClient? FindExisting(MatchNew n, List<MatchClient> clients) =>
        clients.FirstOrDefault(c => c.Name == n.Name && Same(RoadAddr(c.Addr), RoadAddr(n.Addr)));

    static bool Same(string a, string b) => Regex.Replace(a, @"\s", "") == Regex.Replace(b, @"\s", "");

    /// <summary>가까운 지원사 후보 (담당 어르신 중 가장 가까운 집 순).</summary>
    public static List<string> NearWorkers(double x, double y, List<MatchClient> clients, IEnumerable<string> excl) =>
        clients.Where(c => c.X != null && c.Y != null && c.Worker.Length > 0 && !Excluded(c.Worker, excl))
               .GroupBy(c => c.Worker)
               .Select(g => (W: g.Key, D: g.Min(c => Dist(x, y, c.X!.Value, c.Y!.Value))))
               .OrderBy(t => t.D).Take(Candidates).Select(t => t.W).ToList();

    /// <summary>후보마다 담당 인원·걷는 거리·지난 4주 근처 방문을 센다. walks: 집 좌표(Key) → 걷는 거리. 없는 집은 '근처 아님'.</summary>
    public static List<MatchRow> Score(double x, double y, List<string> workers, List<MatchClient> clients,
                                       Dictionary<string, List<MatchVisit>> visits, IReadOnlyDictionary<string, Walk> walks)
    {
        Walk? WalkTo(double cx, double cy) => walks.TryGetValue(Key(cx, cy), out var w) ? w : null;
        var pos = new Dictionary<string, (double X, double Y)>();
        foreach (var c in clients)
            if (c.X != null && c.Y != null) pos.TryAdd(c.Name, (c.X.Value, c.Y.Value));
        var rows = new List<MatchRow>();
        foreach (var w in workers)
        {
            var mine = clients.Where(c => c.Worker == w).ToList();
            var known = mine.Where(c => c.X != null && c.Y != null)
                            .Select(c => (c, wk: WalkTo(c.X!.Value, c.Y!.Value)))
                            .Where(t => t.wk != null).Select(t => (t.c, wk: t.wk!.Value)).OrderBy(t => t.wk.M).ToList();
            if (known.Count == 0) continue;
            var near = known[0];
            var vs = visits.TryGetValue(w, out var l) ? l : new List<MatchVisit>();
            int t150 = 0, t300 = 0;
            var nearDays = new HashSet<DateOnly>();
            var dows = new Dictionary<DayOfWeek, int>();
            foreach (var v in vs)
            {
                if (!pos.TryGetValue(v.Person, out var p)) continue;
                var wk = WalkTo(p.X, p.Y);
                if (wk == null || wk.Value.M > NearM) continue;
                if (wk.Value.M <= CloseM) t150++;
                t300++;
                nearDays.Add(v.Day);
                dows[v.Day.DayOfWeek] = dows.GetValueOrDefault(v.Day.DayOfWeek) + 1;
            }
            var byDay = vs.GroupBy(v => v.Day).ToList();
            var early = byDay.Count(g => string.CompareOrdinal(g.Max(v => v.End)!, "1230") <= 0);
            var dowText = string.Join(" ", dows.OrderByDescending(k => k.Value).Take(3)
                                                .Select(k => $"{"일월화수목금토"[(int)k.Key]}{k.Value}"));
            rows.Add(new MatchRow(w, mine.Count, near.wk.M, near.wk.S, near.c.X!.Value, near.c.Y!.Value,
                                  known.Count(t => t.wk.M <= NearM), t150, t300, nearDays.Count, dowText, byDay.Count, early, 0));
        }
        // 담당 인원(적을수록)과 근처 방문(많을수록)은 같은 순위라 섞어 점수 내지 않는다.
        // 둘 다 같거나 나은 사람이 있으면 그 아래 순위, 아니면 공동 순위 (1위끼리는 사용자가 고른다).
        static bool Beats(MatchRow a, MatchRow b) =>
            a.Count <= b.Count && a.Trips300 >= b.Trips300 && (a.Count < b.Count || a.Trips300 > b.Trips300);
        var left = rows.ToList();
        var ranked = new List<MatchRow>();
        for (int tier = 1; left.Count > 0; tier++)
        {
            var top = left.Where(r => !left.Any(o => Beats(o, r))).ToList();
            ranked.AddRange(top.OrderByDescending(r => r.Trips300).ThenBy(r => r.Count).ThenBy(r => r.Nearest)
                               .Select(r => r with { Rank = tier }));
            left = left.Except(top).ToList();
        }
        return ranked;
    }
}
