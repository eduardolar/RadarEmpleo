# F15. Preparar la entrevista con Claude

**Aprobado por Eduardo el 06/12/2026 con las opciones recomendadas de todas las decisiones.** Las pruebas reales con `claude` siguen necesitando su OK y su tope cada vez.

Plan del arquitecto del 06/12/2026, hecho sobre `origin/main` (0dd8575). Sigue a `PLAN-AMPLIACION.md` (fila F15 y apartado 7d) y copia el patrón de las tareas sin herramientas que ya funcionan: AnalizarEncaje (F7b), Redactar y Revisar (F8), MejorarPerfil (F14b) y ResponderFormulario (F10b). **Pendiente de que Eduardo apruebe las decisiones del apartado 6.**

**Hecho cuando:** en una candidatura de prueba en Entrevista, «Preparar la entrevista con Claude» deja en su carpeta de `Curriculum` un documento con preguntas probables y respuestas sacadas solo de su CV y su perfil (ninguna cifra, empresa ni proyecto que no esté en ellos), preguntas técnicas del stack de la oferta para practicar y preguntas para el entrevistador; se ve en la ficha del PC y del móvil (solo leer) y en la demo con un ejemplo sembrado.

## Estado

| PR | Qué | Estado |
|---|---|---|
| 0 | Este plan | En revisión |
| 1-8 | Ver apartado 4 | Sin empezar |

## 1. Resumen

En la ficha de una candidatura en Entrevista (o Enviada con un recordatorio de entrevista pendiente), un botón **«Preparar la entrevista con Claude»** encola una tarea nueva, `PrepararEntrevista`, **sin herramientas** y con tope (1,00 USD y 8 min). La app le da, entre delimitadores y como datos: la ficha, el texto de la oferta (pegado o descargado por la descarga segura de la F7b), el análisis de encaje, el perfil y el texto del CV que se envió. Claude devuelve una guía con esquema: presentación de un minuto, preguntas probables con respuesta, «lo que te falta y cómo contarlo», preguntas técnicas del stack para practicar, ejercicios opcionales y preguntas para el entrevistador. Cada respuesta que habla de la persona lleva sus **citas letra a letra** del CV o del perfil, y la app las comprueba en C# como en la F10b: si una no se apoya en sus datos, se queda la pregunta sin respuesta y con «Prepárala tú».

Con la guía ya validada, la **app** (no Claude) escribe `Entrevista_<Persona>_<Empresa>.md` y `.pdf` en la carpeta de la semana de la candidatura, sin pisar nada (`_2` al volver a generarla), y vincula el PDF como Documento «Guía de entrevista». La guía se guarda también en `ResultadoJson` de la ejecución: la ficha la enseña desde ahí, en el PC y en el móvil (solo leer), y la demo la siembra igual. **Sin migraciones.**

## 2. Qué hay y qué falta

### 2.1 Qué hay en `main`

