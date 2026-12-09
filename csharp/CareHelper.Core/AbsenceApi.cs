using CareHelper.Browser;
using CareHelper.Goodeos;
using CareHelper.Scare;

namespace CareHelper;

public sealed record AbsFoundEv(Dictionary<string, List<AbsPerson>> Found, string? Error);
public sealed record AbsFixDoneEv(bool Ok, string Msg);

/// <summary>장기부재 확인 화면이 부르는 기능. 읽기는 바로, 고치기는 화면에서 [진행]을 누른 한 줄만.</summary>
public sealed partial class Api
{
    const string AbsBusy = "장기부재 확인 작업이 이미 진행 중이에요. 끝난 뒤에 눌러 주세요.";

    /// <summary>이름마다 맞광 대상자를 찾는다 (동명이인이면 여러 명). 끝나면 a_found(AbsFoundEv).</summary>
    public string? AbsFind(List<string> names)
    {
        if (B["absence"].V) return AbsBusy;
        B["absence"].V = true;
        Thread(async () =>
        {
            AbsFoundEv ev;
            try
            {
                await using var pw = await GoodeosChrome.OpenSessionAsync();
                var page = await GoodeosChrome.GetPageAsync(pw);
                try
                {
                    var found = new Dictionary<string, List<AbsPerson>>();
                    foreach (var n in names)
                    {
                        _emit("a_log", $"{n} 찾는 중...");
                        found[n] = await Absence.FindAsync(page, n);
                    }
                    ev = new AbsFoundEv(found, null);
                }
                finally
                {
                    await Pw.CloseQuietly(page);
                }
            }
            catch (Exception e)
            {
                ev = new AbsFoundEv(new(), $"맞광에서 찾지 못했어요: {FirstLine(e)}");
            }
            finally
            {
                B["absence"].V = false;
                GoodeosChrome.ScheduleClose();
            }
            // 다 끝낸 뒤에 알린다: 화면이 받자마자 [불러오기] 다음 단계를 부르므로, 그 전에 '진행 중'을 풀어 둬야 한다
            _emit("a_found", ev);
        });
        return null;
    }

    /// <summary>한 분의 맞광 계약이력 + 기간 중 실적 + s-care 중지이력을 읽어 맞춰 본다.</summary>
    async Task<AbsReport> AbsReadOne(Microsoft.Playwright.IPage page, AbsPerson p)
    {
        _emit("a_log", $"{p.Name}({p.Birth}) 맞광 계약이력 읽는 중...");
        var rows = await Absence.ContractsAsync(page, p);
        var rep = new AbsReport { P = p, Rows = rows };
        try
        {
            _emit("a_log", $"{p.Name} s-care 서비스중지이력 읽는 중...");
            rep.Scare = await Absence.ScareLookupAsync(p.BaseName, p.Birth);
            if (rep.Scare == null) rep.ScareError = "s-care에서 이름·생년월일이 같은 분을 못 찾았어요.";
        }
        catch (Exception e)
        {
            rep.ScareError = e is ScareError ? e.Message : $"s-care를 읽지 못했어요: {FirstLine(e)}";
        }
        rep.Items = Absence.Compare(rows, rep.Scare?.Stops);
        var periods = rows.Where(r => r.Rst == "01").Select(r => (r.From, r.To));
        var months = Absence.Months(periods, DateOnly.FromDateTime(DateTime.Today));
        if (months.Count > 0)
        {
            _emit("a_log", $"{p.Name} 장기부재 기간 실적 보는 중...");
            Absence.AttachResults(rep.Items, await Absence.ResultsAsync(page, p, months));
        }
        return rep;
    }

    /// <summary>고른 분들을 차례로 읽는다. 한 분 끝날 때마다 a_report(AbsReport), 다 끝나면 a_done(DoneEv).</summary>
    const int AbsParallel = 4;

    public string? AbsLoad(List<AbsPerson> people)
    {
        if (B["absence"].V) return AbsBusy;
        B["absence"].V = true;
        Thread(async () =>
        {
            string? err = null;
            try
            {
                try
                {
                    await ScarePlan.EnsureLoginAsync(m => _emit("a_log", m));
                }
                catch (Exception e)
                {
                    _emit("a_log", FirstLine(e));
                }
                await using var pw = await GoodeosChrome.OpenSessionAsync();
                // 여러 분이면 탭을 여러 개 열어 동시에 읽는다 (한 번에 최대 AbsParallel 분)
                using var slots = new SemaphoreSlim(AbsParallel, AbsParallel);
                await Task.WhenAll(people.Select(p => Task.Run(async () =>
                {
                    await slots.WaitAsync();
                    Microsoft.Playwright.IPage? pg = null;
                    try
                    {
                        pg = await GoodeosChrome.GetPageAsync(pw);
                        _emit("a_report", await AbsReadOne(pg, p));
                    }
                    catch (Exception e)
                    {
                        _emit("a_log", $"[오류] {p.Name}: {FirstLine(e)}");
                    }
                    finally
                    {
                        if (pg != null) await Pw.CloseQuietly(pg);
                        slots.Release();
                    }
                })));
            }
            catch (Exception e)
            {
                err = $"불러오지 못했어요: {FirstLine(e)}";
            }
            finally
            {
                B["absence"].V = false;
                GoodeosChrome.ScheduleClose();
                _emit("a_done", new DoneEv(err));
            }
        });
        return null;
    }

