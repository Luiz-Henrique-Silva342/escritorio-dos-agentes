using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// As DLLs do Windows vêm só da pasta do sistema: uma falsa ao lado do programa não é carregada.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Escritorio;

/// <summary>
/// Descobre quais IAs estão abertas pelos processos e pelo título da aba à frente em cada janela de navegador.
/// Nada disso é guardado: o título só é comparado com os nomes do catálogo.
/// </summary>
static partial class Presence
{
    static readonly HashSet<string> Browsers = new(["chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "zen", "comet"], StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> ScriptHosts = new(["node", "bun"], StringComparer.OrdinalIgnoreCase);
    static readonly TimeSpan TabLinger = TimeSpan.FromMinutes(1);

    static readonly object Gate = new();
    static readonly Dictionary<int, string> CommandLines = new();
    static readonly Dictionary<Brand, DateTime> TabSeen = new(), Since = new();
    static HashSet<string> _names = [];
    static DateTime _scanned;
    static volatile Dictionary<Brand, string> _open = [];

    /// <summary>IAs abertas agora e como foram percebidas.</summary>
    public static Dictionary<Brand, string> Open => _open;

    public static bool Running(params string[] names)
    {
        Scan();
        lock (Gate) return names.Any(_names.Contains);
    }

    public static bool Running(Brand brand)
    {
        Scan();
        lock (Gate) return Alive(Catalog.Get(brand));
    }

    public static AgentInfo? Agent(Brand brand)
    {
        if (!_open.TryGetValue(brand, out var how)) return null;
        DateTime since;
        lock (Gate) since = Since.GetValueOrDefault(brand, DateTime.Now);
        return new("aberta-" + brand, null, Catalog.Get(brand).Name, "", Kind.Idle, how, "", since, brand);
    }

    static bool Alive(BrandInfo b) => b.Processes.Any(_names.Contains)
        || b.Scripts.Length > 0 && CommandLines.Values.Any(c => b.Scripts.Any(s => c.Contains(s, StringComparison.OrdinalIgnoreCase)));

    /// <param name="force">Ignora o intervalo mínimo entre buscas (testes).</param>
    public static void Scan(bool force = false)
    {
        lock (Gate)
        {
            var now = DateTime.Now;
            if (!force && now - _scanned < TimeSpan.FromSeconds(3)) return;
            _scanned = now;

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var browsers = new HashSet<uint>();
            var hosts = new HashSet<int>();
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    try
                    {
                        names.Add(p.ProcessName);
                        if (Browsers.Contains(p.ProcessName)) browsers.Add((uint)p.Id);
                        if (!ScriptHosts.Contains(p.ProcessName)) continue;
                        hosts.Add(p.Id);
                        if (!CommandLines.ContainsKey(p.Id)) CommandLines[p.Id] = CommandLine(p.Id).Replace('\\', '/');
                    }
                    catch (Exception e) when (e is InvalidOperationException or Win32Exception) { } // terminou no meio da leitura
                }
            }
            foreach (var gone in CommandLines.Keys.Where(k => !hosts.Contains(k)).ToList()) CommandLines.Remove(gone);
            _names = names;

            foreach (var title in Titles(browsers))
                if (FromTitle(title) is { } b) TabSeen[b] = now;

            var open = new Dictionary<Brand, string>();
            foreach (var b in Catalog.All)
            {
                if (Alive(b)) open[b.Id] = "APP ABERTO";
                // Trocar de aba por um instante não faz o personagem ir embora e voltar.
                else if (TabSeen.TryGetValue(b.Id, out var seen) && now - seen < TabLinger) open[b.Id] = "NO NAVEGADOR";
                if (!open.ContainsKey(b.Id)) Since.Remove(b.Id);
                else Since.TryAdd(b.Id, now);
            }
            _open = open;
        }
    }

    /// <summary>
    /// "Receita de bolo - Google Gemini - Google Chrome" é Gemini. Só vale o nome isolado no começo ou no fim do
    /// título, para uma notícia que cita a IA não contar.
    /// </summary>
    internal static Brand? FromTitle(string title)
    {
        var parts = Separator().Split(MorePages().Replace(title.Replace("\u200B", ""), " - ")).Select(p => p.Trim()).Where(p => p != "").ToList();
        if (parts.Count > 1 && BrowserName().IsMatch(parts[^1])) parts.RemoveAt(parts.Count - 1);
        if (parts.Count == 0) return null;
        // O Edge põe o nome do perfil antes do nome dele; por isso o penúltimo também conta.
        string[] places = title.Contains("Edge") && parts.Count > 1 ? [parts[0], parts[^1], parts[^2]] : [parts[0], parts[^1]];
        return Catalog.All.FirstOrDefault(b => b.Titles.Any(places.Contains))?.Id;
    }

    [GeneratedRegex(@"\s+[-–—|·•]\s+")] private static partial Regex Separator();
    [GeneratedRegex(@" (e mais|and) \d+ .*?(páginas?|pages?)(?= [-–—] )")] private static partial Regex MorePages();
    [GeneratedRegex(@"^(Google Chrome|Microsoft Edge|Mozilla Firefox|Brave|Opera|Vivaldi|Arc|Zen Browser|Comet)$")] private static partial Regex BrowserName();

    static List<string> Titles(HashSet<uint> pids)
    {
        var titles = new List<string>();
        if (pids.Count == 0) return titles;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
            var text = new StringBuilder(512);
            if (GetWindowText(h, text, text.Capacity) > 0) titles.Add(text.ToString());
            return true;
        }, 0);
        return titles;
    }

    static string CommandLine(int pid)
    {
        const int QueryLimited = 0x1000, CommandLineInformation = 60;
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == 0) return "";
        IntPtr buffer = 0;
        try
        {
            NtQueryInformationProcess(h, CommandLineInformation, 0, 0, out int size);
            if (size <= 0) return "";
            buffer = Marshal.AllocHGlobal(size);
            if (NtQueryInformationProcess(h, CommandLineInformation, buffer, size, out _) != 0) return "";
            // UNICODE_STRING: tamanho em bytes, capacidade e ponteiro para o texto.
            return Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, IntPtr.Size), (ushort)Marshal.ReadInt16(buffer) / 2) ?? "";
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            CloseHandle(h);
        }
    }

    delegate bool EnumProc(IntPtr window, IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc each, IntPtr arg);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int what, IntPtr buffer, int size, out int needed);
}
