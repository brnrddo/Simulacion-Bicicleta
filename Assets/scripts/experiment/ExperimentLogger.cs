// ============================================================
// ExperimentLogger.cs
// Escribe tres archivos por sesion en Documentos/SimBici/Logs:
//   <participante>_<condicion>_rep<NN>_<fecha>_meta.txt        parametros de la sesion
//   <participante>_<condicion>_rep<NN>_<fecha>_continuous.csv  estado del ciclista a 90 Hz
//   <participante>_<condicion>_rep<NN>_<fecha>_events.csv      todo lo que pase por EventBus
// Punto decimal SIEMPRE con InvariantCulture: con configuracion regional
// chilena Windows escribe "3,14" y el CSV queda con columnas corridas.
// ============================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

[DefaultExecutionOrder(100)]  // despues de BicycleController (0) y RiderRoute (50)
public class ExperimentLogger : MonoBehaviour
{
    // Del menu central (ConfiguracionExperimento, via Experimento.Config): unica fuente de estos valores
    private string participantId => Experimento.Config.sesion.participante;
    private string conditionId => Experimento.Config.sesion.condicion;
    private string outputFolder => Experimento.Config.sesion.carpetaRegistros;
    private bool logContinuous => Experimento.Config.sesion.guardarRegistroContinuo;

    // Participante, condicion, carpeta y registro continuo: en el menu (seccion Sesion)
    [SerializeField, AutoRef] private BicycleController bike;
    [Tooltip("Opcional. Sin ruta, las columnas de ruta quedan vacias.")]
    [SerializeField, AutoRef] private RiderRoute route;

    [Tooltip("Cada cuanto se escriben los archivos a disco (s).")]
    [SerializeField, Advanced] private float flushIntervalSec = 1f;

    public string SessionBasePath { get; private set; }

    // ------------------------------------------------------------
    // Columnas extra del CSV continuo
    // ------------------------------------------------------------
    private static readonly List<(string header, Action<StringBuilder> append)> extraColumns =
        new List<(string, Action<StringBuilder>)>();

    /// <summary>
    /// Agrega columnas al final de _continuous.csv. Llamar en Awake (este logger escribe el
    /// encabezado en su Awake, que corre despues por orden de ejecucion).
    /// header: nombres separados por coma. append: escribe los valores de este tick, separados
    /// por coma, sin coma al inicio ni al final, y con InvariantCulture.
    /// </summary>
    public static void RegisterContinuousColumns(string header, Action<StringBuilder> append)
    {
        if (string.IsNullOrEmpty(header) || append == null) return;
        extraColumns.Add((header, append));
    }

    private static readonly List<string> extraMeta = new List<string>();

    // Ruta de _meta.txt una vez escrito: lo que se registre despues se agrega al final
    private static string metaPath;
    private string ownMetaPath;
    // Columnas extra de ESTA sesion (copia de la lista estatica al empezar)
    private readonly List<(string header, Action<StringBuilder> append)> sessionColumns =
        new List<(string header, Action<StringBuilder> append)>();

    /// <summary>
    /// Agrega una linea "clave=valor" a _meta.txt. En Awake queda junto al resto; si _meta.txt ya se escribio
    /// (registros en Start o despues: matriz sorteada, eleccion de ruta, ciclistas NPC), se agrega al final.
    /// </summary>
    public static void RegisterMeta(string key, string value)
    {
        if (string.IsNullOrEmpty(key)) return;
        string line = $"{key}={value}";
        if (metaPath == null) { extraMeta.Add(line); return; }   // antes de escribir _meta.txt
        try { File.AppendAllText(metaPath, line + Environment.NewLine); }                // despues: al final del archivo
        catch (IOException e) { Debug.LogWarning("[ExperimentLogger] No se pudo agregar a _meta.txt: " + e.Message); }
    }

    // Con "Enter Play Mode" sin recarga de dominio, los estaticos sobreviven entre sesiones
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        extraColumns.Clear();
        extraMeta.Clear();
        metaPath = null;
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly char[] CsvSpecialChars = { ',', '"', '\n', '\r' };
    private StreamWriter continuousWriter;
    private StreamWriter eventsWriter;
    private readonly StringBuilder sb = new StringBuilder(256);
    private float nextFlushTime;
    private long tick;
    private bool closed;

