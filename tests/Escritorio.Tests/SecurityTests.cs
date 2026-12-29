using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using static Escritorio.Tests.Sandbox;

namespace Escritorio.Tests;

/// <summary>Registros de outras ferramentas são dados de terceiros: não podem travar o programa nem vazar para o disco.</summary>
public class SecurityTests
{
    static object Edit(string path) => new { type = "assistant", message = new { content = new[] { new { type = "tool_use", id = "t", name = "Edit", input = new { file_path = path } } } } };

    [Fact]
    public void HugeAndDeepLines_AreHandledQuickly()
    {
        var deep = "{\"type\":\"assistant\",\"x\":\"tool_use\",\"y\":" + new string('[', 5000) + new string(']', 5000) + "}";
        var file = Write("hostil.jsonl", "{\"tool_use\":\"" + new string('a', 8_000_000) + "\"}", deep, Edit("a/ok.cs"));
        var clock = Stopwatch.StartNew();
        var log = new Transcript(file);
        log.Update();
        Assert.Equal("ok.cs", log.Current.Detail);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Theory]
    [InlineData("..\\..\\Windows\\System32\\config.sys", "config.sys")]
    [InlineData("C:/pasta secreta/nota.txt", "nota.txt")]
    public void OnlyTheFileName_IsShown(string path, string shown)
    {
        using var d = JsonDocument.Parse(JsonSerializer.Serialize(new { file_path = path }));
        Assert.Equal(shown, Tools.Describe("Read", d.RootElement).Detail);
    }

    [Fact]
    public void HostileTitles_DoNotStallTheMatcher()
    {
        var clock = Stopwatch.StartNew();
        foreach (var s in (string[])[string.Concat(Enumerable.Repeat(" e mais 1 ", 5000)), new string('-', 50000), string.Concat(Enumerable.Repeat(" - ", 20000))])
            Presence.FromTitle(s.Length > 512 ? s[..512] : s); // 512 é o limite do título lido
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Config_HoldsNoNamesNorPaths()
    {
        var saved = new Config { OffAgents = ["id-da-sessao"], OffBrands = [Brand.Muse] }.ToJson();
        using var d = JsonDocument.Parse(saved);
        Assert.Equal(["Left", "OffAgents", "OffBrands", "Scale", "Sound", "Top", "Topmost"], d.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Reading_NeverChangesTheLogs()
    {
        var file = Write(".gemini/tmp/loja/chats/session-z.jsonl", new { sessionId = "z" }, new { type = "user", timestamp = Ago(3) });
        var before = (SHA256.HashData(File.ReadAllBytes(file)), File.GetLastWriteTimeUtc(file));
        var log = new GeminiLog(file);
        log.Update();
        Assert.Equal(before.Item1, SHA256.HashData(File.ReadAllBytes(file)));
        Assert.Equal(before.Item2, File.GetLastWriteTimeUtc(file));
    }
}
