using System.Runtime.CompilerServices;
using System.Text.Json;
using Escritorio;

// Os leitores usam variáveis de ambiente do processo; em paralelo, um teste atrapalharia o outro.
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Escritorio.Tests;

static class Sandbox
{
    public static readonly string Home = Path.Combine(Path.GetTempPath(), "escritorio-testes-" + Environment.ProcessId);

    [ModuleInitializer]
    internal static void Init()
    {
        // Antes de qualquer teste: nada aqui pode ler ou gravar os dados reais da pessoa.
        Environment.SetEnvironmentVariable("USERPROFILE", Home);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", Path.Combine(Home, "local"));
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", Path.Combine(Home, ".claude"));
        foreach (var v in (string[])["CODEX_HOME", "GEMINI_CLI_HOME", "QWEN_HOME", "QWEN_RUNTIME_DIR", "COPILOT_HOME", "XDG_DATA_HOME", "XDG_STATE_HOME"])
            Environment.SetEnvironmentVariable(v, null);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(Home, true); } catch (IOException) { } };
    }

    public static string Write(string path, params object[] lines)
    {
        var full = Path.Combine(Home, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, string.Concat(lines.Select(l => (l as string ?? JsonSerializer.Serialize(l)) + "\n")));
        return full;
    }

    public static string Ago(double seconds) => DateTime.UtcNow.AddSeconds(-seconds).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

    public static AgentInfo Agent(string id, Kind kind = Kind.Code, string? parent = null, Brand brand = Brand.Claude) =>
        new(id, parent, id, "", kind, kind == Kind.Idle ? "NA PAUSA" : "EDITANDO", "", DateTime.Now, brand);
}
