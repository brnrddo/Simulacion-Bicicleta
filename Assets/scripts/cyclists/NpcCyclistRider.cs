// ============================================================
// NpcCyclistRider.cs
// Avatar Rocketbox sentado en la bici de un ciclista NPC (E6). Rocketbox no
// trae animacion de pedaleo, asi que la pose se hace por codigo cada frame
// (sin Animator):
//   - torso inclinado 'leanDeg' hacia el manubrio (Spine1; los muslos cuelgan
//     de Spine en este esqueleto y no se mueven) y la cabeza compensada para
//     mirar al frente;
//   - piernas con IK de dos huesos (muslo, pantorrilla) hacia los pedales, que
//     giran alrededor del eje del pedalier segun la distancia recorrida
//     ('metersPerCrankRev'); rodillas hacia adelante;
//   - brazos con IK de dos huesos hacia los punos; codos hacia afuera y atras.
// Los pedales de la malla de la bici no giran (vienen unidos al cuadro): los
// pies giran sobre ellos. Los puntos estan en el espacio local del NPC (raiz).
// Lo arma SimBici > Build NPC Cyclists.
// ============================================================

using UnityEngine;

public class NpcCyclistRider : MonoBehaviour
{
    // Lo arma SimBici > Build NPC Cyclists: solo lectura
    [Header("Huesos")]
    [SerializeField, ReadOnly] private Transform spine1;
    [SerializeField, ReadOnly] private Transform head;
    [SerializeField, ReadOnly] private Transform lThigh, lCalf, lFoot, rThigh, rCalf, rFoot;
    [SerializeField, ReadOnly] private Transform lUpperArm, lForearm, lHand, rUpperArm, rForearm, rHand;

    [Header("Bici (espacio local del NPC)")]
    [SerializeField, ReadOnly] private Transform bikeRoot;
    [SerializeField, ReadOnly] private Vector3 bottomBracket = new Vector3(0f, 0.28f, 0f);
    [SerializeField, ReadOnly] private float crankLengthM = 0.17f;
    [SerializeField, ReadOnly] private float pedalHalfWidthM = 0.11f;
    [SerializeField, ReadOnly] private Vector3 leftGrip, rightGrip;
    [Tooltip("Metros recorridos por vuelta de pedal (circunferencia de la rueda x relacion de transmision).")]
    [SerializeField, ReadOnly] private float metersPerCrankRev = 4.2f;
    [Tooltip("Tobillo sobre el pedal (m): arriba y hacia atras.")]
    [SerializeField, ReadOnly] private Vector2 ankleAbovePedal = new Vector2(0.07f, -0.04f);
    [SerializeField, ReadOnly] private float leanDeg = 25f;

    private Transform[] bones;
    private Quaternion[] bindLocal;
    private Quaternion lFootRel, rFootRel;   // pie respecto de la raiz, en la pose de referencia
    private float crankDeg;

    public void Setup(Transform[] legsArms, Transform spine, Transform headBone, Transform root, Vector3 bb, float crank,
                      float pedalHalf, Vector3 gripL, Vector3 gripR, float lean, float mPerRev)
    {
        lThigh = legsArms[0]; lCalf = legsArms[1]; lFoot = legsArms[2];
        rThigh = legsArms[3]; rCalf = legsArms[4]; rFoot = legsArms[5];
        lUpperArm = legsArms[6]; lForearm = legsArms[7]; lHand = legsArms[8];
        rUpperArm = legsArms[9]; rForearm = legsArms[10]; rHand = legsArms[11];
        spine1 = spine; head = headBone; bikeRoot = root;
        bottomBracket = bb; crankLengthM = crank; pedalHalfWidthM = pedalHalf;
        leftGrip = gripL; rightGrip = gripR; leanDeg = lean; metersPerCrankRev = mPerRev;
    }

    private void Awake()
    {
        if (bikeRoot == null) bikeRoot = transform;
        bones = new[] { spine1, head, lThigh, lCalf, lFoot, rThigh, rCalf, rFoot, lUpperArm, lForearm, lHand, rUpperArm, rForearm, rHand };
        bindLocal = new Quaternion[bones.Length];
        for (int i = 0; i < bones.Length; i++) if (bones[i] != null) bindLocal[i] = bones[i].localRotation;
        if (lFoot != null) lFootRel = Quaternion.Inverse(bikeRoot.rotation) * lFoot.rotation;
        if (rFoot != null) rFootRel = Quaternion.Inverse(bikeRoot.rotation) * rFoot.rotation;
    }