    private void Awake()
    {
        // Referencias vacias: se buscan solas
        if (bike == null) bike = FindFirstObjectByType<BicycleController>();
        if (route == null) route = FindFirstObjectByType<RiderRoute>();
        if (bike == null)
        {
            Debug.LogError("[ExperimentLogger] No hay BicycleController en la escena.");
            enabled = false;
            return;
        }

        SessionClock.Start();
        sessionColumns.AddRange(extraColumns);
        extraColumns.Clear();

        // Modo pruebas (sin archivo del participante) o participante que ya termino: no se escribe ningun archivo
        if (!Experimento.Registrar)
        {
            extraMeta.Clear();
            closed = true;
            enabled = false;
            Debug.Log("[ExperimentLogger] " + Experimento.MotivoSinRegistro + ": no se registra nada.");
            return;
        }

        string folder = Folder(outputFolder);
        Directory.CreateDirectory(folder);

        string stamp = SessionClock.StartUtc.ToLocalTime().ToString("yyyyMMdd_HHmmss", Inv);
        // Participante, condicion y repeticion en el nombre: cada repeticion es un juego de archivos
        var ses = Experimento.Config.sesion;
        SessionBasePath = Path.Combine(folder, string.Format(Inv, "{0}_{1}_rep{2:D2}_{3}", Sanitize(participantId), Sanitize(conditionId), ses.repeticion, stamp));

        WriteMeta();

        var utf8 = new UTF8Encoding(false);  // sin BOM: pandas y Excel lo leen igual
        eventsWriter = new StreamWriter(SessionBasePath + "_events.csv", false, utf8);
        eventsWriter.WriteLine("t_session,t_unity,type,source_id,detail,rider_x,rider_z,route_dist_m,lateral_offset_m,route_path");

        if (logContinuous)
        {
            continuousWriter = new StreamWriter(SessionBasePath + "_continuous.csv", false, utf8);
            string header = "t_session,t_unity,tick,pos_x,pos_y,pos_z,yaw_deg,speed_mps," +
                            "steer_phys_deg,steer_eff_deg,yaw_rate_dps," +
                            "route_dist_m,lateral_offset_m,off_route,input_source,route_path";
            foreach (var extra in sessionColumns) header += "," + extra.header;
            continuousWriter.WriteLine(header);
        }

        EventBus.OnEvent += HandleEvent;
        Debug.Log($"[ExperimentLogger] Sesion iniciada: {SessionBasePath}");
    }

    private void Start()
    {
        EventBus.Publish("session_start", "logger", string.Format(Inv, "participant={0};condition={1};repetition={2};repetitions={3}",
            participantId, conditionId, Experimento.Config.sesion.repeticion, Experimento.Config.sesion.repeticiones));
    }

    private void FixedUpdate()
    {
        if (closed) return;

        if (continuousWriter != null)
        {
            Vector3 p = bike.RiderPosition;
            bool hasRoute = route != null && route.HasFix;

            sb.Clear();
            Append(SessionClock.Now, "F4"); sb.Append(',');
            Append(Time.timeAsDouble, "F4"); sb.Append(',');
            sb.Append(tick.ToString(Inv)); sb.Append(',');
            Append(p.x, "F3"); sb.Append(',');
            Append(p.y, "F3"); sb.Append(',');
            Append(p.z, "F3"); sb.Append(',');
            Append(bike.transform.eulerAngles.y, "F2"); sb.Append(',');
            Append(bike.CurrentSpeedMps, "F3"); sb.Append(',');
            Append(bike.PhysicalSteeringDeg, "F2"); sb.Append(',');
            Append(bike.EffectiveSteeringDeg, "F2"); sb.Append(',');
            Append(bike.YawRateDegPerSec, "F2"); sb.Append(',');
            // Sin ruta la celda queda vacia, pero la coma se escribe igual
            if (hasRoute) Append(route.DistanceAlongM, "F3");
            sb.Append(',');
            if (hasRoute) Append(route.LateralOffsetM, "F3");
            sb.Append(',');
            if (hasRoute) sb.Append(route.IsOffRoute ? '1' : '0');
            sb.Append(',');
            sb.Append(bike.ActiveSourceName);
            sb.Append(',');
            if (hasRoute) sb.Append(route.CurrentPath.name);

            foreach (var extra in sessionColumns)
            {
                sb.Append(',');
                extra.append(sb);
            }

            continuousWriter.WriteLine(sb.ToString());
        }

        tick++;

        if (Time.unscaledTime >= nextFlushTime)
        {
            continuousWriter?.Flush();
            eventsWriter?.Flush();
            nextFlushTime = Time.unscaledTime + flushIntervalSec;
        }
    }

