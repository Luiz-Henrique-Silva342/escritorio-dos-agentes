using System.Diagnostics;
using static Escritorio.Tests.Sandbox;

namespace Escritorio.Tests;

public class ReaderTests
{
    static readonly object Junk = new { type = 5, timestamp = 7, payload = "x", message = 3, data = Array.Empty<int>() };
    static string[] Bad => ["", "null", "[]", "42", "\"texto\"", "{quebrado", "{\"type\":\"user\",\"message\":null}"];

    static void ClaudeSession(string id, object pid, long? procStart = null, string status = "busy") => Write($".claude/sessions/{id}.json",
        new { pid, sessionId = id, cwd = @"C:\dev\loja", name = "Loja", status, procStart = procStart?.ToString(), statusUpdatedAt = 1 });

    static void Clean() { var d = Path.Combine(Home, ".claude"); if (Directory.Exists(d)) Directory.Delete(d, true); }

    static object ToolUse(string id, string name, object input) => new { type = "assistant", message = new { content = new[] { new { type = "tool_use", id, name, input } } } };

    static object ToolResult(string id) => new { type = "user", message = new { role = "user", content = new[] { new { type = "tool_result", tool_use_id = id } } } };

    [Fact]
    public void Claude_ReadsToolAndSubagent()
    {
        Clean();
        ClaudeSession("s1", Environment.ProcessId);
        Write(".claude/projects/p/s1.jsonl", ToolUse("t1", "Edit", new { file_path = @"C:\a\index.html" }));
        Write(".claude/projects/p/s1/subagents/agent-1.jsonl", ToolUse("t2", "Bash", new { description = "Testar" }));
        Write(".claude/projects/p/s1/subagents/agent-1.meta.json", new { description = "Revisor" });
        Write(".claude/projects/p/s1/subagents/agent-2.jsonl", ToolUse("t3", "Bash", new { }));
        Write(".claude/projects/p/s1/subagents/agent-2.meta.json", new { finished = true });
        var r = new AgentMonitor().Read();
        Assert.Equal(["Loja|EDITANDO|index.html", "Revisor|NO TERMINAL|Testar"], r.Select(a => $"{a.Name}|{a.Verb}|{a.Detail}"));
        Assert.Equal("s1", r[1].ParentId);
    }

    static object WrapUp(object input) => ToolUse("w", "mcp__ccd_turn__wrap_up", input);

    static AgentInfo Claude(string status, params object[] log)
    {
        Clean();
        ClaudeSession("s1", Environment.ProcessId, status: status);
        Write(".claude/projects/p/s1.jsonl", log);
        return new AgentMonitor().Read().Single();
    }

    static readonly object Password = new { ask = "Já confirmou a senha?", blocked = true, actions = new[] { new { label = "Já confirmei" } } };

    [Fact]
    public void Claude_TurnEndedAskingTheUser_NeedsYou()
    {
        var a = Claude("idle", WrapUp(Password), ToolResult("w"));
        Assert.Equal((Kind.Wait, "Já confirmou a senha?"), (a.Kind, a.Detail));
        Assert.Equal(Kind.Wait, Claude("idle", WrapUp(new { ask = "Publico?", actions = new[] { new { label = "Sim" } } }), ToolResult("w")).Kind);
    }

    [Fact]
    public void Claude_NothingPending_IsOnBreak()
    {
        object[] asked = [WrapUp(Password), ToolResult("w")];
        Assert.Equal(Kind.Idle, Claude("idle", WrapUp(new { recap = "Pronto" }), ToolResult("w")).Kind);
        Assert.Equal(Kind.Idle, Claude("idle", WrapUp(new { ask = "Arquivar?", actions = new[] { new { action = "archive" } } }), ToolResult("w")).Kind);
        Assert.Equal(Kind.Idle, Claude("idle", [.. asked, new { type = "user", message = new { role = "user", content = "Já" } }]).Kind);
        Assert.Equal(Kind.Idle, Claude("idle", [.. asked, new { type = "user", message = new { role = "user", content = new[] { new { type = "text", text = "Já" } } } }]).Kind);
        Assert.Equal(Kind.Think, Claude("busy", asked).Kind);
        Assert.Equal(Kind.Idle, Claude("idle", WrapUp(new { ask = 5, blocked = "x", actions = "y" }), ToolResult("w")).Kind);
    }

