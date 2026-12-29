using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Escritorio;

public interface IAgentSource { List<AgentInfo> Read(); }

/// <summary>Junta todas as marcas. Se uma falhar, as outras continuam aparecendo.</summary>
public class AllAgents : IAgentSource
{
    readonly (Brand Brand, IAgentSource Source)[] _sources =
    [
        (Brand.Claude, new AgentMonitor()), (Brand.ChatGpt, new CodexSource()),
        (Brand.Opencode, new OpencodeSource()), (Brand.Muse, new MuseSource()),
        (Brand.Gemini, new GeminiSource()), (Brand.Copilot, new CopilotSource()), (Brand.Qwen, new QwenSource()),
    ];

    /// <summary>Marcas desligadas nas configurações: os arquivos delas nem são abertos.</summary>
    public volatile HashSet<Brand> Off = [];

    public List<AgentInfo> Read()
    {
        var all = new List<AgentInfo>();
        foreach (var (brand, source) in _sources)
        {
            if (Off.Contains(brand)) continue;
            try { all.AddRange(source.Read()); }
            catch (Exception e) { Trace.WriteLine($"{brand}: {e}"); }
        }
        // As que não contam o que fazem (ou estão sem sessão) aparecem descansando enquanto estiverem abertas.
        Presence.Scan();
        foreach (var b in Catalog.All)
            if (!Off.Contains(b.Id) && all.All(a => a.Brand != b.Id) && Presence.Agent(b.Id) is { } open) all.Add(open);
        return all;
    }
}

static class Env
{
    // Pelas variáveis de ambiente, para os testes poderem apontar para pastas de mentira.
    public static string Home => Environment.GetEnvironmentVariable("USERPROFILE") ?? "";
    public static string LocalAppData => Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "";
    public static string Or(string variable, params string[] fallback) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } v ? v : Path.Combine([Home, .. fallback]);

    public static bool Running(params string[] names) => Presence.Running(names);
}

/// <summary>Lê só o que foi acrescentado a um arquivo .jsonl desde a última vez.</summary>
abstract class JsonlTail(string path)
{
    const int InitialTail = 1 << 20;
    long _pos = -1;
    byte[] _rest = [];
    bool _skipFirst;

    protected abstract void Reset();
    protected abstract void Line(ReadOnlyMemory<byte> line);

    public void Update()
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (_pos < 0 || fs.Length < _pos)
        {
            _pos = Math.Max(0, fs.Length - InitialTail);
            _skipFirst = _pos > 0;
            _rest = [];
            Reset();
        }
        if (fs.Length == _pos) return;
        fs.Position = _pos;
        var fresh = new byte[fs.Length - _pos];
        int n = fs.ReadAtLeast(fresh, fresh.Length, throwOnEndOfStream: false);
        _pos += n;

        byte[] data = [.. _rest, .. fresh.AsSpan(0, n)];
        int start = 0;
        for (int nl; (nl = Array.IndexOf(data, (byte)'\n', start)) >= 0; start = nl + 1)
        {
            if (_skipFirst) { _skipFirst = false; continue; }
            // Uma linha estranha não pode esconder o resto do registro.
            try { Line(data.AsMemory(start, nl - start)); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
        }
        _rest = data[start..];
    }
}

