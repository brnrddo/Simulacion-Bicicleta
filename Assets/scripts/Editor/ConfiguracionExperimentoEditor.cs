// ============================================================
// ConfiguracionExperimentoEditor.cs
// Inspector del menu central (F4 del plan de parametros). Igual al de Unity,
// mas los tres valores clave del perfil de conductores (velocidad respecto
// del limite, separacion y paciencia antes de adelantar) debajo de la
// seccion Trafico. Esos valores viven en el asset del perfil (DriverProfile):
// editarlos aqui cambia ese asset, y el resto del perfil (desviaciones,
// rangos, IDM) sigue en el asset, plegado en "Avanzado".
// ============================================================

using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(ConfiguracionExperimento))]
public class ConfiguracionExperimentoEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var it = serializedObject.GetIterator();
        for (bool enter = true; it.NextVisible(enter); enter = false)
        {
            using (new EditorGUI.DisabledScope(it.propertyPath == "m_Script"))
                EditorGUILayout.PropertyField(it, true);
            if (it.propertyPath == "trafico" && it.isExpanded)
            {
                EditorGUI.indentLevel++;
                DrawPerfil();
                EditorGUI.indentLevel--;
            }
        }
        serializedObject.ApplyModifiedProperties();
    }

    // Campo simple (sin los encabezados del DriverProfile)
    private static void Campo(SerializedObject so, string campo, string etiqueta, string ayuda)
    {
        var p = so.FindProperty(campo);
        if (p == null) return;
        EditorGUI.BeginChangeCheck();
        float v = EditorGUILayout.FloatField(new GUIContent(etiqueta, ayuda), p.floatValue);
        if (EditorGUI.EndChangeCheck()) p.floatValue = v;
    }

    private void DrawPerfil()
    {
        var cfg = (ConfiguracionExperimento)target;
        var perfil = cfg.trafico.perfilConductores;
        if (perfil == null)
        {
            EditorGUILayout.HelpBox("Trafico: sin perfil de conductores asignado.", MessageType.Warning);
            return;
        }
        using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
        {
            EditorGUILayout.LabelField($"Conductores (asset {perfil.name}, se edita ese asset)", EditorStyles.boldLabel);
            var so = new SerializedObject(perfil);
            so.Update();
            Campo(so, "speedFactorMean", "Velocidad / limite (media)", "Factor de la velocidad deseada respecto del limite del carril. 1.0 = al limite.");
            Campo(so, "timeHeadwayMean", "Separacion entre autos (s)", "Tiempo de separacion T del IDM, media.");
            Campo(so, "followBeforeOvertakeMean", "Paciencia antes de adelantar (s)", "Tiempo siguiendo al ciclista antes de adelantarlo, media.");
            so.ApplyModifiedProperties();
        }
    }
}
