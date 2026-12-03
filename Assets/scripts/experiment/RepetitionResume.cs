// ============================================================
// RepetitionResume.cs
// Desde que repeticion retomar a un participante (2026-12-03): se miran los
// _meta.txt de la carpeta de registros de ese participante y condicion
// (<participante>_<condicion>_rep<NN>_<fecha>_meta.txt). Una repeticion esta
// HECHA si su _meta.txt tiene trial_end (llego a la meta o el experimentador
// la termino con la tecla). La siguiente es la mayor hecha + 1: si una quedo a
// medias (se cerro Unity antes del fin), se vuelve a hacer con el mismo numero
// y la misma semilla.
// Logica pura, testeable en EditMode (Scan lee archivos; Next no).
// ============================================================

using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

public static class RepetitionResume
{
    /// <summary>Repeticion siguiente: la mayor hecha + 1 (1 si no hay ninguna).</summary>
    public static int Next(IEnumerable<(int repetition, bool finished)> sessions)
    {
        int maxDone = 0;
        foreach (var (rep, finished) in sessions)
            if (finished && rep > maxDone) maxDone = rep;
        return maxDone + 1;
    }

    /// <summary>Numero de repeticion de un _meta.txt de ese participante y condicion (null si es de otro).</summary>
    public static int? RepetitionOf(string fileName, string participantFileId, string conditionFileId)
    {
        var m = Regex.Match(fileName, "^" + Regex.Escape(participantFileId) + "_" + Regex.Escape(conditionFileId) + @"_rep(\d+)_.*_meta\.txt$");
        return m.Success ? int.Parse(m.Groups[1].Value) : (int?)null;
    }

    /// <summary>Sesiones registradas de ese participante y condicion en la carpeta: (repeticion, terminada).</summary>
    public static List<(int, bool)> Scan(string folder, string participantFileId, string conditionFileId)
    {
        var result = new List<(int, bool)>();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return result;
        foreach (var path in Directory.GetFiles(folder, "*_meta.txt"))
        {
            int? rep = RepetitionOf(Path.GetFileName(path), participantFileId, conditionFileId);
            if (!rep.HasValue) continue;
            bool finished = false;
            try
            {
                foreach (var line in File.ReadLines(path))
                    if (line.StartsWith("trial_end=")) { finished = true; break; }
            }
            catch (IOException) { }
            result.Add((rep.Value, finished));
        }
        return result;
    }
}
