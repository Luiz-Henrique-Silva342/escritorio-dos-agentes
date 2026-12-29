using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Escritorio;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool demo = args.Contains("--demo");
        // Modos de verificação: --dump lista os agentes; --foto arquivo.png [segundos] desenha sem abrir janela.
        if (args.Contains("--dump"))
        {
            foreach (var a in new AllAgents().Read()) Console.WriteLine(a);
            return;
        }
        int foto = Array.IndexOf(args, "--foto");
        if (foto >= 0)
        {
            double secs = args.Length > foto + 2 && double.TryParse(args[foto + 2], out var s) ? s : 20;
            var office = new Office();
            var infos = demo ? [] : new AllAgents().Read();
            for (double t = 0; t < secs; t += 0.08) office.Update(0.08, demo ? Demo.Agents(t) : infos);
            if (args.Contains("--chicote")) // fotografa o instante do estalo
            {
                office.WhipOn = true;
                var a = office.Actors[0];
                office.Mouse = ((int)a.X, (int)a.Y - 14);
                office.Strike();
                for (int i = 0; i < 3; i++) office.Update(0.08, demo ? Demo.Agents(secs) : infos);
            }
            office.Draw();
            var bmp = BitmapSource.Create(Office.W, Office.H, 96, 96, PixelFormats.Bgra32, null, office.C.Px, Office.W * 4);
            var enc = new PngBitmapEncoder();
            var big = new TransformedBitmap(bmp, new ScaleTransform(3, 3));
            enc.Frames.Add(BitmapFrame.Create(big));
            using var fs = File.Create(args[foto + 1]);
            enc.Save(fs);
            return;
        }

        using var mutex = new Mutex(true, "EscritorioPixelDeAgentes" + (demo ? "Demo" : ""), out bool first);
        if (!first) return;
        var window = new OfficeWindow(demo);
        // O instalador usa este sinal para fechar o escritório antes de atualizar.
        using var exit = new EventWaitHandle(false, EventResetMode.AutoReset, demo ? null : @"Local\Escritorio.Exit");
        ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => window.Dispatcher.BeginInvoke(window.Close), null, Timeout.Infinite, true);
        if (args.Contains("--config")) window.ContentRendered += (_, _) => window.OpenSettings();
        new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }.Run(window);
    }
}

record Config(double? Left = null, double? Top = null, int Scale = 0, bool Topmost = true, bool Sound = true)
{
    public Brand[] OffBrands { get; init; } = [];
    public string[] OffAgents { get; init; } = [];

    static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Um arquivo estragado, ou de outra versão do programa, aproveita o que der e nunca impede de abrir.</summary>
    public static Config Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o) return new();
            if (o[nameof(OffBrands)] is JsonArray brands)
                o[nameof(OffBrands)] = new JsonArray([.. brands.Select(b => b?.ToString()).Where(b => Enum.TryParse<Brand>(b, out var x) && Enum.IsDefined(x)).Select(b => JsonValue.Create(b))]);
            var c = o.Deserialize<Config>(Json) ?? new();
            return c with { Scale = Math.Clamp(c.Scale, 0, 4), OffBrands = c.OffBrands ?? [], OffAgents = c.OffAgents ?? [] };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { return new(); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public List<AgentInfo> Visible(List<AgentInfo> all) => all.Where(a =>
        !OffBrands.Contains(a.Brand) && !OffAgents.Contains(a.Id) && !(a.ParentId != null && OffAgents.Contains(a.ParentId))).ToList();
}

class OfficeWindow : Window
{
    // Fora da pasta do programa, que o instalador troca inteira a cada atualização.
    static readonly string ConfigPath = Path.Combine(Env.LocalAppData, "Escritorio", "config.json");
    readonly Office _office = new();
    readonly WriteableBitmap _bitmap = new(Office.W, Office.H, 96, 96, PixelFormats.Bgra32, null);
    readonly Image _image;
    readonly CancellationTokenSource _stop = new();
    volatile List<AgentInfo> _agents = [];
    Config _cfg = LoadConfig();
    readonly AllAgents _monitor = new();
    readonly bool _demo;
    SettingsWindow? _settings;