    private void HandleEvent(SimEvent e)
    {
        if (closed || eventsWriter == null) return;

        // Al cerrar la escena la bici puede destruirse antes que el logger:
        // "bike != null" usa el null de Unity, que detecta objetos ya destruidos.
        Vector3 p = bike != null ? bike.RiderPosition : Vector3.zero;
        bool hasRoute = route != null && route.HasFix;

        sb.Clear();
        Append(e.TimeSession, "F4"); sb.Append(',');
        Append(e.TimeUnity, "F4"); sb.Append(',');
        sb.Append(Csv(e.Type)); sb.Append(',');
        sb.Append(Csv(e.SourceId)); sb.Append(',');
        sb.Append(Csv(e.Detail)); sb.Append(',');
        Append(p.x, "F3"); sb.Append(',');
        Append(p.z, "F3"); sb.Append(',');
        if (hasRoute) Append(route.DistanceAlongM, "F3");
        sb.Append(',');
        if (hasRoute) Append(route.LateralOffsetM, "F3");
        sb.Append(',');
        if (hasRoute) sb.Append(route.CurrentPath.name);

        eventsWriter.WriteLine(sb.ToString());
    }

    private void WriteMeta()
    {
        var lines = new List<string>
        {
            $"participant={participantId}",
            $"condition={conditionId}",
            $"repetition={Experimento.Config.sesion.repeticion}",
            $"repetitions={Experimento.Config.sesion.repeticiones}",
            $"scene={SceneManager.GetActiveScene().name}",
            $"start_utc={SessionClock.StartUtc.ToString("o", Inv)}",
            $"unity_version={Application.unityVersion}",
            $"app_version={Application.version}",
            $"fixed_dt={Time.fixedDeltaTime.ToString("F5", Inv)}",
            $"cyclist_network_length_m={(route != null ? route.LengthM.ToString("F2", Inv) : "")}",
        };
        lines.AddRange(extraMeta);
        // Lo registrado hasta aqui es de esta sesion: con varias repeticiones (la escena se recarga) la siguiente
        // empieza con las listas vacias. Lo que se registre despues se agrega al final de _meta.txt.
        extraMeta.Clear();
        File.WriteAllLines(SessionBasePath + "_meta.txt", lines);
        metaPath = SessionBasePath + "_meta.txt";
        ownMetaPath = metaPath;
    }

    // ------------------------------------------------------------
    // Cierre: se llama desde OnApplicationQuit y OnDestroy; solo actua una vez.
    // ------------------------------------------------------------
    private void CloseSession()
    {
        if (closed) return;

        EventBus.Publish("session_end", "logger", $"ticks={tick}");
        EventBus.OnEvent -= HandleEvent;
        closed = true;
        if (metaPath == ownMetaPath) metaPath = null;

        continuousWriter?.Flush(); continuousWriter?.Dispose(); continuousWriter = null;
        eventsWriter?.Flush(); eventsWriter?.Dispose(); eventsWriter = null;
        Debug.Log("[ExperimentLogger] Sesion cerrada.");
    }

    private void OnApplicationQuit() => CloseSession();
    private void OnDestroy() => CloseSession();

    // ------------------------------------------------------------
    // Helpers de formato
    // ------------------------------------------------------------
    private void Append(double v, string format) => sb.Append(v.ToString(format, Inv));
    private void Append(float v, string format) => sb.Append(v.ToString(format, Inv));

    /// <summary>Escapa un campo de texto para CSV (comillas si trae coma, comilla o salto de linea).</summary>
    private static string Csv(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        if (s.IndexOfAny(CsvSpecialChars) < 0) return s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    /// <summary>Carpeta de los registros: la del menu, o Documentos/SimBici/Logs si esta vacia.</summary>
    public static string Folder(string configured) => string.IsNullOrWhiteSpace(configured)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SimBici", "Logs")
        : configured;

    /// <summary>Texto apto para nombre de archivo (como queda en el nombre de los registros).</summary>
    public static string Sanitize(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim();
    }
}
