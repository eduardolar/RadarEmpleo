# Historia de RadarEmpleo

Cómo ha ido el proyecto fase a fase: qué buscaba cada una, qué se construyó, los PR que importan y los problemas que salieron por el camino. Las decisiones están explicadas una a una en [DECISIONES.md](DECISIONES.md), la forma de trabajar en [PROCESO.md](PROCESO.md) y el código por dentro en [ARQUITECTURA.md](ARQUITECTURA.md). Los planes de cada fase siguen en esta misma carpeta.

## De dónde sale

Llevaba mi búsqueda de empleo con Claude Code y un equipo de agentes (`/empleo`): uno busca ofertas, otro mira si encajan, otro adapta el CV y otro lo revisa. Todo acababa en archivos Markdown: un registro de candidaturas que empezó como tabla y acabó casi todo en texto libre, un perfil de búsqueda y los informes de rastreo de cada semana.

Funcionaba, pero no se podía consultar: no sabía de un vistazo qué estaba enviado, qué esperaba respuesta o qué tocaba hoy. RadarEmpleo nació para eso: un tablero con las candidaturas por estado, que lea esos archivos sin estropearlos. Con el tiempo el objetivo creció: que la app haga el circuito entero que hacía con `/empleo` (buscar, analizar, preparar el CV y la carta, enviar), siempre con el último clic en mis manos.

Además es mi proyecto de portfolio, con el stack que piden las ofertas a las que me presento: ASP.NET Core (.NET 10), EF Core con SQLite, Angular 22 (standalone, signals, zoneless), xUnit, Vitest y GitHub Actions.

## Cronología

| Fase | Fechas | Qué | PR |
|---|---|---|---|
| F0–F2 | 27/10 – 01/11 | Plan, esqueleto, API de candidaturas, tablero y ficha | (antes de los PR) |
| F3 | 06/11 | Importar el registro | (antes de los PR) |
| F4 | 06/11 – 11/11 | Pruebas de viabilidad de la ampliación | — |
| F5 | 11/11 – 13/11 | Documentos, rastreos, perfil, rediseño y «Deshacer» | (antes de los PR) |
| F6 | 13/11 – 14/11 | Inicio con recordatorios, estadísticas y Ajustes | (antes de los PR) |
| F7a | 14/11 – 16/11 | Motor de agentes: cola, ejecutor, bloqueo, API | #1–#4 |
| F7b | 15/11 – 25/11 | Analizar el encaje y leer el texto libre con Claude | #5–#47 |
| Auditoría de tests | 23/11 – 25/11 | Que ningún test pase sin probar nada | #16–#20, #45 |
| F7c | 29/11 – 02/12 | Lanzar el rastreo de ofertas desde la app | #48, #52–#55, #58 |
| F8 | 29/11 – en marcha | Preparar el CV y la carta para una oferta | #56, #57, #59, #61, #64–#69, #71, #73 |
| F14 | 30/11 – en marcha | Editar el perfil desde la app | #60, #62, #72 |

### F0–F2: el plan y el esqueleto (27/10 – 01/11)

**Qué se buscaba.** Un tablero con estados (Detectada → Preparada → Enviada → Entrevista → Oferta, más Descartada y Cerrada) y la ficha de cada candidatura con su historial.

