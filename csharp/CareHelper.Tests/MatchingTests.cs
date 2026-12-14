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
    public void Score_WeighsClientCountAgainstNearTrips()
    {
        var clients = new List<MatchClient>
        {
            new("a1", "", "A", 129.1100, 35.1600), new("a2", "", "A", 129.1101, 35.1601),
            new("b1", "", "B", 129.1200, 35.1700),
        };
        var walks = clients.Where(c => c.X != null).ToDictionary(c => Matching.Key(c.X!.Value, c.Y!.Value),
                                                                 c => new Walk((int)Matching.Dist(129.11, 35.16, c.X!.Value, c.Y!.Value), 0));
        var visits = new Dictionary<string, List<MatchVisit>>
        {
            ["A"] = Enumerable.Range(1, 20).Select(d => new MatchVisit(new DateOnly(2026, 11, d), "a1", "1200")).ToList(),
            ["B"] = new(),
        };
        // A: 2명, 근처 20회 → 20 - 16 = 4 / B: 1명, 0회 → -8
        Assert.Equal("A", Matching.Score(129.1100, 35.1600, new() { "A", "B" }, clients, visits, walks)[0].Worker);

        for (int i = 0; i < 5; i++) clients.Add(new($"a{i + 3}", "", "A", 129.2, 35.2));
        walks[Matching.Key(129.2, 35.2)] = new Walk(20000, 0);
        // A: 7명 → 20 - 56 = -36 / B: -8
        var rows = Matching.Score(129.1100, 35.1600, new() { "A", "B" }, clients, visits, walks);
        Assert.Equal("B", rows[0].Worker);
        Assert.Equal(1, rows[0].Rank);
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