    [Fact]
    public void Claude_OneBrokenSession_DoesNotHideTheOthers()
    {
        Clean();
        ClaudeSession("a-ruim", "não é número");
        Write(".claude/sessions/b-ruim.json", "[1,2]");
        Write(".claude/sessions/c-ruim.json", "{");
        ClaudeSession("z-boa", Environment.ProcessId);
        Assert.Equal(["z-boa"], new AgentMonitor().Read().Select(a => a.Id));
    }

    [Fact]
    public void Claude_ReusedPid_IsNotAnOpenSession()
    {
        Clean();
        ClaudeSession("velha", Environment.ProcessId, DateTime.Now.AddDays(-2).ToFileTimeUtc());
        ClaudeSession("atual", Environment.ProcessId, Process.GetCurrentProcess().StartTime.ToFileTimeUtc());
        Assert.Equal(["atual"], new AgentMonitor().Read().Select(a => a.Id));
    }

    [Fact]
    public void Log_SkipsBadLines_AndKeepsReading()
    {
        var file = Write("t.jsonl", [.. Bad, Junk, ToolUse("t1", "Edit", new { })]);
        var log = new Transcript(file);
        log.Update();
        Assert.Equal("EDITANDO", log.Current.Verb);
        File.AppendAllText(file, "[]\n" + System.Text.Json.JsonSerializer.Serialize(ToolResult("t1")) + "\n");
        log.Update();
        Assert.Equal("PENSANDO", log.Current.Verb);
    }

    [Fact]
    public void Log_WaitsForHalfWrittenLine_AndSurvivesTruncation()
    {
        var line = System.Text.Json.JsonSerializer.Serialize(ToolUse("t1", "Edit", new { }));
        var file = Write("meia.jsonl");
        var log = new Transcript(file);
        File.AppendAllText(file, line[..20]); log.Update();
        Assert.Equal("PENSANDO", log.Current.Verb);
        File.AppendAllText(file, line[20..] + "\n"); log.Update();
        Assert.Equal("EDITANDO", log.Current.Verb);
        File.WriteAllText(file, ""); log.Update();
        Assert.Equal("PENSANDO", log.Current.Verb);
    }

    static AgentInfo Only(CliLog log) { log.Update(); return Assert.Single(log.Agents()); }

    [Fact]
    public void Gemini_FollowsTheTurn()
    {
        object Head = new { sessionId = "g1" }, User = new { type = "user", timestamp = Ago(20) };
        object Tool(string status) => new { type = "gemini", timestamp = Ago(2), toolCalls = new[] { new { id = "t", name = "write_file", args = new { file_path = "a/b.css" }, status, timestamp = Ago(1) } } };
        AgentInfo Read(params object[] l) => Only(new GeminiLog(Write(".gemini/tmp/loja/chats/session-1.jsonl", [Head, .. Bad, Junk, .. l])));
        Assert.Equal("PENSANDO", Read(User).Verb);
        Assert.Equal(("ESCREVENDO", "b.css", "loja"), (Read(User, Tool("success")) is var a ? (a.Verb, a.Detail, a.Name) : default));
        Assert.Equal(Kind.Wait, Read(User, Tool("awaiting_approval")).Kind);
        Assert.Equal(Kind.Idle, Read(User, Tool("success"), new { type = "gemini", timestamp = Ago(9), content = "fim" }).Kind);
    }

    [Fact]
    public void Gemini_Subagent_LeavesWhenItCompletes()
    {
        object done = new { type = "gemini", timestamp = Ago(9), toolCalls = new[] { new { id = "t", name = "complete_task", status = "success", timestamp = Ago(9) } } };
        var log = new GeminiLog(Write(".gemini/tmp/loja/chats/g1/s1.jsonl", new { sessionId = "s1", subagentMetadata = new { agentName = "Explorador" } }, new { type = "user", timestamp = Ago(20) }));
        var a = Only(log);
        Assert.Equal(("Gemini-g1", "Explorador"), (a.ParentId, a.Name));
        File.AppendAllText(Path.Combine(Home, ".gemini/tmp/loja/chats/g1/s1.jsonl"), System.Text.Json.JsonSerializer.Serialize(done) + "\n");
        log.Update();
        Assert.Empty(log.Agents());
    }

