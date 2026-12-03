// ============================================================
// Experimento.cs
// Elige la configuracion del experimento (ConfiguracionExperimento) de la
// sesion. Va en el objeto "experiment" y corre antes que todo (orden -1000).
//   - Experimento.Config: la configuracion activa. En Play es una COPIA del
//     asset (lo que se cambie en la sesion, p. ej. desde el archivo del
//     participante, no toca el asset). En el Editor (fuera de Play) es el
//     asset de la escena, para las herramientas. Sin Experimento en la
//     escena: valores por defecto, con aviso.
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

    private static ConfiguracionExperimento activa;
    private static ConfiguracionExperimento porDefecto;
    private static bool avisoSinConfig;
    private static bool buscadoEnSesion;

    public ConfiguracionExperimento Asset => configuracion;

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
        avisoSinConfig = false;
        buscadoEnSesion = false;
    }

    private void Awake()
    {
        if (configuracion == null)
        {
            Debug.LogWarning("[Experimento] Falta asignar la configuracion del experimento: se usan los valores por defecto.");
            return;
        }
        // La copia vive hasta la sesion siguiente (no se suelta en OnDestroy: al cerrar, otros componentes aun la leen)
        if (activa != null) Destroy(activa);
        activa = Instantiate(configuracion);
        activa.name = configuracion.name;
        ExperimentLogger.RegisterMeta("config", configuracion.name);
        foreach (var (key, value) in Volcar(activa)) ExperimentLogger.RegisterMeta(key, value);
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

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
