// ============================================================
// ParkedCarsController.cs
// Que grupos de autos estacionados hay en esta repeticion (E4 del plan de
// rutas). Va en el objeto Autos_Estacionados. Al iniciar (antes que el
// trafico y la ruta del ciclista) activa o apaga cada ParkedCarGroup segun
// el modo:
//   All      : todos
//   None     : ninguno
//   List     : los ids de 'groupIds' (p. ej. "PG_03,PG_07")
//   Fraction : cada grupo aparece con probabilidad 'fraction', sorteada con
//              TrafficManager.CreateRng(seed, 5200) (misma semilla = mismos grupos)
// 'onlyBermaRoute' limita List y Fraction a los grupos de la ruta de berma;
// los demas quedan como en All.
// Registra el evento parked_layout y los grupos en _meta.txt.
// ============================================================

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

[DefaultExecutionOrder(-60)]  // antes de RiderRoute (que proyecta sobre la red con los desvios activos)
public class ParkedCarsController : MonoBehaviour
{
    public const int RngOffset = 5200;
    public enum Mode { All, None, List, Fraction }

    [Tooltip("All: todos los grupos; None: ninguno; List: los de groupIds; Fraction: cada grupo con probabilidad fraction.")]
    [SerializeField] private Mode mode = Mode.All;
    [Tooltip("Solo modo List: ids separados por coma.")]
    [SerializeField] private string groupIds = "";
    [Tooltip("Solo modo Fraction: probabilidad de que aparezca cada grupo.")]
    [SerializeField, Range(0f, 1f)] private float fraction = 0.5f;
    [Tooltip("List y Fraction solo deciden los grupos de la ruta de berma; los demas aparecen siempre.")]
    [SerializeField] private bool onlyBermaRoute = true;

    public Mode CurrentMode { get => mode; set => mode = value; }
    public string GroupIds { get => groupIds; set => groupIds = value ?? ""; }
    public float Fraction { get => fraction; set => fraction = Mathf.Clamp01(value); }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private void Awake()
    {
        var groups = GetComponentsInChildren<ParkedCarGroup>(true).OrderBy(g => g.GroupId, System.StringComparer.Ordinal).ToList();
        var tm = FindFirstObjectByType<TrafficManager>();
        var rng = TrafficManager.CreateRng(tm != null ? tm.MasterSeed : 0, RngOffset);
        var listed = new HashSet<string>(groupIds.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0));

        var active = Select(groups.Select(g => (g.GroupId, g.OnBermaRoute)).ToList(), mode, listed, fraction, onlyBermaRoute, rng);
        foreach (var g in groups) g.gameObject.SetActive(active.Contains(g.GroupId));

        ExperimentLogger.RegisterMeta("parked_mode", mode.ToString());
        if (mode == Mode.List) ExperimentLogger.RegisterMeta("parked_list", groupIds);
        if (mode == Mode.Fraction) ExperimentLogger.RegisterMeta("parked_fraction", fraction.ToString("0.###", Inv));
        ExperimentLogger.RegisterMeta("parked_only_berma_route", onlyBermaRoute.ToString());
        foreach (var g in groups)
            ExperimentLogger.RegisterMeta($"parked_{g.GroupId}", string.Format(Inv, "active={0};lane={1};s={2:F1}-{3:F1};cars={4};berma_route={5}",
                active.Contains(g.GroupId) ? 1 : 0, g.LaneName, g.LaneSpanM.x, g.LaneSpanM.y, g.CarCount, g.OnBermaRoute ? 1 : 0));
    }

    private void Start()
    {
        var groups = GetComponentsInChildren<ParkedCarGroup>(true).OrderBy(g => g.GroupId, System.StringComparer.Ordinal).ToList();
        EventBus.Publish("parked_layout", "parked", string.Format(Inv, "mode={0};active={1};active_cars={2};berma_route_active={3};total_groups={4}",
            mode, string.Join("|", groups.Where(g => g.IsActive).Select(g => g.GroupId)), groups.Where(g => g.IsActive).Sum(g => g.CarCount),
            string.Join("|", groups.Where(g => g.IsActive && g.OnBermaRoute).Select(g => g.GroupId)), groups.Count));
    }

    /// <summary>
    /// Grupos activos segun el modo. Logica pura para testearla. Recorre en el orden dado (por id) y en Fraction
    /// consume un numero por cada grupo que decide (determinista).
    /// </summary>
    public static HashSet<string> Select(IReadOnlyList<(string id, bool onBermaRoute)> groups, Mode mode, ICollection<string> listed,
                                         float fraction, bool onlyBermaRoute, System.Random rng)
    {
        var active = new HashSet<string>();
        foreach (var (id, berma) in groups)
        {
            bool decides = !onlyBermaRoute || berma;
            bool on;
            switch (mode)
            {
                case Mode.None: on = false; break;
                case Mode.List: on = decides ? listed.Contains(id) : true; break;
                case Mode.Fraction: on = decides ? rng.NextDouble() < fraction : true; break;
                default: on = true; break;
            }
            if (on) active.Add(id);
        }
        return active;
    }
}
