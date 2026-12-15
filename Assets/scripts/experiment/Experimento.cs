// ============================================================
// Experimento.cs
// Elige la configuracion del experimento (ConfiguracionExperimento) de la
// sesion. Va en el objeto "experiment" y corre antes que todo (orden -1000).
//   - Experimento.Config: la configuracion activa. En Play es una COPIA del
//     asset (lo que se cambie en la sesion, p. ej. desde el archivo del
//     participante, no toca el asset). En el Editor (fuera de Play) es el
//     asset de la escena, para las herramientas. Sin Experimento en la
//     escena: valores por defecto, con aviso.
//   - Archivo del participante (F3b, CSV; ver ParticipantFile): si esta
//     asignado, sus valores reemplazan los del menu en la copia de la sesion
//     (participante, repeticiones, matriz OD, autos estacionados, ciclistas NPC
//     y peatones), y la semilla sale del participante y de la repeticion. Si no
//     se puede leer, se avisa (error en consola y en _meta.txt) y se usan los
//     valores del menu.
//   - Repeticion: con archivo del participante, se RETOMA sola desde los
//     registros (RepetitionResume: la mayor repeticion terminada de ese
//     participante y condicion + 1). Si ya hizo todas, no se registra nada y
//     TrialManager avisa. Sin archivo (modo pruebas) el participante es PRUEBA,
//     se empieza en 1 y no se registra nada (salvo sesion.registrarPruebas).
//     Dentro de una misma sesion de Play, TrialManager pasa la siguiente.
//   - Al empezar vuelca la configuracion completa a _meta.txt
//     (config=<asset> y cfg.<seccion>.<campo>=<valor>).
// ============================================================

using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using UnityEngine;

[DefaultExecutionOrder(-1000)]
public class Experimento : MonoBehaviour
{
    [Tooltip("Configuracion de esta condicion (Config_Base, ...). Cambiar de condicion = arrastrar otro asset.")]
    [SerializeField] private ConfiguracionExperimento configuracion;
    [Tooltip("Archivo CSV del participante (ruta absoluta o relativa a la carpeta del proyecto). Vacio = valores del menu.")]
    [SerializeField] private string archivoParticipante = "";
    // Repeticion en curso: se calcula al empezar (ver arriba); no se edita
    private int repeticion = 1;

    private static ConfiguracionExperimento activa;
    private static ConfiguracionExperimento porDefecto;
    private static bool avisoSinConfig;
    private static bool buscadoEnSesion;

    public ConfiguracionExperimento Asset => configuracion;
    public string ArchivoParticipante { get => archivoParticipante; set => archivoParticipante = value ?? ""; }
    public int Repeticion => repeticion;

    /// <summary>True si esta sesion escribe registros (participante real con repeticiones pendientes, o pruebas con registro).</summary>
    public static bool Registrar { get; private set; } = true;
    /// <summary>Por que no se registra (para la consola y el monitor).</summary>
    public static string MotivoSinRegistro { get; private set; } = "";
    /// <summary>True si el participante ya hizo todas sus repeticiones.</summary>
    public static bool SesionCompleta { get; private set; }

    /// <summary>Repeticion con que se retoma a un participante (la mayor terminada en los registros + 1).</summary>
    public static int RepeticionRetomada(string participante, string condicion, string carpetaRegistros) =>
        RepetitionResume.Next(RepetitionResume.Scan(ExperimentLogger.Folder(carpetaRegistros),
                                                    ExperimentLogger.Sanitize(participante), ExperimentLogger.Sanitize(condicion)));

    /// <summary>Repeticion con que debe empezar la escena que se carga (la pone TrialManager antes de recargarla).</summary>
    public static int? RepeticionSiguiente { get; set; }

    /// <summary>Archivo del participante leido en esta sesion (null si no hay o no se pudo leer).</summary>
    public static ParticipantSettings Participante { get; private set; }

    /// <summary>Ruta completa del archivo del participante (relativa = a la carpeta del proyecto).</summary>
    public static string RutaCompleta(string ruta) =>
        string.IsNullOrWhiteSpace(ruta) ? "" :
        System.IO.Path.IsPathRooted(ruta) ? ruta : System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", ruta));

