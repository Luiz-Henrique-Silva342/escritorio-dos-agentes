using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static Escritorio.Tests.Sandbox;

namespace Escritorio.Tests;

/// <summary>Processos de verdade com o nome de cada ferramenta e registros no formato delas.</summary>
public sealed class IntegrationTests : IDisposable
{
    readonly List<Process> _started = [];

    void Launch(params string[] names)
    {
        foreach (var name in names)
        {
            var exe = Path.Combine(Home, "bin", name + ".exe");
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe, true);
            _started.Add(Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!);
        }
        Presence.Scan(force: true);
    }

    public void Dispose()
    {
        foreach (var p in _started) { p.Kill(); p.WaitForExit(); p.Dispose(); }
        Presence.Scan(force: true);
        foreach (var d in (string[])[".gemini", ".qwen", ".copilot", ".codex", ".local", "bin"])
            if (Directory.Exists(Path.Combine(Home, d))) Directory.Delete(Path.Combine(Home, d), true);
    }

    [Fact]
    public void Tools_AppearWithTheirSessions_AndLeaveWhenClosed()
    {
        var user = new { type = "user", timestamp = Ago(5), cwd = @"C:\dev\api" };
        Write(".gemini/tmp/loja/chats/session-a.jsonl", new { sessionId = "g" }, user);
        Write(".qwen/projects/p/chats/q.jsonl", user);
        Write(".copilot/session-state/c/events.jsonl", new { type = "session.start", data = new { context = new { cwd = @"C:\dev\site" } } }, new { type = "user.message", timestamp = Ago(5) });
        Write($".codex/sessions/{DateTime.Now:yyyy}/{DateTime.Now:MM}/{DateTime.Now:dd}/rollout-1.jsonl",
            new { timestamp = Ago(5), payload = new { id = "x", cwd = @"C:\dev\app" } }, new { timestamp = Ago(5), payload = new { type = "task_started" } });
        Launch("gemini", "qwen", "copilot", "codex");
        var all = new AllAgents { Off = [Brand.Claude, Brand.Muse, Brand.Opencode] };
        var names = all.Read().Where(a => a.Verb == "PENSANDO").Select(a => $"{a.Brand}:{a.Name}");
        Assert.Equal(["ChatGpt:app", "Copilot:site", "Gemini:loja", "Qwen:api"], names.Order());

        foreach (var p in _started) { p.Kill(); p.WaitForExit(); }
        Presence.Scan(force: true);
        Assert.DoesNotContain(all.Read(), a => a.Brand is Brand.Gemini or Brand.Qwen or Brand.Copilot);
    }

    [Fact]
    public void ToolWithoutSession_IsShownAsOpen()
    {
        Launch("LM Studio");
        var a = Assert.Single(new AllAgents().Read(), a => a.Brand == Brand.LmStudio);
        Assert.Equal((Kind.Idle, "APP ABERTO"), (a.Kind, a.Verb));
    }

    [DllImport("winsqlite3.dll")] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr a, IntPtr b, IntPtr c);
    [DllImport("winsqlite3.dll")] static extern int sqlite3_close(IntPtr db);

    [Fact]
    public void Opencode_ReadsItsDatabase()
    {
        Write(".local/state/opencode/service.json", new { pid = Environment.ProcessId });
        var file = Write(".local/share/opencode/opencode.db");
        File.Delete(file);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Assert.Equal(0, sqlite3_open_v2(Encoding.UTF8.GetBytes(file + "\0"), out var db, 6, 0));
        Assert.Equal(0, sqlite3_exec(db, Encoding.UTF8.GetBytes($$$"""
            create table session_v2(id, parent_id, title, directory, time_busy, time_idle, time_updated, time_archived);
            create table session_part(session_id, type, data, time_created, ordinal);
            insert into session_v2 values('a', null, 'Site', 'C:\dev\site', {{{now}}}, 0, {{{now}}}, null), ('b', null, 'Parado', 'C:\x', 1, {{{now}}}, {{{now}}}, null),
                ('c', 'a', 'Sub pronto', 'C:\x', 1, 2, {{{now}}}, null), ('d', null, 'Antigo', 'C:\x', 1, 2, 3, null),
                ('x''; drop table session_part; --', null, 'Malicioso', 'C:\x', {{{now}}}, 0, {{{now}}}, null);
            insert into session_part values('a', 'tool', '{"tool":"read","state":{"status":"running","input":{"filePath":"C:/a/b.ts"} } }', 1, 1);
            """ + "\0"), 0, 0, 0));
        sqlite3_close(db);
        var r = new OpencodeSource().Read();
        Assert.Equal(["Malicioso|PENSANDO|", "Parado|NA PAUSA|", "Site|LENDO|b.ts"], r.Select(a => $"{a.Name}|{a.Verb}|{a.Detail}").Order());
    }

    [Fact]
    public void Settings_ButtonsAndBoxes_ChangeTheConfig()
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                var cfg = new Config();
                var w = new SettingsWindow(() => cfg, c => cfg = c, () => [Agent("abc"), Agent("sub", parent: "abc")]);
                var all = Children(w.Content).ToList();
                Button B(string text) => all.OfType<Button>().Single(b => (string)b.Content == text);
                void Click(Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b)).Invoke();

                Click(B("Desmarcar todas"));
                Pump();
                Assert.Equal(Catalog.All.Length, cfg.OffBrands.Length);
                Click(B("Marcar todas"));
                Pump();
                Assert.Empty(cfg.OffBrands);
                var boxes = Children(w.Content).OfType<CheckBox>().ToList();
                Assert.Equal(Catalog.All.Length + 1, boxes.Count); // o subagente não tem caixa própria
                boxes[0].IsChecked = false;
                Assert.Equal(["abc"], cfg.OffAgents);
                boxes[0].IsChecked = true;
                Assert.Empty(cfg.OffAgents);
                boxes[^1].IsChecked = false;
                Assert.Single(cfg.OffBrands);
                w.Close();
            }
            catch (Exception e) { error = e; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        Assert.Null(error);
    }

    static void Pump() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);

    static IEnumerable<object> Children(object? o)
    {
        if (o is null or string) yield break;
        yield return o;
        IEnumerable<object?> inside = o switch
        {
            Panel p => p.Children.Cast<object>(),
            CheckBox or Button => [],
            ContentControl c => [c.Content],
            _ => [],
        };
        foreach (var x in inside.SelectMany(Children)) yield return x;
    }
}
