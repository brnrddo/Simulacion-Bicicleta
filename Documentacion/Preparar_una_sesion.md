# Cómo preparar una sesión

Guía corta para correr el experimento de elección de ruta (C2 → C3) con un participante. El detalle de cada sistema está en `Sistema_de_trafico.md`.

Hay dos cosas que se preparan:

| Qué | Dónde | Cambia entre |
|---|---|---|
| **Menú central** (la condición y la calibración) | Un asset `ConfiguracionExperimento`, p. ej. `Assets/AssetsLab/Config/Config_Base.asset` | Condiciones del experimento |
| **Archivo del participante** (CSV) | Un archivo por participante, p. ej. `P07.csv` | Participantes |

Todo lo demás (red, carriles, semáforos, autos estacionados, avatares) lo generan las herramientas del menú `SimBici` y no se toca para una sesión.

---

## 1. La condición: el menú central

1. En el Project, selecciona `Assets/AssetsLab/Config/Config_Base.asset`. Para una condición nueva, duplícalo (Ctrl+D) o crea uno con *Create > SimBici > Configuracion del experimento*.
2. Revisa sus secciones:
   - **Sesion:** `condicion` (va en el nombre de los archivos), carpeta de registros (vacío = `Documentos/SimBici/Logs`), teclas del experimentador.
   - **Bicicleta:** puerto USB del Arduino (`COM3`…), **`permitirTeclado` apagado** en sesiones con participantes, modo de dirección, imanes de la rueda.
   - **Comodidad:** bordes negros difusos cuando la vista gira rápido por la bici (no por la cabeza), para bajar el mareo. Empiezan a 15 °/s y llegan al máximo (20 % menos de campo visual) a 60 °/s. También se cierran al doblar una esquina: usar igual en todas las condiciones. Su intensidad queda en `_continuous.csv` (`vignette_strength`).
   - **Trafico, Estacionados, Semaforos, Peatones, Ciclistas Npc, Sonido, Choques, Metricas:** valores de la condición. Bajo *Trafico* aparecen también los tres valores clave del perfil de conductores (velocidad, separación y paciencia antes de adelantar); se guardan en el asset del perfil (`DriverProfile`).
3. En la escena `Assets/EscenasLab/test.unity`, selecciona el objeto **`experiment`** y, en el componente **Experimento**, arrastra el asset de la condición al campo *Configuracion*.

Cada valor del menú tiene una ayuda con su unidad (pasa el mouse sobre el nombre). Todo el menú queda registrado en el `_meta.txt` de cada repetición (`cfg.<sección>.<campo>`).

### Lo que no está en el menú

En el Inspector de cada componente se ve solo lo que cambia de un objeto a otro. Lo demás está plegado:

- **Avanzado (calibración del modelo):** parámetros internos (filtros del sensor, IDM, fuerza social, curvas de sonido...). Cambiarlos solo con un motivo y anotarlo.
- **Referencias:** enlaces a otros componentes. Si están vacíos, el componente los busca solo.
- Los campos grises los escribe una herramienta `SimBici`: si hay que cambiarlos, se corre la herramienta otra vez.

---

## 2. El participante: archivo CSV

Un archivo por participante, con una fila de nombres y una fila de valores. Se puede escribir en Excel: acepta `;` o `,` como separador y coma o punto decimal. Ejemplo (`Assets/AssetsLab/Config/Participante_ejemplo.csv`):

```
participante;repeticiones;C2_C3;C2_C1;C4_C1;C4_C3;de_matriz_pct;estacionados;ciclistas_por_100m;peatones_por_100m
P07;6;500;10;500;10;10;50;2;8
```

| Columna | Qué es |
|---|---|
| `participante` | Id del participante (obligatorio). Va en el nombre de los archivos |
| `repeticiones` | Cuántas veces hace el recorrido |
| `C2_C3`, `C2_C1`, `C4_C1`, `C4_C3` | Media de cada par de la matriz origen–destino (veh/h). En cada repetición se sortea con una normal |
| `de_matriz_pct` | Desviación estándar de cada par, en % de su media (10 si falta) |
| `estacionados` | Autos estacionados en la berma: 0 = ninguno, 100 = todos los grupos |
| `ciclistas_por_100m` | Ciclistas NPC en la ciclovía exterior |
| `peatones_por_100m` | Densidad de peatones |

