using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Escritorio;

/// <summary>Escolhe quais IAs e quais agentes aparecem. Cada mudança vale na hora.</summary>
class SettingsWindow : Window
{
    static readonly Brush Dim = Freeze(0xB9, 0xB2, 0xD0), Green = Freeze(0x7C, 0xE0, 0x9A);
    readonly Func<Config> _get;
    readonly Action<Config> _set;
    readonly Func<List<AgentInfo>> _agents;
    readonly StackPanel _list = new();
    readonly Dictionary<Brand, (CheckBox Box, TextBlock Note)> _brands = new();
    readonly Button _onlyOpen;
    string _shown = "?";
    bool _bulk;

    public SettingsWindow(Func<Config> get, Action<Config> set, Func<List<AgentInfo>> agents)
    {
        (_get, _set, _agents) = (get, set, agents);
        Title = "Configurações do escritório";
        Width = 720;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height * 0.9;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = Freeze(0x2A, 0x24, 0x38);
        Foreground = Brushes.White;
        FontSize = 14;

        var root = new StackPanel { Margin = new Thickness(20, 12, 20, 20) };
        root.Children.Add(Heading("Agentes abertos agora"));
        root.Children.Add(_list);
        root.Children.Add(Heading("Quais IAs você usa"));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
        _onlyOpen = Button("Só as abertas agora", () => Choose(Presence.Open.ContainsKey));
        buttons.Children.Add(_onlyOpen);
        buttons.Children.Add(Button("Marcar todas", () => Choose(_ => true)));
        buttons.Children.Add(Button("Desmarcar todas", () => Choose(_ => false)));
        root.Children.Add(buttons);

        AddGroup(root, "Mostram o que estão fazendo", Catalog.All.Where(b => b.Activity));
        AddGroup(root, "Mostram só que estão abertas", Catalog.All.Where(b => !b.Activity).OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase));
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        Refresh();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    void AddGroup(StackPanel root, string title, IEnumerable<BrandInfo> brands)
    {
        root.Children.Add(new TextBlock { Text = title, Foreground = Dim, Margin = new Thickness(0, 8, 0, 2) });
        var grid = new UniformGrid { Columns = 3 };
        foreach (var info in brands)
        {
            var b = info.Id;
            var (box, note) = Row(b, info.Name, " ", !_get().OffBrands.Contains(b), on =>
            {
                if (_bulk) return;
                var c = _get();
                _set(c with { OffBrands = on ? [.. c.OffBrands.Where(x => x != b)] : [.. c.OffBrands, b] });
            }, 145);
            note.Foreground = Green;
            _brands[b] = (box, note);
            grid.Children.Add(box);
        }
        root.Children.Add(grid);
    }

    void Choose(Func<Brand, bool> on)
    {
        _set(_get() with { OffBrands = [.. Catalog.All.Select(b => b.Id).Where(b => !on(b))] });
        _bulk = true;
        foreach (var (b, row) in _brands) row.Box.IsChecked = !_get().OffBrands.Contains(b);
        _bulk = false;
        Refresh();
    }

    void Refresh()
    {
        _ = Task.Run(() => Presence.Scan());
        var open = Presence.Open;
        _onlyOpen.IsEnabled = open.Count > 0;
        foreach (var (b, row) in _brands) row.Note.Text = open.ContainsKey(b) ? "aberta agora" : " ";

        // Só os principais: o subagente acompanha quem o chamou.
        var now = _agents().Where(a => a.ParentId == null && !_get().OffBrands.Contains(a.Brand)).ToList();
        var key = string.Join("|", now.Select(a => a.Id + a.Name));
        if (key == _shown) return; // não recria a lista enquanto a pessoa está clicando
        _shown = key;
        _list.Children.Clear();
        foreach (var a in now)
        {
            var id = a.Id;
            _list.Children.Add(Row(a.Brand, a.Name, a.Project == a.Name ? "" : a.Project, !_get().OffAgents.Contains(id), on =>
            {
                var c = _get();
                _set(c with { OffAgents = on ? [.. c.OffAgents.Where(x => x != id)] : [.. c.OffAgents, id] });
            }, 560).Box);
        }
        if (now.Count == 0)
            _list.Children.Add(new TextBlock { Text = "Nenhum agente aberto nas IAs marcadas.", Foreground = Dim, Margin = new Thickness(0, 6, 0, 0) });
    }

    static TextBlock Heading(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };

    static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    static (CheckBox Box, TextBlock Note) Row(Brand brand, string name, string note, bool on, Action<bool> changed, double width)
    {
        var icon = new Image { Source = Office.BrandIcon(brand), Width = 33, Height = 33, Margin = new Thickness(6, 0, 10, 0) };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.NearestNeighbor);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Width = width };
        text.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        var small = new TextBlock { Text = note, FontSize = 12, Foreground = Dim, TextTrimming = TextTrimming.CharacterEllipsis };
        if (note != "") text.Children.Add(small);
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(icon);
        line.Children.Add(text);
        var box = new CheckBox { Content = line, IsChecked = on, Foreground = Brushes.White, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetName(box, name);
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
        return (box, small);
    }

    static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
