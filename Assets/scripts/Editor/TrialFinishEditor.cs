// ============================================================
// TrialFinishEditor.cs
// SimBici > Place Trial Finish (E7, 2026-12-03): pone la meta de la
// repeticion ("Meta_C3") cruzando el carril de llegada a C3 a
// 'BeforeEndM' metros de su final, mirando en su sentido, y la asigna al
// TrialManager del objeto "experiment" (lo agrega si falta). Ahi ya
// confluyen los tres caminos (la bajada de la vereda entra antes).
// ============================================================

using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Splines;

public static class TrialFinishEditor
{
    private const string LaneName = "Lane_North_03";
    private const string FinishName = "Meta_C3";
    private const float BeforeEndM = 13f;

    [MenuItem("SimBici/Place Trial Finish")]
    private static void Menu() => Debug.Log(Build());

    public static string Build()
    {
        var log = new StringBuilder("[TrialFinish]\n");
        var lane = GameObject.Find(LaneName);
        var exp = GameObject.Find("experiment");
        if (lane == null || exp == null) return log + "  ERROR: falta " + (lane == null ? LaneName : "el objeto experiment");
        var c = lane.GetComponent<SplineContainer>();
        float len = c.Spline.GetLength();
        float t = c.Spline.ConvertIndexUnit(Mathf.Max(0f, len - BeforeEndM), PathIndexUnit.Distance, PathIndexUnit.Normalized);
        Vector3 p = c.transform.TransformPoint((Vector3)c.Spline.EvaluatePosition(t));
        Vector3 f = c.transform.TransformDirection((Vector3)c.Spline.EvaluateTangent(t)); f.y = 0f; f.Normalize();

        var finish = GameObject.Find(FinishName);
        if (finish == null) { finish = new GameObject(FinishName); Undo.RegisterCreatedObjectUndo(finish, FinishName); }
        Undo.RecordObject(finish.transform, FinishName);
        finish.transform.SetPositionAndRotation(new Vector3(p.x, 0f, p.z), Quaternion.LookRotation(f, Vector3.up));
        var nodes = GameObject.Find("Nodos_OD");
        if (nodes != null) finish.transform.SetParent(nodes.transform, true);

        var tm = exp.GetComponent<TrialManager>();
        if (tm == null) tm = Undo.AddComponent<TrialManager>(exp);
        var so = new SerializedObject(tm);
        so.FindProperty("finishLine").objectReferenceValue = finish.transform;
        so.ApplyModifiedProperties();
        EditorSceneManager.MarkSceneDirty(exp.scene);
        log.AppendLine($"  {FinishName} en ({p.x:F1}, {p.z:F1}), {BeforeEndM} m antes del final de {LaneName}, mirando a ({f.x:F2}, {f.z:F2}); asignada a TrialManager");
        return log.ToString();
    }
}
