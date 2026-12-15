// ============================================================
// RiderRoute.cs
// Sigue al ciclista sobre la RED de caminos posibles (CyclistNetwork):
// ciclovias en su sentido, lado derecho del carril donde no hay ciclovia
// y todos los giros de las intersecciones. El ciclista elige su camino;
// esta clase identifica en que tramo va y calcula cada FixedUpdate:
//   - CurrentPath / PathS: tramo actual y metros desde su inicio
//   - DistanceAlongM: metros recorridos sobre la red (odometro) desde el
//     ultimo (re)inicio -> dispara eventos por distancia
//   - LateralOffsetM: desviacion lateral respecto del tramo
//     (+ = derecha, - = izquierda) -> variable dependiente
//
// Seguimiento:
//   1. Sin posicion conocida: busca en toda la red el tramo mas cercano con
//      la direccion de marcha del ciclista.
//   2. Al llegar al final del tramo pasa al sucesor que mejor calza.
//   3. Dentro de una interseccion todos los giros parten del mismo punto: si un
//      giro "hermano" calza mejor que el elegido, se cambia a ese.
//   4. Si queda lejos de la red demasiados ticks, vuelve a buscar (route_resync).
//   5. Ramas a mitad de tramo (E5, subida a la vereda en C2): pasada la distancia
//      de la rama, si el ciclista calza mejor en ella, pasa a ella. Si un sucesor
//      empieza a mitad de tramo (bajada en C3), el odometro sigue continuo.
//   En la busqueda global, un tramo de vereda pesa 2 m mas si el ciclista va por
//   la calzada, y uno de calzada si va por la vereda (estan a 4-5 m).
// ============================================================

using System;
using System.Globalization;
using UnityEngine;

[DefaultExecutionOrder(50)]  // despues de BicycleController (0), antes del logger (100)
public class RiderRoute : MonoBehaviour
{
    // Del menu central (ConfiguracionExperimento, via Experimento.Config): unica fuente de estos valores
    private float offRouteThresholdM => Experimento.Config.metricas.fueraDeRutaM;

    [SerializeField, AutoRef] private CyclistNetwork network;
    [SerializeField, AutoRef] private BicycleController bike;

    [Header("Seguimiento")]
    [Tooltip("Para la busqueda global: un tramo solo es candidato si el ciclista esta a menos de esto (m).")]
    [SerializeField, Advanced] private float acquireMaxLateralM = 6f;
    [Tooltip("Un giro hermano reemplaza al actual si calza al menos esto mejor (m).")]
    [SerializeField, Advanced] private float siblingSwitchMarginM = 0.5f;
    [Tooltip("Ticks seguidos fuera de la red antes de volver a buscar en toda la red.")]
    [SerializeField, Advanced] private int resyncAfterTicks = 45;

    [Header("Debug (solo lectura, visible en Play)")]
    [Tooltip("Tramo actual (solo lectura, en Play).")]
    [SerializeField, ReadOnly] private string debugPath;
    [Tooltip("Metros desde el inicio del tramo actual (m).")]
    [SerializeField, ReadOnly] private float debugPathS;
    [Tooltip("Odometro sobre la red (m).")]
    [SerializeField, ReadOnly] private float debugDistanceM;
    [Tooltip("Desplazamiento lateral respecto del tramo (m, + = derecha).")]
    [SerializeField, ReadOnly] private float debugLateralM;

    // ------------------------------------------------------------
    // Estado publico
    // ------------------------------------------------------------
    /// <summary>Largo total de la red (suma de tramos).</summary>
    public float LengthM { get; private set; }
    public float DistanceAlongM { get; private set; }
    public float LateralOffsetM { get; private set; }
    public Vector3 NearestPointWorld { get; private set; }
    public Vector3 TangentWorld { get; private set; } = Vector3.forward;
    public bool IsOffRoute { get; private set; }
    /// <summary>True al llegar al final de un tramo sin sucesores (salida de la red).</summary>
    public bool HasFinished { get; private set; }
    public bool HasFix { get; private set; }
    public CyclistPath CurrentPath { get; private set; }
    public float PathS { get; private set; }
    public CyclistNetwork Network => network;

    /// <summary>Cambio de tramo: (anterior, nuevo, avanzo = true si paso al sucesor por el final del anterior).</summary>
    public event Action<CyclistPath, CyclistPath, bool> PathChanged;

