// ============================================================
// ComfortVignetteTests.cs
// Vineta de comodidad: cuando se cierra, a que ritmo y cuanto.
// ============================================================

using NUnit.Framework;

public class ComfortVignetteTests
{
    [Test]
    public void Target_ClosedBelowStart_FullAtMax_LinearBetween()
    {
        Assert.AreEqual(0f, ComfortVignette.Target(10f, 15f, 60f));
        Assert.AreEqual(0f, ComfortVignette.Target(15f, 15f, 60f));
        Assert.AreEqual(0.5f, ComfortVignette.Target(37.5f, 15f, 60f), 1e-5f);
        Assert.AreEqual(1f, ComfortVignette.Target(60f, 15f, 60f));
        Assert.AreEqual(1f, ComfortVignette.Target(200f, 15f, 60f));
    }

    [Test]
    public void Step_ClosesIn200ms_OpensIn500ms()
    {
        const float dt = 1f / 90f;
        float s = 0f;
        int n = 0;
        while (s < 1f && n < 1000) { s = ComfortVignette.Step(s, 1f, dt, 0.2f, 0.5f); n++; }
        Assert.AreEqual(0.2f, n * dt, 2 * dt);

        n = 0;
        while (s > 0f && n < 1000) { s = ComfortVignette.Step(s, 0f, dt, 0.2f, 0.5f); n++; }
        Assert.AreEqual(0.5f, n * dt, 2 * dt);
    }

    [Test]
    public void InnerAngle_ReducedByMaxPercentAtFullStrength()
    {
        Assert.AreEqual(50f, ComfortVignette.InnerAngleDeg(0f, 50f, 0.2f), 1e-4f);
        Assert.AreEqual(40f, ComfortVignette.InnerAngleDeg(1f, 50f, 0.2f), 1e-4f);
        Assert.AreEqual(45f, ComfortVignette.InnerAngleDeg(0.5f, 50f, 0.2f), 1e-4f);
    }
}
