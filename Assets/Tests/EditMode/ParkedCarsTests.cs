// ============================================================
// ParkedCarsTests.cs
// Autos estacionados variables por repeticion (E4): desvio del camino del
// ciclista alrededor de un grupo y seleccion de grupos activos segun el modo.
// ============================================================

using System.Collections.Generic;
using NUnit.Framework;

public class ParkedCarsTests
{
    [Test]
    public void DetourLateral_FullShiftInsideGroup_LinearTapers_ZeroOutside()
    {
        const float s0 = 50f, s1 = 70f, shift = 2.4f, taper = 8f;
        Assert.That(CyclistPath.DetourLateral(30f, s0, s1, shift, taper), Is.EqualTo(0f));
        Assert.That(CyclistPath.DetourLateral(42f, s0, s1, shift, taper), Is.EqualTo(0f).Within(1e-5f));
        Assert.That(CyclistPath.DetourLateral(46f, s0, s1, shift, taper), Is.EqualTo(-1.2f).Within(1e-5f), "mitad de la entrada");
        Assert.That(CyclistPath.DetourLateral(50f, s0, s1, shift, taper), Is.EqualTo(-2.4f).Within(1e-5f));
        Assert.That(CyclistPath.DetourLateral(60f, s0, s1, shift, taper), Is.EqualTo(-2.4f).Within(1e-5f));
        Assert.That(CyclistPath.DetourLateral(74f, s0, s1, shift, taper), Is.EqualTo(-1.2f).Within(1e-5f), "mitad de la salida");
        Assert.That(CyclistPath.DetourLateral(78f, s0, s1, shift, taper), Is.EqualTo(0f).Within(1e-5f));
        Assert.That(CyclistPath.DetourLateral(60f, s0, s1, -1f, taper), Is.EqualTo(0f), "un desvio negativo no lleva el camino a la vereda");
    }

    private static readonly List<(string id, bool onBermaRoute)> Groups = new List<(string, bool)>
    {
        ("PG_01", false), ("PG_02", true), ("PG_03", true), ("PG_04", false), ("PG_05", true),
    };

    private static HashSet<string> Sel(ParkedCarsController.Mode mode, string[] listed = null, float fraction = 0.5f,
                                       bool onlyBerma = true, int seed = 1) =>
        ParkedCarsController.Select(Groups, mode, listed ?? new string[0], fraction, onlyBerma, TrafficManager.CreateRng(seed, ParkedCarsController.RngOffset));

    [Test]
    public void Select_AllAndNone()
    {
        Assert.That(Sel(ParkedCarsController.Mode.All), Is.EquivalentTo(new[] { "PG_01", "PG_02", "PG_03", "PG_04", "PG_05" }));
        Assert.That(Sel(ParkedCarsController.Mode.None), Is.Empty);
    }

    [Test]
    public void Select_List_OnlyDecidesBermaRouteGroups_UnlessDisabled()
    {
        var listed = new[] { "PG_03", "PG_04" };
        Assert.That(Sel(ParkedCarsController.Mode.List, listed), Is.EquivalentTo(new[] { "PG_01", "PG_03", "PG_04" }),
                    "fuera de la ruta de berma quedan todos");
        Assert.That(Sel(ParkedCarsController.Mode.List, listed, onlyBerma: false), Is.EquivalentTo(listed));
    }

    [Test]
    public void Select_Fraction_DeterministicPerSeed_AndExtremes()
    {
        Assert.That(Sel(ParkedCarsController.Mode.Fraction, seed: 7), Is.EquivalentTo(Sel(ParkedCarsController.Mode.Fraction, seed: 7)));
        Assert.That(Sel(ParkedCarsController.Mode.Fraction, fraction: 0f), Is.EquivalentTo(new[] { "PG_01", "PG_04" }));
        Assert.That(Sel(ParkedCarsController.Mode.Fraction, fraction: 1f), Has.Count.EqualTo(5));

        // Con muchas semillas la fraccion de grupos de la ruta activos se acerca a 'fraction'
        int on = 0, n = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var a = Sel(ParkedCarsController.Mode.Fraction, fraction: 0.3f, seed: seed);
            foreach (var id in new[] { "PG_02", "PG_03", "PG_05" }) { n++; if (a.Contains(id)) on++; }
        }
        Assert.That(on / (float)n, Is.EqualTo(0.3f).Within(0.05f));
    }
}
