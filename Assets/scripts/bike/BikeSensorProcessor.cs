// ============================================================
// BikeSensorProcessor.cs
// ESTIMACION FISICA: pulsos Hall -> m/s, ADC -> grados.
// NO contiene modelo de vehiculo. La cinematica de la bici vive
// en BicycleController, para que el fallback de teclado pase por
// exactamente la misma dinamica y para poder cambiar el modelo
// entre condiciones sin tocar el codigo de sensores.
//
// DIAGNOSTICO: todo apagado por defecto. Los avisos que quedan
// activos son unicos o con cooldown -- ninguno puede inundar la
// consola por frame.
// ============================================================

using UnityEngine;

[DefaultExecutionOrder(-100)]  // debe correr ANTES que BicycleController
public class BikeSensorProcessor : MonoBehaviour, IBikeInputSource
{
    // Del menu central (ConfiguracionExperimento, via Experimento.Config): unica fuente de estos valores
    private float wheelCircumferenceM => Experimento.Config.bicicleta.circunferenciaRuedaM;
    private int magnetCount => Mathf.Max(1, Experimento.Config.bicicleta.imanes);

    [SerializeField, AutoRef] private SerialBikeInput serialInput;

    // ------------------------------------------------------------
    [Header("Calibracion - Rueda / Hall")]


    [Tooltip("Factor de correccion por iman. Los imanes pegados a mano rara vez quedan " +
             "equiespaciados; un error del 10% produce un rizo de velocidad de 4 ciclos " +
             "por vuelta. Se mide con el boton de calibracion (en Play) y queda escrito aqui al salir de Play.")]
    [SerializeField] private float[] magnetSpacingScale = { 1f, 1f, 1f, 1f };

    // ------------------------------------------------------------
    [Header("Calibracion - Potenciometro (steering)")]
    // Los botones capturan en Play con la bici conectada. Lo capturado vale para todas las repeticiones de esa
    // sesion de Play (SessionCalibration) y, al salir de Play, se escribe aqui (Editor/BikeCalibrationKeeper).
    [Tooltip("Tope izquierdo (cuentas del ADC). Se captura con el boton en Play; queda escrito aqui al salir de Play.")]
    [SerializeField] private int potRawMin = 190;

    [Tooltip("Manubrio recto (cuentas del ADC). Capturar con el boton en Play antes de la sesion; queda escrito aqui al salir de Play.")]
    [SerializeField] private int potRawCenter = 450;

    [Tooltip("Tope derecho (cuentas del ADC). Se captura con el boton en Play; queda escrito aqui al salir de Play.")]
    [SerializeField] private int potRawMax = 710;

    // Angulo de manillar en los topes del potenciometro: lo fija BicycleController (maxSteeringAngleDeg)
    private float maxSteeringDeg = 45f;
    public float MaxSteeringDeg { get => maxSteeringDeg; set => maxSteeringDeg = Mathf.Max(1f, value); }
    /// <summary>Circunferencia de la rueda (m). Unica fuente: el radio visual de BicycleAnimator sale de aqui.</summary>
    public float WheelCircumferenceM => wheelCircumferenceM;

    [Header("Direccion: zona muerta y filtro")]
    [Tooltip("Zona muerta en cuentas ADC alrededor del centro. Sin esto, una deriva " +
             "mecanica de 3-4 cuentas produce un giro constante minimo y el participante " +
             "se va del carril sin tocar el manubrio.")]
    [SerializeField, Advanced, Range(0, 30)] private int potCenterDeadbandRaw = 4;

    public enum SteeringFilterMode { SmoothDamp, OneEuro }

    [Tooltip("OneEuro: filtra fuerte con el manubrio quieto y casi nada al girar rapido. " +
             "SmoothDamp: el suavizado fijo anterior (condicion de referencia).")]
    [SerializeField, Advanced] private SteeringFilterMode steeringFilter = SteeringFilterMode.OneEuro;

    [Tooltip("Solo SmoothDamp. Suavizado del angulo de direccion (dither del ADC). Mantener bajo: " +
             "esto es acondicionamiento de senal, no comfort. El comfort se ajusta " +
             "en BicycleController.")]
    [SerializeField, Advanced, ShowIf(nameof(steeringFilter), SteeringFilterMode.SmoothDamp), Range(0f, 0.15f)] private float steeringSmoothTime = 0.02f;

    [Tooltip("Solo OneEuro. Corte con el manubrio quieto (Hz). Ajustar primero, con beta = 0: " +
             "bajarlo hasta que la vista no tiemble con el manubrio quieto.")]
    [SerializeField, Advanced, ShowIf(nameof(steeringFilter), SteeringFilterMode.OneEuro), Range(0.1f, 10f)] private float oneEuroMinCutoffHz = 2f;

