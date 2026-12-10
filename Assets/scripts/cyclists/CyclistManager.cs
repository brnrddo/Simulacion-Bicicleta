// ============================================================
// CyclistManager.cs
// Ciclistas NPC en la ciclovia exterior del anillo (E6 del plan de rutas).
// Circulan siempre, sin aparecer ni desaparecer, en fila por el circuito
// cerrado de tramos de ciclovia (desde 'loopStartPath', siguiendo el sucesor
// que sigue derecho) con el IDM de NpcCyclistModel. No se adelantan entre
// ellos ni adelantan al participante (Bernardo, 2026-12-03): detras de uno
// lento se forma un peloton. Cada FixedUpdate, en dos fases (todas las
// aceleraciones y despues la integracion), cada NPC ve el obstaculo mas
// cercano adelante:
//   - el NPC de adelante;
//   - el participante, si va por la ciclovia (a menos de 1.2 m del eje) y
//     adelante; si esta al lado y dentro de la ciclovia, frena;
//   - la linea de detencion de ciclistas en rojo (o amarillo si alcanza a
//     detenerse comodamente);
//   - un peaton sobre la calzada de un paso, a menos de 1.5 m del cruce;
//   - un auto ocupando el punto donde un giro cruza la ciclovia.
// Los autos que giran les ceden el paso (BikeConflictZone), y los peatones los
// esquivan como al participante.
// Cantidad = npcPer100m x largo del circuito / 100, configurable por
// repeticion. Posiciones iniciales al azar, a mas de 25 m del participante;
// velocidades deseadas N(4.5, 0.9) m/s en [2.5, 7]; todo con
// TrafficManager.CreateRng(seed, 8000).
// Registro: cyclist_npc_pass (el participante adelanta a un NPC) y
// cyclist_npc_follow (el participante va detras de un NPC), y en _meta.txt.
// ============================================================

using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

[DefaultExecutionOrder(25)]  // despues del trafico (20) y los peatones (15), antes de RiderRoute (50)
public class CyclistManager : MonoBehaviour
{
    // Del menu central (ConfiguracionExperimento, via Experimento.Config): unica fuente de estos valores
    private float npcPer100m { get => Experimento.Config.ciclistasNpc.porCada100m; set => Experimento.Config.ciclistasNpc.porCada100m = value; }

    public const int RngOffset = 8000;

    // Cantidad: en el menu y en el archivo del participante (ciclistas_por_100m)
    [Header("Circuito")]
    [Tooltip("Tramo de la red del ciclista donde empieza el circuito de la ciclovia exterior.")]
    [SerializeField, ReadOnly] private string loopStartPath = "Bike_Lane_Main_01";
    [Tooltip("Separacion de las muestras del circuito (m).")]
    [SerializeField, Advanced] private float sampleSpacingM = 0.5f;

    [Header("Modelo (NpcCyclistModel) [VERIFICAR]")]
    [Tooltip("Velocidad deseada media de los ciclistas NPC (m/s).")]
    [SerializeField, Advanced] private float speedMeanMps = NpcCyclistModel.SpeedMean;
    [Tooltip("Desviacion estandar de la velocidad deseada (m/s).")]
    [SerializeField, Advanced] private float speedSdMps = NpcCyclistModel.SpeedSd;
    [Tooltip("Velocidad deseada minima y maxima (m/s): el sorteo se recorta a este rango.")]
    [SerializeField, Advanced] private Vector2 speedRangeMps = new Vector2(NpcCyclistModel.SpeedMin, NpcCyclistModel.SpeedMax);
    [Tooltip("IDM: tiempo de separacion con el de adelante (s).")]
    [SerializeField, Advanced] private float timeHeadwayS = 1.0f;
    [Tooltip("IDM: distancia minima detenido (m).")]
    [SerializeField, Advanced] private float minGapM = 0.8f;
    [Tooltip("IDM: aceleracion maxima (m/s2).")]
    [SerializeField, Advanced] private float maxAccelMps2 = 1.0f;
    [Tooltip("IDM: desaceleracion comoda (m/s2).")]
    [SerializeField, Advanced] private float comfortDecelMps2 = 2.0f;

