// ============================================================
// SidewalkRouteEditor.cs
// SimBici > Build Sidewalk Route (E5 del plan de rutas, 2026-11-30):
//   1. Suelo de las veredas: un hijo "Suelo_Bici" con MeshCollider en la capa
//      Sidewalk (12) en cada vereda activa. Capa propia y no Ground: las
//      herramientas que buscan la solera miden donde termina Ground. La bici
//      (groundLayerMask) pasa a seguir Ground + Sidewalk.
//   2. Camino por la vereda (SidewalkRoute, en el objeto de CyclistNetwork):
//      C2 -> vereda poniente de C2 -> vereda exterior de la recta sur ->
//      Paso_I_SO_E -> vereda oriente de la calle x = -60 por dentro del
//      circuito -> Paso_I_NO_E -> vereda exterior de la recta norte ->
//      vereda poniente de C3 -> calzada. Ejes y esquivas medidos en la escena
//      (E0 y E5): veredas de 6 m, arboles y postes a ~1.5 m de la solera.
//   3. Rebajes: una rampa (8 grados) donde el camino cruza una solera: subida
//      en C2 y bajada en C3 (4 m de ancho: el camino la cruza en diagonal) y a
//      cada lado de los dos pasos (2.5 m). Va apoyada sobre la calzada contra la
//      solera, en la capa Sidewalk.
//   4. Regenera la red del ciclista (Generate Cyclist Network).
// Se puede repetir: rehace los colisionadores, los rebajes y el camino.
// ============================================================

using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

public static class SidewalkRouteEditor
{
    public const string LayerName = "Sidewalk";
    public const int LayerIndex = 12;
    private const string GroundChildName = "Suelo_Bici";
    private const string RampRootName = "Rebajes";
    private const string RampMeshPath = "Assets/AssetsLab/Generated/Rebaje.asset";

    // Rebaje: perfil sobre el eje normal a la solera (0 = pie de la solera, + = hacia la vereda)
    private const float RampWidthM = 2.5f;        // en los pasos peatonales
    private const float RampWidthEntryM = 4.0f;   // subida en C2 y bajada en C3 (cruce en diagonal)
    private const float RampRoadM = 1.2f;     // cuanto entra en la calzada
    private const float RampTopM = 0.4f;      // donde llega a la altura de la vereda (cima de la solera)
    private const float RampLipM = 0.7f;      // fin del labio sobre la vereda
    private const float RampHeightM = 0.21f;  // 1 cm sobre la vereda: tapa la arista de la solera

    [MenuItem("SimBici/Build Sidewalk Route")]
    private static void Menu() => Debug.Log(Build());

    public static string Build()
    {
        if (EditorApplication.isPlaying) return "[SidewalkRoute] Salir de Play antes de generar.";
        var log = new StringBuilder("[SidewalkRoute]\n");
        if (!EnsureLayer(log)) return log.ToString();
        int sidewalkMask = 1 << LayerIndex, groundMask = LayerMask.GetMask("Ground");

        var net = Object.FindFirstObjectByType<CyclistNetwork>();
        if (net == null) return log + "  ERROR: no hay CyclistNetwork";
        var gen = net.transform.Find(CyclistNetwork.GeneratedRootName);
        var north01 = gen != null ? gen.Find("Bike_" + net.startLaneName)?.GetComponent<CyclistPath>() : null;
        var north03 = gen != null ? gen.Find("Bike_Lane_North_03")?.GetComponent<CyclistPath>() : null;
        if (north01 == null || north03 == null) return log + "  ERROR: genere primero la red del ciclista (faltan Bike_Lane_North_01/03)";
        var crosswalks = Object.FindObjectsByType<Crosswalk>(FindObjectsSortMode.None);
        Crosswalk cwSouth = crosswalks.FirstOrDefault(c => c.name == "Paso_I_SO_E");
        Crosswalk cwNorth = crosswalks.FirstOrDefault(c => c.name == "Paso_I_NO_E");
        if (cwSouth == null || cwNorth == null) return log + "  ERROR: faltan los pasos Paso_I_SO_E o Paso_I_NO_E";

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Build Sidewalk Route");
        int undoGroup = Undo.GetCurrentGroup();

        // 1) Suelo de las veredas
        var sidewalks = GameObject.Find("City/Sidewalks");
        if (sidewalks == null) return log + "  ERROR: no existe City/Sidewalks";
        Material sidewalkMat = null;
        int nGround = 0;
        foreach (var mf in sidewalks.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.name == GroundChildName) continue;
            var oldChild = mf.transform.Find(GroundChildName);
            if (oldChild != null) Undo.DestroyObjectImmediate(oldChild.gameObject);
            if (!mf.gameObject.activeInHierarchy || mf.sharedMesh == null) continue;
            if (sidewalkMat == null) sidewalkMat = mf.GetComponent<MeshRenderer>()?.sharedMaterial;
            var go = new GameObject(GroundChildName) { layer = LayerIndex };
            Undo.RegisterCreatedObjectUndo(go, GroundChildName);
            go.transform.SetParent(mf.transform, false);
            go.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
            nGround++;
        }
        log.AppendLine($"  Suelo: {nGround} veredas con colision en la capa {LayerName}");

