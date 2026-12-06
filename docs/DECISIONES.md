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
| [D38](#d38) | Con el correo de la app a medias, la candidatura no pasa a Enviada por otro camino | 04/12/2026 |
| [D39](#d39) | La fecha de la carta se fija una vez, al redactar | 04/12/2026 |
| [D40](#d40) | La demo, cerrada por construcción: sin el archivo local y sin arrancar si puede tocar datos reales | 04/12/2026 |
| [D41](#d41) | Un comprobador propio de datos personales, con la lista privada fuera del repo | 04/12/2026 |
| [D42](#d42) | Ofertas de LinkedIn: la ficha para invitados y, además, el texto pegado | 04/12/2026 |
| [D43](#d43) | Lo que el revisor ve mal en una parte fija se revisa a mano, y el correo no adjunta un PDF cambiado | 04/12/2026 |
| [D44](#d44) | «Ya lo he corregido»: la app saca el PDF del Word corregido y sustituye el suyo en su sitio | 05/12/2026 |
| [D45](#d45) | F10: en LinkedIn, InfoJobs y las webs con cuenta, la app prepara la hoja y solicito yo | 05/12/2026 |
| [D46](#d46) | F10: Claude propone las respuestas del formulario solo con mis datos, y lo sensible nunca | 05/12/2026 |
| [D47](#d47) | F10: navegador solo en webs sin cuenta, aislado y después de unas pruebas | 05/12/2026 |
| [D48](#d48) | «Volver a revisar»: solo el revisor, dentro del tope, y si falla todo queda como estaba | 05/12/2026 |
| [D49](#d49) | F12: el móvil usa la misma web, instalada como PWA y servida por la API | 05/12/2026 |
| [D50](#d50) | F12: el móvil entra por Tailscale con HTTPS, nunca por internet, y la API comprueba el canal | 05/12/2026 |
| [D51](#d51) | F12: un código por móvil, vinculado con un QR de un solo uso | 05/12/2026 |
| [D52](#d52) | F12: qué hace el móvil sin el PC y qué solo puede mirar | 05/12/2026 |
| [D53](#d53) | Los tests pasan a xUnit v3 con Microsoft.Testing.Platform | 05/12/2026 |
| [D54](#d54) | F13: los topes de filas de la demo son de todos, no de cada visitante | 05/12/2026 |
| [D55](#d55) | F10: el canal lo decide la preparación; el del enlace solo se propone | 05/12/2026 |
| [D56](#d56) | F10: no se deshace una Enviada que dejó enviada una solicitud por portal | 05/12/2026 |
| [D57](#d57) | F10: la lista de respuestas habituales sin guardar vive en el servicio, no en el editor | 05/12/2026 |
| [D58](#d58) | F12: el límite de canjes del código del móvil, global hasta tener el paso 0 | 05/12/2026 |
| [D59](#d59) | El Rastreo se vigila con una foto de toda la Curriculum | 05/12/2026 |
| [D60](#d60) | En la web, solo son enlaces `http:`, `https:` y `mailto:` | 05/12/2026 |
| [D61](#d61) | F10: un PDF cambiado se avisa en la hoja, pero no impide «Ya la he enviado» | 06/12/2026 |
| [D62](#d62) | El repositorio sigue público | 06/12/2026 |
| [D63](#d63) | Los planes, en `docs/planes/`, y los de las fases cerradas, aparte | 06/12/2026 |
| [D64](#d64) | Un CI más estricto: cancelar lo viejo, tiempos máximos, avisos como errores y un mínimo de tests | 06/12/2026 |
| [D65](#d65) | La web de presentación, en mosaico y con textos mínimos | 06/12/2026 |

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
- **Decisión.** Se replanificó todo ([PLAN-AMPLIACION.md](planes/PLAN-AMPLIACION.md)). Yo elijo cada oferta. En manual, la app se para antes del último clic. LinkedIn e InfoJobs nunca van en automático. La app no escribe en mi registro: deja `radar/envios.md` y `/empleo` lo pasa al registro.
- **Descartado.** Mandar candidaturas en masa. Copiar de otros proyectos el envío sin revisión, el relleno con datos que no hay o la creación de cuentas.
- **Consecuencias.** El README lo explica en «Preparar y enviar», para que nadie lea «un agente envía candidaturas» como envíos automáticos en masa.
- **Matizada por [D45](#d45)**: en LinkedIn, InfoJobs y las webs con cuenta la app ya no rellena nada; prepara la hoja y el envío lo hago yo entero.

<a id="d05"></a>
## D05 · Partir la F7 y empezar con un «paso 0» con Claude de verdad (14/11/2026)

- **Contexto.** Medio plan dependía de cómo se comporta `claude -p` (stdin, esquema, permisos, topes, matar el árbol de procesos), y la F4 no había dejado informe.
- **Decisión.** La F7 se partió en F7a (motor), F7b (dos tareas) y F7c (rastreo). Antes de programar, once comprobaciones con `claude` real sobre datos inventados, con un tope de 1 USD en total.
- **Descartado.** Programar a ciegas contra la documentación.
- **Consecuencias.** Salieron sorpresas que cambiaron el diseño: `--agent` no da `structured_output`, `Write(...)` no deja escribir pero `Edit(...)` sí, una regla de lectura con `//C:/` no deniega pero con `//c/` sí, y el tope de presupuesto se pasa un turno. Están en [F7-PLAN.md](planes/cerrados/F7-PLAN.md#resultado-del-paso-0).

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
- **Excepción prevista en [D47](#d47)**: si se hace la F10c, las tareas de rellenar un formulario llevarán un navegador aislado; las demás siguen sin herramientas.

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
- **Consecuencias.** Un PDF tocado después de la vista previa, otra pestaña que edita o una cuenta distinta paran el envío sin mandar nada, y toca volver a revisarlo. PR #91, #92, #94 y #101; la relectura al confirmar llegó con el #110.

<a id="d34"></a>
## D34 · Cada adjunto dice si es el CV o la carta; no se adivina por el nombre del archivo (04/12/2026)

- **Contexto.** El diálogo de enviar tiene la casilla «Adjuntar la carta». En la primera versión, el front reconocía la carta porque su nombre empezaba por `Carta_`. Un CV que se llamara así se habría tratado como carta.
- **Decisión.** La API dice en cada adjunto su `tipo` (`Cv` o `Carta`), que sale de la preparación, y el front usa eso.
- **Descartado.** Deducirlo del nombre del archivo.
- **Consecuencias.** El servidor es quien sabe qué es cada PDF, igual que es quien los elige. PR #101; el diálogo que lo usa es el #108, con un test de un CV llamado «Carta_…».

<a id="d35"></a>
## D35 · Intro no envía el correo: solo el botón «Enviar correo» (04/12/2026)

- **Contexto.** En un formulario web, Intro en un campo lo envía, y en el móvil pasa lo mismo con la tecla «Ir». En el resto de la app los cambios tienen «Deshacer». Un correo enviado no.
- **Decisión.** El formulario del diálogo no envía al pulsar Intro en «Para» o «Asunto». Solo envía el botón, que dice a quién va y con qué adjuntos.
- **Descartado.** El comportamiento normal del formulario.
- **Consecuencias.** Un paso más para quien usa el teclado, a cambio de no mandar un correo sin querer. PR #108, con un test que simula el Intro y comprueba que no sale ninguna petición.

<a id="d36"></a>
## D36 · Un solo «Enviar correo» a la vez en todo el proceso (04/12/2026)

- **Contexto.** Un doble clic, dos pestañas o un reintento del navegador pueden llegar a la vez. Con solo la BD, los dos leerían el borrador a la vez y el segundo se llevaría un error de concurrencia en vez de saber cómo está el correo.
- **Decisión.** Un `SemaphoreSlim(1, 1)` en un servicio único (`GuardiaEnvios`). Los envíos esperan su turno; al entrar, el segundo ve que el correo ya salió o se está enviando y responde con su estado sin mandar nada. Además, cada envío a Graph va por una conexión nueva, para que el cliente HTTP no pueda repetir el POST por su cuenta (#85), y el front no manda dos con un doble clic (#96).
- **Descartado.** Confiar solo en el front o solo en los tokens de concurrencia de la BD.
- **Consecuencias.** Es un cerrojo de un solo proceso, que basta porque la API corre en un solo PC; para dos API sobre la misma BD quedan los tokens de concurrencia. PR #110, con un test de dos `/confirmar` a la vez por HTTP en el #111.

<a id="d37"></a>
## D37 · Las propuestas de mejora del perfil van atadas al hash del perfil que vio Claude (04/12/2026)

- **Contexto.** En la F14b Claude propone cambios por número de línea. Si el perfil cambia, la línea 12 ya no es la misma, y un cambio aceptado caería en otro sitio.
- **Decisión.** Las propuestas se guardan con el hash exacto del perfil que se mandó a Claude. Si cambia mientras trabaja, no se guarda nada; si cambia después, la API avisa y no deja aplicarlas. En el front, la tanda solo caduca si el perfil se guarda en la propia página; si al llegar no coincide, relee el perfil y manda lo que diga la API.
- **Descartado.** Aplicar las propuestas sobre un perfil distinto del que vio Claude.
- **Consecuencias.** A veces toca volver a pedir las mejoras, pero un cambio nunca cae en otra línea. PR #84, #87 y #100.

<a id="d38"></a>
## D38 · Con el correo de la app a medias, la candidatura no pasa a Enviada por otro camino (04/12/2026)

- **Contexto.** Una candidatura puede pasar a Enviada de cuatro maneras: el correo de la app, «Marcar enviada», arrastrarla en el tablero o importar el registro. Si el correo de la app está en borrador, enviándose o sin confirmar y se marca a mano, quedan dos versiones de la verdad: ¿salió o no salió?
- **Decisión.** Mientras haya un correo de la app a medias, el servidor no deja pasar a Enviada por ningún otro camino (409 `CorreoEnMarcha`, con qué hacer antes). En la importación, la vista previa lo marca como conflicto. La ficha y el tablero lo explican igual.
- **Descartado.** Que solo lo impidiera la ficha: el #114 ya desactivaba «Marcar enviada», pero el tablero y la importación seguían abiertos.
- **Consecuencias.** Primero hay que terminar o descartar el correo. A cambio, una candidatura nunca queda como Enviada con un correo que quizá no salió. PR #114 y #115.

<a id="d39"></a>
## D39 · La fecha de la carta se fija una vez, al redactar (04/12/2026)

- **Contexto.** En la prueba real de la F8, la carta salió con la fecha de la carta de partida. Y si la fecha se calculara en cada paso, una corrección hecha otro día cambiaría la fecha de una carta ya revisada.
- **Decisión.** La carta lleva la fecha del día en que se redacta, en hora de Madrid. Se fija una sola vez, se guarda aparte en la propuesta, y el revisor y las correcciones usan esa misma aunque sea otro día.
- **Descartado.** Conservar la fecha de la carta de partida, o calcularla de nuevo en cada vuelta.
- **Consecuencias.** Lo que aprueba el revisor es la carta con su fecha definitiva. Si una carta no tiene fecha, queda apuntado en el log. PR #116.

<a id="d40"></a>
## D40 · La demo, cerrada por construcción: sin el archivo local y sin arrancar si puede tocar datos reales (04/12/2026)

- **Contexto.** La demo se va a publicar. La revisión encontró que, con `appsettings.Local.json` junto a la app, la demo también lo cargaba, y con él las rutas de verdad: quien la visitara habría visto la carpeta Curriculum real.
- **Decisión.** Que la seguridad no dependa de configurarla bien. En la demo, `appsettings.Local.json` se quita de la configuración aunque se haya añadido; Claude, Word, la descarga de ofertas y el correo se registran apagados y se comprueba al arrancar; y la demo se niega a arrancar con la BD por defecto (también por un enlace), una BD en la raíz de una unidad, una carpeta Curriculum que no sea la suya, los agentes encendidos, otro entorno que no sea Production o cualquier forma de escuchar que no sea su canal «Publico».
- **Descartado.** Arreglar solo la carga del archivo, o confiar en que la demo se lance siempre con los argumentos correctos.
- **Consecuencias.** Un error de configuración no abre nada: la demo simplemente no arranca y dice por qué. Revisado en dos vueltas de código y tres de auditoría de seguridad. PR #117.

<a id="d41"></a>
## D41 · Un comprobador propio de datos personales, con la lista privada fuera del repo (04/12/2026)

- **Contexto.** El repositorio es público y la F13 va a publicar una demo. Un patrón genérico encuentra teléfonos o correos, pero no un nombre o una dirección concretos, y esos no se pueden escribir en el repo para buscarlos.
- **Decisión.** Una consola propia (`tools/ComprobarDatosPersonales`) con tres modos: el árbol de git, una carpeta (también .docx, PDF, imágenes y la BD) y el historial. Los patrones genéricos y las excepciones, cada una con su motivo, van en el repo; la lista privada va en una variable de entorno o en un archivo fuera de él, no admite excepciones y sus hallazgos solo dicen dónde, nunca qué. Toda la salida va tapada, también las rutas.
- **Descartado.** Escribir los datos concretos como patrones en el repo, que es público.
- **Consecuencias.** El README dice lo que no ve (homoglifos, base64, imágenes), así que pasarlo no es una garantía y lo que se publica se sigue mirando. Falta meterlo en el CI. PR #118 y #119.

<a id="d42"></a>
## D42 · Ofertas de LinkedIn: la ficha para invitados y, además, el texto pegado (04/12/2026)

- **Contexto.** Las ofertas de LinkedIn piden iniciar sesión, así que la app nunca las leía y el análisis y la redacción trabajaban solo con la ficha. Había dos opciones: leer la ficha pública para invitados que da LinkedIn, o pegar el texto de la oferta a mano.
- **Decisión.** Las dos. Con un enlace de LinkedIn, la app pide la ficha para invitados, solo a `www.linkedin.com` y a esa ruta exacta, y solo la da por buena si trae la descripción. Además, cada candidatura puede guardar el texto pegado (hasta 20 000 caracteres), que el análisis, la redacción y la revisión usan como datos. Cambiar el enlace borra el texto pegado, que era de la otra oferta.
- **Descartado.** Solo una de las dos: la ficha para invitados puede dejar de existir y pegar el texto es trabajo manual en cada oferta.
- **Consecuencias.** Si LinkedIn cambia, queda pegar el texto, que vale también para cualquier otra web que no se pueda leer. Auditado contra SSRF, inyección en el prompt y textos enormes. PR #120; el campo en la ficha va aparte.

<a id="d43"></a>
## D43 · Lo que el revisor ve mal en una parte fija se revisa a mano, y el correo no adjunta un PDF cambiado (04/12/2026)

- **Contexto.** La app no deja a Claude tocar las partes fijas del CV (fechas, niveles, contacto). En la prueba real, un año dejaba fijo un resumen de perfil entero, y lo que el revisor veía mal en partes fijas acababa como una sugerencia más que nadie aplicaba.
- **Decisión.** Un año o un nivel de idioma solo fijan una línea corta de datos (menos de 20 palabras), salvo rangos de fechas o titulaciones; al reescribir un párrafo se comprueba que conserva sus años, niveles y cantidades. Lo que queda mal en una parte fija sale en una lista «revisar a mano», con el documento y el trozo citado, y la preparación queda «Lista, con avisos» sin gastar otra vuelta. Si se corrige el PDF a mano, el correo de la app ya no lo adjunta, porque solo manda el PDF con la huella revisada ([D33](#d33)): esa candidatura se envía por otro lado.
- **Descartado.** Dejar que Claude toque las partes fijas, o aceptar en el correo un PDF cambiado después de la revisión.
- **Consecuencias.** Se adaptan más textos y lo que no se puede arreglar solo queda a la vista, en la ficha, el panel y el borrador del correo. PR #121.
- **Completada por [D44](#d44)**: corregido el Word, la app puede sacar ella misma el PDF nuevo y adjuntarlo.

<a id="d44"></a>
## D44 · «Ya lo he corregido»: la app saca el PDF del Word corregido y sustituye el suyo en su sitio (05/12/2026)

- **Contexto.** Con [D43](#d43), lo que el revisor deja para revisar a mano se corrige en el Word, y el correo no adjunta un PDF que no tenga la huella revisada. Así, cualquier corrección a mano dejaba la candidatura fuera del correo de la app.
- **Decisión.** Un botón «Ya lo he corregido» por documento. La app convierte a PDF el Word corregido en una carpeta temporal, exige una página y, con el turno de los envíos, sustituye el PDF que publicó ella misma de forma atómica, guarda su huella nueva, quita los avisos de ese documento y lo pone en el borrador del correo. Solo desde el PC y con la versión leída del documento (409 si ha cambiado). Es la única excepción a «la app nunca sobrescribe nada en Curriculum», y está escrita en `EscritorCandidaturas`. Aplicada en el #134 y confirmada el 05/12/2026.
- **Descartado.** Crear un PDF nuevo con «_2» al lado.
- **Consecuencias.** El PDF viejo no puede salir: se compara la huella del disco con la de la BD y el resumen del correo cambia. El Word no se toca. PR #134 (API) y #149 (pantalla).

<a id="d45"></a>
## D45 · F10: en LinkedIn, InfoJobs y las webs con cuenta, la app prepara la hoja y solicito yo (05/12/2026)

- **Contexto.** El plan de noviembre era que un agente con mi Chrome rellenase LinkedIn, InfoJobs y las webs de empresa y se parase antes del último clic. Al planificar la F10 salieron dos problemas: nunca se había probado que Chrome funcionara desde `claude -p` (la F4 no dejó informe) y las condiciones de uso de LinkedIn prohíben robots y automatismos, también para solicitar ofertas. Lo más probable es que las de InfoJobs digan lo mismo.
- **Decisión.** Envío asistido, sin IA y sin navegador. «Enviar por el portal» abre una hoja de solicitud con el enlace, el CV y la carta en PDF, la carta como texto para copiar y mis respuestas habituales. Solicito yo en mi navegador y pulso «Ya la he enviado», con el texto de confirmación del portal si quiero pegarlo. La candidatura pasa a Enviada con seguimiento a 7 días, como en la F9. En las webs con cuenta (Workday y parecidas) la app nunca toca sesiones ni contraseñas. Si arrastro a Enviada una candidatura con la hoja abierta, se cierra como enviada por mí. El agente `enviador-candidaturas` no se hace: la app lleva su propio prompt.
- **Descartado.** Que el agente rellene LinkedIn e InfoJobs y se pare antes del último clic, porque arriesga mi cuenta. Quitar los portales de la F10. Subir una captura a mano como prueba.
- **Consecuencias.** La app no toca ningún portal para solicitar, así que cumple las condiciones de todos. El trabajo a mano es copiar y pegar. El modo automático (F11) queda solo para el correo. Plan en [F10-PLAN.md](planes/F10-PLAN.md).

<a id="d46"></a>
## D46 · F10: Claude propone las respuestas del formulario solo con mis datos, y lo sensible nunca (05/12/2026)

- **Contexto.** Lo que más tiempo lleva al solicitar por un portal son las preguntas del formulario, y una respuesta inventada no se puede retirar después de enviar.
- **Decisión.** Pego las preguntas en la hoja y una tarea nueva sin herramientas (`ResponderFormulario`, tope de 0,30 USD y 3 minutos, con sonnet) propone respuestas sacadas solo del perfil, del CV y de mis respuestas habituales, cada una con la cita de dónde sale. La app comprueba en C# que la cita está en esa fuente; si no está, la pregunta sale como «Necesita tu respuesta». El salario, el permiso de trabajo, la discapacidad, la edad, la nacionalidad y los consentimientos nunca los contesta Claude: solo se copian de mis respuestas habituales, marcados «Revísala». Las respuestas habituales son una sección de `perfil-busqueda.md`, editable en la app, para que `/empleo` también las lea.
- **Descartado.** Que Claude proponga lo sensible desde el perfil. Guardar las respuestas habituales en un archivo aparte o en la BD.
- **Consecuencias.** Cada «Necesita tu respuesta» trae un botón para guardar mi respuesta en el perfil, así la siguiente vez ya está. Reutiliza el patrón de AnalizarEncaje ([D07](#d07)) y el escritor del perfil con hash de la F14.

<a id="d47"></a>
## D47 · F10: navegador solo en webs sin cuenta, aislado y después de unas pruebas (05/12/2026)

- **Contexto.** En las webs de empresa sin cuenta (Greenhouse, Lever y otras) rellenar con un agente sí podría tener sentido, pero nadie ha probado que funcione sin persona delante, y usar mi Chrome dejaría mi correo y mi LinkedIn al alcance de una página con instrucciones escondidas.
- **Decisión.** Primero la F10a (hoja) y la F10b (respuestas). La F10c, con navegador, solo si antes pasan unas pruebas de viabilidad contra un formulario local, con un tope de 3 USD en total. Si se hace, será un Chromium sin cabeza y aislado (Playwright MCP), sin mis sesiones, limitado al dominio de la oferta y solo en una lista fija de webs sin cuenta; nunca LinkedIn ni InfoJobs. Topes: rellenar 1,50 USD y 10 minutos, confirmar 1,00 y 5 minutos, y 3 USD por envío, todo dentro del tope diario. La prueba real de la F10 es una candidatura por LinkedIn o InfoJobs en asistido y una pregunta nueva con la F10b.
- **Descartado.** Claude in Chrome en mi navegador, porque me quita el foco y le da acceso a mis sesiones.
- **Consecuencias.** La F10c se decide con datos cuando acaben la F10a y la F10b. Si las pruebas fallan, se queda el asistido y nunca se finge una confirmación.

<a id="d48"></a>
## D48 · «Volver a revisar»: solo el revisor, dentro del tope, y si falla todo queda como estaba (05/12/2026)

- **Contexto.** Después de cambiar el prompt del revisor no había forma de pasar otra vez la revisión sobre una preparación terminada sin empezar otra desde cero.
- **Decisión.** Un botón «Volver a revisar» en una preparación Lista o Con fallos (por fallos del revisor, no de las reglas) que lanza solo el revisor, sobre los documentos de su vuelta en la app. No redacta ni corrige sola: si encuentra fallos, queda Con fallos y decido yo. Cuenta contra el mismo tope de 4,50 USD de la preparación, sin excepción ([D12](#d12)). Si falla o se cancela, la preparación vuelve a como estaba, con un aviso. Solo vale para la última preparación de la candidatura, y no se puede con un correo preparado o en marcha: antes hay que cancelar el borrador (409 `EnvioActivo`).
- **Descartado.** Revisar también los Word publicados y editados a mano (es otra subfase, más grande). Un margen de gasto aparte para las revisiones. Dejarla en Error si falla. Revisar cualquier preparación antigua. Anular el borrador del correo sin preguntar. Corregir sola si quedan vueltas.
- **Consecuencias.** No sirve para lo que se corrige a mano en Word: eso va por «Ya lo he corregido» ([D44](#d44)). Una preparación que ya gastó sus dos correcciones no cabe en el tope y no se puede volver a revisar. Tampoco se puede volver a revisar una preparación corregida a mano con «Ya lo he corregido» (409 `PreparacionNoRevisable`): el revisor no vería la corrección y, si encontrara fallos, «Quedármela así» volvería a dejar como vigente el documento sin corregir. Para eso se empieza otra preparación. Plan en [VOLVER-A-REVISAR-PLAN.md](planes/VOLVER-A-REVISAR-PLAN.md).

<a id="d49"></a>
## D49 · F12: el móvil usa la misma web, instalada como PWA y servida por la API (05/12/2026)

- **Contexto.** El plan de octubre llevaba el móvil con Capacitor, una app Android aparte. Eso pide el SDK de Android, firmar el APK, abrir CORS e instalar un APK nuevo con cada cambio del front.
- **Decisión.** El móvil usa la misma web de Angular, servida por la propia API e instalada como PWA. Va siempre en la misma versión que el PC, sin CORS y sin herramientas nuevas. Capacitor queda para una fase aparte, solo si lo quiero para el portfolio. La demo pública también se podrá instalar como PWA.
- **Descartado.** Capacitor ya en la F12.
- **Consecuencias.** Los avisos tienen que salir del PC por Web Push, así que el PC tiene que estar encendido a la hora del aviso. El «APK de demo» de la F13 (su D9) lo sustituye la demo instalable. Plan en [F12-PLAN.md](planes/F12-PLAN.md).

<a id="d50"></a>
## D50 · F12: el móvil entra por Tailscale con HTTPS, nunca por internet, y la API comprueba el canal (05/12/2026)

- **Contexto.** La PWA necesita HTTPS con un certificado válido, y el móvil tiene que llegar al PC también fuera de casa.
- **Decisión.** `tailscale serve` con HTTPS hacia el endpoint «Remoto» ([D03](#d03)), como ya se eligió en octubre. Funnel nunca: una petición que llegue por Funnel recibe 403. Antes de activar HTTPS, la máquina lleva un nombre neutro, porque el certificado publica ese nombre en los registros públicos de certificados. La API comprueba además que «Local» llega con un `Host` de la propia máquina y sin cabeceras de proxy, y que «Remoto» llega con el nombre configurado.
- **Descartado.** La wifi de casa: sin HTTPS no funciona la PWA, obliga a abrir el firewall y no sirve fuera de casa.
- **Consecuencias.** Aunque alguien apunte `tailscale serve` por error al puerto del PC, el móvil no pasa por «el PC» ni puede usar Claude. Las cabeceras exactas se comprueban con Tailscale de verdad antes de programar esa parte.

<a id="d51"></a>
## D51 · F12: un código por móvil, vinculado con un QR de un solo uso (05/12/2026)

- **Contexto.** Hoy cualquier proceso del PC que llegue al endpoint «Remoto» puede leer y cambiar candidaturas. Era un pendiente de la F7a.
- **Decisión.** Cada móvil tiene su propio código. En Ajustes del PC, «Vincular un móvil» enseña un QR con un código de un solo uso que caduca a los 10 minutos; el móvil lo canjea y recibe su código, que en la BD solo se guarda con hash. Sin caducidad automática. Desde el PC se ve el último uso de cada móvil y se puede desvincular o cambiar el código, con efecto inmediato. Por el remoto, todo `/api` sin código válido da 401.
- **Descartado.** Un código fijo en el archivo de configuración, que para cambiarlo obliga a editar y reiniciar. Hacerlo caducar cada 90 días, que obliga a volver a escanear sin ganar mucho con Tailscale delante.
- **Consecuencias.** El código nunca se ve en la pantalla del PC ni en una foto del QR, y no sale en el log.

<a id="d52"></a>
## D52 · F12: qué hace el móvil sin el PC y qué solo puede mirar (05/12/2026)

- **Contexto.** Desde el móvil se apunta y se consulta, pero lo que gasta Claude o envía correo sigue siendo solo del PC ([D03](#d03), [D04](#d04)).
- **Decisión.** Sin conexión con el PC, el móvil enseña lo último que vio, hasta 7 días, y avisa de la hora; los cambios no se guardan para después. Un aviso al día por Web Push a las 9:00, solo con números, sin empresas ni puestos. Las preparaciones del CV y la carta se ven en lectura; del PDF del CV, solo el nombre. El `PATCH` pendiente desde la F0 no se hace: el PUT con la versión leída ya evita pisar cambios ([D27](#d27)).
- **Descartado.** Una cola de cambios sin conexión, que chocaría con los cambios del PC. Avisar por correo. Descargar el PDF en el móvil, de momento.
- **Consecuencias.** Lo que se muestra en la pantalla bloqueada no dice nada de nadie. Los avisos son lo primero que se recorta si hay prisa.

<a id="d53"></a>
## D53 · Los tests pasan a xUnit v3 con Microsoft.Testing.Platform (05/12/2026)

- **Contexto.** La versión 2 de xUnit solo recibe arreglos críticos, y el SDK de tests, el adaptador y coverlet iban una versión mayor por detrás.
- **Decisión.** Migrar a `xunit.v3` con Microsoft.Testing.Platform, con un `global.json` que lo indica y el paso «Tests» del CI adaptado. Al hacerlo desaparecen los tres paquetes de VSTest. El aviso que pide pasar el token de cancelación en cada llamada (xUnit1051) se silenció al principio y se arregló después en cuatro tandas; con el #210 salió el `NoWarn`.
- **Descartado.** Seguir en v2. La variante de v3 que sigue con VSTest, que xUnit anuncia que dejará de mantener.
- **Consecuencias.** Es un cambio pequeño y se hace entre dos subfases, para no chocar con las que tocan muchos tests. El CI exige un mínimo de tests descubiertos, así que si un día no se ejecuta ninguno sale en rojo.

<a id="d54"></a>
## D54 · F13: los topes de filas de la demo son de todos, no de cada visitante (05/12/2026)

- **Contexto.** La auditoría de seguridad vio que en la demo cualquiera podía llenar la BD y el disco hasta el siguiente resembrado: 2.000 candidaturas dejaban 22 MB y el alta pasaba de 128 ms a 2,7 s. Con un tope bajo (60 candidaturas), un solo visitante lo alcanzaba en un minuto y dejaba la demo sin poder crear nada durante una hora.
- **Decisión.** Topes globales en `Demo:Topes`, altos para que no los alcance quien prueba la app: 200 candidaturas, 300 empresas, 60 recordatorios sueltos y, por candidatura, 20 notas, 20 recordatorios y 30 cambios de estado. Al pasarlos, 409 «La demo admite como mucho…; se vacía cada hora.». Al llegar al tope de empresas se borran antes las que no tienen ninguna candidatura (las que dejan las ediciones y los borrados). Lo que frena a un visitante es el limitador de 30 escrituras por minuto e IP; el tamaño lo acotan los topes (unos 15–40 MB como mucho) y el `VACUUM` tras cada resembrado lo devuelve a lo sembrado.
- **Descartado.** Topes por visitante: en la demo no hay cuentas, y por IP se esquivan cambiando de red y castigan a los que comparten una. Dejar la demo en solo lectura ([D3 del plan de la F13](planes/F13-PLAN.md)), que enseña mucho menos.
- **Consecuencias.** Alguien con muchas IP aún puede llenar la demo hasta el siguiente resembrado, como mucho una hora. Las empresas que escribe un visitante salen en el autocompletado de los demás hasta entonces, igual que sus candidaturas salen en el tablero.

<a id="d55"></a>
## D55 · F10: el canal lo decide la preparación; el del enlace solo se propone (05/12/2026)

- **Contexto.** La primera versión del dominio de la F10 deducía el canal del enlace de la oferta: con un enlace de LinkedIn, la candidatura se enviaba por LinkedIn. Pero la preparación del CV y la carta ya dice por dónde se piensa enviar, y en la F9 todo iba por correo.
- **Decisión.** El canal es el previsto en la preparación o, si no hay uno válido, el correo, como en la F9 (`ReglasEnvio.CanalDe`). Lo que se deduce del enlace va aparte, en `CanalSugerido`, y es solo una propuesta. Al crear un envío solo se admiten tres: el correo, el previsto y el sugerido; cualquier otro da 400 en `canal`. `GET /api/candidaturas/{id}/envios/canales` dice al front cuáles ofrecer.
- **Descartado.** Que el enlace mande, o admitir cualquier canal que pida el navegador.
- **Consecuencias.** El correo siempre está disponible, aunque la oferta sea de un portal. Salió en la revisión del #165 y se completó en el #171.

<a id="d56"></a>
## D56 · F10: no se deshace una Enviada que dejó enviada una solicitud por portal (05/12/2026)

- **Contexto.** Con «Ya la he enviado», o al arrastrar a Enviada una candidatura con la hoja abierta (la D7 del plan), la solicitud por portal queda Enviada. Si después «Deshacer» devolvía la candidatura al estado anterior, la solicitud seguía enviada para siempre con la candidatura sin enviar.
- **Decisión.** «Deshacer» el paso a Enviada da 409 `YaEnviada` («La solicitud por el portal ya consta como enviada: no se puede deshacer.») si con ese paso quedó enviada una solicitud por portal (`ReglasEnvio.ComprobarDeshacer`). Deshacer cualquier otro cambio sigue igual.
- **Descartado.** Deshacer también la solicitud: lo que se ha enviado en un portal no se retira desde la app.
- **Consecuencias.** Como en el correo de la F9, lo que ya ha salido no tiene vuelta atrás. Salió en la revisión del #171.

<a id="d57"></a>
## D57 · F10: la lista de respuestas habituales sin guardar vive en el servicio, no en el editor (05/12/2026)

- **Contexto.** El editor de respuestas habituales de la página Perfil se vuelve a crear cuando la sección cambia de sitio al releer el perfil, por ejemplo tras un 409 porque el archivo cambió fuera o al crearse la sección la primera vez. Con el borrador dentro del editor, se perdía lo escrito.
- **Decisión.** La lista sin guardar se guarda en `PerfilService`, como ya se hacía con el borrador de una sección. Tras un 409 sigue ahí, salir de la página pregunta y, si las respuestas cambiaron fuera, la página lo avisa y al guardar va la lista propia con el hash nuevo.
- **Descartado.** Guardar el borrador en el componente del editor.
- **Consecuencias.** Un conflicto no hace perder nada; decido yo qué versión se queda. PR #172.

<a id="d58"></a>
## D58 · F12: el límite de canjes del código del móvil, global hasta tener el paso 0 (propuesta, 05/12/2026)

- **Contexto.** El plan de la F12 pide limitar `POST /api/movil/canjear` a 5 intentos por minuto por IP. Pero detrás de `tailscale serve` todas las peticiones llegan a la API desde la propia máquina, así que un límite por dirección sería en la práctica uno solo para todos. Ir por `X-Forwarded-For` solo vale si Tailscale la pone siempre y el móvil no la puede falsear, y eso no se sabrá hasta el paso 0 (probar Tailscale de verdad).
- **Estado.** Implementada en el #173 siguiendo el plan, pero que sea global sigue siendo una propuesta pendiente de Eduardo: no está aprobada de forma explícita.
- **Propuesta.** Un límite global de 5 canjes por minuto para todo `canjear`, que basta porque solo hay un código pendiente a la vez. Se revisa con el informe del paso 0.
- **Descartado.** Limitar por `RemoteIpAddress`, que detrás del proxy no distingue a nadie, o fiarse de `X-Forwarded-For` sin haberlo comprobado.
- **Consecuencias.** Alguien que pruebe códigos a ciegas puede impedir un canje durante un minuto, pero no acertar uno: el código tiene 32 bytes al azar y caduca a los 10 minutos. En el #173 era una política del limitador de ASP.NET; tras la auditoría de seguridad de la F12 es [`LimiteCanjear`](../src/RadarEmpleo.Domain/Movil.cs), dentro de `DispositivosMovilService`, y solo cuentan los códigos bien formados que no valen: una web abierta en el PC (403 por `Sec-Fetch-Site`/`Origin`) o una petición mal formada (415, código con otra forma) ya no gastan intentos. El sexto fallo del minuto da 429 con `Retry-After` (lo que falta de la ventana) y no vincula nada aunque el código sea bueno. Un `CodigoUsado` también cuenta como fallo. El código es de un solo uso: si el móvil pierde la respuesta del canje (se corta la red justo entonces), el código ya está gastado y hay que generar otro QR en el PC; es un intercambio aceptado a cambio de no poder canjear dos veces el mismo código. Si el paso 0 confirma que `X-Forwarded-For` es fiable, se puede pasar a por IP.
- **Cambio (06/12/2026, auditoría de seguridad de la F12).** Con 5 códigos falsos por minuto se podía impedir vincular. Ahora el canje mira primero el código pendiente (por su hash, dentro del cerrojo): el bueno y vigente se canjea aunque el límite esté agotado, y solo lo que no vale (también el ya usado o caducado) pasa por el límite y da 429. A cambio, con el límite agotado un 429 ya equivale a «no es el código», así que el límite deja de frenar la fuerza bruta: lo que la impide es el código (32 bytes al azar, 10 minutos, uno a la vez).

<a id="d59"></a>
## D59 · El Rastreo se vigila con una foto de toda la Curriculum (05/12/2026)

- **Contexto.** El Rastreo es la única tarea con Claude que puede escribir en la carpeta Curriculum. Hasta ahora solo se comprobaban los archivos que se esperaba que tocara (el registro y el perfil, con su hash), así que un cambio en un CV o en otro informe pasaba sin verse.
- **Decisión.** Antes y después de la tarea, una foto de toda la carpeta (`FotoCurriculum`): ruta, tamaño y fecha de cada archivo, y el hash solo de lo modificado en los últimos segundos. Si cambia, aparece o desaparece algo que no sea su informe, la ejecución queda en Error, nombra las rutas y el informe no se aplica. Lo que escribe la propia app mientras tanto solo se exime si el archivo tiene justo el hash que ella apuntó en `EscriturasDeLaApp`.
- **Descartado.** Vigilar solo los archivos esperados. Eximir por ruta lo que escribe la app, sin mirar el contenido: Claude podría colar otro archivo en esa ruta.
- **Consecuencias.** Si cambio algo en la carpeta mientras busca, el rastreo queda en Error aunque no haya pasado nada malo; el mensaje lo dice y no pide reintentar, porque eso vuelve a gastar. PR #167.

<a id="d60"></a>
## D60 · En la web, solo son enlaces `http:`, `https:` y `mailto:` (05/12/2026)

- **Contexto.** La web pinta como Markdown los informes del Rastreo, que escribe Claude con contenido de webs, y las notas, que en la demo escribe cualquiera. La auditoría vio que un enlace `search-ms:`, `ms-word:` o `file:` salía clicable y abría el Explorador o Word contra un recurso remoto: una vía de phishing.
- **Decisión.** Una lista de esquemas permitidos, no de prohibidos: solo `http:`, `https:` y `mailto:`, además de los relativos y las anclas. Cualquier otro sale como texto. Se comprueba en el renderer de `markdown.ts` y otra vez al final, sobre el HTML ya leído, para que no importe cómo llegue escrito (entidades, mayúsculas, tabuladores, `<area>`…). Los informes del Rastreo enseñan su HTML escrito, porque el prompt pide que no lleven. En el servidor, `ReglasInformeRastreo` cuenta como enlace «de fuera» cualquier esquema que no sea https a un portal de la lista.
- **Descartado.** Prohibir solo los esquemas peligrosos conocidos: siempre puede aparecer otro.
- **Consecuencias.** Un enlace legítimo con otro esquema se ve como texto y hay que copiarlo. El revisor probó más de 40 formas de colar un esquema. PR #164.

<a id="d61"></a>
## D61 · F10: un PDF cambiado se avisa en la hoja, pero no impide «Ya la he enviado» (06/12/2026)

- **Contexto.** En la solicitud por portal, «Ya la he enviado» daba 409 `AdjuntoCambiado` si el CV o la carta del disco ya no eran los revisados. Pero la app no envía nada: cuando lo pulso, ya he subido los PDF al portal. Negarse dejaba la solicitud pendiente aunque ya hubiera salido, y el aviso llegaba tarde.
- **Decisión.** Dos pasos. Antes: la hoja compara el CV y la carta del disco con la huella de la revisión y, si no coinciden, lo avisa la primera de todas («El CV ha cambiado desde que se revisó. Ábrelo y míralo antes de enviarlo.», y lo mismo con la carta). Después: «Ya la he enviado» se acepta igual y la nota de la ficha añade «Un PDF había cambiado desde la revisión.». Sigue el 409 `ResumenCambiado` si la hoja que se veía es vieja (otra pestaña).
- **Descartado.** Bloquear «Ya la he enviado», o no decir nada.
- **Consecuencias.** Lo que dice la ficha es lo que pasó, y el aviso llega cuando aún se puede corregir. El correo de la F9 sigue sin enviar un PDF distinto del revisado: ahí sí lo manda la app.

<a id="d62"></a>
## D62 · El repositorio sigue público (06/12/2026)

- **Contexto.** El escáner de secretos de GitHub abrió una alerta por una clave inventada de los tests del comprobador de datos personales, y me planteé poner el repositorio en privado.
- **Decisión.** Sigue público: es el portfolio. La alerta se cerró como «usada en tests», y los tokens inventados de los tests van escritos de forma que no parezcan claves reales (#159).
- **Descartado.** Ponerlo privado, que quita lo que el repo enseña y no arregla nada: lo que importa es que no entre ningún dato real.
- **Consecuencias.** Siguen las mismas reglas: solo datos inventados, correos de dominios reservados y el comprobador en cada PR ([D41](#d41)).

<a id="d63"></a>
## D63 · Los planes, en `docs/planes/`, y los de las fases cerradas, aparte (06/12/2026)

- **Contexto.** En `docs/` se habían juntado 16 documentos: los que explican el proyecto y un plan por fase, vivos y cerrados mezclados.
- **Decisión.** En la raíz de `docs/` quedan HISTORIA, DECISIONES, ARQUITECTURA, PROCESO, DISENO y un índice (`README.md`). Los planes van a `docs/planes/`, y cuando una fase se cierra, su plan pasa a `docs/planes/cerrados/` con `git mv` y se arreglan los enlaces. Si un plan y la historia no dicen lo mismo, manda la historia.
- **Descartado.** Dejarlo todo en una carpeta, o borrar los planes cerrados, que cuentan qué se pensó antes de cada fase.
- **Consecuencias.** El comprobador de datos personales tuvo que mirar también las subcarpetas de `docs/` antes de mover nada (#178). PR #180.

<a id="d64"></a>
## D64 · Un CI más estricto: cancelar lo viejo, tiempos máximos, avisos como errores y un mínimo de tests (06/12/2026)

- **Contexto.** Una auditoría de mantenimiento vio que cada push a un PR lanzaba otra ejecución completa sin parar la anterior, que ningún trabajo tenía tiempo máximo, que los avisos del build de .NET no paraban nada y que Dependabot no vigilaba los paquetes de NuGet ni los de npm.
- **Decisión.** `concurrency` cancela la ejecución anterior de un PR, salvo en los push a `main`, que se revisan todos, y editar la descripción va en su propio grupo. Tiempos máximos de 15 o 20 minutos por trabajo. Build con `-warnaserror`. El mínimo de tests descubiertos sube a 6.000 ([D53](#d53)). Dependabot, semanal también para NuGet y npm, con parches y menores agrupados y sin saltos de versión mayor.
- **Descartado.** Dejar el CI como estaba y fiarse de mirar los avisos a mano.
- **Consecuencias.** Un aviso nuevo rompe el build, así que cada subida de paquetes se comprueba con `-warnaserror` (#187). Si se borran muchos tests a propósito, hay que bajar el mínimo en el mismo PR. PR #184.

<a id="d65"></a>
## D65 · La web de presentación, en mosaico y con textos mínimos (06/12/2026)

- **Contexto.** La web de presentación (repositorio aparte, `RadarEmpleo-web`) enseñaba el recorrido de la app en un carrusel que pasa solo, con un texto en cada pantalla.
- **Decisión.** De cuatro maquetas propuestas, un mosaico de tarjetas (estilo «bento») en el que se ve todo de un vistazo, con un visor que abre cada vídeo sin salir de la página. Textos mínimos: un título y una frase como mucho, sin explicar lo que ya se ve.
- **Descartado.** El carrusel: de un vistazo solo se ve una pantalla. Las otras tres maquetas.
- **Consecuencias.** En marcha. Se está probando el mismo mosaico en Inicio de la app.

<a id="d66"></a>
## D66 · F12: lo que no es ni el PC ni el móvil recibe 403, también con un código válido (06/12/2026)

- **Contexto.** El PR 3 de la F12 endurece los canales ([D50](#d50)): «Local» con un `Host` de la propia máquina y sin cabeceras de proxy, «Remoto» con el `Host` de `Movil:DireccionRemota`. Si no se cumple, el canal pasa a «Desconocido». Hasta ahora «Desconocido» se trataba como el móvil: con el código de un móvil vinculado, pasaba. Así, una web o un proceso del PC que llamara directo al puerto del móvil con un código robado seguiría entrando.
- **Decisión.** En modo Local, cualquier petición del canal «Desconocido» recibe 403 con `codigo: "CanalNoPermitido"`, antes de mirar el código del móvil: también `canjear`, la web y `/health`. Lo que llega con `Tailscale-Funnel-Request` recibe 403 con `codigo: "Funnel"` por cualquier canal, solo en Local (en la demo no hay Tailscale, y la regla iría antes de su limitador por IP). `Movil:DireccionRemota` entra sola en `AllowedHosts` (solo en Local y solo si es un nombre válido). Los 401 del remoto dejan en el log el método, la ruta (sin caracteres de control) y la IP (la última de `X-Forwarded-For` si es una IP; si no, la de la conexión), nunca el código; esos avisos y los de los dos 403 salen como mucho uno por minuto cada uno, con cuántos se han callado. `Movil:DireccionRemota` se lee una vez al arrancar: cambiarla pide reiniciar. El proxy de `ng serve` (`web/proxy.conf.json`, sin `xfwd` ni `changeOrigin`) no añade cabeceras y deja `Host: localhost:4200`, así que el PC no cambia.
- **Descartado.** Seguir aceptando el código del móvil por «Desconocido». Devolver 400 o 401: el 401 haría que el móvil volviera a la pantalla de vincular sin que sirviera de nada.
- **Consecuencias.** Sin `Movil:DireccionRemota`, el puerto del móvil no responde a nada. Si se apunta `tailscale serve` por error al puerto del PC, el móvil recibe 403 en vez de entrar como el PC. Las cabeceras están confirmadas con el código fuente de Tailscale (`ipn/ipnlocal/serve.go`); falta la prueba con el móvil real ([F12-PLAN.md](planes/F12-PLAN.md) §4.1).