    [Header("Participante y entorno")]
    [Tooltip("Al empezar, ningun NPC aparece a menos de esto del participante (m, por la ciclovia).")]
    [SerializeField, Advanced] private float minSpawnFromRiderM = 25f;
    [Tooltip("El participante esta en la ciclovia si va a menos de esto del eje (m).")]
    [SerializeField, Advanced] private float riderInLaneM = 1.2f;
    [Tooltip("Largo del participante para el que lo sigue (m).")]
    [SerializeField, Advanced] private float riderLengthM = 1.8f;
    [Tooltip("Distancia a la que un NPC se detiene ante un peaton en su camino (m).")]
    [SerializeField, Advanced] private float pedestrianClearM = 1.5f;
    [Tooltip("Distancia a la que un NPC se detiene ante un auto en el cruce (m).")]
    [SerializeField, Advanced] private float carClearM = 1.5f;

    [Header("Avatares (los arma SimBici > Build NPC Cyclists)")]
    [SerializeField, ReadOnly] private List<NpcCyclist> prefabs = new List<NpcCyclist>();

    public static CyclistManager Instance { get; private set; }
    public IReadOnlyList<NpcCyclist> Agents => agents;
    public float NpcPer100m { get => npcPer100m; set => npcPer100m = Mathf.Max(0f, value); }
    public float LoopLengthM => loopM;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly List<NpcCyclist> agents = new List<NpcCyclist>();

    // Circuito muestreado
    private readonly List<Vector3> pts = new List<Vector3>();
    private readonly List<float> cum = new List<float>();
    private readonly List<CyclistPath> loopPaths = new List<CyclistPath>();
    private readonly List<float> pathOffset = new List<float>();
    private float loopM;

    private struct Line { public float s; public StopLine line; }
    private struct CrossPoint { public float s; public Crosswalk cw; public Vector3 p; }
    private struct CarPoint { public float s; public TrafficLane lane; public float sCar; }
    private readonly List<Line> lines = new List<Line>();
    private readonly List<CrossPoint> crossings = new List<CrossPoint>();
    private readonly List<CarPoint> carPoints = new List<CarPoint>();

    private BicycleController bike;
    private RiderRoute route;
    private float[] acc = new float[0];
    private readonly List<NpcCyclist> order = new List<NpcCyclist>();

    // Participante en el circuito
    private bool riderOnLoop;
    private float riderS, riderLat;
    // Registro: adelantamientos y seguimiento
    private readonly Dictionary<int, float> relPrev = new Dictionary<int, float>();
    private readonly Dictionary<int, float> passMinLat = new Dictionary<int, float>();
    private int followId = -1;
    private double followStart;
    private float followMinGap, followSpeedSum;
    private int followTicks;

