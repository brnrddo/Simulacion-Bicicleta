// ============================================================
// ExperimentoEditor.cs
// Inspector de Experimento: boton para elegir el archivo CSV del participante
// y resumen de lo que se leyo (o el error), para revisarlo antes de Play.
// ============================================================

using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(Experimento))]
public class ExperimentoEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var exp = (Experimento)target;
        EditorGUILayout.Space();
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Elegir archivo del participante..."))
            {
                string start = string.IsNullOrWhiteSpace(exp.ArchivoParticipante) ? "" : Path.GetDirectoryName(Experimento.RutaCompleta(exp.ArchivoParticipante));
                string path = EditorUtility.OpenFilePanel("Archivo del participante", start, "csv");
                if (!string.IsNullOrEmpty(path))
                {
                    Undo.RecordObject(exp, "Archivo del participante");
                    string project = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace(Path.DirectorySeparatorChar, '/') + "/";
                    exp.ArchivoParticipante = path.StartsWith(project) ? path.Substring(project.Length) : path;
                    EditorUtility.SetDirty(exp);
                }
            }
            if (GUILayout.Button("Quitar", GUILayout.Width(60)))
            {
                Undo.RecordObject(exp, "Archivo del participante");
                exp.ArchivoParticipante = "";
                EditorUtility.SetDirty(exp);
            }
        }

        if (string.IsNullOrWhiteSpace(exp.ArchivoParticipante))
        {
            EditorGUILayout.HelpBox("Sin archivo del participante: se usan los valores del menu (modo pruebas).", MessageType.Info);
            return;
        }
        string full = Experimento.RutaCompleta(exp.ArchivoParticipante);
        if (!File.Exists(full)) { EditorGUILayout.HelpBox("No existe " + full, MessageType.Error); return; }
        var warnings = new List<string>();
        var p = ParticipantFile.Parse(File.ReadAllText(full), out string error, warnings);
        if (p == null) { EditorGUILayout.HelpBox(error, MessageType.Error); return; }
        var lines = new List<string>
        {
            $"Participante {p.participante}, repeticion {exp.Repeticion} de {(p.repeticiones.HasValue ? p.repeticiones.Value.ToString() : "?")}, " +
            $"semilla {ParticipantFile.DeriveSeed(p.participante, exp.Repeticion)}",
        };
        if (p.od.Count > 0) lines.Add("Matriz: " + string.Join(", ", p.od.ConvertAll(o => $"{o.from}->{o.to} {o.mean:0.#}")) +
                                      $" veh/h (DE {p.deMatrizPct ?? ParticipantSettings.DefaultSdPct:0.#} %)");
        if (p.estacionadosPct.HasValue) lines.Add($"Autos estacionados: {p.estacionadosPct:0.#} de 100");
        if (p.ciclistasPor100m.HasValue) lines.Add($"Ciclistas NPC: {p.ciclistasPor100m:0.##} por 100 m");
        if (p.peatonesPor100m.HasValue) lines.Add($"Peatones: {p.peatonesPor100m:0.##} por 100 m");
        EditorGUILayout.HelpBox(string.Join("\n", lines), MessageType.None);
        foreach (var w in warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
    }
}
