// ============================================================
// CyclistPath.cs
// Un tramo de la red de caminos del ciclista: un spline dibujado EN EL
// SENTIDO CORRECTO de circulacion (ciclovia, o lado derecho del carril
// si la calle no tiene ciclovia, o un giro dentro de una interseccion).
// Los tramos se conectan con 'next' formando la red que sigue RiderRoute.
// Se generan con SimBici > Generate Cyclist Network (ver CyclistNetwork).
// Desde E5 (2026-11-30): tramos por la vereda (Kind.Sidewalk, ver SidewalkRoute)
// y ramas a mitad de tramo ('branches'): desde la distancia s de este tramo el
// ciclista puede pasar a otro tramo que empieza ahi (subida a la vereda en C2).
// ============================================================

using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

[RequireComponent(typeof(SplineContainer))]
public class CyclistPath : MonoBehaviour
{
    public enum Kind { BikeLane, LaneRightSide, Connector, Sidewalk }

    /// <summary>Altura de la vereda sobre la calzada (m). Sobre la mitad, el ciclista va por la vereda.</summary>
    public const float SidewalkHeightM = 0.2f;
    public static bool IsOnSidewalkHeight(Vector3 world) => world.y > SidewalkHeightM * 0.5f;

    /// <summary>Rama a mitad de tramo: desde 's' de este tramo, el tramo 'path' (que empieza en ese punto).</summary>
    [System.Serializable]
    public class Branch
    {
        public CyclistPath path;
        public float s;
    }

    /// <summary>
    /// Desvio del camino alrededor de un grupo de autos estacionados (E4): entre s0 y s1 el camino pasa
    /// 'shiftM' metros mas a la izquierda (por la calzada), con transiciones lineales de DetourTaperM.
    /// Solo cuenta si el grupo esta activo en esta repeticion.
    /// </summary>
    [System.Serializable]
    public class ParkedDetour
    {
        public ParkedCarGroup group;
        public float s0;
        public float s1;
        public float shiftM;
    }

    public const float DetourTaperM = 8f;

    // Todo lo escribe Generate Cyclist Network: solo lectura
    [SerializeField, ReadOnly] private Kind kind;
    [Tooltip("Carril de trafico del que se derivo este tramo (referencia para depurar).")]
    [SerializeField, ReadOnly] private string sourceLane;
    [SerializeField, ReadOnly] private List<CyclistPath> next = new List<CyclistPath>();
    [Tooltip("Desvios alrededor de autos estacionados (los calcula Generate Cyclist Network).")]
    [SerializeField, ReadOnly] private List<ParkedDetour> parkedDetours = new List<ParkedDetour>();
    [Tooltip("Ramas a mitad de tramo (las calcula Generate Cyclist Network).")]
    [SerializeField, ReadOnly] private List<Branch> branches = new List<Branch>();

    public Kind PathKind => kind;
    public string SourceLane => sourceLane;
    public IReadOnlyList<CyclistPath> Next => next;
    public IReadOnlyList<ParkedDetour> ParkedDetours => parkedDetours;
    public IReadOnlyList<Branch> Branches => branches;
    public float LengthM { get; private set; }

    /// <summary>Lo usa el generador de la red.</summary>
    public void SetParkedDetours(List<ParkedDetour> detours) => parkedDetours = detours ?? new List<ParkedDetour>();

    /// <summary>Lo usa el generador de la red.</summary>
    public void SetBranches(List<Branch> list) => branches = list ?? new List<Branch>();

    /// <summary>
    /// Desplazamiento lateral del camino efectivo en s (m, + = derecha): el mas a la izquierda de los desvios de los
    /// grupos activos, o 0 si no hay ninguno.
    /// </summary>
    public float DetourLateralM(float sM)
    {
        float lateral = 0f;
        foreach (var d in parkedDetours)
        {
            if (d.group == null || !d.group.IsActive) continue;
            lateral = Mathf.Min(lateral, DetourLateral(sM, d.s0, d.s1, d.shiftM, DetourTaperM));
        }
        return lateral;
    }

    /// <summary>Desvio de un solo grupo en s (m, negativo = a la izquierda). Puro, para testear.</summary>
    public static float DetourLateral(float s, float s0, float s1, float shiftM, float taperM)
    {
        float w = s < s0 ? Mathf.InverseLerp(s0 - taperM, s0, s)
                : s > s1 ? 1f - Mathf.InverseLerp(s1, s1 + taperM, s)
                : 1f;
        return -Mathf.Max(shiftM, 0f) * w;
    }