        var bike = Object.FindFirstObjectByType<BicycleController>();
        if (bike != null)
        {
            var so = new SerializedObject(bike);
            var mask = so.FindProperty("groundLayerMask");
            mask.intValue |= sidewalkMask | groundMask;
            so.ApplyModifiedProperties();
            log.AppendLine($"  Bici: groundLayerMask = {mask.intValue} (Ground + {LayerName})");
        }
        else log.AppendLine("  AVISO: no hay BicycleController");
        Physics.SyncTransforms();

        // 2) Camino (en planta)
        Vector3 c2 = Nearest(north01, new Vector3(7f, 0f, -95f));
        Vector3 c3 = Nearest(north03, new Vector3(7f, 0f, 112f));
        var segs = new List<SidewalkRoute.Segment>
        {
            Seg("Subida_C2", SidewalkRoute.SegmentKind.Ramp, null,
                Bezier(c2, Vector3.forward, P(-3.9f, -68f), Vector3.forward, 0.4f)),
            Seg("Vereda_Sur", SidewalkRoute.SegmentKind.Sidewalk, null,
                Join(Line(P(-3.9f, -68f), P(-3.9f, -61.9f)),
                     Arc(P(-6.5f, -61.9f), 2.6f, 0f, 90f),
                     Line(P(-6.5f, -59.3f), P(-47.4f, -59.3f)),
                     Arc(P(-47.4f, -56.3f), 3.0f, -90f, -180f))),
            Seg("Cruce_Paso_I_SO_E", SidewalkRoute.SegmentKind.Crossing, cwSouth,
                Line(P(-50.4f, -56.3f), P(-50.4f, -43.2f))),
            Seg("Vereda_Interior", SidewalkRoute.SegmentKind.Sidewalk, null,
                Join(Line(P(-50.4f, -43.2f), P(-50.4f, -40f)),
                     Bezier(P(-50.4f, -40f), Vector3.forward, P(-52.2f, -32f), Vector3.forward, 1f / 3f),
                     Line(P(-52.2f, -32f), P(-52.2f, 32f)),
                     Bezier(P(-52.2f, 32f), Vector3.forward, P(-50.3f, 40f), Vector3.forward, 1f / 3f),
                     Line(P(-50.3f, 40f), P(-50.3f, 43.2f)))),
            Seg("Cruce_Paso_I_NO_E", SidewalkRoute.SegmentKind.Crossing, cwNorth,
                Line(P(-50.3f, 43.2f), P(-50.3f, 56.3f))),
            Seg("Vereda_Norte", SidewalkRoute.SegmentKind.Sidewalk, null,
                Join(Arc(P(-47.6f, 56.3f), 2.7f, 180f, 90f),
                     Line(P(-47.6f, 59.0f), P(-5.9f, 59.0f)),
                     Arc(P(-5.9f, 61.6f), 2.6f, -90f, 0f),
                     Line(P(-3.3f, 61.6f), P(-3.3f, 88f)))),
            Seg("Bajada_C3", SidewalkRoute.SegmentKind.Ramp, null,
                Bezier(P(-3.3f, 88f), Vector3.forward, c3, Vector3.forward, 0.4f)),
        };

        // 3) Rebajes donde el camino cruza una solera
        var city = GameObject.Find("City");
        var oldRamps = city != null ? city.transform.Find(RampRootName) : null;
        if (oldRamps != null) Undo.DestroyObjectImmediate(oldRamps.gameObject);
        var rampRoot = new GameObject(RampRootName);
        Undo.RegisterCreatedObjectUndo(rampRoot, RampRootName);
        if (city != null) rampRoot.transform.SetParent(city.transform, false);
        Mesh rampMesh = RampMesh();
        int nRamps = 0;
        foreach (var sg in segs.Where(x => x.kind != SidewalkRoute.SegmentKind.Sidewalk))
            foreach (var (foot, normal) in CurbCrossings(sg.points))
            {
                var go = new GameObject($"Rebaje_{++nRamps:D2}_{sg.name}") { layer = LayerIndex };
                go.transform.SetParent(rampRoot.transform, false);
                go.transform.SetPositionAndRotation(new Vector3(foot.x, 0f, foot.z), Quaternion.LookRotation(normal, Vector3.up));
                go.transform.localScale = new Vector3(sg.kind == SidewalkRoute.SegmentKind.Ramp ? RampWidthEntryM : RampWidthM, 1f, 1f);
                go.AddComponent<MeshFilter>().sharedMesh = rampMesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = sidewalkMat;
                go.AddComponent<MeshCollider>().sharedMesh = rampMesh;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
                log.AppendLine($"  Rebaje {go.name}: pie de solera en ({foot.x:F2}, {foot.z:F2}), hacia ({normal.x:F0}, {normal.z:F0})");
            }
        if (nRamps != 6) log.AppendLine($"  AVISO: se esperaban 6 rebajes y hay {nRamps}");
        Physics.SyncTransforms();

