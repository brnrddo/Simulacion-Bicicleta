// ============================================================
// NpcCyclistModel.cs
// Matematica pura de los ciclistas NPC (E6 del plan de rutas), testeable en
// EditMode. Los NPC circulan en fila por un circuito cerrado (la ciclovia
// exterior del anillo) con el IDM y parametros de bicicleta:
//   velocidad deseada N(4.5, 0.9) m/s recortada a [2.5, 7]; T = 1.0 s,
//   s0 = 0.8 m, a = 1.0 m/s2, b = 2.0 m/s2; largo 1.8 m  [VERIFICAR]
// No se adelantan entre ellos: detras de uno lento se forma un peloton.
// Posiciones s en [0, L) sobre el circuito; la distancia hacia adelante se
// mide con vuelta (WrapAhead).
// ============================================================

using System.Collections.Generic;
using UnityEngine;

public static class NpcCyclistModel
{
    public const float SpeedMean = 4.5f;
    public const float SpeedSd = 0.9f;
    public const float SpeedMin = 2.5f;
    public const float SpeedMax = 7f;
    public const float LengthM = 1.8f;

    public static IdmParams DefaultParams(float desiredSpeedMps) => new IdmParams
    {
        desiredSpeedMps = desiredSpeedMps,
        timeHeadwayS = 1.0f,
        minGapM = 0.8f,
        maxAccelMps2 = 1.0f,
        comfortDecelMps2 = 2.0f,
        exponent = 4f,
    };

    public static float SampleDesiredSpeed(System.Random rng, float mean = SpeedMean, float sd = SpeedSd,
                                           float min = SpeedMin, float max = SpeedMax)
        => Mathf.Clamp(mean + sd * DriverProfile.StandardNormal(rng), min, max);

    /// <summary>Distancia hacia adelante de 'from' a 'to' en un circuito de largo L, en [0, L).</summary>
    public static float WrapAhead(float from, float to, float loopM)
    {
        float d = (to - from) % loopM;
        return d < 0f ? d + loopM : d;
    }

    /// <summary>Paso balistico: s y v con aceleracion constante en dt, sin velocidades negativas.</summary>
    public static void Integrate(ref float s, ref float v, float accel, float dt)
    {
        float vNew = v + accel * dt;
        if (vNew < 0f)
        {
            // se detiene dentro del paso
            float tStop = accel < 0f ? -v / accel : 0f;
            s += v * tStop * 0.5f;
            v = 0f;
            return;
        }
        s += (v + vNew) * 0.5f * dt;
        v = vNew;
    }

    /// <summary>
    /// Un paso de una fila de ciclistas en un circuito sin otros obstaculos (tests y referencia):
    /// cada uno sigue al de adelante con el IDM; primero todas las aceleraciones, despues se integra.
    /// </summary>
    public static void StepRing(float[] s, float[] v, IdmParams[] p, float loopM, float dt)
    {
        int n = s.Length;
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        System.Array.Sort(order, (a, b) => s[a].CompareTo(s[b]));
        var acc = new float[n];
        for (int k = 0; k < n; k++)
        {
            int i = order[k];
            if (n == 1) { acc[i] = IntelligentDriverModel.Acceleration(p[i], v[i], float.PositiveInfinity, 0f); continue; }
            int j = order[(k + 1) % n];
            float gap = WrapAhead(s[i], s[j], loopM) - LengthM;
            acc[i] = IntelligentDriverModel.Acceleration(p[i], v[i], gap, v[i] - v[j]);
        }
        for (int i = 0; i < n; i++)
        {
            Integrate(ref s[i], ref v[i], acc[i], dt);
            s[i] %= loopM;
        }
    }

    /// <summary>
    /// Posiciones iniciales: al azar y uniformes en el circuito, a mas de minFromRiderM (por el circuito) del
    /// participante (riderS = NaN si no esta en el circuito) y a mas de minSpacingM entre si. Si no caben al azar,
    /// completa con posiciones repartidas. Ordenadas.
    /// </summary>
    public static List<float> InitialPositions(int count, float loopM, float riderS, float minFromRiderM, float minSpacingM,
                                               System.Random rng)
    {
        var result = new List<float>();
        bool Free(float x)
        {
            if (!float.IsNaN(riderS) && Mathf.Min(WrapAhead(x, riderS, loopM), WrapAhead(riderS, x, loopM)) < minFromRiderM) return false;
            foreach (var y in result)
                if (Mathf.Min(WrapAhead(x, y, loopM), WrapAhead(y, x, loopM)) < minSpacingM) return false;
            return true;
        }
        int guard = 0;
        while (result.Count < count && guard++ < count * 200)
        {
            float x = (float)rng.NextDouble() * loopM;
            if (Free(x)) result.Add(x);
        }
        // Respaldo: repartidos (puede quedar alguno cerca del participante si son demasiados)
        for (int k = 0; result.Count < count && k < count * 4; k++)
        {
            float x = (k + 0.5f) * loopM / (count * 4);
            if (Free(x) || k >= count * 4 - (count - result.Count)) result.Add(x);
        }
        result.Sort();
        return result;
    }
}