    private void Awake()
    {
        if (Instance != null && Instance != this) { enabled = false; return; }
        Instance = this;
        ExperimentLogger.RegisterMeta("npc_cyclists_per_100m", npcPer100m.ToString("0.###", Inv));
        ExperimentLogger.RegisterMeta("npc_cyclists_params", string.Format(Inv,
            "v0=N({0:F2},{1:F2}) in [{2:F1},{3:F1}];T={4:F2};s0={5:F2};a={6:F2};b={7:F2};len={8:F2}",
            speedMeanMps, speedSdMps, speedRangeMps.x, speedRangeMps.y, timeHeadwayS, minGapM, maxAccelMps2, comfortDecelMps2,
            NpcCyclistModel.LengthM));
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    private void Start()
    {
        bike = FindFirstObjectByType<BicycleController>();
        route = FindFirstObjectByType<RiderRoute>();
        var network = route != null ? route.Network : FindFirstObjectByType<CyclistNetwork>();
        if (network == null || !BuildLoop(network) || prefabs.Count == 0)
        {
            Debug.LogWarning("[CyclistManager] Falta la red del ciclista, el circuito de la ciclovia o los prefabs: sin ciclistas NPC.");
            enabled = false;
            return;
        }
        FindStopsAndCrossings();

        var tm = TrafficManager.Instance;
        var rng = TrafficManager.CreateRng(tm != null ? tm.MasterSeed : 12345, RngOffset);
        int count = Mathf.RoundToInt(npcPer100m * loopM / 100f);
        UpdateRider();
        var positions = NpcCyclistModel.InitialPositions(count, loopM, riderOnLoop ? riderS : float.NaN, minSpawnFromRiderM,
                                                         NpcCyclistModel.LengthM + 3f, rng);
        for (int i = 0; i < positions.Count; i++)
        {
            var pf = prefabs[rng.Next(prefabs.Count)];
            var a = Instantiate(pf, transform);
            a.name = $"CiclistaNPC_{i + 1:D2}";
            a.Id = i + 1;
            float v0 = NpcCyclistModel.SampleDesiredSpeed(rng, speedMeanMps, speedSdMps, speedRangeMps.x, speedRangeMps.y);
            var p = NpcCyclistModel.DefaultParams(v0);
            p.timeHeadwayS = timeHeadwayS; p.minGapM = minGapM; p.maxAccelMps2 = maxAccelMps2; p.comfortDecelMps2 = comfortDecelMps2;
            a.Params = p;
            a.S = positions[i];
            a.Speed = v0;
            PlaceAgent(a, true);
            agents.Add(a);
        }
        acc = new float[agents.Count];

        // Los NPC no chocan entre si ni con el trafico por fisica (todo es cinematico); el participante si los detecta
        EventBus.Publish("cyclists_start", "cyclists", string.Format(Inv, "count={0};per_100m={1:F2};loop_m={2:F0};lines={3};crossings={4};car_points={5}",
            agents.Count, npcPer100m, loopM, lines.Count, crossings.Count, carPoints.Count));
        foreach (var a in agents)
            ExperimentLogger.RegisterMeta($"npc_cyclist_{a.Id:D2}", string.Format(Inv, "v0={0:F2};s0_m={1:F1}", a.Params.desiredSpeedMps, a.S));
    }

    // ------------------------------------------------------------
    // Circuito
    // ------------------------------------------------------------
    private bool BuildLoop(CyclistNetwork network)
    {
        CyclistPath start = null;
        foreach (var p in network.Paths) if (p.name == loopStartPath) { start = p; break; }
        if (start == null) return false;
        var cur = start;
        int guard = 0;
        while (guard++ < 100)
        {
            loopPaths.Add(cur);
            CyclistPath best = null;
            float bestDot = -2f;
            cur.GetPoint(cur.LengthM, out Vector3 endDir);
            foreach (var n in cur.Next)
            {
                if (n.PathKind != CyclistPath.Kind.BikeLane && n.PathKind != CyclistPath.Kind.Connector) continue;
                n.GetPoint(Mathf.Min(2f, n.LengthM), out Vector3 d);
                float dot = Vector3.Dot(endDir, d);
                if (dot > bestDot) { bestDot = dot; best = n; }
            }
            if (best == null) return false;
            if (best == start) break;
            if (loopPaths.Contains(best)) return false;
            cur = best;
        }
        float offset = 0f;
        foreach (var p in loopPaths)
        {
            pathOffset.Add(offset);
            int n = Mathf.Max(1, Mathf.CeilToInt(p.LengthM / sampleSpacingM));
            for (int i = 0; i < n; i++)
            {
                float s = p.LengthM * i / n;
                pts.Add(p.GetPoint(s, out _));
                cum.Add(offset + s);
            }
            offset += p.LengthM;
        }
        loopM = offset;
        pts.Add(pts[0]);
        cum.Add(loopM);
        return loopM > 10f;
    }

    private Vector3 PointAt(float s, out Vector3 fwd)
    {
        s = Mathf.Repeat(s, loopM);
        int i = cum.BinarySearch(s);
        if (i < 0) i = ~i;
        i = Mathf.Clamp(i, 1, pts.Count - 1);
        fwd = pts[i] - pts[i - 1]; fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
        return Vector3.Lerp(pts[i - 1], pts[i], Mathf.InverseLerp(cum[i - 1], cum[i], s));
    }

    /// <summary>Proyeccion de un punto sobre el circuito (busqueda completa sobre las muestras): s y lateral (+ = derecha).</summary>
    private void Project(Vector3 p, out float s, out float lateral)
    {
        float best = float.PositiveInfinity;
        int bi = 1;
        for (int i = 1; i < pts.Count; i += 4)
        {
            Vector3 d = p - pts[i]; d.y = 0f;
            float m = d.sqrMagnitude;
            if (m < best) { best = m; bi = i; }
        }
        best = float.PositiveInfinity;
        float bestS = 0f, bestLat = 0f;
        for (int i = Mathf.Max(1, bi - 6); i <= Mathf.Min(pts.Count - 1, bi + 6); i++)
        {
            Vector3 a = pts[i - 1], b = pts[i], ab = b - a; ab.y = 0f;
            float len2 = Mathf.Max(ab.sqrMagnitude, 1e-6f);
            Vector3 ap = p - a; ap.y = 0f;
            float t = Mathf.Clamp01(Vector3.Dot(ap, ab) / len2);
            Vector3 q = a + ab * t; Vector3 d = p - q; d.y = 0f;
            float m = d.sqrMagnitude;
            if (m < best)
            {
                best = m;
                bestS = Mathf.Lerp(cum[i - 1], cum[i], t);
                bestLat = Vector3.Dot(d, Vector3.Cross(Vector3.up, ab.normalized));
            }
        }
        s = bestS;
        lateral = bestLat;
    }

    private void FindStopsAndCrossings()
    {
        for (int k = 0; k < loopPaths.Count; k++)
        {
            var sl = loopPaths[k].GetComponent<StopLine>();
            if (sl != null && sl.IsCyclistApproach && sl.Controller != null && sl.Crosswalk == null)
                lines.Add(new Line { s = pathOffset[k] + loopPaths[k].LengthM, line = sl });
        }
        // Pasos peatonales que cruzan el circuito: interseccion en planta del eje del paso con el circuito
        foreach (var cw in FindObjectsByType<Crosswalk>(FindObjectsSortMode.None))
        {
            Vector2 a = new Vector2(cw.EndA.x, cw.EndA.z), b = new Vector2(cw.EndB.x, cw.EndB.z);
            for (int i = 1; i < pts.Count; i++)
            {
                Vector2 c = new Vector2(pts[i - 1].x, pts[i - 1].z), d = new Vector2(pts[i].x, pts[i].z);
                if (SegmentIntersect(a, b, c, d, out float t))
                {
                    crossings.Add(new CrossPoint { s = Mathf.Lerp(cum[i - 1], cum[i], t), cw = cw, p = Vector3.Lerp(pts[i - 1], pts[i], t) });
                    break;
                }
            }
        }
        // Puntos donde un giro de autos cruza la ciclovia
        foreach (var zone in FindObjectsByType<BikeConflictZone>(FindObjectsSortMode.None))
        {
            var lane = zone.GetComponent<TrafficLane>();
            if (lane == null) continue;
            foreach (var e in zone.Entries)
            {
                int k = loopPaths.IndexOf(e.bikePath);
                if (k >= 0) carPoints.Add(new CarPoint { s = pathOffset[k] + e.sBike, lane = lane, sCar = e.sCar });
            }
        }
    }

    private static bool SegmentIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out float tCd)
    {
        tCd = 0f;
        Vector2 r = b - a, q = d - c;
        float den = r.x * q.y - r.y * q.x;
        if (Mathf.Abs(den) < 1e-6f) return false;
        Vector2 ac = c - a;
        float tAb = (ac.x * q.y - ac.y * q.x) / den;
        tCd = (ac.x * r.y - ac.y * r.x) / den;
        return tAb >= 0f && tAb <= 1f && tCd >= 0f && tCd <= 1f;
    }