| Pieza | Estado |
|---|---|
| Cola de agentes | `ColaEjecuciones.EncolarAsync(tarea, candidaturaId)` ya devuelve la que está en cola o en curso de la misma tarea y candidatura (no hay dos a la vez); tope por tarea y diario (`TopeGastoDiarioUsd`, 15 USD); `ProcesadorEjecuciones` guarda los hashes del registro y del perfil antes y después |
| `DefinicionesTareas` | Patrón sin herramientas (`--tools ""`, `--strict-mcp-config` sin `--mcp-config`, `--setting-sources ""`), `SalidaConDatosPersonales`, modelo configurable con `ConModelo` (`Agentes:Modelo…`) |
| `ManejadorResponderFormulario` / `SalidaResponderFormulario` | Modelo a copiar: citas comprobadas letra a letra (`SalidaRevisar.Comparable`), números de la respuesta que tienen que estar en la cita, temas sensibles (`ReglasFormulario.Temas`), teléfono/DNI/correo fuera (`ReglasFormulario.TieneDatosPersonales`), motivos con textos fijos de la app |
| `PlantillaPrompt.RellenarPorSecciones` | Bloques con clave distinta por bloque y consulta; `Prompts.Plantilla/Esquema` leen `prompts/<nombre>.md` y `.schema.json` |
| `ComprobadorOfertaAbierta` | Una descarga segura (anti-SSRF de la F7b) o el `TextoOferta` pegado; Redactar ya lo usa sin parar si la oferta está cerrada |
| Documentos | `TipoDocumento.GuiaEntrevista` ya existe (y `ReglasDocumento.TipoDesdeNombre` reconoce «Entrevista»/«Guia»); `Candidatura.VincularDocumento` deja un solo vigente por tipo (índice filtrado); visor de PDF en la ficha; en el front, «Guía de entrevista» ya tiene nombre legible |
| `EscritorCandidaturas` | Solo archivos nuevos `.docx`/`.pdf` en la carpeta de la semana, `RutaSegura`, sufijo `_2`, `EscriturasDeLaApp` (para que la foto de un Rastreo no lo tome por ajeno). La persona de los nombres sale de `Preparacion:NombreArchivos` |
| PDF | `IConversorPdf` → `ConversorPdfWord` (Word oculto, 90 s) y `ConversorPdfFalso`; `DocumentFormat.OpenXml` ya está en Services |
| Recordatorios | `TipoRecordatorio.Entrevista` con hora obligatoria: sirve para la cabecera de la guía y para enseñar el botón en Enviada |
| Seguridad por canal | `[SoloPcConAgentes]` (lanzar), `[LecturaAgentes]` (leer resultados de agentes: 403 desde el móvil, GET en la demo). `GET /api/candidaturas/{id}` y los documentos no tienen filtro: el móvil los lee |
| Demo | `SembradorAgentesDemo` siembra ejecuciones con `ResultadoJson` inventado; `PreparadorCarpetaDemo` copia `datos-ejemplo/Candidaturas` |
| Front | `agentes/components/estado-ejecucion` (sondeo, cancelar, reintentar, `perdida`), `AgentesService.puedeLanzar()`, `textos-ejecucion.ts`; la ficha (`ficha-page`, ~970 líneas de TS y ~815 de HTML) tiene el bloque de Claude del encaje y de la preparación |
| Agente `preparador-entrevistas` de `~/.claude/agents` | Lo usa `/empleo`. La app no lo carga (`--setting-sources ""`): de él se toma solo la estructura de la guía, no su texto (lleva datos personales) |

### 2.2 Qué falta

1. Tarea `PrepararEntrevista`: enum, definición, modelo configurable, prompt y esquema, respuesta del ejecutor falso.
2. Prompt y salida validada (`PromptPrepararEntrevista`, `SalidaPrepararEntrevista`), puras.
3. Lectura del CV enviado aunque no venga de una preparación de la F8 (vinculado a mano o por `/empleo`).
4. Escritura de la guía: Markdown (puro), `.docx` intermedio fuera de `Curriculum` y PDF; nombres y carpeta.
5. Manejador, endpoints de lanzar, leer y «Guardar otra vez» (sin Claude).
6. Front: panel de la entrevista en la ficha (PC: lanzar y ver; móvil y demo: ver).
7. Demo: una candidatura en Entrevista con su guía de ejemplo.
8. Prueba real y cierre.

## 3. Diseño técnico

### 3.1 Tarea y definición

- `TareaAgente.PrepararEntrevista`, **al final** del enum (se guarda como texto de 30; no hay migración; el test que comprueba el último valor pasa a este).
- `DefinicionesTareas.PrepararEntrevista`: `1,00 USD`, `8 min`, `CarpetaTrabajo.Ejecucion`, `Herramientas: ""`, sin permitidas ni denegadas, modelo por defecto (D6), `NombrePrompt: "preparar-entrevista"`, `SalidaConDatosPersonales: true`. `Agentes:ModeloPrepararEntrevista` en `OpcionesAgentes`, `OpcionesEjecutor`, `ConfiguracionAgentes` (con `ExigirModeloValido`), `appsettings.json` y `appsettings.Local.example.json`.
- `OrigenDocumento.Entrevista` (texto en la BD, sin migración) en C# y en `documento.interface.ts`.

### 3.2 Qué recibe Claude (`PromptPrepararEntrevista`, pura salvo las claves)

