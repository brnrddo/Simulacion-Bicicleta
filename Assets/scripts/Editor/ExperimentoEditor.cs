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
        SimBiciInspectorGUI.Draw(serializedObject);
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
            bool reg = exp.Asset != null && exp.Asset.sesion.registrarPruebas;
            EditorGUILayout.HelpBox($"Modo pruebas: sin archivo del participante, el id es {ConfiguracionExperimento.Sesion.IdPruebas}, se usan los valores del menu" +
                                    (reg ? " y se registra (registrarPruebas esta activo)." : " y NO se registra nada."), MessageType.Info);
            return;
        }
        string full = Experimento.RutaCompleta(exp.ArchivoParticipante);
        if (!File.Exists(full)) { EditorGUILayout.HelpBox("No existe " + full, MessageType.Error); return; }
        var warnings = new List<string>();
        var p = ParticipantFile.Parse(File.ReadAllText(full), out string error, warnings);
        if (p == null) { EditorGUILayout.HelpBox(error, MessageType.Error); return; }
        var ses = exp.Asset != null ? exp.Asset.sesion : new ConfiguracionExperimento.Sesion();
        int total = p.repeticiones ?? ses.repeticiones;
        int rep = Experimento.RepeticionRetomada(p.participante, ses.condicion, ses.carpetaRegistros);
        var lines = new List<string>
        {
            rep > total
                ? $"Participante {p.participante}: ya hizo sus {total} repeticiones (segun los registros de la condicion {ses.condicion}). No hay nada que correr."
                : $"Participante {p.participante}: empieza en la repeticion {rep} de {total} ({rep - 1} hechas en los registros), semilla {ParticipantFile.DeriveSeed(p.participante, rep)}",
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