    [Tooltip("Solo OneEuro. Cuanto sube el corte por cada grado/s de giro del manubrio. " +
             "Ajustar despues: subirlo hasta que no se note retraso al girar rapido.")]
    [SerializeField, Advanced, ShowIf(nameof(steeringFilter), SteeringFilterMode.OneEuro), Range(0f, 1f)] private float oneEuroBeta = 0.1f;

    [Tooltip("Solo OneEuro. Corte del pasa-bajos de la derivada (Hz).")]
    [SerializeField, Advanced, ShowIf(nameof(steeringFilter), SteeringFilterMode.OneEuro), Range(0.1f, 10f)] private float oneEuroDCutoffHz = 1f;

    // ------------------------------------------------------------
    [Header("Rechazo de outliers (potenciometro)")]
    [Tooltip("Margen tolerado fuera de [potRawMin, potRawMax]. El manubrio no puede pasar " +
             "sus topes mecanicos, asi que una lectura fuera de rango es electricamente " +
             "imposible, no un giro extremo. Con min=190 y max=710, un margen de 15 " +
             "rechaza todo lo que caiga fuera de 175-725.")]
    [SerializeField, Advanced, Range(0, 100)] private int potRangeMarginRaw = 15;

    [Tooltip("Salto maximo en cuentas entre muestras consecutivas (11 ms). Dejarlo laxo: " +
             "el filtro de rango hace el trabajo pesado y no tiene falsos positivos en " +
             "giros rapidos. Muy bajo recorta maniobras evasivas reales.")]
    [SerializeField, Advanced, Range(5, 300)] private int maxPotJumpPerSample = 120;

    [Tooltip("Muestras consecutivas con salto grande tras las cuales se acepta el valor. " +
             "Sin esto, si el potenciometro salta y se QUEDA en el valor nuevo (montaje " +
             "corrido), el manubrio queda congelado el resto de la sesion.")]
    [SerializeField, Advanced, Range(2, 30)] private int outlierAcceptAfterSamples = 8;

    // ------------------------------------------------------------
    [Header("Rechazo de paquetes imposibles (velocidad)")]
    [Tooltip("Un paquete que implique mas que esto se descarta entero (linea serial corrupta o " +
             "reinicio del Arduino). 25 m/s = 90 km/h.")]
    [SerializeField, Advanced, Min(5f)] private float maxPlausibleSpeedMps = 25f;

    [Tooltip("Paquetes nuevos rechazados seguidos tras los cuales se resincroniza con el Arduino " +
             "(caso tipico: el Arduino se reinicio y sus contadores volvieron a cero).")]
    [SerializeField, Advanced, Range(2, 90)] private int resyncAfterRejectedPackets = 10;

    // ------------------------------------------------------------
    [Header("Filtro Alpha-Beta (velocidad)")]
    [Tooltip("Ganancia de correccion de velocidad.")]
    [SerializeField, Advanced, Range(0f, 1f)] private float alpha = 0.30f;

    [Tooltip("Ganancia de correccion de aceleracion. Regla practica para respuesta " +
             "criticamente amortiguada: beta = alpha^2 / (2 - alpha). Con alpha=0.30 -> 0.053.")]
    [SerializeField, Advanced, Range(0f, 1f)] private float beta = 0.053f;

    [Tooltip("Techo de aceleracion estimada. Un ciclista urbano rara vez supera 2 m/s^2. " +
             "Sin este clamp, un pulso ruidoso genera una aceleracion enorme que despues " +
             "se integra durante todo el intervalo siguiente.")]
    [SerializeField, Advanced] private float maxAccelMps2 = 4f;

    [Tooltip("La medicion por pulsos es la velocidad MEDIA del intervalo, valida en su punto " +
             "medio: llega con ~dt/2 de atraso. Activar extrapola al presente usando la " +
             "aceleracion estimada. Reduce lag pero puede sobreoscilar -- medir antes de " +
             "dejarlo activo en sesiones.")]
    [SerializeField, Advanced] private bool compensateMeasurementLag = false;

    // ------------------------------------------------------------
    [Header("Frenada / parada")]
    [Tooltip("Deceleracion modelada cuando la rueda claramente se frena.")]
    [SerializeField, Advanced] private float coastDownDecelMps2 = 2f;

    [Tooltip("Multiplo del ultimo intervalo real tras el cual se aplica la deceleracion " +
             "modelada. >1 evita dispararla en el jitter normal de pedaleo constante.")]
    [SerializeField, Advanced, Range(1f, 3f)] private float coastDownIntervalFactor = 1.3f;

    [Tooltip("Tiempo sin pulso tras el cual se fuerza velocidad = 0.")]
    [SerializeField, Advanced] private float stopTimeoutSec = 1.5f;

