// ============================================================
// ParkedVehicle.cs
// Auto estacionado (escenografia): no circula ni lo ve el trafico, pero la bici
// choca con el (BoxCollider en StaticObstacle) y la red del ciclista lo esquiva.
// Lo coloca SimBici > Place Parked Cars. Pinta la carroceria al habilitarse,
// porque el MaterialPropertyBlock no se guarda en la escena.
// ============================================================

using UnityEngine;

[ExecuteAlways]
public class ParkedVehicle : MonoBehaviour
{
    [Tooltip("Largo del auto (m).")]
    [SerializeField, ReadOnly] private float lengthM = 4.3f;
    [Tooltip("Ancho del auto (m).")]
    [SerializeField, ReadOnly] private float widthM = 1.85f;
    [Tooltip("Pinta la carroceria con bodyColor.")]
    [SerializeField, ReadOnly] private bool paintBody = true;
    [Tooltip("Color de la carroceria.")]
    [SerializeField, ReadOnly] private Color bodyColor = Color.white;
    [SerializeField, ReadOnly] private Renderer body;

    private static readonly int BodyColorId = Shader.PropertyToID("_BodyColor");

    public float LengthM => lengthM;
    public float WidthM => widthM;

    public void Setup(float length, float width, Renderer bodyRenderer, bool paint, Color color)
    {
        lengthM = length; widthM = width; body = bodyRenderer; paintBody = paint; bodyColor = color;
        Apply();
    }

    private void OnEnable() => Apply();

    private void Apply()
    {
        if (body == null || !paintBody) return;
        var mpb = new MaterialPropertyBlock();
        body.GetPropertyBlock(mpb);
        mpb.SetColor(BodyColorId, bodyColor);
        body.SetPropertyBlock(mpb);
    }
}
