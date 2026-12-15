// ============================================================
// TrialManager.cs
// Repeticiones del experimento de rutas (E7, 2026-12-03). Va en el objeto
// "experiment".
//   - Inicio: la repeticion empieza al cargar la escena (el participante
//     parte en C2). Publica trial_start.
//   - Fin: cuando el ciclista cruza la meta de C3 (finishLine: una linea de
//     2 x finishHalfWidthM de ancho que cubre calle y veredas, para todos los
//     caminos) o cuando el experimentador aprieta la tecla de terminar
//     (sesion.teclaTerminarRepeticion, motivo 'manual'). Publica trial_end,
//     congela la bici y hace el fundido a negro.
//   - Siguiente: la lanza el experimentador con sesion.teclaSiguienteRepeticion
//     (Bernardo, 2026-12-03): se recarga la escena con la repeticion siguiente
//     (otra semilla, otro juego de archivos de registro). Despues de la ultima
//     queda en negro con "Sesion terminada".
//   - Camino realmente tomado: metros recorridos en cada tipo de tramo de la
//     red (vereda = tramos Side_*, berma = Bike_Lane_Main2_*, ciclovia =
//     Bike_Lane_Main_*). Si uno tiene al menos el 80 % de esos metros, es ese
//     camino; si no, 'mixto'.
//   - En el monitor (no en el visor) muestra el estado y las teclas.
// ============================================================

using System.Collections;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

[DefaultExecutionOrder(70)]   // despues de RiderRoute (50) y StopLine (60)
public class TrialManager : MonoBehaviour
{
    [Header("Meta en C3")]
    [Tooltip("Linea de llegada: el ciclista termina al cruzarla hacia su +z local. La coloca SimBici > Place Trial Finish.")]
    [SerializeField, ReadOnly] private Transform finishLine;
    [Tooltip("Medio ancho de la linea de llegada (m): debe cubrir la calle y las veredas.")]
    [SerializeField, Min(1f)] private float finishHalfWidthM = 12f;

    [Header("Clasificacion del camino")]
    [Tooltip("Un camino es el tomado si tiene al menos esta fraccion de los metros por vereda, berma o ciclovia.")]
    [SerializeField, Advanced, Range(0.5f, 1f)] private float routeShare = 0.8f;
    [Tooltip("Metros de un tipo de tramo para considerar que el ciclista entro en ese camino (camino inicial).")]
    [SerializeField, Advanced, Min(1f)] private float firstRouteM = 20f;
    [Tooltip("Una detencion cuenta si la velocidad queda bajo la de 'detenido' del menu al menos esto (s).")]
    [SerializeField, Advanced, Min(0.1f)] private float stopMinS = 1f;

    public enum State { Running, Ended }
    public State Current { get; private set; } = State.Running;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private BicycleController bike;
    private RiderRoute route;
    private ScreenFader fader;

    private double startS, departS = double.NaN;
    private float distanceM, distVereda, distBerma, distCiclovia;
    private string firstRoute = "";
    private int stops, crashes;
    private float slowS;
    private bool stopped;
    private Vector3 prevPos;
    private bool hasPrev;
    private float prevSide = float.NaN;
    private string endReason = "";

    private void Start()
    {
        bike = FindFirstObjectByType<BicycleController>();
        route = FindFirstObjectByType<RiderRoute>();
        fader = FindFirstObjectByType<ScreenFader>();
        startS = Time.timeAsDouble;
        EventBus.OnEvent += OnEvent;
        var ses = Experimento.Config.sesion;
        if (Experimento.SesionCompleta)
        {
            // El participante ya hizo todas sus repeticiones: nada que correr
            Current = State.Ended;
            endReason = "completa";
            if (bike != null) bike.SetFrozen(true);
            if (fader != null && fader.isActiveAndEnabled) fader.FadeOut(0f);
            return;
        }
        EventBus.Publish("trial_start", "trial", string.Format(Inv, "participant={0};repetition={1};repetitions={2};seed={3}",
            ses.participante, ses.repeticion, ses.repeticiones, ses.semilla));
        if (finishLine == null) Debug.LogWarning("[TrialManager] Sin meta en C3: la repeticion solo termina con la tecla.");
    }

    private void OnDestroy() => EventBus.OnEvent -= OnEvent;

    private void OnEvent(SimEvent e)
    {
        if (Current == State.Running && e.Type == "collision") crashes++;
    }

    private void FixedUpdate()
    {
        if (Current != State.Running || bike == null) return;
        float dt = Time.fixedDeltaTime;
        Vector3 p = bike.RiderPosition;
        float v = bike.CurrentSpeedMps;

        if (double.IsNaN(departS) && v > 0.5f) departS = Time.timeAsDouble;

        // Distancia recorrida (sin los saltos de la reaparicion tras un choque)
        if (hasPrev)
        {
            Vector3 d = p - prevPos; d.y = 0f;
            float step = d.magnitude;
            if (step < 3f)
            {
                distanceM += step;
                if (route != null && route.HasFix) AddToRoute(route.CurrentPath, step);
            }
        }
        prevPos = p; hasPrev = true;

        // Detenciones (despues de partir)
        if (!double.IsNaN(departS))
        {
            float stopV = Experimento.Config.metricas.velocidadDetenidoMps;
            if (v < stopV) { slowS += dt; if (!stopped && slowS >= stopMinS) { stopped = true; stops++; } }
            else if (v > stopV + 0.2f) { slowS = 0f; stopped = false; }
        }

        // Meta: cruzar la linea hacia su +z dentro de su ancho
        if (finishLine != null)
        {
            Vector3 local = finishLine.InverseTransformPoint(p);
            if (!float.IsNaN(prevSide) && prevSide < 0f && local.z >= 0f && Mathf.Abs(local.x) <= finishHalfWidthM) End("meta");
            prevSide = local.z;
        }
    }

