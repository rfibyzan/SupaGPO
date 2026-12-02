using SupaGPO.Core.Fishing;
using Xunit;

namespace SupaGPO.Core.Tests;

/// <summary>
/// Live 2026-12-03, minigame 3: the controller flipped hold/release every 15 ms (faster than a Roblox frame), the
/// last press at +390 ms never reached GPO, and the bar fell from 0.48 to the floor (0.125) for 4 s while the macro
/// believed the button was down and never pressed again.
/// </summary>
public class MouseHoldGuardTests
{
    private const double Size = 0.25;   // bar centre runs from 0.125 to 0.875

    /// <summary>Feeds the guard like the macro does; returns the presses/releases it sent.</summary>
    private sealed class Run
    {
        public readonly MouseHoldGuard Guard = new();
        public bool Down;
        public readonly List<(long T, HoldAction A)> Sent = new();

        public HoldAction Step(long t, bool want, double bar)
        {
            var a = Guard.Step(t, want, Down, bar, Size);
            if (a == HoldAction.Press) Down = true;
            if (a == HoldAction.Release) Down = false;
            if (a != HoldAction.None) Sent.Add((t, a));
            return a;
        }
    }

    [Fact]
    public void FlipsFasterThanAFrame_AreSpacedOut()
    {
        var r = new Run();
        for (long t = 0; t <= 300; t += 15) r.Step(t, want: t / 15 % 2 == 0, bar: 0.5);
        Assert.NotEmpty(r.Sent);
        Assert.All(r.Sent.Zip(r.Sent.Skip(1)), p => Assert.True(p.Second.T - p.First.T >= MouseHoldGuard.MinEdgeMs,
            $"{p.First.A}@{p.First.T} then {p.Second.A}@{p.Second.T}"));
    }

    [Fact]
    public void FirstPress_IsSentAtOnce()
    {
        var r = new Run();
        Assert.Equal(HoldAction.Press, r.Step(0, want: true, bar: 0.5));
    }

    [Fact]
    public void PressThatDidNotArrive_IsSentAgain()
    {
        var r = new Run();
        r.Step(0, true, 0.48);
        double bar = 0.48;
        long t = 8;
        for (; t < 1000 && r.Sent.Count == 1; t += 8) { bar = Math.Max(0.125, bar - 0.004); r.Step(t, true, bar); }  // held, yet falling
        Assert.Equal(HoldAction.Release, r.Sent[1].A);
        Assert.InRange(r.Sent[1].T, MouseHoldGuard.StuckAfterMs, 700);
        for (long end = t + 100; t < end; t += 8) r.Step(t, true, bar);
        Assert.Equal(HoldAction.Press, r.Sent[2].A);
        Assert.True(r.Down);
    }

    [Fact]
    public void PressThatDidNotArrive_IsSentAgain_AlsoWhenTheBarSitsOnTheFloor()
    {
        var r = new Run();
        r.Step(0, true, 0.125);
        for (long t = 8; t < 1000; t += 8) r.Step(t, true, 0.125);
        Assert.Contains(r.Sent, s => s.A == HoldAction.Release);
    }

    [Fact]
    public void WorkingPress_IsLeftAlone()
    {
        var r = new Run();
        double bar = 0.3;
        r.Step(0, true, bar);
        for (long t = 8; t < 2000; t += 8) { bar = Math.Min(0.875, bar + 0.002); r.Step(t, true, bar); }  // rises, then sits at the top
        Assert.Single(r.Sent);
    }

    [Fact]
    public void ReleaseThatDidNotArrive_IsSentAgain()
    {
        var r = new Run();
        r.Step(0, true, 0.5);
        r.Step(50, false, 0.5);
        double bar = 0.5;
        for (long t = 58; t < 1000; t += 8) { bar = Math.Min(0.875, bar + 0.003); r.Step(t, false, bar); }  // released, yet rising
        Assert.True(r.Sent.Count(s => s.A == HoldAction.Release) >= 2);
        Assert.False(r.Down);
    }

    [Fact]
    public void WorkingRelease_IsLeftAlone()
    {
        var r = new Run();
        r.Step(0, true, 0.5);
        r.Step(50, false, 0.5);
        double bar = 0.5;
        for (long t = 58; t < 2000; t += 8) { bar = Math.Max(0.125, bar - 0.002); r.Step(t, false, bar); }  // falls, then sits on the floor
        Assert.Equal(2, r.Sent.Count);
    }
}
