// ============================================================
// VehiclePrefabBuilder.cs
// SimBici > Build Vehicle Prefabs: arma los prefabs de vehiculos del trafico
// a partir de los modelos de terceros (Assets/ThirdParty/Vehicles) y los
// pone la mezcla en el menu central (ConfiguracionExperimento). Los pesos que
// ya tiene el menu y el perfil del bus que ya existe no se tocan (F5).
//
// Cada prefab (Assets/AssetsLab/Vehicles/Veh_<nombre>.prefab):
//   - raiz en la capa Vehicle con Rigidbody kinematico, BoxCollider ajustado a
//     los limites del modelo, TrafficVehicle (largo, ancho y distancia entre
//     ejes medidos del modelo) y LODGroup (se oculta bajo el 1 % de pantalla);
//   - hijo "Model" con el modelo girado y escalado para que el frente mire a +Z,
//     centrado y apoyado en el suelo (pivote al centro, a nivel del suelo);
//   - una sola malla por vehiculo (todas las piezas fusionadas) con el color de
//     cada pieza en los vertices y el sombreador SimBici/VehicleVertexColor:
//     un solo draw call por vehiculo y GPU instancing entre vehiculos del mismo
//     modelo. La carroceria de los autos (alfa del vertice = 1) se pinta al
//     aparecer (TrafficVehicle.SetBodyColor) con colores sorteados con semilla.
// Taxi: negro con techo amarillo (como los taxis de Santiago). Bus: rojo y
// blanco (Red Movilidad, sin logos), 12 x 2.55 x 3.2 m. [VERIFICAR] librea.
// ============================================================

