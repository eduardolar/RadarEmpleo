# Registro de decisiones

Las decisiones que han dado forma a RadarEmpleo, al estilo ADR y en corto. Cada una tiene fecha, contexto, decisión, alternativas descartadas y consecuencias. Casi todas siguieron el mismo camino: el arquitecto proponía opciones con una recomendada y yo decidía. El detalle está en los planes de cada fase.

## Índice

| # | Decisión | Fecha |
|---|---|---|
| [D01](#d01) | Modelo híbrido: la BD manda en el estado y la app nunca escribe mis `.md` | 27/10/2026 |
| [D02](#d02) | SQLite con EF Core, y Angular Material en vez de Ionic | 27/10/2026 |
| [D03](#d03) | Solo en local, con dos endpoints: «Local» para el PC y «Remoto» para el móvil | 27/10/2026 |
| [D04](#d04) | El ciclo completo antes que el móvil y la demo, y el último clic siempre mío | 06/11/2026 |
| [D05](#d05) | Partir la F7 y empezar con un «paso 0» con Claude de verdad | 14/11/2026 |
| [D06](#d06) | Lanzar `claude.exe` directamente, sin `claude.cmd` | 14/11/2026 |
| [D07](#d07) | Claude sin herramientas: los datos se los da la app y su salida se valida | 14/11/2026 |
| [D08](#d08) | En pantalla, uso estimado en porcentaje y nunca dólares | 14/11/2026 |
| [D09](#d09) | Commits pequeños y un PR por subfase | 14/11/2026 |
| [D10](#d10) | F8: Claude propone textos por tramo y la app escribe el .docx y el PDF | 30/11/2026 |
| [D11](#d11) | Reglas en C# antes que el revisor, y tramos fijos que no se tocan | 30/11/2026 |
| [D12](#d12) | Tope de 4,50 USD por preparación, y «Reintentar» no se lo salta | 03/12/2026 |
| [D13](#d13) | Primero terminar la app y después optimizar el gasto | 03/12/2026 |
| [D14](#d14) | Una sola preparación activa por candidatura | 30/11/2026 |
| [D15](#d15) | Un 409 con `codigo` para cada conflicto | 03/12/2026 |
| [D16](#d16) | El perfil solo se edita desde el PC | 30/11/2026 |
| [D17](#d17) | Copia de la BD antes de cada migración | 02/12/2026 |
| [D18](#d18) | Leer el texto libre por partes, con un modelo ligero y salida corta | 24/11/2026 |
| [D19](#d19) | Lo que lee Claude del texto libre nunca cambia un estado solo | 24/11/2026 |
| [D20](#d20) | Orden de las fases que quedan | 03/12/2026 |
| [D21](#d21) | Un PR revisado y con el CI en verde se fusiona sin esperar, comprobando antes el commit | 23/11/2026 |
| [D22](#d22) | Revisión en paralelo: solo lo grave y lo medio bloquea | 18/11/2026 |
| [D23](#d23) | Comprobar sin IA si la oferta sigue abierta, antes de gastar | 15/11/2026 |
| [D24](#d24) | Analizar el encaje sobrescribe, pero guarda lo anterior en una nota | 14/11/2026 |
| [D25](#d25) | Tras un reinicio no se relanza nada solo | 14/11/2026 |
| [D26](#d26) | El rastreo desde la app, con WebFetch solo a una lista de dominios | 29/11/2026 |
| [D27](#d27) | Concurrencia optimista: la ficha se edita con la versión leída | 23/11/2026 |
| [D28](#d28) | Al pasar a Entrevista se cierra el seguimiento y no se inventa otro | 13/11/2026 |
| [D29](#d29) | Una preparación «Lista» pasa sola a Preparada, con «Deshacer» | 30/11/2026 |
| [D30](#d30) | Un error del perfil nombra la línea por su número y por cómo empieza | 04/12/2026 |
| [D31](#d31) | Si falla la publicación, «Reintentar» solo copia y no vuelve a pagar la revisión | 04/12/2026 |
| [D32](#d32) | F9: el correo solo sale al confirmar la vista previa con su hash | 04/12/2026 |
| [D33](#d33) | El hash del resumen incluye la cuenta «De» y los PDF se releen justo antes de enviar | 04/12/2026 |
| [D34](#d34) | Cada adjunto dice si es el CV o la carta; no se adivina por el nombre del archivo | 04/12/2026 |
| [D35](#d35) | Intro no envía el correo: solo el botón «Enviar correo» | 04/12/2026 |
| [D36](#d36) | Un solo «Enviar correo» a la vez en todo el proceso | 04/12/2026 |
| [D37](#d37) | Las propuestas de mejora del perfil van atadas al hash del perfil que vio Claude | 04/12/2026 |

---

<a id="d01"></a>
## D01 · Modelo híbrido: la BD manda en el estado y la app nunca escribe mis `.md` (27/10/2026)

- **Contexto.** Mis candidaturas ya estaban en archivos Markdown que escriben los agentes de `/empleo`: el registro, el perfil y los informes de rastreo.
- **Decisión.** La BD manda en el **estado** de las candidaturas y los `.md` siguen siendo el **diario**. La app los lee con una interfaz que solo tiene métodos de lectura (`ILectorCurriculum`) y los importa con vista previa. Escribe un único archivo propio, `radar/candidaturas.md`, para que los agentes sepan lo que hay en la BD.
- **Descartado.** (a) La BD como única fuente: había que reescribir la skill y seis agentes, y con la app apagada no se registraría nada. (b) Los `.md` como única fuente: analizarlos cada vez es frágil y las notas de la app no tendrían sitio.
- **Consecuencias.** Hay dos sitios con datos, así que hacen falta reglas claras: la importación nunca hace retroceder un estado, nunca borra y no pisa las notas. Desde la F7, la app calcula el hash del registro y del perfil antes y después de cada tarea de Claude, y avisa en rojo si cambian. La F14 es la primera excepción, y por eso va con copia previa y hash (ver [D16](#d16)).

<a id="d02"></a>
## D02 · SQLite con EF Core, y Angular Material en vez de Ionic (27/10/2026)

- **Contexto.** Es una app personal que corre en un PC, y quería usar el stack que piden las ofertas.
- **Decisión.** SQLite: un archivo, nada que instalar, los tests con el mismo motor y gratis en la demo. Angular Material y el CDK con Tailwind para el front.
- **Descartado.** SQL Server, porque exige instalar un servidor para una sola persona; cambiar de motor después es configuración. Ionic, porque exige `zone.js` y choca con el Angular zoneless.
- **Consecuencias.** Algunas migraciones de SQLite reconstruyen tablas y no son atómicas. De ahí sale [D17](#d17).

<a id="d03"></a>
## D03 · Solo en local, con dos endpoints: «Local» para el PC y «Remoto» para el móvil (27/10/2026)

- **Contexto.** La app maneja datos personales y, más adelante, lanzará procesos que gastan uso de Claude.
- **Decisión.** La API escucha solo en localhost, con dos endpoints de Kestrel con nombre. «Local» es para el navegador del PC y es el único desde el que se usa Claude. «Remoto» es para el móvil, que entrará por Tailscale. El canal se reconoce por el nombre del endpoint, no por un número de puerto escrito en el código, y «Local» exige además que la conexión venga de la propia máquina.
- **Descartado.** Publicar la API en internet. Usar el puerto escrito en el código: eso se cambió en la F7a.
- **Consecuencias.** Todo lo que lanza a Claude o escribe archivos lleva un filtro (`[SoloPcConAgentes]`, `[SoloPc]`) que da 403 por el remoto.

<a id="d04"></a>
## D04 · El ciclo completo antes que el móvil y la demo, y el último clic siempre mío (06/11/2026)

- **Contexto.** Al cerrar la F3 quise que la app hiciera lo mismo que `/empleo`: rastrear, analizar, adaptar el CV y enviar.
- **Decisión.** Se replanificó todo ([PLAN-AMPLIACION.md](PLAN-AMPLIACION.md)). Yo elijo cada oferta. En manual, la app se para antes del último clic. LinkedIn e InfoJobs nunca van en automático. La app no escribe en mi registro: deja `radar/envios.md` y `/empleo` lo pasa al registro.
- **Descartado.** Mandar candidaturas en masa. Copiar de otros proyectos el envío sin revisión, el relleno con datos que no hay o la creación de cuentas.
- **Consecuencias.** El README lo explica en «Preparar y enviar», para que nadie lea «un agente envía candidaturas» como envíos automáticos en masa.

<a id="d05"></a>
## D05 · Partir la F7 y empezar con un «paso 0» con Claude de verdad (14/11/2026)

- **Contexto.** Medio plan dependía de cómo se comporta `claude -p` (stdin, esquema, permisos, topes, matar el árbol de procesos), y la F4 no había dejado informe.
- **Decisión.** La F7 se partió en F7a (motor), F7b (dos tareas) y F7c (rastreo). Antes de programar, once comprobaciones con `claude` real sobre datos inventados, con un tope de 1 USD en total.
- **Descartado.** Programar a ciegas contra la documentación.
- **Consecuencias.** Salieron sorpresas que cambiaron el diseño: `--agent` no da `structured_output`, `Write(...)` no deja escribir pero `Edit(...)` sí, una regla de lectura con `//C:/` no deniega pero con `//c/` sí, y el tope de presupuesto se pasa un turno. Están en [F7-PLAN.md](F7-PLAN.md#resultado-del-paso-0).

<a id="d06"></a>
## D06 · Lanzar `claude.exe` directamente, sin `claude.cmd` (14/11/2026)

- **Contexto.** En Windows, `claude` se instala con un `.cmd` que pasa por `cmd.exe`.
- **Decisión.** Se lanza `claude.exe` con `ProcessStartInfo.ArgumentList`, oculto, con el prompt por la entrada estándar y dentro de un Job Object.
- **Descartado.** `claude.cmd`: problemas de comillas y saltos de línea, y un `cmd` en medio del árbol de procesos.
- **Consecuencias.** El script de rastreo de los lunes tuvo el mismo problema más tarde: `claude.cmd` cortaba el prompt de varias líneas. Se arregló igual.

<a id="d07"></a>
## D07 · Claude sin herramientas: los datos se los da la app y su salida se valida (14/11/2026)

- **Contexto.** La oferta viene de una web que no controlo y podría traer instrucciones escondidas (inyección de instrucciones).
- **Decisión.** En las tareas de análisis, Claude va con `--tools ""`: no abre webs ni lee o escribe archivos. La app descarga la oferta con protección contra direcciones internas, y todo le llega como datos entre delimitadores. Desde el #51, cada bloque lleva una clave al azar. La salida tiene que cumplir un esquema JSON y se vuelve a validar en C# antes de guardarla.
- **Descartado.** Dejar que Claude navegue o lea el perfil con Read, como hacían los agentes de `/empleo`.
- **Consecuencias.** El riesgo pasa a la descarga (SSRF, descargas enormes), que la app controla con `ConectorSeguro` y `DireccionesBloqueadas`. Lo peor que puede hacer una oferta maliciosa es engañar al análisis, y eso lo veo y lo corrijo.

<a id="d08"></a>
## D08 · En pantalla, uso estimado en porcentaje y nunca dólares (14/11/2026)

- **Contexto.** Claude Code va con la suscripción, no con una clave de API: los «USD» que devuelve `claude` no se cobran.
- **Decisión.** La app habla de «uso estimado» como porcentaje de un tope diario. Por dentro se guarda el equivalente en USD, que es lo que usan los topes por tarea, por preparación y por día.
- **Descartado.** Enseñar dólares, que haría pensar en un gasto que no existe.
- **Consecuencias.** Los textos de las tareas se revisaron con el experto en UX: «uso estimado: 1 % del tope de hoy».

<a id="d09"></a>
## D09 · Commits pequeños y un PR por subfase (14/11/2026)

- **Contexto.** Los commits de F0–F6 tenían entre 6.000 y 22.000 líneas, y nadie podía revisarlos.
- **Decisión.** Un commit por paso lógico, compilando y con sus tests en verde. PR de como mucho unas 800–1.000 líneas sin contar lo generado, y la subfase planificada en trozos desde el principio.
- **Descartado.** Partir el trabajo al final, que ya se intentó y salieron PR de 1.500–3.000 líneas.
- **Consecuencias.** La F7b salió en unos cuarenta PR, del #5 al #47, junto con los de la auditoría de tests. Las migraciones generadas van en su propio commit.

<a id="d10"></a>
## D10 · F8: Claude propone textos por tramo y la app escribe el .docx y el PDF (30/11/2026)

- **Contexto.** El plan del 06/11 decía que el agente `redactor-cv` escribiría los archivos. Pero `--agent` no devuelve salida estructurada, `--setting-sources ""` no carga agentes y esos agentes usan PowerShell para escribir. Además, solo Word conserva el diseño del CV al pasarlo a PDF.
- **Decisión.** Claude no tiene herramientas. Recibe el CV y la carta partidos en tramos numerados (`p12.t2`) y devuelve el texto nuevo de algunos tramos. La app lo escribe con `DocumentFormat.OpenXml` sobre una copia y convierte a PDF con un Word nuevo y oculto.
- **Descartado.** Agentes con permisos de escritura (más superficie y salida sin esquema). Generar el CV desde cero, porque se pierde el diseño. LibreOffice o pandoc, que no conservan el diseño y no estaban instalados.
- **Consecuencias.** La app tiene que entender un .docx de verdad: tramos, texto oculto y archivos hechos para tirarla. Esa fue la parte más dura de la F8 (#67, cinco rondas de revisión).

<a id="d11"></a>
## D11 · Reglas en C# antes que el revisor, y tramos fijos que no se tocan (30/11/2026)

- **Contexto.** Lo peligroso de un CV adaptado es que diga algo que no es verdad: años de experiencia, un nivel de idioma, una cifra.
- **Decisión.** Los tramos con años, niveles de idioma, correo, teléfono o direcciones web son fijos: Claude los lee pero no los puede cambiar. `ReglasCandidatura`, puras y sin IA, comprueban cada propuesta: una página, sin cifras ni niveles nuevos, sin direcciones nuevas, sin invisibles y sin restos de la empresa del CV de partida. Si algo falla, vuelve a Claude a corregirse sin pasar por el revisor. El revisor (otro Claude) tiene que citar texto que exista letra a letra en el documento.
- **Descartado.** Fiarlo todo al revisor. En la v1, que el revisor vea el PDF como imagen.
- **Consecuencias.** Las reglas tienen límites conocidos y documentados (por ejemplo, «un lustro» escrito con palabras), que quedan para el revisor y para mí.

<a id="d12"></a>
## D12 · Tope de 4,50 USD por preparación, y «Reintentar» no se lo salta (03/12/2026)

- **Contexto.** El plan proponía 4,00 USD, pero el peor caso con todos los presupuestos enteros es Redactar 1,00 + Revisar 0,50 + 2 × (1,00 + 0,50) = 4,50.
- **Decisión.** El tope sube a 4,50 (`Agentes:TopePreparacionUsd`). Se mira cada vez que se encola un paso, sumando lo comprometido por la preparación. «Reintentar» no da margen extra.
- **Descartado.** Dejarlo en 4,00 y que la preparación acabe con fallos si no cabe la segunda corrección. Que «Reintentar» abra un tope nuevo.
- **Consecuencias.** Una preparación nunca puede gastar más de lo que se ve en la configuración, aunque se reintente.

<a id="d13"></a>
## D13 · Primero terminar la app y después optimizar el gasto (03/12/2026)

- **Contexto.** Al hablar del tope salían una y otra vez propuestas para abaratar las preparaciones.
- **Decisión.** Primero el circuito completo funcionando. Si un tope no da para el caso normal, se sube y se sigue. Las mediciones de coste y los recortes vienen al terminar la fase.
- **Descartado.** Optimizar ahora, sin datos reales de cuánto gasta cada paso.
- **Consecuencias.** Las pruebas reales siguen necesitando mi OK y su tope, pero no se lanzan pruebas solo para medir el gasto hasta cerrar la fase.

<a id="d14"></a>
## D14 · Una sola preparación activa por candidatura (30/11/2026)

- **Contexto.** Dos clics, dos pestañas o un reintento podrían lanzar dos preparaciones a la vez sobre la misma oferta.
- **Decisión.** Un índice único filtrado en la BD, solo sobre las preparaciones en estado activo. Si llega una segunda, la BD la rechaza. El contrato con el front es un 409 con `codigo: PreparacionActiva` y el id de la que ya está, para que la retome. El front ya lo espera (#73) y los endpoints llegan con la D4.
- **Descartado.** Comprobarlo solo en el código, que deja un hueco entre leer y guardar.
- **Consecuencias.** La regla aguanta aunque falle el código. Junto con los tokens de concurrencia de `Estado` y `Paso`, cancelar a la vez que el orquestador aprueba da conflicto en vez de dejar «Lista» una cancelada.

<a id="d15"></a>
## D15 · Un 409 con `codigo` para cada conflicto (03/12/2026)

- **Contexto.** Al guardar el perfil hay conflictos que piden reacciones distintas: el archivo ha cambiado (volver a leer), Claude está trabajando (esperar), lo escrito no se puede guardar (conservarlo) o se guardó pero no se pudo comprobar.
- **Decisión.** Los 409 llevan la extensión `codigo` en el ProblemDetails (`PerfilCambiado`, `PerfilOcupado`, `PerfilNoGuardable`, `GuardadoSinComprobar`; en la F8, `PreparacionActiva`). El front decide por el código, nunca por el texto del mensaje.
- **Descartado.** Distinguirlos por el texto, que se cambia al revisar la redacción y rompe el front.
- **Consecuencias.** `ReglaNegocioException` lleva un `Codigo` opcional, y el `ErrorApi` del front conserva `codigo` y `preparacionActivaId`.

<a id="d16"></a>
## D16 · El perfil solo se edita desde el PC (30/11/2026)

- **Contexto.** `perfil-busqueda.md` es el primer archivo mío que la app escribe, y desde el móvil no se ve el archivo entero.
- **Decisión.** Un filtro `[SoloPc]` que exige el canal Local, el modo Local (nunca en la demo) y que la petición venga de la propia app, pero sin exigir los agentes encendidos. Además está el interruptor `RadarEmpleo:EditarPerfil`. Al guardar: hash leído, bloqueo compartido, copia previa (30 últimas, fuera de Curriculum), temporal y sustitución de una vez.
- **Descartado.** Editarlo desde el móvil. Reescribir el archivo entero en vez de una sección.
- **Consecuencias.** La edición va por secciones y no cambia un byte del resto del archivo: `Recomponer(Partir(t)) == t`.

<a id="d17"></a>
## D17 · Copia de la BD antes de cada migración (02/12/2026)

- **Contexto.** `Migrate()` se aplica sola al arrancar. Las migraciones de SQLite que reconstruyen tablas no son atómicas, y la de las preparaciones reconstruía `Documentos` y `EjecucionesAgente`. Antes, había que acordarse de copiar `radar.db` a mano.
- **Decisión.** `MigracionConCopia`: si la BD existe y le faltan migraciones, se hace una copia en línea de SQLite (WAL incluido) en `<ruta>.antes-de-<fecha>.bak`. Si la copia falla, no se migra.
- **Descartado.** Seguir con la copia manual.
- **Consecuencias.** Hay tests de cada migración con datos, que comprueban que no se pierde ninguna fila.

<a id="d18"></a>
## D18 · Leer el texto libre por partes, con un modelo ligero y salida corta (24/11/2026)

- **Contexto.** La primera prueba real de ExtraerRegistro se cortó por tiempo, y la segunda, ya por partes, por presupuesto. Lo caro era la salida: un JSON con cada candidatura copiada entera.
- **Decisión.** El texto va en hasta 6 partes. Las líneas van numeradas y Claude devuelve solo el número de línea y lo que hay que interpretar (fecha, empresa, puesto, estado). La app saca el resto de la línea real: sección, enlace y nota. El modelo es configurable y por defecto ligero. Si se pierde una parte, la tarea acaba en Ok parcial con una duda por esa parte.
- **Descartado.** Partir más sin tocar la salida, que no bastaba. La sincronización incremental por secciones, que se dejó para cuando el registro crezca.
- **Consecuencias.** Una línea que imite a otra («51│ Acme») no cuela datos: la línea tiene que ser de su parte y la empresa tiene que aparecer en ella. Lo extraído con el formato viejo ya no se lee.

<a id="d19"></a>
## D19 · Lo que lee Claude del texto libre nunca cambia un estado solo (24/11/2026)

- **Contexto.** La auditoría de seguridad (H1) vio que una línea engañosa podía colar una candidatura inventada o pasar una existente a Descartada, y el front lo aplicaba todo con un botón.
- **Decisión.** El estado de Claude se contrasta con su línea; negado, en duda o en una pregunta, no cuenta. Del texto libre, solo Preparada y Enviada pueden aplicarse solas: Entrevista, Oferta, Descartada y Cerrada pasan a «Para revisar». En Importación se elige fila a fila, y las de aviso salen sin marcar.
- **Descartado.** Fiarse del estado de Claude si la línea existe.
- **Consecuencias.** Es la regla general para todo lo que propone Claude: la app propone y yo aplico.

<a id="d20"></a>
## D20 · Orden de las fases que quedan (03/12/2026)

- **Contexto.** Quedaban ocho fases y cada una ha costado bastante más de lo que decía el plan.
- **Decisión.** F8 → F14 → F9 (correo) → F13 (demo pública) → F10 (portales) → F12 (móvil) → F15/F16 → F11 (automático, al final o recortado).
- **Por qué.** F8 y F14 están empezadas. El correo cierra el circuito principal con lo más sencillo de enviar. La demo pública va antes que los portales porque es lo que permite enseñar el proyecto sin mis datos. Los portales son lo más incierto. El modo automático es lo que menos falta me hace y lo que más riesgo tiene.
- **Descartado.** El orden original (F9 → F10 → F11 → F12 → F13), que dejaba la demo para el final.

<a id="d21"></a>
## D21 · Un PR revisado y con el CI en verde se fusiona sin esperar, comprobando antes el commit (23/11/2026)

- **Contexto.** Esperar mi OK para subir y fusionar cada PR ya revisado frenaba el ritmo.
- **Decisión.** Si un PR del plan ha pasado la revisión completa, sin nada grave ni medio pendiente y con build, tests y Prettier en verde, se sube y se abre sin preguntar, y se fusiona cuando el CI sale verde. Si el CI falla, no se fusiona. Desde el 29/11, antes de fusionar se compara el último commit del PR en GitHub con el que se revisó.
- **Descartado.** Pedir OK en cada paso.
- **Consecuencias.** El #44 se había fusionado sin sus dos últimos commits de arreglos, y se recuperaron en el #50. La comprobación del commit sale de ahí.

<a id="d22"></a>
## D22 · Revisión en paralelo: solo lo grave y lo medio bloquea (18/11/2026)

- **Contexto.** Revisar y arreglar era el cuello de botella: rondas de 30 a 60 minutos con 15 a 23 arreglos cada una.
- **Decisión.** Cinco cambios. Quien construye repasa una lista de comprobación antes de entregar. El revisor, el tester y el experto en UX van a la vez. Solo lo grave y lo medio bloquea, y lo menor va a una lista. Tras arreglar, se repite solo lo que falló. Y entregas más pequeñas.
- **Descartado.** Revisiones en serie con la prueba completa cada vez.
- **Consecuencias.** Está descrito en [PROCESO.md](PROCESO.md).

<a id="d23"></a>
## D23 · Comprobar sin IA si la oferta sigue abierta, antes de gastar (15/11/2026)

- **Contexto.** Analizar una oferta cerrada es gastar para nada. La idea sale de revisar otro proyecto de código abierto de candidaturas automáticas: se tomaron ideas, no código.
- **Decisión.** Con la misma descarga que va al prompt, la app mira el código HTTP, los muros de inicio de sesión, las frases de oferta cerrada y, en Greenhouse, Lever, Ashby y Workable, su listado público. Si está cerrada, la tarea acaba en Ok sin lanzar Claude, y la ficha propone descartarla con el motivo ya elegido. Si no se sabe, se analiza igual y se dice.
- **Descartado.** Preguntárselo a Claude. Descartarla sola.
- **Consecuencias.** Una tarea puede terminar sin Claude y con coste 0, y eso cambió el procesador (#6).

<a id="d24"></a>
## D24 · Analizar el encaje sobrescribe, pero guarda lo anterior en una nota (14/11/2026)

- **Contexto.** La ficha puede tener ya un encaje y una pega escritos a mano.
- **Decisión.** El análisis sobrescribe el encaje, la pega y el análisis, y lo anterior queda en una nota del agente.
- **Descartado.** Una propuesta con «Usar este análisis», que es un clic más y otro estado.
- **Consecuencias.** No se pierde nada. Si edito la ficha mientras Claude trabaja, el 409 de concurrencia lo evita ([D27](#d27)).

<a id="d25"></a>
## D25 · Tras un reinicio no se relanza nada solo (14/11/2026)

- **Contexto.** Si la API se cae con tareas en cola o en curso, relanzarlas al arrancar gastaría sin que yo lo vea.
- **Decisión.** Al arrancar, lo que estaba en curso queda en Error («Se cortó porque la app se cerró…») y lo que estaba en cola, Cancelado. Las preparaciones activas quedan en Error con el paso en el que iban, y «Reintentar» repite ese paso.
- **Descartado.** Relanzar solo.
- **Consecuencias.** «Reintentar» es la forma de seguir, y respeta los topes.

<a id="d26"></a>
## D26 · El rastreo desde la app, con WebFetch solo a una lista de dominios (29/11/2026)

- **Contexto.** El rastreo necesita la web, a diferencia del análisis.
- **Decisión.** WebFetch solo a portales de empleo y a Greenhouse, Lever, Ashby y Workable (sin LinkedIn). WebSearch libre. Sin Read, Grep ni Glob: el perfil y las ofertas ya vistas los pasa la app como datos. Tiene tope de tiempo y de uso, y el modelo es configurable.
- **Descartado.** Repetir lo que hace el script de los lunes, que lee archivos de Curriculum.
- **Consecuencias.** Una oferta con un enlace fuera de la lista no se pierde: se aparta con su motivo para revisarla a mano.

<a id="d27"></a>
## D27 · Concurrencia optimista: la ficha se edita con la versión leída (23/11/2026)

- **Contexto.** Claude puede cambiar una ficha (al analizar el encaje) mientras la estoy editando en otra pestaña.
- **Decisión.** El PUT exige la versión leída (`fechaUltimoCambioLeida`, token de concurrencia). Si no coincide, da 409 sin pisar nada, y el diálogo ofrece recargar. Sin la versión, da 400.
- **Descartado.** «El último que guarda gana».
- **Consecuencias.** Mismo patrón que la importación, que manda el hash del registro que leyó.

<a id="d28"></a>
## D28 · Al pasar a Entrevista se cierra el seguimiento y no se inventa otro (13/11/2026)

- **Contexto.** Al pasar a Enviada se crea un seguimiento a 7 días. Al pasar a Entrevista u Oferta ese seguimiento ya no tiene sentido.
- **Decisión.** Se da por hecho, «Deshacer» lo devuelve y el aviso ofrece «Apuntar la entrevista» con la hora obligatoria.
- **Descartado.** Crear un seguimiento a +7 días tras la entrevista, que sería una fecha inventada.
- **Consecuencias.** La migración de la F6 cerraba los seguimientos ya existentes y no se podía deshacer: hubo que copiar la BD a mano antes de arrancar. Más tarde eso se automatizó ([D17](#d17)).

<a id="d29"></a>
## D29 · Una preparación «Lista» pasa sola a Preparada, con «Deshacer» (30/11/2026)

- **Contexto.** Cuando el revisor da el CV y la carta por buenos, el paso natural es mover la candidatura a Preparada.
- **Decisión.** Pasa sola, con «Deshacer», como cualquier cambio de estado. Si acaba con fallos tras dos correcciones, no se mueve: ofrece «Pedir que lo corrija otra vez» o «Usarla igualmente».
- **Descartado.** Pedir confirmación en cada preparación lista.
- **Consecuencias.** Antes de usar los PDF los leo yo, y el envío (F9 y F10) tendrá su propia parada antes del último clic.

<a id="d30"></a>
## D30 · Un error del perfil nombra la línea por su número y por cómo empieza (04/12/2026)

- **Contexto.** Al editar una sección del perfil, una línea que empieza por `#` o que lleva un carácter invisible se rechaza, y el error tiene que decir cuál es. Primero decía el número; en el cierre de la F14a se cambió por cómo empieza la línea, para no tener que contarlas. La revisión vio que con líneas repetidas (`---`, `-`) así ya no se sabía cuál era.
- **Decisión.** Las dos cosas: «La línea 3 («## Otra») empieza por «#»…», con los 30 primeros caracteres visibles. Si la línea no tiene nada visible, solo el número. El mismo texto se calcula en C# y en TypeScript, con tests espejo en los dos lados.
- **Descartado.** Solo el número (obliga a contar) o solo el principio (ambiguo con líneas iguales).
- **Consecuencias.** Si cambia la regla en un lado, los tests del otro lo delatan. PR #78.

<a id="d31"></a>
## D31 · Si falla la publicación, «Reintentar» solo copia y no vuelve a pagar la revisión (04/12/2026)

- **Contexto.** En la F8, tras aprobar el revisor, los documentos se copian a la carpeta de candidaturas. Si esa copia fallaba, «Reintentar» repetía la revisión: volvía a gastar, podía cambiar el veredicto y perder la aprobación, o quedarse sin poder seguir por el tope de la preparación ([D12](#d12)).
- **Decisión.** El veredicto se guarda, y Reintentar tras un fallo al publicar solo repite la copia, sin llamar a Claude. Publicar se hace dentro del cerrojo de la cola, para que «Cancelar» no pueda dejar archivos a medio copiar.
- **Descartado.** Repetir el paso entero, que es lo que hacía «Reintentar» con cualquier error.
- **Consecuencias.** Un fallo del sistema de archivos ya no cuesta dinero ni una aprobación. Salió en la revisión de la D3, todavía en curso.

<a id="d32"></a>
## D32 · F9: el correo solo sale al confirmar la vista previa con su hash (04/12/2026)

- **Contexto.** En la F9 la app enviará correos de verdad. Entre lo que veo en la vista previa y lo que se manda no puede colarse nada distinto: otro adjunto, otro destinatario, otro texto.
- **Decisión propuesta por el arquitecto.** La vista previa lleva un hash de todo lo que se va a enviar, y solo `confirmar` con ese hash envía. Los adjuntos los elige el servidor, no el navegador. Un envío nunca se reintenta solo. Como el 202 de Microsoft Graph no garantiza la entrega, el estado tras enviar es «Sin confirmar».
- **Descartado.** Enviar directamente desde el botón, sin vista previa atada a lo enviado.
- **Consecuencias.** Plan aprobado el 04/12 (las 12 decisiones recomendadas). Ya están el envío por Graph que nunca se reintenta solo (#85), el dominio con su resumen (#91, #92) y el borrador (#101). Qué entra en el hash está en [D33](#d33).

<a id="d33"></a>
## D33 · El hash del resumen incluye la cuenta «De» y los PDF se releen justo antes de enviar (04/12/2026)

- **Contexto.** La vista previa del correo lleva un hash ([D32](#d32)). Lo que se quede fuera de él podría cambiar entre lo que veo y lo que sale.
- **Decisión.** El hash es un SHA-256 de un JSON con orden y codificador fijos (para no depender de la versión de .NET) con la cuenta que envía, el destino, el asunto, el cuerpo y los adjuntos. Si la cuenta conectada ya no es la que se vio, da `CuentaCambiada`. Editar o enviar con un hash viejo da `ResumenCambiado`. Al confirmar, los PDF se vuelven a leer del disco y el resumen se recalcula con ellos. En la BD, el estado y el hash son tokens de concurrencia.
- **Descartado.** Un hash solo del texto, o fiarse de los adjuntos leídos al crear el borrador.
- **Consecuencias.** Un PDF tocado después de la vista previa, otra pestaña que edita o una cuenta distinta paran el envío sin mandar nada, y toca volver a revisarlo. PR #91, #92, #94 y #101; la relectura al confirmar está en curso.

<a id="d34"></a>
## D34 · Cada adjunto dice si es el CV o la carta; no se adivina por el nombre del archivo (04/12/2026)

- **Contexto.** El diálogo de enviar tiene la casilla «Adjuntar la carta». En la primera versión, el front reconocía la carta porque su nombre empezaba por `Carta_`. Un CV que se llamara así se habría tratado como carta.
- **Decisión.** La API dice en cada adjunto su `tipo` (`Cv` o `Carta`), que sale de la preparación, y el front usa eso.
- **Descartado.** Deducirlo del nombre del archivo.
- **Consecuencias.** El servidor es quien sabe qué es cada PDF, igual que es quien los elige. PR #101; el diálogo que lo usa está en curso, con un test de un CV llamado «Carta_…».

<a id="d35"></a>
## D35 · Intro no envía el correo: solo el botón «Enviar correo» (04/12/2026)

- **Contexto.** En un formulario web, Intro en un campo lo envía, y en el móvil pasa lo mismo con la tecla «Ir». En el resto de la app los cambios tienen «Deshacer». Un correo enviado no.
- **Decisión.** El formulario del diálogo no envía al pulsar Intro en «Para» o «Asunto». Solo envía el botón, que dice a quién va y con qué adjuntos.
- **Descartado.** El comportamiento normal del formulario.
- **Consecuencias.** Un paso más para quien usa el teclado, a cambio de no mandar un correo sin querer. En curso, con un test que simula el Intro y comprueba que no sale ninguna petición.

<a id="d36"></a>
## D36 · Un solo «Enviar correo» a la vez en todo el proceso (04/12/2026)

- **Contexto.** Un doble clic, dos pestañas o un reintento del navegador pueden llegar a la vez. Con solo la BD, los dos leerían el borrador a la vez y el segundo se llevaría un error de concurrencia en vez de saber cómo está el correo.
- **Decisión.** Un `SemaphoreSlim(1, 1)` en un servicio único (`GuardiaEnvios`). Los envíos esperan su turno; al entrar, el segundo ve que el correo ya salió o se está enviando y responde con su estado sin mandar nada. Además, cada envío a Graph va por una conexión nueva, para que el cliente HTTP no pueda repetir el POST por su cuenta (#85), y el front no manda dos con un doble clic (#96).
- **Descartado.** Confiar solo en el front o solo en los tokens de concurrencia de la BD.
- **Consecuencias.** Es un cerrojo de un solo proceso, que basta porque la API corre en un solo PC. En curso.

<a id="d37"></a>
## D37 · Las propuestas de mejora del perfil van atadas al hash del perfil que vio Claude (04/12/2026)

- **Contexto.** En la F14b Claude propone cambios por número de línea. Si el perfil cambia, la línea 12 ya no es la misma, y un cambio aceptado caería en otro sitio.
- **Decisión.** Las propuestas se guardan con el hash exacto del perfil que se mandó a Claude. Si cambia mientras trabaja, no se guarda nada; si cambia después, la API avisa y no deja aplicarlas. En el front, la tanda solo caduca si el perfil se guarda en la propia página; si al llegar no coincide, relee el perfil y manda lo que diga la API.
- **Descartado.** Aplicar las propuestas sobre un perfil distinto del que vio Claude.
- **Consecuencias.** A veces toca volver a pedir las mejoras, pero un cambio nunca cae en otra línea. PR #84, #87 y #100.
