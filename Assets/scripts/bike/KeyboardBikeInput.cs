// KeyboardBikeInput.cs
// Fuente de input alternativa para desarrollo y pilotos sin hardware.
// Se separo de BicycleController para que la bici real y el teclado
// pasen por EXACTAMENTE el mismo modelo cinematico -- antes el camino
// de teclado tenia su propio suavizado y por lo tanto su propio
// comportamiento, asi que probar sin bici no predecia la sesion real.

using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(-100)]
public class KeyboardBikeInput : MonoBehaviour, IBikeInputSource
{
    // Del menu central (ConfiguracionExperimento, via Experimento.Config): unica fuente de estos valores
    private float maxSpeedMps => Experimento.Config.bicicleta.velocidadMaxTecladoKmh / 3.6f;

    [Header("Teclado (solo pruebas; velocidad maxima en el menu)")]
    [Tooltip("Aceleracion al mantener la tecla de avanzar (m/s2).")]
    [SerializeField, Advanced] private float accelMps2 = 3f;
    [Tooltip("Frenado al mantener la tecla de frenar (m/s2).")]
    [SerializeField, Advanced] private float brakeMps2 = 5f;
    [Tooltip("Rapidez con que gira el manillar al mantener la tecla (grados/s).")]
    [SerializeField, Advanced] private float steeringRateDegPerSec = 90f;
    [Tooltip("Rapidez con que el manillar vuelve al centro al soltar la tecla (grados/s).")]
    [SerializeField, Advanced] private float steeringReturnDegPerSec = 120f;
    // Angulo maximo del manillar: lo fija BicycleController (maxSteeringAngleDeg)
    private float maxSteeringDeg = 45f;
    public float MaxSteeringDeg { get => maxSteeringDeg; set => maxSteeringDeg = Mathf.Max(1f, value); }

    // Se habilita o no con BicycleController.allowKeyboardFallback (un solo interruptor)
    public bool IsActive => Keyboard.current != null;
    public float SpeedMps { get; private set; }
    public float SteeringDeg { get; private set; }

    private void FixedUpdate()
    {
        if (!IsActive) return;

        var kb = Keyboard.current;
        float dt = Time.fixedDeltaTime;

        bool throttle = kb.wKey.isPressed || kb.upArrowKey.isPressed;
        bool brake = kb.sKey.isPressed || kb.downArrowKey.isPressed;

        if (brake) SpeedMps = Mathf.MoveTowards(SpeedMps, 0f, brakeMps2 * dt);
        else if (throttle) SpeedMps = Mathf.MoveTowards(SpeedMps, maxSpeedMps, accelMps2 * dt);
        else SpeedMps = Mathf.MoveTowards(SpeedMps, 0f, 0.5f * dt);  // rolling resistance

        float steerInput = 0f;
        if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steerInput -= 1f;
        if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steerInput += 1f;

        // Retorno al centro al soltar: un potenciometro real montado en el
        // manubrio se queda donde lo dejaste, pero sin retorno el teclado se
        // vuelve inmanejable para probar trayectorias.
        SteeringDeg = Mathf.Approximately(steerInput, 0f)
            ? Mathf.MoveTowards(SteeringDeg, 0f, steeringReturnDegPerSec * dt)
            : Mathf.MoveTowards(SteeringDeg, steerInput * maxSteeringDeg, steeringRateDegPerSec * dt);
    }
}
