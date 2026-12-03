// ============================================================
// TrialTests.cs
// Repeticiones (E7): tipo de camino de cada tramo de la red y clasificacion
// del camino realmente tomado.
// ============================================================

using NUnit.Framework;
using UnityEngine;

public class TrialTests
{
    [Test]
    public void Classify_DominantRoute_Mixed_AndNone()
    {
        Assert.That(TrialManager.Classify(250f, 10f, 5f, 0.8f), Is.EqualTo("vereda"));
        Assert.That(TrialManager.Classify(0f, 300f, 20f, 0.8f), Is.EqualTo("berma"));
        Assert.That(TrialManager.Classify(0f, 0f, 400f, 0.8f), Is.EqualTo("ciclovia"));
        Assert.That(TrialManager.Classify(150f, 150f, 0f, 0.8f), Is.EqualTo("mixto"));
        Assert.That(TrialManager.Classify(2f, 3f, 1f, 0.8f), Is.EqualTo("ninguno"), "casi sin recorrer");
    }

    [Test]
    public void RouteKind_ByPathName()
    {
        string Kind(string name)
        {
            var go = new GameObject(name);
            try { return TrialManager.RouteKind(go.AddComponent<CyclistPath>()); }
            finally { Object.DestroyImmediate(go); }
        }
        Assert.That(Kind("Side_Vereda_Sur"), Is.EqualTo("vereda"));
        Assert.That(Kind("Bike_Lane_Main2_01"), Is.EqualTo("berma"));
        Assert.That(Kind("Bike_Lane_Main_02"), Is.EqualTo("ciclovia"));
        Assert.That(Kind("Bike_Lane_North_01"), Is.EqualTo(""), "tramo comun (entrada)");
        Assert.That(Kind("Bike_I_NC_E_Conn_Right_N"), Is.EqualTo(""), "giro comun");
    }
}
