using static Escritorio.Tests.Sandbox;

namespace Escritorio.Tests;

public class ConfigTests
{
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"OffBrands\":null,\"OffAgents\":null}")]
    [InlineData("{\"Scale\":999}")]
    [InlineData("{\"Scale\":-5}")]
    public void BrokenFile_StillGivesUsableConfig(string json)
    {
        var c = Config.Parse(json);
        Assert.InRange(c.Scale, 0, 4);
        Assert.Single(c.Visible([Agent("a")]));
    }

    [Fact]
    public void UnknownBrand_DoesNotEraseTheRest()
    {
        var c = Config.Parse("{\"Left\":50,\"Scale\":2,\"OffBrands\":[\"MarcaDoFuturo\",\"Muse\"]}");
        Assert.Equal(50, c.Left);
        Assert.Equal(2, c.Scale);
        Assert.Equal([Brand.Muse], c.OffBrands);
    }

    [Fact]
    public void RoundTrip_KeepsEverything()
    {
        var c = new Config(1, 2, 3, false) { OffBrands = [Brand.Grok], OffAgents = ["x"] };
        var back = Config.Parse(c.ToJson());
        Assert.Equal((1d, 2d, 3, false), (back.Left, back.Top, back.Scale, back.Topmost));
        Assert.Equal([Brand.Grok], back.OffBrands);
        Assert.Equal(["x"], back.OffAgents);
    }

    [Fact]
    public void HidingAnAgent_HidesItsSubagents()
    {
        var c = new Config { OffAgents = ["pai"], OffBrands = [Brand.Muse] };
        Assert.Equal(["outro"], c.Visible([Agent("pai"), Agent("filho", parent: "pai"), Agent("m", brand: Brand.Muse), Agent("outro")]).Select(a => a.Id));
    }
}
