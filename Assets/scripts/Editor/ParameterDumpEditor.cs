// ============================================================
// ParameterDumpEditor.cs
// SimBici > Dump Scene Parameters (F0 del plan de parametros, 2026-12-03):
// vuelca a texto TODOS los valores serializados de los componentes de SimBici
// (asamblea SimBici) de las escenas abiertas, en
// Documentacion/Parametros_escena_<escena>.txt. Sirve de referencia antes de
// limpiar o mover parametros (F1-F3) y para comparar despues: el archivo va a
// git y un diff muestra que cambio.
//   - Componentes con hasta 5 instancias: cada una completa, con su ruta en la
//     jerarquia.
//   - Componentes con mas instancias (carriles, tramos, autos estacionados...):
//     un resumen por campo con los valores distintos y cuantas veces aparece
//     cada uno; de las listas solo el largo.
//   - Listas de mas de 12 elementos: solo el largo.
// Referencias: nombre del objeto o ruta del asset.
// Al final, el menu central (ConfiguracionExperimento) que usa la escena.
// ============================================================

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ParameterDumpEditor
{
    private const int MaxInstancesInFull = 5;
    private const int MaxArrayInFull = 12;
    private const int MaxDistinctValues = 8;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [MenuItem("SimBici/Dump Scene Parameters")]
    private static void Menu() => Debug.Log(Dump());

    public static string Dump()
    {
        var log = new StringBuilder("[ParameterDump]\n");
        for (int si = 0; si < EditorSceneManager.sceneCount; si++)
        {
            var scene = EditorSceneManager.GetSceneAt(si);
            if (!scene.isLoaded) continue;
            var comps = scene.GetRootGameObjects()
                             .SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true))
                             .Where(c => c != null && c.GetType().Assembly.GetName().Name == "SimBici")
                             .ToList();
            var byType = comps.GroupBy(c => c.GetType().Name).OrderBy(g => g.Key, System.StringComparer.Ordinal);

            var sb = new StringBuilder();
            sb.AppendLine($"# Parametros de SimBici en {scene.path}");
            sb.AppendLine("# Generado por SimBici > Dump Scene Parameters. No editar a mano.");
            sb.AppendLine($"# {comps.Count} componentes de {byType.Count()} tipos.");
            sb.AppendLine("#");
            sb.AppendLine("# Tipos (instancias): " + string.Join(", ", byType.Select(g => $"{g.Key} ({g.Count()})")));
            sb.AppendLine();

            foreach (var g in byType)
            {
                var list = g.OrderBy(c => HierarchyPath(c.transform), System.StringComparer.Ordinal).ToList();
                if (list.Count <= MaxInstancesInFull)
                {
                    foreach (var c in list)
                    {
                        sb.AppendLine($"## {g.Key} — {HierarchyPath(c.transform)}{(c.gameObject.activeInHierarchy ? "" : " (inactivo)")}{(c.enabled ? "" : " (deshabilitado)")}");
                        foreach (var (path, value) in Fields(c, summary: false)) sb.AppendLine($"  {path} = {value}");
                        sb.AppendLine();
                    }
                }
                else
                {
                    sb.AppendLine($"## {g.Key} — {list.Count} instancias (resumen por campo)");
                    var values = new Dictionary<string, Dictionary<string, int>>();
                    var order = new List<string>();
                    foreach (var c in list)
                        foreach (var (path, value) in Fields(c, summary: true))
                        {
                            if (!values.TryGetValue(path, out var counts)) { counts = new Dictionary<string, int>(); values[path] = counts; order.Add(path); }
                            counts[value] = counts.TryGetValue(value, out int n) ? n + 1 : 1;
                        }
                    foreach (var path in order)
                    {
                        var counts = values[path].OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, System.StringComparer.Ordinal).ToList();
                        string shown = string.Join(" | ", counts.Take(MaxDistinctValues).Select(kv => counts.Count == 1 ? kv.Key : $"{kv.Key} (x{kv.Value})"));
                        if (counts.Count > MaxDistinctValues) shown += $" | ... ({counts.Count} valores distintos)";
                        sb.AppendLine($"  {path} = {shown}");
                    }
                    sb.AppendLine();
                }
            }

            // Menu central (ConfiguracionExperimento) que usa la escena: desde F3 muchos valores viven ahi
            var exp = comps.OfType<Experimento>().FirstOrDefault();
            if (exp != null && exp.Asset != null)
            {
                sb.AppendLine($"## ConfiguracionExperimento — {AssetDatabase.GetAssetPath(exp.Asset)}");
                foreach (var (path, value) in Fields(exp.Asset, summary: false)) sb.AppendLine($"  {path} = {value}");
                sb.AppendLine();
            }

            string name = string.IsNullOrEmpty(scene.name) ? "sin_nombre" : scene.name;
            string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Documentacion");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"Parametros_escena_{name}.txt");
            File.WriteAllText(file, sb.ToString().Replace("\r\n", "\n"), new UTF8Encoding(false));
            log.AppendLine($"  {scene.path}: {comps.Count} componentes de {byType.Count()} tipos -> {file}");
        }
        return log.ToString();
    }

    /// <summary>Campos visibles de un componente como (ruta, valor). En resumen, sin los elementos de las listas.</summary>
    private static IEnumerable<(string path, string value)> Fields(Object c, bool summary)
    {
        var so = new SerializedObject(c);
        var it = so.GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = false;
            if (it.propertyPath == "m_Script" || it.propertyPath.EndsWith(".Array.size")) continue;
            string path = it.propertyPath.Replace(".Array.data[", "[");
            if (it.isArray && it.propertyType != SerializedPropertyType.String)
            {
                yield return (path, $"[{it.arraySize} elementos]");
                enter = !summary && it.arraySize <= MaxArrayInFull;
                continue;
            }
            if (it.propertyType == SerializedPropertyType.Generic) { enter = true; continue; }
            yield return (path, Value(it));
        }
    }

    private static string Value(SerializedProperty p)
    {
        switch (p.propertyType)
        {
            case SerializedPropertyType.Integer: return p.longValue.ToString(Inv);
            case SerializedPropertyType.Boolean: return p.boolValue ? "true" : "false";
            case SerializedPropertyType.Float: return p.floatValue.ToString("0.######", Inv);
            case SerializedPropertyType.String: return "\"" + p.stringValue + "\"";
            case SerializedPropertyType.Enum:
                return p.enumValueIndex >= 0 && p.enumValueIndex < p.enumNames.Length ? p.enumNames[p.enumValueIndex] : p.intValue.ToString(Inv);
            case SerializedPropertyType.LayerMask:
            {
                int m = p.intValue;
                var names = Enumerable.Range(0, 32).Where(i => (m & (1 << i)) != 0).Select(i => string.IsNullOrEmpty(LayerMask.LayerToName(i)) ? i.ToString(Inv) : LayerMask.LayerToName(i));
                return $"{m} ({string.Join(", ", names)})";
            }
            case SerializedPropertyType.ObjectReference:
            {
                var o = p.objectReferenceValue;
                if (o == null) return "null";
                string ap = AssetDatabase.GetAssetPath(o);
                return string.IsNullOrEmpty(ap) ? $"{o.name} ({o.GetType().Name})" : ap;
            }
            case SerializedPropertyType.Vector2: return F(p.vector2Value.x, p.vector2Value.y);
            case SerializedPropertyType.Vector3: return F(p.vector3Value.x, p.vector3Value.y, p.vector3Value.z);
            case SerializedPropertyType.Vector4: return F(p.vector4Value.x, p.vector4Value.y, p.vector4Value.z, p.vector4Value.w);
            case SerializedPropertyType.Vector2Int: return $"({p.vector2IntValue.x}, {p.vector2IntValue.y})";
            case SerializedPropertyType.Vector3Int: return $"({p.vector3IntValue.x}, {p.vector3IntValue.y}, {p.vector3IntValue.z})";
            case SerializedPropertyType.Color: return F(p.colorValue.r, p.colorValue.g, p.colorValue.b, p.colorValue.a);
            case SerializedPropertyType.Quaternion: return F(p.quaternionValue.eulerAngles.x, p.quaternionValue.eulerAngles.y, p.quaternionValue.eulerAngles.z) + " (euler)";
            case SerializedPropertyType.Bounds: return $"centro {F(p.boundsValue.center.x, p.boundsValue.center.y, p.boundsValue.center.z)} tamano {F(p.boundsValue.size.x, p.boundsValue.size.y, p.boundsValue.size.z)}";
            case SerializedPropertyType.Rect: return F(p.rectValue.x, p.rectValue.y, p.rectValue.width, p.rectValue.height);
            case SerializedPropertyType.AnimationCurve: return $"curva ({p.animationCurveValue.length} puntos)";
            default: return $"({p.propertyType})";
        }
    }

    private static string F(params float[] v) => "(" + string.Join(", ", v.Select(x => x.ToString("0.####", Inv))) + ")";

    private static string HierarchyPath(Transform t)
    {
        var parts = new List<string>();
        for (var x = t; x != null; x = x.parent) parts.Add(x.name);
        parts.Reverse();
        return string.Join("/", parts);
    }
}
