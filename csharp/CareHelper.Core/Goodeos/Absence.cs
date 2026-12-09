using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CareHelper.Browser;
using CareHelper.Scare;
using Microsoft.Playwright;

namespace CareHelper.Goodeos;

/// <summary>goodeos 대상자 한 분 (대상자 관리 목록). Args = 계약이력 창을 여는 lfClientPeriodShow 인자 6개.
/// 동명이인은 맞광 이름 끝에 알파벳이 붙는다 (홍길순A). 시스템에는 알파벳이 없어서 BaseName + 생년월일로 맞춘다.</summary>
public sealed record AbsPerson(string Name, string Birth, string Worker, string Status, List<string> Args)
{
    public string BaseName => Absence.BaseName(Name);
}

/// <summary>goodeos 계약이력 한 줄. Rst: "" 이용, 01 장기부재, 02 타기관이전, 03 종결, 05 예비, 99 기타.</summary>
public sealed record ContractRow(string Seq, string From, string To, string Rst, string StopReason, string EtcReason, string ProcDt, string Mp, string Sol,
                                 string EndDt = "")
{
    public string Reason => Rst == "99" ? EtcReason : StopReason;
    public string Kind => Absence.RstName(Rst);
}

/// <summary>그날 들어간 실적 한 건.</summary>
public sealed record DayResult(string Date, string Svc, string Start, string End, string Worker);

/// <summary>s-care 서비스중지이력 한 줄.</summary>
public sealed record ScareStop(string Kind, string From, string To, string Reason, string RegUser, string RegDt);

/// <summary>s-care 어르신 (서비스상태관리). Status 예: 서비스중 / 서비스종결.</summary>
public sealed record ScareInfo(string TgtrId, string StatusCd, string Status, string Worker, List<ScareStop> Stops)
{
    /// <summary>시스템에서 종결된 분은 중지이력을 새로 넣을 수 없다.</summary>
    public bool Closed => StatusCd == "E" || Status.Contains("종결") || Status.Contains("사후관리");
}

/// <summary>맞광 장기부재 한 줄과 시스템 중지이력 한 줄을 맞춰 본 결과.</summary>
public sealed class AbsItem
{
    public ContractRow? G { get; init; }
    public ScareStop? S { get; init; }
    public List<string> Issues { get; } = new();
    public List<DayResult> Results { get; set; } = new();
    public bool Same => Issues.Count == 0 && S != null;
    public bool NotInScare => G != null && S == null && Issues.Contains("시스템에 없음");
    public bool NotInGoodeos => G == null && S != null && Issues.Contains("맞광에 없음");
    public bool ReasonDiff { get; set; }
}

public sealed class AbsReport
{
    public AbsPerson P { get; init; } = null!;
    public List<ContractRow> Rows { get; init; } = new();
    public ScareInfo? Scare { get; set; }
    public string? ScareError { get; set; }
    public List<AbsItem> Items { get; set; } = new();
}

/// <summary>장기부재 확인: 맞광 계약이력 ↔ s-care 서비스중지이력 ↔ 기간 중 실적. 읽기는 바로 하고,
/// 고치기는 화면에서 사람이 [진행]을 누른 것만 한다.</summary>
public static class Absence
{
    public const string CareUrl = AppInfo.Site + "/care/care.php?sr=S&type=81";
    public const string RstUrl = AppInfo.Site + "/progress/client_result.php";

    public static string RstName(string rst) => rst switch
    {
        "" => "이용", "01" => "장기부재", "02" => "타기관이전", "03" => "종결", "05" => "예비", "99" => "기타", _ => rst,
    };

    public static string Ymd(string s)
    {
        var d = Regex.Replace(s ?? "", @"\D", "");
        return d.Length == 8 ? $"{d[..4]}-{d.Substring(4, 2)}-{d.Substring(6, 2)}" : (s ?? "").Trim();
    }

    /// <summary>맞광 동명이인 표시 알파벳을 뗀 이름 (홍길순A → 홍길순).</summary>
    public static string BaseName(string name) => Regex.Replace((name ?? "").Trim(), @"\s*[A-Za-z]+$", "");

    static string Norm(string s) => Regex.Replace(s ?? "", @"\s+", "");

    // ---------------------------------------------------------------- 맞춰 보기 (사이트 없이)
    /// <summary>맞광 장기부재(01)·기타(99) 줄과 시스템 중지이력을 맞춘다. 같은 기간 → 사유만 비교, 겹침 → 기간 다름,
    /// 맞광 장기부재인데 시스템에 없음 → 시스템에 없음, 시스템에만 있음 → 맞광에 없음.</summary>
    public static List<AbsItem> Compare(IEnumerable<ContractRow> rows, IEnumerable<ScareStop>? stops)
    {
        if (stops == null) // 시스템을 못 읽었으면 맞광 장기부재만 보여 주고 시스템과 비교하지 않는다
            return rows.Where(r => r.Rst is "01" or "99").OrderBy(r => r.From, StringComparer.Ordinal).Select(g => new AbsItem { G = g }).ToList();
        var left = (stops ?? Enumerable.Empty<ScareStop>()).ToList();
        var items = new List<AbsItem>();
        foreach (var g in rows.Where(r => r.Rst is "01" or "99").OrderBy(r => r.From, StringComparer.Ordinal))
        {
            var s = left.FirstOrDefault(x => x.From == g.From && x.To == g.To);
            if (s != null)
            {
                left.Remove(s);
                var it = new AbsItem { G = g, S = s };
                if (Norm(g.Reason) != Norm(s.Reason))
                {
                    it.Issues.Add("사유 글자 다름");
                    it.ReasonDiff = true;
                }
                items.Add(it);
                continue;
            }
            s = left.FirstOrDefault(x => string.CompareOrdinal(x.From, g.To) <= 0 && string.CompareOrdinal(g.From, x.To) <= 0);
            if (s != null)
            {
                left.Remove(s);
                var it = new AbsItem { G = g, S = s };
                it.Issues.Add("기간 다름");
                if (Norm(g.Reason) != Norm(s.Reason))
                {
                    it.Issues.Add("사유 글자 다름");
                    it.ReasonDiff = true;
                }
                items.Add(it);
                continue;
            }
            if (g.Rst == "01")
            {
                var it = new AbsItem { G = g };
                it.Issues.Add("시스템에 없음");
                items.Add(it);
            }
        }
        var all = (stops ?? Enumerable.Empty<ScareStop>()).ToList();
        foreach (var s in left)
        {
            var it = new AbsItem { S = s };
            // 시스템에 같은 기간이 두 번 들어간 것 (먼저 짝지은 것과 기간이 같음) — 맞광에 넣을 게 아니다
            if (all.Count(x => x.From == s.From && x.To == s.To) > 1 && items.Any(i => i.S != null && i.S.From == s.From && i.S.To == s.To))
                it.Issues.Add("시스템에 두 번");
            else
                it.Issues.Add("맞광에 없음");
            items.Add(it);
        }
        return items.OrderBy(i => i.G?.From ?? i.S!.From, StringComparer.Ordinal).ToList();
    }

    /// <summary>기간 중 실적을 줄마다 붙이고 '기간 중 실적 N건'을 단다.</summary>
    public static void AttachResults(List<AbsItem> items, List<DayResult> results)
    {
        foreach (var it in items)
        {
            if (it.G == null || it.G.Rst != "01") continue;
            var f = it.G.From.Replace("-", "");
            var t = it.G.To.Replace("-", "");
            it.Results = results.Where(r => string.CompareOrdinal(r.Date, f) >= 0 && string.CompareOrdinal(r.Date, t) <= 0).ToList();
            if (it.Results.Count > 0) it.Issues.Add($"기간 중 실적 {it.Results.Count}건");
        }
    }

