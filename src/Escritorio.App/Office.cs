using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Escritorio;

class Actor(AgentInfo info)
{
    public AgentInfo Info = info;
    public double X = Office.DoorX, Y = Office.DoorY, IdleFor;
    public int Desk = -1, Spot = -1;
    public bool Leaving;
    public Queue<(double X, double Y)> Path = new();
    public string Goal = "";
    public int Dir; // 0 frente, 1 costas, 2 direita, 3 esquerda
    /// <summary>Relógio da animação; corre mais depressa depois de uma chicotada.</summary>
    public double Clock = Random.Shared.NextDouble() * 10;
    public double Rush, Yelp;
    public string Cry = "";
    public bool Walking => Path.Count > 0;
    public bool Seated => !Walking && Goal.StartsWith("desk");
}

/// <summary>O escritório: decide onde cada agente fica e desenha a cena.</summary>
public class Office
{
    public const int W = 360, H = 214;
    public const double DoorX = 12, DoorY = 60;
    const int BarY = 200, LeftHall = 12, RightHall = 264;
    const uint Ink = 0x2A2438;

    static readonly int[] DeskX = [44, 105, 166, 227];
    static readonly int[] DeskY = [82, 148];
    static readonly int[] Aisle = [120, 190];
    // Os três primeiros são o sofá; depois os pufes; por fim, em pé no café.
    static readonly (int X, int Y)[] Spots = [(296, 112), (314, 112), (332, 112), (290, 163), (326, 163), (292, 76), (310, 76)];

    readonly PixelCanvas _bg = new(W, H);
    public readonly PixelCanvas C = new(W, H);
    readonly List<Actor> _actors = new();
    internal IReadOnlyList<Actor> Actors => _actors;
    static readonly int Room = 8 + Spots.Length;
    int _overflow;
    double _t, _spawnWait;
    readonly Whip _whip = new();
    public bool WhipOn;
    public bool Swinging => _whip.Swinging;
    public (int X, int Y)? Mouse;

    public Office() => DrawBackground();

    static (int X, int Y) Seat(int d) => (DeskX[d % 4], DeskY[d / 4] + 26);

    // ------------------------------------------------------------------ lógica

    public void Update(double dt, List<AgentInfo> infos)
    {
        _t += dt;
        // Se não couber todo mundo, quem está trabalhando tem preferência sobre quem está parado.
        int total = infos.Count;
        if (total > Room) infos = infos.OrderBy(i => i.Kind == Kind.Idle ? 1 : 0).Take(Room).ToList();
        _spawnWait -= dt;
        _whip.Update(dt);
        foreach (var a in _actors)
        {
            a.Clock += a.Rush > 0 ? dt * 3 : dt;
            a.Rush = Math.Max(0, a.Rush - dt);
            a.Yelp = Math.Max(0, a.Yelp - dt);
            var now = infos.FirstOrDefault(i => i.Id == a.Info.Id);
            a.Leaving = now == null;
            if (now != null) a.Info = now;
            a.IdleFor = a.Info.Kind == Kind.Idle ? a.IdleFor + dt : 0;
        }
        foreach (var i in infos.Where(i => _actors.All(a => a.Info.Id != i.Id)).ToList())
        {
            if (_spawnWait > 0) break;
            if (FreeDesk() < 0 && FreeSpot() < 0) break;
            _actors.Add(new Actor(i));
            _spawnWait = 0.8;
        }
        _overflow = total - infos.Count(i => _actors.Any(a => a.Info.Id == i.Id));
        foreach (var a in _actors) { Decide(a); Move(a, dt); }
        SwapSeats();
        _actors.RemoveAll(a => a.Leaving && !a.Walking && a.Goal == "door");
    }

    /// <summary>Com tudo lotado, quem trabalha de pé troca de lugar com quem está parado numa mesa.</summary>
    void SwapSeats()
    {
        var worker = _actors.FirstOrDefault(a => !a.Leaving && a.Spot >= 0 && a.Info.Kind != Kind.Idle);
        var idle = _actors.FirstOrDefault(a => !a.Leaving && a.Desk >= 0 && a.Info.Kind == Kind.Idle && a.IdleFor > 5);
        if (worker == null || idle == null || FreeDesk() >= 0) return;
        (worker.Desk, worker.Spot, idle.Desk, idle.Spot) = (idle.Desk, -1, -1, worker.Spot);
    }

    int FreeDesk() => Enumerable.Range(0, 8).Where(d => _actors.All(a => a.Desk != d)).DefaultIfEmpty(-1).First();
    int FreeSpot() => Enumerable.Range(0, Spots.Length).Where(s => _actors.All(a => a.Spot != s)).DefaultIfEmpty(-1).First();

    public const double RushTime = 15;
    static readonly string[] Cries = ["AI!", "JÁ VOU!", "CALMA, CHEFE!", "TÔ INDO!", "MAIS RÁPIDO!"], IdleCries = ["AI!", "TÔ DE FOLGA!", "ME CHAMA QUE EU VOU!"];

    /// <summary>Estala o chicote onde o mouse está. Devolve true se acertou alguém.</summary>
    public bool Strike()
    {
        if (!WhipOn || Mouse is not { } m || _whip.Swinging) return false;
        _whip.Strike(m);
        if (Hovered() is not { } a) return false;
        var cries = a.Info.Kind == Kind.Idle ? IdleCries : Cries;
        (a.Rush, a.Yelp, a.Cry) = (RushTime, 1.6, cries[Random.Shared.Next(cries.Length)]);
        a.IdleFor = Math.Min(a.IdleFor, 6); // acorda quem estava dormindo, sem fazer ninguém levantar à toa
        return true;
    }