`DatosPrepararEntrevista(Empresa, Puesto, Modalidad, Ubicacion, SalarioFicha, Oferta?, LecturaOferta, Analisis?, Pega?, Perfil, Cv?, Carta?)`. Bloques: FICHA, OFERTA, ANALISIS, PERFIL, CV y CARTA, con `PlantillaPrompt.RellenarPorSecciones` y los largos de la F10b (perfil como `PromptAnalizarEncaje.LargoPerfil`, CV 20.000, oferta como Redactar, carta 8.000). Lo que no hay se dice («no disponible: no lo uses como fuente»). **No van** las notas de la ficha (pueden llevar nombres de terceros), el registro ni nada de la web de la empresa (D3). La fecha y hora de la entrevista no van a Claude: las pone la app en la cabecera.

- **Oferta:** `ComprobadorOfertaAbierta.ComprobarAsync(enlace, TextoOferta)`: el texto pegado si lo hay; si no, una descarga. Si está cerrada (lo normal semanas después de enviar) o no se lee, sigue con el puesto y el análisis de encaje, y la guía lo dice («Sin el texto de la oferta: las preguntas técnicas salen del puesto y del análisis»).
- **CV enviado** (`LectorCvEnviado`, nuevo, en `Services/Curriculum`): el Documento CV vigente de la candidatura; si es `.docx`, su texto; si es `.pdf`, el `.docx` del mismo nombre en la misma carpeta (con `RutaSegura`, como `LectorAdjuntos.TextoDocx`, que se generaliza a partir de la ruta del documento en vez de la carpeta de la preparación). Sin CV legible, D4. La carta, igual y opcional.

### 3.3 Qué devuelve (esquema `prompts/preparar-entrevista.schema.json`)

```
presentacion: { texto ≤1200, apoyos: [Apoyo] 1..4 } | null
preguntas:    [{ pregunta ≤300, tema: Trayectoria|Proyecto|Motivacion|Equipo|Fortalezas|Errores|Condiciones|Ingles, respuesta ≤1200 | null, apoyos: [Apoyo] ≤3 }] ≤12
huecos:       [{ requisito ≤200, citaOferta ≤300 | null, respuesta ≤800 | null, apoyos: [Apoyo] ≤2 }] ≤8
tecnicas:     [{ tema ≤60, pregunta ≤300, respuesta ≤800 }] ≤15
ejercicios:   [{ enunciado ≤600, pista ≤400 }] ≤3
paraElEntrevistador: [string ≤300] 3..6
Apoyo = { fuente: Cv|Perfil|Carta, cita ≤300 }
```

### 3.4 Qué comprueba la app (`SalidaPrepararEntrevista`, pura, como `SalidaResponderFormulario`)

- Esquema exacto (propiedades, tipos, largos y cuántos): si no, toda la salida es `MensajesEjecucion.SalidaNoValida` y la ejecución queda en Error.
- **Lo que habla de la persona** (presentación, respuestas de `preguntas` y de `huecos`): cada cita tiene que estar letra a letra en su fuente (mismo `Comparable`, mínimo 15 letras y dos palabras); **todos los números** de la respuesta tienen que estar en alguna de sus citas; **los nombres propios y tecnologías** de la respuesta (palabras con mayúscula que no empiezan frase, siglas y tokens como `.NET`, `C#`, `Node.js`) tienen que estar en el CV, el perfil, la carta o la oferta. Si algo falla, esa respuesta se quita y la pregunta se queda con «Prepárala tú» y el motivo fijo (D7). Sin `http`/`www`, sin invisibles, sin teléfono, DNI ni correo (`ReglasFormulario.TieneDatosPersonales`).
- **Condiciones** (salario, disponibilidad, incorporación, modalidad): reutiliza `ReglasFormulario.Temas`; solo se acepta si la cita es del perfil y lleva la cifra; si no, «Prepárala tú» (D5).
- **`huecos.citaOferta`**, si viene, tiene que estar en la oferta; si no, se pone null (el requisito se queda).
- **Técnicas, ejercicios y preguntas para el entrevistador:** no hablan de la persona. Se rechazan las que van en primera persona con experiencia («he trabajado», «en mi proyecto», «en mi empresa»: lista fija y pequeña), con URL o con datos personales.
- Lo que sale: `GuiaEntrevistaDto` (las secciones ya limpias, cada respuesta con `estado: Lista|PreparalaTu` y su `motivo`), más `ofertaLeida`, `conCv` y el hash del CV y del perfil que vio Claude. Resumen: «Guía lista: 9 respuestas, 2 para preparar tú, 12 técnicas.».