    private CyclistPath previousPath;   // de donde venia (para los giros hermanos)
    private float pathBaseM;            // odometro en S = 0 del tramo actual
    private int offTicks;
    private bool wasOffRoute;

    private void Awake()
    {
        if (network == null) network = FindFirstObjectByType<CyclistNetwork>();
        if (bike == null) bike = GetComponentInParent<BicycleController>();
        if (bike == null) bike = FindFirstObjectByType<BicycleController>();
        if (network == null || bike == null || network.Paths.Count == 0)
        {
            Debug.LogError("[RiderRoute] Falta CyclistNetwork (con tramos generados) o BicycleController.");
            enabled = false;
            return;
        }
        LengthM = network.TotalLengthM;
    }

    private void FixedUpdate()
    {
        Vector3 rider = bike.RiderPosition;

        if (!HasFix)
        {
            Acquire(rider, publishResync: false);
            if (!HasFix) return;
        }

        CurrentPath.Project(rider, out float s, out float lat, out Vector3 nearest, out Vector3 tangent);

        // Avance: pasar al sucesor que mejor calza (puede encadenar tramos cortos)
        int guard = 0;
        while (s >= CurrentPath.LengthM - 0.01f && guard++ < 6)
        {
            if (CurrentPath.Next.Count == 0)
            {
                if (!HasFinished)
                {
                    HasFinished = true;
                    EventBus.Publish("route_finished", "rider", "path=" + CurrentPath.name);
                }
                break;
            }

            CyclistPath best = null;
            float bestScore = float.PositiveInfinity, bs = 0f, bl = 0f;
            Vector3 bn = nearest, bt = tangent;
            foreach (var n in CurrentPath.Next)
            {
                n.Project(rider, out float ns, out float nl, out Vector3 nn, out Vector3 nt);
                float score = Mathf.Abs(nl);
                if (score < bestScore) { bestScore = score; best = n; bs = ns; bl = nl; bn = nn; bt = nt; }
            }

            var prev = CurrentPath;
            pathBaseM += prev.LengthM - EntryS(prev, best);
            previousPath = prev;
            SetPath(best);
            s = bs; lat = bl; nearest = bn; tangent = bt;
            PathChanged?.Invoke(prev, best, true);
        }

        // Giros hermanos: todos parten del final de previousPath
        if (previousPath != null && previousPath.Next.Count > 1)
        {
            foreach (var sib in previousPath.Next)
            {
                if (sib == CurrentPath) continue;
                sib.Project(rider, out float ss, out float sl, out Vector3 sn, out Vector3 st);
                if (ss < sib.LengthM - 0.01f && Mathf.Abs(sl) + siblingSwitchMarginM < Mathf.Abs(lat))
                {
                    var prev = CurrentPath;
                    SetPath(sib);
                    s = ss; lat = sl; nearest = sn; tangent = st;
                    PathChanged?.Invoke(prev, sib, false);
                    break;
                }
            }
        }

        // Ramas a mitad de tramo: si el ciclista calza mejor en la rama, pasa a ella (el odometro sigue continuo)
        foreach (var br in CurrentPath.Branches)
        {
            if (br.path == null || s < br.s) continue;
            br.path.Project(rider, out float rs, out float rl, out Vector3 rn, out Vector3 rt);
            if (rs > 0.01f && rs < br.path.LengthM - 0.01f && Mathf.Abs(rl) + siblingSwitchMarginM < Mathf.Abs(lat))
            {
                var prev = CurrentPath;
                pathBaseM += br.s;
                previousPath = null;
                SetPath(br.path);
                s = rs; lat = rl; nearest = rn; tangent = rt;
                PathChanged?.Invoke(prev, br.path, false);
                break;
            }
        }

        // Fuera de la red demasiado tiempo: volver a buscar
        if (Mathf.Abs(lat) > offRouteThresholdM)
        {
            if (++offTicks >= resyncAfterTicks)
            {
                offTicks = 0;
                Acquire(rider, publishResync: true);
                if (!HasFix) return;
                CurrentPath.Project(rider, out s, out lat, out nearest, out tangent);
            }
        }
        else offTicks = 0;

        PathS = s;
        DistanceAlongM = pathBaseM + s;
        LateralOffsetM = lat;
        NearestPointWorld = nearest;
        TangentWorld = tangent;

        IsOffRoute = Mathf.Abs(LateralOffsetM) > offRouteThresholdM;
        if (IsOffRoute != wasOffRoute)
        {
            EventBus.Publish(IsOffRoute ? "off_route_start" : "off_route_end", "rider", "path=" + CurrentPath.name);
            wasOffRoute = IsOffRoute;
        }

        debugPath = CurrentPath.name;
        debugPathS = PathS;
        debugDistanceM = DistanceAlongM;
        debugLateralM = LateralOffsetM;
    }

