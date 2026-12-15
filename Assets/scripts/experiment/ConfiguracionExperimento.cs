// ============================================================
// ConfiguracionExperimento.cs
// Menu central del experimento (F3 del plan de parametros, 2026-12-03): un
// asset por condicion (Config_Base.asset, ...) con todo lo que se ajusta
// para una sesion. Lo elige el componente Experimento (objeto "experiment").
// Es la UNICA fuente de estos valores: los componentes los leen de aqui
// (Experimento.Config) y ya no tienen su propia copia.
// Unidades amigables (km/h, %, s); la conversion a SI la hace el codigo.
// La calibracion de los modelos (IDM, fuerza social, filtros, maniobra de
// adelantamiento...) sigue en sus componentes y en el DriverProfile.
// Al empezar la sesion se vuelca completo a _meta.txt (cfg.<seccion>.<campo>).
// ============================================================

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

[CreateAssetMenu(fileName = "Config_Nueva", menuName = "SimBici/Configuracion del experimento")]
public class ConfiguracionExperimento : ScriptableObject
{
    [Serializable]
    public class Sesion
    {
        public const string IdPruebas = "PRUEBA";
        /// <summary>Id del participante: el del archivo CSV, o PRUEBA sin archivo (modo pruebas). No se guarda en el asset.</summary>
        [NonSerialized] public string participante = IdPruebas;
        [Tooltip("Condicion o bloque: va en el nombre de los archivos y en _meta.txt.")]
        public string condicion = "sandbox";
        [Tooltip("Semilla de la repeticion: con la misma semilla se repite todo el azar (trafico, peatones, NPC, estacionados).")]
        public int semilla = 12345;
        [Tooltip("Carpeta de los registros. Vacio = Documentos/SimBici/Logs.")]
        public string carpetaRegistros = "";
        [Tooltip("Guardar el registro continuo (_continuous.csv, 90 Hz).")]
        public bool guardarRegistroContinuo = true;
        [Tooltip("Modo pruebas (sin archivo del participante): normalmente no se registra nada. Activar solo para revisar " +
                 "los registros durante el desarrollo (quedan como PRUEBA_...).")]
        public bool registrarPruebas = false;
        [Tooltip("Cuantas repeticiones hace el participante (sin archivo del participante). El archivo lo reemplaza.")]
        [Min(1)] public int repeticiones = 1;
        [Tooltip("Tecla con que el experimentador empieza la repeticion siguiente (despues del fin de una).")]
        public Key teclaSiguienteRepeticion = Key.Space;
        [Tooltip("Tecla con que el experimentador termina la repeticion en curso (p. ej. si el participante se pierde).")]
        public Key teclaTerminarRepeticion = Key.T;
        /// <summary>Repeticion en curso (1 a repeticiones). La pone Experimento al empezar; no se guarda en el asset.</summary>
        [NonSerialized] public int repeticion = 1;
    }

    [Serializable]
    public class Bicicleta
    {
        [Tooltip("Puerto USB del Arduino de la bici (p. ej. COM3).")]
        public string puertoUsb = "COM3";
        [Tooltip("Permitir manejar con el teclado si la bici no entrega datos. APAGAR en sesiones con participantes: " +
                 "si el USB se cae, el sistema pasaria a teclado sin avisar.")]
        public bool permitirTeclado = true;
        [Tooltip("Velocidad maxima con teclado (km/h).")]
        [Min(1f)] public float velocidadMaxTecladoKmh = 21.6f;
        [Tooltip("Kinematic: modelo de bicicleta clasico. CurvatureMapped: el manillar fija la curvatura (recomendado).")]
        public BicycleController.SteeringMode modoDireccion = BicycleController.SteeringMode.CurvatureMapped;
        [Tooltip("Angulo maximo del manillar (grados). El sensor y el teclado mapean a este rango.")]
        [Range(5f, 80f)] public float anguloMaxManillarDeg = 45f;
        [Tooltip("Giro maximo de la vista (grados/s), por confort en VR. Reportar en el paper.")]
        [Min(10f)] public float giroMaxVistaDegS = 90f;
        [Tooltip("Inclinacion maxima en curvas (grados), limite fisico del giro.")]
        [Range(5f, 60f)] public float inclinacionMaxDeg = 40f;
        [Tooltip("Inclinar el modelo de la bici en las curvas (solo el modelo; la camara no se inclina).")]
        public bool inclinacionVisual = true;
        [Tooltip("Cuanto se inclina el modelo respecto de la inclinacion fisica (%).")]
        [Range(0f, 100f)] public float inclinacionVisualPct = 11.9f;
        [Tooltip("Circunferencia de la rueda (m). Define la velocidad medida y el radio de la rueda visual.")]
        [Min(0.5f)] public float circunferenciaRuedaM = 2.1f;
        [Tooltip("Pulsos del sensor por vuelta de la rueda (imanes). Hoy 3 con 6 imanes en la rueda: pendiente la prueba " +
                 "de una vuelta del plan de la bici (si da 6 pulsos, poner 6 y calibrar el espaciado).")]
        [Range(1, 64)] public int imanes = 3;
        [Tooltip("Medio ancho del manubrio (m): del eje al extremo del puno. Adelantamiento, eventos de peatones y holgura.")]
        [Min(0.1f)] public float medioAnchoManubrioM = 0.30f;
    }