    private SplineContainer container;
    private Spline spline;

    private void Awake() => EnsureInit();

    public void EnsureInit()
    {
        if (spline != null && container != null) return;
        container = GetComponent<SplineContainer>();
        spline = container.Spline;
        LengthM = spline.GetLength();
    }

    /// <summary>
    /// Proyecta un punto: distancia S desde el inicio del tramo y desplazamiento lateral (+ = derecha) respecto del
    /// camino efectivo (con los desvios de los autos estacionados activos). nearestWorld queda sobre el camino efectivo.
    /// </summary>
    public void Project(Vector3 worldPoint, out float sM, out float lateralM, out Vector3 nearestWorld, out Vector3 tangentWorld)
    {
        ProjectOnSpline(worldPoint, out sM, out lateralM, out nearestWorld, out tangentWorld);
        if (parkedDetours.Count == 0) return;
        float shift = DetourLateralM(sM);
        lateralM -= shift;
        nearestWorld += Vector3.Cross(Vector3.up, tangentWorld) * shift;
    }

    /// <summary>Proyeccion sobre el spline dibujado (junto a la solera), sin desvios.</summary>
    private void ProjectOnSpline(Vector3 worldPoint, out float sM, out float lateralM, out Vector3 nearestWorld, out Vector3 tangentWorld)
    {
        EnsureInit();
        float3 local = container.transform.InverseTransformPoint(worldPoint);
        SplineUtility.GetNearestPoint(spline, local, out float3 nearestLocal, out float t, 4, 2);
        sM = spline.ConvertIndexUnit(t, PathIndexUnit.Normalized, PathIndexUnit.Distance);

        tangentWorld = container.transform.TransformDirection((Vector3)spline.EvaluateTangent(t));
        tangentWorld.y = 0f;
        tangentWorld = tangentWorld.sqrMagnitude > 1e-6f ? tangentWorld.normalized : transform.forward;

        nearestWorld = container.transform.TransformPoint((Vector3)nearestLocal);
        Vector3 delta = worldPoint - nearestWorld;
        delta.y = 0f;
        lateralM = Vector3.Dot(delta, Vector3.Cross(Vector3.up, tangentWorld));
    }

    /// <summary>Punto del camino efectivo (con los desvios activos) y direccion horizontal a una distancia S desde el inicio.</summary>
    public Vector3 GetPoint(float sM, out Vector3 forwardWorld)
    {
        EnsureInit();
        float t = spline.ConvertIndexUnit(Mathf.Clamp(sM, 0f, LengthM), PathIndexUnit.Distance, PathIndexUnit.Normalized);
        forwardWorld = container.transform.TransformDirection((Vector3)spline.EvaluateTangent(t));
        forwardWorld.y = 0f;
        forwardWorld = forwardWorld.sqrMagnitude > 1e-6f ? forwardWorld.normalized : Vector3.forward;
        Vector3 p = container.transform.TransformPoint((Vector3)spline.EvaluatePosition(t));
        if (parkedDetours.Count > 0) p += Vector3.Cross(Vector3.up, forwardWorld) * DetourLateralM(sM);
        return p;
    }

    private void OnDrawGizmos()
    {
        var c = GetComponent<SplineContainer>();
        if (c == null || c.Spline == null || c.Spline.Count < 2) return;
        var sp = c.Spline;
        float len = sp.GetLength();
        if (len < 0.05f) return;

        // Flechas cian cada 10 m en el sentido de circulacion
        Gizmos.color = kind == Kind.Connector ? new Color(0.4f, 1f, 1f, 0.6f) : kind == Kind.Sidewalk ? new Color(1f, 0.6f, 0.2f) : Color.cyan;
        for (float d = 1f; d < len; d += 10f)
        {
            float t = sp.ConvertIndexUnit(d, PathIndexUnit.Distance, PathIndexUnit.Normalized);
            Vector3 p = c.transform.TransformPoint((Vector3)sp.EvaluatePosition(t)) + Vector3.up * 0.15f;
            Vector3 f = c.transform.TransformDirection((Vector3)sp.EvaluateTangent(t)).normalized;
            Vector3 r = Vector3.Cross(Vector3.up, f);
            Gizmos.DrawLine(p, p - f * 0.8f + r * 0.4f);
            Gizmos.DrawLine(p, p - f * 0.8f - r * 0.4f);
        }
    }
}
