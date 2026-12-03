// ============================================================
// NpcCyclistBuilder.cs
// SimBici > Build NPC Cyclists (E6 del plan de rutas, 2026-12-03):
//   1. Capa 11 "Cyclist" (la cuenta el CollisionDetector del participante).
//   2. Prefabs AssetsLab/Cyclists/NpcCyclist_<avatar>.prefab: la bici del
//      participante (VintageBike de playerBike 1.prefab, ya separada en
//      cuadro, ruedas y direccion) con un avatar Rocketbox de los peatones
//      sentado en el sillin, sin Animator: NpcCyclistRider lo posa por codigo
//      (torso inclinado hacia el manubrio, piernas a los pedales y manos a los
//      punos con IK de dos huesos). La escala del avatar se ajusta para que la
//      pierna alcance el pedal abajo (93 % del largo de la pierna).
//      Raiz con Rigidbody kinematico, BoxCollider y NpcCyclist en la capa 11.
//   3. Objeto "CiclistasNPC" con CyclistManager y los prefabs (conserva la
//      configuracion si ya existe).
// ============================================================

using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class NpcCyclistBuilder
{
    public const string LayerName = "Cyclist";
    public const int LayerIndex = 11;
    private const string BikePrefabPath = "Assets/AssetsLab/playerBike 1.prefab";
    private const string PedestrianDir = "Assets/AssetsLab/Pedestrians";
    private const string OutDir = "Assets/AssetsLab/Cyclists";
    private const string ManagerName = "CiclistasNPC";
    private static readonly string[] Avatars =
    {
        "Ped_Male_Adult_01", "Ped_Female_Adult_01", "Ped_Male_Adult_02", "Ped_Female_Adult_02", "Ped_Male_Adult_03", "Ped_Female_Adult_03",
    };

    private const float CrankM = 0.17f, PedalHalfM = 0.11f, MetersPerCrankRev = 4.2f;
    private static readonly Vector2 AnkleAbovePedal = new Vector2(0.07f, -0.04f);

    [MenuItem("SimBici/Build NPC Cyclists")]
    private static void Menu() => Debug.Log(Build());

    public static string Build()
    {
        if (EditorApplication.isPlaying) return "[NpcCyclists] Salir de Play antes de generar.";
        var log = new StringBuilder("[NpcCyclists]\n");
        if (!EnsureLayer(log)) return log.ToString();
        var bikePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BikePrefabPath);
        var vintage = bikePrefab != null ? bikePrefab.transform.Find(PlayerBikeModelBuilder.RootName) : null;
        if (vintage == null) return log + "  ERROR: no se encontro VintageBike en " + BikePrefabPath;
        RingBikeLaneEditor.EnsureFolder(OutDir);

        var prefabs = new List<NpcCyclist>();
        foreach (var avatarName in Avatars)
        {
            var avatarPrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PedestrianDir}/{avatarName}.prefab");
            if (avatarPrefab == null) { log.AppendLine($"  AVISO: falta {avatarName}"); continue; }
            var pf = BuildOne(vintage.gameObject, avatarPrefab, avatarName, log);
            if (pf != null) prefabs.Add(pf);
        }
        if (prefabs.Count == 0) return log + "  ERROR: no se armo ningun prefab";

        // Gestor en la escena
        var mgrGo = GameObject.Find(ManagerName);
        if (mgrGo == null) { mgrGo = new GameObject(ManagerName); Undo.RegisterCreatedObjectUndo(mgrGo, ManagerName); }
        var mgr = mgrGo.GetComponent<CyclistManager>();
        if (mgr == null) mgr = Undo.AddComponent<CyclistManager>(mgrGo);
        var so = new SerializedObject(mgr);
        var list = so.FindProperty("prefabs");
        list.arraySize = prefabs.Count;
        for (int i = 0; i < prefabs.Count; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = prefabs[i];
        so.ApplyModifiedProperties();
        log.AppendLine($"  {ManagerName}: CyclistManager con {prefabs.Count} prefabs ({so.FindProperty("npcPer100m").floatValue:0.##} por 100 m)");

        // El participante detecta los choques con los NPC
        foreach (var cd in Object.FindObjectsByType<CollisionDetector>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var cso = new SerializedObject(cd);
            var mask = cso.FindProperty("collisionLayers");
            if ((mask.intValue & (1 << LayerIndex)) == 0)
            {
                mask.intValue |= 1 << LayerIndex;
                cso.ApplyModifiedProperties();
                log.AppendLine($"  CollisionDetector ({cd.name}): agregada la capa {LayerName}");
            }
        }
        EditorSceneManager.MarkSceneDirty(mgrGo.scene);
        AssetDatabase.SaveAssets();
        return log.ToString();
    }

    private static NpcCyclist BuildOne(GameObject vintageSrc, GameObject avatarPrefab, string avatarName, StringBuilder log)
    {
        var root = new GameObject("NpcCyclist_" + avatarName) { layer = LayerIndex };
        try
        {
            // Bici, centrada en la raiz (z) y apoyada en y = 0
            var bike = Object.Instantiate(vintageSrc, root.transform);
            bike.name = "Bici";
            bike.transform.localPosition = Vector3.zero;
            bike.transform.localRotation = Quaternion.identity;
            var rearW = bike.transform.Find("RuedaTrasera");
            var frontW = bike.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "RuedaDelantera");
            var bar = bike.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "Handlebar");
            var frame = bike.transform.Find("Cuadro");
            if (rearW == null || frontW == null || bar == null || frame == null) { log.AppendLine("  ERROR: la bici no tiene Cuadro/RuedaTrasera/Handlebar/RuedaDelantera"); return null; }
            float midZ = (root.transform.InverseTransformPoint(rearW.position).z + root.transform.InverseTransformPoint(frontW.position).z) * 0.5f;
            bike.transform.localPosition = new Vector3(0f, 0f, -midZ);

            var frameV = Verts(frame, root.transform);
            float zR = root.transform.InverseTransformPoint(rearW.position).z, zF = root.transform.InverseTransformPoint(frontW.position).z;
            // Sillin: lo mas alto del cuadro en la mitad trasera
            var rearHalf = frameV.Where(v => v.z < 0f && v.z > zR - 0.1f).ToList();
            float topY = rearHalf.Max(v => v.y);
            var seatPts = rearHalf.Where(v => v.y > topY - 0.03f).ToList();
            Vector3 saddle = new Vector3(0f, topY, seatPts.Average(v => v.z));
            // Pedalier: centro de la caja de lo que hay entre las ruedas a baja altura (plato, bielas y pedales)
            var low = frameV.Where(v => v.y > 0.1f && v.y < 0.5f && v.z > zR + 0.3f && v.z < zF - 0.3f).ToList();
            Vector3 bb = low.Count > 0
                ? new Vector3(0f, (low.Min(v => v.y) + low.Max(v => v.y)) * 0.5f, (low.Min(v => v.z) + low.Max(v => v.z)) * 0.5f)
                : new Vector3(0f, 0.28f, (zR + zF) * 0.5f);
            // Punos: extremos del manubrio
            var barV = Verts(bar, root.transform);
            float barTop = barV.Max(v => v.y), width = barV.Max(v => v.x) - barV.Min(v => v.x);
            var gripsV = barV.Where(v => v.y > barTop - 0.15f && Mathf.Abs(v.x) > width * 0.35f).ToList();
            Vector3 gripL = Avg(gripsV.Where(v => v.x < 0f)), gripR = Avg(gripsV.Where(v => v.x > 0f));

            // Avatar sin Animator ni componentes de peaton
            var av = Object.Instantiate(avatarPrefab, root.transform);
            av.name = "Ciclista";
            av.transform.localPosition = Vector3.zero;
            av.transform.localRotation = Quaternion.identity;
            foreach (var c in av.GetComponentsInChildren<Component>(true).Reverse())
                if (!(c is Transform || c is Renderer || c is MeshFilter || c is LODGroup)) Object.DestroyImmediate(c);
            foreach (var smr in av.GetComponentsInChildren<SkinnedMeshRenderer>(true)) smr.updateWhenOffscreen = true;
            foreach (var t in av.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = LayerIndex;
            foreach (var t in bike.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = LayerIndex;

            Transform B(string n) => av.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Bip01 " + n);
            var bones = new[] { B("L Thigh"), B("L Calf"), B("L Foot"), B("R Thigh"), B("R Calf"), B("R Foot"),
                                B("L UpperArm"), B("L Forearm"), B("L Hand"), B("R UpperArm"), B("R Forearm"), B("R Hand") };
            var spine1 = B("Spine1"); var head = B("Head");
            if (bones.Any(b => b == null) || spine1 == null) { log.AppendLine($"  ERROR: {avatarName} sin esqueleto Bip01 completo"); return null; }

            // Escala: la pierna alcanza el pedal abajo al 93 % de su largo
            float legLen = Vector3.Distance(bones[3].position, bones[4].position) + Vector3.Distance(bones[4].position, bones[5].position);
            Vector3 hip0 = (bones[0].position + bones[3].position) * 0.5f;
            Vector3 hipTarget = saddle + new Vector3(0f, 0.07f, -0.03f);
            float reach = 0f;
            for (int deg = 0; deg < 360; deg += 10)
            {
                float a = deg * Mathf.Deg2Rad;
                Vector3 ankle = bb + new Vector3(PedalHalfM, Mathf.Cos(a) * CrankM + AnkleAbovePedal.x, Mathf.Sin(a) * CrankM + AnkleAbovePedal.y);
                reach = Mathf.Max(reach, Vector3.Distance(hipTarget + Vector3.right * 0.09f, ankle));
            }
            float scale = Mathf.Clamp(reach / (0.93f * legLen), 0.85f, 1.15f);
            av.transform.localScale = Vector3.one * scale;
            hip0 = (bones[0].position + bones[3].position) * 0.5f;
            av.transform.localPosition += hipTarget - root.transform.InverseTransformPoint(hip0);

            // Inclinacion del torso: la menor con la que los hombros quedan a ~92 % del brazo de los punos
            float armLen = Vector3.Distance(bones[9].position, bones[10].position) + Vector3.Distance(bones[10].position, bones[11].position);
            Quaternion spineBind = spine1.rotation;
            float lean = 45f;
            for (int deg = 0; deg <= 60; deg++)
            {
                spine1.rotation = Quaternion.AngleAxis(deg, root.transform.right) * spineBind;
                float dl = Vector3.Distance(bones[6].position, root.transform.TransformPoint(gripL));
                float dr = Vector3.Distance(bones[9].position, root.transform.TransformPoint(gripR));
                if (Mathf.Max(dl, dr) <= 0.92f * armLen) { lean = deg; break; }
            }
            spine1.rotation = spineBind;

            var rider = av.AddComponent<NpcCyclistRider>();
            rider.Setup(bones, spine1, head, root.transform, bb, CrankM, PedalHalfM, gripL, gripR, lean, MetersPerCrankRev);

            // Raiz: cuerpo cinematico y caja de choque
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.9f, 0f);
            box.size = new Vector3(0.65f, 1.8f, Mathf.Abs(zF - zR) + 0.7f);
            var npc = root.AddComponent<NpcCyclist>();
            npc.SetParts(frontW, rearW, rider);

            string path = $"{OutDir}/NpcCyclist_{avatarName}.prefab";
            var saved = PrefabUtility.SaveAsPrefabAsset(root, path);
            log.AppendLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "  {0}: sillin y={1:F2} z={2:F2}; pedalier y={3:F2} z={4:F2}; punos y={5:F2} z={6:F2} ({7:F2} m entre si); " +
                "escala {8:F2}, torso {9:F0} grados", System.IO.Path.GetFileName(path), saddle.y, saddle.z, bb.y, bb.z, gripL.y, gripL.z,
                gripR.x - gripL.x, scale, lean));
            return saved.GetComponent<NpcCyclist>();
        }
        finally { Object.DestroyImmediate(root); }
    }

    private static List<Vector3> Verts(Transform part, Transform root)
    {
        var result = new List<Vector3>();
        foreach (var mf in part.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var m = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            foreach (var v in mf.sharedMesh.vertices) result.Add(m.MultiplyPoint3x4(v));
        }
        return result;
    }

    private static Vector3 Avg(IEnumerable<Vector3> pts)
    {
        var l = pts.ToList();
        if (l.Count == 0) return Vector3.zero;
        Vector3 s = Vector3.zero;
        foreach (var p in l) s += p;
        return s / l.Count;
    }

    private static bool EnsureLayer(StringBuilder log)
    {
        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var slot = tagManager.FindProperty("layers").GetArrayElementAtIndex(LayerIndex);
        if (slot.stringValue == LayerName) return true;
        if (!string.IsNullOrEmpty(slot.stringValue)) { log.AppendLine($"  ERROR: la capa {LayerIndex} ya se usa como '{slot.stringValue}'"); return false; }
        slot.stringValue = LayerName;
        tagManager.ApplyModifiedProperties();
        log.AppendLine($"  Capa {LayerIndex} = {LayerName} (nueva)");
        return true;
    }
}
