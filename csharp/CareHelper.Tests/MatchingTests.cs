using CareHelper.Goodeos;
using Xunit;

namespace CareHelper.Tests;

public class MatchingTests
{
    [Fact]
    public void Parse_ReadsNameAndAddress()
    {
        var list = Matching.Parse("가나다\n1949-09-10 남\n부산광역시 수영구 수영로 1, 101호\n010-0000-0000\n\n라마바\n부산광역시 수영구 광안로 2");
        Assert.Equal(2, list.Count);
        Assert.Equal("가나다", list[0].Name);
        Assert.StartsWith("부산광역시 수영구 수영로 1", list[0].Addr);
        Assert.Equal("라마바", list[1].Name);
    }

    [Fact]
    public void RoadAddr_DropsUnitAndParens()
    {
        Assert.Equal("부산 수영구 장대골로39번길 11", Matching.RoadAddr("부산광역시 수영구 장대골로39번길 11, 902호 (광안동, 아파트)"));
        Assert.Equal("부산 수영구 수영로 648", Matching.RoadAddr("부산광역시 수영구 수영로 648 1513호 (광안동)"));
    }

    [Fact]
    public void Score_TiesWhenOneHasFewerClientsAndOtherMoreTrips()
    {
        var clients = new List<MatchClient>
        {
            new("a1", "", "A", 129.1100, 35.1600), new("a2", "", "A", 129.1101, 35.1601),
            new("b1", "", "B", 129.1102, 35.1602),
            new("c1", "", "C", 129.1103, 35.1603), new("c2", "", "C", 129.1104, 35.1604),
        };
        var walks = clients.ToDictionary(c => Matching.Key(c.X!.Value, c.Y!.Value), _ => new Walk(50, 40));
        var visits = new Dictionary<string, List<MatchVisit>>
        {
            ["A"] = Enumerable.Range(1, 20).Select(d => new MatchVisit(new DateOnly(2026, 11, d), "a1", "1200")).ToList(),
            ["B"] = new(),
            ["C"] = Enumerable.Range(1, 5).Select(d => new MatchVisit(new DateOnly(2026, 11, d), "c1", "1200")).ToList(),
        };
        var rows = Matching.Score(129.11, 35.16, new() { "A", "B", "C" }, clients, visits, walks);
        // A(2명, 20회)와 B(1명, 0회)는 공동 1위, C(2명, 5회)는 A보다 못해서 2위
        Assert.Equal(1, rows.Single(r => r.Worker == "A").Rank);
        Assert.Equal(1, rows.Single(r => r.Worker == "B").Rank);
        Assert.Equal(2, rows.Single(r => r.Worker == "C").Rank);
    }

    [Fact]
    public void Score_UsesWalkingNotStraight()
    {
        // 직선으론 가깝지만 걸어서 400m인 집은 '근처'로 안 센다
        var clients = new List<MatchClient> { new("a1", "", "A", 129.1101, 35.1601) };
        var walks = new Dictionary<string, Walk> { [Matching.Key(129.1101, 35.1601)] = new Walk(400, 300) };
        var visits = new Dictionary<string, List<MatchVisit>> { ["A"] = new() { new(new DateOnly(2026, 11, 2), "a1", "1100") } };
        var r = Matching.Score(129.11, 35.16, new() { "A" }, clients, visits, walks)[0];
        Assert.Equal(400, r.Nearest);
        Assert.Equal(0, r.Trips300);
        Assert.Equal(0, r.Within300);
    }

    [Fact]
    public void WalkTargets_TakesAllWithinNearAndTwoNearestPerWorker()
    {
        var clients = new List<MatchClient>
        {
            new("x", "", "Z", 129.1101, 35.1601),               // 직선 300m 안 (다른 지원사여도 포함)
            new("f1", "", "F", 129.13, 35.16), new("f2", "", "F", 129.14, 35.16), new("f3", "", "F", 129.15, 35.16),
        };
        var t = Matching.WalkTargets(129.11, 35.16, new() { "F" }, clients);
        Assert.Equal(3, t.Count);
    }
}