    private void AddToRoute(CyclistPath path, float m)
    {
        if (path == null) return;
        string kind = RouteKind(path);
        if (kind == "vereda") distVereda += m;
        else if (kind == "berma") distBerma += m;
        else if (kind == "ciclovia") distCiclovia += m;
        else return;
        if (firstRoute.Length == 0 && (kind == "vereda" ? distVereda : kind == "berma" ? distBerma : distCiclovia) >= firstRouteM)
            firstRoute = kind;
    }

    /// <summary>Tipo de camino de un tramo de la red del ciclista (vereda, berma, ciclovia o "" si es comun).</summary>
    public static string RouteKind(CyclistPath p)
    {
        if (p.PathKind == CyclistPath.Kind.Sidewalk || p.name.StartsWith("Side_")) return "vereda";
        if (p.name.StartsWith("Bike_Lane_Main2_")) return "berma";
        if (p.name.StartsWith("Bike_Lane_Main_")) return "ciclovia";
        return "";
    }

    /// <summary>Camino tomado segun los metros en cada tipo: el que tenga al menos 'share' del total, o 'mixto'.</summary>
    public static string Classify(float vereda, float berma, float ciclovia, float share, float minTotalM = 10f)
    {
        float total = vereda + berma + ciclovia;
        if (total < minTotalM) return "ninguno";
        if (vereda >= share * total) return "vereda";
        if (berma >= share * total) return "berma";
        if (ciclovia >= share * total) return "ciclovia";
        return "mixto";
    }

    private void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        var ses = Experimento.Config.sesion;
        if (Current == State.Running && kb[ses.teclaTerminarRepeticion].wasPressedThisFrame) End("manual");
        else if (Current == State.Ended && ses.repeticion < ses.repeticiones && kb[ses.teclaSiguienteRepeticion].wasPressedThisFrame) Next();
    }

    /// <summary>Termina la repeticion: registra, congela la bici y funde a negro.</summary>
    public void End(string reason)
    {
        if (Current != State.Running) return;
        Current = State.Ended;
        endReason = reason;
        var ses = Experimento.Config.sesion;
        double now = Time.timeAsDouble;
        float travel = double.IsNaN(departS) ? 0f : (float)(now - departS);
        string routeClass = Classify(distVereda, distBerma, distCiclovia, routeShare);
        string detail = string.Format(Inv,
            "reason={0};completed={1};repetition={2};repetitions={3};route={4};first_route={5};travel_time_s={6:F2};total_time_s={7:F2};" +
            "distance_m={8:F1};dist_vereda_m={9:F1};dist_berma_m={10:F1};dist_ciclovia_m={11:F1};mean_speed_mps={12:F2};stops={13};crashes={14}",
            reason, reason == "meta" ? 1 : 0, ses.repeticion, ses.repeticiones, routeClass, firstRoute.Length > 0 ? firstRoute : "ninguno",
            travel, now - startS, distanceM, distVereda, distBerma, distCiclovia, travel > 0f ? distanceM / travel : 0f, stops, crashes);
        EventBus.Publish("trial_end", "trial", detail);
        ExperimentLogger.RegisterMeta("trial_end", detail);
        Debug.Log($"[TrialManager] Repeticion {ses.repeticion} de {ses.repeticiones} terminada ({reason}): {routeClass}, {travel:F0} s, {distanceM:F0} m.");

        if (bike != null) bike.SetFrozen(true);
        var crash = FindFirstObjectByType<CrashResetHandler>();
        if (crash != null) crash.enabled = false;
        if (fader != null && fader.isActiveAndEnabled) fader.FadeOut(Experimento.Config.choques.fundidoSalidaS);
    }

    /// <summary>Recarga la escena con la repeticion siguiente.</summary>
    public void Next()
    {
        var ses = Experimento.Config.sesion;
        if (Current != State.Ended || ses.repeticion >= ses.repeticiones) return;
        Experimento.RepeticionSiguiente = ses.repeticion + 1;
        var scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
        if (scene.buildIndex < 0)
        {
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
            return;
        }
#endif
        SceneManager.LoadScene(scene.buildIndex);
    }

    private GUIStyle big;

    private void OnGUI()
    {
        var ses = Experimento.Config.sesion;
        if (Current == State.Running)
        {
            string reg = Experimento.Registrar ? "" : " · SIN REGISTRO (" + Experimento.MotivoSinRegistro + ")";
            GUI.Label(new Rect(10, 10, 900, 24), $"{ses.participante} · repeticion {ses.repeticion} de {ses.repeticiones} · {ses.teclaTerminarRepeticion}: terminar la repeticion{reg}");
            return;
        }
        if (big == null) big = new GUIStyle(GUI.skin.box) { fontSize = 22, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        string msg = Experimento.SesionCompleta
            ? $"{ses.participante} ya hizo sus {ses.repeticiones} repeticiones (segun los registros). Para otra sesion, usar otro archivo o id."
            : ses.repeticion < ses.repeticiones
            ? $"Repeticion {ses.repeticion} de {ses.repeticiones} terminada ({endReason}).\n{ses.teclaSiguienteRepeticion}: empezar la repeticion {ses.repeticion + 1}"
            : $"Sesion terminada: {ses.repeticiones} repeticiones de {ses.participante}.";
        GUI.Box(new Rect(Screen.width * 0.5f - 300, Screen.height * 0.5f - 60, 600, 120), msg, big);
    }
}