    /// <summary>Avanza los pedales segun los metros recorridos.</summary>
    public void Advance(float meters) => crankDeg = Mathf.Repeat(crankDeg + meters / Mathf.Max(metersPerCrankRev, 0.1f) * 360f, 360f);

    /// <summary>Pose de prueba (para el builder): pedales en 'deg'.</summary>
    public void PoseAt(float deg) { crankDeg = deg; if (bones == null) Awake(); LateUpdate(); }

    private void LateUpdate()
    {
        if (bones == null || lThigh == null) return;
        for (int i = 0; i < bones.Length; i++) if (bones[i] != null) bones[i].localRotation = bindLocal[i];

        Vector3 right = bikeRoot.right, up = bikeRoot.up, fwd = bikeRoot.forward;
        // Torso y cabeza
        if (spine1 != null) spine1.rotation = Quaternion.AngleAxis(leanDeg, right) * spine1.rotation;
        if (head != null) head.rotation = Quaternion.AngleAxis(-leanDeg * 0.8f, right) * head.rotation;

        // Piernas hacia los pedales
        Leg(rThigh, rCalf, rFoot, rFootRel, crankDeg, +1f);
        Leg(lThigh, lCalf, lFoot, lFootRel, crankDeg + 180f, -1f);

        // Brazos hacia los punos
        Vector3 gl = bikeRoot.TransformPoint(leftGrip), gr = bikeRoot.TransformPoint(rightGrip);
        TwoBone(lUpperArm, lForearm, lHand, gl, lUpperArm.position - fwd * 0.5f - right * 0.4f - up * 0.3f);
        TwoBone(rUpperArm, rForearm, rHand, gr, rUpperArm.position - fwd * 0.5f + right * 0.4f - up * 0.3f);
    }

    private void Leg(Transform thigh, Transform calf, Transform foot, Quaternion footRel, float deg, float side)
    {
        float a = deg * Mathf.Deg2Rad;
        Vector3 pedal = bottomBracket + new Vector3(side * pedalHalfWidthM, Mathf.Cos(a) * crankLengthM, Mathf.Sin(a) * crankLengthM);
        Vector3 ankle = pedal + new Vector3(0f, ankleAbovePedal.x, ankleAbovePedal.y);
        Vector3 target = bikeRoot.TransformPoint(ankle);
        Vector3 pole = thigh.position + bikeRoot.forward * 1.0f + bikeRoot.up * 0.3f + bikeRoot.right * (side * 0.08f);
        TwoBone(thigh, calf, foot, target, pole);
        foot.rotation = bikeRoot.rotation * footRel;
    }

    /// <summary>IK analitica de dos huesos: a (raiz) -> b (codo/rodilla) -> c (extremo) hacia 'target', doblando hacia 'pole'.</summary>
    public static void TwoBone(Transform a, Transform b, Transform c, Vector3 target, Vector3 pole)
    {
        if (a == null || b == null || c == null) return;
        Vector3 pa = a.position;
        float la = Vector3.Distance(pa, b.position), lb = Vector3.Distance(b.position, c.position);
        Vector3 toT = target - pa;
        float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
        Vector3 dir = toT.sqrMagnitude > 1e-8f ? toT.normalized : Vector3.down;
        float x = (la * la - lb * lb + d * d) / (2f * d);
        float h = Mathf.Sqrt(Mathf.Max(la * la - x * x, 0f));
        Vector3 pn = (pole - pa) - dir * Vector3.Dot(pole - pa, dir);
        pn = pn.sqrMagnitude > 1e-8f ? pn.normalized : Vector3.Cross(dir, Vector3.right).normalized;
        Vector3 knee = pa + dir * x + pn * h;
        a.rotation = Quaternion.FromToRotation(b.position - pa, knee - pa) * a.rotation;
        b.rotation = Quaternion.FromToRotation(c.position - b.position, pa + dir * d - b.position) * b.rotation;
    }
}
