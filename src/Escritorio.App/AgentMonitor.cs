using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Escritorio;

public enum Kind { Think, Code, Read, Term, Web, Team, Wait, Idle }

public record AgentInfo(string Id, string? ParentId, string Name, string Project, Kind Kind, string Verb, string Detail, DateTime Since, Brand Brand = Brand.Claude);

/// <summary>Lê (somente leitura) os registros locais do Claude Code e diz o que cada agente está fazendo.</summary>
public class AgentMonitor : IAgentSource
{
    static readonly string Root = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");

    readonly Dictionary<string, Transcript> _transcripts = new();
    readonly Dictionary<string, string> _projectDirs = new();

    public List<AgentInfo> Read()
    {
        var result = new List<AgentInfo>();
        var used = new HashSet<string>();
        var sessions = Path.Combine(Root, "sessions");
        if (!Directory.Exists(sessions)) return result;

        foreach (var file in Directory.GetFiles(sessions, "*.json"))
        {
            // Um arquivo pode estar sendo gravado neste instante: ignora e relê no próximo ciclo.
            try { ReadSession(file, result, used); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or FormatException) { }
        }
        foreach (var gone in _transcripts.Keys.Where(k => !used.Contains(k)).ToList()) _transcripts.Remove(gone);
        return result;
    }

    void ReadSession(string file, List<AgentInfo> result, HashSet<string> used)
    {
        using var doc = JsonDocument.Parse(ReadShared(file));
        var s = doc.RootElement;
        var id = Str(s, "sessionId");
        if (id == "" || !s.TryGetProperty("pid", out var pid) || !IsAlive(pid.GetInt32(), Str(s, "procStart"))) return;
        if (result.Any(a => a.Id == id)) return;

        var project = Path.GetFileName(Str(s, "cwd").TrimEnd('\\', '/'));
        var name = Str(s, "name");
        if (name == "") name = project;
        var status = Str(s, "status");
        var since = s.TryGetProperty("statusUpdatedAt", out var t) && t.ValueKind == JsonValueKind.Number
            ? DateTimeOffset.FromUnixTimeMilliseconds(t.GetInt64()).LocalDateTime : DateTime.Now;

        var dir = FindProjectDir(id);
        var action = (Kind: Kind.Think, Verb: "PENSANDO", Detail: "");
        if (dir != null) action = Follow(Path.Combine(dir, id + ".jsonl"), used).Current;
        if (status.StartsWith("wait")) action = (Kind.Wait, "PRECISA DE VOCÊ", action.Detail);
        else if (status == "idle") action = (Kind.Idle, "NA PAUSA", "");
        result.Add(new(id, null, name, project, action.Kind, action.Verb, action.Detail, since));

        if (dir == null) return;
        var subDir = Path.Combine(dir, id, "subagents");
        if (!Directory.Exists(subDir)) return;
        foreach (var log in Directory.EnumerateFiles(subDir, "agent-*.jsonl", SearchOption.AllDirectories))
        {
            // Rede de segurança para subagentes interrompidos, que nunca são marcados como terminados.
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(log);
            if (age > (status == "idle" ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(15))) continue;
            string type = "", desc = "";
            var meta = Path.ChangeExtension(log, ".meta.json");
            if (File.Exists(meta))
            {
                using var m = JsonDocument.Parse(ReadShared(meta));
                if (m.RootElement.TryGetProperty("finished", out var f) && f.ValueKind == JsonValueKind.True) continue;
                type = Str(m.RootElement, "agentType");
                desc = Str(m.RootElement, "description");
            }
            var a = Follow(log, used).Current;
            var subName = desc != "" ? desc : type != "" ? type : "subagente";
            result.Add(new(Path.GetFileNameWithoutExtension(log), id, subName, project, a.Kind, a.Verb, a.Detail, File.GetCreationTime(log)));
        }
    }

    string? FindProjectDir(string id)
    {
        if (_projectDirs.TryGetValue(id, out var known)) return known;
        var projects = Path.Combine(Root, "projects");
        if (!Directory.Exists(projects)) return null;
        var dir = Directory.GetDirectories(projects).FirstOrDefault(d => File.Exists(Path.Combine(d, id + ".jsonl")));
        if (dir != null) _projectDirs[id] = dir;
        return dir;
    }

    Transcript Follow(string path, HashSet<string> used)
    {
        used.Add(path);
        if (!_transcripts.TryGetValue(path, out var t)) _transcripts[path] = t = new Transcript(path);
        t.Update();
        return t;
    }

    static bool IsAlive(int pid, string started)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            // O Windows reaproveita números de processo: só vale se tiver começado na hora anotada na sessão.
            return !long.TryParse(started, out var at) || Math.Abs(p.StartTime.ToFileTimeUtc() - at) < TimeSpan.TicksPerSecond * 5;
        }
        catch (Win32Exception) { return true; } // existe, mas não deixa ver a hora
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        return r.ReadToEnd();
    }

    internal static string Str(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
}

/// <summary>Acompanha um .jsonl lendo só o que foi acrescentado desde a última vez.</summary>
class Transcript(string path) : JsonlTail(path)
{
    readonly Dictionary<string, (Kind, string, string)> _open = new();
    readonly List<string> _order = new();

    public (Kind Kind, string Verb, string Detail) Current =>
        _order.Count > 0 ? _open[_order[^1]] : (Kind.Think, "PENSANDO", "");

    protected override void Reset() { _open.Clear(); _order.Clear(); }

    protected override void Line(ReadOnlyMemory<byte> line)
    {
        // Filtro barato: a maioria das linhas não interessa.
        if (line.Span.IndexOf("\"tool_use"u8) >= 0 || line.Span.IndexOf("\"role\":\"user\""u8) >= 0) Handle(line);
    }

    void Handle(ReadOnlyMemory<byte> line)
    {
        using var doc = JsonDocument.Parse(line);
        var type = AgentMonitor.Str(doc.RootElement, "type");
        if (type is not ("assistant" or "user")) return;
        if (!doc.RootElement.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object
            || !msg.TryGetProperty("content", out var content)) return;
        // Uma nova mensagem do usuário encerra qualquer ferramenta que tenha ficado sem resposta.
        if (type == "user" && content.ValueKind == JsonValueKind.String) { _open.Clear(); _order.Clear(); return; }
        if (content.ValueKind != JsonValueKind.Array) return;
        foreach (var part in content.EnumerateArray())
        {
            switch (AgentMonitor.Str(part, "type"))
            {
                case "tool_use":
                    var id = AgentMonitor.Str(part, "id");
                    part.TryGetProperty("input", out var input);
                    if (_open.TryAdd(id, Tools.Describe(AgentMonitor.Str(part, "name"), input))) _order.Add(id);
                    break;
                case "tool_result":
                    var done = AgentMonitor.Str(part, "tool_use_id");
                    if (_open.Remove(done)) _order.Remove(done);
                    break;
            }
        }
    }
}