    [Serializable]
    public class Comodidad
    {
        [Tooltip("Bordes negros difusos cuando la vista gira rapido por la bici (no por la cabeza), para bajar el mareo. " +
                 "Tambien se cierran al doblar una esquina: usar igual en todas las condiciones y reportarlo.")]
        public bool vinetaActiva = true;
        [Tooltip("Velocidad de giro de la vista a la que los bordes empiezan a cerrarse (grados/s).")]
        [Min(0f)] public float vinetaInicioDegS = 15f;
        [Tooltip("Velocidad de giro a la que los bordes llegan a su maximo (grados/s).")]
        [Min(1f)] public float vinetaMaximoDegS = 60f;
        [Tooltip("Cuanto se achica el campo visual libre en el maximo (%). Plan: 15-20 % (mas tapa la periferia).")]
        [Range(0f, 50f)] public float vinetaReduccionMaxPct = 20f;
    }

    [Serializable]
    public class Trafico
    {
        [Tooltip("Matriz origen-destino por defecto (JSON). La reemplaza el archivo del participante (F3b).")]
        public TextAsset matrizOD;
        [Tooltip("Opcional: archivo JSON de la matriz en disco (ruta absoluta o relativa a la carpeta Config). Tiene prioridad sobre el de arriba.")]
        public string archivoMatriz = "";
        [Tooltip("Tiempo de trafico simulado antes de empezar (s), para que la calle no arranque vacia.")]
        [Min(0f)] public float precalentamientoS = 180f;
        [Tooltip("Maximo de buses circulando a la vez.")]
        [Min(0)] public int maxBuses = 2;
        [Tooltip("Mezcla de vehiculos de las entradas: modelo y peso relativo.")]
        public List<VehicleOption> mezcla = new List<VehicleOption>();
        [Tooltip("Perfil de los conductores (velocidad, separacion, brecha, paciencia...). Una entrada puede tener uno propio.")]
        public DriverProfile perfilConductores;
        [Tooltip("Free: los autos adelantan al ciclista. Disabled: no adelantan.")]
        public TrafficManager.AmbientOvertakingMode adelantamiento = TrafficManager.AmbientOvertakingMode.Free;
        [Tooltip("Distancia lateral al adelantar: mediana (m). Beck et al. (2019): 1.73 m.")]
        [Min(0.1f)] public float distanciaAdelantamientoMedianaM = 1.73f;
        [Tooltip("Distancia lateral al adelantar: rango intercuartil (m). Beck et al. (2019): 1.37-2.24 m.")]
        public Vector2 distanciaAdelantamientoIqrM = new Vector2(1.37f, 2.24f);
        [Tooltip("No adelanta si un auto de frente llega antes de esto (s).")]
        [Min(0f)] public float margenTraficoFrenteS = 5f;
        [Tooltip("Un auto que gira cede al ciclista (participante o NPC) si este llega al cruce antes de esto (s).")]
        [Min(0f)] public float cedenAlCiclistaS = 4f;
        [Tooltip("Demora de arranque de cada auto al ponerse verde.")]
        public bool demoraArranque = false;
        [Tooltip("Demora de arranque media (s).")]
        [Min(0f)] public float demoraArranqueMediaS = 1f;
    }

    [Serializable]
    public class Estacionados
    {
        [Tooltip("All: todos los grupos. None: ninguno. List: los de 'grupos'. Fraction: cada grupo con probabilidad 'fraccion'.")]
        public ParkedCarsController.Mode modo = ParkedCarsController.Mode.All;
        [Tooltip("Solo modo List: ids separados por coma (p. ej. PG_02,PG_05).")]
        public string grupos = "";
        [Tooltip("Solo modo Fraction: probabilidad de que aparezca cada grupo (0 a 1).")]
        [Range(0f, 1f)] public float fraccion = 0.5f;
        [Tooltip("List y Fraction deciden solo los grupos de la ruta de berma; los demas aparecen siempre.")]
        public bool soloRutaBerma = true;
    }