    /// <summary>맞광 사유 글자를 시스템 것으로 맞춘다 (사용자가 확인 창에서 [진행]을 누른 뒤). 끝나면 다시 읽어 a_report, 그리고 a_fix_done.</summary>
    public string? AbsFixGoodeos(AbsReport rep, ContractRow target, string newReason)
    {
        if (B["absence"].V) return AbsBusy;
        var (_, refuse) = Absence.FixPlan(rep.Rows, target, newReason);
        if (refuse != null) return refuse;
        B["absence"].V = true;
        Thread(async () =>
        {
            try
            {
                await using var pw = await GoodeosChrome.OpenSessionAsync();
                var page = await GoodeosChrome.GetPageAsync(pw);
                try
                {
                    await Absence.FixReasonAsync(page, rep.P, rep.Rows, target, newReason, m => _emit("a_log", m));
                    _emit("a_report", await AbsReadOne(page, rep.P));
                    _emit("a_fix_done", new AbsFixDoneEv(true, $"{rep.P.Name} 맞광 사유를 고쳤어요."));
                }
                finally
                {
                    await Pw.CloseQuietly(page);
                }
            }
            catch (Exception e)
            {
                _emit("a_log", $"[멈춤] {FirstLine(e)}");
                _emit("a_fix_done", new AbsFixDoneEv(false, FirstLine(e)));
            }
            finally
            {
                B["absence"].V = false;
                GoodeosChrome.ScheduleClose();
            }
        });
        return null;
    }

    /// <summary>맞광 기간을 바꾼다 (앞뒤 줄도 같이 맞춤, 사용자가 확인 창에서 [진행]을 누른 뒤). 끝나면 다시 읽어 a_report, 그리고 a_fix_done.</summary>
    public string? AbsFixPeriod(AbsReport rep, ContractRow target, string newFrom, string newTo)
    {
        if (B["absence"].V) return AbsBusy;
        var plan = Absence.PeriodPlan(rep.Rows, target, newFrom, newTo);
        if (plan.Refuse != null) return plan.Refuse;
        B["absence"].V = true;
        Thread(async () =>
        {
            AbsFixDoneEv done;
            try
            {
                await using var pw = await GoodeosChrome.OpenSessionAsync();
                var page = await GoodeosChrome.GetPageAsync(pw);
                try
                {
                    await Absence.FixPeriodAsync(page, rep.P, rep.Rows, target, newFrom, newTo, m => _emit("a_log", m));
                    _emit("a_report", await AbsReadOne(page, rep.P));
                    done = new AbsFixDoneEv(true, $"{rep.P.Name} 맞광 기간을 고쳤어요.");
                }
                finally
                {
                    await Pw.CloseQuietly(page);
                }
            }
            catch (Exception e)
            {
                _emit("a_log", $"[멈춤] {FirstLine(e)}");
                done = new AbsFixDoneEv(false, FirstLine(e));
            }
            finally
            {
                B["absence"].V = false;
                GoodeosChrome.ScheduleClose();
            }
            _emit("a_fix_done", done);
        });
        return null;
    }

    /// <summary>기간 중 실적 한 건을 지운다 (확인 창에서 [진행]을 누른 뒤). 끝나면 다시 읽어 a_report, 그리고 a_fix_done.</summary>
    public string? AbsDeleteResult(AbsReport rep, DayResult r) => AbsDeleteResults(rep, new[] { r });

