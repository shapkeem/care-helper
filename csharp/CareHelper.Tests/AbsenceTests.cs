using CareHelper.Goodeos;
using Xunit;

namespace CareHelper.Tests;

public class AbsenceTests
{
    static ContractRow R(string seq, string from, string to, string rst = "", string stop = "", string etc = "") =>
        new(seq, from, to, rst, stop, etc, from, "N", "Y");

    static ScareStop S(string from, string to, string reason, string kind = "장기부재") => new(kind, from, to, reason, "담당", "2026-09-27");

    [Fact]
    public void CompareFindsEachKind()
    {
        var rows = new List<ContractRow>
        {
            R("5", "2026-05-29", "9999-12-31"),
            R("4", "2026-05-12", "2026-05-28", "01", "일본 여행으로 인한 장기부재"),
            R("3", "2026-03-01", "2026-03-10", "01", "입원"),
            R("2", "2025-11-26", "2025-12-04", "01", "자녀집  방문"),
            R("1", "2025-01-01", "2025-01-09", "01", "가"),
        };
        var stops = new List<ScareStop>
        {
            S("2025-11-26", "2025-12-04", "자녀집 방문"),
            S("2026-05-12", "2026-05-28", "일본 여행으로 인한 장기 부재 (오사카)"),
            S("2025-01-02", "2025-01-09", "가"),
            S("2026-07-01", "2026-07-05", "요양"),
        };
        var items = Absence.Compare(rows, stops);
        Assert.Equal(5, items.Count);
        Assert.Equal(new[] { "기간 다름" }, items[0].Issues);
        Assert.True(items[1].Same); // 띄어쓰기만 다르면 같음
        Assert.Equal(new[] { "시스템에 없음" }, items[2].Issues);
        Assert.True(items[2].NotInScare);
        Assert.Equal(new[] { "사유 글자 다름" }, items[3].Issues);
        Assert.Equal(new[] { "맞광에 없음" }, items[4].Issues);
    }

    [Fact]
    public void ResultsInPeriodAreFlagged()
    {
        var items = Absence.Compare(new[] { R("2", "2026-05-12", "2026-05-28", "01", "가") }, new[] { S("2026-05-12", "2026-05-28", "가") });
        Absence.AttachResults(items, new() { new("20260511", "a", "", "", ""), new("20260518", "전화", "11:49", "11:50", "x"), new("20260529", "a", "", "", "") });
        Assert.Equal(new[] { "기간 중 실적 1건" }, items[0].Issues);
        Assert.Single(items[0].Results);
    }

    [Fact]
    public void FixPlanDeletesAboveAndReaddsOldestFirst()
    {
        var rows = new List<ContractRow>
        {
            R("5", "2026-06-09", "9999-12-31"),
            R("4", "2026-06-02", "2026-06-08", "99", etc: "퇴원"),
            R("3", "2026-05-23", "2026-06-01"),
            R("2", "2026-05-12", "2026-05-22", "01", "급성신후신염"),
        };
        var (steps, refuse) = Absence.FixPlan(rows, rows[3], "급성신우신염");
        Assert.Null(refuse);
        Assert.Equal(7, steps.Count);
        Assert.StartsWith("지우기: 이용 2026-06-09", steps[0]);
        Assert.StartsWith("사유 고치기", steps[3]);
        Assert.StartsWith("다시 넣기: 이용 2026-05-23", steps[4]);
        Assert.StartsWith("다시 넣기: 이용 2026-06-09", steps[6]);
    }

    [Fact]
    public void ClosedRowAboveIsRememberedAndReadded()
    {
        var rows = new List<ContractRow>
        {
            R("4", "2026-11-30", "2026-11-30", "03", "사망") with { EndDt = "2026-11-30" },
            R("3", "2026-01-01", "2026-11-29"),
            R("2", "2025-12-20", "2025-12-31", "01", "가"),
            R("1", "2020-01-01", "2025-12-19"),
        };
        Assert.Null(Absence.FixPlan(rows, rows[2], "나").Refuse);
        var plan = Absence.InsertPlan(rows, "2026-03-01", "2026-03-10", "입원");
        Assert.Null(plan.Refuse);
        Assert.Equal(new[] { "4", "3" }, plan.Delete.Select(r => r.Seq));
        var last = plan.Add[^1];
        Assert.Equal(("03", "2026-11-30", "사망"), (last.Rst, last.EndDt, last.Reason));
    }

    [Fact]
    public void ScareClosedBlocksInsert()
    {
        Assert.True(new ScareInfo("t", "E", "서비스종결", "", new()).Closed);
        Assert.False(new ScareInfo("t", "S", "서비스중", "", new()).Closed);
    }

    [Fact]
    public void MonthsStopAtToday()
    {
        var m = Absence.Months(new[] { ("2026-05-18", "2026-06-08") }, new DateOnly(2026, 6, 3));
        Assert.Equal(new[] { 2026, 5, 18, 31 }, m[0]);
        Assert.Equal(new[] { 2026, 6, 1, 3 }, m[1]);
    }

    [Fact]
    public void TwinLetterIsDroppedForScare()
    {
        Assert.Equal("홍길순", Absence.BaseName("홍길순A"));
        Assert.Equal("홍길순", Absence.BaseName("홍길순 B"));
        Assert.Equal("홍길순", Absence.BaseName("홍길순"));
        Assert.Equal("홍길순", new AbsPerson("홍길순B", "1940-01-01", "", "이용", new()).BaseName);
    }