/// <summary>Traduz o nome de uma ferramenta para o que o agente está fazendo.</summary>
static class Tools
{
    public static (Kind Kind, string Verb, string Detail) Describe(string tool, JsonElement input)
    {
        string S(params string[] keys) => keys.Select(k => AgentMonitor.Str(input, k)).FirstOrDefault(v => v != "") ?? "";
        string file = Path.GetFileName(S("file_path", "filePath", "path"));
        switch (tool.ToLowerInvariant())
        {
            case "edit" or "multiedit" or "notebookedit" or "patch" or "apply_patch" or "replace" or "str_replace_editor": return (Kind.Code, "EDITANDO", file);
            case "write" or "write_file" or "create": return (Kind.Code, "ESCREVENDO", file);
            case "read" or "view_image" or "read_file" or "read_many_files" or "view": return (Kind.Read, "LENDO", file);
            case "grep" or "glob" or "list" or "toolsearch" or "grep_search" or "list_directory" or "rg" or "tool_search": return (Kind.Read, "PROCURANDO", S("pattern"));
            case "bash" or "powershell" or "shell" or "shell_command" or "local_shell" or "exec_command" or "write_stdin"
                or "run_shell_command" or "read_bash" or "read_powershell" or "write_bash" or "write_powershell":
                return (Kind.Term, "NO TERMINAL", S("description"));
            case "websearch" or "webfetch" or "web_search" or "web_fetch" or "google_web_search": return (Kind.Web, "NA INTERNET", S("query"));
            case "agent" or "task" or "subagent" or "spawn_agent" or "invoke_agent": return (Kind.Team, "DELEGANDO", S("description"));
            case "askuserquestion" or "exitplanmode" or "question" or "request_user_input" or "ask_user"
                or "ask_user_question" or "exit_plan_mode": return (Kind.Wait, "PRECISA DE VOCÊ", "tem uma pergunta");
            case "skill" or "activate_skill": return (Kind.Read, "ESTUDANDO", S("skill", "name"));
            case "update_plan" or "todowrite" or "todo_write" or "write_todos" or "report_intent": return (Kind.Think, "PLANEJANDO", "");
        }
        if (tool.Contains("browser", StringComparison.OrdinalIgnoreCase) || tool.Contains("chrome")) return (Kind.Web, "NO NAVEGADOR", "");
        return (Kind.Term, "TRABALHANDO", tool.Split("__")[^1].Replace('_', ' '));
    }
}

// ---------------------------------------------------------------- ChatGPT / Codex

/// <summary>Sessões do Codex (o agente da OpenAI). O app ChatGPT não grava atividade, então só marca presença.</summary>
class CodexSource : IAgentSource
{
    readonly Dictionary<string, CodexLog> _logs = new();

    public List<AgentInfo> Read()
    {
        var result = new List<AgentInfo>();
        if (!Env.Running("codex", "ChatGPT")) { _logs.Clear(); return result; }
        var root = Path.Combine(Env.Or("CODEX_HOME", ".codex"), "sessions");
        var used = new HashSet<string>();
        for (int d = 0; d < 7; d++)
        {
            var date = DateTime.Now.AddDays(-d);
            var day = Path.Combine(root, date.ToString("yyyy"), date.ToString("MM"), date.ToString("dd"));
            if (!Directory.Exists(day)) continue;
            foreach (var file in Directory.EnumerateFiles(day, "rollout-*.jsonl"))
            {
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(30)) continue;
                used.Add(file);
                try
                {
                    if (!_logs.TryGetValue(file, out var log)) _logs[file] = log = new CodexLog(file);
                    log.Update();
                    result.Add(log.Info());
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e); }
            }
        }
        foreach (var gone in _logs.Keys.Where(k => !used.Contains(k)).ToList()) _logs.Remove(gone);
        if (result.Count == 0 && Env.Running("ChatGPT"))
            result.Add(new("chatgpt-app", null, "ChatGPT", "", Kind.Idle, "APP ABERTO", "", DateTime.Now, Brand.ChatGpt));
        return result;
    }
}

class CodexLog : JsonlTail
{
    readonly string _id, _name;
    readonly string? _parent;
    readonly List<(string Call, (Kind, string, string) What)> _open = new();
    bool _busy, _asking;
    DateTime _since = DateTime.Now, _last = DateTime.Now;

