namespace Escritorio.Tests;

public class CatalogTests
{
    [Fact]
    public void EveryBrand_HasOneEntry_With7x7Logo()
    {
        Assert.Equal(Enum.GetValues<Brand>().Order(), Catalog.All.Select(b => b.Id).Order());
        Assert.All(Catalog.All, b => { Assert.Equal(7, b.Logo.Length); Assert.All(b.Logo, l => Assert.Equal(7, l.Length)); });
    }

    [Fact]
    public void EveryBrand_CanBeNoticed_AndNoNameIsShared()
    {
        Assert.All(Catalog.All, b => Assert.NotEmpty(b.Processes.Concat(b.Scripts).Concat(b.Titles)));
        foreach (var names in (IEnumerable<string>[])[Catalog.All.SelectMany(b => b.Processes), Catalog.All.SelectMany(b => b.Titles)])
            Assert.Empty(names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    [Theory]
    [InlineData("Receita - Google Gemini - Google Chrome", Brand.Gemini)]
    [InlineData("Claude - Google Chrome", Brand.Claude)]
    [InlineData("ChatGPT", Brand.ChatGpt)]
    [InlineData("Grok e mais 3 páginas - Pessoal — Microsoft\u200B Edge", Brand.Grok)]
    [InlineData("DeepSeek and 2 more pages - Personal - Microsoft\u200B Edge", Brand.DeepSeek)]
    [InlineData("Bolo | Perplexity — Mozilla Firefox", Brand.Perplexity)]
    [InlineData("Jornal: ChatGPT muda tudo - Notícias - Google Chrome", null)]
    [InlineData("Bolt - Peça sua corrida - Google Chrome", null)]
    [InlineData("Factory - Wikipedia - Google Chrome", null)]
    [InlineData("Vibe - Dicionário - Google Chrome", null)]
    [InlineData("", null)]
    [InlineData(" - - ", null)]
    public void Title_IsMatched(string title, Brand? expected) => Assert.Equal(expected, Presence.FromTitle(title));

    [Theory]
    [InlineData("run_shell_command", Kind.Term)]
    [InlineData("replace", Kind.Code)]
    [InlineData("google_web_search", Kind.Web)]
    [InlineData("ask_user", Kind.Wait)]
    [InlineData("view", Kind.Read)]
    [InlineData("Task", Kind.Team)]
    [InlineData("mcp__x__ferramenta_nova", Kind.Term)]
    [InlineData("", Kind.Term)]
    public void Tool_IsDescribed_EvenWithoutInput(string tool, Kind expected) => Assert.Equal(expected, Tools.Describe(tool, default).Kind);
}