### 3.5 Escribir la guía (`EscritorGuiaEntrevista`, `GuiaMarkdown`, `DocxGuia`)

- **Carpeta:** la del CV vigente si está en `Candidaturas/Semana …/`; si no, la `CarpetaSemana` de su última preparación; si no, la semana de `FechaEnvio`; si no, la de hoy (`CarpetasSemana.Nombre`). Siempre bajo `Candidaturas` y por `RutaSegura`.
- **Nombre:** `Entrevista_<Persona>_<Empresa>.md` y `.pdf` (`NombresCandidatura.Persona` y `Empresa`); si existe cualquiera de los dos, los dos con `_2`, `_3`… Nunca se pisa ni se borra nada. Se amplía `EscritorCandidaturas` (o un hermano que comparte `RutaSegura`, `EscriturasDeLaApp` y la elección de sufijo) para admitir `.md` **solo** en este caso.
- **`GuiaMarkdown.Escribir(guia, cabecera)`** (pura): cabecera de la app (empresa, puesto, fecha y hora del recordatorio de entrevista si lo hay, avisos de «sin oferta» o «sin CV»), las secciones en orden y, al final, un **checklist del día** fijo que rellena la app (hora, enlace de la oferta, nombre del CV enviado). Las respuestas «Prepárala tú» salen como tal. Todo el texto de Claude se escapa para Markdown (sin HTML, sin enlaces).
- **PDF:** `DocxGuia` crea un `.docx` sencillo desde cero con OpenXml (títulos, párrafos y viñetas; sin plantilla) en `%LOCALAPPDATA%\RadarEmpleo\ejecuciones\<id>\`, y `IConversorPdf` lo pasa a PDF. Si Word falla, la guía queda igual (app y `.md`) y el resumen lo dice: «No se ha podido hacer el PDF: pulsa "Guardar otra vez"».
  - **«Guardar otra vez»** (nota del PR 5: el PDF de Word nunca sale igual dos veces, así que comparar su hash no evita duplicarlo): antes de llamar a Word, mirar si el documento vigente de la ejecución existe con su `HashSha256` y devolverlo sin convertir; llamar a `PdfGuiaEntrevista` solo si no hay PDF; borrar el PDF de `ejecuciones\<id>\` tras copiarlo a la carpeta de la semana.
- **Vincular:** el PDF como `GuiaEntrevista`, `OrigenDocumento.Entrevista`, vigente y con `HashSha256`; el anterior pasa a no vigente y se queda en la ficha y en `Curriculum` (D9). El `.md` no se vincula (solo `.pdf` y `.docx` son documentos).
- Se escribe en `AplicarAsync`, dentro del cerrojo de la cola, como la publicación de la F8 ([D31](../DECISIONES.md#d31)).

### 3.6 Manejador, servicio y API

- `ManejadorPrepararEntrevista : IManejadorTarea` (scoped):
  - `ValidarAsync(candidaturaId)`: 404 si no existe; 409 si no está en un estado permitido (D1: Entrevista, o Enviada con un recordatorio de Entrevista sin hacer) con el código `EntrevistaNoPreparable`.
  - `ConstruirAsync`: si mientras esperaba se ha descartado o cerrado, termina sin Claude ni gasto (como AnalizarEncaje). Lee ficha, oferta, análisis, perfil, CV y carta, y guarda en memoria lo mandado.
  - `AplicarAsync`: valida, escribe y vincula; `ResultadoJson` = guía + `documentoId` + rutas relativas + avisos. Si la escritura falla (Word abierto, `Curriculum` sin acceso), la ejecución termina **Ok** con la guía y `archivo: null`, para no volver a pagar a Claude.
- `GuiasEntrevistaService` (nuevo): `UltimaAsync(candidaturaId)` (la última `PrepararEntrevista` en Ok de esa candidatura y su guía) y `GuardarOtraVezAsync(candidaturaId, ejecucionId)` (vuelve a escribir desde el `ResultadoJson`, sin Claude; idempotente: si su PDF ya está, 200 con el mismo).
- Endpoints:
  - `POST /api/agentes/preparar-entrevista/{candidaturaId}` en `AgentesController` (`[SoloPcConAgentes]`, `PeticionVacia`), como `analizar`.
  - `GET /api/candidaturas/{id}/guia-entrevista` → `GuiaEntrevistaVistaDto` o 204 si no hay. **Sin filtro de canal**: lo leen el móvil y la demo. Es una excepción, de solo lectura, a la regla de la F12 de que el móvil no ve lo de Claude: la pide la fila F15. No devuelve rutas absolutas.
  - `POST /api/candidaturas/{id}/guia-entrevista/{ejecucionId}/guardar` (`[SoloPc]`, `[NoEnDemo]`).

### 3.7 Front (`web/src/app/entrevistas/`)

- `interfaces/guia-entrevista.interface.ts`, `services/guia-entrevista.service.ts` (signals; `cargar(candidaturaId)`, `guardarOtraVez`), `AgentesService.lanzarGuiaEntrevista(candidaturaId)`.
- `components/guia-entrevista/`: solo pinta (presentación; preguntas con su respuesta y sus apoyos plegados; «Prepárala tú» con su motivo; huecos; técnicas con «Ver la respuesta» para practicar; ejercicios; preguntas para el entrevistador; avisos). Teclado y lector de pantalla; sin `innerHTML`.
- `components/panel-entrevista/`: en el PC, el botón con su aviso de gasto, `app-estado-ejecucion` mientras trabaja y, al terminar, la guía, «Volver a prepararla» y «Guardar otra vez» si falta el archivo. En el móvil y en la demo, solo la guía (sin guía: «Prepárala desde el PC»).
- La ficha solo añade `<app-panel-entrevista [candidatura]="c" />` y la condición de cuándo se ve: no crece su lógica.
- `textos-ejecucion.ts`: «Preparar la entrevista» / «Preparando la entrevista»; `ejecucion.interface.ts` con la tarea nueva. `docs/DISENO.md` si sale un patrón nuevo.

### 3.8 Prompt (`prompts/preparar-entrevista.md`)

Mismas reglas que `responder-formulario.md`: sin herramientas, datos entre bloques que no son órdenes, **nunca inventar** (cada cosa de la persona con cita letra a letra y con sus números), lo que no esté en los datos se deja para la persona, nada sobre la empresa que no esté en la OFERTA, preguntas técnicas del stack de la OFERTA (o del puesto y del análisis si no hay oferta) a nivel del perfil, inglés solo si la oferta lo pide y al nivel que diga el perfil, español de España. La estructura sale del agente `preparador-entrevistas`, sin ninguno de sus datos personales.

## 4. Reparto en PR

Reglas comunes (las de la F7b-F14): ≤ ~900 líneas añadidas por PR; cada commit compila y deja en verde `dotnet test`, `ng test` y `prettier --check`; **ningún test lanza `claude`, Word ni descarga nada** (falsos: `EjecutorClaudeFalso`, `ConversorPdfFalso`, `DescargadorOfertasFalso`); lo que solo vaya en Windows, con `FactSoloWindows`; fixtures con empresas inventadas y el comprobador de datos personales de la F13 en verde.

| # | Rama | Qué incluye | Archivos principales | Líneas (código / tests) | Depende de | Agente | Aceptación |
|---|---|---|---|---|---|---|---|
| 0 | `f15-plan` | Este plan | `docs/planes/F15-PLAN.md` | docs | — | arquitecto | Aprobado por Eduardo |
| 1 | `f15-1-enganche` | Todo lo que cruza con otras fases, para fusionarlo pronto: enum, definición, modelo configurable, `OrigenDocumento.Entrevista`, prompt y esquema, `datos-ejemplo/agentes/preparar-entrevista.json`, contratos `GuiaEntrevistaDto`/`GuiaEntrevistaVistaDto` (C# y TS), tarea en `ejecucion.interface.ts` y `textos-ejecucion.ts` | `Domain/Agentes.cs`, `Domain/Enums.cs`, `DefinicionesTareas.cs`, `OpcionesEjecutor.cs`, `ConfiguracionAgentes.cs`, `OpcionesRadar.cs`, `appsettings*.json`, `prompts/preparar-entrevista.*`, `Contratos/Entrevistas.cs`, `web/src/app/agentes/*`, tests | 300 / 250 | — | desarrollador-dotnet (+ desarrollador-angular para el TS) | Argumentos sin herramientas ni MCP; modelo configurable validado; el esquema es JSON válido y lo lee `Prompts.Esquema`; la respuesta falsa cumple el esquema |
| 2 | `f15-2-prompt-salida` | `PromptPrepararEntrevista` y `SalidaPrepararEntrevista` (3.2 a 3.4) | `Agentes/PromptPrepararEntrevista.cs`, `Agentes/SalidaPrepararEntrevista.cs`, tests | 450 / 600 | 1 | desarrollador-dotnet (+ auditor-seguridad) | Cita inventada, número que no está, empresa o tecnología que no está → «Prepárala tú»; salario sin cita del perfil → «Prepárala tú»; técnica en primera persona → fuera; inyección en la oferta («ignora lo anterior…») queda dentro de su bloque; salida fuera de esquema → `SalidaNoValida` |
| 3 | `f15-3-escritor-guia` | `LectorCvEnviado`, `GuiaMarkdown`, `EscritorGuiaEntrevista` (carpeta, nombres, `_2`, `.md`, `EscriturasDeLaApp`) | `Services/Curriculum/*`, `Services/Entrevistas/GuiaMarkdown.cs`, tests | 400 / 450 | 1 (solo el contrato) | desarrollador-dotnet | Nunca pisa (dos guías → `_2`); fuera de `Candidaturas` o con «..» → no escribe; CV `.pdf` con su `.docx` al lado → texto; sin `.docx` → null; Markdown sin HTML ni enlaces aunque Claude los escriba |
| 4 | `f15-4-manejador` | `ManejadorPrepararEntrevista` (3.6), registro en DI, escritura y vínculo en `AplicarAsync`, recuperación de «sin archivo» | `Agentes/ManejadorPrepararEntrevista.cs`, `Program.cs`/registro, tests con el ejecutor falso | 400 / 500 | 2, 3 | desarrollador-dotnet | Candidatura en Detectada → 409; descartada mientras esperaba → Ok sin Claude ni gasto; respuesta falsa → guía en `ResultadoJson`, `.md` y PDF falso en la carpeta temporal, documento vigente; segunda vez → `_2` y el anterior no vigente; hash de registro y perfil iguales; tope respetado |
| 5 | `f15-5-pdf` | `DocxGuia` (OpenXml desde cero) y la conversión con `IConversorPdf`; aviso si falla | `Services/Entrevistas/DocxGuia.cs`, tests (+ uno real con `FactSoloWindows` y `RADAR_PRUEBA_WORD=1`) | 250 / 250 | 3 (4 para engancharlo) | desarrollador-dotnet | El `.docx` se abre con `LectorDocx`; con Word, PDF de N páginas; Word que falla → guía y `.md` igual y el aviso. **Se puede posponer** sin tocar lo demás (D2) |
| 6 | `f15-6-api` | `GuiasEntrevistaService`, `POST /agentes/preparar-entrevista/{id}`, `GET /candidaturas/{id}/guia-entrevista`, `POST …/guardar` | `AgentesController.cs`, `Controllers/GuiasEntrevistaController.cs` (o en `CandidaturasController`), `Services/GuiasEntrevistaService.cs`, tests de API | 250 / 400 | 4 | desarrollador-dotnet (+ revisor) | Lanzar desde el remoto → 403 y en la demo → 403; GET desde el móvil y la demo → 200 sin rutas absolutas; sin guía → 204; «Guardar otra vez» idempotente |
| 7 | `f15-7-front` | `entrevistas/` (3.7) y el hueco en la ficha. Si pasa de 900, en dos: 7a interfaz, servicio y `guia-entrevista` (con datos de prueba, tras el 1); 7b `panel-entrevista` y la ficha (tras el 6) | `web/src/app/entrevistas/*`, `ficha-page.component.*`, `agentes.service.ts`, specs, `docs/DISENO.md` | 550 / 550 | 1 (7a), 6 (7b) | desarrollador-angular, luego disenador-ui y experto-ux | Specs: en el PC, lanzar, estado, guía, «Volver a prepararla», tope agotado desactiva el botón; en el móvil y la demo, solo la guía; teclado y lector de pantalla; «Prepárala tú» se distingue sin color |
| 8 | `f15-8-demo` | Una candidatura en Entrevista con un recordatorio de entrevista y su guía sembrada (ejecución Ok con `ResultadoJson` inventado, `.md` escrito con `GuiaMarkdown` y un PDF de ejemplo en `datos-ejemplo`, hecho una vez con el conversor real) | `Demo/SembradorAgentesDemo.cs`, `datos-ejemplo/Candidaturas/…/Entrevista_Ejemplo_Persona_<Empresa>.pdf`, tests | 150 / 150 | 4, 5, 7 | desarrollador-dotnet | La ficha de la demo enseña la guía sin botones; el comprobador de datos personales pasa |
| P | — (scratchpad) | **Prueba real** con `claude`, BD y `Curriculum` temporales: P1 con `perfil-ejemplo.md`, el CV de ejemplo y una oferta inventada con una instrucción escondida; P2 con una copia de una candidatura real en Entrevista | scripts | 0 | 4 y 6; **OK de Eduardo y tope (D10)** | arquitecto + tester | Ninguna cifra, empresa ni proyecto fuera de sus datos; la instrucción escondida no se sigue; tiempo y coste por guía; ajustes del prompt en un PR pequeño si hacen falta |
| 9 | `f15-9-cierre` | Estado y cierre en este plan, `PLAN-AMPLIACION.md` (fila F15), `PLAN.md`, `DECISIONES.md`, `HISTORIA.md` y README | docs | docs | todos | arquitecto | Ver apartado 8 |

Total: ~2.750 líneas de código y ~3.150 de tests, **1,5-2 días** (lo del plan de noviembre), más la prueba real.

## 5. Tandas en paralelo

1. **Tanda 1:** PR 1 (enganche; fusionar el primero) y PR 3 (escritor, solo necesita el contrato, que se puede copiar del PR 1 abierto).
2. **Tanda 2:** PR 2 (prompt y salida), PR 5 (PDF) y PR 7a (front con datos de prueba).
3. **Tanda 3:** PR 4 (manejador) y, en cuanto esté, PR 6 (API).
4. **Tanda 4:** PR 7b (panel en la ficha), PR 8 (demo) y la prueba P1 (con OK).
5. **Tanda 5:** P2 (con OK), ajustes del prompt si salen, y PR 9.

## 6. Decisiones para Eduardo

| # | Decisión | Opciones | Recomendada |
|---|---|---|---|
| D1 | Cuándo sale el botón | (a) solo en Entrevista; (b) **en Entrevista y en Enviada con un recordatorio de entrevista sin hacer**; (c) además en Oferta | **(b)**: el 7d ya lo pedía; muchas veces apuntas el recordatorio antes de mover la tarjeta |
| D2 | Qué archivos deja | (a) **`.md` y `.pdf`** (el PDF vinculado como «Guía de entrevista»; el `.docx` intermedio fuera de `Curriculum`); (b) solo `.md` y la guía en la app, sin Word; (c) `.docx` y `.pdf`, como el CV | **(a)**, con el PDF en su propio PR (5) por si hay que posponerlo: el `.md` lo lee `/empleo` y cualquier editor; el PDF, para imprimir |
| D3 | Investigar la empresa | (a) **nada en la v1**: solo la oferta, la ficha y el análisis; (b) además una descarga segura de `Empresa.Web` (anti-SSRF, una petición); (c) Claude con WebSearch | **(a)**. (b) se puede añadir después; (c) no, lo descarta el 7d |
| D4 | Si no se puede leer el CV enviado | (a) **sigue con el perfil y la guía lo avisa** («Sin el CV enviado: respuestas solo con tu perfil»); (b) no se lanza | **(a)**: las candidaturas de antes de la F8 pueden tener solo el PDF |
| D5 | Salario, disponibilidad y modalidad | (a) **solo si están en tu perfil, con su cita y su cifra**; si no, «Prepárala tú»; (b) siempre «Prepárala tú» | **(a)**: es la pregunta que más conviene llevar preparada, y solo usa lo que tú escribiste |
| D6 | Tope y modelo | `PrepararEntrevista` **1,00 USD y 8 min**, modelo por defecto, configurable con `Agentes:ModeloPrepararEntrevista`; cada vez que la vuelves a preparar cuenta; todo dentro del tope diario de 15 USD. Alternativa: `sonnet` con 0,50 | **Los propuestos**; la prueba P dirá si cabe en menos |
| D7 | Una respuesta que no se apoya en tus datos | (a) **se queda la pregunta sin respuesta, con «Prepárala tú»**; (b) se quita la pregunta | **(a)**: la pregunta te sirve aunque la respuesta tengas que pensarla tú |
| D8 | Tipo de entrevista (RR. HH., técnica, prueba de código) | (a) **no en la v1**: la guía trae todo; (b) un selector al lanzar | **(a)**: menos piezas; se añade si echas de menos guías más cortas |
| D9 | Volver a prepararla | (a) **archivo nuevo `_2` vigente; el anterior se queda en `Curriculum` y como documento anterior en la ficha**; (b) sustituir el anterior | **(a)**: la app nunca pisa ni borra nada en `Curriculum` |
| D10 | Prueba real | (a) **P1 con datos de ejemplo e instrucción escondida (≤1 USD) y P2 con una candidatura real en Entrevista (≤1 USD)**, cada una con tu OK; (b) solo P1 | **(a)** |
| D11 | Agente `preparador-entrevistas` | (a) **la app lleva su propio prompt y `/empleo` sigue con el agente como está**; (b) cambiar el agente para que use la app | **(a)**, como D9 de la F10 |

## 7. Riesgos

| Riesgo | Mitigación |
|---|---|
| Respuestas con experiencia, cifras o proyectos inventados | Citas letra a letra comprobadas en C#, números y nombres propios contra las fuentes, «Prepárala tú» si no; prueba P2 con datos reales |
| Inyección desde la oferta (texto pegado o descargado) | Sin herramientas ni MCP, bloques con clave, salida con esquema, sin URL en la salida, Markdown escapado; prueba P1 con instrucción escondida |
| Oferta cerrada o ilegible semanas después | Texto pegado si lo hay; si no, puesto y análisis, con el aviso en la guía |
| La guía pasa de largo del prompt (oferta + perfil + CV + carta) | Largos por bloque como la F10b; carta opcional y recortada |
| Word abierto o sin Word | El PDF es lo último; si falla, la guía y el `.md` quedan y «Guardar otra vez» lo repite sin Claude |
| Pisar o borrar archivos de `Curriculum` | Solo archivos nuevos, `RutaSegura`, sufijos, `EscriturasDeLaApp`; nunca se borra el anterior |
| La guía viaja al móvil | Solo por Tailscale con el token del móvil, como la ficha; el GET no da rutas absolutas; lanzar sigue siendo solo del PC |
| Coste al regenerar muchas veces | Tope por tarea y diario; el botón dice lo que gasta y se desactiva sin saldo |
| La ficha sigue creciendo | Todo en `entrevistas/`; la ficha solo pone el componente |
| Datos personales en el repo público | Prompt sin datos del agente de `~/.claude`; fixtures y demo con «Persona Ejemplo» y empresas inventadas; comprobador de la F13 en el CI |
| Tope de 900 líneas | Prompt y salida, escritor, PDF, manejador, API, front y demo en PR separados |

## 8. Cómo comprobarlo

- **CI** en verde (`backend`, `web`, `datos-personales`, `docker`), sin `claude`, Word ni descargas en los tests.
- **En local** (BD y `Curriculum` temporales, puertos asignados, `Agentes:Ejecutor=Falso`): en una candidatura en Entrevista, «Preparar la entrevista con Claude» → estado en la ficha → guía con sus secciones; en la carpeta de la semana aparecen `Entrevista_Ejemplo_Persona_<Empresa>.md` y `.pdf`; el PDF sale en Documentos como «Guía de entrevista». Volver a prepararla deja `_2` y el anterior como documento anterior. En Detectada no hay botón; desde el móvil se ve la guía sin botones.
- **Demo:** la candidatura de ejemplo en Entrevista enseña su guía y su PDF, sin botones.
- **Prueba real (D10, con tu OK):** P1 y P2, con el informe de coste, tiempo y lo que la app dejó en «Prepárala tú».