    public CodexLog(string path) : base(path)
    {
        _id = Path.GetFileNameWithoutExtension(path);
        _name = "Codex";
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var r = new StreamReader(fs);
        try
        {
            using var doc = JsonDocument.Parse(r.ReadLine() ?? "{}");
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("payload", out var meta)) return;
            var id = AgentMonitor.Str(meta, "id");
            if (id != "") _id = id;
            var folder = Path.GetFileName(AgentMonitor.Str(meta, "cwd").TrimEnd('\\', '/'));
            if (folder != "") _name = folder;
            if (meta.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.Object
                && src.TryGetProperty("subagent", out var sub) && sub.ValueKind == JsonValueKind.Object
                && sub.TryGetProperty("thread_spawn", out var spawn))
                _parent = AgentMonitor.Str(spawn, "parent_thread_id") is { Length: > 0 } p ? p : null;
        }
        catch (JsonException) { }
    }

    public AgentInfo Info()
    {
        // Sem novidade há muito tempo: provavelmente foi interrompido sem avisar.
        var what = !_busy || DateTime.Now - _last > TimeSpan.FromMinutes(15) ? (Kind.Idle, "NA PAUSA", "")
            : _asking ? (Kind.Wait, "PRECISA DE VOCÊ", "pediu autorização")
            : _open.Count > 0 ? _open[^1].What : (Kind.Think, "PENSANDO", "");
        return new(_id, _parent, _name, _name, what.Item1, what.Item2, what.Item3, _since, Brand.ChatGpt);
    }

    protected override void Reset() { _open.Clear(); _busy = _asking = false; }

    protected override void Line(ReadOnlyMemory<byte> line)
    {
        using var doc = JsonDocument.Parse(line);
        var e = doc.RootElement;
        if (!e.TryGetProperty("payload", out var p) || p.ValueKind != JsonValueKind.Object) return;
        if (DateTime.TryParse(AgentMonitor.Str(e, "timestamp"), out var ts)) _last = ts;
        var call = AgentMonitor.Str(p, "call_id");
        var type = AgentMonitor.Str(p, "type");
        _asking = type.EndsWith("approval_request");
        switch (type)
        {
            case "task_started" or "turn_started": _busy = true; _since = _last; _open.Clear(); break;
            case "task_complete" or "turn_complete" or "turn_aborted": _busy = false; _since = _last; _open.Clear(); break;
            case "function_call" or "custom_tool_call" or "local_shell_call":
                _busy = true;
                var name = type == "local_shell_call" ? "shell" : AgentMonitor.Str(p, "name");
                _open.Add((call, Describe(name, p)));
                break;
            case "function_call_output" or "custom_tool_call_output": _open.RemoveAll(o => o.Call == call); break;
        }
    }

    static (Kind, string, string) Describe(string name, JsonElement p)
    {
        if (name == "apply_patch")
        {
            var m = Regex.Match(AgentMonitor.Str(p, "input"), @"\*\*\* (?:Update|Add|Delete) File: (.+)");
            return (Kind.Code, "EDITANDO", m.Success ? Path.GetFileName(m.Groups[1].Value.Trim()) : "");
        }
        try
        {
            using var args = JsonDocument.Parse(AgentMonitor.Str(p, "arguments") is { Length: > 0 } a ? a : "{}");
            return Tools.Describe(name, args.RootElement);
        }
        catch (JsonException) { return Tools.Describe(name, default); }
    }
}

// ---------------------------------------------------------------- opencode

