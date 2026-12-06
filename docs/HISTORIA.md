# Historia de RadarEmpleo

Cómo ha ido el proyecto fase a fase: qué buscaba cada una, qué se construyó, los PR que importan y los problemas que salieron por el camino. Las decisiones están explicadas una a una en [DECISIONES.md](DECISIONES.md), la forma de trabajar en [PROCESO.md](PROCESO.md) y el código por dentro en [ARQUITECTURA.md](ARQUITECTURA.md). Los planes de cada fase están en [planes/](planes/).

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
| F8 | 29/11 – 05/12 | Preparar el CV y la carta para una oferta, la prueba real y el texto de la oferta | #56–#107, #116, #120, #121, #127, #133, #135, #139 (salteados) |
| F14 | 30/11 – 04/12 | Editar el perfil desde la app y que Claude proponga mejoras | #60, #62, #72, #75, #78, #79, #84, #87, #100–#109 (salteados) |
| F9 | 04/12 – 05/12 | Enviar la candidatura por correo (falta la prueba real) | #85–#115 (salteados), #130, #134, #149, #156, #160 |
| F13 | 04/12 – en marcha | Demo cerrada, comprobador de datos personales, datos de ejemplo y lista para publicarse | #117–#119, #123, #125, #128, #129, #132, #138, #140–#142, #146, #148, #158, #162 |
| Mantenimiento | 05/12 | Angular 22.3, paquetes de npm, fallos que vio el tester, tests más limpios, Dependabot y xUnit v3 | #136, #137, #144, #145, #147, #153, #155, #159, #166 |
| Seguridad | 05/12 – 06/12 | Las webs del Rastreo, las cabeceras, los enlaces solo http, https y mailto, la foto de toda la Curriculum y los arreglos de la auditoría del portal | #161, #164, #167, #179, #181 |
| Documentación | 05/12 – 06/12 | Planes y decisiones al día, el README, los planes aprobados de la F10, la F12 y «Volver a revisar», y `docs/` ordenado con los planes aparte | #143, #154, #157, #174, #178, #180, #185 |
| Mantenimiento y CI | 06/12 | CI más estricto, Dependabot también para NuGet y npm, parches, tests de tiempo que fallaban con el PC cargado y el token de cancelación en todos los tests | #183, #184, #187, #189, #197, #201, #203, #210 |
| Volver a revisar | 05/12 – 06/12 | Pasar otra vez el revisor por una preparación terminada (la API y la pantalla) | #168, #191 |
| F10 | 05/12 – en marcha | Enviar por portal: el dominio, el servicio, las respuestas habituales, la hoja, la demo y las respuestas de formulario con Claude | #165, #170–#172, #182, #190, #193, #194, #196, #199, #200, #204, #208, #209 |
| F12 | 05/12 – en marcha | El móvil: un token por móvil, el canal remoto cerrado sin él, el límite de canjes, la página `/vincular`, el bloque en Ajustes y la PWA | #169, #173, #176, #198, #202, #206, #207 |
| Inicio en mosaico | 06/12 | Inicio con el mismo mosaico que la web de presentación | #205 |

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

Al cerrar la F3 decidí que la app tenía que hacer todo el ciclo y no solo enseñarlo. El arquitecto replanificó las fases en [PLAN-AMPLIACION.md](planes/PLAN-AMPLIACION.md): preparar el CV y la carta (F8), enviar por correo (F9) y por portal (F10), un modo automático con salvaguardas (F11), el móvil (F12) y la demo pública (F13).

Las reglas quedaron claras desde el principio. Yo elijo cada oferta. En modo manual, la app se para antes del último clic. LinkedIn e InfoJobs nunca van en automático. Y la app no escribe en mi registro de candidaturas.

### F4: pruebas de viabilidad (06/11 – 11/11)

La idea era dedicar un día a comprobar cosas que no se saben sin probar: si `claude -p` puede usar Chrome sin nadie delante, si deja pulsar «Enviar», si el Word de PowerShell molesta a un Word abierto o si se puede mandar correo con Microsoft Graph.

En el repo solo quedó el script de la prueba del correo (`scripts/f4-graph-prueba.ps1`, que se retiró el 06/12/2026 porque ya nada lo usaba), y la fase no dejó informe. Por eso la F7 empezó con su propio «paso 0» con Claude de verdad: medio plan dependía de cosas que nadie había comprobado.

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