Una celda vacía o una columna que falta toma el valor del menú (con aviso). La semilla no va en el archivo: sale del participante y de la repetición, así la misma combinación repite el mismo sorteo.

Para asignarlo: en **Experimento**, botón **Elegir archivo del participante...** Debajo aparece un resumen de lo leído (o el error) y **desde qué repetición se retoma**: la simulación mira los registros de ese participante en esa condición y sigue en la siguiente. Una repetición que quedó a medias se repite. Si ya hizo todas, no corre nada.

**Sin archivo (modo pruebas):** el participante es `PRUEBA`, se usan los valores del menú y **no se registra nada** (salvo que actives `registrarPruebas` en el menú, para revisar los registros durante el desarrollo).

---

## 3. Antes de cada participante

1. Conecta la bici (Arduino por USB) y el visor (Quest Link). Cierra el Monitor Serial de Arduino IDE: ocupa el puerto.
2. Revisa en el menú: puerto USB correcto y **`permitirTeclado` apagado** (si el USB se cae con el teclado permitido, la simulación pasa a teclado sin avisar).
3. Asigna el archivo del participante y revisa el resumen en **Experimento**.
4. **Calibración del manubrio** (objeto `playerBike`, componente *Bike Sensor Processor*):
   - Presiona Play, deja el manubrio recto y presiona **Capturar centro del manubrio (recto)**. Si hace falta, también los topes izquierdo y derecho.
   - Lo capturado vale para todas las repeticiones de ese Play: cada repetición lo vuelve a aplicar al recargar la escena, y queda en el `_meta.txt` (`pot_raw_center`, `pot_calibration=sesion`).
   - Al salir de Play, la calibración se escribe en la escena (aviso en la consola). **Guarda la escena** (Ctrl+S) para conservarla en la próxima sesión.
5. Presiona Play.

---

## 4. Durante la sesión

| Tecla (experimentador) | Qué hace |
|---|---|
| **Espacio** | Empieza la repetición siguiente (después del fin de una) |
| **T** | Termina la repetición en curso (p. ej. si el participante se pierde) |
| **R** | Reinicia al ciclista en el punto de partida (si `reinicioManual` está activo) |

Las teclas se cambian en el menú (*Sesion* y *Choques*).

- La repetición empieza al cargar la escena y termina al cruzar la meta de C3 o con **T**. La pantalla funde a negro y el monitor muestra "Repetición X de N terminada"; después de la última, "Sesión terminada".
- El participante elige el camino (vereda, berma o ciclovía). No se le asigna: se clasifica después con los tramos recorridos.
- En el monitor del PC se ven el participante, la repetición y las teclas. En modo pruebas dice "SIN REGISTRO".

---

## 5. Los registros

En la carpeta del menú (por defecto `Documentos/SimBici/Logs`), un juego de archivos por repetición:

```
<participante>_<condición>_rep<NN>_<fecha>_meta.txt
<participante>_<condición>_rep<NN>_<fecha>_continuous.csv   (90 Hz)
<participante>_<condición>_rep<NN>_<fecha>_events.csv
```

- `_meta.txt`: configuración completa (menú y archivo del participante), semilla, matriz sorteada y, al final, el resumen `trial_end` (camino tomado, tiempos, distancia, detenciones y choques).
- `_continuous.csv`: posición, velocidad, dirección y ruta del ciclista en cada paso.
- `_events.csv`: semáforos, adelantamientos, peatones, ciclistas NPC, fin de la repetición...

El catálogo de columnas y eventos está en `Sistema_de_trafico.md`, sección 15. Todos los números usan punto decimal.

---

## 6. Problemas frecuentes

| Síntoma | Causa probable |
|---|---|
| "No se pudo abrir COM3" en la consola | Puerto equivocado en el menú, o el Monitor Serial de Arduino IDE abierto |
| La bici se mueve con el teclado y no con los pedales | La bici no entrega datos y `permitirTeclado` está activo |
| El ciclista se va de lado con el manubrio quieto | Falta capturar el centro del manubrio |
| El resumen de Experimento dice que ya hizo todas las repeticiones | Hay registros completos de ese participante en esa condición: revisa la carpeta de registros o el id |
| No aparece ningún archivo de registro | Modo pruebas (sin archivo del participante) |
