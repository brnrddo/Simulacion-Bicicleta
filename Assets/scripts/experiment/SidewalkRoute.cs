// ============================================================
// SidewalkRoute.cs
// Camino por la vereda del experimento de rutas (E5): C2 -> vereda poniente
// de C2 -> vereda exterior de la recta sur -> paso Paso_I_SO_E -> vereda
// oriente de la calle x = -60 (por dentro del circuito) -> paso Paso_I_NO_E
// -> vereda exterior de la recta norte -> vereda poniente de C3 -> calzada.
//
// Guarda los tramos como polilineas (puntos cada ~1 m). Los calcula
// SimBici > Build Sidewalk Route (que tambien pone el suelo de las veredas y
// los rebajes) y Generate Cyclist Network los convierte en CyclistPath:
//   - Ramp      : subida o bajada entre la calzada y la vereda (Connector)
//   - Sidewalk  : por la vereda (Kind.Sidewalk)
//   - Crossing  : por un paso peatonal (Connector); el tramo anterior lleva
//                 la linea de detencion del ciclista ligada a la fase peatonal
// El primer tramo sale a mitad del tramo de bici de partida (CyclistNetwork.startLaneName) y el
// ultimo entra a mitad del de 'joinLane'. Se puede retocar en el Inspector y
// regenerar la red.
// ============================================================

using System;
using System.Collections.Generic;
using UnityEngine;

public class SidewalkRoute : MonoBehaviour
{
    public enum SegmentKind { Ramp, Sidewalk, Crossing }

    [Serializable]
    public class Segment
    {
        public string name;
        public SegmentKind kind;
        [Tooltip("Solo Crossing: paso peatonal que cruza.")]
        public Crosswalk crosswalk;
        public List<Vector3> points = new List<Vector3>();
    }

    // Lo genera SimBici > Build Sidewalk Route: solo lectura
    [Tooltip("Carril cuyo tramo de bici recibe la bajada de la vereda.")]
    [ReadOnly] public string joinLane = "Lane_North_03";
    [Tooltip("Tramos del camino por la vereda (generados).")]
    [ReadOnly] public List<Segment> segments = new List<Segment>();

    public float LengthM
    {
        get
        {
            float sum = 0f;
            foreach (var sg in segments)
                for (int i = 1; i < sg.points.Count; i++) sum += Vector3.Distance(sg.points[i - 1], sg.points[i]);
            return sum;
        }
    }

    private void OnDrawGizmos()
    {
        foreach (var sg in segments)
        {
            Gizmos.color = sg.kind == SegmentKind.Sidewalk ? new Color(1f, 0.6f, 0.2f) : new Color(1f, 0.9f, 0.3f);
            for (int i = 1; i < sg.points.Count; i++)
                Gizmos.DrawLine(sg.points[i - 1] + Vector3.up * 0.1f, sg.points[i] + Vector3.up * 0.1f);
        }
    }
}