    // ------------------------------------------------------------
    [Header("Deteccion de conexion")]
    [Tooltip("Si no llegan datos de la bici por mas de esto (s), la bici deja de ser la fuente activa.")]
    [SerializeField, Advanced] private float dataStaleTimeoutSec = 0.5f;

    // ------------------------------------------------------------
    [Header("Diagnostico (dejar apagado en sesiones)")]
    [Tooltip("Imprime un resumen por segundo. Solo para debug de calibracion.")]
    [SerializeField] private bool showDebugReadout = false;

    [Tooltip("Avisa cuando se acumulan rechazos del potenciometro, con cooldown de 10 s. " +
             "Conviene dejarlo activo: un aumento de rechazos indica hardware degradandose.")]
    [SerializeField] private bool warnOnPotRejections = true;

    // ------------------------------------------------------------
    // IBikeInputSource
    // ------------------------------------------------------------
    public bool IsActive => IsReceivingData;
    public float SpeedMps => EstimatedSpeedMps;
    public float SteeringDeg { get; private set; }

    // --- Salidas de estimacion ---
    public float EstimatedSpeedMps { get; private set; }
    public float EstimatedAccelMps2 { get; private set; }

    // --- Crudos para el logger (Fase 5) ---
    // Loguear SIEMPRE el crudo ademas del filtrado: permite re-derivar la
    // velocidad offline con otros parametros sin repetir la sesion.
    public uint RawPulseCount { get; private set; }
    public uint RawPulseTimestampUs { get; private set; }
    public uint RawNowUs { get; private set; }
    public int RawPotValue { get; private set; }
    public float LastMeasuredSpeedMps { get; private set; }
    public float TimeSinceLastPulseSec { get; private set; }

    /// <summary>Contador acumulado de muestras de potenciometro descartadas. Loguear por trial.</summary>
    public int RejectedPotSamples { get; private set; }

    /// <summary>Angulo del manubrio antes del filtro (despues de calibracion y zona muerta), grados.</summary>
    public float SteeringRawDeg { get; private set; }

    /// <summary>Paquetes descartados enteros por imposibles (ver PulsePacketCheck).</summary>
    public int RejectedPackets { get; private set; }

    public bool IsReceivingData =>
        serialInput != null && serialInput.IsConnected &&
        (Time.time - lastDataReceivedTime) < dataStaleTimeoutSec;

    // ------------------------------------------------------------
    // Estado interno
    // ------------------------------------------------------------
    private float distancePerPulseM;

    private uint lastPulseCount;
    private uint lastPulseTimestampUs;
    private bool hasReceivedFirstPulse;
    private float lastPulseIntervalSec;
    private float lastDataReceivedTime = -999f;
    private int lastSeenReadSequence = -1;

    private float steeringVelocityRef;
    private readonly OneEuroFilter steeringOneEuro = new OneEuroFilter();
    private int lastAcceptedPotRaw = -1;
    private int consecutiveOutliers;

    private bool hasPreviousPacket;
    private uint lastPacketNowUs;
    private bool lastPacketRejected;
    private int consecutiveRejectedPackets;

    private float lastReadoutTime;
    private float lastRejectionWarnTime = -999f;
    private int rejectionsAtLastWarn;

    private double[] calibIntervalSum;
    private int[] calibIntervalCount;
    private int calibPulsesRemaining;
    public bool IsCalibratingMagnets => calibPulsesRemaining > 0;

    // ------------------------------------------------------------
    // Ciclo de vida
    // ------------------------------------------------------------