    void Decide(Actor a)
    {
        if (a.Leaving) { a.Desk = a.Spot = -1; Go(a, "door"); return; }
        bool idle = a.Info.Kind == Kind.Idle;
        int desk = FreeDesk(), spot = FreeSpot();
        if (idle && a.Spot < 0 && spot >= 0 && (a.IdleFor > 5 || a.Goal == "")) { a.Spot = spot; a.Desk = -1; }
        else if (!idle && a.Desk < 0 && desk >= 0) { a.Desk = desk; a.Spot = -1; }
        else if (a.Desk < 0 && a.Spot < 0)
        {
            if (spot >= 0) a.Spot = spot; else a.Desk = desk;
        }
        if (a.Desk >= 0) Go(a, "desk" + a.Desk);
        else if (a.Spot >= 0) Go(a, "spot" + a.Spot);
    }

    /// <summary>Monta o caminho pelos corredores, sem atravessar as mesas.</summary>
    static void Go(Actor a, string goal)
    {
        if (a.Goal == goal) return;
        a.Goal = goal;
        a.Path.Clear();
        double x = a.X, y = a.Y;
        void To(double nx, double ny)
        {
            if (Math.Abs(nx - x) + Math.Abs(ny - y) > 0.5) a.Path.Enqueue((nx, ny));
            (x, y) = (nx, ny);
        }

        if (x > RightHall) To(RightHall, y);
        bool onHall = Math.Abs(x - LeftHall) < 1 || Math.Abs(x - RightHall) < 1;
        if (!onHall) To(x, y < 134 ? Aisle[0] : Aisle[1]);

        if (goal.StartsWith("desk"))
        {
            int d = goal[4] - '0';
            int aisle = Aisle[d / 4];
            if (!onHall && Math.Abs(y - aisle) > 1) To(RightHall, y);
            To(x, aisle);
            To(Seat(d).X, aisle);
            To(Seat(d).X, Seat(d).Y);
            return;
        }
        double hall = goal == "door" ? LeftHall : RightHall;
        var end = goal == "door" ? (X: (int)DoorX, Y: (int)DoorY) : Spots[goal[4] - '0'];
        if (Math.Abs(x - hall) > 1)
        {
            if (onHall) To(x, Aisle[0]);
            To(hall, y);
        }
        To(hall, end.Y);
        To(end.X, end.Y);
    }