/// <summary>Lê o banco local do opencode em modo somente leitura.</summary>
class OpencodeSource : IAgentSource
{
    public List<AgentInfo> Read()
    {
        var result = new List<AgentInfo>();
        if (!ServiceAlive()) return result;
        var db = Path.Combine(Env.Or("XDG_DATA_HOME", ".local", "share"), "opencode", "opencode.db");
        if (File.Exists(db))
        {
            using var sql = new Sqlite(db);
            long recent = DateTimeOffset.UtcNow.AddMinutes(-30).ToUnixTimeMilliseconds();
            var rows = sql.Query($"""
                select id, parent_id, title, directory, coalesce(time_busy, 0), coalesce(time_idle, 0), time_updated
                from session_v2
                where time_archived is null and (coalesce(time_busy, 0) > coalesce(time_idle, 0) or time_updated > {recent})
                order by time_updated desc limit 15
                """);
            foreach (var r in rows)
            {
                long busyAt = long.Parse(r[4]!), idleAt = long.Parse(r[5]!);
                bool busy = busyAt > idleAt;
                if (!busy && r[1] != null) continue; // subagente que já terminou
                var folder = Path.GetFileName((r[3] ?? "").TrimEnd('\\', '/'));
                var what = busy ? Doing(sql, r[0]!) : (Kind.Idle, "NA PAUSA", "");
                long since = busy ? busyAt : idleAt > 0 ? idleAt : long.Parse(r[6]!);
                result.Add(new(r[0]!, r[1], string.IsNullOrWhiteSpace(r[2]) ? folder : r[2]!, folder, what.Item1, what.Item2, what.Item3,
                    DateTimeOffset.FromUnixTimeMilliseconds(since).LocalDateTime, Brand.Opencode));
            }
        }
        if (result.Count == 0)
            result.Add(new("opencode-app", null, "opencode", "", Kind.Idle, "APP ABERTO", "", DateTime.Now, Brand.Opencode));
        return result;
    }

    static (Kind, string, string) Doing(Sqlite sql, string session)
    {
        var id = session.Replace("'", "''");
        var last = sql.Query($"select type, data from session_part where session_id = '{id}' order by time_created desc, ordinal desc limit 1").FirstOrDefault();
        if (last?[1] is not { } json || !last[0]!.Contains("tool")) return (Kind.Think, "PENSANDO", "");
        using var doc = JsonDocument.Parse(json);
        var part = doc.RootElement;
        var name = AgentMonitor.Str(part, "tool") is { Length: > 0 } t ? t : AgentMonitor.Str(part, "name");
        JsonElement input = default;
        if (part.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.Object) state.TryGetProperty("input", out input);
        if (AgentMonitor.Str(state, "status") is "completed" or "error" or "failed" or "cancelled" || name == "") return (Kind.Think, "PENSANDO", "");
        return Tools.Describe(name, input);
    }

    /// <summary>O arquivo do serviço sobra depois de fechar; confere se o processo é mesmo aquele.</summary>
    static bool ServiceAlive()
    {
        var file = Path.Combine(Env.Or("XDG_STATE_HOME", ".local", "state"), "opencode", "service.json");
        if (!File.Exists(file)) return false;
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        if (!doc.RootElement.TryGetProperty("pid", out var pid)) return false;
        try
        {
            using var p = Process.GetProcessById(pid.GetInt32());
            return p.StartTime <= File.GetLastWriteTime(file).AddSeconds(5);
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException) { return false; }
    }
}

/// <summary>Acesso mínimo ao SQLite que já vem no Windows, sem instalar nada.</summary>
sealed class Sqlite : IDisposable
{
    const string Dll = "winsqlite3.dll";
    const int ReadOnly = 1, Row = 100, Done = 101;
    [DllImport(Dll)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Dll)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int len, out IntPtr stmt, IntPtr tail);
    [DllImport(Dll)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Dll)] static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(Dll)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int col);
    [DllImport(Dll)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Dll)] static extern int sqlite3_close(IntPtr db);

    readonly IntPtr _db;

    public Sqlite(string path)
    {
        int rc = sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out _db, ReadOnly, 0);
        if (rc != 0) { sqlite3_close(_db); throw new IOException($"SQLite não abriu (código {rc})"); }
        sqlite3_busy_timeout(_db, 200);
    }

    public List<string?[]> Query(string sql)
    {
        int rc = sqlite3_prepare_v2(_db, Encoding.UTF8.GetBytes(sql + "\0"), -1, out var stmt, 0);
        if (rc != 0) throw new IOException($"Consulta recusada pelo SQLite (código {rc})");
        try
        {
            var rows = new List<string?[]>();
            while ((rc = sqlite3_step(stmt)) == Row)
                rows.Add(Enumerable.Range(0, sqlite3_column_count(stmt)).Select(i => Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, i))).ToArray());
            if (rc != Done) throw new IOException($"Leitura do SQLite falhou (código {rc})");
            return rows;
        }
        finally { sqlite3_finalize(stmt); }
    }

    public void Dispose() => sqlite3_close(_db);
}

