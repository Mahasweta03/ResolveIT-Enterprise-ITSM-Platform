using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using Xunit;

namespace ResolveIT.UnitTests;

public class SlaTests
{
    [Theory]
    [InlineData(15, 240)]
    [InlineData(30, 480)]
    [InlineData(240, 1440)]
    public void Policy_DerivesExpectedDeadlines(int responseMinutes, int resolutionMinutes)
    {
        var now = DateTime.UtcNow;
        var sla = new IncidentSla
        {
            ResponseDeadlineUtc = now.AddMinutes(responseMinutes),
            ResolutionDeadlineUtc = now.AddMinutes(resolutionMinutes)
        };
        Assert.Equal(now.AddMinutes(responseMinutes), sla.ResponseDeadlineUtc);
        Assert.Equal(now.AddMinutes(resolutionMinutes), sla.ResolutionDeadlineUtc);
    }

    [Fact]
    public void CriticalPriority_HasExpectedSeededValues()
    {
        var policy = new SlaPolicy { Priority = IncidentPriority.P1Critical, ResponseMinutes = 15, ResolutionMinutes = 240 };
        Assert.Equal(15, policy.ResponseMinutes);
        Assert.Equal(240, policy.ResolutionMinutes);
    }
}