**El paso 0.** Fueron once comprobaciones con `claude` de verdad, sobre datos inventados y con un tope de 1 USD (el detalle está en [F7-PLAN.md](planes/cerrados/F7-PLAN.md#resultado-del-paso-0)). Salieron varias sorpresas:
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

### F8: preparar el CV y la carta (29/11 – 04/12)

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
- **La API** (D4, #74). Cada 409 lleva su `codigo` desde el dominio, la cola y el orquestador, y ya no se deduce comparando textos. Si no se puede encolar, la preparación recién creada se borra para no bloquear la candidatura.
- **El manejador de Redactar** (D2, en dos PR: #76 y #77). Primero se comprueba lo que propone Claude: el esquema exacto, que no vacíe más de tres tramos y que no cuele caracteres que se convertirían en otros («10³» no puede acabar como «103»). Después se escribe el .docx sobre una copia en la carpeta de la preparación, se pasa a PDF y se comprueba que tenga una página. El CV original no se toca nunca. Y antes de pagar, se rechaza un CV de partida que lleve el nombre de otra empresa en una parte que no se puede cambiar.

- **Revisar y publicar** (D3, en dos PR: #80 y #81). El revisor comprueba sus citas letra a letra; si aprueba, los documentos se copian a la carpeta de la semana sin pisar ni borrar nada (si ya hay uno idéntico, se reutiliza) y la candidatura pasa a Preparada. Con fallos tras la última vuelta queda «Quedármela así», que publica tal cual sin gasto.
- **El panel de la preparación en la ficha** (E3, #103) y **el aviso en cualquier pantalla** (E3b, #105). El panel enseña el paso, las correcciones, cada fallo con su arreglo y qué cuesta cada salida. El aviso sale cuando una preparación termina, falla o espera algo, siempre con el nombre de la empresa, y al arrancar la app retoma las que estaban trabajando aunque no se abra su ficha.
- **La auditoría de seguridad** (#93, #95). Las carpetas de preparaciones terminadas hace más de 60 días se borran al arrancar, los logs dejan de guardar rutas y nombres de CV, y las reglas se afinan en los dos sentidos: se cazan direcciones web disfrazadas (`evil . com / x`) y dejan de saltar falsos positivos como «.NET/C#» o «inglés» confundido con una empresa.
- **El cierre** (#107). Una errata que no estaba en ningún literal («La ruta de el CV de partida»: salía al componer el texto), los avisos en impersonal, Revisar distingue entre «la limpieza se ha llevado los documentos, empieza otra» y «falta un archivo», y un `GET /api/preparaciones?activas=true` con las preparaciones en marcha de todas las candidaturas.

**Con el #107, la F8 queda cerrada en el código el 04/12.** Faltaba la prueba real con Claude y Word, con su tope y mi OK.

**La prueba real (04/12, #116).** Una preparación de principio a fin con `claude` y Word de verdad, sobre copias. Le puse un tope de 5 USD y gastó 2,52. Funcionó, y dejó cuatro arreglos:
- la carta salía con la fecha de la carta de partida; ahora lleva la del día en que se redacta (hora de Madrid), se fija una sola vez y el revisor y las correcciones usan esa misma ([D39](DECISIONES.md#d39));
- la carta no se emparejaba con su CV cuando el stack del nombre tenía varias palabras («Java_Angular»); ahora sí, sin partir nunca el nombre de una empresa, y ante la duda no se elige ninguna;
- si Claude se queda sin uso, lo dice con su propio mensaje, sin confundirlo con el límite de contexto, y una tarea por partes no lanza las que quedan;
- sin stack sugerido, el nombre previsto del CV ya no lleva la palabra «Stack» de relleno.

**Las sugerencias sobre partes fijas (#121).** La prueba real enseñó otro problema. Un año o un nivel de idioma dejaban fijo el tramo entero, así que un resumen de perfil largo con un año dentro no se podía adaptar, y lo que el revisor veía mal ahí acababa como una sugerencia más que nadie aplicaba. Ahora un año o un nivel solo fijan una línea corta de datos (menos de 20 palabras), y al reescribir un párrafo se comprueba que conserva sus años, niveles y cantidades. Lo que el revisor ve mal en una parte fija sale aparte, en una lista de «revisar a mano» que enseñan la ficha («Lista: revisa N cosas»), el panel y el borrador del correo ([D43](DECISIONES.md#d43)).

**Las ofertas de LinkedIn (#120).** Nunca se leían: piden iniciar sesión, y el análisis y la redacción trabajaban solo con los datos de la ficha. Había dos caminos, leer la ficha pública para invitados o pegar el texto a mano, y elegí los dos ([D42](DECISIONES.md#d42)). La revisión de seguridad de esta pieza miró SSRF, inyección en el prompt y textos enormes. El campo para pegar el texto en la ficha va en un PR aparte.

**El texto de la oferta en la ficha (05/12, #127 y #133).** La ficha sabe ahora si el último análisis pudo leer la oferta (`ofertaLeida`). Si no pudo, bajo el resumen sale «Pegar el texto de la oferta», que abre el bloque nuevo de la ficha con el foco en el campo; si ya está pegado, recuerda volver a analizar. Cambiar el enlace por otro de la misma oferta de LinkedIn (mismo id, distinta forma de la dirección) ya no borra el texto pegado, y la API y la web reconocen la misma oferta con la misma regla. Pasó tres vueltas de revisión: entre otras cosas, quitar el texto se puede deshacer y avisa si la candidatura ha cambiado entre medias.

Los dos PR se rehicieron: los primeros (#124 y #131) tenían en un test direcciones con forma de correo, y el trabajo «Datos personales» del CI revisa cada commit del PR. Como no se hace force-push, salieron ramas nuevas con el arreglo metido en el commit que lo introducía.

**Lo último de la auditoría de seguridad (#139).** Una página de 2 MB con miles de elementos ocultos repetidos tardaba unos 2 segundos de CPU en pasar a texto. Ahora buscar dónde acaban los ocultos tiene un tope para toda la página, y pasado el tope el resto se trata como texto. Con 2 MB baja de unos 2 s a unos 200 ms. El test no mide contra un reloj fijo, sino contra la misma página sin ocultos, para no fallar en una máquina lenta.

El #135 dejó en lenguaje llano los últimos textos de la API: el aviso de «Mejorar el perfil» ya no habla de «##» y el resumen del rastreo deja la primera persona («2 ofertas apartadas…»).

**Lo que salió en las revisiones de D3 y E3:**
- **Reintentar no debe volver a pagar.** Si, tras aprobar el revisor, fallaba la copia de los documentos a la carpeta de candidaturas, «Reintentar» repetía la revisión: volvía a gastar, podía perder la aprobación o quedarse parado por el tope. Ahora se guarda el veredicto y Reintentar solo copia, sin gasto ([D31](DECISIONES.md#d31)). Además, cancelar en mitad de la publicación dejaba archivos sueltos, así que publicar pasa a hacerse dentro del cerrojo de la cola.
- **Un aviso que pesaba 170 kB.** El aviso global de «tu preparación ha terminado» se cargaba en el arranque y engordaba la primera pantalla unos 170 kB; se pasó a cargar aparte con `import()`. La revisión siguiente vio que ese `import()` sin `.catch` hacía que los tests acabaran con error aunque todos pasaran (NG0205, por cargar después de destruir el inyector). También salió que el aviso de Material solo muestra uno a la vez: un aviso de preparación podía cerrar un «Deshacer» que estaba en pantalla. Ahora los avisos que llegan solos esperan su turno, como mucho tres, y no caducan.
- **El foco perdido.** Si la preparación terminaba con la confirmación de «Cancelar» abierta, el foco caía en `<body>` y quien usa teclado o lector de pantalla se perdía. Y había un test de foco que seguía pasando aunque se borrara la lógica que debía probar.

**Problema: un .docx de 30 KB que tiraba la API.** El revisor construyó un .docx con 800 tablas anidadas. El SDK de OpenXml las recorre de forma recursiva y el proceso moría con un `Stack overflow`, que no se puede capturar. El arreglo fue revisar el zip antes de abrirlo, con topes de profundidad y de tamaño. En la siguiente ronda volvió a salir el mismo fallo por otro camino: las partes partidas en trozos (`word/document.xml/[0].piece`…). `System.IO.Packaging` las junta, pero la revisión previa miraba cada trozo por separado y no veía la profundidad total. Como Word nunca guarda así, ahora un archivo con trozos se rechaza con «guárdalo de nuevo en Word» (`79a48cb`).

**Problema: texto que no se ve.** Un CV puede llevar texto oculto, blanco sobre blanco o del color del fondo de una celda. Ese texto no debe llegar a Claude ni contar como contenido. Se hizo con una lista blanca: solo cuenta como visible lo que tiene un formato que se sabe que se ve. Hubo que afinarla con los estilos de tabla de Word, el gris claro D9D9D9 y los efectos de sombra o reflejo, y ponerle un presupuesto para que un documento con muchas tablas no tuviera el proceso ocupado minutos.

**Problema: el tope que no cabía.** El tope por preparación era de 4,00 USD y no cabía el peor caso con todos los presupuestos enteros. Lo subí a 4,50, y «Reintentar» no se lo salta (#71). La optimización del gasto espera a que la app esté terminada.

### F14: el perfil desde la app (30/11 – 04/12)

**Qué se busca.** Editar `perfil-busqueda.md` por secciones desde la app (F14a) y, después, que Claude proponga mejoras que acepto una a una (F14b). Es el primer archivo mío que la app escribe, así que la mayor parte del trabajo es no perderlo nunca:
- solo guarda si el archivo sigue siendo el que se leyó (comprobado por su hash);
- no guarda mientras Claude trabaja, para lo que usa el bloqueo compartido;
- deja una copia previa fuera de la carpeta Curriculum (las 30 últimas);
- sustituye el archivo de una vez desde un temporal y lo vuelve a leer para comprobarlo.

**Qué se ha construido.** El documento partido en secciones sin cambiar un byte del resto (#60), el escritor (#62), la API (#72), la pantalla para editar cada sección (#75) y el cierre de la parte A (#78). Con el #78, la F14a queda terminada el 04/12.

**La pantalla (#75).** Valida en vivo con las mismas reglas que la API, tiene vista previa, guarda con Ctrl+S y no deja perder lo escrito: pregunta al cancelar o salir, y un guardado que falla con el editor cerrado deja un borrador que se recupera. Cada 409 se trata por su `codigo`: si el perfil cambió fuera, lo vuelve a leer y conserva lo escrito. Y nunca guarda en otra sección: si no está claro cuál es, no deja guardar.

**Problema: ¿qué línea es la que falla?** Una sección no puede tener líneas que empiecen por `#` ni caracteres invisibles, y el error tiene que decir dónde. Al principio decía el número de línea. En el cierre se cambió por cómo empieza la línea, para no obligar a contarlas. La revisión vio el problema: en un perfil hay líneas repetidas (`---`, `-`) y con el principio solo ya no se sabía cuál era. Se quedó con las dos cosas: «La línea 3 («## Otra») empieza por «#»…». El texto sale igual en la API (C#) y en el front (TypeScript), y cada lado tiene tests espejo del otro ([D30](DECISIONES.md#d30)).

**Por qué no se puede editar.** La página dice ahora la razón concreta: desde el móvil, en la demo, con la edición desactivada, desde otro sitio, archivo que no está en UTF-8 o demasiado largo. La API la manda en `motivoNoEditable` sin filtrar nada sensible, y si algún día aparece un motivo nuevo, la pantalla lo enseña tal cual en vez de disfrazarlo de otro. De paso, los avisos dejaron de hablar en primera persona.

**F14b: que Claude proponga mejoras (04/12).** La tarea `MejorarPerfil` (#79) va sin herramientas, con un tope de 1,00 USD y 10 minutos, y como mucho 15 propuestas. Cada una señala una línea por su número y dice si la cambia, añade o quita y por qué. El «antes» no lo copia Claude: lo pone la app desde el archivo. El prompt le prohíbe inventar experiencia. No hace falta migración porque las tareas se guardan como texto en la BD.
- **El manejador** (#84) le pasa el perfil con las líneas numeradas y las 60 candidaturas más recientes, sin empresa ni enlace. Si la salida no cumple el esquema se rechaza entera; si cumple, cada propuesta que rompe una regla (tocar un título, colar un enlace o caracteres invisibles, un `---` que convertiría la línea de al lado en título) se descarta sola con su motivo. Sin candidaturas, no llama a Claude ni gasta.
- **Las propuestas van ligadas al hash del perfil que vio Claude.** Si el perfil cambia mientras Claude trabaja, no se guarda nada; si cambia después, la API (#87) avisa y no deja aplicarlas ([D37](DECISIONES.md#d37)). Antes de guardar se valida el resultado combinado, sección a sección.
- **El front, en cuatro PR apilados** (#100, #102, #104, #106). El bloque «Mejorar el perfil» con el gasto junto al botón; la tarea se sigue mientras se usa la página. Cada propuesta es una tarjeta con «Ahora» y «Quedaría» (o «Se quita», «Se añade») y su porqué, y se revisa una tanda por sección. Se guardan las marcadas de una vez o se descartan todas, con «Deshacer». Con una sección a medio editar no se guarda nada. Desde el móvil, la página dice que esto se pide desde el PC.

- **El cierre** (#109). Ningún texto de «Mejorar el perfil» enseña ids internos ni jerga del archivo, y los motivos de las propuestas descartadas van en lenguaje llano (un test los recorre todos). Hay dos avisos distintos de «perfil cambiado», según cambie mientras Claude lo lee o después, y ninguno culpa a quien lo usa. Si al guardar chocan varias propuestas, la API dice cuáles y la página las marca con texto, no solo con color, y lleva el foco a la primera.

**Con el #109, la F14 queda cerrada el 04/12.**

**Problema: el test que en Windows pasaba por casualidad.** El #70 tenía un test que comprobaba que guardar el perfil con una preparación en marcha da 409. En Windows pasaba, pero no por la regla: pasaba porque Windows no deja borrar un archivo abierto. En el CI de Linux el guardado se hacía. El fallo era real: cada instancia del bloqueo solo conocía sus propias ejecuciones. Ahora las ejecuciones con el bloqueo abierto se apuntan para todo el proceso, y el test deja el bloqueo cerrado para probar la regla y no el sistema de archivos. Al arreglarlo salió otro caso: si un antivirus tiene abierto el archivo de bloqueo cuando una tarea termina, el archivo no se borra, y eso habría impedido guardar el perfil hasta una hora. Ahora un bloqueo olvidado no cuenta como ocupado. El #70 se cerró y lo sustituyó el #72.

### F9: enviar por correo (04/12)

**Qué se busca.** Mandar la candidatura por correo desde la app, con el CV y la carta que preparó la F8, sin gasto de Claude.

**El plan del arquitecto** son 16 PR. El envío va por Microsoft Graph, con el inicio de sesión por código de dispositivo. Antes de mandar nada hay una vista previa con su hash, y solo `confirmar` con ese hash envía: si algo cambió entre lo que vi y lo que se manda, no sale ([D32](DECISIONES.md#d32)). Los adjuntos los elige el servidor, no el navegador, y un envío fallido nunca se reintenta solo. Como el 202 de Graph no garantiza que el correo llegue, el estado tras enviar es «Sin confirmar».

**Lo que salió al planificar.** La F8 dejó a medias el camino del correo: Redactar puede escribir el texto del correo pero se pide sin él (`ConCorreo=false`), y la preparación tiene los campos `CanalPrevisto` y `DestinoCorreo` sin usar todavía. La F9 los aprovecha. El riesgo principal es registrar la app en Entra ID con una cuenta personal. El plan quedó aprobado el 04/12 (las 12 decisiones recomendadas).

**Qué se ha construido el mismo 04/12:**
- **Enviar por Graph sin riesgo de mandarlo dos veces** (B2, #85). Una sola petición por una conexión nueva, para que el cliente HTTP no pueda repetir el envío por su cuenta. Un 202 es enviado; un rechazo claro (400, 401, 403, 429…) dice por qué no salió; todo lo demás (un 5xx, un tiempo agotado, un corte a mitad) queda «sin confirmar» y nunca se reintenta solo.
- **Conectar la cuenta** (#86, #88, #89, #90, #97). Inicio de sesión con código de dispositivo, el token cifrado con DPAPI y el bloque «Correo» en Ajustes. El código solo se ve en el PC.
- **El dominio y la tabla** (#91, #92, #94). Validación del destino, el asunto y el cuerpo (sin caracteres invisibles que escondan texto en la vista previa), la plantilla fija y el resumen con su hash ([D33](DECISIONES.md#d33)). La BD garantiza como mucho un envío abierto por candidatura.
- **El lector de adjuntos** (#99). Solo el CV y la carta vigentes de la preparación, leídos de la carpeta de la semana. Si el PDF no tiene la huella que guardó la revisión, no se adjunta. Máximo 2,5 MB.
- **El borrador** (#101). «Enviar por correo» propone la dirección del último correo que salió a esa empresa, la plantilla fija y los dos PDF, cada uno marcado como CV o carta ([D34](DECISIONES.md#d34)). Si solo falla la carta, va el CV con un aviso del motivo.
- **El servicio del front** (#96) y `radar/envios.md` para que `/empleo` vea los envíos (#98).

- **El diálogo «Enviar por correo»** (#108). De, Para, Asunto, el cuerpo y los adjuntos con su insignia CV o Carta. Intro no envía: solo el botón, que dice a quién va y con qué ([D35](DECISIONES.md#d35)). Mientras se envía, el diálogo no se cierra.
- **Confirmar el envío** (#110). Un solo correo aunque se pulse dos veces o haya dos pestañas: cada «Enviar correo» espera su turno y, al entrar, ve si el anterior ya lo mandó ([D36](DECISIONES.md#d36)). Los PDF se releen justo antes y se mandan exactamente esos bytes. Si sale, la candidatura pasa a Enviada con su seguimiento a 7 días; si Outlook lo rechaza, vuelve a borrador con el motivo; si no se sabe, queda «Sin confirmar» con «Sí, salió» y «No salió». Al arrancar, lo que se quedó a medio enviar pasa a «Sin confirmar».
- **La API** (#111), con ocho endpoints. Leer se puede desde cualquier sitio; cambiar algo, solo desde el PC. Si Outlook rechaza el permiso, la conexión pasa a «Caducado» y Ajustes pide volver a conectar, y desde el #113 sigue así tras reiniciar.
- **El panel en la ficha** (#114). «Revisar y enviar por correo» es la acción principal de una candidatura Preparada, y «Marcar enviada» pasa a «Ya la envié por mi cuenta». El panel enseña el último correo según su estado, y desde el móvil solo se lee.
- **El cierre** (#115). Con el correo de la app a medias, la candidatura no puede pasar a Enviada a mano, arrastrándola en el tablero ni al importar el registro ([D38](DECISIONES.md#d38)). Y «Enviar correo» no manda nada si, con el borrador abierto, la candidatura ya ha salido de Preparada.

**Lo que salió en las revisiones.** Con «Sí, salió», la candidatura pasaba a Enviada con la fecha de la confirmación, no con la del día en que salió el correo, y el seguimiento a 7 días contaba desde ahí. Ahora cuenta desde el envío (#110) y, si la confirmación llega más de una semana tarde, el seguimiento queda para hoy en vez de nacer vencido (#113). También salió un caso raro con dos API sobre la misma BD: una podía dar por cortado al arrancar un correo que la otra estaba enviando. Ahora solo lo hace la API que tiene la BD, y si Outlook acepta uno ya dado por cortado, queda Enviado con su nota (#110).

**Con el #115, la F9 queda cerrada en el código el 04/12.** Falta la prueba real con la app registrada en Entra ID.

**Deshacer tampoco se salta la regla (05/12, #130).** Arrastrar a Enviada con el correo a medias ya daba 409, pero «Deshacer» (por ejemplo, de Entrevista a Enviada) podía devolverla a Enviada sin mirar el correo. Ahora comprueba lo mismo antes de guardar nada.

**«Ya lo he corregido» (05/12, #134, la API).** Cuando el revisor deja cosas para revisar a mano ([D43](DECISIONES.md#d43)), se corrige el Word y el correo no podía adjuntar ese PDF. Con este botón la app vuelve a sacar el PDF del Word corregido, comprueba que tenga una página, lo pone en lugar del anterior, quita los avisos de ese documento y lo deja en el borrador del correo. Es la única vez que la app sustituye un archivo en la carpeta Curriculum ([D44](DECISIONES.md#d44)).

**La pantalla de «Ya lo he corregido» (05/12, #149, #156, #160).** Con la preparación Lista y avisos «revisar a mano», junto a los avisos sale «Ya lo he corregido (el CV / la carta)», que dice qué Word abrir y que hay que guardarlo. La revisión de UX vio que, si no habías guardado el Word, la app decía «Listo» y quitaba los avisos igual: ahora, si el Word no ha cambiado desde que lo preparó, responde 409 y pide guardarlo. Después, el tester vio que en el móvil el error quedaba debajo de la barra de pestañas (#156). Y en la demo, en el móvil o con los agentes apagados, donde el botón no existe, los avisos dejaron de nombrarlo y dicen qué hacer sin él (#160).

### F13: la demo cerrada y el comprobador de datos personales (04/12 – en marcha)

**Qué se busca.** Publicar una demo de la app con datos inventados sin que se pueda colar nada mío: ni un archivo de la carpeta Curriculum, ni la BD de verdad, ni un dato personal en el repositorio, que es público. El plan del arquitecto, en 11 PR, está en [F13-PLAN.md](planes/F13-PLAN.md).

**La demo cerrada por construcción (#117).** La revisión encontró una fuga grave: si `appsettings.Local.json` estaba junto a la app, la demo también lo cargaba, y con él las rutas de verdad. Quien la visitara habría visto mi carpeta Curriculum. Se arregló de raíz, no con un parche: en la demo ese archivo se quita de la configuración aunque alguien lo añada, y además la demo no arranca si cualquier cosa podría tocar datos reales ([D40](DECISIONES.md#d40)):
- Claude, Word, la descarga de ofertas y el correo se registran apagados, y al arrancar se comprueba que siguen así;
- no arranca con la BD por defecto (tampoco a través de un enlace), con una BD en la raíz de una unidad ni con una carpeta Curriculum que no sea la suya;
- solo escucha por un canal propio, «Publico», y solo en el entorno Production.

Pasó dos vueltas de revisión de código y tres de auditoría de seguridad, con cada fallo reproducido. Entre otras cosas, salió que la regla «la Curriculum de la demo puede estar en TMP o TEMP» no valía, porque esas variables se pueden apuntar a cualquier carpeta del perfil.

**El comprobador de datos personales (#118, #119).** Una consola que busca teléfonos, DNI y NIE, IBAN, correos, rutas con el nombre de usuario, enlaces de LinkedIn y claves en el árbol de git, en una carpeta o en todo el historial ([D41](DECISIONES.md#d41)). Lo que es solo mío (nombre, teléfono…) va en una lista privada que nunca entra en el repo, y lo que encuentra sale siempre tapado. Pasó cuatro rondas de revisión y una auditoría, y cada una encontró una forma nueva de que se le escapara algo o de tirarlo:
- un emoji o un archivo bloqueado lo hacían caerse;
- una ruta con espacios duros no se tapaba entera;
- las cifras de la lista privada saltaban dentro de un trazado SVG;
- un zip o un PDF preparados para ocupar gigas al abrirlos («bombas»);
- en el historial, un texto marcado como binario o renombrado después no se leía.

El README del comprobador dice lo que no ve (homoglifos, base64, imágenes…), para que nadie lo tome como una garantía. Todavía no corre en el CI: eso va en el PR siguiente.

**Problema: un test que fallaba a veces (#122).** El test de principio a fin del rastreo salía en rojo de vez en cuando en el CI; le pasó al propio #117, que pasó al relanzarlo. El 202 de la API trae la ejecución tal como está al responder, y el Claude falso, sin ninguna espera, a veces terminaba antes. No era un fallo de la app, porque un rastreo de verdad tarda minutos. Ahora el falso espera a que el test haya mirado el 202, sin pausas ni reintentos, y se ejecutó 30 veces seguidas sin fallar.

**El comprobador, en el CI (#123, #125).** Primero se limpió el árbol: el nombre que llevan los archivos que prepara la app sale de la configuración (`Preparacion:NombreArchivos`), los correos de los tests pasan a dominios reservados y cada excepción va en `permitidos.json` con su texto exacto. Después, el trabajo «Datos personales» del CI revisa en cada PR el árbol, los commits, sus mensajes, el título y la descripción, siempre con el comprobador de la rama base y no con el del PR. La lista privada llega por un entorno de GitHub; sin ella, avisa de que hay que revisarlo a mano.

**Los datos de ejemplo (#128, #138).** La demo se siembra al arrancar y cada hora: candidaturas en todos los estados, recordatorios, un rastreo, análisis de encaje, preparaciones (una lista con su CV y carta, otra con fallos y otra con error) y propuestas para el perfil, todo inventado y con fechas relativas a hoy. La carpeta de la demo se monta aparte y se cambia de una vez, sin pasar por ningún enlace, y la BD solo se vacía si lleva la marca de la demo. El auditor repitió 300 veces cada carrera con enlaces y no salió nada fuera.

**Solo lectura en la demo (#129, #141).** En la demo se ven las preparaciones, los documentos, el correo y las propuestas del perfil, pero no se puede lanzar nada, vincular documentos ni importar: la API responde 403 antes de leer la petición y la web no enseña esos botones.

**El aviso de la demo (#140).** Una franja fija arriba dice «Demo con datos inventados: se restablece cada hora.», y Ajustes y el correo explican lo que la demo no hace. La revisión pidió que los «⋮» y las flechas del tablero no pasaran por encima de la franja y que su alto se restara donde hay cosas pegadas arriba.

**Problema: dos PR en verde que juntos rompían main (#132).** El #128 hizo que la demo arrancara con datos, y el #129 traía un test que contaba un solo documento y una sola candidatura. Cada uno pasaba solo; fusionados uno detrás de otro, main quedó en rojo. El test pasó a comparar con lo que había antes de la petición.

**Lista para publicarse, sin publicar (05/12, #148).** La demo ya se puede desplegar, pero nada se despliega solo: `render.yaml` lleva el despliegue automático apagado, y publicarla lo hago yo a mano en Render. En la demo, la API limita las peticiones por IP (429), no acepta cuerpos de más de 64 KB, tampoco por trozos, y no arranca con un `AllowedHosts` vacío o con comodines. La imagen de Docker va sin root y falla si lleva el archivo de configuración local. Un trabajo nuevo del CI construye la imagen, la arranca y prueba la web, el 404 de la API, el host ajeno y el 413. La revisión de seguridad pidió cambios en la primera vuelta y lo aprobó en la segunda. Al pasar por el CI de Linux salieron dos diferencias con Windows: un `curl` con dos cabeceras `Host` se quedaba con la buena y habría dado 200 sin avisar, y la carpeta temporal del runner está dentro de su perfil, que la demo rechaza.

**Los envíos de ejemplo (05/12, #158).** La demo siembra tres correos: uno enviado, un borrador esperando mi OK (con un resumen que coincide con los PDF del disco) y uno sin confirmar, además del radar escrito con el exportador real. Desde la demo los seis endpoints de envíos dan 403. Antes (#146), la revisión había visto que, al resembrar de madrugada, lo sembrado «de hoy» salía terminado a horas que aún no habían llegado.

**Problema: cualquiera podía llenar la demo (05/12, #162).** La auditoría de seguridad dio un hallazgo alto: un visitante podía crear miles de candidaturas hasta el siguiente resembrado (2.000 eran 22 MB y cada alta pasaba de 0,1 a 2,7 s). Ahora hay topes de filas para toda la demo, un límite de 30 escrituras por minuto e IP, las escrituras de los visitantes no reescriben el radar y la BD se compacta tras cada siembra. Los topes son de todos y no de cada visitante, y altos para que no los alcance quien prueba la app ([D54](DECISIONES.md#d54)).

### Mantenimiento (05/12)

Angular sube a 22.3 (#136) porque la versión anterior traía un Vite con una vulnerabilidad alta en el servidor de desarrollo; `npm audit` queda a cero. Y el tester, en la regresión de main, vio dos fallos menores (#137): la ficha repetía la modalidad («Remoto / Remoto») y Rastreos decía «No hay nada nuevo.» con ofertas aún por mirar.

**Más limpieza (#144, #145, #147, #153).** Los tests dejan de dejar carpetas en el temporal del sistema y barren las de ejecuciones cortadas de más de un día. Sin propuestas del perfil, la API responde 204 en vez de 404, que dejaba un error rojo en la consola. Un test de Angular que fallaba solo con el PC cargado esperaba con un tiempo fijo a que se cargara una página; ahora espera a que el router la cree, y su comentario, que explicaba mal por qué, se corrigió. Y suben los parches y menores de npm, con `marked` fijada para que cada subida pase por los tests de los enlaces.

**Dependabot y el comprobador (#155, #159).** Los primeros PR de Dependabot fallaban en «Datos personales»: el comprobador tomaba por un correo personal la firma del commit, el buzón de soporte de GitHub. Además, subir la imagen de Docker a .NET 11 rompía una app en .NET 10, así que los saltos de versión mayor en Docker se harán a mano. Después, el escáner de secretos de GitHub abrió una alerta por una clave inventada de los tests del comprobador. Los datos de ejemplo se partieron para que no parezcan claves reales.

**Los tests pasan a xUnit v3 (#166).** Con Microsoft.Testing.Platform, como se aprobó en [D53](DECISIONES.md#d53). Salen el adaptador de VSTest, `Microsoft.NET.Test.Sdk` y coverlet, que no se usaba, y el proyecto de tests pasa a ser un ejecutable. El CI exige ahora un mínimo de tests descubiertos: si un cambio de configuración deja de encontrarlos, sale en rojo en vez de dar verde con cero. Una trampa del cambio: en v3, `IAsyncLifetime` ya incluye `IAsyncDisposable`, y si una clase implementa también `IDisposable`, xUnit solo llama a `DisposeAsync`. La limpieza de esas clases se pasó ahí.

### Seguridad: hallazgos de la auditoría (05/12)

**Las webs que Claude abre de serie (#161).** La versión de Claude Code de ese día dejaba abrir de serie unas 90 webs aunque no estuvieran en la lista de portales del Rastreo. Ahora el Rastreo las bloquea una a una con reglas que se miran antes que esa lista. También se apartan, con aviso, las ofertas cuyo enlace lleva datos de más (salvo el identificador de la oferta y los parámetros de seguimiento conocidos), y todas las respuestas llevan una CSP completa y otras cabeceras de seguridad.

**Enlaces que abrían el Explorador o Word (#164).** Los informes del Rastreo los escribe Claude con contenido de webs, y en la demo cualquiera escribe notas. Un enlace `search-ms:` o `ms-word:` en ese texto se podía pulsar y abría el Explorador o Word contra un recurso remoto, una vía de phishing. Ahora ([D60](DECISIONES.md#d60)) la web solo pinta como enlace `http:`, `https:` y `mailto:` (y los relativos y las anclas); cualquier otro esquema sale como texto. Se comprueba dos veces, la segunda sobre el HTML ya leído, para que no importe cómo venga escrito el enlace. Los informes del Rastreo enseñan su HTML escrito, porque el prompt pide que no lleven. El revisor probó más de 40 formas de colar un esquema. El PR sustituye al #163: un test llevaba una ruta de ejemplo con un nombre de usuario, el comprobador de datos personales la marcaba en cada commit y la rama se rehízo sin ella.

**La foto de toda la Curriculum (#167).** El Rastreo es la única tarea con Claude que puede escribir en la carpeta Curriculum, y solo se vigilaba lo que se esperaba que tocara. Ahora la app hace una foto de toda la carpeta antes y otra después: ruta, tamaño y fecha de cada archivo, y el hash solo de lo modificado en los últimos segundos. Si cambia o aparece algo que no es su informe, la ejecución queda en Error con las rutas y el informe no se aplica. Lo que escribe la propia app mientras tanto («Dar por lista», «Ya lo he corregido», el radar) no cuenta, pero solo si el archivo tiene justo el contenido que ella apuntó. El mensaje ya no pide reintentar, porque eso vuelve a gastar: dice qué ha cambiado y que, si has sido tú, no pasa nada ([D59](DECISIONES.md#d59)). Pasó dos revisiones. Por dentro, en el recorrido 15 de [ARQUITECTURA.md](ARQUITECTURA.md).

**La foto, sin falsos positivos (06/12, #181).** La foto solo recordaba el último hash que la app había apuntado en cada ruta. Si una exportación de `radar/envios.md` apuntaba su hash y luego fallaba al escribir, en el disco seguía la exportación anterior, correcta, y el Rastreo acababa en Error por un cambio que era de la propia app. Ahora guarda los 16 últimos apuntes de cada ruta y vale cualquiera. En el mismo PR, las direcciones de las ofertas se escriben en `radar/*.md` con los caracteres de Markdown escapados, para que una URL no pueda colar un enlace o una etiqueta en lo que lee `/empleo`.

**La carta con caracteres invisibles (06/12, #179).** La auditoría del portal vio que la hoja copiaba tal cual caracteres que no se ven (de ancho cero, controles de dirección, los «tag» de Unicode). Con ellos se pueden esconder instrucciones para la IA de un portal, y yo las pegaría sin enterarme. Ahora, si la carta lleva alguno, la hoja no da el texto y avisa; los emojis compuestos siguen pasando. Y un `.docx` con una relación a una parte que no existe ya no da 500: cuenta como archivo no válido.

### Volver a revisar una preparación (05/12, en marcha)

**La API (#168).** Una preparación Lista o Con fallos se puede pasar otra vez por el revisor sin empezar de cero, dentro del mismo tope de 4,50 USD ([D48](DECISIONES.md#d48), [VOLVER-A-REVISAR-PLAN.md](planes/VOLVER-A-REVISAR-PLAN.md)). Si la revisión falla, se cancela o se corta (por un cierre de emergencia o un reinicio), la preparación vuelve a como estaba, con un aviso. Si una Lista vuelve sin fallos, no se publica nada.

**Lo que salió en la revisión.** Una preparación corregida a mano con «Ya lo he corregido» no se puede volver a revisar (409 `PreparacionNoRevisable`): el revisor lee la propuesta de la app, no el Word corregido, y si encontraba fallos, «Quedármela así» habría vuelto a dejar vigente el documento sin corregir. Quedó apuntado en D48. Además, «Usarla igualmente» sin documentos nuevos ya no deja una nota falsa en la ficha. La pantalla va en otro PR.

### F10: enviar por portal (05/12 – en marcha)

**Qué se busca.** Que una candidatura por LinkedIn, InfoJobs o la web de una empresa también quede registrada como enviada desde la app. Solicito yo en mi navegador con una hoja que lo trae todo preparado, porque las condiciones de esos portales prohíben automatizar ([D45](DECISIONES.md#d45)). El plan está en [F10-PLAN.md](planes/F10-PLAN.md).

**El dominio (#165).** Una solicitud por portal empieza pendiente y acaba en «Ya la he enviado» o descartada. La migración `EnviosPortal` deja una sola solicitud abierta por candidatura, sea cual sea el canal. Los enlaces de LinkedIn de más de 254 caracteres se guardan cortos, como `/jobs/view/{id}`, en vez de dar 400.

**El servicio y la API (#171).** Crear un envío por canal, la hoja de solicitud (el enlace, los PDF, el texto de la carta sacado del Word y los avisos) y «Ya la he enviado», solo desde el PC. Este último deja la candidatura en Enviada con su seguimiento a 7 días y la confirmación pegada en la nota, y el doble clic no repite nada. Si arrastro a Enviada una candidatura con la hoja abierta, o llega ahí por Deshacer o por la importación, la solicitud se cierra como enviada en el mismo guardado (la D7 del plan).

**Las respuestas habituales (#170 y #172).** Una sección de `perfil-busqueda.md` con líneas `- **Pregunta**: respuesta`, que luego usarán la hoja y la tarea que propone respuestas ([D46](DECISIONES.md#d46)). Si la sección no existe, se crea al final sin tocar un byte de lo de antes; si tiene líneas que no son respuestas, no se edita como lista, para no perderlas. El guardado reutiliza el de la F14 (409 si el archivo cambió). En la página Perfil, un editor de pregunta y respuesta comprueba lo mismo que la API, con el texto ya limpio, y la lista sin guardar no se pierde con un 409 ([D57](DECISIONES.md#d57)).

**Lo que salió en las revisiones.**
- En el #165, el canal se deducía del enlace de la oferta. Se cambió: manda el canal previsto en la preparación, o el correo, como en la F9, y el del enlace queda solo como propuesta ([D55](DECISIONES.md#d55)).
- En el #171, «Deshacer» podía sacar de Enviada una candidatura cuya solicitud por portal ya constaba como enviada, y esa solicitud quedaba enviada para siempre con la candidatura sin enviar. Ahora da 409 ([D56](DECISIONES.md#d56)).
- Queda por decidir si el texto de confirmación del portal va también en `radar/envios.md`. Haría falta una columna nueva en un archivo que lee `/empleo`; de momento va solo en la nota.

**Las respuestas habituales, más cómodas (06/12, #182).** Lo que vio el tester: Intro en «Pregunta» enviaba el formulario y saltaba «La respuesta está vacía»; ahora pasa a la respuesta. Los contadores cuentan lo mismo que la validación, y tras un 409 sale un solo aviso que dice cuántas respuestas han cambiado fuera de la app, para saber qué se pisa al guardar.

**Un PDF cambiado ya no bloquea «Ya la he enviado» (06/12, #193).** Si el CV o la carta del disco ya no eran los revisados, «Ya la he enviado» daba 409. Pero en un portal la app no envía nada: cuando lo pulso, los PDF ya están subidos, y negarse dejaba la solicitud pendiente aunque hubiera salido. Decidí que se acepte y quede escrito en la nota, y que la hoja avise lo primero, antes de enviar, si alguno ha cambiado desde la revisión ([D61](DECISIONES.md#d61)). El correo de la F9 sigue sin enviar un PDF distinto del revisado, porque ahí sí lo manda la app.

**La hoja en la ficha (06/12, #193 y #196).** La ficha de envío ofrece «Enviar por el portal» junto al correo cuando la preparación o el enlace dicen LinkedIn, InfoJobs o la web de la empresa. La hoja junta la oferta (se abre en otra pestaña, solo `https`), los PDF para descargar, la carta y las respuestas habituales para copiar, «Ya la he enviado» y «Descartar». Con la oferta cerrada queda un solo botón, «Enviar por el portal igualmente». Desde el móvil y en la demo la hoja no ofrece ninguna acción, aunque la API dijera que se puede.

**La demo (06/12, #199).** Siembra una solicitud por LinkedIn ya enviada, con el texto que devolvió el portal, y otra por InfoJobs pendiente, cuya hoja se ve entera pero sin «Ya la he enviado». Un test pasa el comprobador de datos personales sobre todo lo sembrado.

**Claude responde los formularios (06/12, #190 y #204).** Los portales suelen hacer preguntas («¿Cuántos años de experiencia tienes con .NET?»). Pego las preguntas y la tarea `ResponderFormulario` propone las respuestas, sin herramientas, con un tope de 0,30 USD y 3 minutos. Cada respuesta trae una cita, y la app la comprueba en C#: tiene que estar literal en mis respuestas habituales, en el perfil o en el CV, contener todos los números de la respuesta y compartir al menos una palabra con la pregunta. Esta última regla la aprobé yo: una cita cierta pero sin relación con lo que se pregunta no debe colar. Si no cumple, la pregunta va a «Necesita tu respuesta». Ahí van también siempre el salario, la salud, la edad, los permisos y los consentimientos, aunque Claude conteste, salvo que tenga una respuesta habitual de ese tema, y entonces sale como «Revísala». Los teléfonos, DNI, correos y direcciones los escribo siempre yo. El #204 pasó dos vueltas de revisión de código y una verificación con unos 80 casos dudosos. Para probarlo hacían falta teléfonos y DNI inventados que sí parecieran reales, y el comprobador de datos personales los frenaba: entraron antes, como excepciones con su texto exacto (#194, #200).

**Las preguntas en la hoja (06/12, #208 y #209).** En la hoja pego hasta 30 preguntas y pulso «Responder con Claude». Cada una sale con su estado: «Propuesta», con la cita y «Copiar»; «Revísala», en ámbar; o «Necesita tu respuesta», con un campo y «Guardar en mis respuestas habituales», para que no me la vuelva a preguntar. Guardar lee el perfil justo antes y lo guarda con su hash, así que no pisa un cambio hecho fuera. El PR 7 del plan se partió en dos por tamaño: primero los servicios (#208, unas 250 líneas) y después la hoja (#209). Aun partido, el segundo pasó de lo habitual, casi todo por los tests.

### F12: el móvil (05/12 – en marcha)

**Qué se busca.** Usar la app desde el móvil por Tailscale, con un código por móvil ([D49](DECISIONES.md#d49) a [D52](DECISIONES.md#d52), [F12-PLAN.md](planes/F12-PLAN.md)).

**El token del móvil (#169).** Hasta ahora, cualquier proceso del PC que llegara al endpoint «Remoto» podía leer y cambiar candidaturas. Ahora, por ese canal, cada `/api` y `/health` pide el token de un móvil vinculado; sin él, 401. Para vincular, el PC genera un código de un solo uso que vale 10 minutos y va en el QR; el móvil lo canjea y recibe su token, del que la BD solo guarda el hash. Vincular y desvincular, solo desde el PC. Por dentro, en el recorrido 16 de [ARQUITECTURA.md](ARQUITECTURA.md).

**Lo que salió en la auditoría.** Cuatro menores, arreglados en el mismo PR: `canjear` no lee más de 1 KB, el último uso se apunta sin tumbar la petición si la BD está bloqueada, los canjes fallidos quedan en el log sin el código y, si no se puede guardar el móvil, el código no se gasta. Quedó para después el límite de 5 canjes por minuto: detrás de `tailscale serve` todas las peticiones llegan desde la misma dirección, así que un límite «por IP» no serviría.

**El límite de canjes (06/12, #173).** `canjear`, la única ruta del canal remoto que no pide token, admite como mucho 5 intentos por minuto entre todos los móviles; el sexto da 429 con `Retry-After` y no vincula nada aunque el código sea bueno. Es global hasta tener el informe del paso 0, y que sea global sigue pendiente de mi OK ([D58](DECISIONES.md#d58)).

**La página `/vincular` (06/12, #176).** El móvil abre la dirección del QR, la página quita el código de la barra de direcciones, lo canjea una sola vez y guarda el token. Desde ahí, un interceptor lo pone en cada petición a la propia API y a ninguna otra dirección; si la API responde que el móvil ya no está vinculado, lo olvida y vuelve a `/vincular`. La revisión pidió cinco arreglos, entre ellos que dos pestañas abiertas no se pisen el token y que una respuesta tardía con el token viejo no borre el nuevo. Falta probarlo con un móvil de verdad, en el paso 0. Por dentro, en el recorrido 16 de [ARQUITECTURA.md](ARQUITECTURA.md).

**Problema: el comprobador vio un correo donde había un ataque.** Uno de los tests de la revisión comprueba que el token no sale hacia una dirección que solo se parece a la de la API, una que empieza igual que `http://pc:5180` pero sigue con una `@` y un dominio de un atacante: para el navegador, lo de antes de la `@` es un usuario y el servidor de verdad es el de después. El comprobador de datos personales leyó el puerto, la `@` y ese dominio como un correo y lo marcó. Se rehízo con el dominio reservado `example.com`, que prueba lo mismo y no parece de nadie.

**El móvil en Ajustes (06/12, #198 y #202).** Ajustes tiene un bloque «Móvil» con la lista de móviles y su último uso, un aviso si alguno lleva tiempo sin usarse, «Volver a vincular» y «Desvincular». «Vincular un móvil» abre un diálogo con el QR, que caduca con una cuenta atrás y deja de consultar en cuanto el móvil se vincula. Si al PC le falta la dirección de Tailscale, el bloque dice qué clave falta. El QR se dibuja con `<path>`, sin `innerHTML`, y la revisión comprobó que se lee en las capturas en claro y en oscuro.

**El canje del QR, a prueba de abusos (06/12, #206).** Antes, cualquier web abierta en el navegador podía gastar los 5 intentos por minuto y bloquear la vinculación. Ahora una petición desde otra web da 403 y una que no es JSON da 415, sin gastar intentos: solo cuentan los códigos bien formados que no valen. La respuesta con el token va con `no-store`, para que no quede en ninguna caché. Al escanear un QR nuevo, el código anterior de ese móvil deja de valer en la misma transacción. Y la API solo acepta los nombres de la propia máquina (`AllowedHosts`) aunque se arranque desde otra carpeta, para que una web con DNS rebinding no pueda hablar con ella.

**Problema: el límite que dejaba pasar más de 5.** El límite se comprobaba dentro de un cerrojo, pero la hora se leía antes de entrar. Con muchos canjes a la vez, uno con la hora un poco anterior podía entrar después que otro; el límite lo tomaba como un reloj que va hacia atrás y vaciaba la cuenta. Ahora la hora se lee dentro del cerrojo, y la cuenta solo se reinicia si el reloj retrocede más de un minuto, como en un cambio de hora del sistema. Un test lanza 64 canjes a la vez con códigos que no valen: salen exactamente 5 respuestas 409 y 59 respuestas 429.

**La app en el móvil (06/12, #207).** El móvil puede instalar RadarEmpleo como app (PWA). Un service worker guarda lo último que se leyó de Hoy, las candidaturas, las fichas y las estadísticas; si el PC no responde en 10 segundos, la app lo enseña con el aviso «El PC no responde. Lo que ves es de las HH:MM». La hora sale de la cabecera `Date` de la respuesta guardada, no del reloj del móvil, para que diga de cuándo son de verdad los datos. Al desvincular el móvil se borran las cachés, y se repasan después por si llega tarde alguna respuesta. Cuando hay una versión nueva, avisa con un botón para recargar. La web compilada la sirve la propia API, y `scripts/compilar-web.ps1` la sustituye de una vez: si algo falla, queda la anterior.

**Problema: tres migraciones el mismo día.** Las del #165, el #168 y el #169 se hicieron a la vez en ramas distintas. Las dos últimas se volvieron a generar en orden (`EnviosPortal`, `VolverARevisar` y `DispositivosMovil`) para que cada una tuviera su fecha y el modelo completo, y el #169 se apiló sobre el #168. La lección está en [PROCESO.md](PROCESO.md).

### Mantenimiento y CI (06/12)

**Un CI más estricto (#184).** Salió de una auditoría de mantenimiento ([D64](DECISIONES.md#d64)). Un push nuevo a un PR cancela la ejecución anterior, salvo en `main`, donde cada push se revisa entero; cada trabajo tiene un tiempo máximo; el build de .NET trata los avisos como errores; y el mínimo de tests descubiertos sube a 6.000, para que una configuración rota no dé verde con la mitad. Dependabot, que solo miraba Docker y Actions, vigila también NuGet y npm cada semana, con los parches y las menores agrupados.

**Lo demás.** Los parches de .NET 10.0.15 y Scalar 2.21 entran sin avisos con `-warnaserror` (#187). Tres tests de tiempo con topes fijos fallaban con el PC cargado; dos pasan a medir que el coste no crece al cuadrado y el otro espera más al proceso simulado (#189). El Claude falso de los datos de ejemplo cambiaba un tramo que no existe en la plantilla, así que la preparación de ejemplo acababa con fallos en vez de lista (#183). Y el README cuenta el CI, el árbol de carpetas y la demo con Docker como están hoy (#185).

**El aviso silenciado de xUnit v3, resuelto (#197, #201, #203, #210).** Al pasar a xUnit v3 quedó apagado con un `NoWarn` el aviso xUnit1051, que pide pasar a cada llamada el token de cancelación del test para que una ejecución cortada no deje trabajo colgado. Se hizo en cuatro tandas, para que cada PR fuera mecánico y fácil de revisar: cada línea es la original más `TestContext.Current.CancellationToken`, y los tests que prueban la cancelación con su propio token no se tocaron. Con el #210 sale el `NoWarn` y el build con `-warnaserror` sigue limpio.

**Problema: un PR fusionado antes de que pasaran sus tests (#210).** El CI se relanza al editar la descripción de un PR, pero esa ejecución solo pasa «Datos personales»: los trabajos de .NET, Angular y Docker salen como omitidos. En el #210, editar la descripción lanzó esa ejecución corta, que acabó en verde en medio minuto, y el PR se fusionó mientras el trabajo de .NET de la ejecución del código seguía corriendo. Esta vez terminó en verde, y el CI de `main` tras la fusión también, pero no se había esperado a los tests. La lección está en [PROCESO.md](PROCESO.md).

### Documentación ordenada y el repositorio, público (06/12)

**`docs/` ordenado (#178, #180).** En la raíz de `docs/` había 16 documentos. Quedan seis y un índice ([README.md](README.md)); los planes pasan a [planes/](planes/) y los de las fases cerradas a [planes/cerrados/](planes/cerrados/), todos con `git mv` para no perder su historial ([D63](DECISIONES.md#d63)). Se corrigieron 69 rutas en 18 archivos y un script comprobó los 290 enlaces relativos de los `.md`. Antes hubo que tocar el comprobador de datos personales (#178): lee su configuración de la rama base, así que sus excepciones para `docs/` tenían que valer en subcarpetas antes de mover nada.

**El repositorio sigue público.** El escáner de secretos de GitHub había abierto una alerta por una clave inventada de los tests del comprobador (ver «Dependabot y el comprobador», más arriba). Me planteé ponerlo privado y decidí que no: la alerta se cerró como «usada en tests» y el repo sigue público, porque es el portfolio ([D62](DECISIONES.md#d62)).

### La web de presentación y el mosaico (06/12)

La página que presenta la app vive en un repositorio aparte, `RadarEmpleo-web`, enlazado desde el README y publicada en GitHub Pages. Enseñaba el recorrido en un carrusel que pasa solo. Lo descarté: con un carrusel no se ve todo de un vistazo. De cuatro maquetas, elegí un mosaico (el estilo «bento»), con un visor que abre los vídeos sin salir de la página, y textos mínimos: un título y una frase como mucho, sin explicar lo que ya se ve ([D65](DECISIONES.md#d65)).

**Más legible en escritorio (RadarEmpleo-web #13).** Cada tarjeta enseña su título y su frase sin pulsar, y los vídeos y las capturas se ven enteros. Quité los botones de ampliar y de pausa: cada vídeo se reproduce una sola vez y se queda en su último fotograma, y con «reducir movimiento» o el ahorro de datos no arranca ninguno. Se probó de 360 a 1920 px de ancho sin que se recortara ningún texto.

**Inicio, también en mosaico (#205).** Vi las capturas del antes y el después y lo aprobé. «Para hoy» es la tarjeta grande y las cifras van al lado: candidaturas activas, entrevistas de la semana (que filtran la lista), tasa de respuesta (lleva a Estadísticas) y el calendario. «Enviadas sin respuesta» va en naranja y sin plegar. En el móvil, al filtrar desde el resumen, la vista baja al resultado.

## Estado a 06/12/2026

**Hecho y en uso:**
- tablero, fichas, Deshacer, importación con vista previa, documentos, rastreos, perfil (lectura y edición por secciones desde el PC), Inicio con recordatorios, estadísticas y Ajustes;
- las tareas con Claude: analizar el encaje, leer el texto libre del registro, buscar ofertas nuevas, preparar el CV y la carta y mejorar el perfil;
- `/agentes` con el historial de tareas y el uso del día.

**F8 cerrada**, con la prueba real hecha y sus arreglos (#116, #121), las ofertas de LinkedIn (#120) y el campo para pegar el texto de la oferta (#133).

**F14 cerrada** (#109).

**F9 cerrada en el código** (#115), con «Ya lo he corregido» (#134 la API y #149 la pantalla). Falta la prueba real con la app registrada en Entra ID.

**F10 en marcha.** La parte asistida está entera en el código: el dominio (#165), el servicio y la API de la hoja (#171), las respuestas habituales (#170, #172, #182), la hoja en la ficha (#193, #196), la demo (#199) y las respuestas de formulario con Claude (#190, #204, #208, #209). Falta el cierre con una prueba real. Que Claude rellene el portal en un navegador aislado (la F10c) depende de unas pruebas de viabilidad que aún no se han hecho.

**F12 en marcha.** Están el token del móvil (#169), el límite de canjes (#173, endurecido en el #206), la página `/vincular` (#176), el bloque «Móvil» en Ajustes con el QR (#198, #202) y la PWA (#207). Faltan la prueba con Tailscale de verdad (el paso 0), endurecer los canales, el bloque «Esperan tu OK», los avisos y el cierre con el móvil real.

**Volver a revisar:** hecha, con la API (#168) y la pantalla, «Pedir otra revisión» en el panel de la preparación (#191).

**F13 en marcha.** Están la demo cerrada, el comprobador en el CI, los datos de ejemplo con sus correos (#158), la solo lectura, el aviso, todo lo necesario para publicarla (#148) y sus topes (#162). Faltan la auditoría del historial con la lista privada, publicarla en Render, que hago yo con mi OK, y el cierre.

**Pruebas reales pendientes**, cada una con su tope y mi OK: el encaje con dos ofertas reales (una abierta y otra cerrada), la evaluación completa de las 20 ofertas, el primer rastreo desde la app y el primer correo.

## Lo que queda, en este orden

1. **F9**: la prueba real del correo.
2. **F13**: la demo pública con datos inventados (en marcha).
3. **F10**: enviar por portal (en marcha). Plan aprobado el 05/12 ([F10-PLAN.md](planes/F10-PLAN.md)): en LinkedIn e InfoJobs la app prepara una hoja con todo y solicito yo, porque sus condiciones prohíben automatizar ([D45](DECISIONES.md#d45)).
4. **F12**: el móvil (en marcha). Plan aprobado el 05/12 ([F12-PLAN.md](planes/F12-PLAN.md)): la misma web instalada como PWA, por Tailscale y con un código por móvil ([D49](DECISIONES.md#d49) a [D52](DECISIONES.md#d52)).
5. **F15 y F16**: preparar entrevistas y propuestas para LinkedIn (solo propone, nunca publica).
6. **F11**: el modo automático, al final o recortado.

El porqué de este orden está en [DECISIONES.md](DECISIONES.md#d20).
