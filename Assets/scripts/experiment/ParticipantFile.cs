// ============================================================
// ParticipantFile.cs
// Archivo CSV del participante (F3b del plan de parametros, 2026-12-03):
// lo que cambia entre participantes, entregado antes de empezar. Un archivo
// por participante: una fila con los nombres de las columnas y una fila con
// los valores, p. ej.
//
//   participante;repeticiones;C2_C3;C2_C1;C4_C1;C4_C3;de_matriz_pct;estacionados;ciclistas_por_100m;peatones_por_100m
//   P07;6;500;10;500;10;10;50;2;8
//
// Columnas (todas opcionales salvo 'participante'; la que falta toma el valor
// del menu central y se avisa):
//   participante        id del participante (nombre de los archivos de registro)
//   repeticiones        cuantas repeticiones hace
//   C<o>_C<d>           media de esa celda de la matriz origen-destino (veh/h);
//                       en cada repeticion se sortea con una normal
//   de_matriz_pct       desviacion estandar de cada celda, % de su media (10)
//   estacionados        0-100: 0 = ningun auto estacionado, 100 = todos los grupos
//                       (probabilidad de cada grupo de la ruta de berma)
//   ciclistas_por_100m  ciclistas NPC en la ciclovia exterior
//   peatones_por_100m   densidad de peatones
// Separador ',' o ';' (Excel en espanol guarda con ';' y coma decimal); se
// acepta coma o punto decimal con ';'.
// La semilla de cada repeticion sale del participante y del numero de
// repeticion (DeriveSeed): la misma combinacion repite el mismo sorteo.
// Logica pura (sin Unity), testeable en EditMode.
// ============================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

public class ParticipantSettings
{
    public string participante;
    public int? repeticiones;
    /// <summary>Media de cada par origen-destino (veh/h), en el orden del archivo. Vacio = matriz del menu.</summary>
    public readonly List<(string from, string to, float mean)> od = new List<(string, string, float)>();
    public float? deMatrizPct;
    public float? estacionadosPct;
    public float? ciclistasPor100m;
    public float? peatonesPor100m;
    /// <summary>Columnas y valores tal como venian (para _meta.txt).</summary>
    public readonly List<(string column, string value)> raw = new List<(string, string)>();

    public const float DefaultSdPct = 10f;

    /// <summary>Matriz OD con las medias del archivo (null si no trae ninguna celda).</summary>
    public OdMatrixFile ToMatrix()
    {
        if (od.Count == 0) return null;
        float pct = deMatrizPct ?? DefaultSdPct;
        var m = new OdMatrixFile();
        foreach (var (from, to, mean) in od)
            m.pairs.Add(new OdPair { from = from, to = to, meanVehPerHour = mean, sdVehPerHour = mean * pct / 100f });
        return m;
    }
}

public static class ParticipantFile
{
    private static readonly Regex OdColumn = new Regex(@"^(C\d+)_(C\d+)$", RegexOptions.IgnoreCase);

    private static readonly HashSet<string> Known = new HashSet<string>
    {
        "participante", "repeticiones", "de_matriz_pct", "estacionados", "ciclistas_por_100m", "peatones_por_100m",
    };

    /// <summary>
    /// Lee el CSV. Devuelve null (y 'error') si no se puede usar: sin las dos filas, sin 'participante', o un
    /// numero que no se entiende. 'warnings' recibe las columnas desconocidas o fuera de rango.
    /// </summary>
    public static ParticipantSettings Parse(string text, out string error, List<string> warnings)
    {
        error = null;
        if (text == null) { error = "archivo vacio"; return null; }
        text = text.TrimStart('﻿');
        var lines = new List<string>();
        foreach (var l in text.Split('\n'))
        {
            string t = l.Trim('\r', ' ', '\t');
            if (t.Length > 0 && !t.StartsWith("#")) lines.Add(t);
        }
        if (lines.Count < 2) { error = "faltan filas: se espera una fila de nombres y una de valores"; return null; }
        if (lines.Count > 2) warnings?.Add($"el archivo tiene {lines.Count} filas: se usa solo la primera de valores");

        char sep = lines[0].Contains(";") ? ';' : ',';
        string[] head = lines[0].Split(sep), vals = lines[1].Split(sep);
        if (vals.Length != head.Length) { error = $"la fila de valores tiene {vals.Length} columnas y la de nombres {head.Length}"; return null; }

        var s = new ParticipantSettings();
        for (int i = 0; i < head.Length; i++)
        {
            string col = head[i].Trim().Trim('"').ToLowerInvariant(), v = vals[i].Trim().Trim('"');
            s.raw.Add((col, v));
            if (col == "participante") { s.participante = v; continue; }

            var m = OdColumn.Match(col);
            if (!m.Success && !Known.Contains(col)) { warnings?.Add($"columna desconocida: {head[i].Trim()}"); continue; }
            if (v.Length == 0) continue;   // vacio = valor del menu
            if (!TryNumber(v, sep, out float x)) { error = $"'{v}' no es un numero (columna {head[i].Trim()})"; return null; }

            if (m.Success) { s.od.Add((m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.ToUpperInvariant(), Math.Max(0f, x))); continue; }
            switch (col)
            {
                case "repeticiones":
                    if (x < 1f || x != (float)Math.Round(x)) { error = $"repeticiones debe ser un entero >= 1 ({v})"; return null; }
                    s.repeticiones = (int)x; break;
                case "de_matriz_pct": s.deMatrizPct = Math.Max(0f, x); break;
                case "estacionados":
                    if (x < 0f || x > 100f) warnings?.Add($"estacionados fuera de 0-100 ({v}): se recorta");
                    s.estacionadosPct = Math.Min(100f, Math.Max(0f, x)); break;
                case "ciclistas_por_100m": s.ciclistasPor100m = Math.Max(0f, x); break;
                case "peatones_por_100m": s.peatonesPor100m = Math.Max(0f, x); break;
            }
        }
        if (string.IsNullOrWhiteSpace(s.participante)) { error = "falta la columna 'participante' o esta vacia"; return null; }
        foreach (var k in new[] { "repeticiones", "estacionados", "ciclistas_por_100m", "peatones_por_100m" })
            if (!s.raw.Exists(r => r.column == k)) warnings?.Add($"falta la columna {k}: se usa el valor del menu central");
        if (s.od.Count == 0) warnings?.Add("no hay columnas de la matriz (C2_C3, ...): se usa la matriz del menu central");
        return s;
    }

    /// <summary>Numero con punto decimal; con separador ';' tambien acepta coma decimal.</summary>
    public static bool TryNumber(string v, char sep, out float x)
    {
        if (sep == ';') v = v.Replace(',', '.');
        return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out x);
    }

    /// <summary>
    /// Semilla de una repeticion: hash FNV-1a de "participante#repeticion" (estable entre maquinas y versiones,
    /// a diferencia de string.GetHashCode), positiva.
    /// </summary>
    public static int DeriveSeed(string participant, int repetition)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (byte b in System.Text.Encoding.UTF8.GetBytes((participant ?? "").Trim() + "#" + repetition.ToString(CultureInfo.InvariantCulture)))
            {
                h ^= b;
                h *= 16777619;
            }
            return (int)(h & 0x7FFFFFFF);
        }
    }
}