    /// <summary>실적 여러 건을 차례로 지운다. 하나라도 실패하면 거기서 멈춘다.</summary>
    public string? AbsDeleteResults(AbsReport rep, IReadOnlyList<DayResult> rs)
    {
        if (B["absence"].V) return AbsBusy;
        B["absence"].V = true;
        Thread(async () =>
        {
            AbsFixDoneEv done;
            try
            {
                await using var pw = await GoodeosChrome.OpenSessionAsync();
                var page = await GoodeosChrome.GetPageAsync(pw);
                try
                {
                    var n = 0;
                    try
                    {
                        foreach (var r in rs)
                        {
                            await Absence.DeleteResultAsync(page, rep.P, r, m => _emit("a_log", m));
                            n++;
                        }
                    }
                    catch (Exception e) when (rs.Count > 1)
                    {
                        _emit("a_report", await AbsReadOne(page, rep.P));
                        throw new WorkError($"{rs.Count}건 중 {n}건 지우고 멈췄어요: {FirstLine(e)}");
                    }
                    _emit("a_report", await AbsReadOne(page, rep.P));
                    done = new AbsFixDoneEv(true, rs.Count > 1 ? $"{rep.P.Name} 실적 {n}건을 지웠어요." : $"{rep.P.Name} 실적을 지웠어요.");
                }
                finally
                {
                    await Pw.CloseQuietly(page);
                }
            }
            catch (Exception e)
            {
                _emit("a_log", $"[멈춤] {FirstLine(e)}");
                done = new AbsFixDoneEv(false, FirstLine(e));
            }
            finally
            {
                B["absence"].V = false;
                GoodeosChrome.ScheduleClose();
            }
            _emit("a_fix_done", done);
        });
        return null;
    }

    /// <summary>시스템에만 있는 장기부재를 맞광에 넣는다 (확인 창에서 [진행]을 누른 뒤). 끝나면 다시 읽어 a_report, 그리고 a_fix_done.</summary>
    public string? AbsInsertGoodeos(AbsReport rep, ScareStop st)
    {
        if (B["absence"].V) return AbsBusy;
        var plan = Absence.InsertPlan(rep.Rows, st.From, st.To, st.Reason);
        if (plan.Refuse != null) return plan.Refuse;
        B["absence"].V = true;
        Thread(async () =>
        {
            AbsFixDoneEv done;
            try
            {
                await using var pw = await GoodeosChrome.OpenSessionAsync();
                var page = await GoodeosChrome.GetPageAsync(pw);
                try
                {
                    await Absence.InsertAbsenceAsync(page, rep.P, rep.Rows, st, m => _emit("a_log", m));
                    _emit("a_report", await AbsReadOne(page, rep.P));
                    done = new AbsFixDoneEv(true, $"{rep.P.Name} 맞광에 장기부재를 넣었어요.");
                }
                finally
                {
                    await Pw.CloseQuietly(page);
                }
            }
            catch (Exception e)
            {
                _emit("a_log", $"[멈춤] {FirstLine(e)}");
                done = new AbsFixDoneEv(false, FirstLine(e));
            }
            finally
            {
                B["absence"].V = false;
                GoodeosChrome.ScheduleClose();
            }
            _emit("a_fix_done", done);
        });
        return null;
    }

    /// <summary>시스템에 넣어도 되는지 (안 되면 이유).</summary>
    public static string? ScareInsertRefuse(AbsReport rep, string from, string to)
    {
        if (rep.Scare == null) return rep.ScareError ?? "s-care에서 이 분을 찾지 못해서 넣을 수 없어요.";
        if (rep.Scare.Closed) return "s-care에서 종결된 분이라 중지이력을 넣을 수 없어요.";
        if (rep.Scare.Stops.Any(s => string.CompareOrdinal(s.From, to) <= 0 && string.CompareOrdinal(from, s.To) <= 0))
            return "s-care에 이미 겹치는 기록이 있어서 넣지 않아요.";
        return null;
    }

    /// <summary>사용자가 직접 적은 장기부재를 맞광·시스템(고른 곳)에 새로 넣는다. 맞광 먼저, 맞광이 실패하면 시스템은 하지 않는다.</summary>
    public string? AbsAddNew(AbsReport rep, string from, string to, string reason, bool goodeos, bool scare)
    {
        if (B["absence"].V) return AbsBusy;
        from = Absence.Ymd(from);
        to = Absence.Ymd(to);
        if (goodeos && Absence.InsertPlan(rep.Rows, from, to, reason).Refuse is { } r1) return r1;
        if (scare && ScareInsertRefuse(rep, from, to) is { } r2) return r2;
        B["absence"].V = true;
        Thread(async () =>
        {
            AbsFixDoneEv done;
            try
            {
                if (goodeos)
                {
                    await using var pw = await GoodeosChrome.OpenSessionAsync();
                    var page = await GoodeosChrome.GetPageAsync(pw);
                    try
                    {
                        var st = new ScareStop("장기부재", from, to, reason, "", "");
                        await Absence.InsertAbsenceAsync(page, rep.P, rep.Rows, st, m => _emit("a_log", m));
                    }
                    finally
                    {
                        await Pw.CloseQuietly(page);
                    }
                }
                if (scare)
                    await ScarePlan.EnsureLoginAsync(m => _emit("a_log", m));
                    await Absence.ScareFillAsync(rep.P.BaseName, rep.P.Birth, new ContractRow("", from, to, "01", reason, "", "", "N", ""), m => _emit("a_log", m));
                {
                    await using var pw = await GoodeosChrome.OpenSessionAsync();
                    var page = await GoodeosChrome.GetPageAsync(pw);
                    try
                    {
                        _emit("a_report", await AbsReadOne(page, rep.P));
                    }
                    finally
                    {
                        await Pw.CloseQuietly(page);
                    }
                }
                done = new AbsFixDoneEv(true, $"{rep.P.Name} 장기부재를 넣었어요." );
            }
            catch (Exception e)
            {
                _emit("a_log", $"[멈춤] {FirstLine(e)}");
                done = new AbsFixDoneEv(false, FirstLine(e));
            }
            finally
            {
                B["absence"].V = false;
                GoodeosChrome.ScheduleClose();
            }
            _emit("a_fix_done", done);
        });
        return null;
    }

