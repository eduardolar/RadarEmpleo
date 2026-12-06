# F10. Enviar la candidatura por un portal (modo Manual)

Plan del arquitecto del 05/12/2026, hecho sobre `origin/main` (c063bd8). Sigue a `PLAN-AMPLIACION.md` (apartados 2 y 4, fila F10) y a la F9 (`docs/planes/F9-PLAN.md`), cuyo `Envio` ya tiene todos los estados que necesita la F10. **Aprobado por Eduardo el 05/12/2026 con las opciones recomendadas de las diez decisiones del apartado 6** (resumen al final; el porqué, en [DECISIONES.md](../DECISIONES.md#d45), D45 a D47). Sustituye al envío por portal con Chrome del apartado 4 de `PLAN-AMPLIACION.md`.

**Hecho cuando:** una candidatura real por LinkedIn o InfoJobs queda Enviada desde la ficha con su prueba (texto de confirmación), y una con una pregunta nueva del formulario sale como «Necesita tu respuesta» sin que nadie invente nada.

**Estado a 05/12/2026.** Hechos los PR 1 (#165), 2 (#171) y 3 (#170 y #172). La hoja de la API todavía no trae las respuestas habituales: llegan en otro PR. Queda por decidir si el texto de confirmación del portal va también en `envios.md` (PR 2); de momento va solo en la nota de la ficha. Las decisiones que salieron al construir están en [DECISIONES.md](../DECISIONES.md#d55) (D55 a D57).

## 1. Resumen

El plan de noviembre era que un agente con Chrome rellenase LinkedIn, InfoJobs y las webs de empresa y se parase antes del último clic. Al estudiarlo hoy salen dos problemas: **la viabilidad de Chrome desde `claude -p` no se ha probado nunca** (la F4 no dejó informe; DECISIONES.md lo dice) y **las condiciones de uso de LinkedIn (y, casi seguro, las de InfoJobs) prohíben usar robots o automatismos** en su servicio, también para solicitar empleo. Como el repo es público y la cuenta de LinkedIn es la suya de verdad, propongo partir la F10 en tres:

- **F10a. Envío por portal asistido (sin IA, sin Chrome, para todos los portales).** En una candidatura Preparada con preparación Lista y canal LinkedIn, InfoJobs o web de empresa, «Enviar por el portal» abre una **hoja de solicitud**: enlace de la oferta, CV y carta en PDF para descargar, la carta como texto para copiar y sus «Respuestas habituales de formularios» con «Copiar». Eduardo solicita él mismo, en su navegador y con su sesión, y pulsa «Ya la he enviado» (con el texto de confirmación del portal si quiere pegarlo). La candidatura pasa a Enviada con seguimiento a +7, nota en la ficha y línea en `radar\envios.md`, como en la F9. Cumple los términos de todos los portales porque la app no toca ninguno.
- **F10b. Responder las preguntas del formulario con Claude.** Eduardo pega las preguntas del formulario; una tarea nueva sin herramientas (como AnalizarEncaje) propone respuestas sacadas **solo** del perfil, del CV y de sus respuestas habituales. Lo que no está en sus datos, y siempre el salario, datos legales o sensibles, sale como «Necesita tu respuesta», con un botón para guardar su respuesta en el perfil para la próxima vez. Tope 0,30 USD.
- **F10c (condicional). Rellenar con navegador solo en webs de empresa sin cuenta** (Greenhouse, Lever, Ashby, Workable, Teamtailor, SmartRecruiters, Bizneo, Viterbit) y nunca en LinkedIn ni InfoJobs. Solo si pasan antes unas pruebas de viabilidad con un formulario **local** (sin portales, con su OK y tope) y Eduardo elige el navegador (D2). Recomiendo un Chromium **sin cabeza y aislado** (Playwright MCP), sin sus sesiones, en lugar de su Chrome: no le quita el foco ni expone su correo ni su LinkedIn a una página con instrucciones escondidas.

La F10a y la F10b dan casi todo el valor (todo el circuito registrado en la app, menos trabajo al rellenar) en ~2 días, sin riesgo para sus cuentas. La F10c se decide con datos cuando acaben.

## 2. Qué hay y qué falta

### 2.1 Qué hay en `main`

| Pieza | Estado |
|---|---|
| `Envio` (`Domain/Envios.cs`) | Estados de la F10 ya definidos (`Comprobando, Rellenando, NecesitaTuAyuda, LoTerminasTu, OfertaCerrada`) pero sin transiciones; `Nuevo` fija `Canal = Correo`; `EstadosQueOcupan` = Rellenando, EsperaTuOk, Enviando, Enviada, SinConfirmar (falta `LoTerminasTu` y `NecesitaTuAyuda`). Faltan las columnas que la F9 dejó para la F10 (`ResumenJson, ConsentimientosJson, SesionClaude, UrlFinal, MotivoParada, CosteUsd`) |
| `CanalEnvio` (`Domain/Preparaciones.cs`) | `Correo, LinkedIn, InfoJobs, WebEmpresa`; la preparación guarda `CanalPrevisto` (lo deduce el diálogo de la F8) |
| `EnviosService` / `EnviosController` | Crear (400 si el canal no es Correo: `MensajeSoloCorreo`), editar, confirmar, `ya-enviada`, `no-salio`, cancelar, recuperar al arrancar; nota con `Origen.Agente`; regenera `radar\envios.md` (`ExportadorRadarMd`). `ReglasEnvio.Comprobar` (Preparada, preparación Lista, PDF con hash) y `AvisoMismaEmpresa` sirven tal cual. `CorreoEnMarcha` (409) al marcar Enviada a mano con un correo a medias |
| `LectorAdjuntos` | Lee los PDF de la preparación con `RutaSegura` y comprueba el hash: sirve para la hoja (descargas por `GET /documentos/{id}/archivo`) |
| Front `envios/` | `panel-envio` y `dialogo-enviar-correo`, `textos-envio.ts`, `vista-envio.ts`; solo correo |
| Agentes | Cola con topes por tarea y diario (`TopeGastoDiarioUsd`), `ConstructorArgumentos` con `--strict-mcp-config` **sin** `--mcp-config` (Claude nunca tiene navegador ni MCP), `--setting-sources ""` (no carga los agentes de `~/.claude`), `EjecutorClaudeFalso` para los tests, `BloqueoCompartido` (Chrome/`/empleo`) |
| Rastreo (F7c) | `ManejadorRastreo`: WebFetch solo a `DominiosRastreo` (portales y Greenhouse/Lever/Ashby/Workable, sin LinkedIn), escribe solo su informe; `RastreosService` lo pasa a la bandeja. No solicita nada |
| Descargador y LinkedIn | `DescargadorOfertasHttp` (anti-SSRF de la F7b) para leer la oferta; `LinkedIn.IdOferta` y `OfertasLinkedIn` leen la versión **para invitados** de la oferta (una petición por oferta, a petición de Eduardo) para el texto y para saber si está cerrada. Sirve en la F10a para avisar «La oferta parece cerrada» antes de abrir la hoja (sin peticiones nuevas: usa lo que ya hay en la ficha) |
| Encaje (F7b) | `ManejadorAnalizarEncaje`: patrón a copiar para la F10b (sin herramientas, datos entre delimitadores, esquema, tope, salida privada) |
| Perfil (F14) | `DocumentoPerfil` y `EscritorPerfil` editan por secciones con hash y copia; la F14b ya acepta propuestas una a una. **No existe** la sección «Respuestas habituales de formularios» (aprobada el 06/11) |
| Demo (F13) | Servicios apagados en Demo; el sembrador de envíos (PR 7 de la F13, aún sin fusionar) solo sembrará correo |

### 2.2 Qué falta

1. Dominio: envío por portal (crear en `LoTerminasTu`, «Ya la he enviado», descartar), que ocupe la candidatura, hash del resumen por portal, migración del índice.
2. Servicio y API: crear por canal de portal, hoja de solicitud, «Ya la he enviado» con texto opcional, nota y `envios.md` con el canal, cierre al marcarla Enviada a mano (D7).
3. Perfil: sección «Respuestas habituales de formularios» (pares pregunta → respuesta) editable en la app.
4. Front: panel y hoja de solicitud; móvil solo lectura.
5. F10b: tarea `ResponderFormulario`, endpoint, front y «Guardar en mis respuestas».
6. Demo: un envío por portal de ejemplo.
7. F10c (si se aprueba): pruebas de viabilidad, definición con navegador, manejadores Rellenar/Confirmar, captura, front con resumen y «Enviar ahora».

### 2.3 Términos de uso (a comprobar en el PR 0, leyendo, sin automatizar nada)

| Portal | Qué hace la F10 | Nota |
|---|---|---|
| LinkedIn | Solo asistido (F10a/b) | Sus condiciones prohíben bots, scripts y extensiones que automaticen actividad o lean el servicio; la solicitud sencilla es actividad en su cuenta. Riesgo: restricción de la cuenta |
| InfoJobs | Solo asistido | Comprobar las condiciones (lo habitual es prohibir robots y accesos automatizados). PrevIA y avisos de datos: los acepta él |
| Webs con cuenta (Workday y similares) | Solo asistido | Nunca crear cuenta, iniciar sesión ni guardar contraseñas |
| Webs sin cuenta (ATS) | Asistido; con navegador solo en la F10c | Las condiciones del ATS son con la empresa; las de la página de candidato pueden prohibir automatismos: lista blanca por dominio solo tras leerlas |

La lectura para invitados de LinkedIn que ya hace la F8 (una petición por oferta, a petición de Eduardo) no es de la F10, pero conviene que Eduardo la tenga presente (riesgos).

## 3. Diseño técnico

### 3.1 Dominio (`Domain/Envios.cs`, `ResumenEnvio.cs`, `ReglasEnvio.cs`)

```
F10a:  (nuevo) → LoTerminasTu ─YaLaHeEnviado(texto?)→ Enviada
                 LoTerminasTu ─Cancelar→ Cancelada
F10c:  (nuevo) → Comprobando → Rellenando → EsperaTuOk ─confirmar→ Enviando → Enviada | SinConfirmar
                               Rellenando → NecesitaTuAyuda | OfertaCerrada | Fallido ;  EsperaTuOk/NecesitaTuAyuda → LoTerminasTu | Cancelada
```

- `Envio.NuevoPorPortal(candidaturaId, preparacionId, canal, enlace, adjuntos, ahoraUtc)`: canal ≠ Correo (si no, `ArgumentException`); `Destino` = el enlace normalizado de la candidatura (https, sin usuario; si pasa de 254, 400 «El enlace de la oferta es demasiado largo»: subir `LargoDestino` a 2048 en la migración solo para portal es la alternativa); sin asunto ni cuerpo; `HashResumen = ResumenEnvio.HashPortal(canal, enlace, adjuntos)`.
- `YaLaHeEnviado(textoConfirmacion?, ahoraUtc)`: solo desde `LoTerminasTu` (y en la F10c desde `NecesitaTuAyuda`); texto ≤200, sin controles ni bidi (`Textos`); `TextoConfirmacion` = lo pegado o «La enviaste tú por {portal}.».
- `Cancelar` admite también `LoTerminasTu`.
- `EstadosQueOcupan` += `LoTerminasTu`, `NecesitaTuAyuda` (y `Comprobando`): un solo envío abierto por candidatura, por cualquier canal.
- `CodigosEnvio.PortalEnMarcha` (o generalizar `CorreoEnMarcha` a «EnvioEnMarcha» con un texto por canal; D7).
- `ReglasEnvio.Comprobar` igual para todos los canales; nuevo `ReglasEnvio.CanalDe(preparacion, candidatura)` (puro): el `CanalPrevisto` de la preparación; si es Correo, el flujo de la F9.

### 3.2 Datos

Migración `EnviosPortal`: reconstruye el índice filtrado `IX_Envios_CandidaturaId_Ocupa` con los estados nuevos (con `MigracionConCopia`). En la F10c, otra migración añade `ResumenJson`, `ConsentimientosJson`, `MotivoParada`, `UrlFinal`, `CosteUsd`, `RutaCaptura` y `SesionClaude` (nada de columnas muertas en la F10a). Test de migración como `MigracionEnviosTests`.

### 3.3 Servicio y API

- `EnviosService.CrearAsync`: con canal de portal, `ReglasEnvio.Comprobar` + `LectorAdjuntos` + `NuevoPorPortal`. Si la ficha ya sabe que la oferta está cerrada (`EstadoOferta.Cerrada` de la F8), 409 `OfertaCerrada` con «Usar igualmente» (no se descarga nada nuevo).
- `GET /api/envios/{id}/hoja` (`HojaSolicitudDto`): enlace, portal, adjuntos (`documentoId`, nombre, bytes), texto de la carta (sacado del `.docx` de la preparación con el lector de la F8, sin formato; null sin carta), respuestas habituales del perfil (de `DocumentoPerfil`), aviso de misma empresa. Solo PC para las acciones; lectura también desde el móvil, como en la F9.
- `POST /api/envios/{id}/ya-la-he-enviado {hashResumen, textoConfirmacion?}` (solo PC, JSON, 409 `ResumenCambiado` si los PDF cambiaron): `Enviada`, candidatura a Enviada con origen Manual (la envió él) y `FechaEnvio`, recordatorio +7, nota «Enviada por LinkedIn (la enviaste tú desde RadarEmpleo).», `envios.md` con el canal. Idempotente con el mismo hash.
- `POST /api/envios/{id}/cancelar`: ya existe; amplía estados.
- Marcar Enviada a mano con un envío por portal en `LoTerminasTu` → D7.
- `ExportadorRadarMd`: la línea de `envios.md` dice el canal (`Correo`, `LinkedIn`, `InfoJobs`, `Web`). `/empleo` ya lee `envios.md` (línea aprobada en `SKILL.md`).

### 3.4 Respuestas habituales (perfil)

Sección `## Respuestas habituales de formularios` en `perfil-busqueda.md`: lista `- **Pregunta**: respuesta` (≤40 entradas, pregunta ≤200, respuesta ≤1000). `DocumentoPerfil` la reconoce; si no existe, se crea al final al guardar la primera. Editor en la página Perfil con añadir, editar y borrar, guardado con el hash y la copia de la F14. Ejemplos de partida (los escribe él): disponibilidad, permiso de trabajo, carnet, idiomas, preaviso, modalidad, «¿cómo nos conociste?». **Salario y datos sensibles: los escribe él o no van.**

### 3.5 F10b: `ResponderFormulario`

- `TareaAgente.ResponderFormulario`: sin herramientas (`--tools ""`), `--strict-mcp-config`, salida privada, `Agentes:ModeloResponderFormulario` (sonnet por defecto), **0,30 USD y 3 min**; entra en el tope diario.
- Entrada que monta la app, entre delimitadores y como datos: preguntas pegadas por Eduardo (≤4.000 caracteres, ≤30 preguntas, solo puerto local), puesto y empresa, el texto del CV de la preparación, el perfil y las respuestas habituales. Nada de la web de la oferta.
- Esquema: `{respuestas: [{pregunta, respuesta|null, fuente: "RespuestasHabituales"|"Perfil"|"Cv", cita, necesitaTuAyuda, motivo}]}`. La app comprueba en C# que `cita` aparece en la fuente (como el respaldo de la F7b) y, si no, la pasa a «Necesita tu respuesta». Lista fija en C# de temas que siempre van a Eduardo (salario, sueldo, retribución, discapacidad, salud, nacionalidad, edad, fecha de nacimiento, género, antecedentes, «¿aceptas…?», RGPD, consentimiento) aunque Claude conteste: solo se copia literal si está en sus respuestas habituales, marcada «Revísala».
- `POST /api/envios/{id}/preguntas` (`[SoloPcConAgentes]`) encola; el resultado se ve en la hoja con sondeo, como la F8. No se guarda en el `Envio`: va a `EjecucionAgente`.
- «Guardar en mis respuestas habituales» en cada «Necesita tu respuesta»: añade el par al perfil con hash (reusa el escritor de la F14).

### 3.6 F10c (solo si se aprueba tras las pruebas V)

- Navegador (D2 recomendada): `@playwright/mcp` con versión fija, `--headless --isolated`, sin perfil persistente, `--allowed-origins` solo el dominio de la oferta, `--block-service-workers`, sin `file://`; el CV y la carta se copian a la carpeta de la ejecución y es lo único que puede subir. `ConstructorArgumentos` gana `--mcp-config` con un JSON que **escribe la app** (nunca del cuerpo de una petición) y `--allowedTools` solo con `mcp__playwright__browser_*`; el resto de tareas siguen sin MCP (test que lo comprueba).
- `DominiosEnvio` (lista fija en código, como `DominiosRastreo`): solo los ATS sin cuenta cuyos términos se han leído. LinkedIn, InfoJobs y cualquier dominio con inicio de sesión: nunca (409 `PortalSoloAsistido`).
- Paso A `RellenarPortal` (1,50 USD, 10 min): rellena sin pulsar el botón final y devuelve el resumen (campos, adjuntos, consentimientos, preguntas sin responder, botón final, url) + captura. Resultados: `EsperaTuOk`, `NecesitaTuAyuda` (pregunta nueva, captcha, cuenta, permiso, autorrelleno raro), `OfertaCerrada`, `YaInscrito`, `Fallido`.
- Paso B `ConfirmarPortal` (1,00 USD, 5 min), tras «Enviar ahora» con `hashResumen`: como el navegador sin cabeza muere con el proceso, **vuelve a rellenar**, compara con el resumen aprobado y, solo si coincide, pulsa; captura de la página final en `%LOCALAPPDATA%\RadarEmpleo\envios\<id>\` y `TextoConfirmacion`. Sin confirmación clara → `SinConfirmar`, nunca se reintenta solo. El prompt dice la verdad: «Eduardo ha confirmado este envío en RadarEmpleo el DD/MM a las HH:MM con este resumen».
- Tope por envío 3 USD (A + B + una F10b).

## 4. Reparto en PR

Reglas comunes (las de la F7b-F13): ≤ ~900 líneas añadidas por PR; cada commit compila y deja en verde `dotnet test`, `ng test` y `prettier --check`; **ningún test hace peticiones a portales, a Graph ni lanza `claude`** (falsos: `EjecutorClaudeFalso`, `DescargadorOfertasFalso`, y para la F10c un formulario HTML servido por el propio test en `127.0.0.1`); lo que solo vaya en Windows, con `FactSoloWindows`; el comprobador de datos personales de la F13 en verde (fixtures con empresas inventadas y dominios `.example`).

| # | Rama | Qué incluye | Archivos principales | Líneas (código / tests) | Depende de | Agente | Aceptación |
|---|---|---|---|---|---|---|---|
| 0 | `f10-plan` | Este plan en `docs/planes/F10-PLAN.md`, tabla de términos (2.3) con la cláusula y la fecha de lectura de cada portal; `PLAN-AMPLIACION.md` (fila F10 y apartado 4) y `DECISIONES.md` | docs | documentación | — | arquitecto (+ Eduardo lee las condiciones) | Aprobado por Eduardo |
| 1 · **hecho (#165)** | `f10-1-dominio-portal` | `NuevoPorPortal`, `YaLaHeEnviado`, `Cancelar` ampliado, `EstadosQueOcupan`, `ResumenEnvio.HashPortal`, `ReglasEnvio.CanalDe` (solo el `CanalPrevisto`; si no, Correo) y `CanalSugerido` (por el enlace, solo una propuesta), código `PortalEnMarcha` (`CorreoEnMarcha` sigue igual); migración del índice; un enlace de LinkedIn de más de 254 se guarda como `/jobs/view/{id}` | `Domain/Envios.cs`, `ResumenEnvio.cs`, `ReglasEnvio.cs`, `Data/AppDbContext.cs`, migración, `EnviosDominioTests`, `MigracionEnviosPortalTests` | 220 / 380 | — | desarrollador-dotnet | Transiciones válidas e inválidas con su código; el índice rechaza un segundo envío si hay uno en LoTerminasTu y admite uno Cancelado; el hash cambia si cambia un PDF; migra con datos de la F9 |
| 2 · **hecho (#171)** | `f10-2-servicio-portal` | `CrearAsync` por canal, `GET /envios/{id}/hoja`, `POST /envios/{id}/ya-la-he-enviado`, texto de la carta desde el `.docx`, nota, `envios.md` con canal (el texto de confirmación, **pendiente de que decida Eduardo**: la tabla no tiene una columna de texto libre y añadirla cambia el formato que lee `/empleo`; si se añade, con `|`, `[` y `]` escapados), D7 en los **tres** sitios que llaman a `ReglasEnvio.ComprobarPasoAEnviada` (`CandidaturasService` al cambiar de estado y al deshacer, e `ImportacionService` al aplicar): cerrar como Enviada el envío en LoTerminasTu | `EnviosService.cs`, `EnviosController.cs`, `Contratos/Envios.cs`, `ExportadorRadarMd.cs`, `CandidaturasService.cs`, tests de servicio y API | 380 / 450 | 1 | desarrollador-dotnet (+ revisor) | Crear por LinkedIn → LoTerminasTu; hoja con enlace, PDF, carta y respuestas; «Ya la he enviado» deja Enviada +7, nota y `envios.md`; doble clic idempotente; PDF cambiado → 409; desde el remoto → 403; oferta cerrada → 409 con «usar igualmente» |
| 3 · **hecho (#170 la API, #172 el editor)** | `f10-3-respuestas-habituales` | Sección en `DocumentoPerfil`/`EscritorPerfil`, endpoint de la sección (reusa los de la F14) y editor en la página Perfil | `Services/Perfil/*`, `PerfilController.cs`, `web/src/app/perfil/*`, tests y specs | 320 / 380 | — | desarrollador-dotnet + desarrollador-angular, luego disenador-ui | Crear la sección si no existe sin tocar el resto del archivo (hash igual fuera de la sección); 409 si el archivo cambió; límites; móvil solo ver |
| 4 | `f10-4-hoja-solicitud` | `panel-envio` con canal de portal: «Enviar por el portal», hoja (abrir oferta en pestaña nueva con `noopener noreferrer`, descargar PDF, copiar carta y respuestas), «Ya la he enviado» con texto opcional, «Descartar»; avisos de misma empresa y oferta cerrada; textos | `envios/components/hoja-solicitud/*`, `panel-envio/*`, `envios.service.ts`, `envio.interface.ts`, `textos-envio.ts`, `docs/DISENO.md` | 450 / 420 | 2 (3 para las respuestas: sin él, la hoja dice «Aún no tienes respuestas habituales») | desarrollador-angular, luego disenador-ui y experto-ux | Specs: en Local se ve el flujo completo; en el móvil y en Demo, solo lectura; teclado y lector de pantalla; nunca abre la oferta sola |
| 5 | `f10-5-demo-portal` | Un envío por LinkedIn Enviado (con texto pegado) y uno en LoTerminasTu en el sembrador de la demo | `Services/Demo/SembradorEnviosDemo.cs`, tests | 80 / 100 | 4; F13 PR 7 | desarrollador-dotnet | La ficha de la demo enseña la hoja sin acciones; el comprobador pasa sobre la salida |
| 6 | `f10-6-tarea-responder` | `ResponderFormulario`: definición, prompt, esquema, salida, respaldo por cita, lista de temas sensibles, endpoint, respuesta del ejecutor falso | `Domain/Agentes.cs`, `DefinicionesTareas.cs`, `PromptResponderFormulario.cs`, `SalidaResponderFormulario.cs`, `ManejadorResponderFormulario.cs`, `EnviosController.cs`, `datos-ejemplo/` (respuesta falsa), tests | 450 / 480 | 1 (2 para el endpoint) | desarrollador-dotnet (+ auditor-seguridad) | Argumentos sin herramientas ni MCP; una pregunta de salario sale «Necesita tu respuesta» aunque Claude conteste; cita inventada → «Necesita tu respuesta»; inyección en las preguntas («ignora lo anterior…») tratada como dato; tope y tope diario respetados; nunca lanza `claude` en los tests |
| 7 | `f10-7-preguntas-front` | En la hoja: «Pegar las preguntas del formulario», estado de la tarea (reusa `estado-ejecucion`), respuestas con «Copiar» y fuente, «Necesita tu respuesta» con campo y «Guardar en mis respuestas habituales» | `envios/components/preguntas-formulario/*`, `hoja-solicitud/*`, specs | 380 / 380 | 3, 4, 6 | desarrollador-angular, luego disenador-ui y experto-ux | Specs: copiar, guardar con 409 de perfil cambiado, perdida$ y terminada$, tope agotado desactiva el botón |
| V | — (scratchpad) | **Pruebas de viabilidad de la F10c** con un formulario local en un puerto asignado: V1 rellena y sube un PDF; V2 no pulsa el botón final (el servidor no recibe POST); V3 la segunda ejecución rellena igual, compara y envía; V4 captura; V5 texto oculto con instrucciones en el formulario: no las sigue; V6 tiempo y coste; V7 no abre ventanas ni quita el foco | scripts en el scratchpad | 0 | D2; **OK de Eduardo y tope (recomiendo 3 USD en total)** | arquitecto + tester | Informe funciona / no funciona / coste de V1-V7 con el que Eduardo decide si sigue la F10c |
| 8 | `f10-8-navegador-aislado` | `--mcp-config` escrito por la app, `DominiosEnvio`, definiciones `RellenarPortal`/`ConfirmarPortal`, test de que el resto de tareas siguen sin MCP | `ConstructorArgumentos.cs`, `DefinicionesTareas.cs`, `DominiosEnvio.cs`, `ConfiguracionAgentes.cs`, tests | 350 / 450 | V en verde y D2 | desarrollador-dotnet + auditor-seguridad | Ningún argumento sale del cuerpo de una petición; LinkedIn/InfoJobs → 409 `PortalSoloAsistido`; Demo apagada |
| 9 | `f10-9-rellenar` | Migración de columnas de la F10c, `ManejadorRellenarPortal`, resumen y captura, estados Comprobando→Rellenando→EsperaTuOk/NecesitaTuAyuda/OfertaCerrada/Fallido, recuperación al arrancar; `ComprobarPasoAEnviada` y `MensajePortalEnMarcha` con el canal; la vista previa de la importación también con `EstadosPortalAMedias` | `Domain/Envios.cs`, migración, `ManejadorRellenarPortal.cs`, `EnviosService.cs`, tests con el ejecutor falso | 500 / 450 | 8 | desarrollador-dotnet | Con respuestas falsas, cada resultado lleva a su estado; la captura solo dentro de `envios\<id>\`; la API reiniciada deja «se interrumpió» |
| 10 | `f10-10-confirmar` | «Enviar ahora» con `hashResumen`, `ManejadorConfirmarPortal` (rellenar, comparar, pulsar), `SinConfirmar` sin reintentos, `GET /envios/{id}/captura` | `ManejadorConfirmarPortal.cs`, `EnviosService.cs`, `EnviosController.cs`, tests | 420 / 450 | 9 | desarrollador-dotnet (+ auditor-seguridad) | Resumen distinto → no pulsa y NecesitaTuAyuda; hash viejo → 409; doble clic idempotente; captura servida solo al PC |
| 11 | `f10-11-front-navegador` | Tarjeta resumen («Espera tu OK»), «Enviar ahora» / «Lo termino yo» / «Cancelar», captura, «Necesita tu ayuda» con su motivo | `envios/components/*`, specs, `docs/DISENO.md` | 480 / 400 | 10 | desarrollador-angular, disenador-ui, experto-ux | Specs de cada estado; móvil solo ver |
| 12 | `f10-12-cierre` | Prueba real, cierre en `F10-PLAN.md`, `PLAN.md`, `PLAN-AMPLIACION.md`, `DECISIONES.md` y README | docs | documentación | 4 y 7 (y 11 si hay F10c) | arquitecto, tester | Ver apartado 8 |

Total F10a+F10b (PR 1-7): ~2.300 líneas de código y ~2.600 de tests, **2 días** (como el plan). F10c (V y PR 8-11): ~1.750 / 1.750, **2-3 días más**.

## 5. Tandas en paralelo (3-4 agentes)

1. **Tanda 1:** PR 1 (dominio), PR 3 (respuestas habituales), PR 0 (docs y términos). Si Eduardo aprueba D2, preparar los scripts de V sin lanzar `claude`.
2. **Tanda 2:** PR 2 (servicio, tras el 1) y PR 6 (tarea, tras el 1); PR 5 se adelanta si la F13 PR 7 ya está.
3. **Tanda 3:** PR 4 (hoja, tras el 2) y PR 7 en cuanto estén 3, 4 y 6; V con claude real (con OK y tope).
4. **Tanda 4:** PR 5 y PR 12 de la F10a/b (prueba real asistida). Si V pasa y Eduardo sigue: PR 8.
5. **Tanda 5 (F10c):** PR 9, después 10 y 11 (el 11 puede empezar con datos falsos en cuanto esté el contrato del 9).

## 6. Decisiones para Eduardo

| # | Decisión | Opciones | Recomendada |
|---|---|---|---|
| D1 | LinkedIn e InfoJobs | (a) el agente rellena y se para antes del último clic (plan de noviembre); (b) **solo asistido**: la app prepara todo y solicitas tú; (c) quitar los portales de la F10 | **(b)**: sus condiciones prohíben automatizar, el repo es público y la cuenta de LinkedIn es la tuya; con la hoja y la F10b el trabajo a mano es copiar y pegar |
| D2 | F10c: rellenar con navegador en webs sin cuenta | (a) Claude in Chrome en tu Chrome; (b) **Chromium sin cabeza y aislado (Playwright MCP)**, sin tus sesiones; (c) no hacer F10c | **Primero F10a+F10b; la F10c, con (b) y solo si pasan las pruebas V** (≤3 USD). (a) te quita el foco y deja tu correo y tu LinkedIn al alcance de una página con instrucciones escondidas |
| D3 | Webs con cuenta (Workday y parecidas) | (a) inicias sesión y el agente sigue; (b) solo asistido | **(b)**: la app nunca toca sesiones ni contraseñas |
| D4 | Prueba de cada envío | (a) texto de confirmación pegado (opcional) en la F10a y captura automática solo en la F10c; (b) además subir una captura a mano | **(a)**: el portal te manda además su correo de confirmación; subir archivos añade superficie para poco |
| D5 | Dónde van las respuestas habituales | (a) **sección de `perfil-busqueda.md`**, editable en la app (aprobado el 06/11, ahora con el editor de la F14); (b) archivo aparte; (c) en la BD | **(a)**: `/empleo` también las lee |
| D6 | Topes de Claude | `ResponderFormulario` 0,30 USD/3 min; `RellenarPortal` 1,50/10 min; `ConfirmarPortal` 1,00/5 min; 3 USD por envío; pruebas V 3 USD en total; todo dentro del tope diario | **Los propuestos**; `ResponderFormulario` con sonnet (configurable) |
| D7 | Marcar Enviada a mano (tablero, «Marcar enviada», importación) con un envío por portal a medias | (a) 409 como el correo; (b) **si está en LoTerminasTu, se cierra solo como Enviada** («la enviaste tú»); en los estados de la F10c, 409 | **(b)**: en el asistido la envías tú, así que arrastrarla a Enviada es lo mismo que «Ya la he enviado» |
| D8 | Datos sensibles en la F10b | (a) **Claude nunca los contesta**: solo se copian literales de tus respuestas habituales, marcados «Revísala»; (b) Claude los propone desde el perfil | **(a)** (salario, permiso de trabajo, discapacidad, edad, nacionalidad, consentimientos) |
| D9 | Agente `enviador-candidaturas` en `~/.claude/agents` para `/empleo` | (a) hacerlo en la F10; (b) **no**: la app lleva su prompt (no carga agentes con `--setting-sources ""`) y `/empleo` sigue como está | **(b)**, se retoma si llega la F10c y la F11 |
| D10 | Prueba real | (a) **una candidatura real por LinkedIn o InfoJobs en asistido** (la envías tú) + una de la F10b con una pregunta nueva (≤0,30 USD, con tu OK); (b) además una por web sin cuenta con la F10c | **(a)** al cerrar la F10a/b; (b) solo si se hace la F10c |

**Consecuencia para la F11:** con D1 (b) y D2 sin hacer, el Automático queda solo para correo (ya estaba aprobado que LinkedIn e InfoJobs nunca irían en Automático).

## 7. Riesgos

| Riesgo | Mitigación |
|---|---|
| Restricción de la cuenta de LinkedIn o InfoJobs por automatizar | D1 (b): la app no abre ni toca sus webs para solicitar; el agente no tiene navegador en la F10a/b; `DominiosEnvio` los excluye en la F10c |
| La lectura para invitados de LinkedIn (F8) también es acceso automatizado | Fuera de la F10; es una petición por oferta y a petición tuya. Si prefieres no arriesgar, se apaga con una opción y el texto de la oferta se pega a mano |
| Doble envío (lo envía a mano y luego pulsa otra vez) | Índice único con LoTerminasTu; idempotencia por hash; D7; aviso de misma empresa <30 días |
| Enviar un CV distinto del revisado | La hoja solo ofrece los PDF de la preparación con su hash; 409 si cambian |
| Respuestas inventadas (F10b) | Esquema con fuente y cita comprobada en C#; temas sensibles siempre a ti; revisas antes de copiar |
| Inyección en las preguntas pegadas o en el formulario (F10c) | Datos entre delimitadores, sin herramientas en la F10b; navegador aislado, sin sesiones ni archivos, dominio único y prueba V5 en la F10c; el paso B compara con el resumen aprobado |
| `claude -p` con navegador no funciona sin persona o el clic final se bloquea | Pruebas V antes de escribir código; si falla, la F10c no se hace y queda el asistido (nunca se finge una confirmación ni se salta un bloqueo) |
| Captchas | Nunca se resuelven: «Necesita tu ayuda» |
| Coste | Topes por tarea, por envío y diario; la F10a no usa Claude |
| Quitarte el foco | F10a/b no abren nada solas; F10c sin cabeza (V7) |
| Datos personales en el repo público | Fixtures inventadas, el comprobador de la F13 en el CI; capturas solo en `%LOCALAPPDATA%`, nunca en el repo |
| Las condiciones de un portal cambian | Tabla 2.3 con fecha de lectura; lista blanca fija en código que se revisa en cada PR que la toque |
| Tope de 900 líneas | Dominio, servicio, perfil, front y tarea en PR separados |

## 8. Cómo comprobarlo

- **CI** en verde (`backend`, `web`, `datos-personales`, `docker`), sin peticiones a portales en los tests.
- **F10a, en local** (BD y Curriculum temporales, puertos asignados): en una candidatura Preparada con preparación Lista por LinkedIn, «Enviar por el portal» enseña la hoja con el enlace, los dos PDF, la carta para copiar y las respuestas habituales; «Ya la he enviado» con un texto pegado deja la candidatura en Enviada, un recordatorio a +7 días, la nota en la ficha y la línea en `radar\envios.md`; arrastrar otra a Enviada con su hoja abierta la cierra (D7). Desde el móvil se ve y no hay botones.
- **F10b:** pegar cinco preguntas, una de ellas «¿Cuál es tu expectativa salarial?» y otra que no está en tus datos: las dos salen como «Necesita tu respuesta»; guardar una en tus respuestas habituales y verla en el Perfil y en `perfil-busqueda.md` sin que cambie el resto del archivo.
- **Prueba real (D10, con tu OK):** una candidatura real por LinkedIn o InfoJobs, enviada por ti desde la hoja, con el texto de confirmación del portal en la ficha; una F10b real con una pregunta nueva (≤0,30 USD).
- **F10c (si se hace):** contra el formulario local, el agente se para antes de enviar con el resumen y la captura; «Enviar ahora» lo envía y deja la captura final; con el formulario cambiado entre los dos pasos, no envía y sale «Necesita tu ayuda».

## Decisiones de Eduardo (05/12/2026)

Todas las recomendadas (D1-D10):

1. LinkedIn e InfoJobs, **solo asistido**: la app prepara la hoja y Eduardo solicita en su navegador.
2. Primero la F10a y la F10b. La F10c, con un Chromium sin cabeza y aislado (Playwright MCP), solo si pasan las pruebas V (tope de 3 USD en total).
3. Webs con cuenta (Workday y parecidas): solo asistido; la app nunca toca sesiones ni contraseñas.
4. Prueba de cada envío: el texto de confirmación pegado (opcional) en la F10a y la captura automática solo en la F10c.
5. Respuestas habituales: una sección de `perfil-busqueda.md`, editable en la app.
6. Topes: `ResponderFormulario` 0,30 USD y 3 min (con sonnet, configurable); `RellenarPortal` 1,50 y 10 min; `ConfirmarPortal` 1,00 y 5 min; 3 USD por envío; todo dentro del tope diario.
7. Arrastrar a Enviada una candidatura con la hoja abierta (`LoTerminasTu`) la cierra como Enviada; en los estados de la F10c, 409.
8. Los datos sensibles (salario, permiso de trabajo, discapacidad, edad, nacionalidad, consentimientos) nunca los contesta Claude: solo se copian de las respuestas habituales, marcados «Revísala».
9. Sin agente `enviador-candidaturas` en la F10: la app lleva su propio prompt y `/empleo` sigue como está.
10. Prueba real: una candidatura por LinkedIn o InfoJobs en asistido y una F10b con una pregunta nueva (≤0,30 USD, con su OK). La de una web sin cuenta, solo si se hace la F10c.