    // ------------------------------------------------------------
    // Paso
    // ------------------------------------------------------------
    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        UpdateRider();

        order.Clear();
        order.AddRange(agents);
        order.Sort((x, y) => x.S.CompareTo(y.S));
        int n = order.Count;

        // 1) Aceleraciones
        for (int k = 0; k < n; k++)
        {
            var a = order[k];
            float gap = float.PositiveInfinity, rate = 0f;
            string why = "libre";
            void Consider(float g, float leaderSpeed, string reason)
            {
                if (g < gap) { gap = g; rate = a.Speed - leaderSpeed; why = reason; }
            }
            float front = a.S + a.LengthM * 0.5f;

            if (n > 1)
            {
                var l = order[(k + 1) % n];
                Consider(NpcCyclistModel.WrapAhead(a.S, l.S, loopM) - (a.LengthM + l.LengthM) * 0.5f, l.Speed, "lider");
            }
            if (riderOnLoop && Mathf.Abs(riderLat) < riderInLaneM)
            {
                float ahead = NpcCyclistModel.WrapAhead(a.S, riderS, loopM);
                float behind = loopM - ahead;
                float riderSpeed = bike != null ? bike.CurrentSpeedMps : 0f;
                if (ahead < 60f) Consider(ahead - (a.LengthM + riderLengthM) * 0.5f, riderSpeed, "participante");
                else if (behind < (a.LengthM + riderLengthM) * 0.5f) Consider(0.05f, 0f, "participante_al_lado");
            }
            foreach (var ln in lines)
            {
                float d = NpcCyclistModel.WrapAhead(front, ln.s, loopM);
                if (d > 40f) continue;
                var st = ln.line.Controller.GetState(ln.line.Approach);
                bool stop = st.Phase == SignalPhase.Red ||
                            (st.Phase == SignalPhase.Yellow && SignalRules.ShouldStopOnYellow(a.Speed, d, a.Params.comfortDecelMps2));
                if (stop) Consider(d, 0f, "semaforo");
            }
            foreach (var cp in crossings)
            {
                float d = NpcCyclistModel.WrapAhead(front, cp.s - pedestrianClearM, loopM);
                if (d > 25f) continue;
                if (PedestrianNear(cp)) Consider(d, 0f, "peaton");
            }
            foreach (var cp in carPoints)
            {
                float d = NpcCyclistModel.WrapAhead(front, cp.s - carClearM, loopM);
                if (d > 25f || d < 0.5f) continue;   // ya encima: seguir y despejar
                if (CarOccupies(cp)) Consider(d, 0f, "auto");
            }
            acc[k] = IntelligentDriverModel.Acceleration(a.Params, a.Speed, gap, rate);
            a.Constraint = why;
        }

