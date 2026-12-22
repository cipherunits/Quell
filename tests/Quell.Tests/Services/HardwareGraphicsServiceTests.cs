using Quell.Services;

namespace Quell.Tests.Services;

public class HardwareGraphicsServiceTests
{
    [Theory]
    [InlineData("GPU", "GPU")]
    [InlineData("gpu", "GPU")]
    [InlineData("CPU", "CPU")]
    [InlineData("cpu", "CPU")]
    public void ResolveEffectiveMode_ExplicitModes_ReturnExpectedMode(string input, string expected)
    {
        var svc = new HardwareGraphicsService();
        Assert.Equal(expected, svc.ResolveEffectiveMode(input));
    }

    [Fact]
    public void ResolveEffectiveMode_Auto_ReturnsGpuOrCpu()
    {
        var svc = new HardwareGraphicsService();
        var effective = svc.ResolveEffectiveMode("Auto");
        Assert.True(effective is "GPU" or "CPU");
    }

    [Fact]
    public void IsGpuMotionActive_ReflectsEffectiveRenderingMode()
    {
        var svc = new HardwareGraphicsService();

        svc.EffectiveRenderingMode = "GPU";
        Assert.True(svc.IsGpuMotionActive);

        svc.EffectiveRenderingMode = "CPU";
        Assert.False(svc.IsGpuMotionActive);
    }

    [Fact]
    public void NotifyRenderingModeChanged_RaisesEvent()
    {
        var svc = new HardwareGraphicsService();
        var raised = false;
        svc.RenderingModeChanged += (_, _) => raised = true;

        svc.NotifyRenderingModeChanged();

        Assert.True(raised);
    }
}