    static void Move(Actor a, double dt)
    {
        double step = (a.Rush > 0 ? 120 : 46) * dt;
        while (step > 0 && a.Path.Count > 0)
        {
            var (tx, ty) = a.Path.Peek();
            double dx = tx - a.X, dy = ty - a.Y, dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist > 0.1) a.Dir = Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? 2 : 3) : (dy > 0 ? 0 : 1);
            if (dist <= step) { (a.X, a.Y) = (tx, ty); a.Path.Dequeue(); step -= dist; }
            else { a.X += dx / dist * step; a.Y += dy / dist * step; step = 0; }
        }
        if (a.Path.Count == 0) a.Dir = a.Goal.StartsWith("desk") ? 1 : 0;
    }

    // ------------------------------------------------------------------ cena

    public void Draw()
    {
        Array.Copy(_bg.Px, C.Px, C.Px.Length);
        DrawWindows();
        DrawWallThings();

        var items = new List<(double Y, Action Draw)>();
        for (int d = 0; d < 8; d++)
        {
            int desk = d;
            var who = _actors.FirstOrDefault(a => a.Desk == desk && a.Seated);
            var (sx, sy) = Seat(d);
            items.Add((DeskY[d / 4] + 14, () => DrawDesk(desk, who)));
            items.Add((sy + 0.5, () => DrawChair(sx, sy, who != null)));
        }
        foreach (var a in _actors) items.Add((a.Y, () => DrawActor(a)));
        items.Add((100, DrawSofa));
        items.Add((134, DrawTable));
        items.Add((162, () => { DrawPuff(290, 163, 0xE0785A); DrawPuff(326, 163, 0x5AA0C8); }));
        items.Add((196, DrawServer));
        items.Add((195, DrawCat));
        foreach (var it in items.OrderBy(i => i.Y)) it.Draw();

        var hover = Hovered();
        foreach (var a in _actors.OrderBy(a => a.Y)) DrawTags(a, a == hover);
        DrawBar(hover);
        DrawGear();
        if (WhipOn && Mouse is { } m && !OverButton) _whip.Draw(C, m, _t);
    }

    Actor? Hovered() => Mouse is not { } m ? null : _actors
        .Where(a => a.Seated
            ? Math.Abs(m.X - a.X) < 25 && m.Y > a.Y - 52 && m.Y < a.Y + 11
            : Math.Abs(m.X - a.X) < 8 && m.Y > a.Y - 22 && m.Y < a.Y + 3)
        .OrderByDescending(a => a.Y).FirstOrDefault();

    void DrawBackground()
    {
        var c = _bg;
        c.Rect(0, 0, W, H, Ink);
        // parede
        c.Rect(2, 2, W - 4, 50, 0x6E7FA8);
        c.Rect(2, 2, W - 4, 3, 0x596890);
        for (int x = 10; x < W - 2; x += 12) c.Rect(x, 5, 1, 47, 0x687AA3);
        c.Rect(2, 48, W - 4, 5, 0xE8DCC8);
        c.Rect(2, 53, W - 4, 1, 0x9C8B78);
        // piso de tábuas
        for (int y = 54; y < BarY; y++)
            for (int x = 2; x < W - 2; x++)
            {
                int row = (y - 54) / 8, col = (x + row * 23) / 46;
                uint f = ((row * 7 + col * 13) % 4) switch { 0 => 0xC99C6B, 1 => 0xC29463, 2 => 0xCFA374, _ => 0xC69866 };
                if ((y - 54) % 8 == 7 || (x + row * 23) % 46 == 0) f = 0xAD8053;
                c.Dot(x, y, f);
            }
        c.Shade(2, 54, W - 4, 3);
        // tapete do lounge
        c.Box(274, 84, 80, 90, 0x7D5BA6, 0x5B4080);
        for (int i = 0; i < 76; i += 4) { c.Rect(276 + i, 86, 2, 1, 0xC9A7E8); c.Rect(276 + i, 171, 2, 1, 0xC9A7E8); }
        c.Box(280, 90, 68, 78, 0x8B69B5, 0x9F7FC8);
        // capacho e porta
        c.Box(4, 56, 18, 7, 0x4F7A5B, 0x3B5E46);
        c.Box(3, 14, 20, 40, 0x8A5A3C, Ink);
        c.Box(6, 18, 14, 14, 0x9C6B49, 0x744A30);
        c.Box(6, 35, 14, 15, 0x9C6B49, 0x744A30);
        c.Rect(18, 34, 2, 2, 0xF2C94C);
        c.Box(5, 6, 16, 7, 0x2F9E5F, Ink);
        c.Rect(8, 9, 7, 1, 0xEFFFF4); c.Rect(15, 8, 1, 3, 0xEFFFF4); c.Rect(16, 9, 1, 1, 0xEFFFF4);
        // estante
        c.Box(222, 8, 38, 46, 0x7A4E33, Ink);
        uint[] books = [0xD9534F, 0x5BC0DE, 0xF2C94C, 0x6FCF97, 0xBB6BD9, 0xF2994A, 0xE8DCC8];
        for (int s = 0; s < 3; s++)
        {
            c.Rect(225, 11 + s * 14, 32, 11, 0x4A2E20);
            for (int x = 226, k = s * 3; x < 253; k++)
            {
                int w = 2 + k * 5 % 3, h = 7 + k * 3 % 4;
                c.Rect(x, 22 + s * 14 - h, w, h, books[(k * 5 + s) % 7]);
                c.Rect(x, 22 + s * 14 - h + 2, w, 1, 0xFFF6E0);
                x += w + (k % 5 == 4 ? 3 : 0);
            }
        }
        // quadro de cortiça com recados
        c.Box(266, 6, 34, 20, 0xC08A55, 0x6B4429);
        c.Rect(269, 9, 7, 6, 0xFFF3A6); c.Rect(280, 10, 6, 7, 0xA6E3FF); c.Rect(291, 9, 5, 5, 0xFFB3C7);
        c.Rect(270, 18, 6, 5, 0xB9F2B0); c.Rect(290, 17, 6, 6, 0xFFF3A6);
        // bancada do café
        c.Box(276, 44, 48, 19, 0x5B7C8D, Ink);
        c.Rect(276, 43, 48, 4, 0xEDE6DA); c.Rect(276, 47, 48, 1, 0x3E5866);
        for (int x = 291; x < 320; x += 15) c.Rect(x, 48, 1, 14, 0x3E5866);
        c.Box(281, 29, 14, 15, 0xC0392B, Ink);
        c.Rect(284, 32, 8, 3, 0x2A2438); c.Rect(285, 37, 6, 6, 0x5E1C15); c.Rect(286, 40, 4, 3, 0xFFFFFF);
        c.Box(301, 38, 5, 6, 0xF7F3EA, Ink); c.Box(308, 38, 5, 6, 0xF2C94C, Ink);
        // bebedouro
        c.Box(329, 38, 12, 25, 0xEAF1F5, Ink);
        c.Box(330, 24, 10, 15, 0x7CC7EE, Ink); c.Rect(332, 27, 2, 8, 0xC9ECFF);
        c.Rect(332, 44, 2, 2, 0x4A90D9); c.Rect(336, 44, 2, 2, 0xD9534F);
        Plant(c, 349, 64); Plant(c, 254, 198);
    }

    static void Plant(PixelCanvas c, int x, int y)
    {
        c.Box(x - 5, y - 9, 10, 9, 0xD98452, Ink);
        c.Rect(x - 5, y - 9, 10, 2, 0xF0A070);
        (int, int, int, int)[] leaves = [(-2, -24, 4, 15), (-7, -20, 5, 6), (3, -21, 4, 7), (-5, -15, 10, 5)];
        foreach (var (dx, dy, w, h) in leaves) c.Box(x + dx, y + dy, w, h, 0x3FA466, 0x23683F);
        c.Rect(x - 1, y - 22, 1, 10, 0x7ED69B); c.Rect(x - 5, y - 18, 1, 3, 0x7ED69B); c.Rect(x + 4, y - 19, 1, 4, 0x7ED69B);
    }

    void DrawWindows()
    {
        double h = DateTime.Now.TimeOfDay.TotalHours;
        bool night = h is < 5.5 or >= 19, golden = h is >= 5.5 and < 7 or >= 17.5 and < 19;
        uint top = night ? 0x141B3Cu : golden ? 0x6B6FB8u : 0x5BB4F0u;
        uint low = night ? 0x2C3566u : golden ? 0xFFB070u : 0xC4EAFFu;
        foreach (int x in (int[])[32, 86])
        {
            C.Box(x, 8, 48, 34, 0xF4EDE0, Ink);
            C.Clip(x + 3, 11, 42, 28);
            for (int y = 0; y < 28; y++) C.Rect(x + 3, 11 + y, 42, 1, PixelCanvas.Mix(top, low, y / 4 * 4 / 27.0));
            if (night)
            {
                for (int i = 0; i < 12; i++)
                    if ((int)(_t * 1.5 + i * 1.7) % 7 != 0) C.Dot(x + 4 + i * 29 % 40, 12 + i * 11 % 14, 0xE8ECFF);
                if (x == 86) { C.Box(116, 13, 8, 8, 0xFFF6D0, 0xFFF6D0); C.Rect(115, 12, 5, 6, top); }
            }
            else
            {
                if (x == 32) C.Box(38, golden ? 24 : 13, 8, 8, 0xFFE27A, 0xFFF3B8);
                for (int i = 0; i < 3; i++)
                {
                    int cx = (int)(_t * 1.5 + i * 47) % 140 + 10, cy = 14 + i * 5;
                    C.Rect(cx, cy, 14, 3, 0xFFFFFF); C.Rect(cx + 3, cy - 2, 7, 2, 0xFFFFFF);
                }
            }
            for (int b = 0; b < 6; b++)
            {
                int bh = 6 + (b * 7 + x) % 9, bx = x + 3 + b * 7;
                C.Rect(bx, 39 - bh, 7, bh, night ? 0x1B2145u : b % 2 == 0 ? 0x7D90B5u : 0x8FA3C6u);
                for (int k = 0; k < bh / 3; k++)
                    if ((b + k + x) % 3 != 0) C.Dot(bx + 2 + k % 2 * 2, 41 - bh + k * 3, night ? 0xFFD76Au : 0xDCE8F8u);
            }
            C.NoClip();
            C.Rect(x + 23, 11, 2, 28, 0xF4EDE0);
            C.Rect(x - 1, 41, 50, 3, 0xFFF9EE); C.Rect(x - 1, 44, 50, 1, 0x4F5E85);
        }
    }

    void DrawWallThings()
    {
        // relógio de verdade
        C.Box(139, 9, 25, 11, 0x1C1828, Ink);
        var time = DateTime.Now.ToString("HH':'mm");
        C.Text(time, 152 - PixelCanvas.TextWidth(time) / 2, 12, 0xFF6B5E);
        // placar
        C.Box(170, 8, 46, 34, 0xF8FAFC, 0x8892A6);
        int busy = _actors.Count(a => a.Info.Kind is not (Kind.Idle or Kind.Wait) && !a.Leaving);
        int wait = _actors.Count(a => a.Info.Kind == Kind.Wait && !a.Leaving);
        int idle = _actors.Count(a => a.Info.Kind == Kind.Idle && !a.Leaving);
        (string, int, uint)[] rows = [("ATIVOS", busy, 0x2F9E5F), ("ESPERA", wait, 0xD9822B), ("PAUSA", idle, 0x4A78C2)];
        for (int i = 0; i < 3; i++)
        {
            C.Text(rows[i].Item1, 175, 13 + i * 9, rows[i].Item3);
            var n = rows[i].Item2.ToString();
            C.Text(n, 211 - PixelCanvas.TextWidth(n), 13 + i * 9, Ink);
        }
        C.Rect(178, 41, 30, 2, 0x8892A6);
        if (_overflow > 0 && _spawnWait <= 0) C.Text($"+{_overflow} NA FILA", 170, 46, 0xB03A2E);
        // vapor da cafeteira
        for (int i = 0; i < 3; i++)
        {
            int up = (int)(_t * 5 + i * 4) % 12;
            C.Dot(303 + (up / 3 + i) % 2, 36 - up, 0xDDE4F0);
        }
    }

    void DrawDesk(int d, Actor? who)
    {
        int cx = DeskX[d % 4], y = DeskY[d / 4];
        C.Shade(cx - 23, y + 16, 48, 4);
        C.Rect(cx - 21, y + 12, 3, 8, 0x5E3B26); C.Rect(cx + 19, y + 12, 3, 8, 0x5E3B26);
        C.Box(cx - 23, y - 2, 47, 17, 0xE0B07C, Ink);
        C.Rect(cx - 22, y - 1, 45, 1, 0xF4CD9E);
        C.Rect(cx - 22, y + 10, 45, 4, 0xA8713F);
        // monitor
        C.Rect(cx - 2, y - 2, 5, 4, 0x3C3850); C.Rect(cx - 6, y + 2, 13, 1, 0x3C3850);
        C.Box(cx - 15, y - 17, 31, 17, 0x3C3850, Ink);
        DrawScreen(cx - 13, y - 15, 27, 13, who);
        C.Rect(cx - 9, y + 4, 19, 4, 0xDDDDE8); C.Rect(cx - 8, y + 5, 17, 1, 0x9A9AB0);
        // objetos de cada mesa
        switch (d % 4)
        {
            case 0: C.Box(cx + 16, y + 2, 5, 6, 0xE05A5A, Ink); break;
            case 1: C.Rect(cx - 21, y + 2, 7, 7, 0xFFFFFF); C.Rect(cx - 20, y + 4, 5, 1, 0x9AA5C0); C.Rect(cx - 20, y + 6, 4, 1, 0x9AA5C0); break;
            case 2: C.Rect(cx + 17, y + 4, 5, 4, 0xD98452); C.Rect(cx + 18, y - 1, 3, 5, 0x3FA466); C.Dot(cx + 17, y, 0x3FA466); C.Dot(cx + 21, y + 1, 0x3FA466); break;
            case 3: C.Box(cx - 21, y + 1, 6, 5, 0xF2C94C, Ink); C.Dot(cx - 20, y, 0xF2994A); C.Dot(cx - 19, y + 2, Ink); break; // patinho de borracha
        }
    }

    void DrawScreen(int x, int y, int w, int h, Actor? who)
    {
        if (who == null || who.Info.Kind == Kind.Idle) { C.Rect(x, y, w, h, 0x1E1B2C); C.Dot(x + w - 2, y + h - 1, 0xE05A5A); return; }
        C.Clip(x, y, w, h);
        int f = (int)(who.Clock * 4);
        switch (who.Info.Kind)
        {
            case Kind.Code:
                C.Rect(x, y, w, h, 0x232946);
                uint[] pal = [0xFF8FA3, 0x8BE9FD, 0xF1FA8C, 0x50FA7B, 0xBD93F9];
                for (int i = 0; i < 6; i++)
                {
                    int k = i + f / 4, ind = k * 5 % 4 * 2, len = 5 + k * 7 % 10;
                    if (i == 5) len = Math.Min(len, f % 4 * 4);
                    C.Rect(x + 2 + ind, y + 1 + i * 2, len / 2, 1, pal[k % 5]);
                    C.Rect(x + 3 + ind + len / 2, y + 1 + i * 2, len - len / 2, 1, pal[(k * 3 + 1) % 5]);
                }
                break;
            case Kind.Term:
                C.Rect(x, y, w, h, 0x0E1512);
                for (int i = 0; i < 5; i++) { C.Dot(x + 1, y + 1 + i * 2, 0xF1FA8C); C.Rect(x + 3, y + 1 + i * 2, 4 + (i + f / 3) * 11 % 18, 1, 0x4BE07B); }
                if (f % 4 < 2) C.Rect(x + 1, y + 11, 2, 1, 0xFFFFFF);
                break;
            case Kind.Read:
                C.Rect(x, y, w, h, 0xF7F1E1);
                for (int i = 0; i < 6; i++) C.Rect(x + 2, y + 1 + i * 2, 14 + (i + f / 6) * 5 % 9, 1, 0xA79F90);
                C.Rect(x, y + 1 + f % 12 / 2 * 2, w, 1, 0xFFD76A);
                break;
            case Kind.Web:
                C.Rect(x, y, w, h, 0xFFFFFF); C.Rect(x, y, w, 3, 0x4A90D9); C.Rect(x + 4, y + 1, 17, 1, 0xFFFFFF);
                C.Rect(x + 2, y + 5, 9, 6, 0x8FD3A5); C.Rect(x + 13, y + 5, 11, 1, 0x777777); C.Rect(x + 13, y + 7, 9, 1, 0xBBBBBB); C.Rect(x + 13, y + 9, 5 + f % 6, 1, 0xBBBBBB);
                break;
            case Kind.Team:
                C.Rect(x, y, w, h, 0x3B2F63);
                for (int i = 0; i < 3; i++) { C.Rect(x + 4 + i * 8, y + 3, 3, 3, 0xF2C6A0); C.Rect(x + 3 + i * 8, y + 6, 5, 4, f / 2 % 3 == i ? 0x6FCF97u : 0x8577B8u); }
                break;
            case Kind.Wait:
                C.Rect(x, y, w, h, f % 4 < 2 ? 0xF2A33Cu : 0xF7C46Cu);
                C.Rect(x + 12, y + 2, 3, 6, Ink); C.Rect(x + 12, y + 9, 3, 2, Ink);
                break;
            default:
                C.Rect(x, y, w, h, 0x2B3A67);
                for (int i = 0; i < 3; i++) C.Rect(x + 7 + i * 5, y + (f / 2 % 4 == i ? 4 : 6), 3, 3, 0xBFD0FF);
                break;
        }
        C.NoClip();
    }

    void DrawChair(int x, int y, bool used)
    {
        if (!used) C.Shade(x - 7, y - 1, 15, 3);
        C.Rect(x - 1, y - 1, 3, 2, 0x3C3850);
        C.Rect(x - 5, y + 1, 11, 1, 0x3C3850);
        C.Box(x - 7, y - 5, 15, 5, 0x4F6BB0, Ink);
        C.Rect(x - 5, y - 4, 11, 1, 0x7F9BE0);
    }

    void DrawSofa()
    {
        C.Shade(282, 111, 66, 5);
        C.Box(283, 90, 62, 14, 0x3E9C8F, Ink); C.Rect(285, 91, 58, 1, 0x7AD0C4);
        C.Box(286, 101, 56, 11, 0x52B5A7, Ink);
        C.Rect(304, 102, 1, 9, 0x2E7A70); C.Rect(323, 102, 1, 9, 0x2E7A70);
        C.Box(280, 96, 7, 17, 0x3E9C8F, Ink); C.Box(341, 96, 7, 17, 0x3E9C8F, Ink);
    }

    void DrawTable()
    {
        C.Shade(296, 134, 38, 4);
        C.Box(295, 123, 38, 12, 0xD9A870, Ink); C.Rect(296, 131, 36, 3, 0xA8713F);
        C.Box(301, 124, 5, 5, 0xF7F3EA, Ink); C.Rect(314, 126, 9, 4, 0xE05A5A); C.Rect(315, 127, 7, 1, 0xFFFFFF);
    }

    void DrawPuff(int x, int y, uint c)
    {
        C.Shade(x - 10, y, 21, 3);
        C.Box(x - 10, y - 9, 20, 11, c, Ink); C.Box(x - 8, y - 13, 16, 7, c, Ink);
        C.Rect(x - 7, y - 8, 14, 3, c); C.Rect(x - 6, y - 12, 12, 1, PixelCanvas.Mix(c, 0xFFFFFF, .4));
    }

    void DrawServer()
    {
        bool on = _actors.Any(a => a.Info.Kind is not (Kind.Idle or Kind.Wait));
        C.Shade(334, 195, 22, 3);
        C.Box(335, 174, 19, 23, 0x39364E, Ink);
        for (int i = 0; i < 4; i++)
        {
            C.Rect(337, 177 + i * 5, 15, 3, 0x1C1828);
            for (int k = 0; k < 4; k++)
                C.Dot(339 + k * 3, 178 + i * 5, on && (int)(_t * 6 + i * 3 + k * 5) % 5 < 3 ? (k == 3 ? 0xF2C94Cu : 0x50FA7Bu) : 0x3E5866u);
        }
    }

    void DrawCat()
    {
        int x = 296, y = 194, breathe = _t % 3 < 1.5 ? 0 : 1;
        C.Shade(x - 9, y - 1, 20, 3);
        C.Box(x - 8, y - 7 - breathe, 17, 8 + breathe, 0xF0A050, Ink);
        C.Rect(x - 3, y - 6 - breathe, 1, 3, 0xC46F28); C.Rect(x, y - 6 - breathe, 1, 3, 0xC46F28); C.Rect(x + 3, y - 6 - breathe, 1, 3, 0xC46F28);
        C.Box(x - 13, y - 8, 9, 8, 0xF0A050, Ink);
        C.Dot(x - 12, y - 9, Ink); C.Dot(x - 6, y - 9, Ink); C.Dot(x - 12, y - 8, 0xF0A050); C.Dot(x - 6, y - 8, 0xF0A050);
        C.Rect(x - 11, y - 4, 2, 1, Ink); C.Rect(x - 8, y - 4, 2, 1, Ink); C.Dot(x - 9, y - 3, 0xE05A7A);
        int tail = (int)(_t * 1.2) % 4 == 0 ? 1 : 0;
        C.Rect(x + 8, y - 3 - tail, 4, 2, 0xC46F28); C.Rect(x + 11, y - 5 - tail, 2, 3, 0xC46F28);
    }

    // ------------------------------------------------------------------ gente

    static readonly string[] HeadFront =
    [
        "....ooooooo....",
        "...ohhhhhhho...",
        "..ohhhhhhhhho..",
        "..ohhhhhhhhho..",
        "..ohhssshsHho..",
        "..ohsesssesho..",
        "..oosesssesoo..",
        "...ossssssso...",
    ];
    static readonly string[] HeadBack =
    [
        "....ooooooo....",
        "...ohhhhhhho...",
        "..ohhhhhhhhho..",
        "..ohhhhhhhhho..",
        "..ohhhhhhhhho..",
        "..ohHhhhhhHho..",
        "..oohHhhhHhoo..",
        "...ohHHHHHho...",
    ];
    static readonly string[] HeadSide =
    [
        "....ooooooo....",
        "...ohhhhhhho...",
        "..ohhhhhhhhho..",
        "..ohhhhhhhhho..",
        "..ohhhhhsssso..",
        "..ohhhHhsseso..",
        "..oohHhssseso..",
        "...oosssssso...",
    ];
    // A área central de 7x7 (colunas 4 a 10, linhas 1 a 7) é reservada para a marca.
    static readonly string[] Body =
    [
        "..ooottttTooo..",
        ".ottttttttttTo.",
        "ottTtttttttTtto",
        "ottTtttttttTtto",
        "ottTtttttttTtto",
        "ottTtttttttTtto",
        "ossTtttttttTsso",
        "ossTtttttttTsso",
        ".ooTtttttttToo.",
    ];
    static readonly string[] BodySide =
    [
        "....ottttto....",
        "...ottttttTo...",
        "...ottttttTo...",
        "...ottttttTo...",
        "...ottttttTo...",
        "...ottttttTo...",
        "...ottttttTo...",
        "...ottttttTo...",
        "...otttttTTo...",
    ];
    static readonly string[][] LegsFront =
    [
        ["...opppppppo...", "...opppopppo...", "...opppopppo...", "...obbbobbbo..."],
        ["...opppppppo...", "...opppopppo...", "...obbbopppo...", "....oo.obbbo..."],
        ["...opppppppo...", "...opppopppo...", "...opppobbbo...", "...obbbo.oo...."],
    ];
    static readonly string[][] LegsSide =
    [
        ["....opppppo....", "....opppppo....", "....opppppo....", "....obbbbbo...."],
        ["....opppppo....", "...opppoppo....", "..opppo.oppo...", "..obbbo.obbbo.."],
        ["....opppppo....", "....oppppo.....", "....oppppo.....", "....obbbbbo...."],
    ];
    static readonly string[] LegsSit = ["...opppppppo...", "...obbbobbbo..."];

    // Marca de cada agente: cor da blusa, cor do desenho ('1'), segunda cor ('2') e o desenho.
    void DrawLogo(Brand brand, int x, int y)
    {
        var b = Catalog.Get(brand);
        C.Sprite(b.Logo, x, y, k => k switch { '1' => b.Ink, '2' => b.Ink2, _ => null });
    }

    static readonly uint[] Hair = [0x3B2A2A, 0x6B4226, 0xD9A441, 0xB5472F, 0x2D3561, 0x8E5BB5, 0x4F4F5C, 0xE88FB0];
    static readonly uint[] Skin = [0xF6CDA8, 0xE5AC7F, 0xB97A50, 0x8A5637, 0xFBDDC2];
    static readonly uint[] Team = [0xE0605A, 0x4A90D9, 0x4DB37E, 0xF2B33D, 0x9A6DD0, 0xEE8245, 0x3FB5B5, 0xE573A8];
    static readonly uint[] Pants = [0x3A4A78, 0x4A3F55, 0x5A6B4A, 0x6A4A3A];

    static uint Hash(string s)
    {
        uint h = 2166136261;
        foreach (char ch in s) h = (h ^ ch) * 16777619;
        return h ^ (h >> 15);
    }

    void DrawActor(Actor a)
    {
        uint h = Hash(a.Info.Id), team = Hash(a.Info.ParentId ?? a.Info.Id); // subagentes do mesmo chefe têm fone da mesma cor
        uint hair = Hair[h % 8], skin = Skin[(h >> 4) % 5], shirt = Catalog.Get(a.Info.Brand).Shirt, phones = Team[(team >> 8) % 8], pants = Pants[(h >> 12) % 4];
        bool lounging = !a.Walking && a.Goal.StartsWith("spot"), sofa = lounging && a.Spot < 5;
        bool blink = a.Clock % 3.7 < 0.15, asleep = sofa && a.IdleFor > 60;
        uint? Color(char k) => k switch
        {
            'o' => Ink, 'h' => hair, 'H' => PixelCanvas.Mix(hair, 0, .25), 's' => skin,
            'e' => blink || asleep ? PixelCanvas.Mix(skin, 0, .3) : Ink,
            't' => shirt, 'T' => PixelCanvas.Mix(shirt, 0, .2), 'p' => pants, 'b' => 0x4B3A33, _ => null
        };
        int x = (int)Math.Round(a.X) - 7, y = (int)Math.Round(a.Y);
        bool side = a.Dir >= 2, flip = a.Dir == 3;
        int step = a.Walking ? (int)(a.Clock * 8) % 4 : 0;
        int frame = step switch { 1 => 1, 3 => 2, _ => 0 };
        var legs = sofa ? LegsSit : side ? LegsSide[frame] : LegsFront[frame];
        int bob = a.Walking ? step % 2 : a.Clock % 2 < 1 ? 0 : 1;
        if (!sofa && !a.Seated) C.Shade(x + 2, y - 1, 11, 2);

        if (a.Yelp > 1.2) y -= 3; // pulinho de susto
        int top = y - legs.Length - 17 + (a.Walking ? -bob : 0);
        C.Sprite(legs, x, y - legs.Length, Color, flip);
        C.Sprite(side ? BodySide : Body, x, top + 8, Color, flip);
        DrawLogo(a.Info.Brand, x + 4, top + 9);
        int headY = top + (a.Walking ? 0 : bob) + (asleep ? 1 : 0);
        C.Sprite(a.Dir switch { 0 => HeadFront, 1 => HeadBack, _ => HeadSide }, x, headY, Color, flip);
        if (a.Info.ParentId != null) // subagentes usam fone
        {
            C.Rect(x + 4, headY, 7, 1, phones);
            if (side) C.Rect(x + 6, headY + 4, 3, 3, phones);
            else { C.Rect(x + 1, headY + 4, 2, 3, phones); C.Rect(x + 12, headY + 4, 2, 3, phones); }
        }
        if (a.Seated && a.Info.Kind is Kind.Code or Kind.Term or Kind.Web) // mãos digitando
        {
            int tap = (int)(a.Clock * 9) % 2;
            C.Rect(x, top + 8 - tap, 2, 3, skin); C.Rect(x + 13, top + 7 + tap, 2, 3, skin);
        }
        else if (a.Seated && a.Info.Kind == Kind.Wait) // braço levantado
        {
            int wave = (int)(_t * 4) % 2;
            C.Box(x + 12, top, 4, 11, shirt, Ink); C.Box(x + 12 + wave, top - 3, 4, 5, skin, Ink);
        }
        else if (lounging && a.Spot >= 5) // cafezinho na mão
            C.Box(x + 11, top + 12, 5, 5, 0xF7F3EA, Ink);
        if (a.Rush > 0) // gotas de suor
            for (int i = 0; i < 2; i++)
            {
                int fall = (int)(a.Clock * 4 + i * 3) % 6;
                C.Rect(i == 0 ? x - 1 - fall / 3 : x + 15 + fall / 3, headY + fall, 1, 2, 0x7CC7EE);
            }
    }

    void DrawTags(Actor a, bool hover)
    {
        int x = (int)Math.Round(a.X), y = (int)Math.Round(a.Y);
        if (a.Seated || hover)
        {
            var name = PixelCanvas.Fit(a.Info.Name, a.Seated ? 52 : 70);
            int w = PixelCanvas.TextWidth(name) + 4, tx = Math.Clamp(x - w / 2, 3, W - 3 - w);
            C.Box(tx, y + 2, w, 10, hover ? 0x4A78C2u : 0x3A3350u, Ink);
            C.Text(name, tx + 2, y + 5, 0xFFFFFF);
        }
        if (a.Yelp > 0)
        {
            int w = PixelCanvas.TextWidth(a.Cry) + 6, tx = Math.Clamp(x - w / 2, 3, W - 3 - w), ty = a.Seated ? y - 54 : y - 36;
            C.Box(tx, ty, w, 11, 0xFF6B5E, Ink);
            C.Rect(x - 1, ty + 10, 3, 1, 0xFF6B5E); C.Dot(x, ty + 11, Ink);
            C.Text(a.Cry, tx + 3, ty + 4, 0xFFFFFF);
        }
        else if (a.Seated && a.Info.Kind != Kind.Idle)
        {
            bool wait = a.Info.Kind == Kind.Wait;
            uint fill = !wait ? 0xFFFFFFu : _t % 1 < .5 ? 0xFFD24Au : 0xFFF0B0u;
            int w = PixelCanvas.TextWidth(a.Info.Verb) + 6, tx = x - w / 2, ty = y - 54;
            C.Box(tx, ty, w, 11, fill, Ink);
            C.Rect(x - 1, ty + 10, 3, 1, fill); C.Dot(x, ty + 11, Ink);
            C.Text(a.Info.Verb, tx + 3, ty + 4, Ink);
        }
        else if (!a.Walking && a.Info.Kind == Kind.Idle && (a.Seated || a.Spot < 5) && a.IdleFor > 60)
        {
            for (int i = 0; i < 2; i++)
            {
                double p = (a.Clock * .6 + i * .5) % 1;
                C.Text("Z", x + 6 + (int)(p * 5), y - 20 - (int)(p * 9), 0xFFFFFF);
            }
        }
    }

    const int GearX = 344, GearY = 6;
    const int WhipX = 329, WhipY = 6;
    public bool OverWhip => Mouse is { } m && m.X >= WhipX - 2 && m.X < WhipX + 13 && m.Y >= WhipY - 2 && m.Y < WhipY + 13;
    public bool OverButton => OverGear || OverWhip;
    public bool OverGear => Mouse is { } m && m.X >= GearX - 2 && m.X < GearX + 13 && m.Y >= GearY - 2 && m.Y < GearY + 13;

    static readonly string[] Gear =
    [
        "....1....",
        ".1.111.1.",
        "..11111..",
        ".111.111.",
        "111...111",
        ".111.111.",
        "..11111..",
        ".1.111.1.",
        "....1....",
    ];

    static readonly string[] WhipIcon =
    [
        "...111...",
        "..1...1..",
        "..1....1.",
        "..1....1.",
        "...1...1.",
        "......1..",
        "..1111...",
        ".22......",
        "22.......",
    ];

    void DrawGear()
    {
        C.Box(WhipX, WhipY, 11, 11, WhipOn ? 0xC0392Bu : OverWhip ? 0x4A78C2u : 0x3A3350u, Ink);
        C.Sprite(WhipIcon, WhipX + 1, WhipY + 1, k => k switch { '1' => 0xFFFFFFu, '2' => 0xF2C94Cu, _ => null });
        C.Box(GearX, GearY, 11, 11, OverGear ? 0x4A78C2u : 0x3A3350u, Ink);
        C.Sprite(Gear, GearX + 1, GearY + 1, k => k == '1' ? 0xFFFFFFu : null);
    }

    /// <summary>A marca num quadradinho da cor da blusa, para a tela de configurações.</summary>
    public static BitmapSource BrandIcon(Brand brand)
    {
        var c = new PixelCanvas(11, 11);
        var b = Catalog.Get(brand);
        c.Box(0, 0, 11, 11, b.Shirt, b.Shirt);
        c.Sprite(b.Logo, 2, 2, k => k switch { '1' => b.Ink, '2' => b.Ink2, _ => null });
        var bmp = BitmapSource.Create(11, 11, 96, 96, PixelFormats.Bgra32, null, c.Px, 11 * 4);
        bmp.Freeze();
        return bmp;
    }

    void DrawBar(Actor? hover)
    {
        C.Rect(0, BarY, W, H - BarY, Ink);
        C.Rect(2, BarY + 1, W - 4, H - BarY - 3, 0x3A3350);
        var live = _actors.Where(a => !a.Leaving).Select(a => a.Info).ToList();
        AgentInfo? show = hover?.Info ?? live.FirstOrDefault(i => i.Kind == Kind.Wait);
        if (show == null)
        {
            var busy = live.Where(i => i.Kind != Kind.Idle).ToList();
            if (busy.Count > 0) show = busy[(int)(_t / 5) % busy.Count]; // alterna entre quem está trabalhando
        }
        if (show == null)
        {
            C.Text(live.Count == 0 ? "ESCRITÓRIO VAZIO - ABRA UM AGENTE OU VEJA AS CONFIGURAÇÕES" : "TODO MUNDO NA PAUSA", 7, BarY + 5, 0xB9B2D0);
            return;
        }
        var span = DateTime.Now - show.Since;
        var time = span.TotalMinutes < 1 ? "AGORA" : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} MIN" : $"{(int)span.TotalHours} H {span.Minutes} MIN";
        int right = W - 7 - PixelCanvas.TextWidth(time);
        C.Text(time, right, BarY + 5, 0x8FD3A5);
        var name = PixelCanvas.Fit(show.Name, 130);
        C.Box(5, BarY + 1, 11, 11, Catalog.Get(show.Brand).Shirt, Ink);
        DrawLogo(show.Brand, 7, BarY + 3);
        C.Text(name, 20, BarY + 5, 0xFFFFFF);
        int x = 20 + PixelCanvas.TextWidth(name) + 7;
        var doing = show.Detail == "" ? show.Verb : $"{show.Verb}: {show.Detail}";
        C.Text(PixelCanvas.Fit(doing.ReplaceLineEndings(" "), right - x - 8), x, BarY + 5, show.Kind == Kind.Wait ? 0xFFD24Au : 0xC9B8F0u);
    }
}