        // 2) Integracion y pose
        for (int k = 0; k < n; k++)
        {
            var a = order[k];
            float s = a.S, v = a.Speed;
            NpcCyclistModel.Integrate(ref s, ref v, acc[k], dt);
            a.S = Mathf.Repeat(s, loopM);
            a.Speed = v;
            PlaceAgent(a, false);
        }

        LogRiderInteractions();
    }

    private bool PedestrianNear(CrossPoint cp)
    {
        foreach (var ped in cp.cw.OnCrossing)
        {
            Vector3 d = ped.Position - cp.p; d.y = 0f;
            if (d.magnitude < pedestrianClearM + ped.RadiusM) return true;
        }
        return false;
    }

    private bool CarOccupies(CarPoint cp)
    {
        foreach (var v in cp.lane.Vehicles)
            if (Mathf.Abs(v.S - cp.sCar) < v.LengthM * 0.5f + carClearM) return true;
        return false;
    }

    private void PlaceAgent(NpcCyclist a, bool teleport)
    {
        Vector3 p = PointAt(a.S, out Vector3 f);
        a.SetPose(p, f, teleport);
        // Tramo de la red (para los giros de autos que ceden)
        int k = pathOffset.Count - 1;
        while (k > 0 && pathOffset[k] > a.S) k--;
        a.Path = loopPaths[k];
        a.PathS = a.S - pathOffset[k];
    }

    // ------------------------------------------------------------
    // Participante
    // ------------------------------------------------------------
    private void UpdateRider()
    {
        riderOnLoop = false;
        if (bike == null || loopM <= 0f) return;
        Project(bike.RiderPosition, out riderS, out riderLat);
        riderOnLoop = Mathf.Abs(riderLat) < 3f;
    }

    /// <summary>Adelantamientos del participante a un NPC y tramos en que lo va siguiendo.</summary>
    private void LogRiderInteractions()
    {
        if (bike == null) return;
        float riderSpeed = bike.CurrentSpeedMps;
        NpcCyclist followed = null;
        float followGap = float.PositiveInfinity;
        foreach (var a in agents)
        {
            float rel = riderOnLoop ? SignedLoop(riderS - a.S) : float.NaN;   // + = participante adelante
            bool near = !float.IsNaN(rel) && Mathf.Abs(rel) < 6f;
            if (near)
            {
                Vector3 d = bike.RiderPosition - a.transform.position; d.y = 0f;
                float lat = Mathf.Abs(Vector3.Dot(d, a.transform.right));
                passMinLat[a.Id] = passMinLat.TryGetValue(a.Id, out float m) ? Mathf.Min(m, lat) : lat;
                if (relPrev.TryGetValue(a.Id, out float prev) && prev < 0f && rel >= 0f)
                    EventBus.Publish("cyclist_npc_pass", "cyclist_npc_" + a.Id, string.Format(Inv,
                        "npc={0};min_lateral_m={1:F2};rider_speed_mps={2:F2};npc_speed_mps={3:F2};npc_desired_mps={4:F2}",
                        a.Id, passMinLat[a.Id], riderSpeed, a.Speed, a.Params.desiredSpeedMps));
                relPrev[a.Id] = rel;
            }
            else { relPrev.Remove(a.Id); passMinLat.Remove(a.Id); }

            // El participante sigue al NPC que tiene adelante en la ciclovia
            if (riderOnLoop && Mathf.Abs(riderLat) < riderInLaneM && !float.IsNaN(rel) && rel < 0f)
            {
                float gap = -rel - (a.LengthM + riderLengthM) * 0.5f;
                if (gap < followGap) { followGap = gap; followed = a; }
            }
        }

        bool following = followed != null && (followId == followed.Id ? followGap < 15f : followGap < 10f) && riderSpeed > 0.5f;
        if (following && followId != followed.Id)
        {
            EndFollow();
            followId = followed.Id; followStart = Time.timeAsDouble; followMinGap = followGap; followSpeedSum = 0f; followTicks = 0;
        }
        if (following)
        {
            followMinGap = Mathf.Min(followMinGap, followGap);
            followSpeedSum += riderSpeed; followTicks++;
        }
        else EndFollow();
    }

    private void EndFollow()
    {
        if (followId < 0) return;
        EventBus.Publish("cyclist_npc_follow", "cyclist_npc_" + followId, string.Format(Inv,
            "npc={0};duration_s={1:F2};min_gap_m={2:F2};mean_rider_speed_mps={3:F2}",
            followId, Time.timeAsDouble - followStart, followMinGap, followTicks > 0 ? followSpeedSum / followTicks : 0f));
        followId = -1;
    }

    private float SignedLoop(float d)
    {
        d = Mathf.Repeat(d, loopM);
        return d > loopM * 0.5f ? d - loopM : d;
    }
}
