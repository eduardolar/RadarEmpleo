# «Volver a revisar» una preparación (F8)

Plan del arquitecto, **aprobado por Eduardo el 05/12/2026 con las opciones recomendadas de las seis decisiones** (las A del final; el porqué, en [DECISIONES.md](DECISIONES.md#d48)). Amplía la F8 ([F8-PLAN.md](planes/cerrados/F8-PLAN.md)) y respeta el envío por correo de la F9 ([F9-PLAN.md](F9-PLAN.md)) y el tope de 4,50 USD por preparación ([D12](DECISIONES.md#d12)). Sirve sobre todo después de cambiar el prompt del revisor.

**Estado a 05/12/2026.** Hecho el PR1 (#168), con la comprobación 2b que salió en la revisión. Falta el PR2 (la web).

## Resumen
Nueva acción `POST /api/preparaciones/{id}/volver-a-revisar`: desde **Lista** o **ConFallos** (con fallos del revisor, no de reglas) la
preparación pasa a **Revisando** con un paso nuevo y encola **solo Revisar** (presupuesto 0,50) sobre los documentos de su
vuelta actual (`vuelta-n/propuesta.json` + partida). No redacta ni corrige sola. Si sale mal o se cancela, vuelve a como estaba.

Supuesto importante: el revisor NO lee los archivos publicados en Curriculum, sino la propuesta de la vuelta en la carpeta de la
preparación. Así que «volver a revisar» sirve tal cual tras **cambiar el prompt del revisor**; para **«corregir a mano»** no ve los
cambios hechos en Word (ver D1).

## Dominio (`src/RadarEmpleo.Domain/Preparaciones.cs`)
- Columna nueva `EstadoAntesDeRevisar` (`EstadoPreparacion?`): no null = es una «revisión otra vez» (y dice a dónde volver).
- Columna nueva `AvisoRevision` (string?, `LargoError`): por qué falló la última revisión otra vez (se borra al empezar otra).
- `PuedeVolverARevisar => Estado == Lista || (Estado == ConFallos && !FallosDeReglas)`.
- `VolverARevisar(ahora)`: exige eso (si no, 409 código nuevo `PreparacionNoRevisable`); guarda `EstadoAntesDeRevisar`, limpia
  `AvisoRevision`, `EmpezarPaso(Revisando)` (Paso++, la vuelta NO cambia). `EjecucionPendiente` ya da Revisar en Revisando.
- `AnotarFallos`: si `EstadoAntesDeRevisar != null` → **ConFallos siempre** (no encadena corrección automática ni sube vuelta).
- `Aprobar`: igual; limpia `EstadoAntesDeRevisar` y pone `AceptadaPorEduardo = false` (el veredicto nuevo manda).
- `Fallar` y `Cancelar` en modo revisión otra vez: **vuelven a `EstadoAntesDeRevisar`** (Lista/ConFallos, con su veredicto e
  informe de antes, que no se han tocado) y apuntan el motivo en `AvisoRevision` (D3). Sin modo: como hoy.
- Actualizar la tabla de transiciones del `<summary>` de la clase.
- Migración EF (`src/RadarEmpleo.Data/Migraciones`) con las dos columnas; `PreparacionTests`, `MigracionPreparacionesTests`.

## Servicios / API
- `OrquestadorPreparacion.VolverARevisarAsync(id)`: como `ReintentarAsync`, con `cola.EncolarPreparacionAsync(id, p => p.VolverARevisar(...))`
  (cambio + ejecución en un solo guardado; si no cabe en un tope, la preparación no cambia).
- `OrquestadorPreparacion.CerrarSinTokensAsync`: el UPDATE directo a Error tiene que respetar el modo (si `EstadoAntesDeRevisar`
  no es null: volver a él + `AvisoRevision`). `RecuperarAsync` usa `Fallar`, ya lo cubre el dominio. **Fácil de olvidar.**
- `PreparacionesService.VolverARevisarAsync(id)` — comprobaciones previas, en este orden (409 con código):
  1. no existe → 404; no `PuedeVolverARevisar` → `PreparacionNoRevisable`;
  2. es la **última preparación de la candidatura** (máx Id); si no → `PreparacionNoRevisable` (D4);
  2b. no se ha corregido a mano (el informe no tiene `Corregidos`, «Ya lo he corregido», D44); si no → `PreparacionNoRevisable`:
     el revisor no vería la corrección y, con fallos, «Quedármela así» volvería a dejar vigente el documento sin corregir;
  3. candidatura en Detectada o Preparada (no Enviada/Entrevista/Oferta/Descartada…);
  4. **ningún envío que `Ocupa`** (`Envio.EstadosQueOcupan`: también los del portal de la F10a) → código nuevo `EnvioActivo` con `envioActivoId`;
  5. están `partida-*.docx` y `vuelta-n/propuesta.json`, y desde ConFallos también el .docx y el .pdf de la vuelta, que se
     publican si sale sin fallos (si no, `MensajeBorrada`/`MensajeSinDocumentos`, código nuevo `SinDocumentos`);
  6. luego orquestador (agentes disponibles, carpeta Curriculum, tope diario, tope preparación, violación única → `Activa`).
  NO mira Detectada estricta, oferta cerrada ni análisis (los de `ImpedimentoCandidaturaAsync`): ya se pasaron al preparar.
- `ManejadorRevisar.AprobarAsync`: si `EstadoAntesDeRevisar == Lista` → solo `Aprobar` y guardar, **sin publicar** (mismos archivos,
  nada que copiar; evita la nota «ya no estaba en Detectada»). Si venía de ConFallos → publica como hoy.
  Textos del resultado: «Revisión otra vez sin fallos» / «La revisión otra vez encuentra N fallos: queda para que decidas».
- `PublicadorPreparacion`: no añadir `NotaNoDetectada` si no se ha vinculado ningún documento nuevo (caso «Quedármela así» tras
  una revisión otra vez de una Lista: hoy dejaría una nota falsa en la ficha).
- `PreparacionesController`: `[HttpPost("preparaciones/{id:int}/volver-a-revisar")]` con `PeticionVacia`, igual que `reintentar`.
- `PreparacionDto` (`Contratos/Preparaciones.cs`): `PuedeVolverARevisar`, `RevisandoOtraVez` (= `EstadoAntesDeRevisar != null`), `AvisoRevision`.
- `CodigosPreparacion`: `NoRevisable`, `EnvioActivo`, `SinDocumentos`.

## Tope
- Se aplica igual que a cualquier paso: `NuevaDePreparacionAsync` reserva 0,50 contra lo comprometido por **todas** las
  ejecuciones de la preparación (tope 4,50) y contra el diario. No hay excepción ni contador aparte: no se salta el tope, como Reintentar.
- Si no cabe: 409 `TopePreparacion`/`TopeDiario` y la preparación sigue Lista/ConFallos intacta (mismo guardado).
- Cuentas: redacción 1,00 + revisión 0,50 + 2 correcciones (1,50 c/u con su revisión) = hasta 4,50 en el peor caso → una preparación
  que agotó sus correcciones **no** puede volver a revisarse; una que salió a la primera (1,50) admite varias. Ver D2.
- El coste se suma a `CosteUsd` como siempre (al cerrar la ejecución), también si falla o se cancela.

## Documentos publicados y correo (F9)
- **Lista → revisar → Lista**: no se toca nada. Mismos PDF, mismos SHA-256, mismos `Documento`: un borrador de correo seguiría valiendo.
- **Lista → revisar → ConFallos**: los PDF siguen en la semana y en la ficha (nunca se borra nada de Curriculum), pero sin preparación
  Lista `ReglasEnvio.Comprobar` no deja crear correo (`SinPreparacionLista`). Eduardo elige: «Quedármela así» (vuelve a Lista;
  publicar es idempotente: reutiliza archivos iguales y no duplica vínculos) o «Corregir otra vez» (vuelta nueva → se publican
  archivos nuevos `_2`, documentos nuevos; `LectorAdjuntos.Disponibles` coge el de Id mayor por tipo).
- **Correo ya preparado (EsperaTuOk) o en curso/enviado**: se **bloquea** volver a revisar (409 `EnvioActivo`). Si no, mientras
  revisa `PreparacionDelEnvioAsync` daría `SinPreparacionLista` al enviar, y con una corrección los adjuntos dejarían de ser los
  del hash. Para revisar, Eduardo cancela antes el borrador (D5).
- Carrera (crear correo justo mientras se encola la revisión): el envío no usa el cerrojo de la cola, pero falla seguro: «Enviar»
  vuelve a exigir preparación Lista y el hash de adjuntos. Documentarlo; no hace falta más.

## Front (`web/src/app/preparaciones`)
Desarrollador:
- `interfaces/preparacion.interface.ts`: `puedeVolverARevisar`, `revisandoOtraVez`, `avisoRevision`; `utils/preparacion-de-prueba.ts`.
- `services/preparaciones.service.ts`: `volverARevisar(p)` → `operar(p, 'volver-a-revisar')` (añadir al tipo de acción).
- `components/panel-preparacion/panel-preparacion.ts`: `Accion` + mensaje de error, `puedeVolverARevisar = operable() && p.puedeVolverARevisar`.
- `utils/textos-preparacion.ts`: textos de los 409 nuevos en `textoErrorPreparacion`; gasto: «Volver a revisar usa parte de tu tope
  diario de Claude; no vuelve a redactar.»; estado «Revisando otra vez»; aviso «La última revisión otra vez no salió: …».
- Revisar `layout/utils/cargar-avisos-preparacion.ts` (el aviso de «terminada» también saltará al acabar la revisión otra vez; texto acorde).
- Specs de servicio, panel y textos.
Diseñador:
- Botón secundario «Volver a revisar» (stroked/text) en Lista (junto a los PDF, sin competir con el siguiente paso/enviar) y en
  ConFallos junto a «Corregir otra vez» y «Quedármela así»; línea de gasto con el mismo estilo que `gasto-reintentar`.
- Mientras revisa: la línea de pasos marca Redactar hecho y Revisar en marcha con la etiqueta «Revisando otra vez».
- Sin diálogo de confirmación (0,50 USD, y Cancelar deja todo como estaba).

## Reparto
- **PR1 (API)**, **hecho (#168)**: commits — 1) dominio + tests; 2) migración; 3) orquestador + `CerrarSinTokensAsync` + tests; 4) `ManejadorRevisar`
  (sin publicar desde Lista) + publicador (nota) + tests; 5) servicio + controlador + DTO + tests de API (409 de envío activo, no la
  última, carpeta borrada, tope).
- **PR2 (web)**: interfaz, servicio, panel, textos, specs; diseño del botón.
- Probar con la BD temporal y `tests/ClaudeSimulado`; nada de Claude real. Prueba real (unos 0,50) solo si Eduardo la aprueba.

## Riesgos
- `CerrarSinTokensAsync` y `RecuperarAsync`: si no respetan el modo, una Lista acabaría en Error y el correo quedaría bloqueado.
- Volver a revisar una preparación vieja la pondría como «la última Lista» (`ReglasEnvio` ordena por `FechaEstado`) y el correo
  adjuntaría sus PDF → por eso solo la última de la candidatura.
- Índice único de «una activa por candidatura»: capturar la violación como en Reintentar.
- Carpeta de la preparación borrada a los 60 días en reposo: comprobarlo antes de encolar (409 claro, sin gastar).
- Los tokens de concurrencia (Estado, Paso) siguen valiendo: el manejador usa `EnSuPaso` y Paso sube.

## Cómo comprobarlo
- Lista con ClaudeSimulado → «Volver a revisar» → Revisando → Lista; en la semana no aparecen archivos nuevos ni notas en la ficha;
  coste +0,50 aprox.
- Simulado con fallos → ConFallos; «Quedármela así» vuelve a Lista sin nota nueva; «Corregir otra vez» crea vuelta nueva.
- Cancelar mientras revisa → vuelve a Lista con el informe anterior y el aviso.
- Con borrador de correo en EsperaTuOk → 409 con mensaje claro. Con el tope casi agotado → 409 tope y nada cambia.
- `dotnet test` y `ng test` en verde; `prettier --check`.

## Decisiones para Eduardo (recomendada en negrita)

**Aprobadas el 05/12/2026: la A en las seis.**

- **D1. Qué revisa.** **A) los documentos de la vuelta de la app (sirve tras cambiar el prompt)**; B) también los .docx publicados
  y editados a mano (leerlos de la semana, validar reglas, regenerar PDF y hash: es otra subfase más grande).
- **D2. Tope.** **A) el mismo 4,50 de la preparación, sin excepción**; B) margen propio para revisiones (p. ej. +0,50 por revisión).
  Con A, si no cabe, se empieza otra preparación.
- **D3. Si falla o se cancela.** **A) vuelve a Lista/ConFallos como estaba, con un aviso**; B) queda en Error como cualquier paso
  (bloquea el correo hasta que se reintente con éxito).
- **D4. Qué preparación.** **A) solo la última de la candidatura**; B) cualquiera en Lista/ConFallos.
- **D5. Con correo preparado.** **A) bloquear (409) hasta cancelar el borrador**; B) permitirlo y anular el borrador solo.
- **D6. Si encuentra fallos.** **A) queda en ConFallos y decide Eduardo**; B) corrige sola si quedan correcciones automáticas.
