# RadarEmpleo: ampliación «Preparar y enviar» (F4 en adelante)

Plan del arquitecto del 06/11/2026, **aprobado por Eduardo el 06/11/2026 («adelante»: sí a todas las recomendaciones)**. Sustituye a las fases F4-F8 del apartado 8 de `PLAN.md`; el resto de `PLAN.md` sigue valiendo. Pendiente de decidir más adelante (antes de la F11): si la «casilla de privacidad imprescindible de la candidatura» es permiso permanente.

## 1. Resumen

Dos acciones nuevas desde la ficha:
- **«Preparar CV y carta»**: lanza `redactor-cv` y `revisor-candidatura` (hasta 2 vueltas de corrección). Los archivos van a `Curriculum\Candidaturas\Semana …\` como siempre; la app los muestra y los vincula como Documento.
- **«Enviar candidatura»**: por **correo** con código C# (Microsoft Graph + su Outlook.com), sin IA; por **portal** con un agente que usa su Chrome en dos pasos: «rellenar y pararse antes del último clic» y «confirmar».
- **Manual** (por defecto): entre los dos pasos está el OK de Eduardo. **Automático**: el OK lo sustituyen reglas estrictas, solo en canales permitidos.

Antes de programar, **F4 = 1 día de pruebas de viabilidad**: no se sabe sin probar si Claude in Chrome funciona desde `claude -p` sin nadie delante ni si deja dar el último clic de «enviar» en una sesión sin persona (en el chat lo bloquea si Eduardo no lo ordena). **Nunca se intenta saltar ese bloqueo ni se finge una confirmación.**

## 2. Fases

| Fase | Qué | Días | Cómo comprobarlo |
|---|---|---|---|
| **F4** | **Pruebas de viabilidad** (scripts en el scratchpad, sin tocar la app ni datos reales): (1) `claude -p --chrome` usa su Chrome en una pestaña sin quitarle el foco; (2) rellenar un formulario de PRUEBA local y ver si deja pulsar «Enviar» sin persona, con y sin la frase «confirmado por Eduardo en RadarEmpleo»; (3) `--resume <sesión>` recupera la misma pestaña; (4) `claude -p --agent redactor-cv` genera un CV real en una carpeta temporal (tiempo y coste); (5) el Word de PowerShell no cierra ni bloquea un Word abierto de Eduardo; (6) registrar una app en Microsoft Entra con su hotmail y mandarse un correo con PDF por Graph (lo hace Eduardo); (7) reglas de permiso por ruta (`Write(...)`/`Edit(...)`) impiden escribir en `ofertas-enviadas.md` | 1 | Informe «funciona / no funciona / coste» de los 7 puntos. Si falla (1) o (3): plan B de portales (el paso B vuelve a rellenar y compara). Si falla (2): el envío por portal acaba siempre con el clic de Eduardo y el Automático queda solo para el correo. Si falla (6): correo por Chrome en outlook.live.com |
| F5 | Documentos, perfil y bandeja de rastreos (antigua F4) + `Documento` ampliado (Origen, Vigente, Hash, PreparacionId), visor de PDF en la ficha, función pura `CarpetaSemana`, limpieza de `.tmp` huérfanos en `radar\` | 2 | Abrir en la app el PDF del CV de Marco Talento; pasar una oferta de ejemplo a Detectada; `CarpetaSemana(06/11/2026)` = «Semana 2026-11-02 (2 - 8 nov)» y `CarpetaSemana(29/10/2026)` = «Semana 2026-10-26 (26 oct - 1 nov)» |
| F6 | Recordatorios, Hoy y estadísticas (antigua F5) + página Ajustes vacía + hueco «Esperan tu OK» en Hoy | 1,5 | 3/11 y 17/11 de LinkedIn; un seguimiento real en Hoy; Ajustes desde «Más» |
| F7 (**hecha: F7a el 16/11/2026, F7b el 24/11/2026 y F7c el 02/12/2026**, ver `F7-PLAN.md`) | Agentes base (antigua F6) + `EjecucionAgente` enlazada a preparación/envío, bloqueo compartido de Chrome (tarea de los lunes y `/empleo`), gasto del día, hash del registro antes y después de cada ejecución | 2,5 | Extraer registro propone ~45-50; Analizar encaje rellena la pega; 403 por el 5181; hash de `ofertas-enviadas.md` igual tras cada ejecución |
| **F8** (**hecha el 04/12/2026**, con la prueba real; ver `F8-PLAN.md`) | **Preparar candidatura** | 2,5 | En una candidatura real: en 10-25 min, CV y carta en PDF de 1 página en la carpeta de la semana, vinculados, con veredicto del revisor; pasa a Preparada |
| **F9** (**código cerrado el 04/12/2026** y «Ya lo he corregido» el 05/12, API y pantalla (#134 y #149); ver `F9-PLAN.md`; falta la prueba real con la app registrada en Entra y, tras ella, quitar el modo prueba `Correo:SoloACuentaConectada`) | **Enviar por correo** (Manual) | 1 | Con su permiso, correo de prueba a sí mismo con el CV; aparece en Enviados; candidatura de prueba Enviada con seguimiento +7 y línea en `radar\envios.md` |
| **F10** (**plan aprobado el 05/12/2026**, ver `F10-PLAN.md`; sustituye al agente con Chrome de este plan) | **Enviar por portal** (Manual): F10a, hoja de solicitud asistida para todos los portales (solicita Eduardo, la app no toca ninguno); F10b, respuestas del formulario propuestas por Claude solo con sus datos; F10c, navegador aislado solo en webs sin cuenta y solo si pasan las pruebas de viabilidad | 2 (+2-3 la F10c) | Una real por LinkedIn o InfoJobs, solicitada por Eduardo desde la hoja, Enviada con el texto de confirmación del portal en la ficha. Una pregunta nueva del formulario → «Necesita tu respuesta» sin inventar nada |
| F11 | Modo Automático con salvaguardas | 1,5 | Tests de `ReglasEnvioAutomatico`; en vivo con correo desbloqueado: preparar → se envía sola → aviso por correo y en Hoy; «Pausar» detiene la siguiente |
| F12 (**plan aprobado el 05/12/2026**, ver `F12-PLAN.md`: PWA servida por la API, Tailscale serve y un código por móvil con QR) | Móvil (antigua F7) + vista de solo lectura de «Esperan tu OK» y envíos | 3 (1,5 en el plan de noviembre) | Con datos móviles: tablero, nota que aparece en el PC, envío pendiente con «Confírmalo en el PC» |
| F13 (**en marcha**: comprobador de datos personales en el CI, demo cerrada, datos de ejemplo, lectura y aviso hechos; lista para publicarse (#148) sin desplegar todavía; faltan los envíos de ejemplo y el cierre, ver `F13-PLAN.md`) | Demo y portfolio (antigua F8) + preparaciones y envíos de ejemplo, envío y correo apagados en Demo | 1,5 | URL pública con datos inventados; CI en verde; script sin datos personales |
| F14 (**hecha el 04/12/2026**, ver `F14-PLAN.md`) | **Perfil desde la app** (propuesta del 23/11/2026, ver 7c): F14a editarlo por secciones; F14b «Mejorar mi perfil con Claude» | 2-3 | F14a: cambiar los filtros en la app y verlos en `perfil-busqueda.md` sin pisar un cambio de `/empleo`; F14b: una propuesta de Claude aceptada a medias deja en el archivo solo lo aceptado |
| F15 | **Preparar entrevista** (propuesta del 23/11/2026, ver 7d): «Preparar entrevista con Claude» en la ficha de una candidatura en Entrevista | 1,5-2 | En una candidatura de prueba en Entrevista: un documento en su carpeta con preguntas probables y respuestas basadas en el CV real, sin datos inventados |
| F16 | **LinkedIn** (propuesta del 23/11/2026, ver 7d): propuestas de mejora del perfil y borradores de mensajes a reclutadores; solo propone, nunca publica ni envía | 1,5-2 | Un borrador de mensaje desde la ficha que se copia con un toque; ninguna petición sale a LinkedIn |

Total ~17 días. Si hay que recortar: F11, estadísticas por motivo e importación de LinkedIn.

Pendientes del apartado 11 de `PLAN.md`: `.tmp` huérfanos y Curriculum vacía en tests → F5; seguimiento al pasar a Entrevista/Oferta → F6; endpoint de agentes por nombre, Origen en el servidor, «Aplicar» revalidado con hash → F7; `Version` → F12 (el front ya manda la versión leída al editar desde el PR #32; el `PATCH` no se hace, D52); Scalar en Demo y datos personales del historial → F13.

## 3. Preparar candidatura (F8)

**Flujo:** botón destacado «Preparar CV y carta» (en Detectada, solo PC) → diálogo con canal deducido del enlace (`ReglasCanal`, desde `portal-desde-enlace.ts`; con Correo se pide la dirección) y «Con carta: Sí/No» → `OrquestadorPreparacion` encola:

| Paso | Qué | Entrada (la monta la app) | Salida (`--json-schema`) |
|---|---|---|---|
| 0 | `--agent analista-ofertas` si falta el encaje | enlace, puesto, empresa | encaje, pega, CV de partida, qué destacar, puentes |
| 1 | `--agent redactor-cv` | oferta y análisis, conCarta, canal, carpeta de la semana calculada por la app, nombre de empresa limpio, «no toques ofertas-enviadas.md ni perfil-busqueda.md», y asunto/cuerpo si es Correo | rutas .docx/.pdf, CV de partida, páginas, cambios, puentes, dudas, asunto/cuerpo |
| 2 | `--agent revisor-candidatura` | rutas, oferta, análisis, correo | veredicto LISTA/CORREGIR, fallos[], sugerencias[] |
| 3-4 | redactor con fallos[] + revisor (máx. 2 vueltas más) | | |

LISTA → preparación «Lista», Documentos CV/Carta (Vigente, Hash SHA-256), candidatura a Preparada. CORREGIR tras 2 vueltas → «Con fallos» con «Pedir que lo corrija otra vez» o «Usarla igualmente» (solo Manual, marca `AceptadaPorEduardo`).

**Archivos:** en `Curriculum\Candidaturas\Semana …\` con los nombres de siempre (`CV_<Persona>_<Stack>_<Empresa>`, con la persona de `Preparacion:NombreArchivos`, `Carta_Presentacion_…`, `Correo_<Empresa>.txt`); si existe, `_2`, nunca sobrescribir otra candidatura. Regla 6 nueva del híbrido: los agentes lanzados por la app solo escriben en la carpeta de la semana (permisos por ruta + validar rutas devueltas + hash del registro y del perfil antes y después). Lo interno va a `%LOCALAPPDATA%\RadarEmpleo\ejecuciones\<id>\` y a la BD.

**En la app:** panel «CV y carta» con pestañas CV | Carta | Correo (PDF en iframe vía `GET /documentos/{id}/archivo`), «Lo que ha cambiado», «Qué decir en la entrevista», «Dudas para ti», veredicto; barra de pasos con tiempo y «Cancelar» (sondeo cada 5 s). Móvil v1: solo el nombre.

**Pedir cambios:** (1) «Abrir en Word» + «Revisar otra vez»; (2) chips fijos («Más corto», «Quitar/Añadir la carta», «Destacar más el proyecto X» de una lista, «Cambiar el titular»); (3) comentario ≤300 caracteres, solo puerto local, entre delimitadores como dato, revisor siempre después, guardado como Nota (excepción acotada aprobada).

**Coste estimado (a medir en F4):** encaje 0,1-0,4 USD; redactor 0,5-1,5; revisor 0,2-0,6; peor caso 20-30 min y 2-6 USD. Topes: 0,5 / 2 / 1 por paso, 8 por preparación, 15 al día (Ajustes, «Gastado hoy»). `sonnet` en el revisor si basta.

**Fallos:** tiempo/CLI/tope → «Error» + «Reintentar» (no se borra nada en Curriculum); JSON fuera de esquema o rutas fuera de la carpeta → no se vincula; PDF de 2 páginas → fallo del revisor; hash del registro/perfil cambiado → aviso rojo; Word abierto → «Cierra el CV en Word y pulsa Reintentar»; API reiniciada → «Error: se interrumpió».

## 4. Enviar candidatura (F9-F10)

> **Portales: sustituido el 05/12/2026 por [F10-PLAN.md](planes/F10-PLAN.md)** ([D45](DECISIONES.md#d45) a [D47](DECISIONES.md#d47)). LinkedIn, InfoJobs y las webs con cuenta van solo en asistido: la app prepara la hoja y Eduardo solicita. El agente `enviador-candidaturas` no se hace. El correo sigue como aquí.

| Canal | Cómo | Parada en Manual | Especiales |
|---|---|---|---|
| Correo (Outlook.com) | C# sin IA: Graph `POST /me/sendMail`, MSAL cliente público con código de dispositivo, `Mail.Send` + `User.Read`, token cifrado con DPAPI en `%LOCALAPPDATA%\RadarEmpleo`; adjuntos PDF | Vista previa (para, asunto, cuerpo editable, adjuntos) y «Enviar correo» | Plan B: agente con Chrome en outlook.live.com. SMTP con contraseña no sirve |
| LinkedIn solicitud sencilla | Agente `enviador-candidaturas` con `--chrome`, una pestaña sin traerla al frente; truco del input de archivo | Página «Revisar» | Desmarcar «Seguir a la empresa»; si redirige a la web, cambiar canal; carta solo si hay campo |
| InfoJobs | El mismo agente; carta como texto | Antes del último «Inscribirme/Enviar» | Un solo CV adjunto: si hay otro, para («Borra el CV antiguo y pulsa Seguir»); avisos de datos: siempre su sí; PrevIA aceptada (permiso permanente); comprobar «Ya te has inscrito» |
| Web sin cuenta | El mismo agente | Antes de «Enviar» | Permiso de dominio de la extensión → para; fecha de nacimiento vacía; solo la casilla RGPD de la candidatura; nunca crear contraseña |
| Web con cuenta (Workday) | Solo tras crear cuenta e iniciar sesión él | Página «Revisión» | Corregir autorrelleno (dirección, mayúsculas) |

Agente nuevo `~/.claude/agents/enviador-candidaturas.md` (aprobado) con modos **rellenar** (nunca pulsa el botón final) y **confirmar**, para la app y `/empleo`. Respuestas habituales de formularios → nueva sección en `perfil-busqueda.md` (aprobado; la escribe el equipo con su OK).

**Dos pasos:** (1) `ReglasEnvio` en C# (preparación Lista o aceptada, PDF con hash revisado, no enviada ya, un envío abierto por candidatura, aviso si misma empresa <30 días, bloqueo de Chrome libre). (2) Paso A «Rellenar» (máx. 10 min, 1,5 USD) → JSON con resultado (ListoParaEnviar/NecesitaTuAyuda/OfertaCerrada/YaInscrito/Error), campos, adjuntos, consentimientos, preguntas sin responder, botón final, url. (3) Manual: «Espera tu OK» con tarjeta resumen y «Enviar ahora» / «Lo termino yo en Chrome» / «Cancelar»; Automático: si pasan todas las reglas, paso B. (4) Paso B «Confirmar» (`--resume`, máx. 3 min, 0,5 USD): comprueba que todo coincide con el resumen aprobado; si no, no pulsa. Plan B sin `--resume`: rellenar otra vez, comparar y pulsar. (5) `POST /envios/{id}/confirmar` con `hashResumen` (409 si cambió), solo puerto local y JSON.

En Manual el prompt dice, de verdad, «Eduardo ha confirmado este envío en RadarEmpleo el DD/MM a las HH:MM con este resumen». En Automático solo «Eduardo ha autorizado envíos automáticos con estas reglas»; si la extensión no lo acepta, Automático solo para correo.

**Al terminar:** Enviada (Agente) con FechaEnvio y seguimiento +7, `TextoConfirmacion`, `UrlFinal`, nota en la ficha, aviso y regenerar `radar\candidaturas.md` y `radar\envios.md`. «Lo termino yo» → «Ya la he enviado». Sin confirmación clara → «Sin confirmar: compruébalo», nunca se reintenta solo.

**La app no escribe en `ofertas-enviadas.md`** (aprobado): escribe `radar\envios.md` («NO EDITAR»), y la línea ya aprobada en `SKILL.md`, `cazador-ofertas.md` y `analista-ofertas.md` se amplía: «Lee también `radar/candidaturas.md` y `radar/envios.md`; si un envío no figura en `ofertas-enviadas.md`, añádelo al registro con el estilo de siempre».

## 5. Modo Automático (F11)

Eduardo sigue eligiendo cada oferta («Preparar y enviar»); el Automático solo quita el OK final. Reglas en `ReglasEnvioAutomatico` (pura, con tests); si falla una, ese envío va a Manual y se dice por qué.

| Salvaguarda | Valor aprobado |
|---|---|
| Interruptor | Manual por defecto; Automático solo en Ajustes con aviso y confirmación |
| Desbloqueo por canal | Tras 5 envíos manuales correctos por ese canal |
| Canales | Correo sí; web sin cuenta sí (desmarcado al principio); LinkedIn e InfoJobs nunca (sin casilla, con explicación) |
| Revisor | Solo LISTA en la última vuelta y hash del PDF igual al revisado |
| Encaje | Alto o Medio |
| Dudas del redactor | Ninguna pendiente |
| Límite | 3 al día (hasta 5), 10 min entre envíos, 9:00-21:00 Madrid |
| Duplicados | Nunca la misma oferta; misma empresa no en 30 días |
| Avisos de datos/RGPD/términos | Nunca sin su sí, salvo permisos permanentes: PrevIA (sí); «casilla de privacidad imprescindible» (pendiente de que la elija) |
| Gasto | Tope diario; al llegar, pausa |
| Registro y aviso | `Envio` + `radar\envios.md` + log; correo a sí mismo por Graph y línea en Hoy |
| Pausa | Botón grande en Hoy y Ajustes; pausa sola tras 2 fallos seguidos, captcha o tope |

Siempre a Manual: pregunta abierta, salario, pregunta nueva, captcha (pausa el canal 24 h), crear cuenta, contraseña/iniciar sesión, permiso de dominio, aviso de datos no cubierto, datos sensibles, InfoJobs con otro CV, pide carta y no hay, autorrelleno que no coincide, >6 páginas, cualquier diferencia con el resumen.

## 6. Modelo de datos y endpoints

- `Documento` (F5): + Origen (Registro, Manual, Preparacion), PreparacionId?, Vigente, HashSha256?, Paginas?, FechaAlta; TipoDocumento + Correo.
- `Preparacion`: Id, CandidaturaId, Estado, Vuelta, ConCarta, CanalPrevisto, DestinoCorreo?, CarpetaSemana, CvPartida?, Veredicto?, InformeRevisorJson?, CambiosJson?, PuentesJson?, DudasJson?, AceptadaPorEduardo, CosteUsd, Inicio, Fin?, Error?.
- `Envio`: Id, CandidaturaId, PreparacionId, Canal (Correo, LinkedIn, InfoJobs, WebEmpresa), Modo, Estado, Destino, Asunto?, Cuerpo?, AdjuntosJson, ResumenJson, HashResumen, ConsentimientosJson, MotivoParada?, SesionClaude?, ConfirmadoEn?, FechaEnvio?, TextoConfirmacion?, UrlFinal?, CosteUsd. Índice único filtrado: un envío por candidatura en {Rellenando, EsperaTuOk, Enviando, Enviada}.
- `AjustesEnvio` (una fila, en BD): Modo, CanalesAutomaticos, LimiteDiario, MinutosEntreEnvios, HoraDesde/HoraHasta, Pausado, MotivoPausa?, PermisoPrevIA, PermisoPrivacidadBasica, TopeGastoDiarioUsd, CorreoAvisos.
- `EjecucionAgente`: + PreparacionId?, EnvioId?, Paso?; TareaAgente + Redactar, Revisar, RellenarEnvio, ConfirmarEnvio.

Estados:
```
Preparación: EnCola → Redactando → Revisando → (Corrigiendo → Revisando)×2 → Lista | ConFallos ; → Error | Cancelada ; Lista/ConFallos → Corrigiendo
Envío: Comprobando → Rellenando → EsperaTuOk → Enviando → Enviada ; Rellenando/Enviando → NecesitaTuAyuda | LoTerminasTu ; Enviando → SinConfirmar ; antes de Enviando → Cancelada | Fallido | OfertaCerrada
```

Endpoints (los que lanzan agentes o envían, solo endpoint local): `POST /candidaturas/{id}/preparaciones`, `GET /preparaciones/{id}`, `GET /candidaturas/{id}/preparaciones`, `POST /preparaciones/{id}/cambios`, `/revisar-otra-vez`, `/usar-igualmente`, `/cancelar`, `POST /documentos/{id}/abrir-en-word`, `POST /candidaturas/{id}/envios`, `GET /envios/{id}`, `GET /envios?desde&estado`, `POST /envios/{id}/confirmar {hashResumen}`, `PUT /envios/{id}/correo`, `POST /envios/{id}/seguir|lo-termino-yo|ya-enviada|cancelar`, `GET|PUT /ajustes/envio`, `POST /ajustes/envio/pausar|reanudar`, `GET /correo/estado`, `POST /correo/conectar|desconectar`; `GET /panel/hoy` gana «Esperan tu OK», «Necesitan tu ayuda», «Enviadas hoy» y estado del Automático.

## 7. Riesgos nuevos

| Riesgo | Mitigación |
|---|---|
| Condiciones de LinkedIn/InfoJobs (automatizar puede restringir la cuenta; rellenar con agente ya lo es) | Nunca en Automático; poco volumen, una pestaña, su sesión, clic final con su OK; nada extra (seguir, guardar) |
| Captchas | Nunca se resuelven; «Necesita tu ayuda» y canal en pausa 24 h |
| Irreversibles (doble envío, CV de otra empresa) | Índice único, «Ya te has inscrito», paso B compara con el resumen, hash del PDF, revisor busca restos; «Sin confirmar» no se reintenta |
| Extensión sin persona / último clic bloqueado | Se averigua en F4; plan B: clic de Eduardo y Automático solo correo; nunca fingir confirmación |
| Quitarle el foco | Una pestaña sin traer Chrome al frente; procesos ocultos; Word solo cuando él lo pide |
| Choque con `/empleo` o la tarea de los lunes | Bloqueo compartido de Chrome; una ejecución a la vez |
| Agente toca registro/perfil | Permisos por ruta, prompt, hash antes/después con aviso |
| Datos personales | BD local y `%LOCALAPPDATA%`, DPAPI, Graph con permisos mínimos, ClientId en `appsettings.Local.json`, Demo apagada, script en CI |
| Coste | Topes por paso, preparación y día; «Gastado hoy»; `sonnet` donde baste |
| Inyección desde la web de la oferta | Enviador sin herramientas de archivos; resumen revisado; paso B compara |
| Web abierta llama a `localhost:5180` | Solo JSON con preflight, sin CORS ajeno, `hashResumen`, solo puerto local |
| Entra no deja con cuenta personal | F4; plan B Chrome en outlook.live.com |

## 7b. Ideas de AIHawk para fases posteriores (15/11/2026)

Revisión de [AIHawk](https://github.com/feder-cr/jobs_applier_ai_agent_aihawk) (reescritura v1.0.0, MIT; se toman ideas, no código). Aprobadas por Eduardo para sus fases:

- **Rastreo en las webs de empleo de las empresas (F7c o posterior).** Una lista de empresas objetivo con su página de empleo en Greenhouse, Lever o Ashby (listados públicos en JSON); la app trae sus ofertas nuevas a la bandeja de Rastreos con código C#, sin IA, sin Chrome y sin tocar portales con cuenta. Complementa al rastreo de los lunes.
- **Prueba de cada envío (F10).** Además de `TextoConfirmacion` y `UrlFinal`, una **captura** de la página tras enviar, guardada en `%LOCALAPPDATA%\RadarEmpleo\envios\<id>\` y visible en la ficha; el envío se marca enviado, sin confirmar o no enviado.
- **Filtro previo por palabras del título (Rastreos).** Palabras que descartan una oferta antes de pasarla a la IA (por ejemplo «Senior» o tecnologías que no interesan), editables por Eduardo, con la oferta marcada «Descartada por filtro» y visible por si acaso.

Lo que AIHawk hace y aquí no se adopta: enviar sin revisión, rellenar con datos que no hay («Please see my attached CV», opciones «cercanas» en preguntas legales), crear cuentas con contraseña generada, leer el correo para sacar códigos, telemetría y pasar los datos por un intermediario de pago.

## 7c. Perfil desde la app (F14, propuesta del 23/11/2026)

Hoy la app solo lee `perfil-busqueda.md` (`PLAN.md`, punto 4) y el perfil se cambia con `/empleo` o a mano. Eduardo pidió el 23/11/2026 que la app ayude a hacerlo, en dos niveles. Va después de la F7b; el orden respecto a F8-F13 se decide al planificarla.

- **F14a. Editarlo en la app.** La página Perfil gana «Editar» por secciones (stack, filtros, idiomas, zonas y modalidad, salario, lo que no quiere). Guarda en `perfil-busqueda.md` conservando el resto del archivo tal cual (las secciones que la app no entiende no se tocan). Para no pisar un cambio de `/empleo` o hecho a mano, se guarda con el hash leído, como la importación: si el archivo ha cambiado, 409 «El perfil ha cambiado desde que lo abriste. Vuelvo a leerlo.». Copia del archivo antes de cada guardado. Solo desde el PC.
- **F14b. «Mejorar mi perfil con Claude».** Tarea de agente nueva, con el mismo patrón que AnalizarEncaje (cola, tope, sin herramientas, datos entre delimitadores y salida con esquema): Claude lee el perfil, el CV y las candidaturas (encajes, descartes y motivos) y **propone** cambios concretos por sección, cada uno con su porqué. La pantalla enseña cada propuesta como «antes → después» y Eduardo acepta o descarta una a una; solo lo aceptado se escribe, con el mismo hash y la misma copia que en F14a. **Claude nunca escribe el perfil por su cuenta.**
- Riesgos: que el formato del archivo cambie y la app no lo entienda (se edita solo lo que se reconoce y lo demás no se toca); inyección desde el CV o las ofertas en F14b (mismas defensas que AnalizarEncaje).

## 7d. Cerrar el circuito: entrevistas y LinkedIn (F15 y F16, propuesta del 23/11/2026)

Eduardo quiere que la app tenga el circuito completo que ha usado con `/empleo` (23/11/2026). Con la F7 (rastreo y encaje), la F8 (CV y carta), las F9-F11 (envío) y la F14 (perfil), faltan los pasos del preparador de entrevistas y del gestor de LinkedIn. Mismo patrón que AnalizarEncaje: tarea en la cola, con tope, sin herramientas salvo lo imprescindible, datos entre delimitadores, salida con esquema, solo desde el PC y sin datos inventados.

- **F15. Preparar entrevista.** En la ficha de una candidatura en Entrevista (o con un recordatorio de entrevista), «Preparar entrevista con Claude». Usa la oferta, la ficha, el perfil y el CV enviado. Genera: preguntas probables con respuestas basadas en la experiencia real, cómo explicar lo que falta, preguntas técnicas del stack de la oferta para practicar y preguntas para el entrevistador. Se guarda como documento (Markdown y PDF) en la carpeta de la candidatura y se vincula como Documento; se puede volver a generar. La investigación de la empresa por web, si se hace, va por la descarga segura de la app (reglas anti-SSRF de la F7b), nunca dejando a Claude navegar.
- **F16. LinkedIn.** Dos cosas, las dos solo como propuesta: (1) «Mejorar mi LinkedIn con Claude» en el Perfil: titular, «Acerca de», experiencia y aptitudes coherentes con el CV y `perfil-busqueda.md`, como «antes → después» que Eduardo copia a mano; (2) en la ficha, «Borrador de mensaje al reclutador» (presentarse, seguimiento tras enviar, agradecer tras la entrevista), que se copia con un toque. **La app nunca publica, envía ni inicia sesión en LinkedIn.**
- Riesgos: datos inventados o exagerados (el prompt y la revisión lo prohíben, como `revisor-candidatura`); inyección desde la oferta o la web de la empresa (mismas defensas que AnalizarEncaje); coste (tope por tarea y diario).

## 8. Decisiones de Eduardo (06/11/2026)

Todas aprobadas según la recomendación: (1) ciclo completo antes de móvil y demo; (2) F4 primero y aceptar el plan B que salga; (3) CV en `Candidaturas\Semana…`, los escribe el agente; (4) la app no escribe `ofertas-enviadas.md`, escribe `radar\envios.md` y `/empleo` lo pasa; (5) correo por Graph con su hotmail; (6) agente `enviador-candidaturas`; (7) «Respuestas habituales de formularios» en el perfil; (8) Word + chips + comentario ≤300; (9) en Automático él elige cada oferta; (10) correo y webs sin cuenta sí, LinkedIn/InfoJobs nunca; (11) desbloqueo tras 5 manuales; (12) 3/día, 10 min, 9-21 h; (13) PrevIA sí, casilla de privacidad **pendiente**; (14) 8 USD por preparación y 15 al día; (15) aviso por correo a sí mismo; (16) en el móvil solo ver, no confirmar.
