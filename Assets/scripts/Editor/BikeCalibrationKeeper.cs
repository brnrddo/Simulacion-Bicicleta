// ============================================================
// BikeCalibrationKeeper.cs
// Al salir de Play, escribe en la escena la calibracion del manubrio y del
// espaciado de imanes capturada con los botones de BikeSensorProcessor
// (BikeSensorProcessor.SessionCalibration). Sin esto, Unity la descartaria
// al salir de Play. La escena queda modificada: hay que guardarla.
// ============================================================

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class BikeCalibrationKeeper
{
    private static int? min, center, max;
    private static float[] spacing;

    static BikeCalibrationKeeper()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode)
        {
            min = BikeSensorProcessor.SessionCalibration.Min;
            center = BikeSensorProcessor.SessionCalibration.Center;
            max = BikeSensorProcessor.SessionCalibration.Max;
            spacing = BikeSensorProcessor.SessionCalibration.MagnetSpacing;
            BikeSensorProcessor.SessionCalibration.Clear();
        }
        else if (state == PlayModeStateChange.EnteredEditMode)
        {
            if (min.HasValue || center.HasValue || max.HasValue || spacing != null) WriteToScene();
            min = center = max = null;
            spacing = null;
        }
    }

    private static void WriteToScene()
    {
        var sensors = Object.FindObjectsByType<BikeSensorProcessor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (sensors.Length == 0) return;
        foreach (var s in sensors)
        {
            var so = new SerializedObject(s);
            if (min.HasValue) so.FindProperty("potRawMin").intValue = min.Value;
            if (center.HasValue) so.FindProperty("potRawCenter").intValue = center.Value;
            if (max.HasValue) so.FindProperty("potRawMax").intValue = max.Value;
            var sp = so.FindProperty("magnetSpacingScale");
            if (spacing != null && sp != null)
            {
                sp.arraySize = spacing.Length;
                for (int i = 0; i < spacing.Length; i++) sp.GetArrayElementAtIndex(i).floatValue = spacing[i];
            }
            so.ApplyModifiedProperties();   // con Undo
            EditorSceneManager.MarkSceneDirty(s.gameObject.scene);
        }
        Debug.LogWarning("[BikeCalibrationKeeper] Calibracion capturada en Play escrita en la escena" +
                         $" (min {Show(min)}, centro {Show(center)}, max {Show(max)}" +
                         (spacing != null ? ", espaciado de imanes" : "") + "). Guardar la escena para conservarla.");
    }

    private static string Show(int? v) => v.HasValue ? v.Value.ToString() : "sin cambio";
}
