// ============================================================
// NpcCyclistTests.cs
// Ciclistas NPC de la ciclovia (E6): fila en un circuito sintetico sin
// solapes, peloton detras de uno lento, determinismo, posiciones iniciales
// e integracion sin velocidades negativas.
// ============================================================

using System.Collections.Generic;
using NUnit.Framework;

public class NpcCyclistTests
{
    private const float Loop = 300f, Dt = 1f / 90f;

    private static (float[] s, float[] v, IdmParams[] p) Ring(int seed, int n, float slowSpeed = float.NaN)
    {
        var rng = TrafficManager.CreateRng(seed, CyclistManager.RngOffset);
        var pos = NpcCyclistModel.InitialPositions(n, Loop, float.NaN, 25f, NpcCyclistModel.LengthM + 3f, rng);
        var s = pos.ToArray();
        var v = new float[n];
        var p = new IdmParams[n];
        for (int i = 0; i < n; i++)
        {
            float v0 = i == 0 && !float.IsNaN(slowSpeed) ? slowSpeed : NpcCyclistModel.SampleDesiredSpeed(rng);
            p[i] = NpcCyclistModel.DefaultParams(v0);
            v[i] = v0;
        }
        return (s, v, p);
    }

    [Test]
    public void WrapAhead_MeasuresForwardAcrossTheStart()
    {
        Assert.That(NpcCyclistModel.WrapAhead(10f, 30f, Loop), Is.EqualTo(20f).Within(1e-4f));
        Assert.That(NpcCyclistModel.WrapAhead(290f, 5f, Loop), Is.EqualTo(15f).Within(1e-4f));
        Assert.That(NpcCyclistModel.WrapAhead(30f, 10f, Loop), Is.EqualTo(280f).Within(1e-4f));
    }

    [Test]
    public void Ring_NoOverlapsAfterTenMinutes()
    {
        var (s, v, p) = Ring(1, 15);
        float minGap = float.PositiveInfinity;
        for (int t = 0; t < 600 * 90; t++)
        {
            NpcCyclistModel.StepRing(s, v, p, Loop, Dt);
            var sorted = (float[])s.Clone();
            System.Array.Sort(sorted);
            for (int i = 0; i < sorted.Length; i++)
            {
                float gap = NpcCyclistModel.WrapAhead(sorted[i], sorted[(i + 1) % sorted.Length], Loop) - NpcCyclistModel.LengthM;
                if (gap < minGap) minGap = gap;
            }
            foreach (var x in v) Assert.That(x, Is.GreaterThanOrEqualTo(0f));
        }
        Assert.That(minGap, Is.GreaterThan(0.3f), "nadie se monta sobre el de adelante");
    }

    [Test]
    public void Ring_PlatoonFormsBehindSlowRider()
    {
        var (s, v, p) = Ring(2, 10, slowSpeed: 2.5f);
        for (int t = 0; t < 600 * 90; t++) NpcCyclistModel.StepRing(s, v, p, Loop, Dt);
        // Todos terminan a la velocidad del lento (no se adelantan)
        for (int i = 0; i < v.Length; i++) Assert.That(v[i], Is.EqualTo(2.5f).Within(0.15f), $"ciclista {i}");
    }

    [Test]
    public void Ring_IsDeterministicPerSeed()
    {
        var a = Ring(7, 12); var b = Ring(7, 12);
        for (int t = 0; t < 60 * 90; t++) { NpcCyclistModel.StepRing(a.s, a.v, a.p, Loop, Dt); NpcCyclistModel.StepRing(b.s, b.v, b.p, Loop, Dt); }
        Assert.That(a.s, Is.EqualTo(b.s));
        Assert.That(a.v, Is.EqualTo(b.v));
    }

    [Test]
    public void InitialPositions_AwayFromRiderAndSpaced()
    {
        var rng = TrafficManager.CreateRng(3, CyclistManager.RngOffset);
        List<float> pos = NpcCyclistModel.InitialPositions(16, 825f, 100f, 25f, 4.8f, rng);
        Assert.That(pos.Count, Is.EqualTo(16));
        for (int i = 0; i < pos.Count; i++)
        {
            float toRider = System.Math.Min(NpcCyclistModel.WrapAhead(pos[i], 100f, 825f), NpcCyclistModel.WrapAhead(100f, pos[i], 825f));
            Assert.That(toRider, Is.GreaterThanOrEqualTo(25f));
            Assert.That(NpcCyclistModel.WrapAhead(pos[i], pos[(i + 1) % pos.Count], 825f), Is.GreaterThanOrEqualTo(4.8f));
        }
    }

    [Test]
    public void Integrate_StopsWithoutGoingBackwards()
    {
        float s = 0f, v = 1f;
        NpcCyclistModel.Integrate(ref s, ref v, -9f, 0.5f);
        Assert.That(v, Is.EqualTo(0f));
        Assert.That(s, Is.EqualTo(1f / 18f).Within(1e-4f));
    }

    [Test]
    public void DesiredSpeed_WithinRange()
    {
        var rng = TrafficManager.CreateRng(5, CyclistManager.RngOffset);
        for (int i = 0; i < 1000; i++)
        {
            float x = NpcCyclistModel.SampleDesiredSpeed(rng);
            Assert.That(x, Is.InRange(NpcCyclistModel.SpeedMin, NpcCyclistModel.SpeedMax));
        }
    }
}