    public OfficeWindow(bool demo)
    {
        _demo = demo;
        _monitor.Off = [.. _cfg.OffBrands];
        Title = "Escritório dos agentes";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        Topmost = _cfg.Topmost;
        Background = Brushes.Black;
        _image = new Image { Source = _bitmap, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);
        Content = _image;
        WindowStartupLocation = WindowStartupLocation.Manual;

        SourceInitialized += (_, _) => { ApplyScale(); Place(); };
        DpiChanged += (_, _) => ApplyScale();
        MouseLeftButtonDown += (_, e) =>
        {
            if (_office.OverGear) { OpenSettings(); return; }
            if (_office.OverWhip) { ToggleWhip(); return; }
            if (_office.WhipOn)
            {
                if (!_office.Swinging && _cfg.Sound) Whip.Play();
                _office.Strike();
                return;
            }
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            Save();
        };
        MouseMove += (_, e) =>
        {
            var p = e.GetPosition(_image);
            _office.Mouse = ((int)(p.X / _image.ActualWidth * Office.W), (int)(p.Y / _image.ActualHeight * Office.H));
            UpdateCursor();
        };
        MouseLeave += (_, _) => _office.Mouse = null;
        MouseWheel += (_, e) => SetScale(_cfg.Scale + Math.Sign(e.Delta));
        MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (_office.WhipOn) ToggleWhip(); // guarda o chicote; o menu abre no próximo clique
            else BuildMenu().IsOpen = true;
        };
        Closed += (_, _) => _stop.Cancel();

