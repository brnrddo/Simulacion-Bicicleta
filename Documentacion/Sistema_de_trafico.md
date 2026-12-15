# Sistema de tráfico del simulador de ciclismo urbano en VR

**Documento técnico para el paper.** Describe el modelo, la matemática, los parámetros, las decisiones de diseño, la validación y las referencias del tráfico vehicular, los semáforos y la red del ciclista.

- **Proyecto:** `C:\Lab\Simulacion` (Unity), laboratorio de Ingeniería en Transporte, Universidad de Chile.
- **Responsable del estudio:** Bernardo.
- **Plan de implementación:** `PLAN_TRAFICO.md` (fases 0 y T2–T6). Desde el 2026-11-12, lo pendiente (la medición de agentes, T7) está en `PLAN_DATOS_Y_SINCRONIZACION.md`, junto con la sincronización. La integración con el experimento (antes T8) se replanificará. Desde el 2026-11-13, el experimento de elección de ruta (C2 → C3) está en `PLAN_EXPERIMENTO_RUTAS.md` (fases E0–E7).
- **Estado:** fases 0, T2, T3, T4 y T6 terminadas (T5 se dejó para después, por decisión de Bernardo). El 2026-10-13 se corrigieron los problemas vistos en el visor (sección 20). Falta repetir la prueba en el visor. El 2026-11-25 se terminó E1: se quitaron dos calles y la red quedó con los nodos C1–C4 ([4.1](#41-topología)). Ver la [sección 16](#16-estado-pendientes-y-limitaciones).
- **Convención:** este documento se actualiza en cada paso de implementación. Los valores marcados con **[VERIFICAR]** deben confirmarse antes de publicarse.

---

## Índice

1. [Propósito y contexto](#1-propósito-y-contexto)
2. [Plataforma técnica](#2-plataforma-técnica)
3. [Arquitectura general](#3-arquitectura-general)
4. [Red vial de la escena](#4-red-vial-de-la-escena)
5. [Modelo de seguimiento vehicular (IDM)](#5-modelo-de-seguimiento-vehicular-idm)
6. [Generación de demanda y nivel de tráfico](#6-generación-de-demanda-y-nivel-de-tráfico)
7. [Ruteo](#7-ruteo)
8. [Reproducibilidad](#8-reproducibilidad)
9. [Interacción auto–ciclista en el carril](#9-interacción-autociclista-en-el-carril)
10. [Semáforos](#10-semáforos)
11. [Intersecciones: giros y derecho de paso](#11-intersecciones-giros-y-derecho-de-paso)
12. [Red de caminos del ciclista](#12-red-de-caminos-del-ciclista)
13. [Adelantamiento al ciclista (T4)](#13-adelantamiento-al-ciclista-t4)
14. [Peatones y pasos peatonales (T6)](#14-peatones-y-pasos-peatonales-t6)
15. [Registro de datos](#15-registro-de-datos)
16. [Estado, pendientes y limitaciones](#16-estado-pendientes-y-limitaciones)
17. [Validación](#17-validación)
18. [Decisiones del equipo](#18-decisiones-del-equipo)
19. [Inventario de archivos](#19-inventario-de-archivos)
20. [Historial de cambios](#20-historial-de-cambios)
21. [Referencias](#21-referencias)

---

## 1. Propósito y contexto

El simulador es un entorno de ciclismo urbano en realidad virtual para investigar psicología del transporte. El participante pedalea una bicicleta real montada en un rodillo; la velocidad de la rueda (sensor Hall) y el ángulo del manubrio (potenciómetro) se leen por serial desde un Arduino Uno.

**Variables manipuladas:** densidad de tráfico, distancia lateral de adelantamiento de los autos y cercanía de los peatones.

**Variables dependientes:** conducta (velocidad, desplazamiento lateral, frenado, respeto del rojo), choques y near-misses, y estrés (ratings y, opcionalmente, fisiología).

El tráfico debe ser:

- **Realista.** Seguimiento vehicular, semáforos, giros y derecho de paso calibrables con literatura.
- **Reproducible.** Con la misma semilla y la misma conducta del ciclista, el tráfico es el mismo.
- **Medible.** Cada interacción relevante con el ciclista queda registrada.
- **Controlable por condición.** El nivel de tráfico se cambia con un solo parámetro.

---

## 2. Plataforma técnica

| Elemento | Valor |
|---|---|
| Motor | Unity 6000.3.11f1 |
| Pipeline de render | **Built-in Render Pipeline**. El plan original decía URP; se verificó que el proyecto no tiene URP asignado ni el paquete instalado |
| VR | Meta Quest 3 en modo PC VR (Quest Link / Air Link), Meta XR Core SDK + OpenXR |
| Paso fijo de simulación | Δt = 0.0111 s (90 Hz). Toda la simulación corre en `FixedUpdate` |
| Splines | `com.unity.splines` 2.8.4 |
| Navegación peatonal | `com.unity.ai.navigation` 2.0.15 (NavMesh) |
| Avatares | Microsoft Rocketbox (licencia MIT), subconjunto de 16 avatares adultos ([14.1](#141-avatares)) |
| Input | Input System nuevo |
| Tests | Unity Test Framework 1.6.0, modo EditMode |
| Código | Ensamblado `SimBici` (`Assets/scripts`), `SimBici.Editor` (herramientas de editor) y `SimBici.Tests.EditMode` (`Assets/Tests/EditMode`) |
| Restricciones del entorno | Burst desactivado (Smart App Control bloquea sus DLL). No se usa Burst ni Jobs |

**Capas (layers):** 6 `Ground`, 7 `player`, 8 `Vehicle` (BoxCollider no trigger + Rigidbody kinemático), 9 `Pedestrian`, 10 `StaticObstacle`, 11 `Cyclist` (ciclistas NPC, desde E6; el `CollisionDetector` del participante la cuenta), 12 `Sidewalk` (suelo de las veredas y rebajes, desde E5; la bici sigue `Ground` + `Sidewalk`). `Vehicle × Vehicle` no colisiona: la separación entre autos la garantiza el modelo, no la física.

---

## 3. Arquitectura general

El tráfico es una **micro-simulación en una red de carriles** (grafo dirigido de splines). La posición de cada auto es un escalar *S* a lo largo de su carril (un carril es un spline dibujado en el sentido de circulación). La física de Unity no mueve a los autos: sus poses se fijan desde la simulación con Rigidbody kinemático.

### 3.1 Paso sincronizado

`TrafficManager` ejecuta **un único paso sincronizado** por `FixedUpdate` (orden de ejecución 20, después de la bicicleta):

0. Avanzar los semáforos (`IntersectionController.Tick`). Hasta el 2026-11-25 también avanzaba el regulador de salida (`RingExitController`), que se quitó con la calle x = 60 ([6.4](#64-regulación-de-la-salida-quitada)).
1. Proyectar al ciclista sobre los carriles.
2. Generar autos (spawners).
3. Ordenar los autos de cada carril por *S* (ordenamiento por inserción; las listas casi siempre ya están ordenadas, así que es O(n)).
4. **Fase 1:** todos los autos calculan su aceleración IDM con el estado actual, sin mover a nadie.
5. **Fase 2:** todos integran (integración balística) y resuelven los cambios de carril.
6. Eliminar los autos que salen de la red (vuelven a un *pool* por prefab).
7. Aplicar las poses visuales (`Rigidbody.MovePosition` / `MoveRotation`).

Separar el cálculo de aceleraciones (fase 1) de la integración (fase 2) es la forma correcta de integrar un modelo de seguimiento: ningún auto reacciona a un estado que ya avanzó en el mismo paso.

### 3.2 Componentes principales

| Componente | Rol |
|---|---|
| `TrafficLane` | Carril: spline, límite de velocidad, ancho, conexiones `nextLanes` con pesos. En conectores: movimiento (recto/derecha/izquierda) y puntos de conflicto |
| `TrafficVehicle` | Estado de un auto: carril, *S*, velocidad, aceleración, parámetros IDM, ruta, estado de derecho de paso |
| `TrafficSpawner` | Llegadas de autos en el inicio de un carril de entrada |
| `TrafficManager` | Motor: paso sincronizado, líder, semáforos, derecho de paso, precalentamiento |
| `IntersectionController` | Ciclo semafórico de una intersección |
| `StopLine` | Línea de detención (semáforo, PARE o CEDA EL PASO) y eventos del ciclista en la línea |
| `IntersectionLaneBuilder` | Generador de los carriles, conectores y conflictos de una intersección |
| `CyclistNetwork` / `CyclistPath` / `RiderRoute` | Red de caminos del ciclista y seguimiento del ciclista sobre ella |
| `OdNode` | Nodo origen o destino (C1–C4): carril por el que los autos entran o salen de la red |
| `ExperimentLogger` / `EventBus` | Registro de datos |

---

## 4. Red vial de la escena

**Escena de trabajo:** `Assets/EscenasLab/test.unity`.

### 4.1 Topología

- **Circuito (anillo):** dos rectas E–O (z ≈ ±50, de x = −121 a 121) unidas por dos curvas que llegan a x ≈ ±177.
  - **Anillo exterior:** circula en sentido antihorario visto desde arriba: hacia el este por la recta sur y hacia el oeste por la recta norte. Carriles `Lane_Main_*`.
  - **Anillo interior:** sentido horario. Carriles `Lane_Main2_*`.
- **Calles transversales de sentido único:**
  - x = 4: hacia el norte. Desde el 2026-11-25 (E1) **no cruza el circuito**: llega al anillo desde el sur (`Lane_North_01`) y sale del anillo hacia el norte (`Lane_North_03`).
  - x = −60: hacia el sur (`Lane_South_01..03`). Entrada a la red desde el norte y salida hacia el sur.
  - ~~x = 60, al sur del circuito: calle de salida regulada (`Lane_Extra`)~~. **Quitada en E1.**

**Nodos origen–destino (`OdNode`, objeto `Nodos_OD`, desde E1).** Son los únicos puntos por donde los autos entran o salen de la red:

| Nodo | Dónde | Tipo | Carril |
|---|---|---|---|
| C1 | Extremo sur de x = −60 | Salida | `Lane_South_03` |
| C2 | Extremo sur de x = 4 | Entrada | `Lane_North_01` |
| C3 | Extremo norte de x = 4 | Salida | `Lane_North_03` |
| C4 | Extremo norte de x = −60 | Entrada | `Lane_South_01` |

**Cambios al mapa (E1, `SimBici > Remove Streets`, `StreetRemoverEditor.cs`).** Para el experimento de elección de ruta (C2 → C3 tiene dos caminos de largo parecido, por la curva este o por la oeste):

- **Calle x = 60:** se quitaron la calzada, sus 2 esquinas de asfalto, sus 4 veredas, 6 árboles, 3 faroles y 28 marcas transversales que cruzaban el anillo. Queda el pasto del terreno. La solera exterior de la recta sur se cerró con un tramo de vereda nuevo de 17.5 m.
- **Tramo de x = 4 dentro del circuito:** la calzada se recortó en el eje de las rectas del anillo (z = ±49.76), como la antigua T de x = 60. Su malla era la misma de la calle x = −60, así que se guardó una copia recortada (`Assets/AssetsLab/Generated/E1_Calle_RicardoLyon.asset`). Se quitaron las 4 esquinas interiores. Primero se dejó un paseo (las dos veredas laterales con pasto entre ellas); el mismo día, a pedido de Bernardo (sin pasto ni calzada entre C2 y C3), el tramo se **rellenó con tres edificios** copiados de la ciudad: `Block_E1_x4_S` (copia de `Block_14`, café, 7 m), `Block_E1_x4_C` (de `Block_19`, beige, 17.5 m) y `Block_E1_x4_N` (de `Block_15`, blanco, 17.5 m), escalados entre 0.99 y 1.14 a la manzana (x de −7.9 a 15.0). Se apagaron las dos veredas laterales y 3 postes de farol que quedaban dentro. Las soleras interiores de las dos rectas se cerraron con tramos de vereda de 18 m, 1 cm más altos que los vecinos (como las esquinas originales) para que no parpadeen donde se superponen.
- **Red:** se borraron `Lane_Extra`, `Cruce_SE` (con `RingExitController`) y `Lane_North_02`. Los carriles del anillo que pasaban por `Cruce_SE` se unieron directo (`Lane_Main_01` → `Lane_Main_02` y `Lane_Main2_02` → `Lane_Main2_04`). I_SC e I_NC quedaron en T, y se apagó el PARE del acceso sur de I_NC.
- **Nada de la geometría se borró:** quedó apagado con el sufijo ` (E1 off)` (58 objetos). Respaldos: `test_backup_2026-11-25_preE1.unity` y, antes de los edificios, `test_backup_2026-11-25_preEdificios.unity`.

### 4.2 Intersecciones

| Nombre (prefijo) | Centro (x, z) | Control | Accesos con llegada |
|---|---|---|---|
| `Interseccion_NO` (I_NO) | (−60, 50) | Semáforo | N, E, O (el brazo S es solo de salida) |
| `Interseccion_SO` (I_SO) | (−60, −50) | Semáforo | N, E, O |
| `Cruce_S_Centro` (I_SC) | (4, −50) | En T desde E1. Prioridad del circuito; **PARE** en el acceso S (C2) | O, E, S |
| `Cruce_N_Centro` (I_NC) | (4, 50) | En T desde E1. Prioridad del circuito (el brazo N, C3, es solo de salida) | O, E |
| ~~`Cruce_SE` (I_SE)~~ | (60, −50) | Quitada en E1 | — |

*Acceso* = brazo por el que **llegan** los autos (Norte = vienen desde el norte).

### 4.3 Perfil transversal del circuito

La calzada pintada del circuito mide 12 m. Se adoptó este perfil:

| Franja | Ancho |
|---|---|
| Ciclovía | 2.4 m |
| Carril de autos | 3.6 m |
| Carril de autos (sentido contrario) | 3.6 m |
| Ciclovía | 2.4 m |

- **Eje de cada carril de autos:** a **4.2 m** de su solera derecha (2.4 + 1.8).
- **Camino del ciclista en la ciclovía:** a **1.2 m** de la solera (centro de la ciclovía).

**Desde el 2026-11-04 (A2).** Las pistas de autos no se movieron. Bernardo descartó una ciclovía bidireccional, porque entre la línea de borde y la de separación quedan 2.0 m pintados y la norma pide 2.2–2.4 m. El resultado:

| Franja (de exterior a interior) | Ancho | Marcas |
|---|---|---|
| Ciclovía exterior, un sentido (el de los carriles `Lane_Main_*`) | 2.4 m | Línea de separación **continua** con tachones amarillos y negros de 45 × 22 × 8 cm cada 1.5 m (desde el 2026-11-09; antes 35 × 15 × 5 cm cada 2.5 m) [VERIFICAR]. El manual MINVU (sección 5.4) no fija medidas: dependen del tipo de tachón y remite al capítulo 7 del Manual de Señalización de Tránsito. Pictograma de bicicleta con flecha |
| Carril de autos | 3.6 m | — |
| Carril de autos (sentido contrario) | 3.6 m | — |
| **Berma** interior (antes, la otra ciclovía) | 2.4 m | Línea de borde continua, sin pictogramas |

- **Ciclista en sentido interior** (`Lane_Main2_*`): va junto a la solera de la berma, a 0.75 m, como en las calles sin ciclovía ([12.1](#121-generación-simbici--generate-cyclist-network)).
- **Herramienta:** `SimBici > Build Ring Bike Lane` (`RingBikeLaneEditor.cs`).
  - Clasifica los segmentos pintados por su distancia al eje de la calzada: ±3.75 m son las separaciones y ±4.75 m los pictogramas.
  - Los une en líneas continuas y las corta dentro de las intersecciones y sobre los pasos peatonales. Las segmentadas originales los atravesaban.
  - Apaga los pictogramas interiores y los segmentos de carril que pasaban sobre los pasos (56), y regenera la red del ciclista.
  - No borra nada: lo apagado queda con el sufijo `(A2 off)` y se restaura al volver a ejecutarla.

### 4.4 Ambientación de Santiago (A2)

Se hizo a partir de las fotos de referencia de `Documentacion/A2_referencias/referencias_Santiago.html` (Wikimedia Commons, con licencia y autor por foto), que Bernardo aprobó el 2026-11-04. **No se cambió la geometría** de calles, veredas ni edificios.

**Herramienta.** `SimBici > Decorate City` (`CityDecorator.cs`).
- Todo es procedural, con semilla `CreateRng(20261104, 5000)`, y se rehace o se quita entero con `SimBici > Decorate City (quitar)`.
- Las texturas (PARE, placas, señal de parada, panel, baldosa) se generan en el Editor, sin descargas.
- Las mallas usan color por vértice (`Decor_VertexColor.mat`, sombreador `SimBici/VehicleVertexColor` con alfa 0) y se agrupan en celdas de 80 m, estáticas.
- Al final rehace `Build Pedestrian Setup`, que conserva la densidad.

| Elemento | Detalle | Cantidad |
|---|---|---|
| Señal **PARE** | Octógono rojo con «PARE» en vez del sprite «STOP» del pack de la ciudad, con la misma medida (0.9 m) | 3 |
| **Placas de calle** | Negras con letras blancas y recuadro de flecha (doble en las avenidas; simple, en el sentido de tránsito, en las calles de un sentido), doble faz, 1.0 × 0.22 m, en un poste de 2.95 m. Dos esquinas opuestas por intersección | 20 placas en 10 postes |
| **Paraderos** | Refugio gris de 4.0 × 1.4 m con faja roja, banca, dos paneles con una ilustración genérica sin marcas, señal de parada oscura («PARADA», código y recorridos ficticios) 3 m antes. **El bus no se detiene** | 4 (dos en la berma interior, dos en el borde exterior) |
| **Vereda de baldosa** | Baldosa microvibrada gris de 40 × 40 cm con 4 × 4 pastillas. Se proyecta en coordenadas de mundo (`SimBici/WorldTile`) porque las UV de las veredas del pack tienen otra escala en cada eje | 49 veredas |
| **Árboles** | Se mantienen los 80 actuales, con un cuadrado de tierra de 1 m al pie, alineado con la calle (solo visual). Desde el 2026-11-09; antes llevaban tronco encalado y alcorque con borde, que el tronco atravesaba | 78 (los que están en la vereda) |
| **Grifos** | Amarillos, a 0.45 m de la solera, de 6 a 12 m después del inicio de una cuadra (60 % de las cuadras) | 11 |
| **Basureros** | Verde oscuro, en poste, a 0.55 m de la solera, cada 50–65 m | 32 |
| **Cordillera y bruma** | Anillo de cerros a 560–790 m (dentro del plano lejano de 1000 m desde cualquier punto de la ciudad). Al oriente, cumbres de hasta ~165 m, unos 7–10° sobre el horizonte, como los Andes vistos desde Providencia, con nieve. Al poniente, cerros bajos. Bruma exponencial de densidad 0.0005 [VERIFICAR en el visor] | 1 |

**Reglas de colocación:**
- en la vereda (altura > 0.15 m, sin rebajes);
- a más de 2.5 m de los pasos peatonales (0.5 m las placas);
- sin chocar con árboles, faroles ni postes, ni con lo ya colocado;
- con **paso libre de 1.8 m** para peatones detrás de grifos, basureros y paraderos.

**Colisión (desde el 2026-11-09).** Paraderos, señales de parada, postes de placas, grifos y basureros tienen un `BoxCollider` en la capa `StaticObstacle` (grupo `Colisiones`, 61 piezas): la bici los detecta como choque, igual que faroles, árboles y edificios. Los postes de semáforo tienen un `CapsuleCollider` en la misma capa ([10.4](#104-implementación-visual)).

**Solera amarilla: quitada (2026-11-09).** Se probó pintar la solera en la berma, en las esquinas y en los paraderos, y Bernardo prefirió sin. La solera de estas veredas es una cara inclinada (submalla `Border`) que los rayos verticales no detectan; la última versión copiaba esos triángulos en amarillo.

**NavMesh.** Lo que va sobre la vereda (grupo `Veredas`) tiene un `NavMeshModifier` no caminable. La tierra de los árboles (grupo `Arboles`) **no** lo tiene: es solo visual, y los árboles tampoco eran obstáculo antes. Con alcorques no caminables (primera versión), los peatones se congestionaban (ver [17.2](#172-pruebas-de-simulación)).

**Nombres de calles [VERIFICAR] con Bernardo.** Son ficticios, tomados de Providencia:

| Calle | Nombre |
|---|---|
| Recta norte del anillo | AV. ANDRÉS BELLO |
| Recta sur del anillo | AV. PROVIDENCIA |
| x = −60 | PEDRO DE VALDIVIA |
| x = 4 | RICARDO LYON |
| x = 60 | LOS LEONES (calle quitada en E1; sus placas ya no se colocan) |

**Fuera de alcance, por decisión de Bernardo:** quioscos, cables aéreos y cambio del modelo de los árboles.

Los carriles del circuito, dibujados a mano, estaban entre 4.0 y 4.6 m de la solera. Se alinearon con la herramienta `SimBici > Align Lanes To Curb`:

1. A lo largo de cada carril, cada 2 m, se mide con rayos verticales la distancia a la solera derecha. Un punto está sobre la calzada si un rayo hacia abajo golpea un collider de la capa `Ground` que no es el terreno.
2. Se desplaza cada punto lateralmente hasta la distancia objetivo y se reconstruye el spline con tangentes suavizadas.
3. Se filtran los valores con una mediana móvil de 5 muestras y se interpolan los huecos.

Las calles transversales conservan la distancia que tienen en sus tramos rectos; solo se corrigen sus curvas.

**Suavizado (`SimBici > Smooth Lanes`, 2026-10-13).** La medición anterior es escalonada: se mide cada 2 m en pasos de 5 cm, y cada muestra quedaba como un nudo del spline. El rumbo de los carriles del anillo oscilaba 26–34 veces por carril, con curvaturas locales de hasta 4.8°/m. Como el auto se orienta con la tangente del carril, se veía serpentear en su propio carril.

Ahora cada carril se suaviza en planta:

1. Se muestrea cada 0.5 m y se calcula el rumbo θ(*s*) de cada segmento.
2. Se filtra θ con un núcleo gaussiano, con σ = 4 m y reflexión par en los extremos. Suavizar el rumbo, y no la posición, conserva el giro total y el radio de las curvas, y crea transiciones de curvatura suaves (tipo clotoide).
3. Cerca de cada extremo se corrige el rumbo hacia el original con una rampa de 3 m, para empalmar sin quiebre con los conectores.
4. Se reintegran las posiciones desde el inicio y el error de cierre se reparte linealmente, así el final coincide con el original.
5. Se reconstruye el spline con nudos cada 3 m.

Lo mismo se aplica a la red del ciclista, en su generador.

**Resultado:** 0–1 cambios de signo de curvatura por carril (antes 26–34) y curvatura máxima de 1.1–1.4°/m. El desplazamiento máximo es de 0.15 m y los extremos quedan exactos. En Play, la orientación de los autos cambió de signo 22 veces en 9.2 km recorridos, casi siempre en los empalmes con las intersecciones.

**Resultado:** la distancia lateral entre el extremo del manubrio y el costado de un auto que circula por el centro de su carril quedó en **1.76–1.82 m en todo el anillo**. Antes iba de 0.98 a 2.09 m.

**Medición posterior** (`SimBici > Analyze Lane Room`, rayos cada 0.05 m): la calzada mide **12.55 m**. Los ejes de los dos carriles de autos quedan a **4.16 m** entre sí y a 8.35 m de la solera izquierda. Es decir, el perfil efectivo tiene ~0.55 m más entre los carriles que el perfil nominal de 12 m.

---

## 5. Modelo de seguimiento vehicular (IDM)

Cada auto sigue al obstáculo más cercano adelante en su ruta (otro auto, el ciclista, una línea de detención o un punto de conflicto) con el **Intelligent Driver Model** (Treiber, Hennecke y Helbing, 2000):

$$
a_{IDM} = a\left[1 - \left(\frac{v}{v_0}\right)^{\delta} - \left(\frac{s^*(v,\Delta v)}{s}\right)^2\right]
$$

$$
s^*(v,\Delta v) = s_0 + \max\left(0,\; vT + \frac{v\,\Delta v}{2\sqrt{ab}}\right)
$$

| Símbolo | Significado |
|---|---|
| *v* | velocidad propia |
| *v₀* | velocidad deseada |
| *s* | distancia libre (gap) al obstáculo |
| Δ*v* = *v* − *v_líder* | velocidad de acercamiento |
| *T* | tiempo de separación |
| *s₀* | distancia mínima detenido |
| *a* | aceleración máxima |
| *b* | desaceleración cómoda |
| δ | exponente |

- **Sin obstáculo** (*s* = ∞), el término de interacción es 0.
- **Tope físico de frenado:** la aceleración se acota a −9 m/s² (`MaxBrakeMps2`).
- **Velocidad deseada:** *v₀* = límite del carril × factor del conductor. El límite por defecto de las calles es 50 km/h; el de los conectores se calcula ([11.2](#112-velocidad-en-curva)).

### 5.1 Integración balística

Se usa la integración balística recomendada para el IDM con pasos finitos (Treiber y Kanagaraj, 2015):

$$
v_{t+\Delta t} = v_t + a\,\Delta t,\qquad
\Delta x = v_t\,\Delta t + \tfrac{1}{2}a\,\Delta t^2
$$

Si *v*ₜ₊Δₜ < 0, el auto se detiene dentro del paso: Δ*x* = −*v*ₜ²/(2*a*) y *v* = 0. Nunca hay velocidad negativa.

### 5.2 Heterogeneidad de conductores (`DriverProfile`)

Cada auto sortea sus parámetros al aparecer, de normales truncadas (recortadas al rango) y con la semilla del experimento.

| Parámetro | Media | DE | Rango | Nota |
|---|---|---|---|---|
| Factor de velocidad deseada | 1.00 | 0.08 | 0.8–1.2 | *v₀* = límite × factor |
| *T* (s) | 1.0 | 0.2 | 0.7–1.6 | Tráfico urbano (Treiber y Kesting 2013). Hasta el 2026-11-25: 1.3 (0.8–2.0). Ver la calibración abajo |
| *s₀* (m) | 2.0 | 0.3 | 1.2–3.0 | Ídem |
| *a* (m/s²) | 1.5 | 0.2 | 0.9–2.2 | Ídem |
| *b* (m/s²) | 2.0 | 0.3 | 1.3–3.0 | Ídem |
| δ | 4 | — | — | Treiber et al. (2000) |
| Brecha crítica (s) | 4.5 | 0.6 | 3.0–7.0 | [11.5](#115-aceptación-de-brecha) |
| Brecha extra desde PARE/CEDA (s) | +2.0 | — | — | [11.5](#115-aceptación-de-brecha) |

**Calibración de la salida de cola (2026-11-25).** Con *T* = 1.3 s el IDM descarga una cola detenida cada ~2.25 s (1 600 veh/h); con *T* = 1.0 s y *a* = 1.5 m/s², cada ~1.95 s (~1 850 veh/h), cerca de los 1 900 veh/h por carril de flujo de saturación base del *Highway Capacity Manual* **[VERIFICAR edición]**. Medido en la escena: 1.6–2.3 s entre autos en un verde sin giros que cedan a peatones.

Normal estándar por Box–Muller con `System.Random`: *z* = √(−2 ln *u*₁) · cos(2π*u*₂), con *u*₁ ∈ (0, 1].

**Vehículos:** hasta el 2026-11-04 había un solo modelo (`CarTest`, 4.34 × 1.85 m). Desde esa fecha hay seis modelos ([5.3](#53-vehículos-y-mezcla-del-tráfico)).

**Bus (`DriverProfile_Bus`, [VERIFICAR] con observación):**

| Parámetro | Valor |
|---|---|
| Factor de velocidad deseada | 0.85 (0.70–1.00) |
| *T* | 1.6 s |
| *s₀* | 2.5 m |
| *a* | 1.0 m/s² |
| *b* | 1.5 m/s² |
| Brecha crítica | 5.5 s |

### 5.3 Vehículos y mezcla del tráfico

**Modelos (2026-11-04).** Los modelos son *low poly* gratuitos, de proporciones realistas:

| Prefab | Modelo | Largo × ancho × alto (m) | Peso en la mezcla | Color |
|---|---|---|---|---|
| `Veh_Sedan` | Quaternius NormalCar1 | 4.22 × 1.81 × 1.18 | 30 | Sorteado |
| `Veh_Hatchback` | Quaternius NormalCar2 | 3.31 × 1.64 × 1.15 | 26 | Sorteado |
| `Veh_SUV` | Quaternius SUV | 4.21 × 2.11 × 1.53 | 20 | Sorteado |
| `Veh_Taxi` | Quaternius Taxi | 4.22 × 1.81 × 1.31 | 8 | Negro con techo amarillo, como en Santiago |
| `Veh_Coupe` | Quaternius SportsCar2 | 3.93 × 1.87 × 1.20 | 5 | Sorteado |
| `Veh_BusRed` | «Montreal Bus» de Nick Ladd | 12.00 × 2.55 × 3.20 | 6 (3 hasta el 2026-11-09); **máximo 2 a la vez** | Rojo con faldón blanco |

- **Licencias:** los autos de Quaternius son CC0. El bus es **CC BY 3.0**, con atribución obligatoria ([21](#21-referencias)).
- **Bus:** se repintó con la combinación rojo y blanco de Red Movilidad, sin logos, y se le quitó la flecha de la librea original. **[VERIFICAR]** la librea.
- **Fuera de la mezcla:** el auto deportivo de prueba (`CarTest`).

**Armado de los prefabs (`SimBici > Build Vehicle Prefabs`).**

1. **Orientación:** el modelo se gira con su eje principal en planta (análisis de componentes principales de los vértices) y el frente hacia +Z. El frente se reconoce por los focos; en el bus se verificó con una captura lateral.
   **Nivelación (desde el 2026-11-09):** se ajusta un plano al punto más bajo de cada cuadrante (las cuatro ruedas) y se gira el modelo para dejarlo horizontal, si la inclinación está entre 0.2 y 8°. El bus venía inclinado 2.35°: se veía torcido y con ruedas en el aire. Ahora sus ruedas quedan a menos de 2 cm del suelo. Los autos no necesitaron corrección.
2. **Escala:** solo el bus se escala, a 12 × 2.55 × 3.2 m.
3. **Posición:** el modelo se centra en planta y se apoya en el suelo.
4. **Taxi:** su material amarillo se divide por altura, de modo que lo que está sobre 0.98 m queda amarillo (techo) y lo de abajo negro.
5. **Malla:** todas las piezas se fusionan en **una sola malla con color por vértice**. El canal alfa marca la carrocería, y el sombreador `SimBici/VehicleVertexColor` le aplica un `_BodyColor` por instancia. Resultado: un draw call por vehículo y GPU instancing entre los del mismo modelo. Los lotes de dibujo bajaron de 576 a ~165 con ~55 vehículos. Las ruedas ya no giran.
6. **Raíz:** Rigidbody kinemático, BoxCollider ajustado a los límites, capa `Vehicle` y `LODGroup` (se oculta bajo el 1 % de pantalla).
7. **`TrafficVehicle`:** largo, ancho y distancia entre ejes **medidos del modelo**, y el tipo de modelo, que se usa para el registro.

**Colores:** la carrocería se pinta al aparecer con un generador propio (offset 4000), así no altera las demás secuencias. **[VERIFICAR]** las proporciones de la paleta.

| Color | Proporción |
|---|---|
| Blanco | 26 % |
| Gris plata | 24 % |
| Negro | 16 % |
| Gris oscuro | 12 % |
| Rojo | 10 % |
| Azul | 8 % |
| Beige | 4 % |

**Sesgo de la mezcla (corregido).** El spawner volvía a sortear el modelo y el conductor en cada intento de aparición. Con la entrada congestionada ganaban los más cortos: los hatchbacks llegaron a ser 39 de 57. Ahora el vehículo y el conductor de cada llegada se sortean **una vez** y esperan hasta que haya espacio.

**Vehículos largos (bus).** Varias reglas suponían el tamaño de un auto:

1. **Pose con dos ejes.** Con largo > 7 m, la carrocería va entre los puntos del carril en *s* ± *L*e/2 (eje delantero y trasero; *L*e = 6 m), siguiendo los carriles siguiente y anterior. En las curvas se corta hacia adentro como un vehículo real.
2. **Giros permitidos.** Un vehículo largo solo elige conectores donde no pisa la vereda. En cada punto del conector (cada 0.5 m), la distancia del eje a la vereda (NavMesh de peatones) debe superar

   $$\frac{w}{2} + \left(R - \sqrt{R^2 - L_e^2}\right) + 0.3\ \text{m}$$

   donde *R* es el radio local (por tres puntos) y el paréntesis es el corte del eje trasero. El filtro usa el mismo número aleatorio que la elección normal, así se mantiene el determinismo.
   - **Resultado:** 20 de 32 conectores permitidos (los rectos y los giros amplios).
   - **Prohibidos:** los 12 giros cerrados, entre ellos todos los giros desde y hacia la calle x = 4.
   - **Efecto:** el bus entra por las calles transversales y recorre el anillo por los rectos.
3. **Cola en varios carriles.** Un vehículo cuyo centro ya pasó al carril siguiente, pero cuya cola sigue en el anterior, cuenta:
   - como líder de los que vienen detrás (hasta dos carriles atrás, porque la cola de un bus cruza un carril de llegada corto);
   - en las zonas de conflicto, si su cola está antes del fin de la zona.
4. **Zonas de conflicto más anchas.** *w*z pasó de 2.3 m a **2.8 m**: 1.275 m (medio ancho del bus) + 0.925 m (auto) + 0.6 m de margen. Las intersecciones se regeneraron.
5. **Conectores hermanos.** El margen de superposición usa el largo del vehículo más largo de la mezcla, 12 m, en vez de 4.5 m.
6. **Perfil propio** ([5.2](#52-heterogeneidad-de-conductores-driverprofile)).

---

### 5.4 Sonido (desde el 2026-11-11)

La bici no tiene sonido: el participante oye la real. `TrafficAudio` (objeto `Audio`, armado con `SimBici > Build Audio Setup`) es solo presentación y no cambia la simulación.

- **Espacialización:** Meta XR Audio (paquete `com.meta.xr.sdk.audio` 209.0.0, HRTF), que es el espacializador del proyecto. Cada fuente 3D usa `spatialize = true`.
- **Ambiente:** bucle 2D de 2 min con tráfico lejano de ciudad (grabación CC0 de janbezouska). Volumen 0.35.
- **Vehículos:** un grupo de 10 voces 3D se asigna cada 0.1 s a los vehículos más cercanos al oyente (hasta 45 m), con entrada y salida suaves de 0.35 s. Atenuación logarítmica de 2 a 60 m. El Doppler lo calcula Unity y se anula 0.25 s al reasignar una voz, porque el salto de posición no es velocidad.
  - **Autos:** motor en ralentí grabado (Peugeot 308, CC0 de Nox_Sound), con tono 0.9 + 0.035·*v* y volumen 0.35 + 0.012·*v*; más ruido de neumático procedural (pasabanda de 900 Hz y retumbo grave), con volumen ∝ (*v*/13.9)^1.5 y tono de 0.7 a 1.25.
  - **Bus eléctrico:** casi sin motor. Neumático más grave (tono ×0.75) y fuerte (×1.4), zumbido del inversor (tono con armónicos de 300 Hz que sube con la velocidad) y murmullo de ventilación de 250 Hz. Ambos son procedurales.
- **Volúmenes por categoría:** `AmbientVolume`, `CarVolume` y `BusVolume` (0–1), para manipularlos o apagarlos por condición. Se registran en el evento `audio_start`.
- **Calibración [VERIFICAR] en el visor con un medidor de nivel:**
  - auto a 50 km/h: ~70 dB(A) a 7.5 m (límite europeo de ruido de paso);
  - bus eléctrico lento: 56–65 dB(A);
  - ambiente: ~50 dB(A).
- **Azar:** las fases de inicio de los bucles usan `CreateRng(semilla, 6000)`. El ruido procedural usa semillas fijas.
- **Grabaciones:** en `Assets/ThirdParty/Audio`. El ambiente es el tramo de 35 a 155 s del original, cerrado en bucle con un fundido de 2 s y pasado a 16 bits; el motor solo se pasó a 16 bits.

## 6. Generación de demanda y nivel de tráfico

### 6.1 Llegadas

Cada `TrafficSpawner` genera autos al inicio de un carril de entrada. Los intervalos entre llegadas siguen una **exponencial desplazada**, que reproduce llegadas aleatorias tipo Poisson pero con un intervalo mínimo realista:

$$
h = h_{min} + \bigl(-\ln u\bigr)\,\bigl(\bar h - h_{min}\bigr),\qquad \bar h = \frac{3600}{q},\quad u\sim U(0,1]
$$

Aquí *q* es el flujo efectivo en veh/h y *h*min = 1.2 s. La media de *h* es 3600/*q*.

Un auto aparece con la cola en el inicio del carril y solo si hay espacio según el propio IDM: gap ≥ *s₀* + *vT*. La comprobación considera:

- el último auto del carril;
- el ciclista;
- los autos que vienen llegando desde el carril anterior.

Si no hay espacio, la llegada queda en una **cola virtual fuera de la red** (máximo 30) y entra apenas hay espacio; las que exceden ese máximo se descartan y se cuentan. Hasta E2 el máximo era 5: en C4, cuya cola del rojo llega hasta el punto de aparición, se perdía el 15 % de la demanda.

### 6.2 Entradas

No hay spawners en el anillo: el ciclista veía aparecer autos de la nada. Los autos entran solo por los nodos de entrada (desde E2, con el flujo de la matriz origen–destino):

| Spawner | Nodo | Carril | Acceso a la red |
|---|---|---|---|
| `Spawner_01` | C2 | `Lane_North_01` (x = 4, desde z = −248; hasta el 2026-11-25, −128) | PARE en I_SC |
| `Spawner_02` | C4 | `Lane_South_01` (x = −60, desde z = 248; hasta el 2026-11-25, 128) | Semáforo en I_NO |

**Entradas alargadas (2026-11-25, `SimBici > Extend Entries`, `EntryExtenderEditor.cs`).** Las dos calles de entrada siguen 120 m más allá del borde del mapa, sobre el pasto (asfalto nuevo, sin veredas), para que la cola quepa en la calle. La reaparición tras un choque (`respawnDistanceM` = 120) quedó en el mismo lugar. **No aumentan la capacidad** de las entradas (ver [16](#16-estado-pendientes-y-limitaciones)): solo cambian una cola "fuera de la red" por una cola visible.

### 6.3 Matriz origen–destino (desde el 2026-11-25, E2)

La demanda se entrega antes de empezar como una **matriz origen–destino** en veh/h (`OdDemand` en el objeto `Traffic`, lógica en `OdMatrix`):

- **Archivo:** JSON con una lista de pares `{from, to, meanVehPerHour, sdVehPerHour}`. Por defecto `Assets/AssetsLab/Config/od_matriz_base.json`; en el Inspector de `OdDemand` se puede poner otro (ruta absoluta o relativa a `Documentos/SimBici/Config`). Los pares que no aparecen valen 0. Si el archivo no existe o un par no va de un nodo de entrada a uno de salida, se informa (`od_error`) y **no se genera tráfico**.
- **Sorteo por repetición:** cada celda es *q* = max(0, N(media, sd)) con Box–Muller y `CreateRng(seed, 7000)`, una vez al iniciar, antes del precalentamiento.
- **Matriz por defecto** (dibujo del 2026-11-13): C2 → C3 500, C2 → C1 10, C4 → C1 500, C4 → C3 10 veh/h. La sd es provisoria, 10 % de la media **[VERIFICAR con Bernardo]**.
- **Spawners:** el flujo de cada spawner es la suma de su fila. En cada llegada se sortea el destino con probabilidad *q*(i, j) / Σ *q*(i, ·), y después el vehículo entre los que tienen ruta a ese destino (el bus no cabe en todos los giros). Destino, vehículo y conductor se conservan mientras la llegada espera.
- **Sin nivel de tráfico ni tope:** se quitaron `Flow Multiplier`, `vehiclesPerLevel` y el tope de autos. Se mantiene el tope de 2 buses.

**Precalentamiento:** antes de empezar se simulan **180 s** de tráfico sin ciclista (120 s hasta E2), **sin refuerzo de flujo** (hasta E2 los spawners generaban ×3), para que la red no arranque vacía y los flujos ya sean los de la matriz. Al terminar se eliminan los autos a menos de 20 m del ciclista y los contadores de `od_flow` parten de cero. Ese tiempo es simulado, no real.

### 6.4 Regulación de la salida (quitada)

**Quitada el 2026-11-25 (E1), junto con la calle x = 60.** Desde E2 cada auto sale por su destino ([6.3](#63-matriz-origendestino-desde-el-2026-11-25-e2)). Se conserva la descripción de cómo funcionaba:

Para que la cantidad sea estable y el tráfico se renueve, una calle de salida (`Lane_Extra`, en I_SE) regula qué proporción *p* de los autos del anillo sale de la red. Se recalcula cada 1 s:

$$
p = \operatorname{clamp}\!\left(p_0 + K\,\frac{N - N^*}{N^*},\; p_{min},\; p_{max}\right)
$$

Con *p₀* = 0.30, *K* = 1.0, *p*min = 0.05 y *p*max = 0.80.

En los accesos del anillo a I_SE, el conector que sale recibe peso 100·*p*. Los demás movimientos se reparten 100·(1 − *p*) conservando su proporción original. Con más autos que el objetivo salen más; con menos, se quedan circulando.

### 6.5 Pesos de giro (sin uso desde E2)

Desde E2 los autos siguen su ruta al destino y estos pesos no se usan; `IntersectionLaneBuilder` los sigue escribiendo. Valores hasta E2:

| Accesos | Recto / derecha / izquierda | Objetivo |
|---|---|---|
| Calles que llegan desde afuera (I_SC S, I_NO N, I_SO N; I_NC S hasta E1) | 20 / 40 / 40 | Propensos a entrar al anillo |
| Accesos del anillo en I_SC, I_NC, I_NO, I_SO | 90 / 5 / 5 | Los autos siguen circulando |
| ~~Accesos del anillo en I_SE~~ | Regulados por *p* (hasta E1) | Salida |
| Por defecto en el builder | 70 / 20 / 10 | Valor del plan, confirmado por Bernardo |

---

## 7. Ruteo

**Ruta completa al destino.** Cada auto nace con su destino ([6.3](#63-matriz-origendestino-desde-el-2026-11-25-e2)) y una ruta: la lista de carriles desde el de aparición hasta el de salida (`TrafficVehicle.Route`). La ruta no cambia en el camino. Historia:

- hasta E2, el auto elegía el carril siguiente al azar según los pesos de `nextLanes` (generador con offset 0);
- en E2, la ruta más rápida a flujo libre (Dijkstra, `RoutePlanner`, ya borrado);
- **desde E3 (2026-11-25), elección logit con la congestión del momento** (`RouteChoice` en el objeto `Traffic`, matemática en `RouteChoiceModel`).

### 7.1 Rutas posibles

Para cada par (carril de aparición, carril de destino) se enumeran las rutas que no repiten carril ni intersección. Se guardan hasta `maxRoutes` = 2, descartando las que a red vacía tardan más de `maxRouteTimeFactor` = 2.2 veces la mejor. Un bus solo usa los conectores donde cabe. Con la red de E1:

| Par | Rutas (tiempo a red vacía, con demora por control) |
|---|---|
| C2 → C3 | Este (I_SC derecha, I_NC derecha): 50.4 s · Oeste (I_SC izquierda, I_SO e I_NO recto, I_NC izquierda): 75.9 s |
| C4 → C1 | Directo (I_NO e I_SO recto): 38.9 s · Por la curva oeste (I_NO derecha, I_SO derecha): 58.1 s |
| C2 → C1 | Directo: 41.4 s (la vuelta larga, 86.0 s, se descarta) |
| C4 → C3 | Directo: 34.6 s (la vuelta larga se descarta) |

### 7.2 Tiempo de cada tramo (BPR)

$$
t_a = (t_{0,a} + d_a)\left[1 + \alpha\left(\frac{v_a}{c_a}\right)^{\gamma}\right],\qquad \alpha = 0.15,\ \gamma = 4
$$

- *t*0: largo / límite de velocidad.
- *v*: autos que **entraron** al tramo en los últimos 120 s simulados, en veh/h (se cuenta a la entrada para que una cola no haga parecer vacío el tramo).
- *d* y *c* según el control. Flujo de saturación *s* = 1 800 veh/h.

  | Tramo | *d* | *c* |
  |---|---|---|
  | Llegada a un semáforo | *C*(1 − *g*/*C*)²/2 = 10.2 s (*C* = 60 s, *g* = 25 s) | *s g*/*C* = 750 veh/h |
  | Llegada a un PARE | 3 s | *s* |
  | Giro que cede (conector) | 3 600 / *c* | HCM: *q*c e^(−*q*c *t*c/3600) / (1 − e^(−*q*c *t*f/3600)), con *q*c el flujo actual de los movimientos a los que cede, *t*c = 4.5 s (+2 s desde un PARE), *t*f = 2.2 s (3.3 s desde un PARE) |
  | Resto | 0 | *s* |

  La demora por control hace que el logit "vea" los semáforos y los giros que ceden, y la capacidad HCM hace que el giro a la izquierda de la ruta oeste se encarezca cuando la ruta este se carga.

### 7.3 Elección (logit)

$$
P(r_i) = \frac{e^{\beta T_i}}{\sum_k e^{\beta T_k}},\qquad T_i = \sum_{a \in r_i} t_a,\qquad \beta = -0.1\ \text{s}^{-1}\ \textbf{[VERIFICAR, calibrar]}
$$

Se resta el mínimo de *T* antes de la exponencial. Un sorteo por auto, con `CreateRng(seed, 7100)`, al aparecer.

**Resultado con la matriz por defecto** (31 min simulados): C2 → C3 93 % este / 7 % oeste (elegidas 231 / 18; probabilidad del modelo 0.934); C4 → C1 87 % / 13 % (213 / 31; 0.868). El reparto no oscila entre minutos. Los tiempos casi no cambian con la congestión: a estos flujos los tramos del anillo están lejos de su capacidad, y el reparto lo deciden sobre todo los semáforos y los giros (ver [16](#16-estado-pendientes-y-limitaciones)).

**Dos carriles de anticipación:** cada auto conoce su carril actual, el siguiente (`NextLane`) y el subsiguiente (`NextNextLane`), que ahora salen de su ruta. Es necesario porque los carriles de llegada a una intersección miden solo 1–3 m: con un solo paso de anticipación, el auto sabría qué giro hará cuando ya está en la línea, demasiado tarde para frenar.

---

## 8. Reproducibilidad

- **Una sola fuente de azar:** todo el azar de la simulación usa `System.Random`; nunca `UnityEngine.Random`.
- **Un generador independiente por consumidor**, creado con `TrafficManager.CreateRng(offset)`:

  $$\text{seed} = \text{masterSeed}\cdot 486187739 + \text{offset}\cdot 16777619\quad(\text{aritmética entera sin verificación de overflow})$$

  | Offset | Consumidor |
  |---|---|
  | 0 | Ruteo por pesos (sin uso desde E2) |
  | 1, 2, … | Spawners (cada uno distinto) |
  | 1000 | Retardo de arranque en verde |
  | 2000 | Adelantamiento (T4) |
  | 3000 | Peatones ambientales (T6) |
  | 3100, … | Eventos de peatones (cada uno distinto) |
  | 4000 | Colores de carrocería |
  | 5000 | Decoración de la ciudad (en el Editor, semilla fija 20261104) |
  | 5100 | Autos estacionados (en el Editor, semilla fija 20261109) |
  | 5200 | Grupos de autos estacionados activos en la repetición (modo `Fraction`, E4) |
  | 6000 | Audio: fases de inicio de los bucles |
  | 7000 | Sorteo de la matriz origen–destino (E2) |
  | 7100 | Elección de ruta (logit, E3) |
  | 8000 | Ciclistas NPC: posiciones iniciales, velocidades deseadas y avatar (E6) |

  Agregar un spawner no altera la secuencia de los demás.
- **Orden estable:** los carriles, spawners, intersecciones y controladores se recorren ordenados por nombre; los autos, en orden de Id.
- **Nombres únicos:** todos los carriles tienen nombre único, porque el orden por nombre es parte del determinismo.
- **Tiempo:** toda la lógica avanza en `FixedUpdate` con `Time.fixedDeltaTime`. Los semáforos los avanza el mismo paso del tráfico, también durante el precalentamiento.
- **Resultado:** con la misma semilla, el mismo nivel y la misma conducta del ciclista, el tráfico es idéntico. Hay tests que verifican tiempos de llegada y conductores ([16](#17-validación)).

---

## 9. Interacción auto–ciclista en el carril

En cada paso se proyecta la posición del ciclista sobre cada carril. Se obtienen su posición *S*b, su desplazamiento lateral *l*b y su **velocidad a lo largo del carril**:

$$
v_{b,\parallel} = v_b\,(\hat f_b \cdot \hat f_{carril})
$$

Es negativa si el ciclista va en contra y cercana a 0 si cruza. Así, un auto frena antes frente a un ciclista que viene de frente que frente a uno que va en su mismo sentido.

**El ciclista cuenta como obstáculo** si |*l*b| ≤ ancho/2 + 0.3 m. En ese caso el auto lo sigue con el IDM, usando como velocidad del líder *v*b,∥ y como largo de la bici 1.8 m.

En T4 esta regla cambia según el modo de adelantamiento; ver [13.4](#134-cuándo-el-ciclista-es-obstáculo).

---

## 10. Semáforos

### 10.1 Ciclo

`IntersectionController` usa un ciclo de dos ejes (norte–sur y este–oeste) con todo-rojo:

> verde eje 1 → amarillo → todo-rojo → verde eje 2 → amarillo → todo-rojo

$$
C = G_{NS} + G_{EW} + 2(Y + R_{todo})
$$

El estado de un eje en el instante *t* se calcula de forma cerrada, sin temporizadores acumulados:

$$
t_c = (t + \text{offset} - t_{inicio\ verde\ del\ eje}) \bmod C
$$

- verde si *t*c < *G*;
- amarillo si *t*c < *G* + *Y*;
- rojo en el resto.

El rojo de un eje queda implícito por el ciclo del otro. Se expone también el tiempo en la fase y el tiempo restante.

**Valores por defecto** (confirmados por Bernardo): verde 25 s por eje, amarillo 3 s, todo-rojo 2 s → ciclo de 60 s. Desfase 0 en ambas intersecciones.

- El amarillo de 3 s es la práctica habitual en Chile. **[VERIFICAR]** el valor normativo en el *Manual de Señalización de Tránsito* del MTT, capítulo 4 (Semáforos).

### 10.2 Fases peatonales

El cruce peatonal que atraviesa un brazo es paralelo al eje perpendicular a ese brazo. Su fase es:

- **Caminar:** durante el verde vehicular paralelo, salvo los últimos *t*desp = 5 s.
- **Parpadeo:** los últimos *t*desp del verde paralelo.
- **No caminar:** el resto del ciclo.

### 10.3 Conducta de los autos en la línea de detención

La línea de detención es, por convención, el **final del carril de llegada**.

- **Rojo:** la línea es un obstáculo detenido de largo 0. El IDM se detiene a *s*₀ (~2 m) de un obstáculo, así que el obstáculo se ubica *s*₀ − 0.5 m más allá de la línea: el frente del auto queda a **0.5 m** de la línea pintada y no 2 m atrás (**[VERIFICAR]** con observación). Lo mismo vale para las esperas en la línea por PARE, bloqueo o cesión. La regla del amarillo usa la distancia real a la línea.
- **Amarillo:** se aplica una regla de decisión, calculada **una sola vez** por auto y acceso (el resultado se guarda para que no oscile). El auto se detiene si

  $$\frac{v^2}{2\,b_{safe}} \le d_{línea}$$

  con *b*safe = 4 m/s². Si no puede detenerse cómodamente, sigue, y esa decisión se mantiene aunque cambie a rojo antes de cruzar.
- **Retardo de arranque (opcional, apagado por defecto):** al pasar a verde, el primer auto detenido espera un tiempo sorteado de N(1.0, 0.3) s, con semilla.

### 10.4 Implementación visual

Las luces (`ResearchTrafficLight`) son solo visuales: muestran la fase que les asigna el controlador.

**Modelo (desde el 2026-11-06).** Es «Stoplight from Chile - Decayed» de Felipe Carvajal Brown (CC BY 4.0), en lugar del pack *Traffic Lights System* de la Asset Store, que no se puede redistribuir.
- **Medidas:** poste curvo de 5.18 m, brazo de 2.42 m y cabezal a 5.08 m; el del pack tenía ~3.6 m de brazo y el cabezal a ~3.4 m.
- **Color:** poste, base y caja en negro (`TL_Negro`), como en Santiago.
- **Luces:** cada lente tiene materiales propios de encendida y apagada (`TL_Lente_*`), asignados por color en `ResearchTrafficLight` (campos `redOn`/`redOff`, etc.).
- **Herramienta:** `SimBici > Build Signal Models` (`SignalModelBuilder.cs`). Conserva la jerarquía de cada semáforo (`TL_x / TL_k / tl_post_01 / tl_x_k`), así siguen funcionando el controlador, los halos y `IntersectionLaneBuilder`.
  - Orienta el brazo hacia donde estaba el cabezal y deja las luces mirando al +Z local, como antes.
  - Si el lado del brazo no coincide con el del modelo, usa una copia reflejada del poste, para que el brazo quede detrás de las luces. Ocurrió en los 16 semáforos.
- **Prefabs:** se desempaquetaron las instancias de `Interseccion.prefab`, que contenía un prefab del pack.
- **Colisión (2026-11-09):** cada poste tiene un `CapsuleCollider` (radio 0.12 m, alto del poste) en la capa `StaticObstacle`; antes los semáforos no tenían colisión.

Como no hay bloom (Built-in RP sin post-procesado), cada lente encendida muestra además un **halo**: un quad aditivo de 0.8 m con degradado radial, para que las luces se vean en VR a 50–80 m. **[VERIFICAR]** su visibilidad en el visor.

Los semáforos decorativos de la ciudad y las señales PARE/CEDA sobrantes se desactivaron. Se agregaron señales PARE en los accesos sur de I_SC e I_NC.

---

## 11. Intersecciones: giros y derecho de paso

### 11.1 Geometría generada (`IntersectionLaneBuilder`)

Por cada brazo, el builder genera:

- un carril de llegada **In**, desde el carril existente hasta la línea de detención;
- un carril de salida **Out**, desde el borde de la intersección hasta el carril existente;
- un **conector** por cada movimiento hacia otro brazo: recto, derecha o izquierda. No se generan vueltas en U.

Los extremos coinciden exactamente con los carriles existentes.

**Distancia de la línea de detención al centro.** Se mide desde la geometría real (`SimBici > Fit Intersections To Curbs`, 2026-10-13); ver [11.8](#118-ajuste-a-las-soleras-líneas-de-detención-pasos-y-postes).

- **I_NO e I_SO (con semáforo):** 13.3–15.4 m.
- **Accesos con PARE de I_NC e I_SC:** 10.9–11.6 m.
- **Brazos con prioridad:** 7.5–9 m, sin cambios.

**Conectores:** son curvas de Bézier cúbicas entre el final del carril de llegada y el inicio del de salida. Los manejadores son tangentes a ambos carriles, con largo *h* = *k*·*c* (*c* = cuerda): *k* = 1/3 para los rectos y 0.4 para los giros (aproxima un arco de cuarto de círculo).

**Clasificación del movimiento**, con los rumbos de llegada **h**ᵢₙ y de salida **h**ₒᵤₜ:

- **h**ᵢₙ·**h**ₒᵤₜ > 0.7 → recto;
- (**h**ᵢₙ × **h**ₒᵤₜ)ᵧ > 0 → derecha;
- en otro caso → izquierda.

**Línea pintada.** En los accesos con semáforo, PARE o CEDA se pinta una franja blanca de 0.4 m (**[VERIFICAR]** con el Manual de Señalización de Tránsito). Va a lo ancho de los carriles de llegada y, en una calle de sentido único, de solera a solera.

### 11.2 Velocidad en curva

Límite de cada conector:

$$
v_{lim} = \operatorname{clamp}\left(\sqrt{a_{lat}\,R_{min}},\; 10\ \text{km/h},\; v_{calle}\right)
$$

Con *a*lat = 2.0 m/s² (punto de partida del plan). *R*min = 1/κmax, donde la curvatura κ del spline se muestrea en 51 puntos.

**Resultado:** radios de 5–7 m → límites de **12–14 km/h** en los giros.

### 11.3 Anticipación

El auto frena antes de entrar a un tramo más lento. Para cada uno de los dos carriles siguientes de su ruta:

$$
v_{0,ef} = \min\left(v_0,\; \sqrt{v_{lim,sig}^2 + 2\,b\,d}\right)
$$

Aquí *d* es la distancia al inicio de ese carril y *b* la desaceleración cómoda del conductor.

### 11.4 Puntos de conflicto

Al generar la intersección se calculan los conflictos entre todos los pares de conectores que salen de carriles de llegada distintos:

1. Se discretiza cada conector como polilínea en planta, cada 0.25 m.
2. Se calcula la **zona de conflicto**: sobre cada trayectoria, el tramo cuyos puntos quedan a menos de *w*z de la otra. Desde el 2026-11-04, *w*z = 2.8 m: medio ancho del bus 1.275 m + medio ancho del auto 0.925 m + 0.6 m de margen. Antes era 2.3 m, para dos autos. Para cada conector se guarda el **inicio** (*s*) y el **fin** (*s*fin) de la zona.

Esta definición sirve igual para los cruces (la zona empieza ~*w*z antes del cruce) y para las **convergencias**. Ahí las trayectorias se acercan gradualmente antes de unirse, así que el punto donde se tocan está demasiado adelante. Inicialmente se usaba ese punto y el monitor de T4 detectó un roce en una convergencia; con la zona desapareció.

Cada conflicto guarda, en cada conector, el inicio y el fin de la zona sobre ambas trayectorias (*s*propio, *s*propio,fin, *s*otro, *s*otro,fin) y un **modo**:

| Situación | Modo |
|---|---|
| Ejes distintos en una intersección con semáforo | Los dos en `OccupancyOnly`: el ciclo ya los separa, así que solo se espera a un auto que ya está dentro del cruce |
| Uno debe ceder (regla de abajo) | Ese conector en `Yield`; el otro en `OccupancyOnly` |
| Igual prioridad | Los dos en `OccupancyOnly` |

**Regla de prioridad.** El movimiento A cede ante B si:

- A viene de un acceso secundario (PARE o CEDA) y B de uno principal; o
- vienen de accesos de la misma clase y rango(A) > rango(B), con rango recto = 0, derecha = 1, izquierda = 2.

Es decir, la izquierda cede a todos y la derecha cede al recto.

**Resultado:** 42 puntos de conflicto en las 5 intersecciones.

### 11.5 Aceptación de brecha

Antes de entrar a un conector con conflictos en modo `Yield`, el auto (detenido o acercándose a la línea) calcula, para cada vehículo con prioridad que se dirige al punto de conflicto, el tiempo de llegada:

$$
t_o = \frac{d_o}{v_o}
$$

Aquí *d*o es la distancia del frente del otro auto al inicio de la zona, siguiendo su ruta (incluye autos que aún no eligieron conector pero vienen hacia el carril de llegada correspondiente; criterio conservador). Si *v*o < 0.5 m/s, cuenta como detenido: *t*o = ∞, o 0 si ya está encima del punto.

**Desde E3 (2026-11-25), con frenado anticipado** (`TrafficRules.AnticipatedTimeToReach`). El otro auto no llega a su velocidad actual: frena con su desaceleración cómoda *b*o hasta la velocidad del conector, *v*c = límite del conector × su factor de velocidad, justo al entrar a él (a *d*c = *d*o − *s*zona), y recorre el resto a *v*c:

$$
t_o = \frac{d_c - d_b}{v_o} + \frac{2\,d_b}{v_o + v_c} + \frac{d_o - d_c}{v_c},\qquad d_b = \frac{v_o^2 - v_c^2}{2\,b_o}
$$

Si ya no alcanza a frenar cómodo (*d*c < *d*b), llega al conector a *v*c con desaceleración constante; si va más lento que *v*c, *t*o = *d*o / *v*o. Nunca es menor que la fórmula anterior.

- **Por qué:** en E2 el giro a la izquierda hacia C3 (de oeste a norte en I_NC) cedía de más a los autos que doblan a la derecha desde el este. Un auto a 10 m/s, 23 m antes de un giro de 13 km/h, parecía llegar en 2.4 s y llegaba en ~4 s. Con 150 veh/h doblando a la izquierda hubo 10 `traffic_deadlock` en 19 min.
- **Resultado:** con la misma matriz, 0 `traffic_deadlock` en 19 min y espera máxima observada de 9.3 s. No hizo falta el criterio de inserción para convergencias que proponía el plan.

El auto entra si, para todos:

$$
t_o \ge t_c^{(conductor)} + \Delta t_{sec}
$$

- *t*c: brecha crítica del conductor ([5.2](#52-heterogeneidad-de-conductores-driverprofile)).
- Δ*t*sec = 2.0 s si sale de un acceso con PARE o CEDA; 0 en otro caso.

**Referencia:** el plan propone 4.5 s para el giro a la izquierda permisivo. El *Highway Capacity Manual* usa brechas críticas base del orden de 4 s para el giro a la izquierda desde la vía principal y de 6–7 s para las maniobras desde la secundaria. **[VERIFICAR]** valores y edición exactos antes de citarlos.

### 11.6 Reglas adicionales

**PARE.** Detención obligatoria antes de evaluar la brecha: *v* < 0.3 m/s a menos de 3 m de la línea.

**No bloquear la intersección.** No entra si en el carril de salida (y el siguiente) no hay espacio para su largo + *s₀*, salvo que esa cola esté avanzando a más de 2 m/s. Desde el 2026-10-13:

- Si hay un paso peatonal a la salida, el espacio debe quedar **pasado el paso**, y la excepción de la cola en movimiento no aplica: si la cola se detenía, el auto quedaba sobre el paso.
- Una **bici detenida** dentro del carril de salida ocupa espacio como un auto. Antes el auto entraba, quedaba detrás de ella en el conector y bloqueaba los demás movimientos; por ejemplo, un giro a la izquierda que le cedía el paso, con una cola detrás que llenaba el carril contrario.

**No quedar detenido sobre un paso por la cola.** Si el líder es un auto lento (< 1.5 m/s) y detenerse detrás de él dejaría al auto sobre un paso peatonal, se detiene antes del paso (motivo `paso_libre`).

**Autos que asoman desde el carril siguiente.** Un auto que acaba de entrar a un conector todavía tiene la cola sobre el carril de llegada. Ahora se considera líder de los que esperan en ese carril. Antes, al detenerse en la línea, el auto de atrás no revisaba los carriles siguientes y se montaba sobre esa cola.

**Compromiso.** Cuando el auto ya no puede detenerse cómodamente,

$$d \le \frac{v^2}{2 b_{safe}} + 1$$

o cuando está detenido en la línea y se le permite entrar, la decisión queda tomada y no se reevalúa.

**Zona de conflicto dentro de la intersección.** Para cada conflicto de su conector, un auto se detiene 1 m antes del inicio de la zona si otro auto que ya está dentro de su conector llega antes. Un auto cuenta como fuera de la zona cuando su parte trasera pasó *s*fin + 0.5 m:

$$
t_o < t_v - 0.3\ \text{s},\qquad t = d/\max(v, 1)
$$

En empate (diferencia menor a 0.3 s), cede el que tiene modo `Yield`; con igual modo, pasa el de menor Id. Esta regla es simétrica, así que dos autos nunca se esperan mutuamente. Evita los choques cuando dos autos ya decidieron entrar.

**Conectores hermanos.** Los conectores que salen del mismo carril de llegada se superponen al principio, así que cada auto considera como líderes a los autos de los conectores hermanos. Al iniciar se calcula, para cada par, la distancia desde el inicio hasta donde sus ejes se separan más de 2.5 m (más 4.5 m de margen; mínimo 6 m). Antes era un valor fijo de 6 m; con las líneas de detención más atrás, un recto y un giro comparten más tramo y había superposiciones.

**Antibloqueo.** Si un auto lleva más de 20 s detenido esperando por un conflicto, entra el de menor Id. Se registra `traffic_deadlock`. Desde el 2026-10-13 esa entrada forzada **se salta la cesión, pero no la ocupación**: no entra si otro auto está físicamente en la zona de conflicto. Antes la ignoraba, y dos autos de fases distintas retenidos dentro del cruce por peatones se superponían.

### 11.7 Cesión al ciclista en los giros

Al generar la red del ciclista se calculan los cruces entre cada conector de autos que gira y cada camino de bici que sigue derecho (`BikeConflictZone`). Se usa la misma definición de zona, con *w*z = 1.5 m (medio ancho del auto + medio manubrio + margen). Esto cubre:

- el *right hook*: el auto dobla a la derecha cruzando la ciclovía por la que la bici sigue recto;
- el giro a la izquierda frente a la bici que viene de frente.

El auto no entra mientras la bici llegue al cruce en menos de 4 s:

$$t_b = \frac{d_b}{v_b}$$

Aquí *d*b se mide sobre la red del ciclista, incluidos los tramos de llegada hasta 40 m atrás.

**Resultado:** 26 cruces giro–bici.

---

### 11.8 Ajuste a las soleras: líneas de detención, pasos y postes

**Problema.** Las líneas de detención estaban a 8.5–9 m del centro, pero la curva de las esquinas termina a 8.8–11.1 m. Esto causaba tres problemas:

- los pasos peatonales quedaban dentro de la esquina, más largos que la calle (11.5–15.3 m) y superpuestos entre sí;
- los autos se detenían dentro de la curva;
- 7 de los 12 postes de semáforo tenían la base en la calzada, entre 0.24 y 1.0 m fuera de la vereda (casi todos los del otro lado del cruce).

**Herramienta `SimBici > Fit Intersections To Curbs`.** Para cada brazo de las intersecciones con semáforo y cada brazo con PARE o CEDA:

1. **Medición sobre el NavMesh de veredas** (área «Vereda»), por búsqueda gruesa de 0.5 m y fina de 0.05 m:
   - las soleras derecha e izquierda en el tramo recto, como mediana entre 13 y 25 m del centro;
   - la distancia *d*esq a la que termina la curva de la esquina: desde ahí hacia afuera, la solera está a menos de 0.15 m de su valor recto, en ambos lados.
2. **Con semáforo:** paso peatonal en [*d*esq + 0.3, *d*esq + 0.3 + *w*], con *w* = 3 m. La línea de detención queda 1.2 m más afuera:

   $$d_{línea} = d_{esq} + 0.3 + w + 1.2$$

   **PARE/CEDA:** *d*línea = *d*esq + 0.5.
3. Si el carril existente que llega o sale queda a menos de 3 m de la línea, se recorta y se remuestrea.
4. Se regenera la intersección: carriles, conflictos, postes y pintura. Después se regeneran la red del ciclista, el espacio lateral y el setup de peatones.

**Postes.**
- **Del lado de llegada:** sobre la vereda derecha, 1 m antes de la línea.
- **Del otro lado del cruce:** pasado el paso peatonal del brazo de enfrente (borde exterior + 0.5 m), sobre su vereda. Antes iban a una distancia fija, que caía en la curva de la esquina.

**Resultado:**

| | Antes | Después |
|---|---|---|
| Línea de detención con semáforo | 8.5–9.0 m | 13.3–15.4 m |
| Línea de detención con PARE | 9.0 m | 10.9–11.6 m |
| Largo de los pasos peatonales | 11.5–15.3 m (cortaban la esquina) | 8.4–12.4 m (el ancho de la calle) |
| Postes con la base sobre la vereda | 5 de 12 | **12 de 12** |
| Distancia mínima de un giro a la vereda (eje del auto) | ≥ 4.0 m | 2.2–2.6 m en los giros a la derecha, sin invadir la esquina |

Hubo que recortar carriles de llegada y salida entre 3.4 y 8.3 m.

**Pendiente cosmético.** Las líneas segmentadas transversales que trae la textura de las calles de la ciudad no coinciden con los pasos nuevos: algunas quedan dentro del cruce o sobre un paso.

## 12. Red de caminos del ciclista

### 12.1 Generación (`SimBici > Generate Cyclist Network`)

Se deriva de la red de tráfico. Cada carril que no es conector da un tramo de bici en su mismo sentido:

- **Con ciclovía** (hay marcas de bicicleta pintadas a la derecha del carril): por el **centro de la ciclovía**, a 1.2 m de la solera, medido con rayos. Las marcas solo se usan para detectar que hay ciclovía.
- **Sin ciclovía** (calles de sentido único): **pegado a la solera**, con el centro del ciclista a 0.75 m de ella (`curbClearanceM`; queda ~0.45 m entre el extremo del manubrio y la solera). Por decisión de Bernardo: «como se anda en bici por la calle». Se usa la mediana por calle, sin los extremos, para que las esquinas no la deformen.
- **Tramos cortos** dentro de las intersecciones: heredan la distancia de la calle vecina.
- **Giros:** por cada conector de autos (recto, derecha o izquierda, cualquiera sea su peso para los autos), un tramo de bici con Bézier del mismo tipo.

**Resultado:** 46 tramos (30 por ciclovía, 16 junto a la solera), 32 giros y cruces, y 6 líneas de detención del ciclista (en los accesos con semáforo). Mayor desajuste entre tramos enlazados: 0.17 m.

**Desde el 2026-11-04 (A2), sin la ciclovía interior.**
- **Tramos:** 46 (15 por ciclovía, 31 junto a la solera), 32 giros y cruces, 6 líneas de detención y 26 cruces bici–giro de autos. Mayor desajuste: 0.08 m.
- **Sentido interior del anillo:** queda junto a la solera de la berma, a 3.45 m del eje del carril.
- **Ciclovía exterior:** sin cambios (3.0 m del eje, 1.2 m de la solera).

**Desde el 2026-11-25 (E1), sin las calles x = 60 y x = 4 interior:** 37 tramos (13 por ciclovía, 24 junto a la solera), 22 giros y cruces, 6 líneas de detención y 16 cruces bici–giro de autos. Mayor desajuste: 0.06 m. En la berma interior el camino esquiva 20 autos estacionados.

**Desde el 2026-11-30 (E4), desvío según los grupos activos:** el spline junto a la solera ya no se dobla alrededor de los autos estacionados. Cada tramo guarda, por grupo (`CyclistPath.ParkedDetour`), el intervalo [s₀, s₁] que ocupa y el corrimiento hacia la calzada (2.0–2.7 m: el ancho del auto, su distancia a la solera y `parkedCarClearanceM` = 1.0 m), con transiciones lineales de 8 m. `CyclistPath.Project` y `GetPoint` aplican solo los desvíos de los grupos activos, así `RiderRoute` mide el desplazamiento lateral contra el mismo camino de referencia con y sin autos. 27 autos en 12 grupos; el camino de `Lane_Main2_01` (curva oeste) esquiva 5 grupos, el de `Lane_Main2_03` 1 y el de `Lane_Main2_02` 6.

**Desde el 2026-11-30 (E5), camino por la vereda:** `SimBici > Build Sidewalk Route` (`SidewalkRouteEditor.cs`) arma el recorrido del experimento por la vereda y lo guarda en `SidewalkRoute` (objeto `CyclistNetwork`); `Generate Cyclist Network` lo convierte en 7 tramos `Side_*` (302 m):

| Tramo | Tipo | Recorrido |
|---|---|---|
| `Side_Subida_C2` | Connector | Rama de `Bike_Lane_North_01` (s = 153.5 m, 12 m antes de la partida) que cruza la calle x = 4 y sube por el rebaje de la solera poniente |
| `Side_Vereda_Sur` | Sidewalk | Vereda poniente de C2 (x = −3.9) y vereda exterior de la recta sur (z = −59.3) hasta el paso |
| `Side_Cruce_Paso_I_SO_E` | Connector | Por el paso (x = −50.4) |
| `Side_Vereda_Interior` | Sidewalk | Vereda oriente de la calle x = −60 por dentro del circuito (x = −52.2) |
| `Side_Cruce_Paso_I_NO_E` | Connector | Por el paso (x = −50.3) |
| `Side_Vereda_Norte` | Sidewalk | Vereda exterior de la recta norte (z = 59.0) y vereda poniente de C3 (x = −3.3) |
| `Side_Bajada_C3` | Connector | Baja por el rebaje y entra a `Bike_Lane_North_03` en s = 51.8 m |

- **Ejes:** a media vereda, lejos de árboles, postes y del paradero (≥ 1 m de holgura). En los pasos, el camino va por el lado del paso que deja ≥ 1 m a los postes del semáforo peatonal y al farol.
- **Suelo:** cada vereda activa tiene un hijo `Suelo_Bici` con `MeshCollider` en la capa `Sidewalk`. No va en `Ground`, porque las herramientas buscan la solera donde termina `Ground`.
- **Rebajes** (`City/Rebajes`, malla `AssetsLab/Generated/Rebaje.asset`): una rampa de 8° apoyada en la calzada contra la solera, de 1.2 m sobre la calzada hasta 0.21 m de alto y un labio de 0.3 m sobre la vereda. 2.5 m de ancho en los pasos y 4 m en C2 y C3, que el camino cruza en diagonal. Las soleras se buscan con el suelo de las veredas: en las esquinas el asfalto de la intersección sigue debajo de la vereda.
- **Líneas de detención:** `Side_Vereda_Sur` y `Side_Vereda_Interior` llevan una `StopLine` de ciclista con `crosswalk` asignado: sigue la fase peatonal del paso ([12.3](#123-eventos-del-ciclista-en-las-líneas-de-detención)).
- **Giros que ceden:** los cuatro giros a la izquierda de I_SO e I_NO que pasan por esos pasos ceden a la bici que cruza (`BikeConflictZone`); en total la red tiene 20 cruces bici–giro.

### 12.2 Seguimiento del ciclista (`RiderRoute`)

El ciclista elige su camino; `RiderRoute` identifica en qué tramo va.

1. **Sin posición conocida:** busca en toda la red el tramo que mejor calza. Puntaje:

   $$|l| + 20\cdot[\text{va en contra y se mueve}] + 0.5\cdot[\text{es un giro}]$$

   Solo cuentan tramos a menos de 6 m.
2. **Al llegar al final del tramo:** pasa al sucesor con menor |*l*|.
3. **Dentro de una intersección**, todos los giros parten del mismo punto. Si un giro hermano calza al menos 0.5 m mejor que el elegido, cambia a ese.
4. **Fuera de la red:** si |*l*| > 4 m durante 45 ticks seguidos, vuelve a buscar en toda la red (evento `route_resync`).
5. **Ramas a mitad de tramo (E5):** pasada la distancia de una rama (`CyclistPath.Branches`, la subida a la vereda en C2), si la rama calza al menos 0.5 m mejor, pasa a ella. Si un sucesor empieza a mitad de tramo (la bajada en C3 entra a `Bike_Lane_North_03` en s = 51.8 m), el odómetro sigue continuo.
6. **Vereda o calzada (E5):** en la búsqueda global, un tramo de vereda suma 2 m si la bici va por la calzada, y uno de calzada si va por la vereda (bici a más de 0.1 m de altura).

**Variables publicadas:**

- `DistanceAlongM`: **odómetro**, los metros recorridos sobre la red desde el último inicio o reinicio.
- `LateralOffsetM`: desplazamiento lateral respecto del tramo, + = derecha. Es variable dependiente.
- `CurrentPath`: el tramo actual.

**Validación:** en una simulación de 1 100 m con dos giros a la izquierda y uno a la derecha se identificaron todos los tramos. El giro provisorio se corrige en pocos pasos y el odómetro nunca retrocede.

### 12.3 Eventos del ciclista en las líneas de detención

| Evento | Cuándo |
|---|---|
| `cyclist_wait_start` / `cyclist_wait_end` | Se detiene (< 0.3 m/s) a menos de 30 m antes de la línea. Incluye la duración de la espera |
| `cyclist_stopline_cross` | Cruza la línea. Incluye fase, tiempo en la fase, tiempo restante, velocidad y si se detuvo antes |
| `cyclist_intersection_exit` | Sale de la intersección. Incluye el **movimiento realmente hecho**, la fase al cruzar y el tiempo dentro de la intersección |

Al cruzar la línea todos los giros parten del mismo punto y aún no se sabe cuál tomará; por eso el movimiento va en `cyclist_intersection_exit` y no en `cyclist_stopline_cross`.

**Pasos peatonales del camino por la vereda (E5):** la línea es la cuneta antes del paso; `phase`, `time_in_phase_s` y `time_to_change_s` son de la **fase peatonal** del paso (Walk, FlashingDontWalk, DontWalk), y los eventos agregan `signal=pedestrian` y `crosswalk=<paso>`.

### 12.4 Ciclistas NPC en la ciclovía (E6)

Otros ciclistas en la **ciclovía exterior del anillo**: la congestión del camino por ciclovía. `CyclistManager` (objeto `CiclistasNPC`), con la matemática pura en `NpcCyclistModel`.

- **Circuito:** desde `Bike_Lane_Main_01`, siguiendo el sucesor que sigue derecho: 17 tramos de ciclovía y cruces, 826 m, en sentido antihorario. Circulan siempre, sin aparecer ni desaparecer.
- **Modelo:** IDM en fila, sin adelantarse entre ellos: detrás de uno lento se forma un pelotón. Paso en `FixedUpdate` en dos fases (todas las aceleraciones, después la integración balística), en orden por posición. **[VERIFICAR]** con literatura:

  | Parámetro | Valor |
  |---|---|
  | Velocidad deseada | N(4.5, 0.9) m/s recortada a [2.5, 7] |
  | *T*, *s*₀, *a*, *b* | 1.0 s, 0.8 m, 1.0 m/s², 2.0 m/s² |
  | Largo | 1.8 m |

- **Obstáculos** (el más cercano adelante): el NPC de adelante; el **participante** si va por la ciclovía (a menos de 1.2 m del eje) y adelante, y si está al lado frena para dejarlo pasar; la línea de detención de ciclistas en rojo (en amarillo, si alcanza a detenerse con *b*); un peatón sobre la calzada de un paso a menos de 1.5 m del cruce; un auto ocupando el punto donde un giro cruza la ciclovía.
- **Los NPC nunca adelantan al participante** (decisión de Bernardo, 2026-12-03); el participante sí puede adelantarlos si se abre.
- **Autos:** los giros que cruzan la ciclovía (`BikeConflictZone`) ceden también a los NPC, con el mismo criterio que al participante (motivo `ciclista_npc_cruce`).
- **Peatones:** los esquivan con la fuerza social como al participante.
- **Cantidad:** `npcPer100m` = 2 (17 en el circuito), configurable por repetición. Posiciones iniciales al azar a más de 25 m del participante y 4.8 m entre sí, con `CreateRng(seed, 8000)`.
- **Modelo visual** (`SimBici > Build NPC Cyclists`, `NpcCyclistBuilder.cs`): 6 prefabs en `AssetsLab/Cyclists`, cada uno con la bici del participante (`VintageBike`) y un avatar Rocketbox de los peatones sin `Animator`. `NpcCyclistRider` lo posa por código: torso inclinado hacia el manubrio, piernas a los pedales con IK de dos huesos (los pies giran a 4.2 m por vuelta de pedal) y manos a los puños. Los pedales de la malla no giran (vienen unidos al cuadro). Las ruedas giran según la velocidad. Raíz con Rigidbody cinemático y caja de choque en la capa `Cyclist`.
- **Registro:** `cyclists_start` (count, per_100m, loop_m, lines, crossings, car_points), `cyclist_npc_pass` (el participante adelanta a un NPC: npc, min_lateral_m, rider_speed_mps, npc_speed_mps, npc_desired_mps) y `cyclist_npc_follow` (el participante va detrás de un NPC a menos de 10 m: npc, duration_s, min_gap_m, mean_rider_speed_mps). En `_meta.txt`: `npc_cyclists_per_100m`, `npc_cyclists_params` y la velocidad deseada y posición inicial de cada uno.

---

## 13. Adelantamiento al ciclista (T4)

**Decisión de Bernardo:** se aplica el **mismo modelo en todas las calles**, con o sin ciclovía (opción «a»).

### 13.1 Situación antes de T4

Los autos nunca se desplazaban lateralmente.

- **Bici por la ciclovía o junto a la solera:** el auto pasaba sin maniobra. La distancia manubrio–auto la fija la geometría:

  | Dónde va la bici | Distancia |
  |---|---|
  | Ciclovía del circuito | 1.76–1.82 m |
  | Berma interior del anillo (desde A2) | ~2.25 m por geometría [VERIFICAR con `OvertakeMonitor`] |
  | Calle x = 4 | ~2.0 m |
  | Calle x = −60 | ~2.3 m |
  | Calle x = 60 (quitada en E1) | ~2.5 m |

- **Bici dentro del carril:** el auto la seguía y no la adelantaba nunca.

### 13.2 Distancia lateral objetivo

Se sortea una vez por encuentro auto–ciclista, de una lognormal ajustada a Beck et al. (2019):

$$
D = \operatorname{clamp}\left(\tilde D\, e^{\sigma z},\ 0.5,\ 3.0\right)\ \text{m},\qquad z\sim N(0,1)
$$

$$
\tilde D = 1.73\ \text{m},\qquad \sigma = \frac{\ln(Q_3/Q_1)}{2\cdot 0.6745} = \frac{\ln(2.24/1.37)}{1.349} \approx 0.3645
$$

- La mediana, el rango intercuartil y los límites son configurables en `TrafficManager`, para manipularlos por condición.
- Con este recorte, aprox. 6.5 % de los sorteos queda en 3.0 m.
- La distancia se mide **desde el extremo del manubrio hasta el costado del auto**.
- **Medio ancho del manubrio:** *w*m/2 = 0.2845 m (manubrio de 0.569 m medido en el modelo 3D de la bici; hasta el 2026-11-06, 0.274 m con la BMX). **[VERIFICAR]** con la bicicleta real.
- Generador propio: offset 2000 ([8](#8-reproducibilidad)).

### 13.3 Geometría y espacio disponible

Posiciones laterales respecto del eje del carril del auto, + = derecha. *l*b es la posición del ciclista y *w*a el ancho del auto (1.85 m).

**Posición lateral requerida del eje del auto** para pasar por la izquierda del ciclista a distancia *D*:

$$
L^* = l_b - \frac{w_m}{2} - D - \frac{w_a}{2}
$$

Si *L*\* ≥ 0, la geometría ya da la distancia y **no hay maniobra** (caso típico en la ciclovía).

**Espacio lateral** (`SimBici > Analyze Lane Room`): para cada carril se mide la distancia a la solera izquierda y se identifica el carril paralelo en sentido contrario (si lo hay). El auto usa, en orden:

| Maniobra | Límite de la posición del eje del auto | Condición |
|---|---|---|
| `in_lane` | \|*L*\*\| ≤ *e*/2 − *w*a/2 − 0.1 m (*e* = distancia entre ejes de carriles, 4.16 m en el anillo; ancho del carril en sentido único) | Ninguna |
| `one_way` | \|*L*\*\| ≤ *d*solera,izq − *w*a/2 − 0.3 m | Calle de sentido único |
| `opposing` | \|*L*\*\| ≤ *e* | Calle de doble sentido y brecha con el tráfico de frente |
| `partial` | Lo máximo que permite su carril o su calle | No hay brecha, pero la bici va **fuera** de la trayectoria del auto (ciclovía) |
| Seguir | — | No hay brecha y la bici va **dentro** del carril: la sigue con el IDM y reevalúa en cada paso |

**Brecha con el tráfico de frente.** Se exige

$$\mathrm{TTC}_{frente} \ge \max\!\left(5\ \text{s},\ t_{pasada} + 2\ \text{s}\right)$$

basado en Rasch et al. (2020), que observaron 5–7.5 s. La duración estimada de la pasada es

$$
t_{pasada} = \frac{g + L_a + L_b + 3}{\max(v_{0} - v_{b,\parallel},\ 1)} + \frac{T}{r(v)} + T
$$

*g* es la distancia al ciclista; *L*a y *L*b los largos del auto y la bici; *T* la duración de la maniobra lateral y *r*(*v*) su ritmo ([13.5](#135-maniobra-lateral)).

El tiempo a colisión es TTC = *d*/(*v* + *v*frente), donde *d* es la distancia longitudinal al primer auto que viene de frente (rumbo opuesto, a ±2.5 m del eje del carril contrario, hasta 200 m), medida en planta.

### 13.4 Cuándo el ciclista es obstáculo

La regla depende del modo y del estado de la maniobra. *c*(*L*) es la distancia lateral libre entre el costado del auto (en la posición *L*) y el extremo del manubrio.

**Modo `Disabled`:** la bici es obstáculo si va dentro del carril (|*l*b| ≤ ancho/2 + 0.3 m), como antes de T4.

**Modo `Free`:**

| Estado del auto | La bici es obstáculo si… |
|---|---|
| Sin maniobra | Va dentro del carril, o *c*(*L*) < 0.5 m |
| Desplazándose o desplazado | *c*(*L*llegada) < *D* − 0.05 m (con `partial`: < *c*(*L*destino) − 0.05 m). **No la pasa hasta tener la distancia planificada.** *L*llegada es la posición lateral que tendrá el auto al alcanzar la bici (ver abajo). Si la bici está detenida, basta *D* = 1 m |
| Volviendo al centro, con la bici todavía adelante | min(*c*(*L*), *c*(*L*destino)) < 0.5 m |

**Anticipación de la maniobra (2026-10-13).** Como la maniobra avanza con el avance del auto ([13.5](#135-maniobra-lateral)), evaluar la distancia lateral *actual* trababa la situación: un auto detenido detrás de la bici no podía correrse sin avanzar, ni avanzar sin haberse corrido. Pasaba, por ejemplo, después de un semáforo o de un reinicio tras choque. Ahora se evalúa la posición que tendrá el auto al llegar a la bici:

$$L_{llegada} = L_0 + \Delta y\, Q\!\left(x + \max\!\left(0,\ g - \frac{v^2}{2b}\right) \frac{dx}{ds}\right)$$

donde *g* es la distancia hasta la bici y *dx*/*ds* = ẋ/*v* (a baja velocidad, 1/*L*min). Solo cuenta el tramo que excede la distancia de frenado cómodo (*b* del conductor), así que si el plan no alcanza, el auto todavía puede detenerse. **Bici detenida en el carril (corregido el 2026-10-13).** En una calle de doble sentido los autos casi nunca la adelantaban y se quedaban atrás, sobre todo cerca de un semáforo. Había tres causas, todas del acople de ese día:

1. El tiempo de la maniobra para el TTC con el tráfico de frente se estimaba con la velocidad *actual*. Para un auto detenido daba ~50 s, así que nunca encontraba brecha. Ahora se usa la velocidad de salida, de al menos 3 m/s.
2. El auto seguía a la bici *t*follow antes de decidir y en ese tiempo quedaba pegado a ella, a *s*₀ ≈ 2 m, desde donde ya no puede correrse. Ahora, con la bici detenida, decide de inmediato.
3. Si tiene que esperar (por ejemplo, porque viene tráfico de frente), se detiene a la distancia que necesita para salir después, no a *s*₀:

$$g_{espera} = \min\left(\frac{1.875\,|\Delta y|}{\tan 30^\circ},\ 10\ \text{m}\right)$$

Un auto que de todos modos queda pegado a la bici detenida espera a que avance.

**Seguimiento previo:** si la bici va dentro del carril, el auto la sigue al menos *t*follow antes de adelantar. Ese tiempo se sortea por conductor de N(2.0, 1.0) s recortada a [0.5, 6] s. Además, su velocidad deseada debe superar a la de la bici en más de 1.5 m/s.

### 13.5 Maniobra lateral

**Perfil quíntico** (mínimo jerk) entre la posición inicial y la final:

$$
\frac{y - y_0}{\Delta y} = 10x^3 - 15x^4 + 6x^5,\qquad
|\ddot y|_{max} = \frac{5.7735\,\Delta y}{T^2} \le a_{lat,max} = 1\ \text{m/s}^2
$$

$$
T = \operatorname{clamp}\left(\sqrt{5.7735\,|\Delta y|/a_{lat,max}},\ 2,\ 4\right)\ \text{s}
$$

**Acople con el avance (2026-10-13).** Un auto no puede correrse de lado sin avanzar. Antes, detenido avanzaba la maniobra al 30 % del ritmo y se deslizaba de costado. Además el auto se orientaba siempre con la tangente del carril, así que al adelantar se trasladaba de lado sin girar.

Ahora la maniobra no puede superar un ángulo máximo con el carril. Ese ángulo depende de la velocidad, porque a vuelta de rueda se gira más: va de ψ = 30° detenido (`lowSpeedOvertakeHeadingDeg`) a ψ = 15° desde 5 m/s (`maxOvertakeHeadingDeg`), con variación lineal entre ambos. **[VERIFICAR]** los dos valores. Como la pendiente máxima del quíntico es 1.875·Δ*y*/*L*, la maniobra necesita al menos

$$L_{min} = \frac{1.875\,|\Delta y|}{\tan\psi_{max}}$$

metros de avance. El parámetro *x* avanza con

$$\dot x = \min\left(\frac{1}{T},\ \frac{v}{L_{min}}\right)$$

A velocidad normal manda la duración *T*; a baja velocidad la maniobra se alarga; detenido se congela.

**Orientación.** El auto apunta en la dirección en que se mueve: su rumbo es el del carril más ψ = atan(d*y*/d*s*), con

$$\frac{dy}{ds} = \Delta y\, Q'(x)\, \frac{\dot x}{v}$$

Con *v* → 0 el límite es Δ*y* *Q*′(*x*)/*L*min.

**Secuencia:**

1. **Desplazamiento** hasta *L*\*.
2. **Mantener** la posición mientras pasa al ciclista.
3. **Volver** al centro cuando su parte trasera pasó el frente de la bici por 3 m.

**Abortar (solo `opposing`).** El auto vuelve a su carril si el TTC con el auto de frente cae bajo 2.5 s, **pero solo si todavía alcanza a detenerse detrás de la bici**:

$$g > \frac{v^2}{2\cdot 4} + s_0$$

Si ya va a su lado, completa la pasada. Antes de esta regla, un auto que abortaba al lado del ciclista volvía y lo golpeaba. Los autos que vienen de frente ven al que adelanta por su carril como un obstáculo que se acerca: velocidad del líder = −*v*.

**Ámbito.** No se adelanta dentro de las intersecciones **ni a través de ellas**: si entre el auto y la bici hay un conector, el auto espera. La relación con el ciclista se busca en el carril actual y hasta tres carriles adelante, porque los carriles de una intersección son cortos. Si no se encuentra durante una maniobra, el auto no vuelve hasta haberlo pasado o estar a más de 40 m.

**Terminar antes de la intersección (2026-10-13).** Un adelantamiento que sale del carril (contrario, o lado izquierdo de un sentido único) solo empieza si alcanza a pasar a la bici, recorrer el margen y volver antes del próximo conector:

$$g + L_{auto} + \ell_b + 3 + \max\left(\frac{1.875\,|\Delta y|}{\tan\psi(v_p)},\ v_p T\right) \le d_{interseccion}$$

donde *v*p es la velocidad de pasada: al menos 4 m/s con la bici detenida, o 0.8·*v*₀ con la bici en marcha. Si el auto sigue recto y puede cruzar sin detenerse (prioridad, o semáforo en verde con tiempo de llegar + 2 s), se suman el conector y la salida: puede terminar de volver dentro del cruce. Antes, un auto quedaba detenido en el carril contrario esperando el semáforo y bloqueaba a los que venían de frente.

**TTC con el tráfico de frente (2026-10-13).**

- **Recorrido por el trazado:** se recorre el carril contrario por su trazado, contando los autos que están en él antes de la posición del auto y los que van a entrar a él (su carril siguiente o el subsiguiente es el contrario). La búsqueda en línea recta perdía autos en las curvas y los que salían de una intersección, y se produjo un choque de frente.
- **Tiempo de la maniobra:** la estimación usa la aceleración real desde la velocidad actual:

  $$t = \max\left(\frac{D}{v_{rel}},\ \frac{-v + \sqrt{v^2 + 2 a D}}{a},\ t_{desplazamiento}\right) + T_{vuelta}$$

  Antes suponía que pasaba a la velocidad deseada, abortaba al arrancar detenido y sumaba dos veces el tiempo de correrse.
- **Frenado del que adelanta:** el auto que adelanta por el carril contrario también frena ante cualquiera que venga de frente por su trayectoria (motivo `de_frente`), no solo el de frente ante él.

**Retroceder para salir.** Si un auto quedó pegado a una bici detenida (por ejemplo, porque el ciclista frenó justo delante) y hay espacio detrás, retrocede a 0.8 m/s hasta la distancia que necesita para salir.

**Después de abortar.** Un auto que abortó y quedó detenido con la bici detenida adelante puede volver a decidir desde donde está. Mientras vuelve no puede moverse de lado sin avanzar.

### 13.6 Medición (`OvertakeMonitor`)

`OvertakeMonitor` va en la bici. Una **pasada** empieza cuando un auto en el mismo sentido está detrás del ciclista (entre 2 y 25 m, a menos de 5 m lateral) y termina cuando su frente queda 2 m adelante.

Durante la pasada se mide en cada paso la **distancia mínima real**: desde los dos extremos del manubrio, ubicados en el centro del manubrio del modelo ± *w*m/2, hasta la superficie del collider del auto (`Collider.ClosestPoint`).

- Se descartan las pasadas que nunca estuvieron a menos de 5 m.
- Se descartan los encuentros en curso si la bici salta más de 3 m en un paso (reaparición tras un choque).

| Evento | Contenido |
|---|---|
| `overtake_start` | maneuver, planned_m, expected_m, target_lateral_m, bike_lateral_m, bike_in_lane, gap_ahead_m, car_speed_mps, bike_speed_mps, oncoming_ttc_s, duration_s, lane |
| `overtake_abort` | oncoming_ttc_s, lateral_m, lane |
| `overtake_pass` | source=ambient, vehicle_type, planned_m, **min_real_m**, car_speed_mps, rel_speed_mps (en el punto más cercano), bike_speed_mps, maneuver, oncoming_ttc_s, side, path |

### 13.7 Modo y parámetros

`AmbientOvertakingMode { Free, Disabled }` en `TrafficManager`. Con `Disabled`, los autos siguen a la bici si va dentro del carril y pasan sin desviarse si va por la ciclovía.

| Parámetro | Valor | Fuente / nota |
|---|---|---|
| Mediana de *D* | 1.73 m | Beck et al. (2019) |
| Rango intercuartil de *D* | 1.37–2.24 m | Beck et al. (2019) |
| Recorte de *D* | [0.5, 3.0] m | Plan |
| Medio manubrio | 0.2845 m | Modelo 3D (Vintage Bicycle, desde el 2026-11-06). **[VERIFICAR]** con la bici real |
| *a*lat,max | 1.0 m/s² | Plan |
| Duración de la maniobra lateral | 2–4 s | Plan |
| TTC mínimo con el de frente / margen | 5 s / 2 s | Rasch et al. (2020) |
| TTC para abortar | 2.5 s | Punto de partida |
| Diferencia de velocidad para adelantar | 1.5 m/s | Punto de partida |
| Margen para volver | 3 m | Punto de partida |
| *t*follow | N(2.0, 1.0) s, [0.5, 6] | `DriverProfile`. Punto de partida; calibrar en piloto |

---

## 14. Peatones y pasos peatonales (T6)

**Decisiones de Bernardo:** se usan avatares Microsoft Rocketbox (16); hay pasos con semáforo en todos los brazos de I_NO e I_SO (el paso cebra que había a mitad de la recta norte se quitó el 2026-10-13); la densidad peatonal es configurable.

### 14.1 Avatares

**Fuente:** Microsoft Rocketbox Avatar Library (Gonzalez-Franco et al., 2020; licencia MIT).

**Subconjunto descargado** con `git sparse-checkout`, ~1 GB:

- `Female_Adult_01..08` y `Male_Adult_01..08`: modelo (`Export/*.fbx`) y texturas de color, normales y opacidad del cuerpo y la cabeza;
- 4 animaciones de caminar (`*_walk_neutral_01/02`, carpeta `motextr_xy`). **No son en el lugar:** `Bip01` avanza 1.2–1.6 m por ciclo (ver la animación más abajo);
- 4 animaciones idle (`*_idle_neutral_01`, `*_idle_breathe_01`).

La copia fuente queda en `C:\Lab\Simulacion\ThirdPartySrc\Microsoft-Rocketbox` y lo usado en `Assets/ThirdParty/Rocketbox`, con licencia y `LEEME.txt`.

**Importación** (`RocketboxImportPostprocessor`):

- texturas a 1024 px (originales de 4096) y mapas de normales como NormalMap;
- rig Generic, con el esqueleto común `Bip01`;
- animaciones en bucle.

**Modelo:** una malla de ~8 700 triángulos con 80 huesos.

**Materiales:** Standard del Built-in RP. El pelo y las pestañas usan recorte por alfa (*cutout* 0.5).

**Prefab** (`Assets/AssetsLab/Pedestrians/Ped_*.prefab`):

- `PedestrianAgent`, CapsuleCollider (radio 0.25 m, alto 1.75 m) y Rigidbody kinemático en la capa `Pedestrian`, que el `CollisionDetector` del ciclista ya detecta;
- `Animator` con un controlador Idle/Walk por el parámetro `Speed` (4 variantes: F/M × caminar 01/02);
- `LODGroup` que oculta al peatón cuando ocupa menos del 1.5 % de la altura de pantalla. El modelo no trae niveles de detalle.

**Animación (corregida el 2026-10-13).** En los clips originales el hueso raíz `Bip01` avanza 1.2–1.6 m por ciclo y vuelve de golpe al repetirse. Sumado al avance que da el script, el peatón parecía avanzar y retroceder «con lag».

- **Por qué no se usó *root motion*:** el avatar Generic no tomó el nodo raíz (`hasRootMotion` = falso).
- **Copias en el lugar:** se generan copias de los 4 clips (`Animations/InPlace/*_inplace.anim`). A la posición horizontal (*x*, *z*) de `Bip01` y `MotionExtractionHelper` se le resta la deriva lineal (último − primero)·*t*/*T*; queda el vaivén natural de la marcha.
- **Velocidad propia de cada clip** (avance por ciclo / duración): 1.214, 1.322, 1.012 y 1.348 m/s. La reproducción va a `Animator.speed` = *v* / *v*clip, así los pies no patinan.
- **Verificación en Play:** desplazamiento máximo del hueso raíz respecto del peatón de 0.054 m (antes 1.63 m) y 0 saltos mayores a 0.15 m entre frames en ~150 000 muestras.

### 14.2 Red peatonal (NavMesh)

- **Áreas:** «Vereda» (área 3, costo 1) y «Cruce» (área 4, costo 1.5, para preferir las veredas). La calzada **no es caminable**, así que los peatones ambientales solo cruzan por los pasos peatonales.
- **Geometría:** se usan solo los objetos marcados con `NavMeshModifier`: las 49 veredas de la ciudad (2 359 m de largo útil, sin contar duplicados) y la superficie invisible de cada paso. La superficie del paso entra 0.8 m bajo cada vereda para conectarse.
- **Generación en dos pasadas:**
  1. Solo veredas.
  2. Se buscan los extremos de cada paso donde empieza la vereda en esa malla.
  3. Se generan veredas + pasos.

  Las esquinas de la ciudad son placas de asfalto con colisionador y las veredas no tienen colisionador, así que un rayo no distingue la calzada de la vereda.
- **Resultado:** 511 triángulos (con los pasos en su ubicación nueva), guardados en `Assets/EscenasLab/NavMesh_Peatones_test.asset`.
- **Manzanas aisladas:** hay manzanas que solo se comunican por los 9 pasos, porque la ciudad no tiene otros. Por eso los peatones eligen solo destinos a los que pueden llegar.

### 14.3 Pasos peatonales

`Crosswalk`: rectángulo sobre la calzada, de solera a solera (A → B), de ancho *w*.

**Con semáforo** (8: los 4 brazos de I_NO e I_SO):

- **Ubicación:** entre el fin de la curva de la esquina y la línea de detención, con 3 m de ancho y 1.2 m entre su borde y la línea ([11.8](#118-ajuste-a-las-soleras-líneas-de-detención-pasos-y-postes)). Miden 8.4–12.4 m de largo, el ancho de cada calle. Antes estaban dentro de la esquina, con 11.5–15.3 m.
- **Fase:** siguen la fase peatonal del controlador para el brazo que cruzan ([10.2](#102-fases-peatonales)), con despeje (verde intermitente) de 5 s.
- **Semáforo peatonal visual:** poste con caja y dos lentes con halo a cada lado. Muestra rojo fijo, verde fijo o verde intermitente a 2 Hz.

**Paso cebra:** había uno en x = −28 m sobre la recta norte. **Se quitó el 2026-10-13** a pedido de Bernardo, porque quedaba casi junto al semáforo de I_NO. Las reglas de paso cebra siguen implementadas por si se agrega uno en otro lugar.

**Pintura:** franjas de 0.5 m cada 1.0 m, paralelas al tránsito.

**Registro en los carriles:** al iniciar, cada paso calcula dónde lo cruza cada carril de autos (intersección del carril, muestreado cada 0.5 m, con el eje del paso) y se registra en ese carril con su distancia *s* y su coordenada *u* sobre el paso.

### 14.4 Peatones ambientales (`PedestrianManager`)

**Cantidad:**

$$N = \operatorname{round}\left(\rho \cdot \frac{L_{vereda}}{100}\right)$$

*ρ* = `pedestriansPer100m` (configurable por condición; 2 por defecto, lo que da 47 peatones) y *L*vereda = 2 359 m.

**Aparición:** al iniciar, en puntos al azar de las veredas y a más de 25 m del ciclista. **Nunca aparecen ni desaparecen a la vista.**

**Puntos al azar (desde el 2026-11-09).** Se sortean **uniformes sobre la superficie de vereda**: un triángulo del NavMesh del área «Vereda», con probabilidad proporcional a su área, y un punto uniforme dentro de él. Antes se sorteaban en la caja que envuelve cada vereda, ponderada por su largo. En las veredas curvas del anillo esa caja es casi toda vacía, así que los puntos se pegaban a los bordes y la ocupación quedaba dispareja.

**Velocidad de marcha** (Knoblauch et al., 1996), sorteada por peatón:

$$v \sim N(1.35,\ 0.20^2)\ \text{m/s, recortada a } [0.9,\ 1.8]$$

**Destinos:** un punto de vereda al azar entre 30 y 200 m. El camino se calcula con `NavMesh.CalculatePath` (veredas y cruces). Al llegar, con probabilidad 0.3 se queda quieto entre 2 y 8 s; si no, elige otro destino.

- **Cruces (desde el 2026-11-09):** un destino cuyo camino pasa por la calzada de un paso peatonal se acepta con probabilidad `crossingProbability` = 0.35 [VERIFICAR]; si no, se prueba otro (hasta 10 intentos, un sorteo por intento).
- **Por qué:** solo hay 8 pasos peatonales, todos en las dos intersecciones con semáforo, y las manzanas solo se conectan por ahí, así que antes casi todo viaje terminaba en esos pasos. Con este filtro los amontonamientos bajan, aunque la proporción de peatones cerca de los pasos cambia poco ([17.2](#172-pruebas-de-simulación)).
- Para repartirlos más habría que agregar pasos peatonales en otras esquinas (decisión pendiente).

**Movimiento: modelo de fuerza social (2026-10-13).** Antes era cinemático (seguir las esquinas a velocidad constante) y los peatones no se esquivaban entre sí. Ahora, en cada `FixedUpdate`, cada peatón tiene una velocidad **v** que cambia con una aceleración (Helbing & Molnár, 1995):

$$\mathbf a_i = \frac{v_i^0 \mathbf e_i - \mathbf v_i}{\tau} + \sum_j \mathbf f_{ij} + \mathbf f_{i,bici} + \sum_k \mathbf f_{i,auto}$$

- **Impulso:** hacia la esquina siguiente del camino, con τ = 0.5 s.
- **Repulsión entre peatones:** especificación «elíptica II» (Johansson, Helbing & Shukla, 2007), que **anticipa** con la velocidad relativa:

  $$\mathbf f_{ij} = A\, e^{(r_{ij} - b_{ij})/B}\, \frac{|\mathbf d| + |\mathbf d - \mathbf y|}{2 b_{ij}}\, \frac{1}{2}\left(\frac{\mathbf d}{|\mathbf d|} + \frac{\mathbf d - \mathbf y}{|\mathbf d - \mathbf y|}\right) w(\varphi)$$

  donde:
  - $\mathbf d = \mathbf x_i - \mathbf x_j$ y $\mathbf y = (\mathbf v_j - \mathbf v_i)\,\Delta t_a$;
  - $b_{ij} = \tfrac12\sqrt{(|\mathbf d| + |\mathbf d - \mathbf y|)^2 - |\mathbf y|^2}$, acotado a ≥ 0.05 m;
  - $r_{ij}$ es la suma de radios;
  - $w(\varphi) = \lambda + (1-\lambda)(1+\cos\varphi)/2$ es la anisotropía (lo que está adelante pesa más).

  Se agrega una componente tangencial hacia la derecha, κ|**f**|max(0, cos φ), para lo que viene de frente: con esa preferencia por esquivar a la derecha se evitan los bloqueos simétricos. Si un encuentro es exactamente de frente y en línea, los dos vectores unitarios se anulan y se usa la dirección directa.
- **Por qué la versión elíptica:** la circular original no impide que dos peatones que se encuentran de frente se superpongan a velocidad de marcha. Lo comprobé en simulación: con A = 2.1 m/s² y B = 0.3 m, la distancia mínima entre centros fue de 0.20 m.
- **Parámetros:** A = 3 m/s², B = 0.3 m, Δ*t*a = 1 s, λ = 0.3, κ = 0.3 y |**v**| ≤ 1.3 *v*⁰. Se eligieron por simulación: de frente, cruzándose y frente a un peatón detenido, la distancia mínima queda en 0.7–0.8 m y nadie se traba. **[VERIFICAR]** con una calibración publicada.
- **Ciclista:** se trata como otro agente, de radio 0.6 m y con su velocidad.
- **Autos:** junto al cruce, la repulsión se calcula desde el punto más cercano de su rectángulo.
- **Esperar o ceder:** al esperar el semáforo o ceder al ciclista o a un auto, la velocidad deseada es 0, pero el modelo igual los separa. Quienes esperan en la cuneta abren paso a los que vienen cruzando: el que cruza siente ×0.3 la repulsión de los que esperan, y el que espera siente ×2 la de los que cruzan.
- **Sobre lo caminable:** tras integrar, se lanza un rayo sobre el NavMesh desde la posición actual. Si cruza un borde, el peatón se detiene en él y se desliza a lo largo, quitando la componente de velocidad hacia el borde.
  - Ajustar al punto más cercano del NavMesh fallaba en la rampa del paso junto a la vereda: el punto más cercano en 3D quedaba atrás y el peatón retrocedía. Los cruces llegaron a tardar 74 s.
  - Fuera de su turno, el peatón no puede pisar la calzada de un paso.
- **Camino:** la esquina se da por alcanzada a 0.5 m. Si el peatón ya ve la esquina siguiente sin obstáculos en el NavMesh, salta la actual. Si queda trabado más de 4 s queriendo avanzar, recalcula el camino.
- **Determinismo:** no hay azar. Se recorre en el orden fijo de la lista, con una grilla espacial de 4 m.
- **Por qué no `NavMeshAgent`:** se sigue sin usar, porque su esquive no es determinista y corre en `Update`.

**Ceder al ciclista:** el peatón se detiene si tiene al ciclista a menos de 2.5 m adelante y a menos de 1 m de su línea. Los peatones scriptados no ceden. **Desde E5**, si la bici va por la vereda el peatón no se detiene: sigue caminando y la esquiva con la fuerza social (si no, todos quedarían detenidos frente a ella).

**Estados** (para el registro de T7): walking, idle, waiting_signal, waiting_zebra, crossing, yielding_bike, yielding_car, scripted.

### 14.5 Reglas de cruce

**Peatón, paso con semáforo.** Empieza a cruzar solo con «caminar» y si alcanza a terminar antes del rojo peatonal:

$$t_{caminar,rest} + t_{despeje} \ge \frac{\ell_{cruce}}{v}$$

**Peatón, paso cebra.** La ley le da preferencia, pero no se lanza frente a un auto que no alcanza a frenar. Empieza si, para cada auto que se acerca por un carril que cruza el paso:

$$d \ge \frac{v_a^2}{2b} + s_0 \quad\lor\quad \frac{d}{v_a} > 4\ \text{s} \quad\lor\quad v_a < 0.3\ \text{m/s}$$

con *b* = 2.5 m/s². Un auto que ya está sobre el paso lo bloquea.

**Auto frente a un paso.** Se detiene con el frente 1.5 m antes del borde del paso (el obstáculo se corre *s*₀ − 0.5 m, como en las líneas de detención) si:

- hay un peatón sobre el paso a menos de (ancho del carril/2 + 2 m) de su franja; o
- hay un peatón sobre el paso **fuera** de esa franja que camina hacia ella y llegaría antes de que el auto termine de pasar, con 2 s de holgura:

  $$\frac{|u_p - u_c| - (w_c/2 + 1)}{v_p^{\to}} \le \frac{\max(d,0) + 1 + w + L_{auto}}{\max(v,1)} + 2$$

  donde *v*p→ es la componente de la velocidad del peatón hacia la franja;
- (solo paso cebra) hay alguien esperando en la cuneta y el auto puede detenerse cómodamente con su propia *b*.

**Bici atravesada en el carril.** Para saber si la bici está «en el carril», ahora se usa lo que ocupa a lo ancho del carril según su orientación:

$$a = \max\left(m_h,\ \frac{\ell_b}{2}\,|\sin\theta| + m_h\,|\cos\theta|\right)$$

con *m*h el medio ancho del manubrio, ℓb el largo de la bici y θ el ángulo entre la bici y el carril. Antes solo se miraba el punto del ciclista: con la bici atravesada (por ejemplo, detenida sobre un paso), la rueda delantera podía quedar ~0.9 m dentro del carril sin que el auto la viera. La distancia lateral de los adelantamientos usa el mismo *a*.

**Corrección del 2026-10-13 (atropello en el paso cebra).** Hubo tres fallas:

- un auto cuyo frente ya había pasado 0.5 m su punto de detención dejaba de mirar a los peatones del paso, y uno detenido «muy encima» arrancaba con el peatón todavía cruzando;
- solo se cedía a los peatones a menos de 2 m de la franja, sin mirar si iban hacia ella;
- el peatón calculaba si el auto alcanzaba a frenar hasta el borde del paso, no hasta donde el auto realmente se detiene.

Ahora:

- el auto evalúa el paso hasta que su frente sale por el otro borde y cede según el tiempo de llegada del peatón a su franja;
- el peatón exige que el auto pueda frenar 1.5 m antes del borde;
- el peatón que cruza **espera si un auto quedó en su camino** (estado `yielding_car`).

**Interbloqueo auto–peatón (corregido el mismo día).** Con la regla anterior, un auto que ya estaba sobre el paso esperaba a los peatones de su franja, y esos peatones lo esperaban a él: ninguno avanzaba. Ahora un auto que ya está sobre el paso solo se detiene por un peatón **justo delante de su frente** (hasta 3 m adelante y medio ancho + 0.6 m a cada lado). Los que quedan a su costado lo esperan, el auto termina de pasar y libera el paso.

**No quedar detenido sobre el paso.** Al entrar a una intersección, el auto exige espacio a la salida para quedar entero **pasado** el paso peatonal de salida (borde + largo + *s*₀), no solo su largo. Si no lo hay, espera en su línea (motivo «bloqueo»).

**Altura al cruzar.** El camino del NavMesh une las veredas (~0.2 m) en línea recta, y los peatones cruzaban a 0.225 m sobre el asfalto. Ahora, sobre la calzada del paso, caminan a la altura del asfalto, medida con un rayo al iniciar. En la vereda toman la altura del NavMesh.

En los pasos con semáforo esto hace que los autos que giran cedan a los peatones que cruzan con «caminar», y que nadie arranque con un peatón todavía en el paso.

**Peatón en la calzada fuera de un paso** (cruce scriptado). Se proyecta sobre los carriles cercanos (prefiltrados por la caja envolvente de cada carril) y cuenta como obstáculo detenido si está a menos de (ancho/2 + 0.8 m) del eje.

### 14.6 Eventos de peatones (manipulación experimental)

`PedestrianEvent` se ubica en un punto de la red del ciclista (tramo + *s*). Se dispara según el tiempo de llegada del ciclista a ese punto:

$$\mathrm{TTA} = d/v_b$$

donde *d* es la distancia sobre la red, incluidos los tramos de llegada hasta 200 m antes. **El peatón scriptado no esquiva al ciclista.** Hay dos eventos de ejemplo, desactivados, que se activan por condición.

**Pasada cercana (`NearPass`).** Con TTA ≤ 10 s aparece un peatón que camina de frente hacia el ciclista, paralelo a su camino. Su posición lateral respecto del eje del camino es

$$l_p = l_{ciclista} \pm \left(\frac{w_m}{2} + D_p + r_p\right)$$

con *D*p = 0.5, 1.0 o 2.0 m (zonas proxémicas) y *r*p = 0.25 m. Mientras está a más de 8 m del ciclista ajusta esa línea a la posición lateral actual del ciclista, a 0.6 m/s como máximo; en los últimos 8 m la mantiene fija.

**Cruce fuera del paso (`Jaywalk`).** Con TTA ≤ 15 s aparece un peatón esperando en la cuneta, a 3.5 m del camino del ciclista. Cuando el TTA cae a *t*\* ~ U(3, 4) s, sorteado con semilla, cruza en línea recta y perpendicular. Mientras está en la calzada, los autos lo ven ([14.5](#145-reglas-de-cruce)).

**Medición:** distancia mínima real desde los extremos del manubrio hasta la cápsula del peatón (distancia en planta − radio). No se mide mientras la bici está congelada por un reinicio tras choque.

| Evento | Contenido |
|---|---|
| `pedestrians_start` | count, per_100m, sidewalk_m, crosswalks |
| `pedestrian_event_start` | type, planned_m o t_target_s, tta_s, cyclist_speed_mps, pedestrian_speed_mps, side, path |
| `pedestrian_event_pass` | type, planned_m, **min_real_m**, cyclist_speed_at_min_mps, rel_speed_at_min_mps, path |

**Al terminar**, el peatón pasa a ser ambiental. Si quedó fuera de las veredas, desaparece cuando está a más de 25 m detrás del ciclista.

### 14.7 Parámetros

| Parámetro | Valor | Fuente / nota |
|---|---|---|
| Densidad *ρ* | 2 peatones / 100 m (configurable) | Por condición |
| Velocidad de marcha | N(1.35, 0.20) m/s, [0.9, 1.8] | Knoblauch et al. (1996) |
| Velocidad nominal de la animación | 1.3 m/s | Ajuste visual |
| Destinos | 30–200 m | — |
| Pausa | p = 0.3, 2–8 s | — |
| Despeje peatonal | 5 s | `IntersectionController`. **[VERIFICAR]** con la norma (largo del cruce / 1.2 m/s) |
| Brecha del peatón en el paso cebra | 4 s | Punto de partida |
| *b* para el paso cebra | 2.5 m/s² | Punto de partida |
| Ceder al ciclista | 2.5 m adelante, 1 m lateral | — |
| Pasada cercana *D*p | 0.5 / 1.0 / 2.0 m | Plan (zonas proxémicas) |
| Disparo del cruce fuera del paso | *t*\* ~ U(3, 4) s | Plan |

---

## 15. Registro de datos

`ExperimentLogger` escribe en `Documentos/SimBici/Logs/<participante>_<condición>_<fecha>`. Todos los números usan `CultureInfo.InvariantCulture` (punto decimal).

| Archivo | Contenido |
|---|---|
| `_meta.txt` | Participante, condición, escena, inicio UTC, versión de Unity, Δt, largo de la red del ciclista |
| `_continuous.csv` (90 Hz) | `t_session, t_unity, tick, pos_x, pos_y, pos_z, yaw_deg, speed_mps, steer_phys_deg, steer_eff_deg, yaw_rate_dps, route_dist_m, lateral_offset_m, off_route, input_source, route_path` |
| Columnas extra de `_continuous.csv` (desde E5) | `ped_nearest_id, ped_nearest_m, ped_clearance_m`: peatón más cercano al ciclista, distancia entre centros en planta y holgura entre su cuerpo y el extremo del manubrio (medio ancho 0.3 m) |
| `_events.csv` | `t_session, t_unity, type, source_id, detail, rider_x, rider_z, route_dist_m, lateral_offset_m, route_path`. `detail` = `clave=valor;clave=valor` |

**Catálogo de eventos de tráfico:**

| Evento | Detalle |
|---|---|
| `traffic_start` | seed, od_source, od_total_vph, lanes, spawners, intersections, vehicles_after_warmup, warmup_s (hasta E2: flow_multiplier y target_vehicles en vez de od_*) |
| `od_matrix` (uno por par, al iniciar) | from, to, mean_vph, sd_vph, sampled_vph, source. También en `_meta.txt` (`od_C2_C3=mean=...;sd=...;sampled=...`) |
| `od_flow` (cada 60 s, uno por par) | from, to, sampled_vph, generated, generated_vph, arrived, origin_pending, origin_dropped, elapsed_s. Cuenta desde el fin del precalentamiento |
| `od_error` | source: la matriz no se pudo leer o no calza con los nodos; no se genera tráfico |
| `route_choice` (por auto, si el par tiene más de una ruta) | pair, vehicle_type, chosen, route, times_s (tiempo de cada ruta), probs |
| `route_share` (cada 60 s, por par con más de una ruta) | pair, routes, time_s, prob, chosen_total, share_total, chosen_last, free_time_s |
| `traffic_level` (cada 30 s, hasta el 2026-11-25) | vehicles, target, exit_share, flow_multiplier. Lo publicaba `RingExitController`, que se quitó en E1 |
| `signal_phase` | approach, phase, time_to_change_s, cycle_s, t_signal_s, reason (start/change) |
| `traffic_deadlock` | lane, next, waited_s, reason, waiting_vehicles, resolution |
| `cyclist_wait_start` / `_end` | intersection, approach, phase, time_in_phase_s, time_to_change_s, speed_mps, dist_to_line_m, stopped_before, wait_s. En los pasos del camino por la vereda, además signal=pedestrian y crosswalk |
| `cyclist_stopline_cross` | Ídem |
| `cyclist_intersection_exit` | intersection, approach, movement, exit_path, phase_at_cross, time_in_intersection_s, speed_mps |
| `cyclists_start`, `cyclist_npc_pass`, `cyclist_npc_follow` | Ciclistas NPC ([12.4](#124-ciclistas-npc-en-la-ciclovía-e6)) |
| `trial_start` | participant, repetition, repetitions, seed |
| `trial_end` | reason (meta/manual), completed, repetition, repetitions, route (vereda/berma/ciclovia/mixto/ninguno), first_route, travel_time_s, total_time_s, distance_m, dist_vereda_m, dist_berma_m, dist_ciclovia_m, mean_speed_mps, stops, crashes |
| `route_resync`, `off_route_start` / `_end`, `route_finished` | Seguimiento del ciclista |
| `overtake_start`, `overtake_abort`, `overtake_pass` | Ver [13.6](#136-medición-overtakemonitor) |
| `pedestrians_start`, `pedestrian_event_start`, `pedestrian_event_pass` | Ver [14.6](#146-eventos-de-peatones-manipulación-experimental) |

---

## 16. Estado, pendientes y limitaciones

| Fase | Estado |
|---|---|
| 0: auditoría y compilación de T1 | Terminada |
| T2: semáforos | Terminada |
| T3: giros y derecho de paso | Terminada |
| T4: adelantamiento ambiental | Terminada; falta la prueba en el visor |
| T5: adelantamientos scriptados | Pendiente (se dejó para después de T6, por decisión de Bernardo) |
| T6: peatones | Terminada; falta la prueba en el visor |
| A1: vehículos (autos Quaternius y bus rojo) | Terminada; falta la prueba en el visor |
| A2: ambientación de Santiago y ciclovía del anillo | Terminada; falta la prueba en el visor |
| Modelos propios para publicar (bici y semáforos CC BY) | Terminada; falta la prueba en el visor |
| T7: medición y logging de agentes | Pendiente |
| T8: integración con el experimento | Pendiente |

**Limitaciones conocidas:**

- **Capacidad de los PARE.** Un acceso con PARE de la calle x = 4 pasa del orden de **300 veh/h** con el tráfico actual del circuito, por la teoría de brechas. En niveles altos se forman colas ahí, aunque la cantidad total se mantiene en el objetivo.
- **Escena en binario.** `test.unity` sigue en serialización binaria aunque el proyecto está en *Force Text*; probablemente por las mallas y el terreno embebidos.
- **Pipeline de render.** El proyecto usa Built-in RP. Los halos de los semáforos son una solución propia.
- **Valores por verificar:** amarillo según la norma chilena, brechas críticas del HCM y ancho del manubrio real.
- **Tráfico de frente en las curvas.** El TTC con el auto de frente se mide en planta con la dirección del carril en la posición del auto, así que en curvas cerradas puede subestimar o perder un auto lejano. El aborto con margen y la reacción de los autos de frente cubren ese caso.
- **Distancia lateral fija en la maniobra.** El auto ambiental no corrige su posición si el ciclista se mueve lateralmente durante la pasada. La distancia real queda registrada igual (`min_real_m`). El ajuste continuo es para los adelantamientos scriptados (T5).
- **Bici detenida dentro del carril.** Un auto detenido justo detrás ya no puede correrse de lado (la maniobra está acoplada al avance), así que espera a que la bici avance. Si se detuvo con espacio adelante, se corre mientras avanza despacio, con un ángulo de hasta 15°.
- **Marcas de la ciudad.** Las líneas segmentadas transversales de la textura de las calles no coinciden con los pasos y las líneas nuevas. Desde A2 ya no hay segmentos de carril sobre los pasos peatonales.
- **Decoración sin colliders.** El mobiliario (A2) no tiene colliders: la bici lo atraviesa si sube a la vereda. Si hace falta, se agregan en la capa `StaticObstacle`.
- **Líneas de la ciclovía.** Son `LineRenderer` como las del pack, así que no entran en el agrupamiento estático: suman unos 25 lotes de dibujo.
- **Cadencia de un clip.** El clip `m_walk_neutral_01` es lento (1.01 m/s): para un peatón rápido (1.7 m/s) se reproduce a ×1.7.
- **Semáforo peatonal simple.** Usa lentes de color, sin el pictograma del peatón.
- **Pasada cercana a la vista.** El peatón aparece unos 10 s antes del encuentro (~13 m más allá del punto del evento) y podría verse aparecer si la vista está despejada.
- **Rendimiento con peatones.** Con 60 autos y 47 peatones, el Editor marca 12.1 ms por frame (6.0 ms del hilo principal), sobre el objetivo de 11.1 ms. Hay que medirlo en el visor.
- **Herramientas que dependen de otras.** Orden al cambiar la geometría (actualizado en E1):
  1. `Build Pedestrian Setup`, si cambiaron las veredas: `Fit Intersections To Curbs` mide las soleras en el NavMesh de peatones, y con uno viejo mide las esquinas que ya no están.
  2. `Align Lanes To Curb`, que incluye `Smooth Lanes`.
  3. `Fit Intersections To Curbs`, o `Generate Intersection Lanes`.
  4. `Generate Cyclist Network`.
  5. `Analyze Lane Room`.
  6. `Build Ring Bike Lane`, que regenera la red del ciclista, y `Decorate City`, que termina con `Build Pedestrian Setup`.
  7. `Place Parked Cars`, que también regenera la red del ciclista.
  8. `Validate Network` (`NetworkValidator.cs`): nombres únicos, conexiones válidas, carriles sin entrada o sin salida fuera de los nodos y rutas por par origen–destino. No cambia nada.
- **Las herramientas solo miden el suelo (desde el 2026-11-25).** Las que buscan la solera con rayos verticales (`Align Lanes To Curb`, `Generate Cyclist Network`, `Analyze Lane Room`, `Build Ring Bike Lane`, `Decorate City`, `Build Pedestrian Setup`, `Place Parked Cars`) tomaban el primer collider que tocaba el rayo. Desde que existen los autos estacionados (2026-11-09), un auto estacionado se leía como la solera: en E1, `Align Lanes To Curb` corrió 2–2.3 m los tres carriles interiores con autos estacionados a su derecha. Se detectó y se corrigió antes de seguir: ahora todos los rayos usan solo la capa `Ground`. Las herramientas no se habían corrido entre el 2026-11-09 y E1, salvo `Place Parked Cars` sobre la red del ciclista.
- **Capacidad del PARE de C2.** En la prueba de E1 (9 min simulados) hubo un `traffic_deadlock`: un giro a la izquierda desde C2 esperó 20 s una brecha en el anillo y entró por la regla de antibloqueo. **Medida en E2:** con 460 veh/h saliendo de C2 (casi todos doblando a la derecha), 0 llegadas descartadas, cola virtual vacía y como máximo 7 autos en el acceso. Alcanza.
- **Capacidad de las entradas (medida y calibrada el 2026-11-25).** Con 700 veh/h pedidos en C2 y 650 en C4 entraban ~650 y ~490 veh/h, y alargar las entradas no lo cambió. Se encontraron cuatro causas y se corrigieron:
  1. **No quedar sobre un paso peatonal (`paso_libre`):** un auto se detenía antes del paso si el de adelante iba a menos de 1.5 m/s, aunque estuviera arrancando. En cada verde cada auto se detenía en la línea. Ahora solo si el de adelante además no acelera (> 0.3 m/s²).
  2. **Espacio a la salida con un paso peatonal (`bloqueo`):** se exigía el espacio ya libre detrás del paso. Ahora alcanza si el de adelante va a más de 2 m/s y, aunque frene cómodo o se detenga detrás de su líder, va a dejar ese espacio.
  3. **IDM:** *T* de 1.3 a 1.0 s ([5.2](#52-heterogeneidad-de-conductores-driverprofile)).
  4. **PARE:** la detención cuenta bajo 1.0 m/s a menos de 3 m de la línea (antes < 0.3 m/s; el auto se arrastraba ~1 s más).
  - **Resultado:** C4 descarga cada 1.6–2.3 s en verde (antes 3.0–3.6 s; ~600–720 veh/h con 650 pedidos). El PARE de C2 deja salir un auto cada 4.1–4.5 s (antes 5.8 s; ~830 veh/h). Con la matriz por defecto, cero autos esperando fuera en las dos entradas (antes hasta 27 en C4).
  - **Queda:** el PARE sigue ~1 s más lento que el tiempo de seguimiento del HCM (3.3 s para un giro a la derecha desde un PARE **[VERIFICAR]**). El resto es el avance de la cola con *a* = 1.5 m/s², que no se cambió porque afecta todo el tráfico. Un verde también baja cuando un auto que dobla a la derecha espera a los peatones del cruce paralelo (un solo carril): es real.
- **Capacidad del PARE de C2 (medida en E3).** Con 900 veh/h pedidos de C2 a C3 entraron ~620 veh/h; 30 autos quedaron en la cola virtual y se descartaron 37 llegadas en 13 min. Ver el punto anterior.
- **El reparto de rutas casi no depende de la congestión.** Con estos flujos el anillo está lejos de su capacidad (1 800 veh/h por carril) y el cuello de botella real, el PARE de C2, es común a las dos rutas de C2 → C3. El reparto (93/7) lo fijan los semáforos y los giros de la ruta oeste y β. Con 900 veh/h de C2 a C3 el reparto no se movió. **[DECISIÓN pendiente]** si el experimento necesita más autos por la curva oeste.
- **Tiempo del Editor.** Al entrar en Play, el precalentamiento bloquea el hilo principal unos segundos.

---

## 17. Validación

### 17.1 Tests automáticos (EditMode): 100 de 100 pasan (2026-11-25, E3)

Desde E3: tiempo de llegada con frenado anticipado (`TrafficRulesTests`); BPR, logit (fórmula del dibujo, estabilidad), capacidad HCM, demora de semáforo y selección de rutas (`RouteChoiceModelTests`); catálogo de rutas sin repetir intersección y con el filtro del bus (`VehicleMixTests`, en lugar del test de `RoutePlanner`).

Desde el 2026-11-13 hay además tests de la bici (filtro 1€ y paquetes del Arduino, `BikeSignalTests`; respuesta de dirección, `SteeringResponseTests`) y, desde E2, de la matriz origen–destino (`OdMatrixTests`: lectura, validación de pares, media y sd del sorteo con N = 20 000, nunca negativa, misma semilla → misma matriz, reparto de destinos) y de la ruta más rápida (`RoutePlanner`, en `VehicleMixTests`, que reemplaza al test de la elección por pesos). La tabla siguiente es la de T2–T6:

| Grupo | Tests |
|---|---|
| IDM | Equilibrio *s₀* + *vT* con aceleración ≈ 0; estabilidad del equilibrio; camino libre a *v₀*; frenado de emergencia acotado a 9 m/s² |
| Integración balística | Detención dentro del paso (avance *v*²/(2\|*a*\|)); nunca velocidad ni avance negativos (10 000 casos aleatorios); auto detenido sigue detenido |
| Determinismo | Misma semilla → mismos tiempos de llegada; offset distinto → secuencia distinta; intervalos ≥ mínimo y media 3600/*q* (±3 %, N = 20 000); misma semilla → mismos conductores |
| Semáforos | Largo del ciclo; secuencia y duraciones; nunca dos ejes con verde o amarillo a la vez; tiempo en fase y restante; desfase; eje inicial; fases peatonales |
| Amarillo | Se detiene si *v*²/(2*b*) ≤ *d*, con el borde exacto (14 m/s, 24.5 m); casos detenido y ya cruzado |
| T3 | Velocidad en curva; anticipación; aceptación de brecha y tiempo de llegada; prioridades; inicio y fin de la zona de un cruce; convergencia; no conflicto entre carriles opuestos |
| T6 | Velocidad de marcha (media 1.35 ± 0.01, DE 0.20 ± 0.015, rango, N = 20 000); misma semilla → misma secuencia; inicio del cruce con semáforo (casos borde); paso cebra frente a autos; disparo del cruce fuera del paso; desplazamiento lateral de la pasada cercana |
| Vehículos (2026-11-04) | Corte del eje trasero, *R* − √(*R*² − *L*e²), incluidos la recta y *R* < *L*e; radio por tres puntos; colores con la misma semilla; elección de ruta filtrada: respeta el filtro, usa un solo sorteo y siempre tiene ruta |
| Fuerza social | Impulso hacia la velocidad deseada; repulsión decreciente con la distancia y en sentido contrario al otro; anticipación (uno que viene de frente empuja más que uno quieto); anisotropía; límite de velocidad; sin superposición de frente, cruzándose y frente a un peatón detenido, sin trabarse |
| T4 | Lognormal: mediana y rango intercuartil empíricos dentro de ±5 % con N = 10 000; misma semilla → misma secuencia; perfil quíntico (extremos, aceleración nula en los bordes, aceleración máxima ≤ *a*lat,max); posición lateral requerida y distancia libre; TTC con el de frente; sin desplazamiento lateral detenido y ángulo ≤ 15° en toda la maniobra (2026-10-13) |

### 17.2 Pruebas de simulación

- **Semáforos.** Cola ordenada en rojo, con el primer auto detenido a 1.8 m de la línea, y salida en orden en verde. Sin entradas con rojo encendido más de 1.5 s.
- **Derecho de paso.** Monitor continuo cada frame durante 4 minutos (31 120 frames, 30–80 autos): **0 pares de autos a menos de 2.5 m entre centros**. El monitor detectó dos casos que llevaron a las reglas de [11.6](#116-reglas-adicionales): una convergencia derecha–izquierda y un par de conectores hermanos.
- **Nivel de tráfico.** Nivel 1: 30/30 autos estable durante 4 min, con *p* = 0.30. Al subir a nivel 2 en plena sesión: *p* bajó a 0.08 y la cantidad llegó a 60 en ~90 s, volviendo después a *p* = 0.30.
- **Adelantamiento (T4).** Bici detenida o en movimiento, en la ciclovía, junto a la solera y dentro del carril, con nivel de tráfico 2 (60 autos) y el monitor continuo de pares de autos:

  - **Distancias.** En todas las pasadas con maniobra (`in_lane`, `one_way`, `opposing`) la distancia mínima real coincidió con la planificada: diferencia máxima de 0.006 m en más de 20 pasadas (p. ej., 3.00 → 3.001, 2.69 → 2.696, 1.65 → 1.648, 0.92 → 0.917). Sin maniobra, la distancia real fue la geométrica (≥ la sorteada).
  - **Corrida limpia final** (22 391 frames): 0 pares de autos a menos de 2.5 m, 0 choques con el ciclista; 1 aborto, seguro (el auto aún detrás de la bici).
  - **Problemas encontrados y corregidos en esta validación:** volver al centro antes de pasar al cruzar una intersección; pasar antes de completar el desplazamiento; abortar al lado de la bici; deslizamiento lateral con el auto detenido; roce en una convergencia (zona de conflicto). Las pasadas falsas tras un teletransporte también se corrigieron.

- **Peatones (T6).** 47 peatones: velocidad media en marcha 1.31–1.33 m/s; esperan y cruzan con la fase peatonal; los autos ceden.

  - **Monitor de seguridad** (3 min, nivel de tráfico 2, cada frame): 0 acercamientos a menos de 0.3 m entre un auto y un peatón en la calzada (26 392 frames de peatones cruzando) y 0 pares de autos a menos de 2.5 m.
  - **Pasada cercana:** planificada 0.50 → real 0.526 m; 1.00 → 1.17 m antes del ajuste de línea; 2.00 → 2.026 m.
  - **Cruce fuera del paso:** disparado con TTA = 3.01 s para *t*\* = 3.03 s. El ciclista simulado no frena y el choque activó el reinicio, como se espera.

- **Arreglos del 2026-10-13** (Play, nivel de tráfico 1, ciclista simulado pedaleando, monitores cada frame):

  - **Animación de peatones:** desplazamiento máximo del hueso raíz respecto del peatón 0.054 m (antes 1.63 m) y 0 saltos > 0.15 m en 591 706 muestras.
  - **Autos:** 0 desplazamientos laterales con el auto detenido; en 1 373 muestras durante adelantamientos, 0 con más de 3° entre la carrocería y la dirección de avance (en total 6 de 136 690, todas al reaparecer un auto del pool).
  - **Detención en la línea:** frente del auto a 0.32–0.53 m de la línea (media 0.44 m, 6 detenciones con semáforo o PARE); antes ~1.8 m.
  - **Seguridad:** 0 pares de autos a menos de 2.5 m (13 615 frames) y 0 acercamientos auto–peatón < 0.3 m en 37 610 frames de peatones en la calzada.

- **Segunda ronda del 2026-10-13** (adelantamientos y pasos):

  - **Adelantamientos:** bici dentro del carril en las rectas del anillo y en las calles de entrada, nivel 2: 4 adelantamientos iniciados y 0 autos trabados más de 5 s (antes un auto quedaba indefinidamente detenido en «Shifting»); distancia real 3.11 m para 3.00 planificada; un auto detenido detrás de la bici detenida junto a la solera la pasó a 2.50 m.
  - **Interbloqueo y altura** (3 min, nivel 2): 0 autos detenidos por un peatón más de 15 s, 0 peatones esperando a un auto más de 10 s y 0 frames con peatones esperando a un auto sobre el paso (ya no quedan autos detenidos encima); altura máxima del peatón sobre el asfalto al cruzar 0.000 m en 40 657 muestras (antes 0.225 m); 0 acercamientos auto–peatón < 0.3 m (42 399 frames) y 0 pares de autos < 2.5 m.
  - **Bici detenida en calle de doble sentido** (75 s cerca del semáforo de I_NO y 75 s a mitad de cuadra): a mitad de cuadra 5 adelantamientos de 5 sin abortos, espera máxima 17 s; cerca del semáforo 3 adelantamientos, espera máxima 5.5 s (antes los autos esperaban indefinidamente); 0 autos superpuestos.
  - **Pasos peatonales:** 0 acercamientos auto–peatón < 0.3 m en 58 574 frames de peatones en los pasos (incluido yielding_car) y 0 pares de autos a menos de 2.5 m (29 298 frames).

- **Fuerza social y cruces** (2026-10-13; 150 s, nivel de tráfico 2, 60 autos y 47 peatones, monitores cada frame):

  - **Cruces:** 42 completados. Duración mediana 9.1 s, percentil 90 11.0 s, máximo 11.7 s (antes del arreglo de la rampa: 7 cruces, máximo 74 s).
  - **Marcha:** velocidad media 1.29 m/s.
  - **Peatones:** distancia mínima entre centros 0.50 m (0 superposiciones), 0 fuera del NavMesh, 0 en la calzada sin permiso, 0 trabados.
  - **Autos:** 0 superpuestos (con sus posiciones reales, incluido el desplazamiento lateral), 0 detenidos en el carril contrario, 0 detenidos por un peatón más de 15 s.
  - **Auto–peatón:** 0 acercamientos a menos de 0.3 m.
  - **Rendimiento en el Editor:** 8.2 ms por frame, 6.1 ms del hilo principal.

- **Vehículos** (2026-11-04; 2 min en nivel 2, con ~55 vehículos y 189 peatones a la densidad de 8 por 100 m de la escena):

  - **Mezcla observada:** 20 sedanes, 18 SUV, 11 hatchbacks, 5 taxis, 1 bus y 1 coupé, de acuerdo con los pesos.
  - **Veredas:** ningún vehículo, bus incluido, tuvo una esquina sobre la vereda (0 de ~197 000 muestras).
  - **Superposiciones:** 0 pares de autos superpuestos.
  - **Rendimiento en el Editor:** 10.2–10.5 ms por frame (8.2 ms del hilo principal), con 162–166 lotes de dibujo. El costo extra frente a antes viene de los 189 peatones con fuerza social, no de los vehículos.

- **Arreglos del 2026-11-09** (3 min en nivel 2, ~50 autos y 189 peatones):

  - **Distribución de peatones**, comparada con el muestreo anterior (cajas por vereda y cualquier destino):

    | Métrica | Antes | Ahora |
    |---|---|---|
    | Peatones a < 10 m de un paso peatonal | 21 % | 18 % |
    | Peatones esperando cruzar | 8.8 % | 8.1 % |
    | Máximo de peatones en una celda de 20 m | 10.6 | 7.8 |
    | Variación entre celdas de 20 m (CV) | 1.09 | 1.03 |
    | Pares a < 0.45 m (frames) | 3 698 | 258 |
    | Trabados > 6 s | 2 | 1 |
    | Cruces | 139 | 112 |
    | Duración de cruce (p50 / p90) | 10.0 / 13.3 s | 10.1 / 12.9 s |

  - **Tráfico:** 0 pares de autos superpuestos, 0 interbloqueos y 0 acercamientos auto–peatón. Un auto quedó detenido en la mitad izquierda de `Lane_North_01` (calle de un sentido; limitación ya conocida, [16](#16-estado-pendientes-y-limitaciones)).
  - **Colisión:** las 61 piezas de mobiliario y los postes de semáforo están en capas que detecta `CollisionDetector`.
  - **Rendimiento en el Editor:** 9.5–10.5 ms por frame.
  - **Tests:** 53 de 53 pasan.

- **Ambientación (A2, 2026-11-04;** 3 min en nivel 2, ~50 autos y 189 peatones**):**

  - **Tráfico:** 0 pares de autos superpuestos, 0 autos detenidos en el carril contrario más de 3 s, 0 interbloqueos auto–peatón y 0 acercamientos auto–peatón a menos de 0.3 m.
  - **Peatones (fuerza social), comparación A/B:**

    | Métrica | Sin decoración | Primera versión (alcorques no caminables) | Versión final |
    |---|---|---|---|
    | Cruces | 175 | 171 | 181 |
    | Duración de cruce (p50 / p90 / máx.) | 9.5 / 13.4 / 19.0 s | 9.6 / 13.4 / 18.6 s | 9.4 / 13.3 / 18.6 s |
    | Pares a < 0.45 m, ambos caminando (frames) | 26 | 459 | 109, dispersos |
    | Fuera del NavMesh | 0 | 29 | 0 |
    | Trabados > 6 s | 0 | 2 | 1 |

    La primera versión concentraba los pares en la esquina sureste. Se corrigió dejando los alcorques fuera del NavMesh y exigiendo 1.8 m de paso libre.
  - **Rendimiento en el Editor:** 10.3–11.1 ms por frame (8.3–8.9 ms del hilo principal) y ~215 lotes de dibujo. Antes de A2: 10.2–10.5 ms y ~165 lotes. **[VERIFICAR] en el visor.**
  - **Tests:** 53 de 53 pasan.

- **Rendimiento (Editor).** T2: ~3.8 ms de CPU por frame. T4 con 60 autos: 7.8 ms por frame, 2.4 ms del hilo principal. T6 con 60 autos y 47 peatones: 12.1 ms por frame, 6.0 ms del hilo principal. **[PENDIENTE]** medir en el visor con el Profiler (objetivo: 11.1 ms por frame a 90 fps).

---

## 18. Decisiones del equipo

| Fecha | Tema | Decisión |
|---|---|---|
| 2026-10-02 | Control de versiones | Sin git. Respaldos de la escena y del código antes de cada fase en `C:\Lab\Simulacion\Backups\` |
| 2026-10-02 | Tests | Ensamblado `SimBici` con su ensamblado de tests |
| 2026-10-02 | Serialización de la escena | Reserializar solo `test.unity` (Unity la mantuvo en binario) |
| 2026-10-02 | Semáforos (T2) | En I_NO e I_SO; solo los accesos con llegada (N, E, O); 25/3/2 s |
| 2026-10-02 | Ruta del ciclista | Red con todos los caminos posibles, por ciclovía en su sentido o junto a la solera derecha |
| 2026-10-02 | Calles sin ciclovía | El ciclista va casi pegado a la vereda (0.75 m de la solera) |
| 2026-10-02 | Pesos de giro (T3) | 70/20/10 |
| 2026-10-02 | Prioridad sin semáforo | Prioridad del circuito; PARE en la calle x = 4. La brecha depende del conductor |
| 2026-10-02 | Señales sobrantes | Desactivarlas |
| 2026-10-02 | Demanda | Sin spawners en el anillo; entradas solo desde afuera, propensas a entrar al anillo; una calle de salida regulada; cantidad estable según el nivel |
| 2026-10-07 | Adelantamiento (T4) | El mismo modelo en todas las calles (opción «a»); corregir las curvas para que la distancia en la ciclovía sea pareja |
| 2026-10-07 | Documentación | Mantener este documento actualizado en cada paso |
| 2026-10-07 | Orden de fases | Hacer T6 antes que T5 |
| 2026-10-07 | Avatares | Descargar 16 avatares Rocketbox (~1.1 GB) |
| 2026-10-07 | Pasos peatonales | Todos los brazos de I_NO e I_SO + un paso cebra en la recta norte |
| 2026-10-13 | Paso cebra | Quitarlo (quedaba casi junto al semáforo de I_NO) |
| 2026-10-07 | Densidad peatonal | Configurable (por defecto 2 / 100 m) |
| 2026-10-13 | Arreglos tras el visor | Corregir el «lag» de los peatones, el deslizamiento y el zigzag de los autos y la ubicación de semáforos y líneas de detención. Social Force Model después |
| 2026-10-13 | Adelantamientos | Que adelanten a la bici detenida en calles de doble sentido, sin quedar en el carril contrario esperando el semáforo |
| 2026-10-13 | Peatones | Implementar el Social Force Model |
| 2026-11-04 | Plan | Sin eventos scriptados (T5) por ahora. Orden: vehículos y bus, ambientación de Santiago, T7, T8; sincronización en paralelo donde no use el Editor |
| 2026-11-04 | Git | Inicializar git, sin escenas ajenas a `test.unity` ni demos; texturas Rocketbox a 1024 px |
| 2026-11-04 | Vehículos | Modelos más realistas que el primer pack propuesto: autos de Quaternius (CC0) y el bus «Montreal Bus» (CC BY) repintado rojo |
| 2026-11-04 | Bus | Circula como tráfico normal, sin paraderos |
| 2026-11-04 | Ambientación | Aprobada la lista de la hoja de referencia: PARE, placas, paraderos, baldosa, soleras amarillas, árboles con alcorque y tronco encalado, grifos, basureros, cordillera y bruma. Sin quioscos ni cables aéreos; se mantiene el modelo de los árboles |
| 2026-11-09 | Ambientación | Sin solera amarilla. Árboles solo con un cuadrado de tierra (el tronco atravesaba el encalado). Tachones más grandes. Colisión para el mobiliario nuevo y los postes de semáforo |
| 2026-11-11 | Audio | Espacialización Meta XR, ambiente «Downtown LA» (Freesound, CC0), autos con motor grabado y neumático procedural, bus eléctrico procedural; bici sin sonido |
| 2026-11-09 | Autos estacionados | Algunos, en grupos, en la berma interior frente a edificios; el ciclista va por la calle junto a ellos |
| 2026-11-09 | Bus | Más frecuente, con un máximo de 2 a la vez |
| 2026-11-09 | Peatones | Repartirlos mejor: puntos uniformes sobre la vereda y menos destinos que obligan a cruzar |
| 2026-11-06 | GitHub | Repositorio público sin los paquetes de la Asset Store, que no se pueden redistribuir. Bici y semáforos reemplazados por modelos CC BY: «Vintage Bicycle» y «Stoplight from Chile». Semáforo negro y bici sin cables |
| 2026-11-04 | Ciclovía del anillo | Se descartó una bidireccional (2.0 m pintados es angosto). Queda solo la exterior, en un sentido, con aspecto chileno; la interior pasa a ser berma (con solera amarilla hasta el 2026-11-09). Las pistas de autos no se mueven |

---

## 19. Inventario de archivos

| Ruta | Rol |
|---|---|
| `scripts/traffic/IntelligentDriverModel.cs` | Ecuación IDM e integración balística |
| `scripts/traffic/DriverProfile.cs` (+ `Profiles/DriverProfile.asset`) | Distribuciones por conductor |
| `scripts/traffic/TrafficLane.cs` | Carril, conexiones, movimiento, conflictos, espacio lateral |
| `scripts/traffic/TrafficVehicle.cs` | Estado del auto |
| `scripts/traffic/TrafficSpawner.cs` | Llegadas |
| `scripts/traffic/TrafficManager.cs` | Motor del tráfico |
| `scripts/traffic/TrafficRules.cs` | Reglas puras de T3 |
| `scripts/traffic/BikeConflictZone.cs` | Cruces giro–bici |
| `scripts/traffic/OdNode.cs` | Nodo origen o destino (C1–C4), desde E1. `RingExitController.cs` (regulación de la salida) se borró en E1 |
| `scripts/traffic/OdMatrix.cs` | Matriz origen–destino: lectura, validación, sorteo normal por celda y reparto de destinos (E2) |
| `scripts/traffic/OdDemand.cs` | Carga la matriz, la sortea, configura los spawners y publica `od_matrix` y `od_flow` (E2) |
| `scripts/traffic/RouteChoice.cs` | Elección de ruta de cada auto: catálogo, flujo por tramo, BPR, logit, `route_choice` y `route_share` (E3). Reemplaza a `RoutePlanner.cs` (E2, borrado) |
| `scripts/traffic/RouteChoiceModel.cs` | Matemática pura de la elección: BPR, logit, capacidad HCM, demora de semáforo, enumeración y selección de rutas (E3) |
| `scripts/traffic/ParkedCarGroup.cs` | Un grupo de autos estacionados (`PG_XX`): carril, tramo, cantidad y si está en la ruta de berma (E4) |
| `scripts/traffic/ParkedCarsController.cs` | Qué grupos de autos estacionados hay en la repetición (`All`, `None`, `List`, `Fraction`), `parked_layout` y `_meta.txt` (E4) |
| `AssetsLab/Config/od_matriz_base.json` | Matriz origen–destino por defecto |
| `scripts/Editor/StreetRemoverEditor.cs` | `SimBici > Remove Streets`: quita las calles x = 60 y x = 4 interior y deja la red en T (E1) |
| `scripts/Editor/EntryExtenderEditor.cs` | `SimBici > Extend Entries`: alarga 120 m las calles de entrada C2 y C4 |
| `AssetsLab/Generated/E3_Calzada_C2.asset`, `E3_Calzada_C4.asset` | Calzada de las entradas alargadas |
| `scripts/Editor/NetworkValidator.cs` | `SimBici > Validate Network`: revisa la red y lista las rutas por par origen–destino |
| `AssetsLab/Generated/E1_Calle_RicardoLyon.asset` | Calzada de x = 4 recortada en el anillo |
| `scripts/traffic/OvertakeRules.cs` | Reglas puras de T4 (lognormal, quíntico, distancias, TTC) |
| `scripts/experiment/OvertakeMonitor.cs` | Medición de cada pasada (`overtake_pass`) |
| `scripts/Editor/LaneRoomAnalyzer.cs` | Espacio lateral: solera izquierda y carril contrario |
| `scripts/pedestrian/PedestrianRules.cs` | Reglas puras de T6 |
| `scripts/pedestrian/SocialForce.cs` | Modelo de fuerza social (reglas puras) |
| `scripts/pedestrian/PedestrianManager.cs` | Peatones ambientales |
| `scripts/pedestrian/PedestrianAgent.cs` | Estado y visual del peatón |
| `scripts/pedestrian/Crosswalk.cs` | Paso peatonal (con semáforo o cebra) |
| `scripts/pedestrian/PedestrianSignalLight.cs` | Semáforo peatonal visual |
| `scripts/pedestrian/PedestrianEvent.cs` | Eventos de peatones (pasada cercana, cruce fuera del paso) |
| `scripts/Editor/PedestrianSetupEditor.cs` | `SimBici > Build Pedestrian Setup` |
| `scripts/Editor/RocketboxImportPostprocessor.cs` | Ajustes de importación de Rocketbox |
| `ThirdParty/Rocketbox/` | Avatares, animaciones, materiales y controladores |
| `AssetsLab/Pedestrians/` | Prefabs de peatones y materiales de pasos y semáforos peatonales |
| `scripts/trafficLight/SignalTiming.cs` | Tipos, ciclo semafórico y regla del amarillo |
| `scripts/trafficLight/IntersectionController.cs` | Controlador semafórico |
| `scripts/trafficLight/ResearchTrafficLight.cs` | Luz visual y halo |
| `scripts/trafficLight/StopLine.cs` | Línea de detención y eventos del ciclista |
| `scripts/trafficLight/IntersectionLaneBuilder.cs` | Datos del generador de intersecciones |
| `scripts/experiment/CyclistPath.cs`, `CyclistNetwork.cs`, `RiderRoute.cs` | Red del ciclista y seguimiento |
| `scripts/experiment/SidewalkRoute.cs` | Camino por la vereda del experimento (tramos como polilíneas, E5) |
| `scripts/Editor/SidewalkRouteEditor.cs` | `SimBici > Build Sidewalk Route`: suelo de las veredas, rebajes y camino por la vereda (E5) |
| `scripts/cyclists/CyclistManager.cs`, `NpcCyclist.cs`, `NpcCyclistRider.cs`, `NpcCyclistModel.cs` | Ciclistas NPC en la ciclovía exterior: circuito, IDM, obstáculos, registro, pose del avatar (E6) |
| `scripts/Editor/NpcCyclistBuilder.cs` | `SimBici > Build NPC Cyclists`: prefabs de los ciclistas NPC y objeto `CiclistasNPC` (E6) |
| `scripts/experiment/RepetitionResume.cs` | Desde qué repetición retomar a un participante, según sus registros |
| `scripts/experiment/TrialManager.cs`, `scripts/Editor/TrialFinishEditor.cs` | Repeticiones: inicio, meta en C3, fin manual, camino tomado, repetición siguiente (E7) |
| `scripts/experiment/ParticipantFile.cs` | Lectura del CSV del participante y semilla por repetición (F3b) |
| `scripts/experiment/ConfiguracionExperimento.cs`, `Experimento.cs` | Menú central del experimento (asset `AssetsLab/Config/Config_Base.asset`) y su elección en la escena |
| `scripts/Editor/ParameterDumpEditor.cs` | `SimBici > Dump Scene Parameters`: vuelca los valores de todos los componentes de SimBici a `Documentacion/Parametros_escena_<escena>.txt` |
| `scripts/common/InspectorAttributes.cs`, `scripts/Editor/SimBiciInspector.cs` | Atributos `[Advanced]`, `[ShowIf]`, `[AutoRef]` e `[InspectorButton]` y el editor genérico que ordena el Inspector de los componentes de SimBici (F4) |
| `scripts/Editor/BikeCalibrationKeeper.cs` | Al salir de Play escribe en la escena la calibración del manubrio e imanes capturada en Play |
| `scripts/Editor/ConfiguracionExperimentoEditor.cs` | Inspector del menú central: agrega los tres valores clave del perfil de conductores bajo Tráfico (F4) |
| `Documentacion/Preparar_una_sesion.md` | Guía para correr una sesión: menú, archivo del participante, calibración, teclas y registros (F6) |
| `scripts/experiment/ExperimentLogger.cs`, `EventBus.cs`, `CrashResetHandler.cs` | Registro y reinicio tras choque |
| `scripts/Editor/IntersectionLaneBuilderEditor.cs` | Generación de intersecciones (conflictos, curvas) |
| `scripts/Editor/CyclistNetworkEditor.cs` | Generación de la red del ciclista |
| `scripts/Editor/LaneCurbAligner.cs` | Alineación de carriles a la solera |
| `scripts/Editor/VehiclePrefabBuilder.cs` | `SimBici > Build Vehicle Prefabs`: prefabs de vehículos y mezcla de los spawners |
| `AssetsLab/Vehicles/`, `AssetsLab/Shaders/VehicleVertexColor.shader` | Prefabs, mallas fusionadas y sombreador de color por vértice |
| `ThirdParty/Vehicles/` | Modelos de terceros con sus licencias |
| `scripts/traffic/Profiles/DriverProfile_Bus.asset` | Perfil de conductor del bus |
| `scripts/Editor/RingBikeLaneEditor.cs` | `SimBici > Build Ring Bike Lane`: ciclovía exterior y berma interior del anillo |
| `scripts/Editor/CityDecorator.cs` | `SimBici > Decorate City` y `Decorate City (quitar)`: ambientación de Santiago |
| `AssetsLab/Shaders/WorldTile.shader` | Baldosa proyectada en coordenadas de mundo |
| `AssetsLab/Decor/` | Materiales, texturas generadas y mallas de la decoración (`Generated/`) |
| `Documentacion/A2_referencias/` | Hoja de referencias fotográficas de Santiago y capturas previas |
| `scripts/Editor/LaneSmoother.cs` | `SimBici > Smooth Lanes`: suavizado del rumbo de carriles y caminos |
| `scripts/Editor/IntersectionCurbFitter.cs` | `SimBici > Fit Intersections To Curbs`: líneas, pasos y postes según las soleras |
| `ThirdParty/Rocketbox/Animations/InPlace/` | Clips de caminar en el lugar |
| `Tests/EditMode/*.cs` | Tests |
| `AssetsLab/TrafficLights/*` | Materiales del halo, de las lentes y del poste; mallas del semáforo (`Generated/`) |
| `scripts/Editor/SignalModelBuilder.cs` | `SimBici > Build Signal Models`: semáforo chileno en todos los semáforos |
| `scripts/Editor/PlayerBikeModelBuilder.cs` | `SimBici > Build Player Bike Model`: bici del participante separada en piezas |
| `AssetsLab/bike/Generated/` | Mallas de la bici (cuadro, manubrio con horquilla, ruedas) |
| `ThirdParty/Bike/`, `ThirdParty/TrafficLights/` | Modelos CC BY de la bici y del semáforo, con sus licencias |
| `README.md` (raíz) | Requisitos, apertura del proyecto y créditos de terceros |

---

## 20. Historial de cambios

### 2026-10-02: base de la red y Fase 0

- Carriles conectados en las 5 intersecciones del circuito (conectores manuales, después reemplazados por el builder).
- Spawners en los carriles de entrada; multiplicador global de tráfico.
- **Fase 0:**
  - *pool* de objetos por prefab;
  - velocidad del ciclista proyectada sobre el carril;
  - largo y ancho de `CarTest` alineados con su collider;
  - ensamblados y 11 tests;
  - spawner que no aparece delante de autos que vienen llegando.

### 2026-10-02: Fase T2 (semáforos)

- Controlador semafórico determinista con todo-rojo, desfase, 3 o 4 brazos y fases peatonales.
- Líneas de detención con regla de amarillo y retardo de arranque opcional.
- Generador de intersecciones (`IntersectionLaneBuilder`).
- Halos para VR.
- Red de caminos del ciclista (`CyclistNetwork`) y `RiderRoute` reescrito para seguir al ciclista sobre la red.
- Columna `route_path` en el log; evento `cyclist_intersection_exit`.

### 2026-10-02: Fase T3 (giros y derecho de paso)

- Velocidad en curva y anticipación.
- Puntos de conflicto con prioridades; aceptación de brecha por conductor; PARE.
- No bloquear la intersección; compromiso de entrada; regla del punto de conflicto dentro de la intersección; conectores hermanos; antibloqueo.
- Cesión al ciclista en los giros.
- Las tres intersecciones sin semáforo pasan al builder. Señales PARE nuevas; señales sobrantes desactivadas.
- 7 tests nuevos (27 en total).

### 2026-10-02: demanda estable

- Eliminados los spawners del anillo.
- Cantidad objetivo según el nivel; tope en los spawners; `RingExitController`.
- Pesos por acceso; precalentamiento de 120 s con flujo ×3.

### 2026-10-07: Fase T4 (adelantamiento ambiental)

- Perfil transversal del circuito y `SimBici > Align Lanes To Curb`. La distancia manubrio–auto en la ciclovía quedó en 1.76–1.82 m.
- Camino del ciclista por el centro de la ciclovía, medido desde la solera.
- `OvertakeRules`; `SimBici > Analyze Lane Room` (solera izquierda y carril contrario).
- Maniobra lateral en `TrafficManager`: decisión, perfil quíntico con ritmo según la velocidad, aborto seguro y reacción de los autos de frente.
- Nuevos parámetros de *t*follow en `DriverProfile`.
- `OvertakeMonitor` y eventos `overtake_start`, `overtake_abort` y `overtake_pass`.
- Los conflictos de las intersecciones pasan a ser zonas (inicio y fin) en vez de puntos.
- 6 tests nuevos (33 en total).
- Este documento.

### 2026-10-07: Fase T6 (peatones)

- Descarga parcial de Rocketbox (16 avatares y 8 animaciones) e importador automático.
- Paquete `com.unity.ai.navigation`; áreas Vereda y Cruce; NavMesh en dos pasadas.
- 9 pasos peatonales con pintura y semáforos peatonales; los autos ceden en los pasos (desde el 2026-10-13, 8: se quitó el paso cebra).
- `PedestrianManager` (densidad configurable, marcha de Knoblauch et al., cruces según semáforo o cebra).
- `PedestrianEvent` (pasada cercana y cruce fuera del paso) con medición de la distancia mínima real.
- Peatones fuera de un paso vistos por los autos.
- 6 tests nuevos (39 en total).

### 2026-10-13: arreglos tras la prueba en el visor

- **Peatones «con lag»:** clips de caminar en el lugar y velocidad de reproducción por clip ([14.1](#141-avatares)). Los controladores de animación se reutilizan al regenerar (antes quedaban referencias nulas hasta reimportar).
- **Deslizamiento al adelantar:** maniobra lateral acoplada al avance, con ángulo máximo de 15°, y auto orientado según su trayectoria ([13.5](#135-maniobra-lateral)).
- **Zigzag en el carril:** suavizado del rumbo de los carriles y de la red del ciclista ([4.3](#43-perfil-transversal-del-circuito)).
- **Semáforos y líneas de detención:** ajuste a las soleras reales, líneas pintadas, postes sobre la vereda, pasos fuera de las esquinas y autos detenidos a 0.5 m de la línea ([11.8](#118-ajuste-a-las-soleras-líneas-de-detención-pasos-y-postes), [10.3](#103-conducta-de-los-autos-en-la-línea-de-detención)).
- 2 tests nuevos (41 en total).
- **Segunda ronda:**
  - **Adelantamientos:** los autos habían dejado de adelantar, trabados detrás de la bici porque no podían correrse sin avanzar. Se corrigió con la anticipación de la maniobra ([13.4](#134-cuándo-el-ciclista-es-obstáculo)).
  - **Paso cebra:** se quitó el de la recta norte.
  - **Cesión en los pasos peatonales:** corregida ([14.5](#145-reglas-de-cruce)).
- **Tercera ronda:**
  - **Interbloqueo auto–peatón:** el auto que ya está sobre el paso ahora termina de pasar.
  - **Salida:** el auto no entra a la intersección sin espacio pasado el paso de salida.
  - **Altura:** los peatones caminan a nivel del asfalto al cruzar.
  - **Bici atravesada:** se considera su largo a lo ancho del carril.
- **Cuarta ronda (bici detenida en calle de doble sentido):**
  - **TTC:** la maniobra se estima con la velocidad de salida.
  - **Decisión:** inmediata frente a una bici detenida.
  - **Espera:** el auto queda a la distancia que necesita para salir.
  - **Ángulo:** el máximo depende de la velocidad (30° detenido, 15° desde 5 m/s).
- **Quinta ronda (carril contrario y superposiciones):**
  - **Intersección:** el adelantamiento debe terminarse antes de la intersección y no se adelanta a través de un cruce.
  - **Tráfico de frente:** el TTC se calcula por el trazado del carril contrario, el que adelanta también frena ante él, y el tiempo de maniobra se estima con aceleración.
  - **Bici detenida:** el auto retrocede para salir; tras un aborto puede decidir de nuevo; y si la bici está detenida en la salida, el auto no entra al cruce.
  - **Superposiciones de autos:** se corrigieron tres causas:
    - autos que asoman desde el carril siguiente;
    - superposición de conectores hermanos calculada con la geometría;
    - el antibloqueo ya no ignora la ocupación.
  - **Pasos peatonales:** sin espacio pasado el paso, el auto no queda detenido sobre él.
- **Social Force Model** para los peatones ([14.4](#144-peatones-ambientales-pedestrianmanager)), con 8 tests nuevos (49 en total).

### 2026-11-04: git y vehículos (A1)

- **Git:**
  - repositorio local con las ramas `main`, `feature/traffic` y `feature/sync`;
  - quedaron fuera las escenas ajenas a `test.unity`, las demos de los packs y la escena demo de la ciudad;
  - las texturas Rocketbox se redujeron a 1024 px (988 → 247 MB), con las originales en `ThirdPartySrc`.
- **Vehículos:** cinco autos de Quaternius (CC0) y un bus rojo (CC BY), armados con `Build Vehicle Prefabs`. Mallas fusionadas con color por vértice y colores sorteados ([5.3](#53-vehículos-y-mezcla-del-tráfico)).
- **Vehículos largos:**
  - pose con dos ejes;
  - giros solo donde no pisan la vereda;
  - cola en varios carriles y en las zonas de conflicto;
  - zonas de conflicto de 2.8 m;
  - superposición de conectores hermanos según el largo máximo.
- **Spawner:** modelo y conductor se sortean una vez por llegada (corrige el sesgo hacia los autos cortos).
- 4 tests nuevos (53 en total).

### 2026-11-04: ambientación de Santiago (A2)

- **Hoja de referencias:** fotos de Wikimedia Commons de ciclovías, paraderos, placas, PARE, grifos, quioscos, veredas, arbolado y cordillera. Bernardo aprobó la lista de elementos.
- **Ciclovía del anillo:** exterior en un sentido, con línea continua, tachones y flechas; berma interior en lugar de la segunda ciclovía ([4.3](#43-perfil-transversal-del-circuito)). Red del ciclista regenerada.
- **Decoración procedural** con `Decorate City` ([4.4](#44-ambientación-de-santiago-a2)).
- **Peatones:** se rehízo el setup con la misma densidad (189). Se corrigió una congestión causada por los alcorques no caminables.

---

### 2026-11-06: modelos publicables (bici y semáforos)

- **Bici del participante:** «Vintage Bicycle» de VladNeko (CC BY 4.0) en lugar de la BMX de Understone, con `SimBici > Build Player Bike Model`.
  - **Separación:** el GLB viene separado por material, así que se separa por islas de malla conectada: cuadro, manubrio con horquilla, guardabarros y freno delanteros, y las dos ruedas. Se quitaron los 4 cables de freno y cambios, que no pueden seguir la dirección.
  - **Medidas:** radio de rueda 0.334 m (la circunferencia de 2.1 m del sensor), distancia entre ejes 1.098 m, eje de dirección inclinado 23° y manubrio de 0.569 m.
  - **Animación:** la rueda delantera es hija del manubrio y gira con la dirección. El centro del manubrio queda donde estaba el de la BMX (0.57 m delante del origen).
  - Sin `MeshCollider` en las piezas; el choque usa `CollisionVolume`, como antes.
  - **[VERIFICAR] en el visor:** la posición del manubrio respecto de la cabeza, porque el seguimiento está en modo piso.
- **Semáforos:** modelo chileno, negro ([10.4](#104-implementación-visual)).
- **Importación de GLB:** paquete glTFast 6.20.0, que trae Burst como dependencia. El simulador no usa Burst.
- **Validación:**
  - semáforos cambiando de fase con los materiales correctos;
  - 0 autos superpuestos, 0 interbloqueos y 0 acercamientos auto–peatón;
  - 9.0–9.3 ms por frame en el Editor (7.0 ms del hilo principal) y ~165 lotes, antes 10.3–11.1 ms y ~215 lotes;
  - 53 de 53 tests.
- **Git:** se quitaron del repositorio y del historial los paquetes de la Asset Store (Versatile, Traffic Lights System, ARCADE, Understone) y los prefabs que dependían de ellos (`CarTest`, `Interseccion`). Siguen en el disco local.

### 2026-11-11: sonido

- Ambiente de ciudad, autos y bus eléctrico con audio 3D (Meta XR Audio) y Doppler ([5.4](#54-sonido-desde-el-2026-11-11)). La bici, sin sonido.
- **Grabaciones CC0 de Freesound:** ambiente de janbezouska y motor de Nox_Sound. El neumático y el bus se generan por código.
- **Prueba en Play:** 10 voces asignadas a los vehículos cercanos, el bus con sus tres capas, sin errores nuevos y 10.2 ms por frame. Los niveles quedan por calibrar en el visor.

### 2026-11-09: autos estacionados en la berma

- **Herramienta:** `SimBici > Place Parked Cars` (`ParkedCarsEditor.cs`, semilla `CreateRng(20261109, 5100)`).
  - **Dónde:** 20 autos en 8 grupos de 2 a 5, en la berma interior del anillo, solo frente a edificios (no frente al pasto). Ocupan ~52 % de los tramos elegibles.
  - **Libre:** 12 m en los extremos de cada cuadra, 6 m en los pasos peatonales, 10 m en los paraderos y 3.5 m en los grifos.
  - **Mezcla:** la del tráfico sin el bus, con colores sorteados.
  - **Posición:** a 0.15–0.25 m del pie de la solera, que es el fin del collider de la calzada; la vereda plana empieza ~0.4 m más allá.
- **Dibujo y colisión:** una sola malla estática con el color horneado. Cada auto es un objeto con `BoxCollider` en `StaticObstacle` y `ParkedVehicle`.
- **Ciclista:** en esos tramos va por la calzada. `CyclistNetworkEditor` abre su camino a `parkedCarClearanceM` = 1.0 m del costado de los autos, con transiciones de 8 m, y el tráfico lo adelanta como en una calle sin ciclovía (decisión de Bernardo).
- **Validación** (3.5 min en nivel 2):
  - 0 roces entre el tráfico y los autos estacionados (distancia mínima 0.35 m; el costado de los estacionados queda a ≥ 1.82 m del eje de la pista);
  - 0 autos superpuestos, nunca más de 2 buses.
  - Una primera versión los ubicaba 0.6 m más afuera, porque medía la solera en el borde de la vereda plana, y el bus rozaba las SUV.

### 2026-11-09: bus nivelado y más frecuente

- **Bus nivelado:** el modelo venía inclinado 2.35°, con el lado derecho levantado y ruedas en el aire. `Build Vehicle Prefabs` ahora nivela cada modelo según el apoyo de sus ruedas ([5.3](#53-vehículos-y-mezcla-del-tráfico)).
- **Frecuencia:** peso del bus de 3 a 6 en la mezcla (~6 % de las llegadas).
- **Tope:** `TrafficManager.maxBuses` = 2. Si un spawner sortea un bus y ya circulan dos, sortea otro vehículo entre los demás con su propio generador; la secuencia sigue siendo reproducible.
- **Validación** (3.5 min en nivel 2): en promedio 1.66 buses, siempre al menos uno, nunca más de 2; 0 autos superpuestos; 53 de 53 tests.

### 2026-11-09: arreglos tras la revisión en el visor

- **Hitbox de la bici:** la caja de choque (`CollisionVolume`) seguía donde estaba la BMX (z de −0.8 a 0.8 m) y la rueda delantera quedaba fuera. Ahora la ajusta `Build Player Bike Model`: 1.781 m de largo, 0.569 m de ancho (el manubrio) y 1.80 m de alto, centrada en la bici (z = 0.339 m).
- **Tachones:** 45 × 22 × 8 cm cada 1.5 m ([4.3](#43-perfil-transversal-del-circuito)).
- **Solera amarilla:** quitada.
- **Árboles:** cuadrado de tierra de 1 m en vez del tronco encalado y el alcorque.
- **Colisión:** mobiliario nuevo (61 piezas) y postes de semáforo en la capa `StaticObstacle` ([4.4](#44-ambientación-de-santiago-a2)).
- **Peatones:** puntos uniformes sobre la vereda y filtro de destinos que cruzan ([14.4](#144-peatones-ambientales-pedestrianmanager)).

### 2026-11-25: cambios al mapa para el experimento de rutas (E1)

- **Mapa:** se quitaron la calle x = 60 y el tramo de x = 4 dentro del circuito, que quedó como una manzana con tres edificios; I_SC e I_NC quedaron en T; nodos C1–C4 ([4.1](#41-topología)).
- **Regulación de la salida:** se borró `RingExitController` ([6.4](#64-regulación-de-la-salida-quitada)).
- **Herramientas:** las que miden la solera ahora solo ven la capa `Ground`; antes leían a los autos estacionados como solera ([16](#16-estado-pendientes-y-limitaciones)). `Build Pedestrian Setup` ya no cuenta las veredas apagadas.
- **Regenerado:** carriles, intersecciones, red del ciclista, espacio lateral, ciclovía del anillo, decoración (42 veredas, 72 árboles, 16 placas en 8 postes, 57 colisiones), peatones (NavMesh de 755 triángulos sobre 2 075 m de vereda, 166 peatones con 8 por 100 m) y autos estacionados (20 en 8 grupos).
- **Rutas a flujo libre** (`Validate Network`): C2 → C3 por la curva este 542 m / 44.1 s, por la oeste 552 m / 47.0 s; C4 → C1 directo 256 m / 18.4 s, por la curva oeste 423 m / 37.7 s; C2 → C1 y C4 → C3, 215 m / 22–23 s (la alternativa tarda 2.5 veces más).
- **Validación** (9 min simulados con el ruteo por pesos, ×3): 0 autos superpuestos (separación mínima 1.25 m), 30 autos (el tope) y nunca más de 2 buses; un `traffic_deadlock` en el PARE de C2.

### 2026-11-25: demanda por matriz origen–destino (E2)

- **Demanda:** la matriz origen–destino reemplaza al nivel de tráfico; cada auto nace con su destino y sigue la ruta más rápida ([6.3](#63-matriz-origendestino-desde-el-2026-11-25-e2), [7](#7-ruteo)). Se quitaron `Flow Multiplier`, `vehiclesPerLevel`, el tope de autos, el refuerzo ×3 del precalentamiento y la elección de giro por pesos (`TrafficLane.PickNext`).
- **Cola virtual** de los spawners de 5 a 30 llegadas.
- **Corrección en las convergencias:** `TailInZone` contaba la cola de cualquier auto en el carril de salida, incluso la de uno que venía del mismo conector; ahora solo la de los que salen del conector en conflicto.
- **Validación** (31 min simulados, semilla 12345, matriz sorteada C2 → C3 449, C2 → C1 11, C4 → C1 541, C4 → C3 9 veh/h): C2 → C3 generó 471 veh/h (+4.9 %); C4 → C1 500 veh/h (−7.6 %) con 14 llegadas en la cola virtual y 0 descartadas; los pares de 10 veh/h tuvieron 3–12 autos. 0 autos superpuestos, 0 `traffic_deadlock`. Hallazgos: el acceso C4 está cerca de su capacidad y el giro a la izquierda hacia C3 cede de más ([16](#16-estado-pendientes-y-limitaciones)).

### 2026-11-25: elección de ruta con logit y BPR (E3)

- **Aceptación de brecha:** el tiempo de llegada del otro auto cuenta que frena para entrar a su conector ([11.5](#115-aceptación-de-brecha)). Resuelve los bloqueos del giro a la izquierda hacia C3.
- **Elección de ruta:** catálogo de rutas por par, tiempo por tramo con BPR y demora por control, logit con β = −0.1 ([7](#7-ruteo)). Se borró `RoutePlanner`.
- **Validación** (31 min simulados, matriz por defecto): reparto observado igual al del modelo (C2 → C3 92.8 % este, C4 → C1 87.3 % directo), sin oscilaciones, 0 superpuestos, 0 `traffic_deadlock`. Con 900 veh/h de C2 a C3 el PARE de C2 deja pasar ~620 veh/h y el reparto no cambia. En la corrida base, el acceso C4 acumuló hasta 27 autos en la cola virtual y descartó 3 llegadas (en E2, 14 y 0). Causa probable, sin verificar: el 13 % que ahora va por la curva oeste dobla a la derecha en I_NO y cede a los peatones del paso, lo que frena el único carril del acceso.

### 2026-11-25: entradas alargadas y capacidad medida

- **Entradas C2 y C4 alargadas 120 m** fuera del mapa ([6.2](#62-entradas)). La reaparición tras un choque queda en el mismo lugar.
- **Capacidad medida** con 700 y 650 veh/h pedidos: C2 ~650 veh/h (5.8 s entre salidas del PARE), C4 ~490 veh/h (3.0–3.6 s entre salidas en verde). Alargar no aumentó la capacidad: el límite es la dinámica de arranque y la detención en el PARE ([16](#16-estado-pendientes-y-limitaciones)). Un `traffic_deadlock` en 23 min con esa demanda alta.

### 2026-11-25: calibración de la salida de cola y del PARE

- **Reglas de los pasos peatonales** (`paso_libre` y espacio a la salida) que detenían la cola de un semáforo en cada auto; *T* del IDM de 1.3 a 1.0 s; detención práctica en el PARE (< 1.0 m/s). Detalle en [16](#16-estado-pendientes-y-limitaciones).
- **Validación** (31 min simulados, matriz por defecto): cola virtual vacía en C2 y C4 (antes hasta 27 autos en C4), 0 `traffic_deadlock`, 0 superpuestos, 0 choques. Reparto C2 → C3 92 % / 8 %, C4 → C1 89 % / 11 %. Con las entradas alargadas, C4 → C3 tiene ahora dos rutas (la segunda, 2 %): el tiempo extra de la entrada acerca el cociente a 2.0, bajo el factor 2.2. 100 de 100 tests.

### 2026-11-30: autos estacionados variables por repetición (E4)

- **Cobertura:** en la ruta de berma del experimento (`Lane_Main2_05`, `Lane_Main2_01` con la curva oeste y `Lane_Main2_03`) `Place Parked Cars` estaciona aunque no haya edificios detrás (Bernardo: también en la curva). Quedan 27 autos en 12 grupos; 16 autos en 6 grupos en la ruta de berma (`PG_01`–`PG_05` en la curva y sus rectas, `PG_12` en la recta norte). `Lane_Main2_05` (35 m) no deja espacio libre de los pasos peatonales.
- **Grupos conmutables:** cada grupo es un objeto `PG_XX` con su `ParkedCarGroup`, su malla estática (`Autos_Estacionados_PG_XX.asset`) y las colisiones de sus autos. Al regenerar se conserva la configuración del controlador.
- **`ParkedCarsController`** (en `Autos_Estacionados`, se ejecuta antes que `RiderRoute`): modo `All`, `None`, `List` (ids separados por coma) o `Fraction` (cada grupo con probabilidad *p*, `CreateRng(seed, 5200)`). Con `onlyBermaRoute` (por defecto), `List` y `Fraction` deciden solo los grupos de la ruta de berma y los demás quedan siempre. Publica `parked_layout` (modo, grupos y autos activos) y escribe en `_meta.txt` el modo y cada grupo (`parked_PG_XX = active;lane;s;cars;berma_route`).
- **Ciclista:** el desvío se aplica en runtime según los grupos activos ([12.1](#121-generación-simbici--generate-cyclist-network)).
- **Validación:** en Play con `All`, los 12 grupos activos y todos los desvíos aplicados; con `Fraction` 0.5 y la semilla 12345, los 6 grupos de la ruta salieron apagados (sorteos 0.60–0.81) y sus desvíos quedan en 0, mientras los otros 6 conservan el suyo. Holgura entre el eje del carril y el costado de los estacionados: mínimo 1.72 m (en la curva); un bus (media anchura ~1.25 m) pasa con ~0.5 m. 104 de 104 tests.


### 2026-11-30: camino por la vereda (E5)

- **Herramienta nueva:** `SimBici > Build Sidewalk Route`: capa 12 `Sidewalk`, colisión en las 42 veredas activas, 6 rebajes y el camino de 302 m de C2 a C3 por la vereda ([12.1](#121-generación-simbici--generate-cyclist-network)).
- **Red del ciclista:** tipo `Sidewalk`, ramas a mitad de tramo, línea de detención ligada a la fase peatonal y giros que ceden en los pasos. `RiderRoute` cambia de rama sin saltar el odómetro y en la búsqueda global distingue vereda de calzada por la altura.
- **Peatones:** no se detienen frente a la bici que va por la vereda; la esquivan. Nuevas columnas `ped_nearest_id`, `ped_nearest_m` y `ped_clearance_m`.
- **Prueba corta en Play** (piloto automático a 3.5 m/s): `RiderRoute` reconoció los 9 tramos en orden (`Bike_Lane_North_01`, los 7 `Side_*` y `Bike_Lane_North_03`), el odómetro no retrocedió, la altura sube por los rebajes con pendiente ≤ 0.12 en la subida de C2, ningún peatón quedó en `yielding_bike` con la bici en la vereda y las líneas publicaron `signal=pedestrian`. La validación fina en el visor queda a cargo de Bernardo. 104 de 104 tests.


### 2026-12-03: ciclistas NPC en la ciclovía (E6)

- **Nuevo:** `CyclistManager` y `SimBici > Build NPC Cyclists` ([12.4](#124-ciclistas-npc-en-la-ciclovía-e6)): 17 ciclistas en la ciclovía exterior (2 por 100 m de un circuito de 826 m), en fila con el IDM, con semáforos, peatones en los pasos, autos en los giros y el participante. Capa 11 `Cyclist`.
- **Decisiones de Bernardo:** los NPC nunca adelantan al participante; bici con avatar y piernas por código; parámetros del plan; cantidad por 100 m de ciclovía.
- **Tráfico:** los giros que cruzan la ciclovía ceden también a los NPC. **Peatones:** los esquivan.
- **Validación:** revisión corta en Play (4 min simulados, matriz por defecto): 17 NPC; se formaron pelotones (velocidad máxima de 5.6 a 4.2 m/s); se detuvieron ante el semáforo, un peatón en el paso y un auto en el cruce de un giro; distancia mínima entre NPC 0.79 m (s₀ = 0.8 m), sin choques ni bloqueos del tráfico. 111 de 111 tests (7 nuevos: circuito sin solapes en 10 min, pelotón detrás de uno lento, determinismo, posiciones iniciales, integración y velocidades).


### 2026-12-03: escena en texto y volcado de parámetros (F0 del plan de parámetros)

- **Escena en texto:** `test.unity` se guardaba en binario porque el `TerrainData` del terreno iba dentro de la escena (Unity guarda ese tipo siempre en binario). Se movió a `AssetsLab/Generated/Terreno_test.asset`, con su capa de pasto en `Terreno_test_Pasto.terrainlayer` (también iba dentro de la escena), y la escena quedó en YAML (13.8 MB); git la trata como texto y muestra sus diffs.
- **Volcado:** `SimBici > Dump Scene Parameters` escribe `Documentacion/Parametros_escena_test.txt` con todos los valores de los 265 componentes de SimBici, de referencia para la limpieza de parámetros.

### 2026-12-03: limpieza de campos sin uso (F1 del plan de parámetros)

- **Borrados** (nadie los leía): `CarMovement`, `CollisionDetector.route`, `TrafficVehicle.bodyMaterialIndex`, `LaneConnection.weight` (sin uso desde E2), `LaneConflict.sSelfEnd`, `ParkedVehicle.modelType` y los pesos de giro de `IntersectionLaneBuilder`.
- **Inspector:** `TrafficVehicle.Params` oculto, `RiderRoute.debug*` de solo lectura, diagnóstico de `ScreenFader` apagado y tooltips con unidad en 90 parámetros.
- **`_meta.txt`:** agrega `master_seed`, `apply_lean` y `lean_visual_gain`.

### 2026-12-03: un solo valor por parámetro duplicado (F2 del plan de parámetros)

- **Fuentes únicas:** manubrio (`BicycleController`, 0.30 m: antes el tráfico usaba 0.2845), ángulo de manillar (`BicycleController`), tamaño de rueda (`BikeSensorProcessor`), interruptor del teclado (`BicycleController`), brecha crítica de la elección de ruta (`DriverProfile`), partida y reaparición (`CyclistNetwork.startDistanceM` = 166 m, mismo lugar), carril de partida (`CyclistNetwork.startLaneName`) y frenado ante el paso cebra (el de cada auto).
- **Registro:** `_meta.txt` perdía lo registrado después de empezar (matriz OD sorteada, elección de ruta, ciclistas NPC); ahora se agrega al final.

### 2026-12-03: menú central del experimento (F3 del plan de parámetros)

- **`ConfiguracionExperimento`** (asset `AssetsLab/Config/Config_Base.asset`, elegido por `Experimento` en el objeto `experiment`): un solo lugar para lo que se ajusta en una sesión — participante, condición, semilla, registro, bici (puerto, teclado, dirección, manillar, inclinación, rueda, imanes, manubrio), tráfico (matriz, precalentamiento, buses, mezcla, perfil de conductores, adelantamiento, ceder al ciclista, demora de arranque), autos estacionados, tiempos de semáforo, peatones, ciclistas NPC, sonido, choques y punto de partida, y métricas.
- Los componentes ya no tienen su copia de esos valores: leen del menú. Cambiar de condición = arrastrar otro asset a `Experimento`. Cada intersección puede usar sus propios tiempos (`useOwnTimings`).
- `_meta.txt` registra la configuración completa (`cfg.<sección>.<campo>`).

### 2026-12-03: archivo CSV del participante (F3b del plan de parámetros)

- **Un archivo por participante** (fila de nombres + fila de valores; `,` o `;`): `participante`, `repeticiones`, medias de la matriz (`C2_C3`, `C2_C1`, `C4_C1`, `C4_C3`, veh/h), `de_matriz_pct`, `estacionados` (0–100), `ciclistas_por_100m` y `peatones_por_100m`. Ejemplo: `AssetsLab/Config/Participante_ejemplo.csv`.
- Se asigna en `Experimento` junto con la repetición en curso. Sus valores reemplazan los del menú en la sesión; la semilla sale del participante y de la repetición (la misma combinación repite el mismo sorteo).
- Los registros se llaman `<participante>_<condición>_rep<NN>_<fecha>_*` y `_meta.txt` guarda el archivo, sus columnas y la configuración resultante.

### 2026-12-03: repeticiones (E7)

- **`TrialManager`**: cada repetición empieza al cargar la escena y termina al cruzar la meta de C3 (`Meta_C3`) o con la tecla del experimentador (T). Entonces la bici se congela, la pantalla funde a negro y se publica `trial_end` con el camino tomado (vereda, berma, ciclovía o mixto), tiempos, distancias, detenciones y choques.
- **Repetición siguiente:** la lanza el experimentador (Espacio): la escena se recarga con la repetición siguiente, su semilla y un juego de archivos nuevo. Después de la última, "Sesión terminada".
- **Registro:** el logger deja de arrastrar columnas y líneas de `_meta.txt` de una repetición a la siguiente.

### 2026-12-03: retomar al participante y modo pruebas sin registro

- **Retomar:** con archivo del participante, la repetición sale de sus registros (la mayor terminada + 1, en la misma condición). Si una quedó a medias se repite; si ya hizo todas, no corre nada. Ya no hay un campo de repetición que editar.
- **Modo pruebas:** sin archivo, el participante es `PRUEBA` y no se escribe ningún registro (`sesion.registrarPruebas` lo activa para desarrollo). El monitor lo indica con "SIN REGISTRO".

### 2026-12-10: Inspector ordenado, herramientas sin pisar valores y guía de sesión (F4–F6 del plan de parámetros)

- **Inspector (F4):** cada componente muestra arriba solo lo que cambia de un objeto a otro. La calibración interna va plegada en **Avanzado** (con aviso), las referencias a otros componentes en **Referencias** (vacías = el componente las busca solo) y lo que escribe una herramienta se ve gris. Los campos de un modo solo aparecen en ese modo (filtro del manubrio, modo de dirección, tipo de evento de peatón, fuerza social, paso con semáforo). Editor genérico `SimBiciInspector`; los demás tipos (de otros paquetes) usan el Inspector de Unity.
- **Botones:** calibración del manubrio (centro y topes) y del espaciado de imanes en *Bike Sensor Processor*. Lo capturado vale para todas las repeticiones de ese Play (`BikeSensorProcessor.SessionCalibration`, que sobrevive a la recarga de la escena) y, al salir de Play, `BikeCalibrationKeeper` lo escribe en la escena (hay que guardarla). `_meta.txt` registra `pot_raw_min/center/max`, `pot_calibration` (escena o sesión) y `magnet_spacing`.
- **Menú central:** bajo Tráfico, los tres valores clave del perfil de conductores (velocidad respecto del límite, separación, paciencia antes de adelantar; se editan en el asset del perfil). `imanes` acepta de 1 a 64 (antes 1–4: no se podía poner 6).
- **Semillas:** `seedOffset` de cada entrada de tráfico y de cada evento de peatón es de solo lectura y se asigna solo al agregar el componente (el mayor existente + 1). Los valores actuales no cambian.
- **Herramientas (F5):** `Build Vehicle Prefabs` ya no reescribe el perfil del bus si el asset existe, y respeta los pesos de la mezcla que ya tiene el menú (solo los prefabs nuevos entran con el peso de partida). `startPath` de la red del ciclista sale de `startLaneName` y se ve de solo lectura.
- **Guía (F6):** `Documentacion/Preparar_una_sesion.md`.
- Ningún valor de la escena cambió (el volcado de parámetros es idéntico). 126 de 126 tests (3 de la calibración de sesión); Play sin errores propios. Probado: centro capturado en Play → se mantiene tras recargar la escena → queda en la escena al salir de Play.

### 2026-12-10: viñeta de comodidad al girar

- **`ComfortVignette`** (en la cámara; la agrega `ScreenFader` al iniciar): anillo negro de borde difuso que se cierra con la velocidad de giro de la vista por la bici (`BicycleController.YawRateDegPerSec`), nunca por la cabeza ni por la velocidad lineal. Desde 15 °/s, máximo a 60 °/s, con el campo libre 20 % menor (sobre un medio ángulo de referencia de 50°); entra en 0.2 s y sale en 0.5 s. Shader `Resources/Shaders/ComfortVignette` (Built-in, estéreo), dibujado debajo del fundido a negro.
- Menú central, sección **Comodidad** (activa, inicio, máximo, reducción). Registro: `vignette_strength` en `_continuous.csv` y `vignette_*` en `_meta.txt`.
- Limitación: también se cierra al doblar una esquina, donde se ven el auto que gira y los peatones del paso; va igual en todas las condiciones.
- 129 de 129 tests (3 nuevos). En el visor falta revisar que el borde no moleste.

## 21. Referencias

- Beck, B., Chong, D., Olivier, J., Perkins, M., Tsay, A., Rushford, A., Li, L., Cameron, P., Fry, R., & Johnson, M. (2019). How much space do drivers provide when passing cyclists? Understanding the impact of motor vehicle and infrastructure characteristics on passing distance. *Accident Analysis & Prevention, 128*, 253–260. https://doi.org/10.1016/j.aap.2019.03.007
- Gonzalez-Franco, M., et al. (2020). The Rocketbox library and the utility of freely available rigged avatars. *Frontiers in Virtual Reality*. (Peatones, T6.)
- Helbing, D., & Molnár, P. (1995). Social force model for pedestrian dynamics. *Physical Review E, 51*(5), 4282–4286. https://doi.org/10.1103/PhysRevE.51.4282 (Peatones, fuerza social.)
- Johansson, A., Helbing, D., & Shukla, P. K. (2007). Specification of the social force pedestrian model by evolutionary adjustment to video tracking data. *Advances in Complex Systems, 10*(supp02), 271–288. https://doi.org/10.1142/S0219525907001355 (Especificación elíptica II.) **[VERIFICAR]** parámetros calibrados.
- Knoblauch, R. L., Pietrucha, M. T., & Nitzburg, M. (1996). Field studies of pedestrian walking speed and start-up time. *Transportation Research Record, 1538*. https://doi.org/10.3141/1538-04 (Peatones, T6.)
- Nazemi, M., et al. (2021). *Accident Analysis & Prevention, 151*, 105943. https://doi.org/10.1016/j.aap.2020.105943 (Citada en el plan.)
- Rasch, A., Boda, C.-N., Thalya, P., Aderum, T., Knauss, A., & Dozza, M. (2020). How do oncoming traffic and cyclist lane position influence cyclist overtaking by drivers? *Accident Analysis & Prevention, 142*, 105569. https://doi.org/10.1016/j.aap.2020.105569
- Treiber, M., Hennecke, A., & Helbing, D. (2000). Congested traffic states in empirical observations and microscopic simulations. *Physical Review E, 62*, 1805–1824.
- Carvajal Brown, F. (2025). *Stoplight from Chile - Decayed* [modelo 3D]. Sketchfab, https://sketchfab.com/3d-models/stoplight-from-chile-decayed-5d41d46d0c3849e89de812f67c7de39f. Licencia CC BY 4.0. Modificado: escala, orientación, poste reflejado, color negro y materiales de las luces.
- VladNeko (2020). *Vintage Bicycle* [modelo 3D]. Sketchfab, https://sketchfab.com/3d-models/vintage-bicycle-1795f6e907634afda88fdaf45f67b279. Licencia CC BY 4.0. Modificado: escala, separación en piezas y sin cables.
- Hernández, J. (2016). *Estructura y composición del arbolado urbano de Santiago*. GEP, Universidad de Chile.
- MINVU (2015). *Vialidad ciclo-inclusiva: recomendaciones de diseño*. Ministerio de Vivienda y Urbanismo de Chile.
- Wikimedia Commons: fotos de referencia de Santiago (licencias CC BY y CC BY-SA, autores en `Documentacion/A2_referencias/referencias_Santiago.html`). Solo como referencia visual; no se incluyen en el proyecto.
- Ladd, N. (2017). *Montreal Bus* [modelo 3D]. Poly Pizza, https://poly.pizza/m/fFCCghvRImG. Licencia CC BY 3.0 (atribución obligatoria). Modificado: colores, escala y sin la flecha de la librea.
- Quaternius (2018). *LowPoly Cars (Realistic Car Pack)* [modelos 3D]. https://quaternius.itch.io/lowpoly-cars. Licencia CC0.
- Treiber, M., & Kanagaraj, V. (2015). Comparing numerical integration schemes for time-continuous car-following models. *Physica A, 419*, 183–195.
- Transportation Research Board. *Highway Capacity Manual*. **[VERIFICAR]** edición y tabla de brechas críticas para intersecciones con PARE.
- Ministerio de Transportes y Telecomunicaciones (Chile). *Manual de Señalización de Tránsito*, Capítulo 4: Semáforos. **[VERIFICAR]** duración del amarillo y del despeje.

> **Nota:** los autores completos de Beck et al. (2019), Rasch et al. (2020) y Nazemi et al. (2021) deben verificarse con el DOI antes de publicar.