    /// <summary>Busca en toda la red el tramo que mejor calza (cercania + direccion de marcha).</summary>
    private void Acquire(Vector3 rider, bool publishResync)
    {
        Vector3 fwd = bike.transform.forward;
        fwd.y = 0f;
        fwd.Normalize();
        bool moving = bike.CurrentSpeedMps > 0.5f;
        bool onSidewalk = CyclistPath.IsOnSidewalkHeight(bike.transform.position);

        CyclistPath best = null;
        float bestScore = float.PositiveInfinity, bestS = 0f;
        foreach (var p in network.Paths)
        {
            p.Project(rider, out float s, out float lat, out _, out Vector3 tangent);
            if (Mathf.Abs(lat) > acquireMaxLateralM) continue;
            // Puntos fuera del tramo (antes del inicio o despues del final) no cuentan
            if ((s <= 0.01f || s >= p.LengthM - 0.01f) && p.LengthM > 0.5f) continue;

            float align = Vector3.Dot(fwd, tangent);
            float score = Mathf.Abs(lat) + (align < 0f ? (moving ? 20f : 2f) : 0f)
                          + (p.PathKind == CyclistPath.Kind.Connector ? 0.5f : 0f)
                          + (p.PathKind != CyclistPath.Kind.Connector && (p.PathKind == CyclistPath.Kind.Sidewalk) != onSidewalk ? 2f : 0f);
            if (score < bestScore) { bestScore = score; best = p; bestS = s; }
        }

        if (best == null)
        {
            HasFix = false;
            return;
        }

        string from = CurrentPath != null ? CurrentPath.name : "";
        SetPath(best);
        previousPath = null;
        pathBaseM = -bestS;   // el odometro parte en 0 en el punto de (re)inicio
        HasFix = true;
        HasFinished = false;

        if (publishResync)
            EventBus.Publish("route_resync", "rider", string.Format(CultureInfo.InvariantCulture,
                "from_path={0};to_path={1};s_m={2:F2}", from, best.name, bestS));
    }

    /// <summary>
    /// Donde entra el sucesor: 0 si empieza donde termina 'from' (lo normal); si empieza antes (union a mitad de
    /// tramo), la distancia sobre el sucesor del final de 'from', para que el odometro no salte.
    /// </summary>
    private static float EntryS(CyclistPath from, CyclistPath to)
    {
        to.Project(from.GetPoint(from.LengthM, out _), out float e, out _, out _, out _);
        return e > JoinMinS ? e : 0f;
    }

    private const float JoinMinS = 0.5f;

    private void SetPath(CyclistPath p)
    {
        CurrentPath = p;
    }

    // ------------------------------------------------------------
    // API para otros sistemas (reinicio tras choque, eventos)
    // ------------------------------------------------------------

    /// <summary>Pose de reaparicion: el punto de partida de la red (CyclistNetwork.startDistanceM).</summary>
    public Vector3 GetRespawnPose(out Vector3 forwardWorld) => network.GetStartPose(out forwardWorld);

    /// <summary>
    /// Olvida la ultima posicion conocida. Llamar despues de teletransportar al
    /// ciclista (reinicio tras choque): el siguiente tick vuelve a buscar en la red.
    /// </summary>
    public void ForceResync()
    {
        HasFix = false;
        HasFinished = false;
        previousPath = null;
        offTicks = 0;
    }

    private void OnDrawGizmos()
    {
        if (!Application.isPlaying || !HasFix || bike == null) return;

        // Linea amarilla: ciclista -> punto mas cercano. Flecha verde: direccion del tramo.
        Gizmos.color = IsOffRoute ? Color.red : Color.yellow;
        Gizmos.DrawLine(bike.RiderPosition, NearestPointWorld);
        Gizmos.DrawWireSphere(NearestPointWorld, 0.15f);
        Gizmos.color = Color.green;
        Gizmos.DrawLine(NearestPointWorld, NearestPointWorld + TangentWorld * 2f);
    }
}
