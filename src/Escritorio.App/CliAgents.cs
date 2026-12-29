using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Escritorio;

/// <summary>Sessões que uma ferramenta de terminal grava em arquivos .jsonl.</summary>
abstract class CliSource(Brand brand) : IAgentSource
{
    readonly Dictionary<string, CliLog> _logs = new();

    protected abstract IEnumerable<string> Files();
    protected abstract CliLog Open(string file);

    public List<AgentInfo> Read()
    {
        var result = new List<AgentInfo>();
        if (!Presence.Running(brand)) { _logs.Clear(); return result; }
        var used = new HashSet<string>();
        foreach (var file in Files())
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(30)) continue;
            used.Add(file);
            try
            {
                if (!_logs.TryGetValue(file, out var log)) _logs[file] = log = Open(file);
                log.Update();
                result.AddRange(log.Agents());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e); } // sendo gravado agora: relê no próximo ciclo
        }
        foreach (var gone in _logs.Keys.Where(k => !used.Contains(k)).ToList()) _logs.Remove(gone);
        return result;
    }

    protected static IEnumerable<string> Folders(string path) => Directory.Exists(path) ? Directory.EnumerateDirectories(path) : [];
}

abstract class CliLog(string path, Brand brand) : JsonlTail(path)
{
    protected string Id = brand + "-" + Path.GetFileNameWithoutExtension(path), Name = Catalog.Get(brand).Name;
    protected string? Parent;
    protected bool Busy, Asking, Closed;
    /// <summary>Quando a última ferramenta terminou; ela continua à vista por alguns segundos.</summary>
    protected DateTime ToolAt;
    protected (Kind, string, string) LastTool;
    protected readonly List<(string Call, (Kind, string, string) What)> Running = new();
    DateTime _since = DateTime.Now, _last = DateTime.Now, _stopped;

    protected override void Reset() { Running.Clear(); Busy = Asking = Closed = false; }

    protected void At(JsonElement e) { if (DateTime.TryParse(AgentMonitor.Str(e, "timestamp"), out var ts)) _last = ts; }

    protected void Set(bool busy)
    {
        // Entre uma etapa e outra a ferramenta "para" por um instante; a pausa só conta depois de alguns segundos.
        if (busy && !Busy && _last - _stopped > TimeSpan.FromSeconds(4)) _since = _last;
        if (!busy) { if (Busy) _stopped = _last; Running.Clear(); Asking = false; }
        Busy = busy;
    }

    public virtual IEnumerable<AgentInfo> Agents()
    {
        if (Closed) yield break;
        var now = DateTime.Now;
        bool working = (Busy || now - _stopped < TimeSpan.FromSeconds(4)) && now - _last < TimeSpan.FromMinutes(15);
        if (!working && Parent != null) yield break; // subagente que já terminou
        var what = !working ? (Kind.Idle, "NA PAUSA", "")
            : Asking ? (Kind.Wait, "PRECISA DE VOCÊ", "pediu autorização")
            : Running.Count > 0 ? Running[^1].What
            : now - ToolAt < TimeSpan.FromSeconds(8) ? LastTool : (Kind.Think, "PENSANDO", "");
        yield return new(Id, Parent, Name, Name, what.Item1, what.Item2, what.Item3, working || _stopped == default ? _since : _stopped, brand);
    }

    protected static JsonElement Get(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v : default;

    protected static IEnumerable<JsonElement> Items(JsonElement e) => e.ValueKind == JsonValueKind.Array ? e.EnumerateArray() : [];

    protected static string Folder(string path) => Path.GetFileName(path.TrimEnd('\\', '/'));

    /// <summary>A primeira linha identifica a sessão, e pode ter ficado fora do trecho lido.</summary>
    protected static JsonElement FirstLine(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        try { using var doc = JsonDocument.Parse(r.ReadLine() ?? "{}"); return doc.RootElement.Clone(); }
        catch (JsonException) { return default; }
    }
}

// ---------------------------------------------------------------- Gemini CLI

class GeminiSource() : CliSource(Brand.Gemini)
{
    // ~/.gemini/tmp/<projeto>/chats/session-*.jsonl; subagentes em chats/<sessão principal>/*.jsonl
    protected override IEnumerable<string> Files() =>
        Folders(Path.Combine(Environment.GetEnvironmentVariable("GEMINI_CLI_HOME") is { Length: > 0 } h ? h : Env.Home, ".gemini", "tmp"))
            .Select(p => Path.Combine(p, "chats")).Where(Directory.Exists)
            .SelectMany(c => Directory.EnumerateFiles(c, "*.jsonl", SearchOption.AllDirectories));

    protected override CliLog Open(string file) => new GeminiLog(file);
}

class GeminiLog : CliLog
{
    public GeminiLog(string path) : base(path, Brand.Gemini)
    {
        var dir = Path.GetDirectoryName(path)!;
        bool sub = Path.GetFileName(dir) != "chats";
        var first = FirstLine(path);
        if (AgentMonitor.Str(first, "sessionId") is { Length: > 0 } id) Id = "Gemini-" + id;
        if (!sub) { Name = Folder(Path.GetDirectoryName(dir)!); return; }
        Parent = "Gemini-" + Path.GetFileName(dir);
        Name = AgentMonitor.Str(Get(first, "subagentMetadata"), "agentName") is { Length: > 0 } n ? n : "subagente";
    }