using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class VehiclePrefabBuilder
{
    private const string SrcDir = "Assets/ThirdParty/Vehicles";
    private const string OutDir = "Assets/AssetsLab/Vehicles";

    private class Spec
    {
        public string name, model, type, bodyMat;
        public float weight;
        public bool randomColor;
        public Vector3 targetSize;            // (ancho, alto, largo) si se escala; cero = escala original
        public Dictionary<string, Color> recolor = new Dictionary<string, Color>();
        public string splitMat; public float splitAboveY; public Color splitColor;   // taxi: techo
        public float wheelbase;               // 0 = medir de las ruedas
        public bool useBusProfile;
        public bool flipForward;              // el detector de frente se equivoca
        public HashSet<string> removeMats = new HashSet<string>();   // submallas que se quitan (decoracion de la librea original)
        public string removeMatRear; public float removeRearOfZ;     // esa submalla se quita solo en piezas detras de esta z (m)
    }

    private static List<Spec> Specs() => new List<Spec>
    {
        new Spec { name = "Sedan", model = "QuaterniusCars/NormalCar1.fbx", type = "sedan", bodyMat = "Blue", weight = 30, randomColor = true },
        new Spec { name = "Hatchback", model = "QuaterniusCars/NormalCar2.fbx", type = "hatchback", bodyMat = "LightBlue", weight = 26, randomColor = true },
        new Spec { name = "SUV", model = "QuaterniusCars/SUV.fbx", type = "suv", bodyMat = "White", weight = 20, randomColor = true },
        new Spec { name = "Coupe", model = "QuaterniusCars/SportsCar2.fbx", type = "coupe", bodyMat = "White", weight = 5, randomColor = true },
        new Spec { name = "Taxi", model = "QuaterniusCars/Taxi.fbx", type = "taxi", bodyMat = "Yellow", weight = 8,
                   recolor = { ["Yellow"] = new Color(0.06f, 0.06f, 0.07f) },
                   splitMat = "Yellow", splitAboveY = 0.98f, splitColor = new Color(0.95f, 0.78f, 0.10f) },
        new Spec { name = "BusRed", model = "MontrealBus/MontrealBus.obj", type = "bus", weight = 6, wheelbase = 6.0f,
                   targetSize = new Vector3(2.55f, 3.2f, 12.0f), useBusProfile = true,
                   // Carroceria roja; la flecha de la librea original se pinta del mismo rojo (sin logos); grises claros en blanco
                   // Carroceria roja con faldon blanco; se quita la flecha de la librea de Montreal (sin logos)
                   recolor = { ["mat21"] = new Color(0.78f, 0.06f, 0.09f), ["mat5"] = new Color(0.78f, 0.06f, 0.09f),
                               ["mat15"] = new Color(0.95f, 0.95f, 0.95f) },
                   removeMats = { "mat12" }, removeMatRear = "mat5", removeRearOfZ = 1.0f },
    };

    [MenuItem("SimBici/Build Vehicle Prefabs")]
    private static void Menu() => Debug.Log(BuildAll(assignSpawners: true));

    public static string BuildAll(bool assignSpawners)
    {
        var log = new StringBuilder("[VehiclePrefabBuilder]\n");
        EnsureFolder(OutDir); EnsureFolder(OutDir + "/Materials"); EnsureFolder(OutDir + "/Meshes");
        // Limpiar intermedios de versiones anteriores (solo quedan la malla fusionada y el material comun)
        foreach (var g in AssetDatabase.FindAssets("", new[] { OutDir + "/Materials", OutDir + "/Meshes" }))
        {
            string ap = AssetDatabase.GUIDToAssetPath(g);
            if (!ap.EndsWith("_combined.asset") && !ap.EndsWith("Vehicle_VertexColor.mat")) AssetDatabase.DeleteAsset(ap);
        }
        var busProfile = BusProfile(log);
        var built = new List<(TrafficVehicle prefab, float weight)>();
        foreach (var spec in Specs())
        {
            var pf = Build(spec, busProfile, log);
            if (pf != null) built.Add((pf, spec.weight));
        }
        AssetDatabase.SaveAssets();
        // Reimportar: la copia en memoria de los prefabs podia quedar con la malla fusionada nula
        foreach (var (pf, _) in built) AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(pf), ImportAssetOptions.ForceUpdate);
        if (assignSpawners) AssignSpawners(built, log);
        return log.ToString();
    }

    // ------------------------------------------------------------
    private static TrafficVehicle Build(Spec spec, DriverProfile busProfile, StringBuilder log)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{SrcDir}/{spec.model}");
        if (src == null) { log.AppendLine($"  {spec.name}: no se encontro {spec.model}"); return null; }

        var root = new GameObject("Veh_" + spec.name);
        int layer = LayerMask.NameToLayer("Vehicle");
        // root / Model (escala y posicion, sin giro) / modelo de terceros (giro)
        var wrapper = new GameObject("Model");
        wrapper.transform.SetParent(root.transform, false);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(src);
        model.transform.SetParent(wrapper.transform, false);

        // Orientacion: eje principal en planta y frente (cristal delantero / focos) hacia +Z
        float yaw = ForwardYaw(model, spec);
        model.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

        // Nivelar: algunos modelos vienen inclinados (el bus, ~2 grados de rueda a rueda). Plano por el punto mas
        // bajo de cada cuadrante (las cuatro ruedas) y giro para dejarlo horizontal
        float tilt = LevelModel(root, model);
        if (tilt > 0f) log.AppendLine($"  {spec.name}: nivelado {tilt:F2} grados");

        // Escala (bus): a las dimensiones objetivo (ancho, alto, largo) en el marco del vehiculo
        if (spec.targetSize != Vector3.zero)
        {
            Bounds b0 = LocalBounds(root, model);
            wrapper.transform.localScale = new Vector3(spec.targetSize.x / b0.size.x, spec.targetSize.y / b0.size.y,
                                                       spec.targetSize.z / b0.size.z);
        }

        // Centrar en planta y apoyar en el suelo
        Bounds b = LocalBounds(root, model);
        wrapper.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
        b = LocalBounds(root, model);

        if (spec.removeMats.Count > 0 || spec.removeMatRear != null) RemoveSubmeshes(spec, root, model, log);

        // Materiales propios y carroceria
        var renderers = model.GetComponentsInChildren<Renderer>(true);
        var bodyR = new List<Renderer>(); var bodyIdx = new List<int>();
        foreach (var r in renderers)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                string mn = mats[i].name;
                Color c = spec.recolor.TryGetValue(mn, out Color rc) ? rc : mats[i].color;
                mats[i] = OwnMaterial(spec.name, mn, c, mats[i]);
                if (spec.randomColor && mn == spec.bodyMat) { bodyR.Add(r); bodyIdx.Add(i); }
            }
            r.sharedMaterials = mats;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }
        if (!string.IsNullOrEmpty(spec.splitMat)) SplitByHeight(spec, root, model, log);

        // Distancia entre ejes (de las ruedas) antes de fusionar
        var wheels = new List<Transform>(); float wheelR = 0.33f;
        float frontZ = float.NaN, backZ = float.NaN;
        foreach (var t in model.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.Contains("Wheel")) continue;
            var wr = t.GetComponent<Renderer>(); if (wr == null) continue;
            Vector3 c = root.transform.InverseTransformPoint(wr.bounds.center);
            Vector3 piv = root.transform.InverseTransformPoint(t.position);
            if ((c - piv).magnitude < 0.06f) { wheels.Add(t); wheelR = wr.bounds.extents.y; }
            if (c.z > 0f) frontZ = float.IsNaN(frontZ) ? c.z : Mathf.Max(frontZ, c.z);
            else backZ = float.IsNaN(backZ) ? c.z : Mathf.Min(backZ, c.z);
        }
        float wheelbase = spec.wheelbase > 0f ? spec.wheelbase
                        : (!float.IsNaN(frontZ) && !float.IsNaN(backZ) ? frontZ - backZ : b.size.z * 0.6f);

        // Fusionar todas las piezas en una malla con color por vertice (las ruedas ya no giran: un draw call por vehiculo)
        var bodyMats = new HashSet<Material>();
        for (int i = 0; i < bodyR.Count; i++) bodyMats.Add(bodyR[i].sharedMaterials[bodyIdx[i]]);
        var combined = CombineToVertexColors(spec, root, wrapper, bodyMats);
        Object.DestroyImmediate(wrapper);
        var body = new GameObject("Body");
        body.transform.SetParent(root.transform, false);
        body.AddComponent<MeshFilter>().sharedMesh = combined;
        var bodyRenderer = body.AddComponent<MeshRenderer>();
        bodyRenderer.sharedMaterial = VertexColorMaterial();
        bodyR = new List<Renderer> { bodyRenderer }; bodyIdx = new List<int> { 0 };
        wheels.Clear();

        // Raiz: fisica, colision y datos
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        var box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, b.size.y * 0.5f, 0f);
        box.size = b.size;
        var rb = root.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
        var tv = root.AddComponent<TrafficVehicle>();
        var so = new SerializedObject(tv);
        so.FindProperty("lengthM").floatValue = Round2(b.size.z);
        so.FindProperty("widthM").floatValue = Round2(b.size.x);
        so.FindProperty("modelType").stringValue = spec.type;
        so.FindProperty("wheelbaseM").floatValue = Round2(wheelbase);
        so.FindProperty("profileOverride").objectReferenceValue = spec.useBusProfile ? busProfile : null;
        so.FindProperty("randomBodyColor").boolValue = spec.randomColor && bodyR.Count > 0;
        SetArray(so.FindProperty("bodyRenderers"), bodyR.Cast<Object>().ToList());
        SetArray(so.FindProperty("wheels"), wheels.Cast<Object>().ToList());
        so.FindProperty("wheelRadiusM").floatValue = wheelR;
        so.ApplyModifiedPropertiesWithoutUndo();

        var lod = root.AddComponent<LODGroup>();
        lod.SetLODs(new[] { new LOD(0.01f, new Renderer[] { bodyRenderer }) });

        string path = $"{OutDir}/Veh_{spec.name}.prefab";
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        log.AppendLine($"  Veh_{spec.name}: {b.size.z:F2} x {b.size.x:F2} x {b.size.y:F2} m, entre ejes {wheelbase:F2} m, " +
                       $"giro {yaw:F0} grados, {combined.triangles.Length / 3} triangulos, color {(spec.randomColor ? "sorteado" : "fijo")}, peso {spec.weight}");
        return prefab.GetComponent<TrafficVehicle>();
    }

    /// <summary>Giro (grados) que lleva el eje principal del modelo a Z con el frente hacia +Z.</summary>
    private static float ForwardYaw(GameObject model, Spec spec)
    {
        // Puntos de todas las mallas en planta
        var pts = new List<Vector3>(); var frontPts = new List<Vector3>(); var backPts = new List<Vector3>();
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = mf.sharedMesh; if (mesh == null) continue;
            var mr = mf.GetComponent<MeshRenderer>(); var vs = mesh.vertices;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                string mn = mr != null && sm < mr.sharedMaterials.Length && mr.sharedMaterials[sm] != null ? mr.sharedMaterials[sm].name : "";
                bool front = mn.Contains("Headlights") || mn == "mat25";          // focos / parabrisas
                bool back = mn.Contains("TailLights") || mn == "mat8" || mn == "mat14";
                foreach (int idx in mesh.GetTriangles(sm))
                {
                    Vector3 w = model.transform.InverseTransformPoint(mf.transform.TransformPoint(vs[idx]));
                    pts.Add(w); if (front) frontPts.Add(w); if (back) backPts.Add(w);
                }
            }
        }
        double mx = pts.Average(p => p.x), mz = pts.Average(p => p.z);
        double sxx = 0, szz = 0, sxz = 0;
        foreach (var p in pts) { double dx = p.x - mx, dz = p.z - mz; sxx += dx * dx; szz += dz * dz; sxz += dx * dz; }
        double ang = 0.5 * System.Math.Atan2(2 * sxz, sxx - szz);
        Vector3 axis = new Vector3((float)System.Math.Cos(ang), 0f, (float)System.Math.Sin(ang));
        float f = frontPts.Count > 0 ? frontPts.Average(p => Vector3.Dot(p, axis)) : 1f;
        float k = backPts.Count > 0 ? backPts.Average(p => Vector3.Dot(p, axis)) : -1f;
        if (f < k) axis = -axis;                                     // el frente queda en +axis
        if (spec.flipForward) axis = -axis;
        float heading = Mathf.Atan2(axis.x, axis.z) * Mathf.Rad2Deg;   // rumbo del frente (0 = +Z)
        float yaw = -heading;
        return Mathf.Abs(yaw) < 0.5f ? 0f : yaw;
    }

    /// <summary>
    /// Deja horizontal el plano de apoyo de las ruedas: el punto mas bajo de cada cuadrante (izquierda/derecha,
    /// adelante/atras) y un plano y = a x + b z + c por esos cuatro puntos (minimos cuadrados). Gira el modelo solo
    /// si la inclinacion esta entre 0.2 y 8 grados. Devuelve los grados corregidos (0 si no hizo nada).
    /// </summary>
    private static float LevelModel(GameObject root, GameObject model)
    {
        Bounds b = LocalBounds(root, model);
        var low = new Vector3[4];
        var has = new bool[4];
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            foreach (var v in mf.sharedMesh.vertices)
            {
                Vector3 p = root.transform.InverseTransformPoint(mf.transform.TransformPoint(v));
                int q = (p.x < b.center.x ? 0 : 1) + (p.z < b.center.z ? 0 : 2);
                if (!has[q] || p.y < low[q].y) { low[q] = p; has[q] = true; }
            }
        }
        if (!(has[0] && has[1] && has[2] && has[3])) return 0f;

        // Minimos cuadrados para y = a x + b z + c
        double sxx = 0, sxz = 0, szz = 0, sx = 0, sz = 0, sy = 0, sxy = 0, szy = 0;
        foreach (var p in low) { sxx += p.x * p.x; sxz += p.x * p.z; szz += p.z * p.z; sx += p.x; sz += p.z; sy += p.y; sxy += p.x * p.y; szy += p.z * p.y; }
        double n = 4;
        var m = new double[3, 4] { { sxx, sxz, sx, sxy }, { sxz, szz, sz, szy }, { sx, sz, n, sy } };
        for (int c = 0; c < 3; c++)                       // eliminacion de Gauss
        {
            int piv = c;
            for (int r = c + 1; r < 3; r++) if (System.Math.Abs(m[r, c]) > System.Math.Abs(m[piv, c])) piv = r;
            for (int k = 0; k < 4; k++) { var t = m[c, k]; m[c, k] = m[piv, k]; m[piv, k] = t; }
            if (System.Math.Abs(m[c, c]) < 1e-12) return 0f;
            for (int r = 0; r < 3; r++)
            {
                if (r == c) continue;
                double f = m[r, c] / m[c, c];
                for (int k = c; k < 4; k++) m[r, k] -= f * m[c, k];
            }
        }
        float a = (float)(m[0, 3] / m[0, 0]), bz = (float)(m[1, 3] / m[1, 1]);
        Vector3 normal = new Vector3(-a, 1f, -bz).normalized;
        float tilt = Vector3.Angle(normal, Vector3.up);
        if (tilt < 0.2f || tilt > 8f) return 0f;
        // El giro se aplica en el marco de la raiz (el contenedor "Model" aun no tiene escala)
        model.transform.localRotation = Quaternion.FromToRotation(normal, Vector3.up) * model.transform.localRotation;
        return tilt;
    }

    /// <summary>Limites del modelo en el marco de la raiz.</summary>
    private static Bounds LocalBounds(GameObject root, GameObject model)
    {
        bool has = false; Bounds b = default;
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            foreach (var v in mf.sharedMesh.vertices)
            {
                Vector3 p = root.transform.InverseTransformPoint(mf.transform.TransformPoint(v));
                if (!has) { b = new Bounds(p, Vector3.zero); has = true; } else b.Encapsulate(p);
            }
        }
        return b;
    }

    /// <summary>Taxi: los triangulos de 'splitMat' por encima de una altura pasan a un submesh nuevo (techo amarillo).</summary>
    private static void SplitByHeight(Spec spec, GameObject root, GameObject model, StringBuilder log)
    {
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            var mr = mf.GetComponent<MeshRenderer>(); if (mr == null || mf.sharedMesh == null) continue;
            var mats = mr.sharedMaterials.ToList();
            int target = mats.FindIndex(m => m != null && m.name.EndsWith("_" + spec.splitMat));
            if (target < 0) continue;
            var src = mf.sharedMesh; var mesh = Object.Instantiate(src); mesh.name = $"{spec.name}_{src.name}_split";
            var verts = src.vertices; var tris = src.GetTriangles(target);
            var low = new List<int>(); var high = new List<int>();
            for (int i = 0; i < tris.Length; i += 3)
            {
                Vector3 c = (verts[tris[i]] + verts[tris[i + 1]] + verts[tris[i + 2]]) / 3f;
                float y = root.transform.InverseTransformPoint(mf.transform.TransformPoint(c)).y;
                (y > spec.splitAboveY ? high : low).AddRange(new[] { tris[i], tris[i + 1], tris[i + 2] });
            }
            if (high.Count == 0) continue;
            mesh.subMeshCount = src.subMeshCount + 1;
            for (int sm = 0; sm < src.subMeshCount; sm++) mesh.SetTriangles(sm == target ? low.ToArray() : src.GetTriangles(sm), sm);
            mesh.SetTriangles(high.ToArray(), src.subMeshCount);
            mf.sharedMesh = mesh;   // intermedia, en memoria (la que se guarda es la fusionada)
            mats.Add(OwnMaterial(spec.name, spec.splitMat + "_Roof", spec.splitColor, null));
            mr.sharedMaterials = mats.ToArray();
            log.AppendLine($"    {spec.name}: techo separado ({high.Count / 3} triangulos sobre {spec.splitAboveY} m)");
        }
    }

    /// <summary>
    /// Quita de las mallas las submallas con esos materiales y, de 'removeMatRear', los triangulos que quedan detras
    /// de removeRearOfZ (en el marco del vehiculo). Las mallas modificadas se guardan como assets.
    /// </summary>
    private static void RemoveSubmeshes(Spec spec, GameObject root, GameObject model, StringBuilder log)
    {
        int pieces = 0, trisRemoved = 0;
        foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
        {
            var mr = mf.GetComponent<MeshRenderer>(); if (mr == null || mf.sharedMesh == null) continue;
            var src = mf.sharedMesh; var mats = mr.sharedMaterials; var verts = src.vertices;
            var newTris = new List<int[]>(); var newMats = new List<Material>(); bool changed = false;
            for (int i = 0; i < mats.Length && i < src.subMeshCount; i++)
            {
                string mn = mats[i] != null ? mats[i].name : "";
                var tris = src.GetTriangles(i);
                if (spec.removeMats.Contains(mn)) { changed = true; trisRemoved += tris.Length / 3; continue; }
                if (mn == spec.removeMatRear)
                {
                    var keep = new List<int>();
                    for (int t = 0; t < tris.Length; t += 3)
                    {
                        Vector3 c = (verts[tris[t]] + verts[tris[t + 1]] + verts[tris[t + 2]]) / 3f;
                        if (root.transform.InverseTransformPoint(mf.transform.TransformPoint(c)).z >= spec.removeRearOfZ)
                            keep.AddRange(new[] { tris[t], tris[t + 1], tris[t + 2] });
                    }
                    if (keep.Count != tris.Length) { changed = true; trisRemoved += (tris.Length - keep.Count) / 3; }
                    tris = keep.ToArray();
                }
                newTris.Add(tris); newMats.Add(mats[i]);
            }
            if (!changed) continue;
            var mesh = Object.Instantiate(src); mesh.name = $"{spec.name}_{src.name}_clean";
            mesh.subMeshCount = newTris.Count;
            for (int k = 0; k < newTris.Count; k++) mesh.SetTriangles(newTris[k], k);
            mf.sharedMesh = mesh;   // intermedia, en memoria
            mr.sharedMaterials = newMats.ToArray();
            pieces++;
        }
        log.AppendLine($"    {spec.name}: {trisRemoved} triangulos quitados en {pieces} piezas");
    }

    /// <summary>
    /// Fusiona todas las mallas bajo 'from' en una sola malla en el marco de 'root'. Cada vertice lleva el color del
    /// material de su pieza (en espacio lineal si el proyecto es lineal); alfa = 1 en la carroceria (color sorteado).
    /// </summary>
    private static Mesh CombineToVertexColors(Spec spec, GameObject root, GameObject from, HashSet<Material> bodyMats)
    {
        var verts = new List<Vector3>(); var norms = new List<Vector3>(); var cols = new List<Color>(); var tris = new List<int>();
        bool linear = PlayerSettings.colorSpace == ColorSpace.Linear;
        foreach (var mf in from.GetComponentsInChildren<MeshFilter>(true))
        {
            var mr = mf.GetComponent<MeshRenderer>(); var mesh = mf.sharedMesh;
            if (mr == null || mesh == null || !mr.enabled) continue;
            var mv = mesh.vertices; var mn = mesh.normals; bool hasN = mn != null && mn.Length == mv.Length;
            var toRoot = root.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            var nMat = toRoot.inverse.transpose;
            for (int sm = 0; sm < mesh.subMeshCount && sm < mr.sharedMaterials.Length; sm++)
            {
                var mat = mr.sharedMaterials[sm]; if (mat == null) continue;
                Color c = mat.color; if (linear) c = c.linear;
                c.a = bodyMats.Contains(mat) ? 1f : 0f;
                var remap = new Dictionary<int, int>();
                var st = mesh.GetTriangles(sm);
                for (int t = 0; t < st.Length; t++)
                {
                    if (!remap.TryGetValue(st[t], out int ni))
                    {
                        ni = verts.Count; remap[st[t]] = ni;
                        verts.Add(toRoot.MultiplyPoint3x4(mv[st[t]]));
                        norms.Add(hasN ? nMat.MultiplyVector(mn[st[t]]).normalized : Vector3.up);
                        cols.Add(c);
                    }
                    tris.Add(ni);
                }
            }
        }
        // Se reutiliza el asset si existe (borrarlo y recrearlo en la misma ruta dejaba referencias nulas)
        string mp = $"{OutDir}/Meshes/Veh_{spec.name}_combined.asset";
        var outMesh = AssetDatabase.LoadAssetAtPath<Mesh>(mp);
        bool isNew = outMesh == null;
        if (isNew) outMesh = new Mesh { name = $"Veh_{spec.name}_combined" };
        outMesh.Clear();
        outMesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        outMesh.SetVertices(verts); outMesh.SetNormals(norms); outMesh.SetColors(cols); outMesh.SetTriangles(tris, 0);
        outMesh.RecalculateBounds();
        if (isNew) AssetDatabase.CreateAsset(outMesh, mp); else EditorUtility.SetDirty(outMesh);
        return outMesh;
    }

    private static Material VertexColorMaterial()
    {
        string p = $"{OutDir}/Materials/Vehicle_VertexColor.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(p);
        if (m == null) { m = new Material(Shader.Find("SimBici/VehicleVertexColor")); AssetDatabase.CreateAsset(m, p); }
        m.shader = Shader.Find("SimBici/VehicleVertexColor");
        m.enableInstancing = true;
        m.SetFloat("_Glossiness", 0.45f); m.SetFloat("_Metallic", 0.05f);
        EditorUtility.SetDirty(m);
        return m;
    }

    /// <summary>Material intermedio en memoria: solo aporta el color de la pieza a la malla fusionada.</summary>
    private static Material OwnMaterial(string vehicle, string matName, Color color, Material src)
    {
        var m = new Material(Shader.Find("Standard")) { name = $"{vehicle}_{matName}" };
        m.color = color;
        bool glass = matName.Contains("Window") || matName == "mat25" || matName == "mat17";
        m.SetFloat("_Glossiness", glass ? 0.85f : matName.Contains("Black") || matName == "mat23" ? 0.2f : 0.45f);
        m.SetFloat("_Metallic", glass ? 0.1f : 0.05f);
        if (src != null && src.color.a < 0.99f && matName == "mat25")
            m.color = new Color(0.12f, 0.16f, 0.18f);   // cristal del bus: opaco oscuro (el transparente cuesta en VR)
        return m;
    }

    // Perfil del bus. Solo se llena con los valores de partida cuando el asset no existe: si ya existe, se usa tal
    // como esta (F5 del plan de parametros), asi lo que se calibre en el asset no se pierde al reconstruir los prefabs.
    private static DriverProfile BusProfile(StringBuilder log)
    {
        const string p = "Assets/scripts/traffic/Profiles/DriverProfile_Bus.asset";
        var prof = AssetDatabase.LoadAssetAtPath<DriverProfile>(p);
        if (prof != null) { log.AppendLine($"  Perfil del bus: {p} (sin cambios)"); return prof; }
        prof = ScriptableObject.CreateInstance<DriverProfile>();
        // Bus urbano: mas lento, acelera y frena suave, deja mas espacio. [VERIFICAR] con observacion
        prof.speedFactorMean = 0.85f; prof.speedFactorSd = 0.05f; prof.speedFactorRange = new Vector2(0.7f, 1.0f);
        prof.timeHeadwayMean = 1.6f; prof.timeHeadwaySd = 0.2f; prof.timeHeadwayRange = new Vector2(1.2f, 2.2f);
        prof.minGapMean = 2.5f; prof.minGapSd = 0.3f; prof.minGapRange = new Vector2(2.0f, 3.5f);
        prof.maxAccelMean = 1.0f; prof.maxAccelSd = 0.1f; prof.maxAccelRange = new Vector2(0.8f, 1.3f);
        prof.comfortDecelMean = 1.5f; prof.comfortDecelSd = 0.2f; prof.comfortDecelRange = new Vector2(1.2f, 2.0f);
        prof.criticalGapMean = 5.5f; prof.criticalGapSd = 0.6f; prof.criticalGapRange = new Vector2(4.0f, 8.0f);
        AssetDatabase.CreateAsset(prof, p);
        log.AppendLine($"  Perfil del bus creado con los valores de partida: {p}");
        return prof;
    }

    /// <summary>
    /// La mezcla vive en el menu central (ConfiguracionExperimento.trafico.mezcla) desde F3. Los pesos que ya tiene
    /// el menu se respetan (F5): solo los prefabs nuevos entran con el peso de partida de Specs(), y salen los que ya
    /// no se construyen. Con el menu sin mezcla, entran todos con el peso de partida.
    /// </summary>
    private static void AssignSpawners(List<(TrafficVehicle prefab, float weight)> built, StringBuilder log)
    {
        var exp = Object.FindFirstObjectByType<Experimento>(FindObjectsInactive.Include);
        var cfg = exp != null ? exp.Asset : null;
        if (cfg == null) { log.AppendLine("  AVISO: no hay Experimento con configuracion en la escena; la mezcla no se guardo"); return; }
        Undo.RecordObject(cfg, "Mezcla de vehiculos");
        var previous = new Dictionary<string, float>();
        foreach (var o in cfg.trafico.mezcla ?? new List<VehicleOption>())
            if (o != null && o.prefab != null) previous[o.prefab.name] = o.weight;
        foreach (var b in built)
            if (!previous.ContainsKey(b.prefab.name)) log.AppendLine($"  Mezcla: {b.prefab.name} entra con peso {b.weight} (nuevo)");
        cfg.trafico.mezcla = built.Select(b => new VehicleOption
        {
            prefab = b.prefab,
            weight = previous.TryGetValue(b.prefab.name, out float w) ? w : b.weight,
        }).ToList();
        EditorUtility.SetDirty(cfg);
        AssetDatabase.SaveAssets();
        log.AppendLine($"  Mezcla en {cfg.name}: {string.Join(", ", cfg.trafico.mezcla.Select(o => $"{o.prefab.name} {o.weight}"))}");
    }

    private static void SetArray(SerializedProperty prop, List<Object> items)
    {
        prop.arraySize = items.Count;
        for (int i = 0; i < items.Count; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
    }

    private static float Round2(float x) => Mathf.Round(x * 100f) / 100f;

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