        var clock = Stopwatch.StartNew();
        double last = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(80) };
        timer.Tick += (_, _) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            if (demo) _agents = Demo.Agents(now);
            _office.Update(Math.Min(now - last, 0.5), _cfg.Visible(_agents));
            last = now;
            if (WindowState == WindowState.Minimized) return;
            _office.Draw();
            _bitmap.WritePixels(new Int32Rect(0, 0, Office.W, Office.H), _office.C.Px, Office.W * 4, 0);
        };
        timer.Start();
        if (!demo) _ = Task.Run(Poll);
    }

    async Task Poll()
    {
        while (!_stop.IsCancellationRequested)
        {
            // Uma leitura com problema não pode congelar o escritório: tenta de novo no próximo segundo.
            try { _agents = _monitor.Read(); }
            catch (Exception e) { Trace.WriteLine(e); }
            await Task.Delay(1000);
        }
    }

    ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        void Add(string text, bool check, Action act)
        {
            var m = new MenuItem { Header = text, IsChecked = check };
            m.Click += (_, _) => act();
            menu.Items.Add(m);
        }
        string[] sizes = ["Pequeno", "Médio", "Grande", "Enorme"];
        for (int i = 1; i <= 4; i++) { int s = i; Add(sizes[i - 1], _cfg.Scale == s, () => SetScale(s)); }
        menu.Items.Add(new Separator());
        Add("Configurações...", false, OpenSettings);
        Add("Pegar o chicote", false, ToggleWhip);
        Add("Som do chicote", _cfg.Sound, () => { _cfg = _cfg with { Sound = !_cfg.Sound }; Save(); });
        Add("Sempre visível", Topmost, () => { Topmost = !Topmost; Save(); });
        Add("Minimizar", false, () => WindowState = WindowState.Minimized);
        menu.Items.Add(new Separator());
        Add("Fechar", false, Close);
        return menu;
    }

    void ToggleWhip()
    {
        _office.WhipOn = !_office.WhipOn;
        UpdateCursor();
    }

    // Com o chicote na mão, ele faz o papel do cursor, menos em cima dos botões.
    void UpdateCursor() => Cursor = _office.WhipOn && !_office.OverButton ? Cursors.None : null;

    public void OpenSettings()
    {
        if (_settings != null) { _settings.Activate(); return; }
        _settings = new SettingsWindow(() => _cfg, c => { _cfg = c; _monitor.Off = [.. c.OffBrands]; Save(); }, () => _agents);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
        _settings.Activate();
    }

    void SetScale(int s)
    {
        s = Math.Clamp(s, 1, 4);
        if (s == _cfg.Scale) return;
        // Mantém o canto inferior direito parado ao mudar de tamanho.
        double r = Left + Width, b = Top + Height;
        _cfg = _cfg with { Scale = s };
        ApplyScale();
        Left = Math.Max(SystemParameters.VirtualScreenLeft, r - Width);
        Top = Math.Max(SystemParameters.VirtualScreenTop, b - Height);
        Save();
    }

    void ApplyScale()
    {
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (_cfg.Scale == 0) // primeira vez: cerca de 40% da largura da tela
            _cfg = _cfg with { Scale = Math.Clamp((int)(SystemParameters.WorkArea.Width * dpi * 0.4 / Office.W), 1, 4) };
        // Múltiplo inteiro de pixels físicos, para a pixel art não borrar.
        Width = Office.W * _cfg.Scale / dpi;
        Height = Office.H * _cfg.Scale / dpi;
    }

    void Place()
    {
        var wa = SystemParameters.WorkArea;
        double l = _cfg.Left ?? wa.Right - Width - 16, t = _cfg.Top ?? wa.Bottom - Height - 16;
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        // Se o monitor salvo não existe mais, volta para dentro da tela.
        Left = Math.Clamp(l, vl, Math.Max(vl, vl + SystemParameters.VirtualScreenWidth - Width));
        Top = Math.Clamp(t, vt, Math.Max(vt, vt + SystemParameters.VirtualScreenHeight - Height));
    }

    static Config LoadConfig()
    {
        try { return Config.Parse(File.ReadAllText(ConfigPath)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
    }

    void Save()
    {
        if (_demo) return; // a demonstração não mexe nas suas configurações
        _cfg = _cfg with { Topmost = Topmost };
        if (WindowState == WindowState.Normal) _cfg = _cfg with { Left = Left, Top = Top }; // minimizada, a posição não vale
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            // Grava à parte e troca: desligar o PC no meio não estraga o arquivo.
            File.WriteAllText(ConfigPath + ".new", _cfg.ToJson());
            File.Move(ConfigPath + ".new", ConfigPath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trace.WriteLine(e); }
    }
}

/// <summary>Agentes de mentira, só para ver o escritório cheio (--demo).</summary>
static class Demo
{
    static readonly DateTime Start = DateTime.Now.AddMinutes(-12);

    public static List<AgentInfo> Agents(double t)
    {
        (Kind, string, string)[] acts =
        [
            (Kind.Code, "EDITANDO", "Office.cs"), (Kind.Term, "NO TERMINAL", "Rodar os testes"), (Kind.Read, "LENDO", "README.md"),
            (Kind.Web, "NA INTERNET", "documentação"), (Kind.Think, "PENSANDO", ""), (Kind.Team, "DELEGANDO", "Revisão"),
        ];
        string[] names = ["Site da loja", "Revisor de código", "Pesquisador", "Ilha dinâmica", "Testes", "Comandos por voz", "Vídeo do espaço", "Tradução"];
        Brand[] brands = [Brand.Claude, Brand.Claude, Brand.ChatGpt, Brand.Muse, Brand.Gemini, Brand.Copilot, Brand.DeepSeek, Brand.Cursor];
        var list = new List<AgentInfo>();
        for (int i = 0; i < names.Length; i++)
        {
            var (k, v, d) = acts[(i + (int)(t / 9)) % acts.Length];
            if (i == 3) (k, v, d) = (Kind.Wait, "PRECISA DE VOCÊ", "tem uma pergunta");
            if (i >= 5) (k, v, d) = (Kind.Idle, "NA PAUSA", "");
            list.Add(new("demo" + i * 37, i == 1 ? "demo0" : null, names[i], "Demonstração", k, v, d, Start, brands[i]));
        }
        return list;
    }
}
