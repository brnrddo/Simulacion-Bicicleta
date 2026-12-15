// ============================================================
// ComfortVignette.cs
// Vineta de comodidad (D1 del plan de la bici): bordes negros difusos que
// se cierran cuando la VISTA gira rapido por la bici (velocidad de giro de
// BicycleController), para bajar el mareo. No reacciona a la cabeza ni a la
// velocidad lineal: en recta queda abierta y no tapa a los autos que adelantan.
//   - Empieza a cerrarse en 'inicio' grados/s y llega al maximo en 'maximo'
//     (menu central, seccion Comodidad).
//   - Al maximo, el circulo libre tiene un radio angular 'reduccion' % menor
//     que el campo visual de referencia (campoVisualMedioDeg).
//   - Entra rapido y sale lento (entradaS / salidaS), sin saltos.
// Es un anillo pegado a la camara (en el objeto de ScreenFader, que lo agrega
// al iniciar), dibujado debajo del fundido a negro.
// Registro: columna vignette_strength (0-1) en _continuous.csv y sus
// parametros en _meta.txt. Ojo: tambien se cierra al doblar una esquina, que
// es donde se ven el auto que gira y los peatones del paso; va igual en todas
// las condiciones.
// ============================================================

using UnityEngine;
using UnityEngine.Rendering;

public class ComfortVignette : MonoBehaviour
{
    // Del menu central (ConfiguracionExperimento, via Experimento.Config): unica fuente de estos valores
    private bool activa => Experimento.Config.comodidad.vinetaActiva;
    private float inicioDegS => Experimento.Config.comodidad.vinetaInicioDegS;
    private float maximoDegS => Mathf.Max(inicioDegS + 1f, Experimento.Config.comodidad.vinetaMaximoDegS);
    private float reduccion => Mathf.Clamp01(Experimento.Config.comodidad.vinetaReduccionMaxPct / 100f);

    [SerializeField, AutoRef] private BicycleController bike;

    [Header("Forma y tiempos")]
    [Tooltip("Medio angulo del campo visual de referencia (grados). Con la vineta abierta el anillo queda fuera de la vista.")]
    [SerializeField, Advanced, Range(30f, 70f)] private float campoVisualMedioDeg = 50f;
    [Tooltip("Ancho del borde difuso (grados).")]
    [SerializeField, Advanced, Range(1f, 30f)] private float bordeDifusoDeg = 12f;
    [Tooltip("Tiempo para pasar de abierta a cerrada (s).")]
    [SerializeField, Advanced, Min(0.01f)] private float entradaS = 0.2f;
    [Tooltip("Tiempo para pasar de cerrada a abierta (s).")]
    [SerializeField, Advanced, Min(0.01f)] private float salidaS = 0.5f;

    private const int Segments = 72;
    private const float OuterDeg = 85f;

    /// <summary>Intensidad actual (0 = abierta, 1 = maximo).</summary>
    public float Strength { get; private set; }

    private Mesh mesh;
    private MeshRenderer meshRenderer;
    private Vector3[] vertices;
    private float distanceM;
    private float shownInnerDeg = -1f;

    private void Awake()
    {
        if (bike == null) bike = FindFirstObjectByType<BicycleController>();
        var cam = GetComponent<Camera>();
        if (cam == null)
        {
            Debug.LogError("[ComfortVignette] Debe ir en el objeto de la camara.");
            enabled = false;
            return;
        }
        var shader = Resources.Load<Shader>("Shaders/ComfortVignette");
        if (shader == null)
        {
            Debug.LogError("[ComfortVignette] No se encontro el shader Resources/Shaders/ComfortVignette.");
            enabled = false;
            return;
        }

        // Un poco mas lejos que el plano cercano, para que la camara no lo recorte
        distanceM = Mathf.Max(cam.nearClipPlane * 2f, 0.1f);

        var go = new GameObject("ComfortVignette_Anillo");
        go.transform.SetParent(transform, false);
        go.layer = PickVisibleLayer(cam);
        meshRenderer = go.AddComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.sharedMaterial = new Material(shader);
        meshRenderer.enabled = false;
        mesh = BuildMesh();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        ExperimentLogger.RegisterContinuousColumns("vignette_strength", sb => sb.Append(Strength.ToString("F3", inv)));
        ExperimentLogger.RegisterMeta("vignette_enabled", activa.ToString());
        ExperimentLogger.RegisterMeta("vignette_start_dps", inicioDegS.ToString("F1", inv));
        ExperimentLogger.RegisterMeta("vignette_full_dps", maximoDegS.ToString("F1", inv));
        ExperimentLogger.RegisterMeta("vignette_max_reduction_pct", (reduccion * 100f).ToString("F1", inv));
        ExperimentLogger.RegisterMeta("vignette_reference_half_fov_deg", campoVisualMedioDeg.ToString("F1", inv));
        ExperimentLogger.RegisterMeta("vignette_feather_deg", bordeDifusoDeg.ToString("F1", inv));
        ExperimentLogger.RegisterMeta("vignette_in_out_s", entradaS.ToString("F2", inv) + ";" + salidaS.ToString("F2", inv));
    }

