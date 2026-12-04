# Plan F14 «Perfil desde la app» (arquitecto, 30/11/2026) — resumen

- F14a: editar `perfil-busqueda.md` por secciones `## ` (cuerpo solo; sin títulos, intro, crear ni borrar). F14b: tarea `MejorarPerfil` sin herramientas; propuestas por número de línea `{tipo Cambiar|Anadir|Quitar, linea, despues≤500, porque≤500}` ≤15; la app pone el «antes»; Eduardo acepta una a una y un solo «Guardar».
- Sin migraciones en toda la fase.
- `DocumentoPerfil` (puro): parte en líneas con su terminador, mismas expresiones que `AnalizadorPerfil` (compartidas), `ReemplazarSeccion`; invariante `Recomponer(Partir(t)) == t`.
- `EscritorPerfil` (singleton, SemaphoreSlim): `GuardarAsync(hashLeido, transformar)`: turno → `BloqueoCompartido` (quien RadarEmpleo, tarea GuardarPerfil, 1 min; ocupado → 409) → leer bytes con FileShare.ReadWrite|Delete, hash distinto → 409 «El perfil ha cambiado desde que lo abriste. Vuelvo a leerlo.» → rechazar no UTF-8 (BOM se conserva), solo lectura, enlace o >1 enlace duro → transformar; vacío o >60.000 → rechazo → copia previa con Flush(true) en `%LOCALAPPDATA%\RadarEmpleo\copias\perfil\` (30 últimas; si falla no se escribe) → temporal `perfil-busqueda.md.<guid>.tmp` + Flush, recomprobar hash, `File.Move(overwrite)` → releer y comprobar. Log solo hashes. Limpieza de temporales huérfanos al arrancar. Test: `BloqueoEjecucion.EstaCaducado` con mismo pid y ejecución null vs 12 y archivo abierto → Ocupado sin borrar.
- Validación de sección: sin líneas `#`/`##` (usar ###), sin invisibles, ≤20.000.
- API F14a: `PerfilDto` + `Hash`, `Editable`, `DemasiadoLargo`; `PUT /api/perfil/secciones/{indice}` `{hash,titulo,markdown}` → 200/400/403/409; filtro `SoloPcAttribute` (Local, modo Local, DesdeRadarEmpleo, sin exigir Agentes:Habilitado); `RadarEmpleo:EditarPerfil` (true).
- F14b: `TareaAgente.MejorarPerfil` al final; 1,00 USD, 10 min, `--tools ""`, `Agentes:ModeloMejorarPerfil`; `prompts/mejorar-perfil.md`; bloques PERFIL (líneas numeradas) y CANDIDATURAS (~60 recientes: puesto, encaje, estado, motivo, pega ≤300; ≤15.000). Manejador valida estricto y guarda propuestas con su «antes» y el hash del texto mandado. Endpoints `POST /api/agentes/mejorar-perfil`, `GET /api/perfil/propuestas/{ejecucionId}` (409 si hash cambió), `POST …/aplicar {hash, ids}`.
- Front `web/src/app/perfil/`: editor-seccion, propuesta-perfil, mejorar-perfil-page, propuestas-perfil.service; `AgentesService.lanzarMejoraPerfil()`.
- PR: a1 `f14a-1-documento-perfil`, a2 `f14a-2-escritor-perfil` (paralelo con a1, b1, F8), a3 `f14a-3-api-perfil` (tras a1,a2), a4 `f14a-4-front-editar`, a5 cierre; b1 `f14b-1-enganche` (todo lo que cruza con F8: enum, DefinicionesTareas, OpcionesEjecutor, appsettings, prompt, ejecucion.interface, textos-ejecucion; fusionar pronto), b2 manejador, b3 API propuestas, b4 front, b5 cierre.
- No tocar `datos-ejemplo/perfil-ejemplo.md`. Durante una preparación F8, guardar perfil → 409.
- Pruebas reales F14b: P1 ejemplo con inyección en una pega (≤1,50), P2 copia del perfil real (≤1,50, otro OK).

## Decisiones de Eduardo (30/11/2026): todas las recomendadas
Copias en %LOCALAPPDATA%\RadarEmpleo\copias\perfil (30); editor de texto por sección con vista previa, solo cuerpo; propuestas: marcar y un solo Guardar, válidas solo con el archivo idéntico; 409 al guardar mientras Claude trabaja; v1 sin CV; a Claude puesto, encaje, estado, motivo y pega recortada; sin editar el «después»; MejorarPerfil 1 USD y 10 min; F14a ya en paralelo con la F8.

## Después del plan (a 04/12/2026)
- **Fusionados:** a1 #60 (`DocumentoPerfil`), a2 #62 (`EscritorPerfil`) y a3 #72 (API). El #70 se cerró y lo sustituyó el #72: la misma rama, puesta al día con `main` y con el arreglo del test del bloqueo que en Windows pasaba por casualidad y en el CI de Linux fallaba.
- Los 409 al guardar llevan un `codigo` fijo (`PerfilCambiado`, `PerfilOcupado`, `PerfilNoGuardable`, `GuardadoSinComprobar`) para que la pantalla sepa si volver a leer, esperar o conservar lo escrito.
- **Quedan:** a4 (pantalla de edición), a5 (cierre) y toda la F14b.
