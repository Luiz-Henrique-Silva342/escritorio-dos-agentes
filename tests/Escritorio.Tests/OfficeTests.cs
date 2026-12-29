using static Escritorio.Tests.Sandbox;

namespace Escritorio.Tests;

public class OfficeTests
{
    static void Run(Office o, List<AgentInfo> infos, double seconds) { for (double t = 0; t < seconds; t += 0.08) o.Update(0.08, infos); }

    [Fact]
    public void Worker_GetsDesk_WhenTheOnlyDeskLeftIsHeldBySomeoneIdle()
    {
        var o = new Office();
        // 8 nas mesas e 7 de pé; depois um da mesa para, e um dos de pé continua trabalhando.
        var all = Enumerable.Range(0, 15).Select(i => Agent("a" + i)).ToList();
        Run(o, all, 40);
        var seated = o.Actors.First(a => a.Desk >= 0).Info.Id;
        var standing = o.Actors.First(a => a.Spot >= 0).Info.Id;
        Run(o, all.Select(i => i.Id == seated ? Agent(i.Id, Kind.Idle) : i).ToList(), 40);
        Assert.True(o.Actors.Count(a => a.Desk >= 0 && a.Info.Kind != Kind.Idle) == 8, "uma mesa ficou com quem está parado");
        Assert.NotNull(standing);
    }

    [Fact]
    public void RandomLife_NeverSharesSeats_NorLosesPeople()
    {
        var rnd = new Random(42);
        var o = new Office();
        for (int round = 0; round < 120; round++)
        {
            var infos = Enumerable.Range(0, 22).Where(_ => rnd.Next(3) > 0)
                .Select(i => Agent("p" + i, (Kind)rnd.Next(8), rnd.Next(4) == 0 ? "p0" : null, (Brand)rnd.Next(Catalog.All.Length))).ToList();
            Run(o, infos, rnd.NextDouble() * 12);
            o.Mouse = (rnd.Next(Office.W), rnd.Next(Office.H));
            o.Draw();
            Assert.Equal(o.Actors.Count(a => a.Desk >= 0), o.Actors.Where(a => a.Desk >= 0).Select(a => a.Desk).Distinct().Count());
            Assert.Equal(o.Actors.Count(a => a.Spot >= 0), o.Actors.Where(a => a.Spot >= 0).Select(a => a.Spot).Distinct().Count());
            Assert.All(o.Actors, a => Assert.True(a.X is > 0 and < Office.W && a.Y is > 40 and < Office.H));
        }
        Run(o, [], 60);
        Assert.Empty(o.Actors);
    }

    [Fact]
    public void MoreThanRoom_PrefersWhoIsWorking()
    {
        var o = new Office();
        var infos = Enumerable.Range(0, 15).Select(i => Agent("i" + i, Kind.Idle)).Concat(Enumerable.Range(0, 5).Select(i => Agent("w" + i))).ToList();
        Run(o, infos, 60);
        Assert.Equal(15, o.Actors.Count);
        Assert.Equal(5, o.Actors.Count(a => a.Info.Id.StartsWith('w')));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\uD83D emoji partido")]
    [InlineData("🚀🔥 foguete 日本語")]
    [InlineData("\uFFFE\uFFFF\u0000\t\r\nlinha")]
    [InlineData("ÁÉÍÓÚ ÀÂÃÇÜ ñ ß")]
    public void AnyName_CanBeDrawn(string name)
    {
        var o = new Office();
        var i = Agent("x") with { Name = name, Detail = name };
        Run(o, [i], 15);
        o.Draw();
        Assert.True(PixelCanvas.TextWidth(PixelCanvas.Fit(name, 50)) <= 50);
    }
}

public class WhipTests
{
    static void Run(Office o, List<AgentInfo> infos, double seconds) { for (double t = 0; t < seconds; t += 0.08) { o.Update(0.08, infos); o.Draw(); } }

    static (Office, Actor, List<AgentInfo>) Aim(Kind kind)
    {
        List<AgentInfo> infos = [Agent("x", kind)];
        var o = new Office { WhipOn = true };
        Run(o, infos, 90);
        var a = o.Actors[0];
        o.Mouse = ((int)a.X, (int)a.Y - 10);
        return (o, a, infos);
    }

    [Theory]
    [InlineData(Kind.Code)]
    [InlineData(Kind.Idle)]
    public void Hit_RushesForAWhile_ThenCalmsDown(Kind kind)
    {
        var (o, a, infos) = Aim(kind);
        var info = a.Info;
        Assert.True(o.Strike());
        Assert.True(a.IdleFor < 60); // quem dormia acordou
        double before = a.Clock;
        Run(o, infos, 1);
        Assert.InRange(a.Clock - before, 2.9, 3.4);
        Assert.Equal(info, a.Info); // o estado verdadeiro não muda
        Run(o, infos, Office.RushTime + 1);
        Assert.Equal(0, a.Rush);
    }

    [Fact]
    public void Miss_OrWhipPutAway_HurtsNobody()
    {
        var (o, a, infos) = Aim(Kind.Code);
        o.Mouse = (200, 60);
        Assert.False(o.Strike());
        Run(o, infos, 1);
        o.WhipOn = false;
        o.Mouse = ((int)a.X, (int)a.Y - 10);
        Assert.False(o.Strike());
        o.WhipOn = true;
        o.Mouse = null;
        Assert.False(o.Strike());
        Assert.Equal(0, a.Rush);
    }

    [Fact]
    public void Drawing_AtTheEdges_DoesNotBreak()
    {
        var o = new Office { WhipOn = true };
        foreach (var p in (ReadOnlySpan<(int, int)>)[(0, 0), (359, 213), (-50, 500), (359, 0)])
        {
            o.Mouse = p;
            o.Strike();
            Run(o, [], 0.6);
        }
    }

    [Fact]
    public void Sound_IsAValidWave()
    {
        var wav = Whip.Crack();
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.Equal(wav.Length - 44, BitConverter.ToInt32(wav, 40));
    }
}
