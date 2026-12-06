# Plan F8 «Preparar candidatura» (arquitecto, 30/11/2026) — resumen para los desarrolladores

> **Plan cerrado.** La F8 está terminada desde el 04/12/2026, con la prueba real. Qué se hizo y qué salió por el camino, en [HISTORIA.md](../../HISTORIA.md#f8-preparar-el-cv-y-la-carta-2911--0412). Lo que la amplía, «Volver a revisar», está en [VOLVER-A-REVISAR-PLAN.md](../VOLVER-A-REVISAR-PLAN.md).

## Hallazgos
- El plan del 06/11 (`--agent redactor-cv` escribiendo archivos) no encaja con la F7: `--agent` no da structured_output, `--setting-sources ""` no carga agentes y los agentes usan Bash/PowerShell. Propuesta: Claude SIN herramientas propone textos por tramo y la app escribe .docx y PDF.
- PC: Word 16 instalado (`Word.Application.16`), PowerShell 5.1 (sin pwsh), Python 3.12 + python-docx, .NET 10. Sin LibreOffice/pandoc. Solo Word conserva el diseño.
- Ya existen: `TareaAgente.Redactar/Revisar`, `EjecucionAgente.PreparacionId/Paso`, `Documento.PreparacionId/Paginas/HashSha256`, `OrigenDocumento.Preparacion`, `CarpetasSemana.Nombre`, `Candidatura.VincularDocumento`, `ComprobadorOfertaAbierta`, `PlantillaPrompt.RellenarPorSecciones`, visor de PDF, `app-estado-ejecucion`.
- Nombres reales: `Candidaturas\Semana AAAA-MM-DD (…)\CV_<Persona>_<Stack>_<Empresa>.docx/.pdf` y `Carta_Presentacion_<Persona>_<Empresa>.docx/.pdf`.

## Flujo
Ficha Detectada → «Preparar CV y carta» (borde) → diálogo prerrelleno (CV de partida sugerido, stack, con carta, canal; si falta encaje, «Analiza primero el encaje») → «Preparar» → tarjeta con pasos Redactando/Revisando/Corrigiendo (vuelta n de 2) → Lista (PDF vinculados, veredicto, cambios, puentes, dudas; pasa a Preparada con Deshacer) | ConFallos (fallos con cita; «Pedir que lo corrija otra vez» / «Usarla igualmente») | Error (Reintentar). F8b después: pedir cambios, Abrir en Word, correo.

## Técnico
- Tareas Redactar y Revisar sin herramientas (`--tools ""`, dontAsk, strict-mcp, setting-sources ""), prompts `prompts/redactar.md` y `revisar.md` con esquema; bloques con clave FICHA, OFERTA, ANALISIS, PERFIL, CV y CARTA (tramos numerados `p12.t2`), FALLOS, PETICION.
- Redactar sale: `cv.cambios[{tramo, texto≤600}]≤25`, `carta.tramos[{tramo, texto≤1200}]≤10|null`, `correo{asunto≤150,cuerpo≤1500}|null`, `cambios[]≤10`, `puentes[]≤6`, `dudas[]≤6`. Revisar: `veredicto Lista|Corregir`, `fallos[{documento,tramo?,cita≤300,problema≤300,arreglo≤300}]≤15`, `sugerencias[]≤8`. `SalidaConDatosPersonales=true`.
- Tramos fijos (años, niveles de idioma, correo, teléfono, URL) no se pueden cambiar. `ReglasCandidatura` (C#, puras): 1 página; ids válidos y no fijos; sin cifras ≥2 dígitos ni niveles nuevos; sin http/www nuevos; sin invisibles; sin restos de la empresa del CV de partida. Si falla → Corrigiendo sin pasar por Revisar. Cita del revisor tiene que aparecer en el documento.
- .docx: `DocumentFormat.OpenXml`; `LectorDocx.Tramos`, `EditorDocx.Aplicar` sobre copia en `%LOCALAPPDATA%\RadarEmpleo\preparaciones\<id>\vuelta-<n>\`.
- PDF: `IConversorPdf` → `ConversorPdfWord` (powershell 5.1 con script embebido, Word oculto nuevo, macros apagadas, solo lectura, ExportAsFixedFormat 17, páginas por Word y por `Windows.Data.Pdf`, JSON `{paginasWord, paginasPdf}`, tope 90 s, matar WINWORD por pid) y `ConversorPdfFalso`. Tests reales con `FactSoloWindows` + `RADAR_PRUEBA_WORD=1`.
- `EscritorCandidaturas` (Services/Curriculum): solo archivos nuevos .docx/.pdf en la carpeta de la semana, `RutaSegura`, sin pisar (`_2`). `NombresCandidatura` (Domain, puro): `<Persona>` de config `Preparacion:NombreArchivos` (ejemplo `Ejemplo_Persona`), `<Stack>` `[A-Za-z0-9]{1,20}`, `<Empresa>` PascalCase sin tildes ≤30.
- Entidad `Preparacion` con estados EnCola→Redactando→Revisando→(Corrigiendo→Revisando)×2→Lista|ConFallos, Error|Cancelada; migración con índice único filtrado (una activa por candidatura) y FK SetNull. `OrquestadorPreparacion`: `ResultadoTarea.Siguiente` que el procesador encola tras cerrar; sobrecarga `EncolarAsync(preparacionId, paso)`; recuperación al arrancar (Error «Se cortó…»); tope por preparación.
- Publicar: vincular los PDF (`OrigenDocumento.Preparacion`), .docx al lado; Lista y Detectada → Preparada (origen Agente) y radar.
- Endpoints `[SoloPcConAgentes]`: `POST /api/candidaturas/{id}/preparaciones {rutaCvPartida, stack, conCarta}`, `GET /api/preparaciones/{id}`, `GET /api/candidaturas/{id}/preparaciones`, `GET …/preparaciones/opciones`, `POST /api/preparaciones/{id}/cancelar|reintentar|usar-igualmente`.
- Front `web/src/app/preparaciones/`: servicio con seguimiento 5 s, `dialogo-preparar`, `panel-preparacion`.
- Topes propuestos: Redactar 1,00/8 min; Revisar 0,50/5 min; por preparación 4,00; conversión 90 s.

## PR
- F8-0 `f8-0-plan` (docs/planes/cerrados/F8-PLAN.md). Paso 0 (W1–W4 Word, R1–R3 claude real ≤3 USD) con OK.
- Frente A (paralelo): A1 `f8-1-docx` LectorDocx/EditorDocx; A2 `f8-2-pdf-word` conversor; A3 `f8-3-nombres-escritor`.
- Frente B (paralelo): B1 `f8-4-dominio-preparacion` (Preparacion + migración + contratos); B2 `f8-5-reglas-candidatura` (ReglasCandidatura, tipo Tramo en Domain).
- Frente C: C1 `f8-6-tarea-redactar`, C2 `f8-7-tarea-revisar` (fusionar de uno en uno).
- Frente E (tras B1): E1 servicio front, E2 diálogo, E3 panel.
- Serie: D1 orquestador (B1) → D2 manejador redactar (A1,A2,B2,C1,D1) → D3 revisar y publicar (A3,C2,D2) → D4 API → Z cierre.

## Decisiones de Eduardo (30/11/2026), todas las recomendadas
1. Claude sin herramientas propone textos por tramo y la app escribe el .docx y el PDF.
2. La app propone el CV de partida y Eduardo lo confirma en el diálogo.
3. El revisor no ve el PDF como imagen en la v1.
4. Exigir el análisis de encaje antes, con su botón en el diálogo.
5. Lista → pasa sola a Preparada con «Deshacer».
6. Topes: Redactar 1,00 USD / 8 min, Revisar 0,50 / 5 min, 4,00 por preparación.
7. Redactar con el modelo por defecto; Revisar con `sonnet` si la prueba R2 demuestra que caza las mentiras (configurable `Agentes:ModeloRedactar`, `Agentes:ModeloRevisar`).
8. F8a ahora (preparar, revisar, vincular); F8b después (pedir cambios, Abrir en Word, correo).

## Después del plan (a 04/12/2026)
- **Tope por preparación: 4,50 USD** (decisión del 03/12/2026, PR #71). Con 4,00 no cabía el peor caso con todos los presupuestos enteros: Redactar 1,00 + Revisar 0,50 + 2 × (1,00 + 0,50). «Reintentar» no se salta el tope.
- **Una sola preparación activa por candidatura**, con un índice único filtrado en la BD (#59). El front (#73) ya espera, si hay una, un 409 con `codigo: PreparacionActiva` y `preparacionActivaId` para retomarla; los endpoints llegan con la D4.
- **Fusionados:** A1 #67, A2 #61, A3 #57, B1 #59, B2 #65, C1 #64, C2 #68, D1 #69, E1 #66, E2 #73, D4 #74 (API) y D2 en dos PR: #76 (`SalidaRedactar`) y #77 (`ManejadorRedactar`), D3 en dos PR: #80 y #81 (revisar y publicar, con «Quedármela así»), E3 #103 (panel), E3b #105 (aviso global), la auditoría de seguridad (#93, #95) y el cierre (#107). **F8 cerrada en el código el 04/12/2026.** **Queda:** la prueba real con `claude` y Word, con su tope y OK.
- **Reintentar tras un fallo al publicar** solo repite la copia, con el veredicto guardado y sin gasto; publicar va dentro del cerrojo de la cola ([D31](../../DECISIONES.md#d31)). Salió en la revisión de la D3.
- **El correo de Redactar** se queda sin pedir (`ConCorreo=false`), igual que `CanalPrevisto` y `DestinoCorreo` en la preparación: los usará la F9.
- **«Volver a revisar»** (aprobado el 05/12/2026): pasar otra vez solo el revisor sobre una preparación Lista o Con fallos, dentro del mismo tope. Plan en [VOLVER-A-REVISAR-PLAN.md](../VOLVER-A-REVISAR-PLAN.md) y porqué en [D48](../../DECISIONES.md#d48).