    /// <summary>기간들이 걸친 달마다 (연, 월, 첫날, 끝날). 오늘 뒤는 뺀다.</summary>
    public static List<int[]> Months(IEnumerable<(string From, string To)> periods, DateOnly today)
    {
        var days = new SortedSet<DateOnly>();
        foreach (var (f, t) in periods)
        {
            if (!DateOnly.TryParseExact(f, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var a)) continue;
            if (!DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var b)) continue;
            if (b > today) b = today;
            for (var d = a; d <= b && days.Count < 800; d = d.AddDays(1)) days.Add(d);
        }
        return days.GroupBy(d => (d.Year, d.Month)).Select(g => new[] { g.Key.Year, g.Key.Month, g.Min().Day, g.Max().Day }).ToList();
    }

    // ---------------------------------------------------------------- goodeos 읽기
    const string FindJs = @"async (name) => {
  const dec = async r => { const b = await r.arrayBuffer(); let t = new TextDecoder('utf-8').decode(b); if (t.includes('\uFFFD')) t = new TextDecoder('euc-kr').decode(b); return t; };
  const out = [];
  for (let pg = 1; pg <= 5; pg++) {
    const r = await fetch('/care/care.php?sr=S&type=81', {method: 'POST', headers: {'Content-Type': 'application/x-www-form-urlencoded'},
      body: new URLSearchParams({txtName: name, cboStatGbn: 'all', page: String(pg)})});
    const doc = new DOMParser().parseFromString(await dec(r), 'text/html');
    let n = 0;
    for (const tr of doc.querySelectorAll('tr')) {
      const h = tr.outerHTML; const m = h.match(/lfClientPeriodShow\(([^)]*)\)/);
      if (!m || tr.querySelector('tr')) continue;
      const args = [...m[1].matchAll(/'([^']*)'/g)].map(x => x[1]);
      const c = [...tr.cells].map(td => td.innerText.trim());
      n++;
      out.push([c[1] || '', c[2] || '', c[10] || '', c[11] || '', ...args]);
    }
    if (n < 10) break;
  }
  return out;
}";
    const string RowsJs = @"async (a) => {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const q = () => [...document.querySelectorAll('#DIV_LAYER #tblList tr[seq]')];
  const L = document.querySelector('#DIV_LAYER'); if (L) L.innerHTML = '';
  lfClientPeriodShow(...a);
  for (let i = 0; i < 60; i++) { await sleep(250); if (q().length) break; }
  await sleep(400);
  const g = (t, k) => t.getAttribute(k) || '';
  return q().map(t => [g(t,'seq'), g(t,'fromDt'), g(t,'toDt'), g(t,'procRst'), g(t,'stopReason'), g(t,'etcReason'), g(t,'procDt'), g(t,'mp'), g(t,'sol'), g(t,'endDt')]);
}";
    const string ResJs = @"async (a) => {
  const dec = async r => { const b = await r.arrayBuffer(); let t = new TextDecoder('utf-8').decode(b); if (t.includes('\uFFFD')) t = new TextDecoder('euc-kr').decode(b); return t; };
  const post = async (u, d) => new DOMParser().parseFromString('<table>' + await dec(await fetch(u, {method: 'POST',
    headers: {'Content-Type': 'application/x-www-form-urlencoded'}, body: new URLSearchParams(d)})) + '</table>', 'text/html');
  const out = []; const bd = a.birth.replace(/\D/g, '');
  for (const [y, m, d1, d2] of a.months) {
    const doc = await post('/progress/client_rst_list.php', {ic_cd: '', month: String(m), name: a.name, sw_cd: '', target_flag: '', year: String(y)});
    for (const tr of doc.querySelectorAll('tr')) {
      const c = [...tr.cells].map(td => td.textContent.trim());
      if (c.length < 7 || c[1] !== a.name) continue;
      const b = c[2].replace(/\D/g, '');
      if (b && bd && !bd.endsWith(b) && !b.endsWith(bd.slice(-6))) continue;
      const jm = tr.outerHTML.match(/'jumin'\s*:\s*'([^']*)'/);
      if (!jm) continue;
      for (let d = d1; d <= d2; d++) {
        const v = c[5 + d]; if (v === undefined || v === '') continue;
        const ds = `${y}${String(m).padStart(2,'0')}${String(d).padStart(2,'0')}`;
        const sd = await post('/progress/service_search.php', {jumin: jm[1], date: ds});
        let any = false;
        for (const r of sd.querySelectorAll('tr')) {
          const x = [...r.cells].map(td => td.textContent.replace(/\s+/g, ' ').trim());
          if (x.length < 11 || !/^\d+$/.test(x[0])) continue;
          any = true;
          out.push([ds, x[5], x[9], x[10], x[2]]);
        }
        if (!any) out.push([ds, '', '', '', v]);
      }
    }
  }
  return out;
}";

    static async Task GotoAsync(IPage page, string url)
    {
        if (!page.Url.StartsWith(url, StringComparison.Ordinal))
        {
            await page.GotoAsync(url);
            await page.WaitForLoadStateAsync();
        }
    }

    /// <summary>이름이 같은 대상자들. 알파벳을 뗀 이름으로 맞춰서 동명이인(홍길순, 홍길순A, 홍길순B)을 모두 돌려준다.
    /// 알파벳까지 넣어 찾으면 그분만.</summary>
    public static async Task<List<AbsPerson>> FindAsync(IPage page, string name)
    {
        await GotoAsync(page, CareUrl);
        var res = await page.EvaluateAsync<JsonElement>(FindJs, BaseName(name));
        var list = new List<AbsPerson>();
        var seen = new HashSet<string>();
        foreach (var r in res.EnumerateArray())
        {
            var v = r.Strings();
            if (v.Count < 10 || !seen.Add(v[5])) continue;
            if (v[0] != name && (name != BaseName(name) || BaseName(v[0]) != name)) continue;
            list.Add(new AbsPerson(v[0], v[1], v[2], v[3], v.Skip(4).Take(6).ToList()));
        }
        return list;
    }

    public static async Task<List<ContractRow>> ContractsAsync(IPage page, AbsPerson p)
    {
        await GotoAsync(page, CareUrl);
        var res = await page.EvaluateAsync<JsonElement>(RowsJs, p.Args);
        return res.EnumerateArray().Select(r => r.Strings()).Where(v => v.Count >= 9)
            .Select(v => new ContractRow(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v.Count > 9 ? v[9] : "")).ToList();
    }

    public static async Task<List<DayResult>> ResultsAsync(IPage page, AbsPerson p, List<int[]> months)
    {
        if (months.Count == 0) return new();
        await GotoAsync(page, RstUrl);
        var res = await page.EvaluateAsync<JsonElement>(ResJs, new { name = p.Name, birth = p.Birth, months });
        return res.EnumerateArray().Select(r => r.Strings()).Where(v => v.Count >= 5)
            .Select(v => new DayResult(v[0], v[1], v[2], v[3], v[4])).ToList();
    }

    // ---------------------------------------------------------------- goodeos 고치기 (사유 글자)
    // 계약이력 창에서 한 단계만 하고 바뀐 줄들을 돌려준다. 예상과 다르면 아무것도 누르지 않고 {stop}을 돌려준다.
    const string StepJs = @"async (a) => {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const $ = window.jQuery;
  const idle = async () => { for (let i = 0; i < 100; i++) { await sleep(200); if (!$.active) break; } await sleep(300); };
  const q = () => [...document.querySelectorAll('#DIV_LAYER #tblList tr[seq]')];
  const g = (t, k) => t.getAttribute(k) || '';
  const rows = () => q().map(t => [g(t,'seq'), g(t,'fromDt'), g(t,'toDt'), g(t,'procRst'), g(t,'stopReason'), g(t,'etcReason'), g(t,'procDt'), g(t,'mp'), g(t,'sol'), g(t,'endDt')]);
  const open = async () => {
    await idle();
    const L = document.querySelector('#DIV_LAYER'); if (L) L.innerHTML = '';
    lfClientPeriodShow(...a.args);
    for (let i = 0; i < 80; i++) { await sleep(250); if (q().length && !$.active) break; }
    await idle();
  };
  // 맞광이 띄우는 알림을 모두 받아 둔다 (확인은 '예'). 저장이 끝났는지·막혔는지를 이 글로 안다.
  const msgs = [];
  const oa = window.alert, oc = window.confirm;
  window.alert = m => { msgs.push('alert:' + String(m)); };
  window.confirm = m => { msgs.push('confirm:' + String(m)); return true; };
  // 알림(alert)이 오면 끝 (확인 질문은 글자가 틀린 것도 있어서 글로 가리지 않는다)
  const waitDone = async () => {
    for (let i = 0; i < 150; i++) { await sleep(200); if (msgs.some(m => m.startsWith('alert:'))) break; }
    await idle();
  };
  try {
    await open();
    const before = rows();
    const sig = r => r.slice(0, 6).join('|');
    if (before.map(sig).join('#') !== a.expect.join('#')) return {stop: '계약이력이 예상과 달라요', rows: before, msgs};
    if (a.op === 'del') {
      if (!before.length || before[0][0] !== a.seq) return {stop: '지울 줄이 맨 위가 아니에요', rows: before, msgs};
      doDel('0');
      await waitDone();
    } else if (a.op === 'mod') {
      const tr = q().find(t => g(t, 'seq') === a.seq);
      if (!tr) return {stop: '고칠 줄을 못 찾았어요', rows: before, msgs};
      doMod(tr.querySelector('td'), 0);
      await sleep(400);
      if ($('#seq').val() !== a.seq || $('#fromDt').val() !== a.row.from) return {stop: '고칠 줄을 불러오지 못했어요', rows: before, msgs};
      $('#procDt').val(a.row.proc);
      if (a.row.rst === '99') $('#txtReasonStr').val(a.row.reason); else $('#txtEndReason2').val(a.row.reason);
      execApply();
      await waitDone();
    } else if (a.op === 'add') {
      $('#seq').val('');
      $('#cboRstReason').val(a.row.rst); if (window.lfSetRst) lfSetRst(a.row.rst);
      $('#fromDt').val(a.row.from); $('#toDt').val(a.row.to);
      const mp = $('input[name=optMPGbn][value=""' + a.row.mp + '""]'); if (mp.length) mp.prop('checked', true);
      const so = $('input[name=optSol][value=""' + a.row.sol + '""]'); if (so.length) so.prop('checked', true);
      $('#procDt').val(a.row.proc);
      const fin = a.row.rst === '02' || a.row.rst === '03'; // 타기관이전·종결: 이전일/종결일과 사유
      $('#txtReasonStr').val(a.row.rst === '99' ? a.row.reason : '');
      $('#txtEndReason2').val(a.row.rst === '01' ? a.row.reason : '');
      $('#txtEndReason').val(fin ? a.row.reason : '');
      if ($('#endDt').length) $('#endDt').val(fin ? a.row.end : '');
      if (fin) { $('#fromDt').val(a.row.from); $('#toDt').val(a.row.to); }
      if (fin && !$('#endDt').val()) return {stop: '종결일·이전일을 넣지 못했어요', rows: before, msgs};
      // 종결 줄을 다시 넣을 때는 '강제 적용'(일정 지우기 확인 없이): 원래 있던 줄을 되돌리는 것이라 일정은 건드리지 않는다
      if (a.row.rst === '03') execApply('force'); else execApply();
      await waitDone();
    }
    await open();
    return {rows: rows(), msgs};
  } finally {
    window.alert = oa; window.confirm = oc;
  }
}";

    static string Sig(ContractRow r) => string.Join("|", r.Seq, r.From, r.To, r.Rst, r.StopReason, r.EtcReason);

    /// <summary>[진행] 뒤 할 일 목록 (확인 창에 그대로 보여 준다). 고칠 줄 위의 줄을 위에서부터 지우고, 사유를 고치고,
    /// 지운 줄을 옛날 것부터 다시 넣는다 (처리일자 = 그 기간 시작일). 타기관이전·종결 줄이 위에 있으면 하지 않는다.</summary>
    public static (List<string> Steps, string? Refuse) FixPlan(List<ContractRow> rows, ContractRow target, string newReason)
    {
        var idx = rows.FindIndex(r => r.Seq == target.Seq);
        if (idx < 0) return (new(), "고칠 줄을 계약이력에서 찾지 못했어요.");
        var above = rows.Take(idx).ToList();
        var steps = new List<string>();
        foreach (var r in above) steps.Add($"지우기: {r.Kind} {r.From} ~ {r.To}");
        steps.Add($"사유 고치기: {target.Kind} {target.From} ~ {target.To}  '{target.Reason}' → '{newReason}' (처리일자 {target.From})");
        foreach (var r in Enumerable.Reverse(above))
            steps.Add($"다시 넣기: {r.Kind} {r.From} ~ {r.To}{(r.Reason.Length > 0 ? $" '{r.Reason}'" : "")} (처리일자 {r.From})");
        return (steps, null);
    }

    /// <summary>계약이력 창을 열 때 쓰는 인자를 새로 받는다 (끝의 두 칸이 지금 계약기간이라 줄을 지우고 넣을 때마다 바뀐다).</summary>
    static async Task<List<string>> FreshArgsAsync(IPage page, AbsPerson p)
    {
        var now = await FindAsync(page, p.Name);
        var me = now.FirstOrDefault(x => x.Args.Count > 1 && x.Args[1] == p.Args[1]) ?? now.FirstOrDefault(x => x.Birth == p.Birth);
        return me?.Args ?? p.Args;
    }

    sealed record Op(string Kind, ContractRow Row, string What, string? NewReason = null);

    /// <summary>지우기·고치기·넣기를 한 단계씩 하고, 단계마다 다시 읽어 맞는지 본다. 하나라도 이상하면 거기서 멈추고,
    /// 아직 다시 넣지 못한 줄을 알려 준다 (사람이 맞광에서 마저 넣을 수 있게).</summary>
    static async Task<List<ContractRow>> RunOpsAsync(IPage page, AbsPerson p, List<ContractRow> rows, List<Op> ops, Action<string> log)
    {
        await GotoAsync(page, CareUrl);
        var cur = rows;
        for (int i = 0; i < ops.Count; i++)
        {
            var op = ops[i];
            log($"[{i + 1}/{ops.Count}] {op.What}");
            try
            {
                var r = op.Row;
                var reason = op.NewReason ?? r.Reason;
                var row = new { rst = r.Rst, from = r.From, to = r.To, proc = r.From, reason, mp = r.Mp, sol = r.Sol, end = r.EndDt };
                var args = await FreshArgsAsync(page, p);
                await GotoAsync(page, CareUrl);
                var res = await page.EvaluateAsync<JsonElement>(StepJs, new { args, op = op.Kind, seq = r.Seq, row, expect = cur.Select(Sig).ToList() });
                var msgs = res.TryGetProperty("msgs", out var m) ? m.Strings() : new List<string>();
                var alerts = msgs.Where(x => x.StartsWith("alert:")).Select(x => x[6..]).ToList();
                var bad = alerts.Where(x => !x.Contains("처리되었습니다")).ToList();
                if (alerts.Count == 0 && !res.TryGetProperty("stop", out _)) bad.Add("맞광에서 처리 결과가 오지 않았어요");
                var next = res.GetProperty("rows").EnumerateArray().Select(x => x.Strings()).Where(v => v.Count >= 9)
                    .Select(v => new ContractRow(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v.Count > 9 ? v[9] : "")).ToList();
                if (res.TryGetProperty("stop", out var stop)) throw new InvalidOperationException(stop.GetString());
                if (bad.Count > 0) throw new InvalidOperationException($"맞광 알림: {string.Join(" / ", bad)}");
                var ok = op.Kind switch
                {
                    "del" => next.Count == cur.Count - 1 && next.All(x => x.Seq != r.Seq),
                    "mod" => next.Count == cur.Count && next.Any(x => x.From == r.From && x.To == r.To && x.Reason == reason),
                    _ => next.Count == cur.Count + 1 && next.Any(x => x.From == r.From && x.To == r.To && x.Rst == r.Rst),
                };
                if (!ok) throw new InvalidOperationException("맞광에 바뀐 게 보이지 않아요");
                cur = next;
            }
            catch (Exception e) when (e is InvalidOperationException or PlaywrightException)
            {
                var left = ops.Skip(i).Where(o => o.Kind == "add").Select(o => $"{o.Row.Kind} {o.Row.From} ~ {o.Row.To}").ToList();
                var tail = left.Count > 0 ? $" 아직 넣지 못한 줄: {string.Join(", ", left)}" : "";
                throw new InvalidOperationException($"{i + 1}단계 '{op.What}'에서 멈췄어요 ({e.Message.Split('\n')[0]}).{tail} 맞광 계약이력을 꼭 확인해 주세요.");
            }
        }
        return cur;
    }

    public static async Task<List<ContractRow>> FixReasonAsync(IPage page, AbsPerson p, List<ContractRow> rows, ContractRow target,
                                                               string newReason, Action<string> log)
    {
        var (_, refuse) = FixPlan(rows, target, newReason);
        if (refuse != null) throw new InvalidOperationException(refuse);
        var above = rows.TakeWhile(r => r.Seq != target.Seq).ToList();
        var ops = above.Select(r => new Op("del", r, $"지우기: {r.Kind} {r.From} ~ {r.To}")).ToList();
        ops.Add(new Op("mod", target, $"사유 고치기: {target.From} ~ {target.To}", newReason));
        ops.AddRange(Enumerable.Reverse(above).Select(r => new Op("add", r, $"다시 넣기: {r.Kind} {r.From} ~ {r.To}")));
        var cur = await RunOpsAsync(page, p, rows, ops, log);
        log("맞광 고치기를 마쳤어요.");
        return cur;
    }

    // ---------------------------------------------------------------- goodeos 고치기 (기간)
    /// <summary>Changes = 바뀌는 줄만 (맞광 화면 순서: 최근 것이 위). Steps = 실제로 하는 일 (진행 기록에 남긴다).</summary>
    public sealed record PeriodPlanResult(List<string> Steps, List<ContractRow> Delete, List<ContractRow> Add, string? Refuse)
    {
        public List<string> Changes { get; init; } = new();
    }

    static string Shift(string ymd, int days) =>
        DateOnly.ParseExact(ymd, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    static bool IsYmd(string s) => DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>한 줄의 기간을 바꾸는 순서. 앞 줄(더 옛날) 끝 = 새 시작 전날, 뒷 줄(더 최근) 시작 = 새 끝 다음날로 같이 맞춘다.
    /// 바꿀 줄(앞 줄을 바꾸면 앞 줄)까지 위에서부터 지우고, 옛날 것부터 다시 넣는다 (처리일자 = 그 기간 시작일).</summary>
    public static PeriodPlanResult PeriodPlan(List<ContractRow> rows, ContractRow target, string newFrom, string newTo)
    {
        PeriodPlanResult No(string why) => new(new(), new(), new(), why);
        newFrom = Ymd(newFrom);
        newTo = Ymd(newTo);
        if (!IsYmd(newFrom) || !IsYmd(newTo)) return No("날짜는 2026-05-12처럼 넣어 주세요.");
        if (string.CompareOrdinal(newFrom, newTo) > 0) return No("시작일이 종료일보다 늦어요.");
        var t = rows.FindIndex(r => r.Seq == target.Seq);
        if (t < 0) return No("바꿀 줄을 계약이력에서 찾지 못했어요.");
        if (newFrom == target.From && newTo == target.To) return No("기간이 그대로예요.");

        var changed = new Dictionary<int, ContractRow> { [t] = target with { From = newFrom, To = newTo } };
        if (t + 1 < rows.Count) // 앞 줄 (더 옛날)
        {
            var prev = rows[t + 1];
            var end = Shift(newFrom, -1);
            if (prev.To != end)
            {
                if (string.CompareOrdinal(prev.From, end) > 0)
                    return No($"앞 줄({prev.Kind} {prev.From} ~ {prev.To})이 없어져요. 맞광에서 직접 확인해 주세요.");
                changed[t + 1] = prev with { To = end };
            }
        }
        if (t > 0) // 뒷 줄 (더 최근)
        {
            var next = rows[t - 1];
            var start = Shift(newTo, 1);
            if (next.From != start)
            {
                if (string.CompareOrdinal(start, next.To) > 0)
                    return No($"뒷 줄({next.Kind} {next.From} ~ {next.To})이 없어져요. 맞광에서 직접 확인해 주세요.");
                changed[t - 1] = next with { From = start };
            }
        }
        var deepest = changed.Keys.Max();
        var delete = rows.Take(deepest + 1).ToList();
        var add = Enumerable.Range(0, deepest + 1).Reverse().Select(i => (changed.TryGetValue(i, out var c) ? c : rows[i]) with { ProcDt = "" }).ToList();
        var steps = delete.Select(r => $"지우기: {r.Kind} {r.From} ~ {r.To}").ToList();
        for (int i = deepest; i >= 0; i--)
        {
            var r = add[deepest - i];
            var was = rows[i];
            var mark = changed.ContainsKey(i) ? $"  (원래 {was.From} ~ {was.To})" : "";
            steps.Add($"다시 넣기: {r.Kind} {r.From} ~ {r.To}{(r.Reason.Length > 0 ? $" '{r.Reason}'" : "")}{mark} (처리일자 {r.From})");
        }
        var changes = changed.OrderBy(kv => kv.Key)
            .Select(kv => $"{kv.Value.Kind}   {rows[kv.Key].From} ~ {rows[kv.Key].To}   →   {kv.Value.From} ~ {kv.Value.To}").ToList();
        return new(steps, delete, add, null) { Changes = changes };
    }

    /// <summary>시스템에만 있는 장기부재를 맞광에 넣는 순서. 그 기간이 맞광 '이용' 한 줄 안에 들어 있어야 한다:
    /// 그 이용 줄을 [앞 이용] + [장기부재] + [뒤 이용]으로 나눈다 (위의 줄은 지웠다가 다시 넣는다).</summary>
    public static PeriodPlanResult InsertPlan(List<ContractRow> rows, string from, string to, string reason)
    {
        PeriodPlanResult No(string why) => new(new(), new(), new(), why);
        from = Ymd(from);
        to = Ymd(to);
        if (!IsYmd(from) || !IsYmd(to) || string.CompareOrdinal(from, to) > 0) return No("기간이 이상해요.");
        var t = rows.FindIndex(r => string.CompareOrdinal(r.From, from) <= 0 && string.CompareOrdinal(to, r.To) <= 0);
        if (t < 0)
            return GapPlan(rows, from, to, reason);
        if (rows[t].Rst != "")
            return No("이 기간이 맞광 '이용' 한 줄 안에 들어 있지 않아서 프로그램으로 넣지 않아요. 맞광에서 직접 확인해 주세요.");
        var c = rows[t];
        var delete = rows.Take(t + 1).ToList();
        var mid = new List<ContractRow>();
        if (c.From != from) mid.Add(c with { To = Shift(from, -1), ProcDt = "" });
        mid.Add(c with { Seq = "", From = from, To = to, Rst = "01", StopReason = reason, EtcReason = "", ProcDt = "" });
        if (c.To != to) mid.Add(c with { Seq = "", From = Shift(to, 1), ProcDt = "" });
        var add = mid.Concat(Enumerable.Range(0, t).Reverse().Select(i => rows[i] with { ProcDt = "" })).ToList();
        var steps = delete.Select(r => $"지우기: {r.Kind} {r.From} ~ {r.To}")
            .Concat(add.Select(r => $"다시 넣기: {r.Kind} {r.From} ~ {r.To}{(r.Reason.Length > 0 ? $" '{r.Reason}'" : "")} (처리일자 {r.From})")).ToList();
        var changes = new List<string> { $"넣기: 장기부재   {from} ~ {to}   '{reason}'" };
        if (mid.Count > 1)
            changes.Add($"나누기: 이용   {c.From} ~ {c.To}   →   " + string.Join(",  ", mid.Where(r => r.Rst == "").Select(r => $"{r.From} ~ {r.To}")));
        return new(steps, delete, add, null) { Changes = changes };
    }

    /// <summary>넣을 기간이 맞광에서 아무 줄도 없는 빈 곳에 있을 때: 장기부재를 넣고, 앞뒤로 남는 빈 날은 이용으로 딱 맞게 채운다
    /// (앞 줄 끝 다음날 ~ 장기부재 전날, 장기부재 다음날 ~ 뒷 줄 시작 전날. 뒷 줄이 없으면 9999-12-31까지).</summary>
    static PeriodPlanResult GapPlan(List<ContractRow> rows, string from, string to, string reason)
    {
        PeriodPlanResult No(string why) => new(new(), new(), new(), why);
        if (rows.Any(r => string.CompareOrdinal(r.From, to) <= 0 && string.CompareOrdinal(from, r.To) <= 0))
            return No("이 기간이 맞광의 다른 줄과 겹쳐서 프로그램으로 넣지 않아요. 맞광에서 직접 확인해 주세요.");
        var k = rows.FindIndex(r => string.CompareOrdinal(r.To, from) < 0); // 바로 앞(더 옛날) 줄
        if (k < 0) return No("맞광 계약이력보다 옛날 기간이라 프로그램으로 넣지 않아요. 맞광에서 직접 확인해 주세요.");
        var prev = rows[k];
        var delete = rows.Take(k).ToList(); // 빈 곳보다 최근 줄들
        var baseRow = prev with { Seq = "", Rst = "", StopReason = "", EtcReason = "", ProcDt = "" };
        var mid = new List<ContractRow>();
        var fill = new List<ContractRow>();
        if (Shift(prev.To, 1) != from) fill.Add(baseRow with { From = Shift(prev.To, 1), To = Shift(from, -1) });
        mid.AddRange(fill);
        mid.Add(baseRow with { From = from, To = to, Rst = "01", StopReason = reason });
        var after = k > 0 ? rows[k - 1] : null;
        var afterEnd = after != null ? Shift(after.From, -1) : "9999-12-31";
        if (to != afterEnd && string.CompareOrdinal(Shift(to, 1), afterEnd) <= 0)
        {
            var f2 = baseRow with { From = Shift(to, 1), To = afterEnd };
            fill.Add(f2);
            mid.Add(f2);
        }
        var add = mid.Concat(Enumerable.Range(0, k).Reverse().Select(i => rows[i] with { ProcDt = "" })).ToList();
        var steps = delete.Select(r => $"지우기: {r.Kind} {r.From} ~ {r.To}")
            .Concat(add.Select(r => $"다시 넣기: {r.Kind} {r.From} ~ {r.To}{(r.Reason.Length > 0 ? $" '{r.Reason}'" : "")} (처리일자 {r.From})")).ToList();
        var changes = new List<string> { $"넣기: 장기부재   {from} ~ {to}   '{reason}'" };
        changes.AddRange(fill.Select(r => $"넣기: 이용   {r.From} ~ {r.To}"));
        return new(steps, delete, add, null) { Changes = changes };
    }

    public static async Task<List<ContractRow>> InsertAbsenceAsync(IPage page, AbsPerson p, List<ContractRow> rows, ScareStop s, Action<string> log)
    {
        var plan = InsertPlan(rows, s.From, s.To, s.Reason);
        if (plan.Refuse != null) throw new InvalidOperationException(plan.Refuse);
        var ops = plan.Delete.Select(r => new Op("del", r, $"지우기: {r.Kind} {r.From} ~ {r.To}"))
            .Concat(plan.Add.Select(r => new Op("add", r, $"넣기: {r.Kind} {r.From} ~ {r.To}"))).ToList();
        var cur = await RunOpsAsync(page, p, rows, ops, log);
        log("맞광에 장기부재를 넣었어요.");
        return cur;
    }

    public static async Task<List<ContractRow>> FixPeriodAsync(IPage page, AbsPerson p, List<ContractRow> rows, ContractRow target,
                                                               string newFrom, string newTo, Action<string> log)
    {
        var plan = PeriodPlan(rows, target, newFrom, newTo);
        if (plan.Refuse != null) throw new InvalidOperationException(plan.Refuse);
        var ops = plan.Delete.Select(r => new Op("del", r, $"지우기: {r.Kind} {r.From} ~ {r.To}"))
            .Concat(plan.Add.Select(r => new Op("add", r, $"다시 넣기: {r.Kind} {r.From} ~ {r.To}"))).ToList();
        var cur = await RunOpsAsync(page, p, rows, ops, log);
        log("맞광 기간 고치기를 마쳤어요.");
        return cur;
    }

    // ---------------------------------------------------------------- goodeos 실적 지우기
    /// <summary>실적등록 화면에서 그날·그 시간 실적 한 건만 지운다 (일정은 그대로). 그 줄이 정확히 하나일 때만.</summary>
    public static async Task DeleteResultAsync(IPage page, AbsPerson p, DayResult r, Action<string> log)
    {
        var d = DateOnly.ParseExact(r.Date, "yyyyMMdd", CultureInfo.InvariantCulture);
        if (r.Start.Length == 0 || r.Worker.Length == 0) throw new WorkError("실적 시간이나 지원사를 몰라서 지우지 않았어요.");
        var dlg = new Dialogs(page);
        foreach (var (y, m) in new[] { Work.PlanMonth(d), (d.Year, d.Month) }.Distinct())
        {
            try { await Work.OpenResultAsync(page, p.Name, r.Worker, y, m); }
            catch (WorkError) { break; }
            var seqs = await page.EvaluateAsync<JsonElement>(@"(a) => {
  const n = v => String(v || '').replace(/\D/g, '').padStart(4, '0');
  return [...document.querySelectorAll('#DIV_LAYER #TBL_SVC tbody tr[seq]')]
    .filter(t => t.getAttribute('date') === a.date && n((t.querySelector('#from_time') || {}).value) === a.from && n((t.querySelector('#to_time') || {}).value) === a.to)
    .map(t => t.getAttribute('seq'));
}", new { date = r.Date, from = Work.Hhmm(r.Start), to = Work.Hhmm(r.End) });
            var list = seqs.Strings();
            if (list.Count == 0) continue;
            if (list.Count > 1) throw new WorkError("같은 시간 실적이 여러 개라 지우지 않았어요. 맞광에서 직접 확인해 주세요.");
            if (await Work.DeleteResultAsync(page, dlg, list[0], d) != "done") throw new WorkError("지울 실적이 이미 없어요.");
            log($"실적 지움: {p.Name} {d:MM-dd} {r.Svc} {r.Start}~{r.End}");
            return;
        }
        if (await GroupAbsentAsync(page, p, r, d, log)) return;
        throw new WorkError($"실적등록·단체프로그램 실적 어디에서도 {d:MM-dd} {r.Start}~{r.End} 실적을 찾지 못했어요.");
    }

    public const string GroupUrl = AppInfo.Site + "/result/group_result.php";

    const string GroupFindJs = @"async (a) => {
  const post = async (u, d) => (await fetch(u, {method: 'POST', headers: {'Content-Type': 'application/x-www-form-urlencoded'}, body: new URLSearchParams(d)})).text();
  const tb = h => new DOMParser().parseFromString('<table>' + h + '</table>', 'text/html');
  const j = JSON.parse(await post('./gp_list.php', {year: a.y, month: a.m}));
  const n = v => String(v || '').replace(/\D/g, '');
  const progs = [...tb(j.html || '').querySelectorAll('tr[id^=ROW_]')].map(t => {
    const c = [...t.cells].map(x => x.textContent.trim());
    return {seq: t.id.slice(4), day: parseInt(c[1]), svc: c[2], title: c[3], from: n(c[4]).padStart(4, '0'), to: n(c[5]).padStart(4, '0')};
  }).filter(g => g.day === a.day && g.from === a.from && g.to === a.to);
  const out = [];
  for (const g of progs) {
    const doc = new DOMParser().parseFromString(await post('./gp_result_reg.php', {bodyid: 'DIV_LAYER', parent: '', seq: g.seq}), 'text/html');
    for (const t of doc.querySelectorAll('tr[jumin]')) {
      const c = [...t.cells].map(x => x.textContent.trim());
      if (c[1] === a.name && n(c[2]) === a.birth)
        out.push({seq: g.seq, svc: g.svc, title: g.title, jumin: t.getAttribute('jumin'), flag: t.getAttribute('attend_flag')});
    }
  }
  return out;
}";

    /// <summary>실적등록에 없으면 단체프로그램 실적에서 찾아 그분만 미참으로 바꾼다. 정확히 한 곳일 때만.</summary>
    static async Task<bool> GroupAbsentAsync(IPage page, AbsPerson p, DayResult r, DateOnly d, Action<string> log)
    {
        await GotoAsync(page, GroupUrl);
        var arg = new { y = d.Year.ToString(), m = d.Month.ToString(), day = d.Day, from = Work.Hhmm(r.Start), to = Work.Hhmm(r.End),
                        name = p.Name, birth = new string(p.Birth.Where(char.IsDigit).ToArray()) };
        var hits = (await page.EvaluateAsync<JsonElement>(GroupFindJs, arg)).EnumerateArray()
            .Where(h => h.GetProperty("flag").GetString() == "Y").ToList();
        if (hits.Count == 0) return false;
        if (hits.Count > 1) throw new WorkError("단체프로그램 실적 여러 곳에 참석으로 되어 있어 바꾸지 않았어요. 맞광에서 직접 확인해 주세요.");
        var h = hits[0];
        string seq = h.GetProperty("seq").GetString()!, jumin = h.GetProperty("jumin").GetString()!;
        var res = await page.EvaluateAsync<string>(@"async (a) => {
  const h = 'application/x-www-form-urlencoded';
  const pop = new DOMParser().parseFromString(await (await fetch('./gp_rst_person.php', {method: 'POST', headers: {'Content-Type': h},
    body: new URLSearchParams({parent: '#DIV_LAYER', bodyid: 'DIV_LAYER_SUB', seq: a.seq, jumin: a.jumin})})).text(), 'text/html');
  const v = id => ((pop.getElementById(id) || {}).value || '').replace(':', '');
  const rm = pop.getElementById('remark');
  const r = await fetch('./gp_rst_person_set.php', {method: 'POST', headers: {'Content-Type': h},
    body: new URLSearchParams({seq: a.seq, jumin: a.jumin, attend_flag: 'N', remark: rm ? rm.value : '', from_time: v('from_time') || a.from, to_time: v('to_time') || a.to})});
  return await r.text();
}", new { seq, jumin, from = arg.from, to = arg.to });
        if (!res.Contains("success")) throw new WorkError("단체프로그램 실적 미참 처리에 실패했어요: " + res.Trim());
        var after = (await page.EvaluateAsync<JsonElement>(GroupFindJs, arg)).EnumerateArray()
            .Where(x => x.GetProperty("seq").GetString() == seq).ToList();
        if (after.Count != 1 || after[0].GetProperty("flag").GetString() == "Y")
            throw new WorkError("단체프로그램 실적에서 미참으로 바뀌었는지 확인하지 못했어요. 맞광에서 확인해 주세요.");
        log($"단체프로그램 실적 미참: {p.Name} {d:MM-dd} {h.GetProperty("svc").GetString()} {h.GetProperty("title").GetString()}");
        return true;
    }

    // ---------------------------------------------------------------- s-care
    const string ScarePostJs = @"() => { window.__absPost = async (url, data) => {
  const r = await fetch(url, {method: 'POST', headers: {'Content-Type': 'application/x-www-form-urlencoded; charset=UTF-8', 'eicsAjax': 'true'},
                              body: new URLSearchParams(data)});
  const j = await r.json();
  if (j.sessionOut) throw new Error('login');
  return j;
}; }";

    static async Task<IPage> ScarePageAsync(Pw pw)
    {
        if (!ScarePlan.ChromeAlive())
            throw new ScareNeedLogin("s-care 크롬이 꺼져 있어요. [s-care 열기]를 누르고 로그인해 주세요.");
        var page = pw.Context.Pages.FirstOrDefault(ScarePlan.LoggedIn)
                   ?? throw new ScareNeedLogin("s-care에 로그인되어 있지 않아요. [s-care 열기]를 누르고 로그인해 주세요.");
        await ScarePlan.DismissDialogAsync(page);
        await page.EvaluateAsync(ScarePostJs);
        return page;
    }

    /// <summary>s-care에서 이름+생년월일이 같은 분과 서비스중지이력. 못 찾으면 null.</summary>
    public static async Task<ScareInfo?> ScareLookupAsync(string name, string birth)
    {
        if (!ScarePlan.ChromeAlive())
            throw new ScareNeedLogin("s-care 크롬이 꺼져 있어서 시스템을 못 읽었어요. [s-care 열기]로 로그인한 뒤 다시 불러와 주세요.");
        using var working = ScarePlan.Working();
        await using var pw = await Pw.ConnectAsync(ScarePlan.Cdp);
        var page = await ScarePageAsync(pw);
        JsonElement res;
        try
        {
            res = await page.EvaluateAsync<JsonElement>(@"async (a) => {
  const j = await window.__absPost('/svc/selectSvcStaMngList.do', {page: '1', rows: '100', schSido: '26', schSigngu: '26500', schAgen: 'A26500005', schTgtrNm: a.name, schProvStaCd: ''});
  const list = (j.resultList || []).filter(r => r.tgtrNm === a.name && String(r.birthYmd || '').replace(/\D/g, '') === a.birth);
  if (!list.length) return [];
  const pick = list.find(r => r.provStaCd !== 'E') || list[0];
  const s = await window.__absPost('/tgtr/selectTgtrSvcStopList.do', {page: '1', rows: '100', tgtrId: pick.tgtrId, schTgtrId: pick.tgtrId});
  return [[pick.tgtrId, pick.provStaCd || '', pick.provStaCdNm || '', pick.astntUsrNm || ''],
          (s.resultList || []).map(x => [x.stopSeCdNm || '', x.stopBgnDe || '', x.stopEndDe || '', x.stopRsn || '', x.regUsrNm || '', x.stopRegDt || ''])];
}", new { name, birth = Regex.Replace(birth, @"\D", "") });
        }
        catch (PlaywrightException e) when (e.Message.Contains("login"))
        {
            throw new ScareNeedLogin("s-care 로그인이 풀렸어요. 크롬 창에서 다시 로그인해 주세요.");
        }
        if (res.GetArrayLength() < 2) return null;
        var h = res[0].Strings();
        var stops = res[1].EnumerateArray().Select(x => x.Strings())
            .Select(v => new ScareStop(v[0], Ymd(v[1]), Ymd(v[2]), v[3], v[4], Ymd(v[5]))).ToList();
        return new ScareInfo(h[0], h[1], h[2], h[3], stops);
    }

    /// <summary>보이는 s-care 창에서 서비스상태관리 → 그 분 → 서비스중지 칸을 채우고 [서비스중지]를 누른다 (화면에서 [진행]을 누른 뒤에만).
    /// 칸이 그대로 채워졌는지 보고 누르며, 누른 뒤 중지이력을 다시 읽어 들어갔는지 확인한다.</summary>
    /// <summary>서비스상태관리를 새로 열고 그분 줄을 눌러 상세 창을 띄운다 (종결 줄은 뺀다).</summary>
    static async Task<IFrame> ScareOpenDetailAsync(IPage page, string name, string birth, Action<string> log)
    {
        log("s-care 서비스상태관리를 여는 중...");
        // 이미 서비스상태관리 화면이면 옛 화면에서 검색하고 곧 새 화면으로 바뀌어 버린다 → 옛 화면에 표시를 해 두고 새 화면을 기다린다
        await page.EvaluateAsync("() => { const f = document.querySelector('iframe[name=mnifrm_m]'); try { if (f) f.contentWindow.__absOld = 1; } catch (e) { } goMenuLink('/svc/SvcStaMng.do', 'EI0303'); }");
        await page.WaitForFunctionAsync(
            "() => { const f = document.querySelector('iframe[name=mnifrm_m]'); return f && !f.contentWindow.__absOld && f.contentWindow.location.pathname.includes('SvcStaMng') &&" +
            " f.contentDocument.readyState === 'complete' && f.contentWindow.jQuery && f.contentWindow.goSearch && f.contentDocument.querySelector('#schTgtrNm'); }",
            null, new() { Timeout = 20000 });
        await Task.Delay(1000);
        var f = ScarePlan.FrameOf(page);
        await f.EvaluateAsync("(n) => { window.jQuery('#schTgtrNm').val(n); goSearch(); }", name);
        var bd = Regex.Replace(birth, @"\D", "");
        var rowId = "";
        for (int i = 0; i < 40 && rowId.Length == 0; i++)
        {
            await Task.Delay(300);
            rowId = await f.EvaluateAsync<string>(@"(a) => {
  // 이름은 단추(input/button) 안에 있어서 글자와 단추 값을 함께 본다. 종결된 줄은 뺀다.
  const hits = [];
  for (const tr of document.querySelectorAll('#tgtrGrid tr.jqgrow')) {
    const vals = [...tr.cells].map(td => (td.innerText || '').trim())
      .concat([...tr.querySelectorAll('input,button,a')].map(e => (e.value || e.textContent || '').trim()));
    if (vals.some(v => v.replace(/\s/g, '').includes(a.name)) && vals.some(v => v.replace(/\D/g, '') === a.birth)) hits.push([tr.id, tr.innerText.includes('종결')]);
  }
  const live = hits.filter(h => !h[1]);
  return live.length === 1 ? live[0][0] : (live.length > 1 ? 'MANY' : '');
}", new { name, birth = bd });
        }
        if (rowId == "MANY") throw new ScareError($"s-care 서비스상태관리에 {name}({birth}) 어르신이 여러 줄 있어서 넣지 않았어요. s-care 화면을 확인해 주세요.");
        if (rowId.Length == 0) throw new ScareError($"s-care 서비스상태관리에서 {name}({birth}) 어르신을 찾지 못했어요.");
        await f.Locator($"#tgtrGrid tr[id='{rowId}'] td").Nth(3).ClickAsync();
        await f.WaitForFunctionAsync("() => { const e = document.querySelector('#provStaCd'); return e && e.value && document.querySelector('#stopBgnDe1') && [...document.querySelectorAll('.detail_area')].some(d => d.offsetParent !== null); }", null, new() { Timeout = 15000 });
        await Task.Delay(500);
        return f;
    }

    public static async Task ScareFillAsync(string name, string birth, ContractRow g, Action<string> log)
    {
        if (!ScarePlan.ChromeAlive())
            throw new ScareNeedLogin("s-care 크롬이 꺼져 있어요. [s-care 열기]로 로그인한 뒤 다시 눌러 주세요.");
        await using var pw = await Pw.ConnectAsync(ScarePlan.Cdp);
        await InWorkTabAsync(pw, page => FillOnPageAsync(page, name, birth, g, log), log);
    }

    /// <summary>로그인된 s-care 탭은 건드리지 않고 새 탭을 열어 일한다 (같은 크롬이라 로그인은 그대로).
    /// 잘 끝나면 새 탭을 닫고, 문제가 생기면 사람이 보도록 남겨 둔다.</summary>
    static async Task InWorkTabAsync(Pw pw, Func<IPage, Task> work, Action<string> log)
    {
        using var working = ScarePlan.Working();
        await ScarePageAsync(pw); // 로그인 확인
        var page = await pw.Context.NewPageAsync();
        ScarePlan.AcceptSessionAlerts(page);
        bool ok = false;
        try
        {
            await page.GotoAsync(ScarePlan.Home);
            await page.WaitForLoadStateAsync();
            if (!ScarePlan.LoggedIn(page))
                throw new ScareNeedLogin("s-care에 로그인되어 있지 않아요. [s-care 열기]를 누르고 로그인해 주세요.");
            await page.EvaluateAsync(ScarePostJs);
            await page.BringToFrontAsync();
            await work(page);
            ok = true;
        }
        finally
        {
            if (ok || ScarePlan.Mode() == "hidden") await Pw.CloseQuietly(page);
            else log("확인할 수 있게 s-care 작업 탭을 열어 뒀어요. 다 보면 그 탭을 닫아 주세요.");
        }
    }

    static async Task FillOnPageAsync(IPage page, string name, string birth, ContractRow g, Action<string> log)
    {
        var f = await ScareOpenDetailAsync(page, name, birth, log);
        var st = await f.EvaluateAsync<string>("() => (document.querySelector('#provStaCd') || {}).value || ''");
        if (st != "S") throw new ScareError("s-care에서 '서비스중'인 분만 중지이력을 넣을 수 있어요. 지금 상태를 확인해 주세요.");
        await f.WaitForFunctionAsync("() => { const e = document.querySelector('#stopBgnDe1'); return e && e.offsetParent !== null; }", null, new() { Timeout = 15000 });
        await f.EvaluateAsync(@"(a) => {
  const $ = window.jQuery;
  $('#stopBgnDe1').val(a.from).trigger('change'); $('#stopEndDe1').val(a.to).trigger('change');
  $('#aplctTy1').prop('checked', true).trigger('click');
  $('#stopSeCd1').val('LB').trigger('change');
  $('#stopRsn1').val(a.reason).trigger('change');
  document.querySelector('#stopRsn1').scrollIntoView({block: 'center'});
}", new { from = g.From, to = g.To, reason = g.StopReason });
        var got = await f.EvaluateAsync<JsonElement>("() => [$('#stopBgnDe1').val(), $('#stopEndDe1').val(), $('#stopSeCd1').val(), $('#stopRsn1').val(), $('[name=aplctTy]:checked').val() || '']");
        var v = got.Strings();
        if (v.Count < 5 || Ymd(v[0]) != g.From || Ymd(v[1]) != g.To || v[2] != "LB" || v[3] != g.StopReason || v[4] != "A")
            throw new ScareError("s-care 칸이 제대로 채워지지 않아서 [서비스중지]를 누르지 않았어요. s-care 화면을 확인해 주세요.");
        log("s-care 칸을 채웠어요. [서비스중지]를 누르는 중...");

        // [서비스중지] → '…로(으로) 변경 하시겠습니까?' 확인은 '예', 그 뒤 알림은 모아 둔다
        var msgs = new List<string>();
        async void OnDialog(object? _, IDialog d)
        {
            lock (msgs) msgs.Add(d.Message);
            try
            {
                await d.AcceptAsync();
            }
            catch
            {
            }
        }
        page.Dialog += OnDialog;
        try
        {
            var btn = f.Locator("[onclick*='insertSvcStop']");
            if (await btn.CountAsync() > 0 && await btn.First.IsVisibleAsync()) await btn.First.ClickAsync();
            else await f.EvaluateAsync("() => insertSvcStop()");
            for (int i = 0; i < 60; i++) // 저장되면 상세 창이 닫힌다
            {
                await Task.Delay(300);
                var open = await f.EvaluateAsync<bool>("() => { const e = document.querySelector('#stopBgnDe1'); return !!(e && e.offsetParent !== null); }");
                List<string> now;
                lock (msgs) now = msgs.ToList();
                if (!open || now.Any(m => !m.Contains("하시겠습니까"))) break;
            }
            await Task.Delay(800);
        }
        finally
        {
            page.Dialog -= OnDialog;
        }
        List<string> all;
        lock (msgs) all = msgs.ToList();
        var other = all.Where(m => !m.Contains("하시겠습니까")).ToList();
        if (other.Count > 0) log($"s-care 알림: {string.Join(" / ", other)}");

        // 정말 들어갔는지 중지이력을 다시 읽어 본다
        var after = await ScareLookupAsync(name, birth);
        if (after == null || !after.Stops.Any(x => x.From == g.From && x.To == g.To))
            throw new ScareError("s-care 서비스중지이력에서 새 기록이 보이지 않아요." + (other.Count > 0 ? $" (s-care 알림: {string.Join(" / ", other)})" : "") +
                                 " s-care 화면을 확인해 주세요.");
        log($"s-care 서비스중지이력에 들어갔어요: {g.From} ~ {g.To}");

        // 이미 끝난 기간이면 '서비스중지' 상태로 남으므로 [서비스중]까지 눌러 되돌린다
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        if (string.CompareOrdinal(g.To, today) >= 0) return;
        await Task.Delay(1000);
        await ResumeOnPageAsync(page, name, birth, g.From, g.To, log);
    }

    /// <summary>s-care가 '서비스중지'인데 중지 기간이 이미 끝났으면 [서비스중]을 눌러 되돌린다 (화면에서 [진행]을 누른 뒤에만).
    /// from/to를 주면 상세 창의 중지 기간이 그것과 같을 때만 누른다.</summary>
    public static async Task ScareResumeAsync(string name, string birth, string? from, string? to, Action<string> log)
    {
        if (!ScarePlan.ChromeAlive())
            throw new ScareNeedLogin("s-care 크롬이 꺼져 있어요. [s-care 열기]로 로그인한 뒤 다시 눌러 주세요.");
        await using var pw = await Pw.ConnectAsync(ScarePlan.Cdp);
        await InWorkTabAsync(pw, page => ResumeOnPageAsync(page, name, birth, from, to, log), log);
    }

    static async Task ResumeOnPageAsync(IPage page, string name, string birth, string? from, string? to, Action<string> log)
    {
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        var f = await ScareOpenDetailAsync(page, name, birth, log);
        var cur = (await f.EvaluateAsync<JsonElement>("() => [$('#provStaCd').val(), $('#stopBgnDe').val(), $('#stopEndDe').val()]")).Strings();
        if (cur.Count < 3) throw new ScareError("s-care 상세 창을 읽지 못했어요. s-care 화면을 확인해 주세요.");
        if (cur[0] == "S")
        {
            log("s-care는 이미 '서비스중'이에요.");
            return;
        }
        if (cur[0] != "D")
            throw new ScareError("s-care 상태가 '서비스중지'가 아니라서 [서비스중]을 누르지 않았어요. s-care 화면을 확인해 주세요.");
        string bgn = Ymd(cur[1]), end = Ymd(cur[2]);
        if (from != null && to != null && (bgn != from || end != to))
            throw new ScareError($"s-care 상세 창의 중지 기간({bgn} ~ {end})이 {from} ~ {to}와 달라서 [서비스중]을 누르지 않았어요. s-care 화면을 확인해 주세요.");
        if (end.Length == 0 || string.CompareOrdinal(end, today) >= 0)
            throw new ScareError($"중지 기간({bgn} ~ {end})이 아직 안 끝나서 [서비스중]을 누르지 않았어요.");
        log($"중지 기간({bgn} ~ {end})이 끝나서 s-care [서비스중]을 누르는 중...");
        var msgs = new List<string>();
        async void OnDialog(object? _, IDialog d)
        {
            lock (msgs) msgs.Add(d.Message);
            try
            {
                await d.AcceptAsync();
            }
            catch
            {
            }
        }
        page.Dialog += OnDialog;
        try
        {
            var btn = f.Locator("[onclick*='updateSvcReProv']");
            if (await btn.CountAsync() > 0 && await btn.First.IsVisibleAsync()) await btn.First.ClickAsync();
            else await f.EvaluateAsync("() => updateSvcReProv()");
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(300);
                var open = await f.EvaluateAsync<bool>("() => [...document.querySelectorAll('.detail_area')].some(d => d.offsetParent !== null)");
                List<string> now;
                lock (msgs) now = msgs.ToList();
                if (!open || now.Any(m => !m.Contains("하시겠습니까"))) break;
            }
            await Task.Delay(800);
        }
        finally
        {
            page.Dialog -= OnDialog;
        }
        List<string> other;
        lock (msgs) other = msgs.Where(m => !m.Contains("하시겠습니까")).ToList();
        if (other.Count > 0) log($"s-care 알림: {string.Join(" / ", other)}");
        var fin = await ScareLookupAsync(name, birth);
        if (fin == null || fin.StatusCd != "S")
            throw new ScareError("s-care가 아직 '서비스중'으로 바뀌지 않았어요." + (other.Count > 0 ? $" (s-care 알림: {string.Join(" / ", other)})" : "") + " s-care 화면을 확인해 주세요.");
        log("s-care 상태를 '서비스중'으로 돌려놓았어요.");
    }
}
