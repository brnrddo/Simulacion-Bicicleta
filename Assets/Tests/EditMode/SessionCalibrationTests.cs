// ============================================================
// SessionCalibrationTests.cs
// Calibracion del manubrio e imanes capturada en Play: se aplica en la
// repeticion siguiente solo en lo que se capturo.
// ============================================================

using NUnit.Framework;

public class SessionCalibrationTests
{
    [TearDown] public void Clear() => BikeSensorProcessor.SessionCalibration.Clear();

    [Test]
    public void NothingCaptured_KeepsSceneValues()
    {
        BikeSensorProcessor.SessionCalibration.Clear();
        int min = 190, center = 450, max = 710;
        var spacing = new[] { 1f, 1f, 1f };
        Assert.IsFalse(BikeSensorProcessor.SessionCalibration.ApplyTo(ref min, ref center, ref max, spacing));
        Assert.AreEqual((190, 450, 710), (min, center, max));
        Assert.AreEqual(new[] { 1f, 1f, 1f }, spacing);
    }

    [Test]
    public void CenterCaptured_OnlyCenterChanges()
    {
        BikeSensorProcessor.SessionCalibration.Center = 468;
        int min = 190, center = 450, max = 710;
        Assert.IsTrue(BikeSensorProcessor.SessionCalibration.ApplyTo(ref min, ref center, ref max, new float[3]));
        Assert.AreEqual((190, 468, 710), (min, center, max));
    }

    [Test]
    public void MagnetSpacing_AppliedOnlyWithSameMagnetCount()
    {
        BikeSensorProcessor.SessionCalibration.MagnetSpacing = new[] { 0.9f, 1.1f, 1.0f };
        int min = 0, center = 1, max = 2;
        var three = new[] { 1f, 1f, 1f };
        BikeSensorProcessor.SessionCalibration.ApplyTo(ref min, ref center, ref max, three);
        Assert.AreEqual(new[] { 0.9f, 1.1f, 1.0f }, three);

        var six = new[] { 1f, 1f, 1f, 1f, 1f, 1f };
        BikeSensorProcessor.SessionCalibration.ApplyTo(ref min, ref center, ref max, six);
        Assert.AreEqual(new[] { 1f, 1f, 1f, 1f, 1f, 1f }, six);
    }
}