    [Fact]
    public void Qwen_FollowsTheTurn()
    {
        object User = new { type = "user", cwd = @"C:\dev\api", timestamp = Ago(20) };
        object Call = new { type = "assistant", timestamp = Ago(3), message = new { parts = new[] { new { functionCall = new { id = "k", name = "read_file", args = new { file_path = "x/y.md" } } } } } };
        object Result = new { type = "tool_result", timestamp = Ago(2), message = new { parts = new[] { new { functionResponse = new { id = "k" } } } } };
        object End = new { type = "assistant", timestamp = Ago(9), message = new { parts = new[] { new { text = "fim" } } } };
        AgentInfo Read(params object[] l) => Only(new QwenLog(Write(".qwen/projects/p/chats/q.jsonl", [User, .. Bad, Junk, .. l])));
        Assert.Equal(("LENDO", "y.md", "api"), Read(Call) is var a ? (a.Verb, a.Detail, a.Name) : default);
        Assert.Equal("PENSANDO", Read(Call, Result).Verb);
        Assert.Equal(Kind.Idle, Read(Call, Result, End).Kind);
    }

    [Fact]
    public void Copilot_FollowsTheTurn()
    {
        object E(string type, object data, double ago = 2) => new { type, data, timestamp = Ago(ago) };
        object Start = E("session.start", new { context = new { cwd = @"C:\dev\site" } }, 30), User = E("user.message", new { }, 20);
        object Tool = E("tool.execution_start", new { toolCallId = "z", toolName = "bash", arguments = new { description = "Compilar" } });
        CopilotLog Log(params object[] l) { var g = new CopilotLog(Write(".copilot/session-state/c1/events.jsonl", [Start, User, .. Bad, Junk, .. l])); g.Update(); return g; }
        Assert.Equal(("NO TERMINAL", "Compilar", "site"), Log(Tool).Agents().Single() is var a ? (a.Verb, a.Detail, a.Name) : default);
        Assert.Equal(Kind.Wait, Log(Tool, E("permission.requested", new { })).Agents().Single().Kind);
        Assert.Equal(["site", "Explorador"], Log(Tool, E("subagent.started", new { toolCallId = "s", agentDisplayName = "Explorador" })).Agents().Select(x => x.Name));
        Assert.Equal(Kind.Idle, Log(E("assistant.turn_end", new { }, 9)).Agents().Single().Kind);
        Assert.Empty(Log(E("session.shutdown", new { })).Agents());
    }

    [Fact]
    public void Codex_FollowsTheTurn()
    {
        object P(object payload) => new { timestamp = Ago(2), payload };
        AgentInfo Read(params object[] l)
        {
            var log = new CodexLog(Write(".codex/rollout-1.jsonl", [P(new { id = "x1", cwd = @"C:\dev\app" }), P(new { type = "task_started" }), .. Bad, Junk, .. l]));
            log.Update();
            return log.Info();
        }
        Assert.Equal(("x1", "app", "PENSANDO"), Read() is var a ? (a.Id, a.Name, a.Verb) : default);
        Assert.Equal("a.cs", Read(P(new { type = "custom_tool_call", call_id = "1", name = "apply_patch", input = "*** Update File: src/a.cs" })).Detail);
        Assert.Equal(Kind.Wait, Read(P(new { type = "exec_approval_request" })).Kind);
        Assert.Equal(Kind.Idle, Read(P(new { type = "task_complete" })).Kind);
    }

    [Fact]
    public void Muse_FollowsTheTurn()
    {
        object M(string message, double ago = 2) => new { message, ts = Ago(ago) };
        AgentInfo Read(params object[] l) { var log = new MuseLog(Write("muse.jsonl", [.. Bad, Junk, .. l])); log.Update(); return log.Info(); }
        Assert.Equal("PENSANDO", Read(M("[Embed] action chatTurnStarted")).Verb);
        Assert.Equal("ESCREVENDO", Read(M("[hatch_node_operations] {\"command\": \"files.write\"}")).Verb);
        Assert.Equal(Kind.Wait, Read(M("[Event] app/tray_state_changed state=needs_you")).Kind);
        Assert.Equal(Kind.Idle, Read(M("[Embed] action chatTurnStarted", 9), M("[Embed] action turnFinished")).Kind);
    }

    [Fact]
    public void AllAgents_WithEverythingOff_ReadsNothing()
    {
        var all = new AllAgents { Off = [.. Enum.GetValues<Brand>()] };
        Assert.Empty(all.Read());
    }
}
