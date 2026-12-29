using System.IO;
using System.Media;

namespace Escritorio;

/// <summary>O chicote de brincadeira: segue o mouse, estala e solta faíscas. Não envia nada às IAs de verdade.</summary>
class Whip
{
    const double SwingTime = 0.4, HitAt = 0.16;
    const uint Ink = 0x2A2438, Leather = 0x8A4B2A, Light = 0xC47A45;
    double _swing = SwingTime;
    (int X, int Y) _target;

    public bool Swinging => _swing < SwingTime;

    public void Strike((int X, int Y) at) => (_swing, _target) = (0, at);

    public void Update(double dt) => _swing = Math.Min(SwingTime, _swing + dt);

    public void Draw(PixelCanvas c, (int X, int Y) mouse, double time)
    {
        // A ponta mira o mouse; a mão fica um pouco abaixo e à direita, para não tapar o alvo.
        double hx = mouse.X + 17, hy = mouse.Y + 13;
        (double X, double Y) mid, tip;
        if (!Swinging) // parado: a corda pende e balança
        {
            double sway = Math.Sin(time * 3) * 2;
            mid = (hx - 14 + sway, hy + 12);
            tip = (mouse.X + sway, mouse.Y);
        }
        else if (_swing < HitAt) // erguido para trás
        {
            double p = _swing / HitAt;
            mid = (hx + 12, hy - 26 * p);
            tip = (hx + 24 - 10 * p, hy - 8 - 22 * p);
        }
        else // estala no alvo e volta
        {
            double p = (_swing - HitAt) / (SwingTime - HitAt);
            mid = (hx - 8, hy - 20 + 30 * p);
            tip = (_target.X, _target.Y);
        }

        for (int i = 0; i <= 40; i++)
        {
            double t = i / 40.0, u = 1 - t;
            int x = (int)Math.Round(u * u * hx + 2 * u * t * mid.X + t * t * tip.X), y = (int)Math.Round(u * u * hy + 2 * u * t * mid.Y + t * t * tip.Y);
            if (t < 0.5) c.Rect(x, y, 2, 2, Ink);
            c.Dot(x, y, i % 4 < 2 ? Leather : Light);
        }
        c.Box((int)hx - 1, (int)hy - 1, 5, 5, Leather, Ink);
        c.Box((int)hx + 1, (int)hy + 2, 5, 8, 0x5E2F1A, Ink);
        c.Rect((int)hx + 2, (int)hy + 5, 3, 1, 0xF2C94C);

        if (_swing is >= HitAt and < HitAt + 0.16)
            foreach (var (dx, dy) in (ReadOnlySpan<(int, int)>)[(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1)])
                for (int r = 2; r < (dx * dy == 0 ? 7 : 5); r++) c.Dot(_target.X + dx * r, _target.Y + dy * r, r < 4 ? 0xFFFFFFu : 0xFFD24Au);
    }

    // ---- som, gerado aqui mesmo para não depender de arquivo

    static readonly Lazy<SoundPlayer> Sound = new(() => { var p = new SoundPlayer(new MemoryStream(Crack())); p.Load(); return p; });

    public static void Play()
    {
        try { Sound.Value.Play(); }
        catch (Exception e) when (e is InvalidOperationException or IOException) { } // PC sem saída de som
    }

    /// <summary>Assobio que sobe e termina num estalo seco, em WAV mono de 16 bits.</summary>
    internal static byte[] Crack()
    {
        const int rate = 22050;
        int n = rate * 45 / 100, hit = (int)(rate * HitAt);
        var rnd = new Random(7);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        double soft = 0;
        for (int i = 0; i < n; i++)
        {
            double noise = rnd.NextDouble() * 2 - 1, v;
            if (i < hit) { double p = (double)i / hit; soft += (noise - soft) * (0.05 + 0.3 * p); v = soft * p * p * 0.35; }
            else v = noise * Math.Exp(-(i - hit) / (rate * 0.02)) * 0.6;
            w.Write((short)(v * short.MaxValue));
        }
        return ms.ToArray();
    }
}