    /// <summary>s-care에 기록이 아예 없을 때만: 보이는 s-care 창에서 칸을 채우고 [서비스중지]까지 누른다. 시스템에서 종결된 분은 하지 않는다.</summary>
    public string? AbsFillScare(AbsReport rep, ContractRow g)
    {
        if (B["absence"].V) return AbsBusy;
        if (rep.Scare == null) return "s-care에서 이 분을 찾지 못해서 넣을 수 없어요.";
        if (rep.Scare.Closed) return "s-care에서 종결된 분이라 중지이력을 넣을 수 없어요.";
        if (rep.Scare.Stops.Any(s => string.CompareOrdinal(s.From, g.To) <= 0 && string.CompareOrdinal(g.From, s.To) <= 0))
            return "s-care에 이미 겹치는 기록이 있어서 넣지 않아요.";
        B["absence"].V = true;
        Thread(async () =>
        {
            try
            {
                await ScarePlan.EnsureLoginAsync(m => _emit("a_log", m));
                await Absence.ScareFillAsync(rep.P.BaseName, rep.P.Birth, g, m => _emit("a_log", m));
                try
                {
                    await using var pw = await GoodeosChrome.OpenSessionAsync();
                    var page = await GoodeosChrome.GetPageAsync(pw);
                    try
                    {
                        _emit("a_report", await AbsReadOne(page, rep.P));
                    }
                    finally
                    {
                        await Pw.CloseQuietly(page);
                        GoodeosChrome.ScheduleClose();
                    }
                }
                catch (Exception e)
                {
                    _emit("a_log", $"다시 읽지 못했어요: {FirstLine(e)}");
                }
                _emit("a_fix_done", new AbsFixDoneEv(true, "s-care에 장기부재 기록을 넣었어요."));
            }
            catch (Exception e)
            {
                _emit("a_log", $"[멈춤] {FirstLine(e)}");
                _emit("a_fix_done", new AbsFixDoneEv(false, FirstLine(e)));
            }
            finally
            {
                B["absence"].V = false;
            }
        });
        return null;
    }

    /// <summary>시스템이 '서비스중지'인데 중지 기간이 이미 끝난 분: [서비스중]을 눌러 되돌린다. → 시작 못 하면 이유</summary>
    public string? AbsScareResume(AbsReport rep, ScareStop s)
    {
        if (B["absence"].V) return AbsBusy;
        if (rep.Scare == null) return "s-care에서 이 분을 찾지 못했어요.";
        B["absence"].V = true;
        Thread(async () =>
        {
            try
            {
                await ScarePlan.EnsureLoginAsync(m => _emit("a_log", m));
                await Absence.ScareResumeAsync(rep.P.BaseName, rep.P.Birth, s.From, s.To, m => _emit("a_log", m));
                try
                {
                    await using var pw = await GoodeosChrome.OpenSessionAsync();
                    var page = await GoodeosChrome.GetPageAsync(pw);
                    try
                    {
                        _emit("a_report", await AbsReadOne(page, rep.P));
                    }
                    finally
                    {
                        await Pw.CloseQuietly(page);
                        GoodeosChrome.ScheduleClose();
                    }
                }
                catch (Exception e)
                {
                    _emit("a_log", $"다시 읽지 못했어요: {FirstLine(e)}");
                }
                _emit("a_fix_done", new AbsFixDoneEv(true, "s-care를 '서비스중'으로 돌려놓았어요."));
            }
            catch (Exception e)
            {
                _emit("a_log", $"[멈춤] {FirstLine(e)}");
                _emit("a_fix_done", new AbsFixDoneEv(false, FirstLine(e)));
            }
            finally
            {
                B["absence"].V = false;
            }
        });
        return null;
    }
}
