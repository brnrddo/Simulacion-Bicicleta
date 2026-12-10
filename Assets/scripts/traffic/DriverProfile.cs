// ============================================================
// DriverProfile.cs
// Distribucion de parametros IDM de la poblacion de conductores.
// Cada auto que aparece sortea sus propios parametros (con la semilla
// del experimento), asi el trafico es heterogeneo pero reproducible.
// Crear con: Create > SimBici > Driver Profile.
//
// Valores por defecto: punto de partida para trafico urbano, a
// calibrar en piloto. Reportar los valores usados en el paper.
// ============================================================

using UnityEngine;

[CreateAssetMenu(fileName = "DriverProfile", menuName = "SimBici/Driver Profile")]
public class DriverProfile : ScriptableObject
{
    [Header("Velocidad deseada = limite del carril x factor")]
    [Tooltip("1.0 = conduce exactamente al limite. 1.05 = 5% sobre el limite en promedio.")]
    public float speedFactorMean = 1.0f;
    [Tooltip("Desviacion estandar del factor de velocidad.")]
    [Advanced] public float speedFactorSd = 0.08f;
    [Tooltip("Factor minimo y maximo: el sorteo se recorta a este rango.")]
    [Advanced] public Vector2 speedFactorRange = new Vector2(0.8f, 1.2f);

    [Header("T: tiempo de separacion (s)")]
    [Tooltip("1.0 s: trafico urbano (Treiber y Kesting 2013). Con a = 1.5 m/s2 la cola de un semaforo sale cada ~1.95 s " +
             "(~1 850 veh/h), cerca de los 1 900 veh/h por carril del HCM. Hasta el 2026-11-25 era 1.3 s (~2.25 s por auto).")]
    public float timeHeadwayMean = 1.0f;
    [Tooltip("Desviacion estandar de T (s).")]
    [Advanced] public float timeHeadwaySd = 0.2f;
    [Tooltip("T minimo y maximo (s).")]
    [Advanced] public Vector2 timeHeadwayRange = new Vector2(0.7f, 1.6f);

    [Header("s0: distancia minima detenido (m)")]
    [Tooltip("Media de s0 (m).")]
    public float minGapMean = 2.0f;
    [Tooltip("Desviacion estandar de s0 (m).")]
    [Advanced] public float minGapSd = 0.3f;
    [Tooltip("s0 minimo y maximo (m).")]
    [Advanced] public Vector2 minGapRange = new Vector2(1.2f, 3.0f);

    [Header("a: aceleracion maxima (m/s2)")]
    [Tooltip("Media de a (m/s2).")]
    public float maxAccelMean = 1.5f;
    [Tooltip("Desviacion estandar de a (m/s2).")]
    [Advanced] public float maxAccelSd = 0.2f;
    [Tooltip("a minimo y maximo (m/s2).")]
    [Advanced] public Vector2 maxAccelRange = new Vector2(0.9f, 2.2f);

    [Header("b: desaceleracion comoda (m/s2)")]
    [Tooltip("Media de b (m/s2).")]
    public float comfortDecelMean = 2.0f;
    [Tooltip("Desviacion estandar de b (m/s2).")]
    [Advanced] public float comfortDecelSd = 0.3f;
    [Tooltip("b minimo y maximo (m/s2).")]
    [Advanced] public Vector2 comfortDecelRange = new Vector2(1.3f, 3.0f);

    [Header("delta: exponente")]
    [Tooltip("Exponente delta del IDM (4 es el valor usual).")]
    [Advanced] public float exponent = 4f;

    [Header("Brecha critica (s): aceptacion de brecha en giros y accesos con PARE")]
    [Tooltip("Giro a la izquierda permisivo desde la via con prioridad. Punto de partida del plan: 4.5 s.")]
    public float criticalGapMean = 4.5f;
    [Tooltip("Desviacion estandar de la brecha critica (s).")]
    [Advanced] public float criticalGapSd = 0.6f;
    [Tooltip("Brecha critica minima y maxima (s).")]
    [Advanced] public Vector2 criticalGapRange = new Vector2(3.0f, 7.0f);
    [Tooltip("Se suma al salir desde un acceso con PARE/CEDA. Referencia aproximada: el HCM da ~4 s para " +
             "el giro a la izquierda desde la via principal y ~6-7 s para maniobras desde la secundaria " +
             "(TODO: verificar valores y edicion antes de reportar).")]
    public float minorStreetExtraGapS = 2.0f;

    /// <summary>
    /// Sortea un conductor. desiredSpeedMps queda en 0: la velocidad deseada real
    /// depende del limite de cada carril (ver TrafficVehicle.SpeedFactor).
    /// </summary>
    public IdmParams Sample(System.Random rng, out float speedFactor)
    {
        speedFactor = Truncated(rng, speedFactorMean, speedFactorSd, speedFactorRange);
        return new IdmParams
        {
            desiredSpeedMps = 0f,
            timeHeadwayS = Truncated(rng, timeHeadwayMean, timeHeadwaySd, timeHeadwayRange),
            minGapM = Truncated(rng, minGapMean, minGapSd, minGapRange),
            maxAccelMps2 = Truncated(rng, maxAccelMean, maxAccelSd, maxAccelRange),
            comfortDecelMps2 = Truncated(rng, comfortDecelMean, comfortDecelSd, comfortDecelRange),
            exponent = exponent,
        };
    }

    [Header("Adelantamiento al ciclista: tiempo siguiendolo antes de adelantar, t_follow (s)")]
    [Tooltip("Solo aplica si el ciclista va dentro de la trayectoria del auto. Punto de partida; calibrar en piloto.")]
    public float followBeforeOvertakeMean = 2.0f;
    [Tooltip("Desviacion estandar de t_follow (s).")]
    [Advanced] public float followBeforeOvertakeSd = 1.0f;
    [Tooltip("t_follow minimo y maximo (s).")]
    [Advanced] public Vector2 followBeforeOvertakeRange = new Vector2(0.5f, 6.0f);

    /// <summary>Sortea t_follow del conductor (despues de SampleCriticalGap, con el mismo RNG).</summary>
    public float SampleFollowBeforeOvertake(System.Random rng) =>
        Truncated(rng, followBeforeOvertakeMean, followBeforeOvertakeSd, followBeforeOvertakeRange);

    /// <summary>Sortea la brecha critica del conductor (se llama despues de Sample, con el mismo RNG).</summary>
    public float SampleCriticalGap(System.Random rng) => Truncated(rng, criticalGapMean, criticalGapSd, criticalGapRange);

    /// <summary>Normal truncada (se recorta al rango).</summary>
    private static float Truncated(System.Random rng, float mean, float sd, Vector2 range)
    {
        return Mathf.Clamp(mean + sd * StandardNormal(rng), range.x, range.y);
    }

    /// <summary>Box-Muller con System.Random (reproducible con semilla, a diferencia de UnityEngine.Random compartido).</summary>
    public static float StandardNormal(System.Random rng)
    {
        double u1 = 1.0 - rng.NextDouble();  // (0,1]: evita log(0)
        double u2 = rng.NextDouble();
        return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2));
    }
}