        // Altura de cada punto: suelo (calzada, vereda o rebaje)
        int both = groundMask | sidewalkMask;
        foreach (var sg in segs)
            for (int i = 0; i < sg.points.Count; i++)
            {
                Vector3 p = sg.points[i];
                p.y = Physics.Raycast(new Vector3(p.x, 3f, p.z), Vector3.down, out RaycastHit hit, 6f, both) ? hit.point.y : 0f;
                sg.points[i] = p;
            }

        // 4) SidewalkRoute y red del ciclista
        var route = net.GetComponent<SidewalkRoute>();
        if (route == null) route = Undo.AddComponent<SidewalkRoute>(net.gameObject);
        Undo.RecordObject(route, "SidewalkRoute");
        route.segments = segs;
        EditorUtility.SetDirty(route);
        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(net.gameObject.scene);
        log.AppendLine($"  Camino: {segs.Count} tramos, {route.LengthM:F0} m");

        string g = CyclistNetworkEditor.Generate(net);
        log.AppendLine(g.Split('\n')[0]);
        foreach (var line in g.Split('\n').Where(l => l.Contains("Vereda") || l.Contains("Side_") || l.Contains("AVISO"))) log.AppendLine(line);
        return log.ToString();
    }

    // ------------------------------------------------------------
    // Capa
    // ------------------------------------------------------------
    private static bool EnsureLayer(StringBuilder log)
    {
        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var layers = tagManager.FindProperty("layers");
        var slot = layers.GetArrayElementAtIndex(LayerIndex);
        if (slot.stringValue == LayerName) return true;
        if (!string.IsNullOrEmpty(slot.stringValue))
        {
            log.AppendLine($"  ERROR: la capa {LayerIndex} ya se usa como '{slot.stringValue}'");
            return false;
        }
        slot.stringValue = LayerName;
        tagManager.ApplyModifiedProperties();
        log.AppendLine($"  Capa {LayerIndex} = {LayerName} (nueva)");
        return true;
    }

    // ------------------------------------------------------------
    // Polilineas (en planta, puntos cada ~1 m)
    // ------------------------------------------------------------
    private const float StepM = 1f;

    private static Vector3 P(float x, float z) => new Vector3(x, 0f, z);

    private static SidewalkRoute.Segment Seg(string name, SidewalkRoute.SegmentKind kind, Crosswalk cw, List<Vector3> pts) =>
        new SidewalkRoute.Segment { name = name, kind = kind, crosswalk = cw, points = pts };

    private static List<Vector3> Line(Vector3 a, Vector3 b)
    {
        int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / StepM));
        var pts = new List<Vector3>(n + 1);
        for (int i = 0; i <= n; i++) pts.Add(Vector3.Lerp(a, b, i / (float)n));
        return pts;
    }

    /// <summary>Arco de circunferencia de 'fromDeg' a 'toDeg' (angulo desde +x hacia +z).</summary>
    private static List<Vector3> Arc(Vector3 center, float radius, float fromDeg, float toDeg)
    {
        float len = Mathf.Abs(toDeg - fromDeg) * Mathf.Deg2Rad * radius;
        int n = Mathf.Max(2, Mathf.CeilToInt(len / (StepM * 0.5f)));
        var pts = new List<Vector3>(n + 1);
        for (int i = 0; i <= n; i++)
        {
            float a = Mathf.Lerp(fromDeg, toDeg, i / (float)n) * Mathf.Deg2Rad;
            pts.Add(center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius);
        }
        return pts;
    }

    /// <summary>Bezier cubica con tangentes d0 y d1 de largo factor * distancia entre extremos.</summary>
    private static List<Vector3> Bezier(Vector3 p0, Vector3 d0, Vector3 p3, Vector3 d1, float factor)
    {
        p0.y = 0f; p3.y = 0f;
        float h = Vector3.Distance(p0, p3) * factor;
        Vector3 p1 = p0 + d0.normalized * h, p2 = p3 - d1.normalized * h;
        int n = Mathf.Max(2, Mathf.CeilToInt(Vector3.Distance(p0, p3) * 1.2f / StepM));
        var pts = new List<Vector3>(n + 1);
        for (int i = 0; i <= n; i++)
        {
            float t = i / (float)n, u = 1f - t;
            pts.Add(u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3);
        }
        return pts;
    }

    /// <summary>Une polilineas consecutivas (sin repetir el punto comun).</summary>
    private static List<Vector3> Join(params List<Vector3>[] parts)
    {
        var all = new List<Vector3>();
        foreach (var part in parts)
            foreach (var p in part)
                if (all.Count == 0 || (all[all.Count - 1] - p).sqrMagnitude > 0.01f) all.Add(p);
        return all;
    }

    private static Vector3 Nearest(CyclistPath path, Vector3 world)
    {
        var c = path.GetComponent<SplineContainer>();
        SplineUtility.GetNearestPoint(c.Spline, (Unity.Mathematics.float3)c.transform.InverseTransformPoint(world),
                                      out Unity.Mathematics.float3 nearest, out float _, 8, 3);
        Vector3 p = c.transform.TransformPoint((Vector3)nearest);
        p.y = 0f;
        return p;
    }

    // ------------------------------------------------------------
    // Soleras que cruza un tramo
    // ------------------------------------------------------------
    /// <summary>
    /// Calzada = no hay vereda levantada. Se mide con el suelo de las veredas (capa Sidewalk) y no con el de la
    /// calzada: en las esquinas el asfalto de la interseccion sigue por debajo de la vereda.
    /// </summary>
    private static bool OnRoad(Vector3 p) =>
        !(Physics.Raycast(new Vector3(p.x, 5f, p.z), Vector3.down, out RaycastHit hit, 10f, 1 << LayerIndex) && hit.point.y > 0.02f);

    /// <summary>
    /// Puntos donde la polilinea pasa de la calzada a la vereda o al reves: pie de la solera (al cm) y normal
    /// horizontal desde la calzada hacia la vereda (eje del mundo: las calles del mapa son rectas en x o z).
    /// </summary>
    private static List<(Vector3 foot, Vector3 normal)> CurbCrossings(List<Vector3> pts)
    {
        var result = new List<(Vector3, Vector3)>();
        for (int i = 1; i < pts.Count; i++)
        {
            bool a = OnRoad(pts[i - 1]), b = OnRoad(pts[i]);
            if (a == b) continue;
            Vector3 lo = pts[i - 1], hi = pts[i];   // lo con el estado de a
            for (int k = 0; k < 12; k++)
            {
                Vector3 mid = (lo + hi) * 0.5f;
                if (OnRoad(mid) == a) lo = mid; else hi = mid;
            }
            Vector3 road = a ? lo : hi, foot = (lo + hi) * 0.5f;
            Vector3 normal = Vector3.zero;
            foreach (var d in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                if (OnRoad(foot - d * 0.3f) && !OnRoad(foot + d * 0.3f)) { normal = d; break; }
            if (normal == Vector3.zero) { normal = (a ? hi - lo : lo - hi); normal.y = 0f; normal.Normalize(); }
            result.Add((new Vector3(road.x, 0f, road.z), normal));
        }
        return result;
    }

    // ------------------------------------------------------------
    // Malla del rebaje (z local = hacia la vereda, 0 = pie de la solera; 1 m de ancho, se escala en x)
    // ------------------------------------------------------------
    private static Mesh RampMesh()
    {
        float w = 0.5f, h = RampHeightM;
        float z0 = -RampRoadM, z1 = RampTopM, z2 = RampLipM;
        var v = new List<Vector3>();
        var t = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)   // a-b-c-d en sentido horario visto desde afuera
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            t.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }
        // Rampa y labio (arriba)
        Quad(new Vector3(-w, 0f, z0), new Vector3(-w, h, z1), new Vector3(w, h, z1), new Vector3(w, 0f, z0));
        Quad(new Vector3(-w, h, z1), new Vector3(-w, h, z2), new Vector3(w, h, z2), new Vector3(w, h, z1));
        // Frente del labio
        Quad(new Vector3(w, 0f, z2), new Vector3(w, h, z2), new Vector3(-w, h, z2), new Vector3(-w, 0f, z2));
        // Costados
        Quad(new Vector3(-w, 0f, z2), new Vector3(-w, h, z2), new Vector3(-w, h, z1), new Vector3(-w, 0f, z0));
        Quad(new Vector3(w, 0f, z0), new Vector3(w, h, z1), new Vector3(w, h, z2), new Vector3(w, 0f, z2));

        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(RampMeshPath);
        bool isNew = mesh == null;
        if (isNew) mesh = new Mesh { name = "Rebaje" };
        mesh.Clear();
        mesh.SetVertices(v);
        mesh.SetTriangles(t, 0);
        mesh.SetUVs(0, v.Select(p => new Vector2(p.x, p.z)).ToList());
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        if (isNew) AssetDatabase.CreateAsset(mesh, RampMeshPath); else EditorUtility.SetDirty(mesh);
        AssetDatabase.SaveAssets();
        return mesh;
    }
}