**La primera decisión de peso fue dónde viven los datos.** El arquitecto comparó tres opciones: que la BD fuera la única fuente, que los `.md` lo fueran, o un modelo híbrido. Elegí el híbrido: la BD manda en el estado de las candidaturas y los `.md` siguen siendo el diario que escriben los agentes. La app los lee y nunca los modifica (ver [DECISIONES.md](DECISIONES.md#d01)).

**Qué se construyó.** Las capas Domain, Data, Services y Api, la migración inicial, las reglas de estado puras con sus tests, Scalar para probar la API y el tablero en Angular con arrastrar y soltar. Todo entró en un primer commit el 01/11.

**Problema.** Ese primer commit tenía unas 22.000 líneas, y los siguientes de F3, F5 y F6 rondaban las 13.000. Funcionaban, pero nadie podía revisarlos. Esto acabó en la regla de commits pequeños y un PR por subfase (ver [PROCESO.md](PROCESO.md)).

### F3: importar el registro (06/11)

**Qué se buscaba.** Meter en la BD lo que ya estaba en el registro sin duplicar nada, aunque se importe varias veces.

**Qué se construyó.** Un analizador propio en C# para la tabla del registro, vista previa antes de aplicar e importación idempotente con una clave por empresa, puesto y fecha normalizados. Además, la app genera `radar/candidaturas.md` («NO EDITAR: lo genera RadarEmpleo») para que los agentes de `/empleo` sepan lo que hay en la BD.

**Problema.** El registro solo tenía en tabla las primeras semanas; lo demás estaba en frases sueltas. Importar solo la tabla dejaba fuera la mayoría de las candidaturas, así que hacía falta Claude para el texto libre. Eso se dejó para la F7b.

### Replanificación del 06/11: «Preparar y enviar»

Al cerrar la F3 decidí que la app tenía que hacer todo el ciclo y no solo enseñarlo. El arquitecto replanificó las fases en [PLAN-AMPLIACION.md](PLAN-AMPLIACION.md): preparar el CV y la carta (F8), enviar por correo (F9) y por portal (F10), un modo automático con salvaguardas (F11), el móvil (F12) y la demo pública (F13).

Las reglas quedaron claras desde el principio. Yo elijo cada oferta. En modo manual, la app se para antes del último clic. LinkedIn e InfoJobs nunca van en automático. Y la app no escribe en mi registro de candidaturas.

### F4: pruebas de viabilidad (06/11 – 11/11)

La idea era dedicar un día a comprobar cosas que no se saben sin probar: si `claude -p` puede usar Chrome sin nadie delante, si deja pulsar «Enviar», si el Word de PowerShell molesta a un Word abierto o si se puede mandar correo con Microsoft Graph.

En el repo solo quedó el script de la prueba del correo (`scripts/f4-graph-prueba.ps1`), y la fase no dejó informe. Por eso la F7 empezó con su propio «paso 0» con Claude de verdad: medio plan dependía de cosas que nadie había comprobado.

### F5: documentos, rastreos y perfil (11/11 – 13/11)

**Qué se construyó.** El visor de PDF en la ficha para ver el CV que envié, la bandeja de rastreos (pasar una oferta al tablero con un clic y aviso si la empresa ya está) y la página de perfil, que solo lee `perfil-busqueda.md`.

**Acceso a archivos acotado.** La app solo abre CV y cartas de unas carpetas concretas. Comprueba la ruta, los enlaces duros y la ruta final del archivo ya abierto, para no servir nunca otra cosa, por ejemplo la carpeta con documentos personales (`RutaSegura`).

**Rediseño (12/11).** La app pasó a un neobrutalismo con grises y lima, con el eslogan «¿La de trabajar te la sabes?». La guía está en [DISENO.md](DISENO.md).

**Deshacer (13/11).** Cualquier cambio de estado se puede deshacer durante 10 minutos y vuelve exactamente a como estaba: fechas, motivo de descarte y seguimientos.

**Problema: el primer test que pasaba en Windows y fallaba en Linux.** Los tests de las uniones de carpetas (junctions) fallaron en el CI de ubuntu, porque `ComprobarAbierto` solo valida el archivo abierto en Windows. Se arregló haciendo que esos tests solo se ejecuten en Windows (commit `e1a3c8c`). No fue el último caso.

### F6: Inicio, estadísticas y Ajustes (13/11 – 14/11)

**Qué se construyó.** La pantalla «Hoy», que pasó a llamarse Inicio: lo vencido y lo de hoy con «Hecho», «Posponer» y «Deshacer», los próximos 7 días y las enviadas sin respuesta. También recordatorios con tipo, la hora obligatoria en las entrevistas, estadísticas en su propia página y Ajustes. Al pasar una candidatura a Entrevista u Oferta, el seguimiento pendiente se cierra solo, y el aviso ofrece apuntar la entrevista.

**Problema: el CI en rojo por Prettier.** Después de subir la F6b el CI falló en el paso de formato. En local había avisos de Prettier y los descarté pensando que eran por los finales de línea CRLF de Windows. Eran reales. Además, un archivo formateado en Windows no quedaba estable en Linux. Se arregló formateando sobre una copia con LF, y la causa de fondo se cerró días después con `.gitattributes` (#18).

**Problema: fechas.** Todo va en hora de Madrid. Hay tests con el cambio de hora de marzo, incluida la hora que ese día no existe: un recordatorio a las 02:30 de ese domingo da 400, y al posponer a ese día pasa a las 03:00.

### F7a: el motor de los agentes (14/11 – 16/11)

**Qué se buscaba.** Lanzar Claude Code desde la app de forma segura antes de darle ninguna tarea real.

**El paso 0.** Fueron once comprobaciones con `claude` de verdad, sobre datos inventados y con un tope de 1 USD (el detalle está en [F7-PLAN.md](F7-PLAN.md#resultado-del-paso-0)). Salieron varias sorpresas:
- Con `--agent`, la salida no llega en `structured_output` aunque se pase `--json-schema`. Plan B: sin `--agent`, con una plantilla que pide lo que haría ese agente.
- `--allowedTools "Write(...)"` no deja escribir; `Edit(...)` sí.
- Una regla de lectura con la ruta absoluta `//C:/...` no deniega nada; escrita como `//c/...`, sí.
- `--max-budget-usd` corta, pero se pasa un turno: el coste real puede superar un poco el presupuesto.
- `--setting-sources ""` hace que Claude no cargue mi configuración, mis agentes ni mis skills.

**Qué se construyó.** El dominio de las ejecuciones, la cola guardada en la BD con un procesador en segundo plano (una tarea a la vez, con tope de tiempo y de gasto), el lanzador de `claude.exe` con un Job Object para no dejar procesos huérfanos y el bloqueo compartido con la tarea de rastreo de los lunes. También el hash del registro y del perfil antes y después de cada tarea, y los endpoints de agentes solo desde el PC. Fueron los primeros PR de verdad: #1 a #4.

**Problema.** El test del Job Object tampoco existe en Linux (`fedcce4`), y en Linux el archivo de control abierto por otra copia de la API se reconocía distinto (`a96c862`).

### F7b: el primer trabajo real de Claude (15/11 – 25/11)

**Qué se buscaba.** Dos tareas: analizar si una oferta encaja con mi perfil desde la ficha, y leer con Claude el texto libre del registro en Importación.

**Qué se construyó, por partes:**
- **Descarga segura de la oferta** (#7–#9). La descarga la hace la app, no Claude. Solo conecta por el 443 a direcciones públicas ya comprobadas, con límites de tamaño, tiempo y redirecciones. Antes de gastar nada mira si la oferta sigue abierta, también en los listados públicos de Greenhouse, Lever, Ashby y Workable. Si está cerrada, no gasta y propone descartarla; nunca la descarta sola.
- **AnalizarEncaje** (#11, #12, #31). Claude va sin ninguna herramienta y la oferta, la ficha y el perfil le llegan como datos.
- **Un evaluador del encaje** (#13, #46, #47). Es un conjunto de 20 ofertas inventadas con el encaje esperado y una consola que mide el acierto. No va en `dotnet test` porque gastaría: se lanza a mano con su tope.
- **ExtraerRegistro** (#14, #15, #21, #22, #33–#38). Lee el texto libre y lo combina con la tabla en una vista previa.
- **Las pantallas** (#23–#28, #32, #40–#44). La tarjeta de estado de una tarea, la página `/agentes` y el uso del día en Ajustes, como porcentaje de un tope y sin dólares.

**Problema: el texto libre no cabía.** La primera prueba real (B) se cortó a los 10 minutos sin salida. Se partió el texto en trozos por apartados (#34, #35). La segunda (B2) se cortó por presupuesto en la primera parte. Ahí se vio que lo caro no era la entrada sino la salida, un JSON largo con cada candidatura copiada. Se cambiaron dos cosas: un modelo más ligero (#36) y una salida corta en la que Claude solo devuelve el número de línea y lo que hay que interpretar; la app saca lo demás de la línea real del registro (#37). La tercera prueba (B3) salió bien y la di por buena después de revisar la vista previa.

**Problema: el alias que no era.** El alias `haiku` de la CLI llevaba a Haiku 4.5 y no al modelo nuevo. Se escribió el id completo y se dejó configurable (#38).

**Problema: lo que Claude lee no se aplica solo (H1).** La auditoría de seguridad del cierre encontró que una línea engañosa en el texto libre podía hacer que Claude colara una candidatura inventada o pasara una existente a Descartada, y el front lo aplicaba todo con un botón. El arreglo (#41–#43):
- el estado que dice Claude se contrasta con su línea, y una palabra negada o en una pregunta no cuenta;
- los pasos a Entrevista, Oferta, Descartada o Cerrada que vienen del texto libre nunca se aplican solos;
- en Importación se elige fila a fila, y las filas con aviso salen sin marcar.

**Problema: el PR que se fusionó sin sus arreglos.** El #44 se fusionó en GitHub sin sus dos últimos commits, que eran los arreglos de la revisión de UX y de código. Se descubrió cuatro días después y se recuperaron con cherry-pick en el #50. Desde entonces, antes de fusionar se comprueba que el último commit del PR en GitHub es el que se revisó.

**Problema: la evaluación que murió a mitad.** La primera evaluación del encaje se cortó tras la oferta 15 por un reinicio de Windows, y se perdió el resumen. El evaluador pasó a escribir un resumen parcial después de cada oferta, con códigos de salida claros (#47).

### Auditoría de tests (23/11 – 25/11)

A mitad de la F7b paré para revisar la batería de tests:
- **Tests que pasaban sin probar nada (#16).** Unos 30 tests terminaban con `return;` si no estaban en Windows, así que en el CI de Linux salían en verde sin hacer nada. Entre ellos estaban los de seguridad de rutas. Ahora usan atributos propios (`FactSoloWindows`, `FactConEnlacesSimbolicos`…) y salen como omitidos, con el motivo en español.
- **Hora real y pausas fijas (#17).** Se cambiaron por relojes fijos y por una espera que sondea con tope y dice qué falta.
- **Finales de línea (#18).** No había `.gitattributes` y el PC tenía `core.autocrlf=true`, así que los textos de varias líneas de los tests no eran iguales en Windows y en Linux. Además, el PDF de ejemplo se trataba como texto y la copia de trabajo salía dañada.
- **Tests de API que repetían los del servicio (#20)** y **tests que faltaban (#45)**, como los cambios de hora de octubre, los bordes del descargador o el proceso de Windows que no entra en el Job Object.

### F7c: el rastreo desde la app (29/11 – 02/12)

**Qué se construyó.** «Buscar ofertas nuevas con Claude» en Rastreos (#52, #54, #58). Esta vez Claude sí tiene herramientas, pero acotadas: WebFetch solo a una lista de portales y webs de empleo, WebSearch libre y sin leer archivos. El perfil y las ofertas ya vistas le llegan como datos. Las ofertas con enlaces de fuera de la lista no se descartan: se apartan con su motivo para que yo las revise.

**El bloqueo con los rastreos de fuera (#53).** Mis rastreos con `/empleo` los lanzo a mano, así que lo importante fue un párrafo en la skill para que una sesión de `/empleo` espere si la app tiene el bloqueo. El script de los lunes se arregló aparte, fuera del repo: `claude.exe` directo, porque `claude.cmd` cortaba el prompt de varias líneas, y UTF-8 con BOM, porque PowerShell 5.1 leía mal las tildes.

**En paralelo** cerré los hallazgos bajos de la auditoría (#49): un 413 en vez de un 500 con cuerpos enormes, un `Origin` ajeno rechazado, imágenes remotas bloqueadas en el Markdown con una CSP y la documentación de la API solo en desarrollo y desde el PC. También endurecí AnalizarEncaje antes de reutilizar el patrón en la F8 (#51).

### F8: preparar el CV y la carta (29/11 – en marcha)

**Qué se busca.** Desde la ficha de una oferta, pulsar «Preparar CV y carta» y obtener un CV y una carta en PDF de una página, adaptados, revisados por un segundo Claude y vinculados a la candidatura.

**La decisión de fondo.** El plan del 06/11 decía que el agente `redactor-cv` escribiría los archivos. El paso 0 de la F7 ya había enseñado que `--agent` no devuelve salida estructurada y que esos agentes usan PowerShell para tocar archivos. El arquitecto propuso darle la vuelta: Claude, sin herramientas, propone textos para tramos numerados del documento, y la app escribe el .docx con OpenXml y el PDF con un Word oculto. Así ningún Claude escribe en disco (ver [DECISIONES.md](DECISIONES.md#d10)).

**Qué se ha construido:**
- **Leer y editar el .docx** (A1, #67). El documento se parte en tramos (`p12.t2`), se marcan los fijos (años, niveles de idioma, contacto, direcciones web), se aparta el texto que no se ve y se escribe sobre una copia conservando el formato. Pasó cinco rondas de revisión.
- **El PDF con Word** (A2, #61). Un Word nuevo y oculto, con las macros apagadas y en solo lectura. Nunca se mata un Word que enseña una ventana, porque podría tener abierto un documento mío.
- **Los nombres y la escritura en la carpeta de la semana sin pisar nada** (A3, #57).
- **La preparación en la BD** (B1, #59). Una máquina de estados con una sola preparación activa por candidatura y una copia de la BD antes de cada migración.
- **Las reglas que Claude no puede saltarse** (B2, #65). Una página, sin cifras ni niveles de idioma nuevos, sin direcciones web nuevas y sin restos de la empresa del CV de partida. Lo que no cumple vuelve a Claude para que lo corrija.
- **Las tareas Redactar y Revisar** (#64, #68) y **el orquestador** que las encadena con hasta dos vueltas de corrección (#69).
- **El servicio del front y el diálogo** (#66, #73).

**Problema: un .docx de 30 KB que tiraba la API.** El revisor construyó un .docx con 800 tablas anidadas. El SDK de OpenXml las recorre de forma recursiva y el proceso moría con un `Stack overflow`, que no se puede capturar. El arreglo fue revisar el zip antes de abrirlo, con topes de profundidad y de tamaño. En la siguiente ronda volvió a salir el mismo fallo por otro camino: las partes partidas en trozos (`word/document.xml/[0].piece`…). `System.IO.Packaging` las junta, pero la revisión previa miraba cada trozo por separado y no veía la profundidad total. Como Word nunca guarda así, ahora un archivo con trozos se rechaza con «guárdalo de nuevo en Word» (`79a48cb`).

**Problema: texto que no se ve.** Un CV puede llevar texto oculto, blanco sobre blanco o del color del fondo de una celda. Ese texto no debe llegar a Claude ni contar como contenido. Se hizo con una lista blanca: solo cuenta como visible lo que tiene un formato que se sabe que se ve. Hubo que afinarla con los estilos de tabla de Word, el gris claro D9D9D9 y los efectos de sombra o reflejo, y ponerle un presupuesto para que un documento con muchas tablas no tuviera el proceso ocupado minutos.

**Problema: el tope que no cabía.** El tope por preparación era de 4,00 USD y no cabía el peor caso con todos los presupuestos enteros. Lo subí a 4,50, y «Reintentar» no se lo salta (#71). La optimización del gasto espera a que la app esté terminada.

### F14: el perfil desde la app (30/11 – en marcha)

**Qué se busca.** Editar `perfil-busqueda.md` por secciones desde la app (F14a) y, después, que Claude proponga mejoras que acepto una a una (F14b). Es el primer archivo mío que la app escribe, así que la mayor parte del trabajo es no perderlo nunca:
- solo guarda si el archivo sigue siendo el que se leyó (comprobado por su hash);
- no guarda mientras Claude trabaja, para lo que usa el bloqueo compartido;
- deja una copia previa fuera de la carpeta Curriculum (las 30 últimas);
- sustituye el archivo de una vez desde un temporal y lo vuelve a leer para comprobarlo.

**Qué se ha construido.** El documento partido en secciones sin cambiar un byte del resto (#60), el escritor (#62) y la API (#72).

**Problema: el test que en Windows pasaba por casualidad.** El #70 tenía un test que comprobaba que guardar el perfil con una preparación en marcha da 409. En Windows pasaba, pero no por la regla: pasaba porque Windows no deja borrar un archivo abierto. En el CI de Linux el guardado se hacía. El fallo era real: cada instancia del bloqueo solo conocía sus propias ejecuciones. Ahora las ejecuciones con el bloqueo abierto se apuntan para todo el proceso, y el test deja el bloqueo cerrado para probar la regla y no el sistema de archivos. Al arreglarlo salió otro caso: si un antivirus tiene abierto el archivo de bloqueo cuando una tarea termina, el archivo no se borra, y eso habría impedido guardar el perfil hasta una hora. Ahora un bloqueo olvidado no cuenta como ocupado. El #70 se cerró y lo sustituyó el #72.

## Estado a 04/12/2026

**Hecho y en uso:**
- tablero, fichas, Deshacer, importación con vista previa, documentos, rastreos, perfil (lectura), Inicio con recordatorios, estadísticas y Ajustes;
- tres tareas con Claude: analizar el encaje, leer el texto libre del registro y buscar ofertas nuevas;
- `/agentes` con el historial de tareas y el uso del día.

**F8 a medias.** Están el .docx, el PDF, las reglas, Redactar, Revisar, el orquestador, el servicio del front y el diálogo. Faltan el manejador que escribe los documentos (D2), revisar y publicar (D3), la API (D4), el panel de progreso (E3), el cierre y la prueba real con Claude.

**F14 a medias.** Está la API para editar el perfil. Faltan la pantalla (a4), el cierre y toda la F14b.

**Pruebas reales pendientes**, cada una con su tope y mi OK: el encaje con dos ofertas reales (una abierta y otra cerrada), la evaluación completa de las 20 ofertas y el primer rastreo desde la app.

## Lo que queda, en este orden

1. **F8**: preparar el CV y la carta.
2. **F14**: el perfil desde la app.
3. **F9**: enviar por correo.
4. **F13**: la demo pública con datos inventados.
5. **F10**: enviar por portal, con el último clic mío.
6. **F12**: el móvil.
7. **F15 y F16**: preparar entrevistas y propuestas para LinkedIn (solo propone, nunca publica).
8. **F11**: el modo automático, al final o recortado.

El porqué de este orden está en [DECISIONES.md](DECISIONES.md#d20).
