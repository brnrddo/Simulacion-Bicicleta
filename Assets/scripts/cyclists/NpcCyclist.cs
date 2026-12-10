// ============================================================
// NpcCyclist.cs
// Un ciclista NPC de la ciclovia (E6). El estado (s sobre el circuito,
// velocidad, parametros IDM) lo avanza CyclistManager en FixedUpdate; este
// componente guarda el estado, mueve el Rigidbody kinematico y anima la bici
// (ruedas) y al ciclista (NpcCyclistRider) segun la velocidad.
// Va en la capa Cyclist (11), que el CollisionDetector del participante cuenta.
// Lo crea SimBici > Build NPC Cyclists (prefabs) y lo instancia CyclistManager.
// ============================================================

using UnityEngine;

[RequireComponent(typeof(Rigidbody))]
public class NpcCyclist : MonoBehaviour
{
    // Lo arma SimBici > Build NPC Cyclists: solo lectura
    [Tooltip("Ruedas (giran segun la velocidad).")]
    [SerializeField, ReadOnly] private Transform frontWheel;
    [SerializeField, ReadOnly] private Transform rearWheel;
    [SerializeField, ReadOnly] private float wheelRadiusM = 0.334f;
    [SerializeField, ReadOnly] private NpcCyclistRider rider;

    public int Id { get; set; }
    /// <summary>Distancia sobre el circuito (m, centro de la bici).</summary>
    public float S { get; set; }
    public float Speed { get; set; }
    public IdmParams Params { get; set; }
    public float LengthM => NpcCyclistModel.LengthM;
    /// <summary>Tramo de la red del ciclista en que va y metros desde su inicio (para los giros de autos).</summary>
    public CyclistPath Path { get; set; }
    public float PathS { get; set; }
    /// <summary>Motivo de la ultima aceleracion (lider, semaforo, peaton, auto, participante, libre).</summary>
    public string Constraint { get; set; } = "libre";

    private Rigidbody rb;
    private float wheelAngleDeg;
    private Quaternion frontBase = Quaternion.identity, rearBase = Quaternion.identity;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        if (rider == null) rider = GetComponentInChildren<NpcCyclistRider>();
        if (frontWheel != null) frontBase = frontWheel.localRotation;
        if (rearWheel != null) rearBase = rearWheel.localRotation;
    }

    public void SetParts(Transform front, Transform rear, NpcCyclistRider r)
    {
        frontWheel = front; rearWheel = rear; rider = r;
    }

    public void SetPose(Vector3 position, Vector3 forward, bool teleport)
    {
        var rot = Quaternion.LookRotation(forward, Vector3.up);
        if (teleport || rb == null) { transform.SetPositionAndRotation(position, rot); if (rb != null) { rb.position = position; rb.rotation = rot; } }
        else { rb.MovePosition(position); rb.MoveRotation(rot); }
    }

    private void Update()
    {
        float dAngle = Speed * Time.deltaTime / Mathf.Max(wheelRadiusM, 0.05f) * Mathf.Rad2Deg;
        wheelAngleDeg = Mathf.Repeat(wheelAngleDeg + dAngle, 360f);
        if (rearWheel != null) rearWheel.localRotation = rearBase * Quaternion.Euler(wheelAngleDeg, 0f, 0f);
        if (frontWheel != null) frontWheel.localRotation = frontBase * Quaternion.Euler(wheelAngleDeg, 0f, 0f);
        if (rider != null) rider.Advance(Speed * Time.deltaTime);
    }
}