    private void Awake()
    {
        // Referencia vacia: se busca sola (en la bici y, si no, en la escena)
        if (serialInput == null) serialInput = GetComponentInParent<SerialBikeInput>();
        if (serialInput == null) serialInput = FindFirstObjectByType<SerialBikeInput>();
        if (serialInput == null)
            Debug.LogError("[BikeSensorProcessor] serialInput SIN ASIGNAR. " +
                           "FixedUpdate sale en la primera linea y nada se mueve.", this);

        if (magnetSpacingScale == null || magnetSpacingScale.Length != magnetCount)
            ResizeMagnetArray();

        // Calibracion capturada antes en esta sesion de Play (p. ej. en la repeticion anterior): la recarga de la
        // escena trae los valores guardados en la escena, asi que se vuelve a aplicar la de la sesion
        bool fromSession = SessionCalibration.ApplyTo(ref potRawMin, ref potRawCenter, ref potRawMax, magnetSpacingScale);
        if (fromSession)
            Debug.Log($"[BikeSensorProcessor] Calibracion de esta sesion aplicada: min {potRawMin}, centro {potRawCenter}, max {potRawMax}" +
                      (SessionCalibration.MagnetSpacing != null ? ", espaciado de imanes" : ""), this);

        // Validacion de rango aca y no en OnValidate: OnValidate corre en cada
        // tecla, asi que reescribir un campo mientras se tipea lo vuelve ineditable.
        potRawMin = Mathf.Clamp(potRawMin, 0, 1021);
        potRawMax = Mathf.Clamp(potRawMax, potRawMin + 2, 1023);
        potRawCenter = Mathf.Clamp(potRawCenter, potRawMin + 1, potRawMax - 1);

        RecomputeDerived();

        // Crudos al CSV continuo: permiten re-derivar velocidad y direccion sin repetir la sesion
        ExperimentLogger.RegisterContinuousColumns(
            "steer_raw_deg,pot_raw,pulse_count,pulse_ts_us,speed_meas_mps,sensor_rejects", AppendLogColumns);

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        ExperimentLogger.RegisterMeta("magnet_count", magnetCount.ToString(inv));
        ExperimentLogger.RegisterMeta("wheel_circumference_m", wheelCircumferenceM.ToString("F3", inv));
        ExperimentLogger.RegisterMeta("pot_deadband_raw", potCenterDeadbandRaw.ToString(inv));
        ExperimentLogger.RegisterMeta("pot_raw_min", potRawMin.ToString(inv));
        ExperimentLogger.RegisterMeta("pot_raw_center", potRawCenter.ToString(inv));
        ExperimentLogger.RegisterMeta("pot_raw_max", potRawMax.ToString(inv));
        ExperimentLogger.RegisterMeta("pot_calibration", fromSession ? "sesion" : "escena");
        ExperimentLogger.RegisterMeta("magnet_spacing", string.Join(";", System.Array.ConvertAll(magnetSpacingScale, f => f.ToString("F3", inv))));
        ExperimentLogger.RegisterMeta("steering_filter", steeringFilter.ToString());
        ExperimentLogger.RegisterMeta("one_euro_min_cutoff_hz", oneEuroMinCutoffHz.ToString("F2", inv));
        ExperimentLogger.RegisterMeta("one_euro_beta", oneEuroBeta.ToString("F3", inv));
        ExperimentLogger.RegisterMeta("one_euro_d_cutoff_hz", oneEuroDCutoffHz.ToString("F2", inv));
        ExperimentLogger.RegisterMeta("sensor_steering_smooth_s", steeringSmoothTime.ToString("F3", inv));
        ExperimentLogger.RegisterMeta("speed_alpha", alpha.ToString("F3", inv));
        ExperimentLogger.RegisterMeta("speed_beta", beta.ToString("F3", inv));
    }