// ---------------------------------------------------------------- Muse

/// <summary>App Muse, da Meta. Usa só o log técnico; não toca em conversas nem em dados de login.</summary>
class MuseSource : IAgentSource
{
    MuseLog? _log;

    public List<AgentInfo> Read()
    {
        if (!Env.Running("Muse.Root", "Muse")) { _log = null; return []; }
        var packages = Path.Combine(Env.LocalAppData, "Packages");
        var state = Directory.Exists(packages) ? Directory.GetDirectories(packages, "Facebook.Muse_*").FirstOrDefault() : null;
        var file = state == null ? null : Path.Combine(state, "LocalState", "logs", "debug.jsonl");
        if (file == null || !File.Exists(file))
            return [new("muse", null, "Muse", "", Kind.Idle, "APP ABERTO", "", DateTime.Now, Brand.Muse)];
        _log ??= new MuseLog(file);
        _log.Update();
        return [_log.Info()];
    }
}

class MuseLog(string path) : JsonlTail(path)
{
    bool _busy, _waiting;
    (Kind, string, string) _what;
    DateTime _since = DateTime.Now, _last, _toolAt;

    protected override void Reset() { _busy = _waiting = false; }

    public AgentInfo Info()
    {
        var now = DateTime.Now;
        var what = _waiting ? (Kind.Wait, "PRECISA DE VOCÊ", "veja o app Muse")
            : !_busy || now - _last > TimeSpan.FromMinutes(3) ? (Kind.Idle, "NA PAUSA", "")
            : now - _toolAt < TimeSpan.FromSeconds(12) ? _what : (Kind.Think, "PENSANDO", "");
        return new("muse", null, "Muse", "", what.Item1, what.Item2, what.Item3, _since, Brand.Muse);
    }

    protected override void Line(ReadOnlyMemory<byte> line)
    {
        using var doc = JsonDocument.Parse(line);
        var m = AgentMonitor.Str(doc.RootElement, "message");
        if (!DateTime.TryParse(AgentMonitor.Str(doc.RootElement, "ts"), out var ts)) return;
        void Set(bool busy, bool waiting)
        {
            if (busy != _busy || waiting != _waiting) _since = ts;
            (_busy, _waiting, _last) = (busy, waiting, ts);
        }

        if (m.StartsWith("[Event] app/tray_state_changed")) Set(_busy, m.Contains("state=needs_you"));
        else if (m.StartsWith("[Embed] action chatTurnStarted") || m.StartsWith("[Chat] task_status status=running")) Set(true, _waiting);
        else if (m.StartsWith("[Embed] action turnFinished") || m.StartsWith("[Embed] A turn finished") || m.StartsWith("[Notify] Suppressed a finished turn"))
            Set(false, _waiting);
        else if (m.StartsWith("[hatch_node_operations]") && Regex.Match(m, "\"command\": ?\"([\\w.]+)\"") is { Success: true } op)
        {
            Set(true, _waiting);
            _toolAt = ts;
            _what = op.Groups[1].Value switch
            {
                "files.download" => (Kind.Web, "BAIXANDO", ""),
                "files.write" or "files.mkdir" => (Kind.Code, "ESCREVENDO", ""),
                var c when c.StartsWith("files.") => (Kind.Read, "VENDO ARQUIVOS", ""),
                var c when c.StartsWith("computer.") => (Kind.Web, "USANDO O PC", ""),
                _ => (Kind.Term, "TRABALHANDO", ""),
            };
        }
    }
}
