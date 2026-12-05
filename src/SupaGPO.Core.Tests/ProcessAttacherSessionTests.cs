using SupaGPO.Core.Process;

namespace SupaGPO.Core.Tests;

public class ProcessAttacherSessionTests
{
    private static readonly DateTime T0 = new(2026, 12, 5, 10, 0, 0);

    [Fact]
    public void Picks_the_newest_Roblox_in_the_same_session()
    {
        var candidates = new[]
        {
            new ProcessCandidate(Id: 100, SessionId: 2, StartTime: T0),
            new ProcessCandidate(Id: 101, SessionId: 2, StartTime: T0.AddMinutes(5)),
        };

        Assert.Equal(101, ProcessAttacher.PickNewestInSession(candidates, sessionId: 2));
    }

    [Fact]
    public void Ignores_a_newer_Roblox_from_another_RDP_session()
    {
        var candidates = new[]
        {
            new ProcessCandidate(Id: 200, SessionId: 2, StartTime: T0),
            new ProcessCandidate(Id: 300, SessionId: 3, StartTime: T0.AddMinutes(10)),
        };

        Assert.Equal(200, ProcessAttacher.PickNewestInSession(candidates, sessionId: 2));
        Assert.Equal(300, ProcessAttacher.PickNewestInSession(candidates, sessionId: 3));
    }

    [Fact]
    public void Returns_null_when_Roblox_runs_only_in_another_session()
    {
        var candidates = new[] { new ProcessCandidate(Id: 300, SessionId: 3, StartTime: T0) };

        Assert.Null(ProcessAttacher.PickNewestInSession(candidates, sessionId: 2));
    }
}