    static List<ContractRow> Yang() => new()
    {
        R("5", "2026-05-29", "9999-12-31"),
        R("4", "2026-05-12", "2026-05-28", "01", "일본 여행"),
        R("3", "2025-12-05", "2026-05-11"),
        R("2", "2025-11-26", "2025-12-04", "01", "자녀집 방문"),
        R("1", "2020-07-21", "2025-11-25"),
    };

    [Fact]
    public void PeriodPlanShortensAndMovesNextRow()
    {
        var rows = Yang();
        var plan = Absence.PeriodPlan(rows, rows[1], "2026-05-12", "2026-05-25");
        Assert.Null(plan.Refuse);
        Assert.Equal(new[] { "5", "4" }, plan.Delete.Select(r => r.Seq));
        Assert.Equal(("2026-05-12", "2026-05-25"), (plan.Add[0].From, plan.Add[0].To));
        Assert.Equal(("2026-05-26", "9999-12-31"), (plan.Add[1].From, plan.Add[1].To));
        Assert.Equal("일본 여행", plan.Add[0].Reason);
    }

    [Fact]
    public void PeriodPlanMovingStartAlsoChangesPreviousRow()
    {
        var rows = Yang();
        var plan = Absence.PeriodPlan(rows, rows[1], "20260510", "2026-05-28");
        Assert.Null(plan.Refuse);
        Assert.Equal(new[] { "5", "4", "3" }, plan.Delete.Select(r => r.Seq));
        Assert.Equal(("2025-12-05", "2026-05-09"), (plan.Add[0].From, plan.Add[0].To));
        Assert.Equal(("2026-05-10", "2026-05-28"), (plan.Add[1].From, plan.Add[1].To));
        Assert.Equal(("2026-05-29", "9999-12-31"), (plan.Add[2].From, plan.Add[2].To));
    }

    [Fact]
    public void PeriodPlanRefusesBadInput()
    {
        var rows = Yang();
        Assert.NotNull(Absence.PeriodPlan(rows, rows[1], "2026-05-28", "2026-05-12").Refuse);
        Assert.NotNull(Absence.PeriodPlan(rows, rows[1], "2026-05-12", "2026-05-28").Refuse); // 그대로
        Assert.NotNull(Absence.PeriodPlan(rows, rows[3], "2025-11-26", "2026-06-01").Refuse); // 뒷 줄이 없어짐
        Assert.NotNull(Absence.PeriodPlan(rows, rows[1], "5월12일", "2026-05-28").Refuse);
    }

    [Fact]
    public void InsertPlanSplitsUseRow()
    {
        var rows = new List<ContractRow>
        {
            R("3", "2026-08-29", "9999-12-31"),
            R("2", "2026-08-14", "2026-08-28", "01", "따님 댁"),
            R("1", "2023-01-02", "2026-08-13"),
        };
        var plan = Absence.InsertPlan(rows, "2025-09-20", "2025-10-01", "서울 자녀집 방문");
        Assert.Null(plan.Refuse);
        Assert.Equal(new[] { "3", "2", "1" }, plan.Delete.Select(r => r.Seq));
        Assert.Equal(new[] { ("2023-01-02", "2025-09-19", ""), ("2025-09-20", "2025-10-01", "01"), ("2025-10-02", "2026-08-13", ""),
                             ("2026-08-14", "2026-08-28", "01"), ("2026-08-29", "9999-12-31", "") },
                     plan.Add.Select(r => (r.From, r.To, r.Rst)));
        Assert.Equal("서울 자녀집 방문", plan.Add[1].Reason);
        Assert.Equal(2, plan.Changes.Count);
        Assert.NotNull(Absence.InsertPlan(rows, "2026-08-10", "2026-08-20", "x").Refuse); // 장기부재 줄과 겹침
    }

    [Fact]
    public void SameScareRecordTwiceIsNotMissingInGoodeos()
    {
        var rows = new[] { R("2", "2026-08-14", "2026-08-28", "01", "따님 댁") };
        var items = Absence.Compare(rows, new[] { S("2026-08-14", "2026-08-28", "따님 댁"), S("2026-08-14", "2026-08-28", "따님 댁") });
        Assert.Equal(2, items.Count);
        Assert.Contains(items, i => i.Issues.SequenceEqual(new[] { "시스템에 두 번" }));
        Assert.DoesNotContain(items, i => i.NotInGoodeos);
    }

    [Fact]
    public void InsertIntoEmptyGapFillsUseExactly()
    {
        var rows = new List<ContractRow>
        {
            R("3", "2026-08-29", "9999-12-31"),
            R("2", "2026-08-14", "2026-08-28", "01", "따님 댁"),
            R("1", "2019-12-31", "2025-09-19"),
        };
        var plan = Absence.InsertPlan(rows, "2025-09-20", "2025-10-01", "서울 자녀집 방문");
        Assert.Null(plan.Refuse);
        Assert.Equal(new[] { "3", "2" }, plan.Delete.Select(r => r.Seq));
        Assert.Equal(new[] { ("2025-09-20", "2025-10-01", "01"), ("2025-10-02", "2026-08-13", ""), ("2026-08-14", "2026-08-28", "01"), ("2026-08-29", "9999-12-31", "") },
                     plan.Add.Select(r => (r.From, r.To, r.Rst)));
        Assert.Equal(new[] { "넣기: 장기부재   2025-09-20 ~ 2025-10-01   '서울 자녀집 방문'", "넣기: 이용   2025-10-02 ~ 2026-08-13" }, plan.Changes);
    }
}