    private void AppendLogColumns(System.Text.StringBuilder sb)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        sb.Append(SteeringRawDeg.ToString("F2", inv)).Append(',');
        sb.Append(RawPotValue.ToString(inv)).Append(',');
        sb.Append(RawPulseCount.ToString(inv)).Append(',');
        sb.Append(RawPulseTimestampUs.ToString(inv)).Append(',');
        sb.Append(LastMeasuredSpeedMps.ToString("F3", inv)).Append(',');
        sb.Append((RejectedPackets + RejectedPotSamples).ToString(inv));
    }

    private void OnValidate() => RecomputeDerived();

    private void RecomputeDerived()
    {
        distancePerPulseM = wheelCircumferenceM / Mathf.Max(1, magnetCount);
    }

    private void FixedUpdate()
    {
        if (serialInput == null || !serialInput.IsConnected)
        {
            ResetEstimates();
            return;
        }

        // Comparar contra la copia propia del contador en vez de un HasNewData()
        // que consuma el flag: asi el logger puede leer lo mismo sin robar lecturas.
        int seq = serialInput.ReadSequence;
        bool isNewPacket = seq != lastSeenReadSequence;
        if (isNewPacket)
        {
            lastSeenReadSequence = seq;
            lastDataReceivedTime = Time.time;
        }

        SerialBikeInput.RawSensorData raw = serialInput.GetLatestData();
        if (!raw.isValid) return;

        // Un paquete imposible se descarta entero (contadores y potenciometro): este tick no cambia nada
        if (!AcceptPacket(raw, isNewPacket))
        {
            ReportDiagnostics();
            return;
        }

        RawPulseCount = raw.pulseCount;
        RawPulseTimestampUs = raw.pulseTimestampUs;
        RawNowUs = raw.nowUs;
        RawPotValue = raw.potRaw;   // crudo al log, sin filtrar

        UpdateSteering(ValidatePotReading(raw.potRaw));
        UpdateSpeedEstimate(raw);

        ReportDiagnostics();
    }

    // ------------------------------------------------------------
    // VALIDACION DEL PAQUETE
    // ------------------------------------------------------------

    /// <summary>
    /// False si el paquete es fisicamente imposible respecto del ultimo aceptado (linea serial
    /// corrupta o Arduino reiniciado). Sin esto, un contador de pulsos que "retrocede" se lee como
    /// miles de millones de pulsos y la bici salta kilometros en un tick.
    /// </summary>
    private bool AcceptPacket(SerialBikeInput.RawSensorData raw, bool isNewPacket)
    {
        if (!hasPreviousPacket)
        {
            // Primer paquete (o resincronizacion): se toma como referencia, sin medir nada con el
            hasPreviousPacket = true;
            lastPacketRejected = false;
            consecutiveRejectedPackets = 0;
            lastPacketNowUs = raw.nowUs;
            lastPulseCount = raw.pulseCount;
            lastPulseTimestampUs = raw.pulseTimestampUs;
            return true;
        }

        // El mismo paquete rechazado, leido otra vez: sigue rechazado y no cuenta de nuevo
        if (!isNewPacket && lastPacketRejected) return false;

        if (PulsePacketCheck.IsPlausible(lastPulseCount, lastPulseTimestampUs, lastPacketNowUs,
                                         raw.pulseCount, raw.pulseTimestampUs, raw.nowUs,
                                         distancePerPulseM, maxPlausibleSpeedMps))
        {
            lastPacketNowUs = raw.nowUs;
            lastPacketRejected = false;
            consecutiveRejectedPackets = 0;
            return true;
        }

        lastPacketRejected = true;
        RejectedPackets++;
        consecutiveRejectedPackets++;

        if (consecutiveRejectedPackets >= resyncAfterRejectedPackets)
        {
            // No fue una linea suelta: el Arduino se reinicio o estuvo mudo mucho tiempo.
            // Se parte de cero en vez de seguir con una velocidad que ya no se puede corregir.
            Debug.LogWarning($"[BikeSensorProcessor] {consecutiveRejectedPackets} paquetes imposibles seguidos: " +
                             "resincronizando con el Arduino (reinicio del Arduino?).", this);
            hasPreviousPacket = false;
            hasReceivedFirstPulse = false;
            EstimatedSpeedMps = 0f;
            EstimatedAccelMps2 = 0f;
        }
        return false;
    }

    // ------------------------------------------------------------
    // DIRECCION
    // ------------------------------------------------------------

    /// <summary>
    /// Dos capas de rechazo:
    ///  1. Rango fisico -- fuera de los topes mecanicos del manubrio es
    ///     electricamente imposible. Se rechaza siempre, sin importar
    ///     cuantas veces se repita.
    ///  2. Salto maximo -- filtra picos transitorios, pero cede si el valor
    ///     nuevo se sostiene: un rechazo permanente convierte un glitch en
    ///     un manubrio muerto.
    /// El orden importa. Si el salto se evaluara primero, ocho glitches
    /// seguidos a 1023 bastarian para que la capa 2 los aceptara como validos.
    /// </summary>
    private int ValidatePotReading(int potRaw)
    {
        int fallback = lastAcceptedPotRaw >= 0 ? lastAcceptedPotRaw : potRawCenter;

        // --- Capa 1: rango fisico ---
        if (potRaw < potRawMin - potRangeMarginRaw || potRaw > potRawMax + potRangeMarginRaw)
        {
            RejectedPotSamples++;
            consecutiveOutliers = 0;   // fuera de rango nunca es movimiento real
            return fallback;
        }

        if (lastAcceptedPotRaw < 0)
        {
            lastAcceptedPotRaw = potRaw;   // primera lectura de la sesion
            return potRaw;
        }

        // --- Capa 2: salto maximo por muestra ---
        if (Mathf.Abs(potRaw - lastAcceptedPotRaw) > maxPotJumpPerSample)
        {
            consecutiveOutliers++;
            RejectedPotSamples++;

            if (consecutiveOutliers < outlierAcceptAfterSamples)
                return lastAcceptedPotRaw;

            // Se sostuvo: movimiento real o montaje corrido. Resincronizar.
            Debug.LogWarning($"[BikeSensorProcessor] Salto sostenido de potenciometro: " +
                             $"{lastAcceptedPotRaw} -> {potRaw}. Aceptado. Revisar cableado.", this);
        }

        consecutiveOutliers = 0;
        lastAcceptedPotRaw = potRaw;
        return potRaw;
    }

    private void UpdateSteering(int potRaw)
    {
        float target = CalculateSteeringDeg(potRaw);
        SteeringRawDeg = target;

        if (steeringFilter == SteeringFilterMode.OneEuro)
        {
            // Se copian en cada tick para poder ajustarlos en Play desde el Inspector
            steeringOneEuro.MinCutoffHz = oneEuroMinCutoffHz;
            steeringOneEuro.Beta = oneEuroBeta;
            steeringOneEuro.DCutoffHz = oneEuroDCutoffHz;
            SteeringDeg = steeringOneEuro.Filter(target, Time.fixedDeltaTime);
            return;
        }

        SteeringDeg = steeringSmoothTime > 0f
            ? Mathf.SmoothDamp(SteeringDeg, target, ref steeringVelocityRef,
                               steeringSmoothTime, Mathf.Infinity, Time.fixedDeltaTime)
            : target;
    }

    private float CalculateSteeringDeg(int potRaw)
    {
        int delta = potRaw - potRawCenter;
        if (Mathf.Abs(delta) <= potCenterDeadbandRaw) return 0f;

        // Se resta el ancho de la zona muerta en vez de saltar de 0 al valor
        // completo: sin esto hay un escalon discreto al salir de la zona muerta.
        int corrected = potRawCenter + delta - (int)Mathf.Sign(delta) * potCenterDeadbandRaw;

        // Mapeo asimetrico de 3 puntos. InverseLerp clampea a 0..1, asi que un
        // valor de borde no extrapola a un angulo absurdo.
        float normalized = corrected <= potRawCenter
            ? Mathf.InverseLerp(potRawMin, potRawCenter, corrected) - 1f   // -1..0
            : Mathf.InverseLerp(potRawCenter, potRawMax, corrected);       //  0..1

        return normalized * maxSteeringDeg;
    }

    /// <summary>
    /// Fija el centro a la lectura actual. Llamar con el manubrio recto, una vez
    /// por sesion, antes del primer trial. La deriva mecanica entre sesiones es la
    /// causa mas comun de sesgo lateral sistematico en los datos de offset.
    /// </summary>
    [ContextMenu("1. Cero de direccion (manubrio recto)"), InspectorButton("Capturar centro del manubrio (recto)")]
    public void ZeroSteering() { if (CapturePot(ref potRawCenter, "centro")) SessionCalibration.Center = potRawCenter; }

    [ContextMenu("2. Capturar tope izquierdo"), InspectorButton("Capturar tope izquierdo")]
    public void CapturePotMin() { if (CapturePot(ref potRawMin, "minimo")) SessionCalibration.Min = potRawMin; }

    [ContextMenu("3. Capturar tope derecho"), InspectorButton("Capturar tope derecho")]
    public void CapturePotMax() { if (CapturePot(ref potRawMax, "maximo")) SessionCalibration.Max = potRawMax; }

    private bool CapturePot(ref int target, string label)
    {
        if (!Application.isPlaying || serialInput == null || !serialInput.IsConnected)
        {
            Debug.LogWarning("[BikeSensorProcessor] Sin conexion serial: no se puede capturar (en Play, con la bici conectada).", this);
            return false;
        }

        var raw = serialInput.GetLatestData();
        if (!raw.isValid) return false;

        target = raw.potRaw;
        lastAcceptedPotRaw = -1;   // resincronizar el filtro tras recalibrar
        Debug.Log($"[BikeSensorProcessor] Tope {label} capturado: {target}. Vale para las repeticiones siguientes y queda en la escena al salir de Play.", this);
        return true;
    }

    // ------------------------------------------------------------
    // CALIBRACION DE LA SESION
    // ------------------------------------------------------------

    /// <summary>
    /// Calibracion capturada con los botones en esta sesion de Play. Es estatica: sobrevive a la recarga
    /// de la escena (repeticion siguiente) y la aplica el Awake del sensor. Al salir de Play,
    /// Editor/BikeCalibrationKeeper la escribe en la escena para que quede fija.
    /// </summary>
    public static class SessionCalibration
    {
        public static int? Min, Center, Max;
        public static float[] MagnetSpacing;
        public static bool Any => Min.HasValue || Center.HasValue || Max.HasValue || MagnetSpacing != null;

        public static void Clear() { Min = Center = Max = null; MagnetSpacing = null; }

        /// <summary>Aplica lo capturado; el espaciado solo si tiene un factor por iman. True si cambio algo.</summary>
        public static bool ApplyTo(ref int min, ref int center, ref int max, float[] spacing)
        {
            bool any = false;
            if (Min.HasValue) { min = Min.Value; any = true; }
            if (Center.HasValue) { center = Center.Value; any = true; }
            if (Max.HasValue) { max = Max.Value; any = true; }
            if (MagnetSpacing != null && spacing != null && MagnetSpacing.Length == spacing.Length)
            {
                System.Array.Copy(MagnetSpacing, spacing, spacing.Length);
                any = true;
            }
            return any;
        }
    }

    // Cada Play empieza sin calibracion de sesion (tambien con la recarga de dominio desactivada)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSessionCalibration() => SessionCalibration.Clear();

    // ------------------------------------------------------------
    // VELOCIDAD
    // ------------------------------------------------------------

    private void UpdateSpeedEstimate(SerialBikeInput.RawSensorData raw)
    {
        float dt = Time.fixedDeltaTime;

        // Tiempo sin pulso medido en el reloj del Arduino (estable) mas la edad
        // del paquete medida en Unity. Acumular solo con fixedDeltaTime
        // arrastraria el jitter del driver USB.
        if (hasReceivedFirstPulse)
        {
            float arduinoGapSec = (raw.nowUs - raw.pulseTimestampUs) / 1_000_000f;
            float packetAgeSec = Mathf.Max(0f, Time.time - lastDataReceivedTime);
            TimeSinceLastPulseSec = arduinoGapSec + packetAgeSec;
        }

        // --- Prediccion: todos los ticks, haya o no pulso nuevo ---
        EstimatedSpeedMps += EstimatedAccelMps2 * dt;

        // --- Correccion: solo si cambio el contador de pulsos ---
        if (raw.pulseCount != lastPulseCount)
        {
            if (hasReceivedFirstPulse)
            {
                // Resta unsigned: envuelve correctamente el overflow de micros().
                uint deltaPulses = raw.pulseCount - lastPulseCount;
                uint deltaTimeUs = raw.pulseTimestampUs - lastPulseTimestampUs;

                if (deltaTimeUs > 0 && deltaPulses > 0)
                {
                    float dtSec = deltaTimeUs / 1_000_000f;
                    float measured = DistanceForPulses(lastPulseCount, raw.pulseCount) / dtSec;

                    if (compensateMeasurementLag)
                        measured += EstimatedAccelMps2 * dtSec * 0.5f;

                    LastMeasuredSpeedMps = measured;

                    float residual = measured - EstimatedSpeedMps;
                    EstimatedSpeedMps += alpha * residual;
                    EstimatedAccelMps2 += (beta * residual) / dtSec;

                    lastPulseIntervalSec = dtSec / deltaPulses;

                    if (deltaPulses == 1) AccumulateMagnetCalibration(raw.pulseCount, dtSec);
                }
            }
            else
            {
                // Primer pulso: solo sincronizar referencia, sin corregir contra
                // un estado inicial arbitrario.
                hasReceivedFirstPulse = true;
            }

            lastPulseCount = raw.pulseCount;
            lastPulseTimestampUs = raw.pulseTimestampUs;
            TimeSinceLastPulseSec = 0f;
        }

        ApplyNoPulseConstraints(dt);

        EstimatedAccelMps2 = Mathf.Clamp(EstimatedAccelMps2, -maxAccelMps2, maxAccelMps2);

        if (EstimatedSpeedMps <= 0f)
        {
            // La bici no retrocede. Ademas hay que matar la aceleracion negativa:
            // dejarla hace que el proximo pulso arranque con un residual enorme
            // y la velocidad pegue un salto.
            EstimatedSpeedMps = 0f;
            EstimatedAccelMps2 = Mathf.Max(0f, EstimatedAccelMps2);
        }
    }

    /// <summary>
    /// Cota fisica: si no llego un pulso en T segundos, la rueda recorrio menos
    /// de una distancia-por-pulso en T, asi que la velocidad media es como maximo
    /// d/T. Da un decaimiento hiperbolico natural, y en T = ultimo intervalo la
    /// cota coincide con la ultima velocidad medida, asi que no interfiere con el
    /// pedaleo constante.
    /// </summary>
    private void ApplyNoPulseConstraints(float dt)
    {
        if (!hasReceivedFirstPulse) return;
        if (TimeSinceLastPulseSec <= lastPulseIntervalSec) return;

        float upperBound = distancePerPulseM / Mathf.Max(TimeSinceLastPulseSec, 1e-4f);
        if (EstimatedSpeedMps > upperBound)
        {
            EstimatedSpeedMps = upperBound;
            EstimatedAccelMps2 = Mathf.Min(EstimatedAccelMps2, 0f);
        }

        if (TimeSinceLastPulseSec > lastPulseIntervalSec * coastDownIntervalFactor)
        {
            EstimatedAccelMps2 = Mathf.Min(EstimatedAccelMps2, 0f);
            EstimatedSpeedMps = Mathf.MoveTowards(EstimatedSpeedMps, 0f, coastDownDecelMps2 * dt);
        }

        if (TimeSinceLastPulseSec > stopTimeoutSec)
        {
            EstimatedSpeedMps = 0f;
            EstimatedAccelMps2 = 0f;
        }
    }

    private float DistanceForPulses(uint fromExclusive, uint toInclusive)
    {
        uint delta = toInclusive - fromExclusive;

        // Salto grande (hitch de Unity): usar el promedio, recorrer el array
        // no aporta nada y el costo crece.
        if (delta > 64 || magnetCount <= 1) return delta * distancePerPulseM;

        float total = 0f;
        for (uint p = fromExclusive + 1; p <= toInclusive; p++)
            total += distancePerPulseM * magnetSpacingScale[(int)(p % (uint)magnetCount)];

        return total;
    }

    private void ResetEstimates()
    {
        // Sin conexion la estimacion NO debe quedar congelada en el ultimo valor:
        // eso deja la bici deslizandose a velocidad constante.
        EstimatedSpeedMps = 0f;
        EstimatedAccelMps2 = 0f;
        hasReceivedFirstPulse = false;
        hasPreviousPacket = false;
    }

    // ------------------------------------------------------------
    // DIAGNOSTICO
    // ------------------------------------------------------------

    private void ReportDiagnostics()
    {
        if (showDebugReadout && Time.time - lastReadoutTime >= 1f)
        {
            lastReadoutTime = Time.time;
            Debug.Log($"[Processor] pulsos={RawPulseCount} pot={RawPotValue} " +
                      $"v={EstimatedSpeedMps:F2} m/s steer={SteeringDeg:F1} " +
                      $"sinPulso={TimeSinceLastPulseSec:F2}s rechazos={RejectedPotSamples}");
        }

        // Cooldown de 10 s y solo si hubo rechazos nuevos: no puede inundar la
        // consola aunque el potenciometro falle continuamente.
        if (warnOnPotRejections &&
            RejectedPotSamples > rejectionsAtLastWarn &&
            Time.time - lastRejectionWarnTime >= 10f)
        {
            int nuevos = RejectedPotSamples - rejectionsAtLastWarn;
            lastRejectionWarnTime = Time.time;
            rejectionsAtLastWarn = RejectedPotSamples;
            Debug.LogWarning($"[BikeSensorProcessor] {nuevos} muestras de potenciometro " +
                             $"descartadas en los ultimos 10 s (total {RejectedPotSamples}).", this);
        }
    }

    // ------------------------------------------------------------
    // CALIBRACION DE ESPACIADO DE IMANES
    // ------------------------------------------------------------

    /// <summary>
    /// Arrancar, pedalear a velocidad lo mas constante posible durante ~10 vueltas
    /// y esperar. Compara el intervalo medio de cada iman contra el promedio y
    /// deriva un factor de arco por iman.
    /// </summary>
    [ContextMenu("4. Calibrar espaciado de imanes (10 vueltas)"), InspectorButton("Calibrar espaciado de imanes (10 vueltas)")]
    public void BeginMagnetCalibration() => BeginMagnetCalibration(10);

    public void BeginMagnetCalibration(int revolutions)
    {
        calibIntervalSum = new double[magnetCount];
        calibIntervalCount = new int[magnetCount];
        calibPulsesRemaining = revolutions * magnetCount;
        Debug.Log($"[BikeSensorProcessor] Calibrando imanes: pedalear parejo, " +
                  $"{calibPulsesRemaining} pulsos.", this);
    }

    [ContextMenu("Reiniciar array de calibracion de imanes")]
    private void ResizeMagnetArray()
    {
        // No va en OnValidate: tipear "40" en magnetCount pasa por el valor
        // intermedio 4, y redimensionar en cada tecla borraria una calibracion hecha.
        var resized = new float[Mathf.Max(1, magnetCount)];
        for (int i = 0; i < resized.Length; i++)
            resized[i] = (magnetSpacingScale != null && i < magnetSpacingScale.Length)
                ? magnetSpacingScale[i] : 1f;
        magnetSpacingScale = resized;
    }

    private void AccumulateMagnetCalibration(uint pulseIndex, float intervalSec)
    {
        if (calibPulsesRemaining <= 0) return;

        int idx = (int)(pulseIndex % (uint)magnetCount);
        calibIntervalSum[idx] += intervalSec;
        calibIntervalCount[idx]++;
        calibPulsesRemaining--;

        if (calibPulsesRemaining == 0) FinishMagnetCalibration();
    }

    private void FinishMagnetCalibration()
    {
        var means = new double[magnetCount];
        double grandMean = 0d;

        for (int i = 0; i < magnetCount; i++)
        {
            if (calibIntervalCount[i] == 0)
            {
                Debug.LogWarning("[BikeSensorProcessor] Calibracion incompleta.", this);
                return;
            }
            means[i] = calibIntervalSum[i] / calibIntervalCount[i];
            grandMean += means[i];
        }
        grandMean /= magnetCount;

        // A velocidad constante el intervalo es proporcional al arco recorrido,
        // asi que el cociente contra la media es directamente el factor de arco.
        for (int i = 0; i < magnetCount; i++)
            magnetSpacingScale[i] = (float)(means[i] / grandMean);
        SessionCalibration.MagnetSpacing = (float[])magnetSpacingScale.Clone();

        Debug.Log("[BikeSensorProcessor] Espaciado calibrado: " +
                  string.Join(", ", System.Array.ConvertAll(magnetSpacingScale, f => f.ToString("F3"))), this);
    }
}