    [Serializable]
    public class Semaforos
    {
        [Tooltip("Verde del eje Norte-Sur (s). Vale para todas las intersecciones, salvo las que marcan 'usar tiempos propios'.")]
        [Min(1f)] public float verdeNorteSurS = 25f;
        [Tooltip("Verde del eje Este-Oeste (s).")]
        [Min(1f)] public float verdeEsteOesteS = 25f;
        [Tooltip("Amarillo (s).")]
        [Min(0f)] public float amarilloS = 3f;
        [Tooltip("Todo rojo entre fases (s).")]
        [Min(0f)] public float todoRojoS = 2f;
        [Tooltip("Ultimos segundos del verde vehicular paralelo en que la luz peatonal parpadea (s).")]
        [Min(0f)] public float peatonalIntermitenteS = 5f;
    }

    [Serializable]
    public class Peatones
    {
        [Tooltip("Peatones por cada 100 m de vereda.")]
        [Min(0f)] public float porCada100m = 8f;
        [Tooltip("Probabilidad de aceptar un destino que obliga a cruzar la calle (%).")]
        [Range(0f, 100f)] public float probabilidadCruzarPct = 35f;
    }

    [Serializable]
    public class CiclistasNpc
    {
        [Tooltip("Ciclistas NPC por cada 100 m de la ciclovia exterior.")]
        [Min(0f)] public float porCada100m = 2f;
    }

    [Serializable]
    public class Sonido
    {
        [Tooltip("Volumen del ambiente de ciudad (%).")]
        [Range(0f, 100f)] public float ambientePct = 35f;
        [Tooltip("Volumen de los autos (%).")]
        [Range(0f, 100f)] public float autosPct = 100f;
        [Tooltip("Volumen de los buses (%).")]
        [Range(0f, 100f)] public float busesPct = 100f;
        [Tooltip("Vehiculos que suenan a la vez (los mas cercanos).")]
        [Range(1, 32)] public int vehiculosQueSuenan = 10;
        [Tooltip("Distancia maxima a la que se oye un vehiculo (m).")]
        [Min(5f)] public float distanciaMaxOirM = 60f;
        [Tooltip("Intensidad del efecto Doppler (0 = sin efecto, 1 = fisico).")]
        [Range(0f, 2f)] public float doppler = 1f;
    }

    [Serializable]
    public class Choques
    {
        [Tooltip("Permite reiniciar al ciclista con una tecla (pruebas).")]
        public bool reinicioManual = true;
        [Tooltip("Tecla del reinicio manual.")]
        public Key teclaReinicio = Key.R;
        [Tooltip("Fundido a negro despues de un choque (s).")]
        [Min(0f)] public float fundidoSalidaS = 0.4f;
        [Tooltip("Tiempo en negro mientras se reubica al ciclista (s).")]
        [Min(0f)] public float enNegroS = 1.5f;
        [Tooltip("Fundido de vuelta (s).")]
        [Min(0f)] public float fundidoEntradaS = 0.6f;
        [Tooltip("Punto de partida y de reaparicion: metros desde el inicio del tramo de partida (CyclistNetwork.startLaneName).")]
        [Min(0f)] public float puntoPartidaM = 166f;
    }

    [Serializable]
    public class Metricas
    {
        [Tooltip("Una detencion cuenta como espera en una linea de detencion si es a menos de esto antes de la linea (m).")]
        [Min(1f)] public float zonaEsperaM = 30f;
        [Tooltip("Bajo esta velocidad el ciclista se considera detenido (m/s).")]
        [Min(0.05f)] public float velocidadDetenidoMps = 0.3f;
        [Tooltip("Desplazamiento lateral a partir del cual el ciclista esta fuera de la red (m).")]
        [Min(1f)] public float fueraDeRutaM = 6f;
        [Tooltip("Adelantamientos: se siguen los autos a menos de esto del ciclista (m).")]
        [Min(5f)] public float radioAdelantamientoM = 25f;
        [Tooltip("Adelantamientos: un auto cuenta como que pasa al lado si esta a menos de esto de lado (m).")]
        [Min(1f)] public float limiteLateralAdelantamientoM = 5f;
    }

    public Sesion sesion = new Sesion();
    public Bicicleta bicicleta = new Bicicleta();
    public Comodidad comodidad = new Comodidad();
    public Trafico trafico = new Trafico();
    public Estacionados estacionados = new Estacionados();
    public Semaforos semaforos = new Semaforos();
    public Peatones peatones = new Peatones();
    public CiclistasNpc ciclistasNpc = new CiclistasNpc();
    public Sonido sonido = new Sonido();
    public Choques choques = new Choques();
    public Metricas metricas = new Metricas();
}