    private void LateUpdate()
    {
        float yaw = bike != null ? Mathf.Abs(bike.YawRateDegPerSec) : 0f;
        float target = activa ? Target(yaw, inicioDegS, maximoDegS) : 0f;
        Strength = Step(Strength, target, Time.deltaTime, entradaS, salidaS);

        bool visible = Strength > 0.001f;
        if (meshRenderer.enabled != visible) meshRenderer.enabled = visible;
        if (!visible) return;

        float inner = InnerAngleDeg(Strength, campoVisualMedioDeg, reduccion);
        if (Mathf.Abs(inner - shownInnerDeg) > 0.05f) UpdateRing(inner);
    }

    // ------------------------------------------------------------
    // Logica pura (tests)
    // ------------------------------------------------------------

    /// <summary>Intensidad objetivo: 0 bajo 'start' grados/s, 1 desde 'full', lineal entre medio.</summary>
    public static float Target(float yawRateAbsDps, float start, float full) =>
        Mathf.Clamp01((yawRateAbsDps - start) / Mathf.Max(0.001f, full - start));

    /// <summary>Avanza hacia el objetivo: de 0 a 1 en 'inS' al cerrarse y en 'outS' al abrirse.</summary>
    public static float Step(float current, float target, float dt, float inS, float outS)
    {
        float rate = target > current ? 1f / Mathf.Max(0.001f, inS) : 1f / Mathf.Max(0.001f, outS);
        return Mathf.MoveTowards(current, target, rate * dt);
    }

    /// <summary>Medio angulo del circulo libre (grados): el de referencia, reducido segun la intensidad.</summary>
    public static float InnerAngleDeg(float strength, float referenceHalfDeg, float maxReduction) =>
        referenceHalfDeg * (1f - Mathf.Clamp01(strength) * Mathf.Clamp01(maxReduction));

    // ------------------------------------------------------------
    // Malla: tres anillos (interior transparente, borde opaco, exterior lejano)
    // ------------------------------------------------------------

    private Mesh BuildMesh()
    {
        vertices = new Vector3[Segments * 3];
        var colors = new Color[Segments * 3];
        var tris = new int[Segments * 2 * 6];
        int t = 0;
        for (int i = 0; i < Segments; i++)
        {
            colors[i] = new Color(0f, 0f, 0f, 0f);                 // borde interior: transparente
            colors[Segments + i] = Color.black;                    // fin del difuso
            colors[2 * Segments + i] = Color.black;                // exterior
            int n = (i + 1) % Segments;
            for (int ring = 0; ring < 2; ring++)
            {
                int a = ring * Segments + i, b = ring * Segments + n;
                int c = (ring + 1) * Segments + i, d = (ring + 1) * Segments + n;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
        }
        var m = new Mesh { name = "ComfortVignette" };
        m.MarkDynamic();
        SetRing(2, OuterDeg);
        m.vertices = vertices;
        m.colors = colors;
        m.triangles = tris;
        m.bounds = new Bounds(Vector3.forward * distanceM, Vector3.one * 100f);
        return m;
    }

    private void UpdateRing(float innerDeg)
    {
        SetRing(0, innerDeg);
        SetRing(1, Mathf.Min(innerDeg + bordeDifusoDeg, OuterDeg - 1f));
        mesh.vertices = vertices;
        mesh.bounds = new Bounds(Vector3.forward * distanceM, Vector3.one * 100f);
        shownInnerDeg = innerDeg;
    }

    // Anillo a 'deg' grados del eje de la vista, sobre el plano a distanceM delante del ojo
    private void SetRing(int ring, float deg)
    {
        float r = Mathf.Tan(deg * Mathf.Deg2Rad) * distanceM;
        for (int i = 0; i < Segments; i++)
        {
            float a = i * Mathf.PI * 2f / Segments;
            vertices[ring * Segments + i] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, distanceM);
        }
    }

    private static int PickVisibleLayer(Camera cam)
    {
        int own = cam.gameObject.layer;
        if ((cam.cullingMask & (1 << own)) != 0) return own;
        for (int i = 0; i < 32; i++)
            if ((cam.cullingMask & (1 << i)) != 0) return i;
        return 0;
    }
}