    /// <summary>Configuracion activa (nunca null).</summary>
    public static ConfiguracionExperimento Config
    {
        get
        {
            if (activa != null) return activa;
            // Fuera de Play (herramientas) o en Play antes del Awake de Experimento (p. ej. OnValidate): el asset de
            // la escena, solo para leer. En Play se busca una sola vez por sesion.
            if (!Application.isPlaying || !buscadoEnSesion)
            {
                if (Application.isPlaying) buscadoEnSesion = true;
                var e = FindFirstObjectByType<Experimento>(FindObjectsInactive.Include);
                if (e != null && e.configuracion != null) { if (Application.isPlaying) buscadoEnSesion = false; return e.configuracion; }
            }
            if (porDefecto == null)
            {
                porDefecto = ScriptableObject.CreateInstance<ConfiguracionExperimento>();
                porDefecto.name = "valores_por_defecto";
                porDefecto.hideFlags = HideFlags.HideAndDontSave;
            }
            if (Application.isPlaying && !avisoSinConfig)
            {
                avisoSinConfig = true;
                Debug.LogWarning("[Experimento] No hay configuracion del experimento en la escena: se usan los valores por defecto.");
            }
            return porDefecto;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        activa = null;
        Participante = null;
        RepeticionSiguiente = null;
        Registrar = true;
        MotivoSinRegistro = "";
        SesionCompleta = false;
        avisoSinConfig = false;
        buscadoEnSesion = false;
    }

    private void Awake()
    {
        if (configuracion == null)
        {
            Debug.LogWarning("[Experimento] Falta asignar la configuracion del experimento: se usan los valores por defecto.");
            Registrar = false;
            MotivoSinRegistro = "Sin configuracion del experimento";
            return;
        }
        // La copia vive hasta la sesion siguiente (no se suelta en OnDestroy: al cerrar, otros componentes aun la leen)
        if (activa != null) Destroy(activa);
        activa = Instantiate(configuracion);
        activa.name = configuracion.name;
        AplicarParticipante();
        var ses = activa.sesion;
        if (RepeticionSiguiente.HasValue) { repeticion = RepeticionSiguiente.Value; RepeticionSiguiente = null; }
        else repeticion = Participante != null ? RepeticionRetomada(ses.participante, ses.condicion, ses.carpetaRegistros) : 1;
        ses.repeticion = repeticion;
        if (Participante != null) ses.semilla = ParticipantFile.DeriveSeed(Participante.participante, repeticion);

        SesionCompleta = Participante != null && repeticion > ses.repeticiones;
        Registrar = !SesionCompleta && (Participante != null || ses.registrarPruebas);
        MotivoSinRegistro = SesionCompleta ? $"{ses.participante} ya hizo sus {ses.repeticiones} repeticiones"
                          : Participante == null ? "Modo pruebas (sin archivo del participante)" : "";
        if (Participante != null)
            Debug.Log(SesionCompleta
                ? $"[Experimento] {ses.participante} ya hizo sus {ses.repeticiones} repeticiones: no hay nada que correr."
                : $"[Experimento] Participante {ses.participante}, repeticion {repeticion} de {ses.repeticiones} (retomada de los registros), semilla {ses.semilla}.");
        ExperimentLogger.RegisterMeta("config", configuracion.name);
        foreach (var (key, value) in Volcar(activa)) ExperimentLogger.RegisterMeta(key, value);
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Lee el archivo del participante y pone sus valores en la copia de la sesion.</summary>
    private void AplicarParticipante()
    {
        Participante = null;
        if (string.IsNullOrWhiteSpace(archivoParticipante)) return;
        string path = RutaCompleta(archivoParticipante);
        ExperimentLogger.RegisterMeta("participant_file", path);
        string text;
        try { text = System.IO.File.ReadAllText(path); }
        catch (Exception e)
        {
            Debug.LogError($"[Experimento] No se pudo leer el archivo del participante {path}: {e.Message}. Se usan los valores del menu.");
            ExperimentLogger.RegisterMeta("participant_file_error", e.Message);
            return;
        }
        var warnings = new System.Collections.Generic.List<string>();
        var p = ParticipantFile.Parse(text, out string error, warnings);
        if (p == null)
        {
            Debug.LogError($"[Experimento] Archivo del participante {path}: {error}. Se usan los valores del menu.");
            ExperimentLogger.RegisterMeta("participant_file_error", error);
            return;
        }
        foreach (var w in warnings)
        {
            Debug.LogWarning($"[Experimento] Archivo del participante: {w}.");
            ExperimentLogger.RegisterMeta("participant_file_warning", w);
        }
        foreach (var (col, val) in p.raw) ExperimentLogger.RegisterMeta("csv." + col, val);

        Participante = p;
        var c = activa;
        c.sesion.participante = p.participante;
        if (p.repeticiones.HasValue) c.sesion.repeticiones = p.repeticiones.Value;
        if (p.estacionadosPct.HasValue)
        {
            c.estacionados.modo = ParkedCarsController.Mode.Fraction;
            c.estacionados.fraccion = p.estacionadosPct.Value / 100f;
        }
        if (p.ciclistasPor100m.HasValue) c.ciclistasNpc.porCada100m = p.ciclistasPor100m.Value;
        if (p.peatonesPor100m.HasValue) c.peatones.porCada100m = p.peatonesPor100m.Value;
    }

    /// <summary>Todos los campos de la configuracion como (cfg.seccion.campo, valor).</summary>
    public static System.Collections.Generic.IEnumerable<(string, string)> Volcar(ConfiguracionExperimento c)
    {
        foreach (var sec in typeof(ConfiguracionExperimento).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            object s = sec.GetValue(c);
            if (s == null) continue;
            foreach (var f in s.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                yield return ($"cfg.{sec.Name}.{f.Name}", Texto(f.GetValue(s)));
        }
    }

    private static string Texto(object v)
    {
        switch (v)
        {
            case null: return "";
            case float x: return x.ToString("0.####", Inv);
            case Vector2 x: return string.Format(Inv, "({0:0.####}, {1:0.####})", x.x, x.y);
            case UnityEngine.Object o: return o != null ? o.name : "";
            case string s: return s;
            case VehicleOption o: return (o.prefab != null ? o.prefab.name : "") + ":" + o.weight.ToString("0.##", Inv);
            case IEnumerable e:
                var parts = new System.Collections.Generic.List<string>();
                foreach (var x in e) parts.Add(Texto(x));
                return string.Join("|", parts);
            case IFormattable f: return f.ToString(null, Inv);
            default: return v.ToString();
        }
    }
}
