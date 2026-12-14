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
        var visits = new Dictionary<string, List<MatchVisit>>
        {
            ["A"] = Enumerable.Range(1, 20).Select(d => new MatchVisit(new DateOnly(2026, 11, d), "a1", "1200")).ToList(),
            ["B"] = new(),
        };
        // A: 2명, 근처 20회 → 20 - 16 = 4 / B: 1명, 0회 → -8
        Assert.Equal("A", Matching.Score(129.1100, 35.1600, new() { "A", "B" }, clients, visits)[0].Worker);

        for (int i = 0; i < 5; i++) clients.Add(new($"a{i + 3}", "", "A", 129.2, 35.2));
        // A: 7명 → 20 - 56 = -36 / B: -8
        var rows = Matching.Score(129.1100, 35.1600, new() { "A", "B" }, clients, visits);
        Assert.Equal("B", rows[0].Worker);
        Assert.Equal(1, rows[0].Rank);
    }
}
