// ============================================================
// ParkedCarGroup.cs
// Un grupo de autos estacionados en la berma (E4 del plan de rutas): los
// autos, su malla combinada y sus colisiones bajo un mismo objeto, que
// ParkedCarsController activa o apaga en cada repeticion. La red del
// ciclista guarda, por grupo, el desvio que hace el camino para esquivarlo
// (CyclistPath.ParkedDetour), y solo lo aplica si el grupo esta activo.
// Lo crea SimBici > Place Parked Cars.
// ============================================================

using UnityEngine;

public class ParkedCarGroup : MonoBehaviour
{
    [Tooltip("Identificador estable (PG_01, PG_02...). Con la misma semilla del editor sale el mismo.")]
    [SerializeField, ReadOnly] private string groupId = "PG_00";
    [Tooltip("Carril de trafico junto a cuya berma esta el grupo.")]
    [SerializeField, ReadOnly] private string laneName = "";
    [Tooltip("Inicio y fin del grupo a lo largo del carril (m).")]
    [SerializeField, ReadOnly] private Vector2 laneSpanM;
    [Tooltip("Autos del grupo.")]
    [SerializeField, ReadOnly] private int carCount;
    [Tooltip("True si esta en la ruta de berma del experimento (C2 -> curva oeste -> C3).")]
    [SerializeField, ReadOnly] private bool onBermaRoute;

    public string GroupId => groupId;
    public string LaneName => laneName;
    public Vector2 LaneSpanM => laneSpanM;
    public int CarCount => carCount;
    public bool OnBermaRoute => onBermaRoute;
    public bool IsActive => gameObject.activeInHierarchy;

    public void Setup(string id, string lane, Vector2 span, int cars, bool bermaRoute)
    {
        groupId = id;
        laneName = lane;
        laneSpanM = span;
        carCount = cars;
        onBermaRoute = bermaRoute;
    }
}