    protected override void Line(ReadOnlyMemory<byte> line)
    {
        using var doc = JsonDocument.Parse(line);
        var e = doc.RootElement;
        switch (AgentMonitor.Str(e, "type"))
        {
            case "user": At(e); Set(true); break;
            case "error": At(e); Set(false); break;
            case "gemini":
                At(e);
                // A mesma mensagem é regravada com as ferramentas usadas; sem ferramenta, é a resposta final.
                var tools = Items(Get(e, "toolCalls")).ToList();
                // Subagentes se despedem com complete_task.
                if (tools.Count == 0 || tools.Any(t => AgentMonitor.Str(t, "name") == "complete_task")) { Set(false); break; }
                Set(true);
                Running.Clear();
                Asking = tools.Any(t => AgentMonitor.Str(t, "status") == "awaiting_approval");
                foreach (var t in tools)
                {
                    var what = Tools.Describe(AgentMonitor.Str(t, "name"), Get(t, "args"));
                    if (AgentMonitor.Str(t, "status") is "success" or "error" or "cancelled")
                    {
                        LastTool = what;
                        if (DateTime.TryParse(AgentMonitor.Str(t, "timestamp"), out var ts)) ToolAt = ts;
                    }
                    else Running.Add((AgentMonitor.Str(t, "id"), what));
                }
                break;
        }
    }
}

// ---------------------------------------------------------------- Qwen Code

class QwenSource() : CliSource(Brand.Qwen)
{
    protected override IEnumerable<string> Files() =>
        Folders(Path.Combine(Environment.GetEnvironmentVariable("QWEN_RUNTIME_DIR") is { Length: > 0 } r ? r : Env.Or("QWEN_HOME", ".qwen"), "projects"))
            .Select(p => Path.Combine(p, "chats")).Where(Directory.Exists)
            .SelectMany(c => Directory.EnumerateFiles(c, "*.jsonl"));

    protected override CliLog Open(string file) => new QwenLog(file);
}

class QwenLog : CliLog
{
    public QwenLog(string path) : base(path, Brand.Qwen)
    {
        if (Folder(AgentMonitor.Str(FirstLine(path), "cwd")) is { Length: > 0 } f) Name = f;
    }

    protected override void Line(ReadOnlyMemory<byte> line)
    {
        using var doc = JsonDocument.Parse(line);
        var e = doc.RootElement;
        var parts = Items(Get(Get(e, "message"), "parts"));
        switch (AgentMonitor.Str(e, "type"))
        {
            case "user" when AgentMonitor.Str(e, "subtype") == "": At(e); Set(true); break;
            case "assistant":
                At(e);
                var calls = parts.Select(p => Get(p, "functionCall")).Where(c => c.ValueKind == JsonValueKind.Object).ToList();
                Set(calls.Count > 0);
                foreach (var c in calls) Running.Add((AgentMonitor.Str(c, "id"), Tools.Describe(AgentMonitor.Str(c, "name"), Get(c, "args"))));
                break;
            case "tool_result":
                At(e);
                foreach (var id in parts.Select(p => AgentMonitor.Str(Get(p, "functionResponse"), "id"))) Running.RemoveAll(r => r.Call == id);
                break;
        }
    }
}

// ---------------------------------------------------------------- Copilot CLI

class CopilotSource() : CliSource(Brand.Copilot)
{
    protected override IEnumerable<string> Files() =>
        Folders(Path.Combine(Env.Or("COPILOT_HOME", ".copilot"), "session-state")).Select(d => Path.Combine(d, "events.jsonl")).Where(File.Exists);

    protected override CliLog Open(string file) => new CopilotLog(file);
}

class CopilotLog : CliLog
{
    readonly Dictionary<string, (string Name, DateTime Since)> _subs = new();

    public CopilotLog(string path) : base(path, Brand.Copilot)
    {
        Id = "Copilot-" + Path.GetFileName(Path.GetDirectoryName(path));
        if (Folder(AgentMonitor.Str(Get(Get(FirstLine(path), "data"), "context"), "cwd")) is { Length: > 0 } f) Name = f;
    }

    protected override void Reset() { base.Reset(); _subs?.Clear(); }

    public override IEnumerable<AgentInfo> Agents()
    {
        var own = base.Agents().ToList();
        if (own.Count == 0 || own[0].Kind == Kind.Idle) return own;
        return own.Concat(_subs.Select(s => new AgentInfo("Copilot-" + s.Key, Id, s.Value.Name, Name, Kind.Term, "TRABALHANDO", "", s.Value.Since, Brand.Copilot)));
    }

    protected override void Line(ReadOnlyMemory<byte> line)
    {
        using var doc = JsonDocument.Parse(line);
        var e = doc.RootElement;
        var data = Get(e, "data");
        var type = AgentMonitor.Str(e, "type");
        var call = AgentMonitor.Str(data, "toolCallId");
        At(e);
        switch (type)
        {
            case "subagent.started":
                var name = AgentMonitor.Str(data, "agentDisplayName");
                _subs[call] = (name != "" ? name : "subagente", DateTime.TryParse(AgentMonitor.Str(e, "timestamp"), out var ts) ? ts : DateTime.Now);
                return;
            case "subagent.completed" or "subagent.failed": _subs.Remove(call); return;
            case "permission.requested": Asking = true; return;
            case "permission.completed": Asking = false; return;
            case "abort": _subs.Clear(); Set(false); return;
            case "session.shutdown": Closed = true; return;
            case "session.start" or "session.resume": Closed = false; return;
        }
        // O que vem de um subagente não muda o que o principal está fazendo.
        if (AgentMonitor.Str(e, "agentId") != "" || AgentMonitor.Str(data, "parentToolCallId") != "") return;
        switch (type)
        {
            case "user.message" or "assistant.turn_start": Set(true); break;
            case "assistant.turn_end": Set(false); break;
            case "tool.execution_start": Set(true); Running.Add((call, Tools.Describe(AgentMonitor.Str(data, "toolName"), Get(data, "arguments")))); break;
            case "tool.execution_complete": Running.RemoveAll(r => r.Call == call); break;
        }
    }
}
