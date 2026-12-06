# F11. Modo Automático con salvaguardas (solo correo)

**Aprobado por Eduardo el 06/12/2026 con las opciones recomendadas de todas las decisiones.** Las pruebas reales con `claude` siguen necesitando su OK y su tope cada vez.

Plan del arquitecto del 06/12/2026, hecho sobre `origin/main` (4c65233). Sigue a `PLAN-AMPLIACION.md` (fila F11, apartado 5 y decisiones 9-15 del apartado 8), a la F9 (`F9-PLAN.md`: el correo por Graph) y a la F10 (`F10-PLAN.md`: los portales, solo asistidos). **Pendiente de que Eduardo lo apruebe** (decisiones del apartado 6).

**Hecho cuando:** con el correo de verdad desbloqueado, una candidatura elegida por Eduardo con «Enviar sola al terminar» se prepara, sale sola dentro de las reglas, llega el aviso a su correo y sale en Inicio; «Pausar» impide que salga la siguiente. Y cualquier regla que falle deja el envío esperando su OK con el motivo a la vista.

| Estado a 06/12/2026 | |
|---|---|
| Plan | Este documento, pendiente de aprobar |
| Requisito para activar nada de verdad | **Prueba real de la F9** (app registrada en Entra, correo a sí mismo) y, tras ella, `Correo:SoloACuentaConectada=false` con su OK. Sin eso el código se hace y se prueba con el correo falso, pero el Automático no se puede encender (409) |
| Otras dependencias | «Esperan tu OK» de la F12 (PR 4, API, y PR 8, Inicio), aún sin hacer |
| PR hechos | Ninguno |

## 1. Resumen

Eduardo sigue eligiendo cada oferta. Al preparar el CV y la carta de una, marca **«Enviar sola al terminar»** y escribe la dirección. Si la preparación acaba Lista y pasan **todas** las reglas, la app crea el correo (la misma plantilla y los mismos PDF revisados de la F9), lo deja **programado** con un margen para arrepentirse y, a su hora, lo manda sola por Graph. Después, como un envío manual: candidatura Enviada con seguimiento a +7, nota en la ficha y `radar\envios.md`; además, **un aviso a su propio correo** y una línea en Inicio.

Solo correo: LinkedIn e InfoJobs nunca (decisión 10 de noviembre y D1 de la F10) y las webs sin cuenta dependen de la F10c, que no está hecha. Si falla una regla, el envío no se pierde ni sale: queda como un borrador de la F9 («Espera tu OK») con el motivo.

El peor fallo de la fase es **enviar algo sin querer**. Por eso hay salvaguardas en capas: interruptor en la configuración y en Ajustes, desbloqueo tras 5 envíos manuales, el primer automático de cada activación espera el OK, margen de 15 min para cancelar, reglas que se vuelven a comprobar justo antes de mandar, topes, horario, pausa manual y automática, y nada de IA en el texto del correo.

## 2. Qué hay y qué falta

### 2.1 Qué hay en `main`

| Pieza | Estado |
|---|---|
| `Envio` (`Domain/Envios.cs`) | `ModoEnvio { Manual, Automatico }` ya existe («hueco de la F11»); siempre `Manual`. Estados y transiciones de la F9 (EsperaTuOk → Enviando → Enviada / EsperaTuOk con error / SinConfirmar) y de la F10a (LoTerminasTu). Sin `MotivoParada` ni hora programada (la F10 las dejó para la F10c) |
| `ReglasEnvio` | `Comprobar` (Preparada, preparación Lista, sin envío que ocupe), `AvisoMismaEmpresa` (30 días, solo aviso), `ComprobarPasoAEnviada`. Sirven tal cual como primera capa |
| `EnviosService` | `CrearAsync` (plantilla, destino propuesto, adjuntos), `ConfirmarAsync` (semáforo `GuardiaEnvios`, idempotencia por `hashResumen`, relee los PDF, `SoloACuentaConectada`, token, `EmpezarEnvio`, Graph fuera de la transacción, desenlace, nota, radar), `RecuperarAsync` (Enviando → SinConfirmar al arrancar, solo con `GuardiaCola`) |
| Correo | `IConexionCorreo` (MSAL + DPAPI), `IEnviadorCorreo` (`EnviadorGraph` y `EnviadorCorreoFalso`), `OpcionesCorreo.SoloACuentaConectada=true` (modo prueba), `Proveedor=Falso` solo con BD y carpeta del token temporales |
| Preparación | `Preparacion.DestinoCorreo` y `CanalPrevisto` existen pero el diálogo de preparar no los pide; `Veredicto`, `InformeRevisorJson` (con lo de «revisar a mano»), `DudasJson`, `AceptadaPorEduardo` («Usarla igualmente»), `FallosDeReglas`. `ManejadorRevisar` publica y deja Lista |
| Gasto | `ReglasGasto.GastadoHoy` y `Agentes:TopeGastoDiarioUsd` (15, en la configuración; Ajustes dice «por ahora no se cambia desde aquí») |
| Inicio | Hueco «Esperan tu OK» en `hoy-page` (F12 PR 4 y 8, sin hacer); `PanelHoyDto` sin envíos |
| Ajustes | Bloques «Esta app», «Agentes», «Correo» y «Móvil»; la línea «Aquí llegarán el envío automático y el cambio del tope diario.» |
| Tiempo | `IClock`, `Fechas.UtcAMadrid` y `MedianocheMadridEnUtc` (cambios de hora) |

### 2.2 Qué falta

1. Dominio puro: `AjustesEnvio` y `ReglasEnvioAutomatico` con sus tests.
2. Datos: tabla `AjustesEnvio`, `Envio.ProgramadoPara` y `Envio.MotivoParada`, `Preparacion.EnviarSola`.
3. API de ajustes: ver, activar (con doble confirmación), límites, pausar y reanudar.
4. Programar: al quedar Lista una preparación con «Enviar sola», crear el envío automático o dejarlo en Manual con el motivo.
5. Enviar solo: un servicio en segundo plano que manda lo programado, reusando el núcleo de `ConfirmarAsync`; pausa automática; aviso por correo.
6. Panel de Inicio: estado del Automático, programados y enviados solos hoy.
7. Front: Ajustes, diálogo de preparar, panel del envío en la ficha, Inicio.
8. Demo: un envío automático de ejemplo, Automático siempre apagado.

## 3. Diseño técnico

### 3.1 Flujo

```
Ficha (Detectada) ─ «Preparar CV y carta» + «Enviar sola al terminar» + Para ─▶ preparación (F8) ─▶ Lista
   │                                                                        └▶ ConFallos / Error: nunca automático
   ▼  ServicioEnvioAutomatico (cada 30 s, solo la API que lleva la BD)
Crear envío (plantilla F9, PDF revisados, hash)
   ├─ ReglasEnvioAutomatico.Evaluar = Bloqueado(motivos) ─▶ EsperaTuOk, Modo Manual, MotivoParada  («No ha salido sola: …»)
   ├─ = PrimeraVez ─▶ EsperaTuOk, Modo Manual, MotivoParada «Es el primero: confírmalo tú»
   └─ = Programar(hora) ─▶ EsperaTuOk, Modo Automatico, ProgramadoPara = hora
           │   Eduardo puede: «No la envíes sola» (pasa a Manual) · «Revisar y enviar ahora» (F9) · «Descartar»
           ▼  a su hora: se vuelve a evaluar TODO (con pausa, horario, límite, hash, PDF)
        ├─ falla algo fijo ─▶ Manual con motivo      ├─ falla horario/límite/separación ─▶ se reprograma
        └─ pasa ─▶ núcleo de ConfirmarAsync ─▶ Enviada (+ aviso a su correo) | EsperaTuOk con error | SinConfirmar (pausa)
```

Un envío automático **es un borrador de la F9** con dos campos más: no hay estados nuevos ni cambios en el índice único (`EsperaTuOk` ya ocupa). Lo que Eduardo puede hacer con un borrador sigue valiendo; editarlo (para, asunto, cuerpo) **lo pasa a Manual**: lo que sale solo es exactamente lo que evaluaron las reglas.

### 3.2 Dominio (`Domain/AjustesEnvio.cs`, `ReglasEnvioAutomatico.cs`, `Envios.cs`)

- **`AjustesEnvio`** (una fila, Id = 1): `Activo` (bool), `ActivadoEn?`, `PrimeroConfirmado` (false al activar; true cuando sale el primer envío confirmado por Eduardo), `LimiteDiario` (3; 1-5), `MinutosEntreEnvios` (10, fijo), `HoraDesde`/`HoraHasta` (9 y 21 Madrid, fijas), `Pausado`, `MotivoPausa?`, `PausadoEn?`, `FallosSeguidos`, `Version` (token de concurrencia). Métodos: `Activar(ahora)`, `Desactivar`, `Pausar(motivo, ahora)`, `Reanudar`, `AnotarFallo` (a los 2 seguidos, `Pausar`), `AnotarExito`, `CambiarLimite(n)`. Lo de `PermisoPrevIA`/`PermisoPrivacidadBasica` del plan de noviembre no se crea: es de portales (D9).
- **`ReglasEnvioAutomatico.Evaluar(ContextoAutomatico) → DecisionAutomatica`** (pura, sin BD ni reloj; todos los motivos, no solo el primero). `DecisionAutomatica` = `Enviar` | `Programar(horaUtc, motivo)` | `PrimeraVez` | `AManual(motivos[])` | `Pausar(motivo)`.

  | Regla | Si falla |
  |---|---|
  | `Envio:AutomaticoPermitido=true` en la configuración, modo Local (nunca Demo) | AManual «El envío automático está apagado en esta instalación» |
  | `AjustesEnvio.Activo` y no `Pausado` | AManual / se queda esperando mientras esté en pausa (sale al reanudar si sigue valiendo) |
  | Correo de verdad: `SoloACuentaConectada=false`, cuenta conectada y token válido | AManual («Conecta el correo» / «Modo prueba») |
  | Desbloqueo: ≥ 5 envíos **manuales** por correo Enviada a una dirección que no es la propia cuenta (D4) | AManual «Faltan N envíos manuales para desbloquearlo» |
  | Eduardo lo pidió para esta candidatura (`Preparacion.EnviarSola`) | No se crea nada |
  | Candidatura en Preparada; encaje Alto o Medio | AManual |
  | Preparación Lista con `Veredicto=Lista` en la última vuelta, no `AceptadaPorEduardo`, sin `FallosDeReglas`, sin nada que «revisar a mano» y sin dudas del redactor | AManual con la regla que falla |
  | PDF: mismos SHA-256 que dejó la revisión (`LectorAdjuntos`), CV siempre; carta si la preparación es con carta | AManual |
  | Destino: el que escribió Eduardo al preparar (`Preparacion.DestinoCorreo`), válido (`ValidacionCorreo`) y no su propia cuenta | AManual |
  | Duplicados: ninguna otra candidatura con el mismo enlace normalizado enviada; nada a la misma empresa en 30 días (manual o por correo, `AvisoMismaEmpresa`, que aquí bloquea) | AManual |
  | Borrador sin tocar: `HashResumen` igual al evaluado al programar | AManual «Lo has cambiado tú» |
  | Primer envío desde la última activación (`!PrimeroConfirmado`) | PrimeraVez |
  | Gasto de Claude de hoy por debajo del tope (`ReglasGasto.GastadoHoy`) | Pausar «Se ha llegado al tope de gasto de hoy» |
  | Horario 9:00-21:00 Madrid | Programar a las 9:00 del siguiente día (o de hoy) |
  | Enviados solos hoy (Madrid) < `LimiteDiario` | Programar a las 9:00 de mañana |
  | ≥ 10 min desde el último automático y ≥ 15 min desde que quedó lista (margen, D2) | Programar a esa hora |
  | Lleva más de 24 h programado (pausas, días llenos) | AManual «Llevaba más de un día esperando» (D3) |

- **`Envio`**: `ProgramadoPara?` (UTC), `MotivoParada?` (≤ 500). `NuevoAutomatico(…)` = `Nuevo` con `Modo=Automatico`; `Programar(horaUtc)`, `PasarAManual(motivo)` (borra `ProgramadoPara`), `EditarCorreo` pasa a Manual si era automático; `EmpezarEnvio` igual. `EstadosQueOcupan` sin cambios.
- **`Preparacion`**: `EnviarSola` (bool, solo con canal Correo y `DestinoCorreo`).

### 3.3 Datos

Migración `EnvioAutomatico` con `MigracionConCopia`: tabla `AjustesEnvio` con la fila por defecto (apagado), columnas `Envios.ProgramadoPara`, `Envios.MotivoParada`, `Preparaciones.EnviarSola` (false). Índice `Envios(Modo, Estado, ProgramadoPara)` para el sondeo. Test de migración con datos de la F9 y la F10.

### 3.4 Servicios

- **`AjustesEnvioService`**: `ObtenerAsync` (con el desbloqueo: «3 de 5 envíos manuales», y por qué no se puede activar), `ActivarAsync(confirmacion)` (409 `AutomaticoNoDisponible` con el motivo si falta la prueba real, el correo o el desbloqueo; exige `confirmacion = "Activar el envío automático"`, el texto del segundo paso del diálogo, D1), `DesactivarAsync`, `PausarAsync`, `ReanudarAsync` (vuelve a mirar el correo), `CambiarLimiteAsync`.
- **`PreparacionesService.CrearAsync`**: acepta `enviarSola` y `destinoCorreo` (400 si falta o no vale; 409 `AutomaticoNoDisponible` si el Automático no está activo). Nunca se rellena el destino desde la oferta ni desde Claude.
- **`ServicioEnvioAutomatico`** (`BackgroundService`, cada 30 s con `IClock`; solo si esta API tiene `GuardiaCola`, como la cola de agentes; no se registra en Demo):
  1. Preparaciones Lista con `EnviarSola` y sin ningún envío → crea el borrador (refactor: el cuerpo de `EnviosService.CrearAsync` por correo pasa a un método interno que recibe el destino) y aplica `Evaluar`.
  2. Envíos `Automatico` en EsperaTuOk con `ProgramadoPara ≤ ahora` → `Evaluar` otra vez y, si `Enviar`, el núcleo de `ConfirmarAsync` (refactor a `EnviarAsync(id, hash, origen)`: el mismo `GuardiaEnvios`, idempotencia, relectura de PDF, `EmpezarEnvio`, Graph fuera de la transacción, desenlace). Uno por vuelta.
  3. Desenlace: Aceptado → `AnotarExito`, nota «Enviada sola por correo desde RadarEmpleo (modo automático)» y comentario del historial con el mismo texto; Rechazado → EsperaTuOk Manual con el error y `AnotarFallo`; Desconocido (SinConfirmar) → **pausa al momento** (D7); 401 → pausa «Hay que volver a conectar el correo».
  4. Todo con log (id, decisión, regla, código de Graph), nunca cuerpo, token ni adjuntos; destino enmascarado.
- **`AvisosEnvio`**: tras cada automático (Enviada, SinConfirmar) y cada pausa automática, un correo **a la propia cuenta conectada** por `IEnviadorCorreo`, en texto: «[RadarEmpleo] Enviada sola: {Puesto} – {Empresa}», para, asunto, adjuntos y la hora; sin adjuntos. No es un `Envio`; si falla, solo log (el envío ya está anotado). No sale con `SoloACuentaConectada` apagado a otra dirección: el destino lo pone el servidor.
- **`EnviosService.ConfirmarAsync`** (Eduardo pulsa «Enviar correo») con un borrador `PrimeraVez` → al salir, `PrimeroConfirmado=true`. **Aviso para el PR 5:** `AjustesEnvio.ConfirmarPrimero` no sabe de qué activación es el envío; al confirmar, el servicio solo lo llama si el borrador se creó después de `ActivadoEn` (o se le pasa `ActivadoEn` y lo comprueba él), para que un borrador de una activación anterior no desbloquee la nueva.
- **Radar**: `envios.md` sin cambio de formato (D11); el modo se ve en la ficha y en el historial.

### 3.5 Endpoints (los que cambian algo: `[SoloPc]` + JSON, como la F9)

| Método y ruta | Filtros | Respuesta |
|---|---|---|
| `GET /api/ajustes/envio` | ninguno (el móvil lo ve) | `AjustesEnvioDto` {activo, pausado, motivoPausa, limiteDiario, horario, enviadosHoy, proximo?, desbloqueo {hechos, necesarios}, disponible, motivoNoDisponible?, primeroConfirmado, puede*} |
| `POST /api/ajustes/envio/activar` `{confirmacion}` | SoloPc + CorreoActivado + JSON | 200 · 400 sin la frase · 409 `AutomaticoNoDisponible` |
| `POST /api/ajustes/envio/desactivar` | SoloPc | 200 (los programados pasan a Manual con «Has apagado el envío automático») |
| `POST /api/ajustes/envio/pausar` | SoloPc **o móvil vinculado** (D5) | 200, idempotente |
| `POST /api/ajustes/envio/reanudar` | SoloPc | 200 · 409 si el motivo de la pausa sigue (correo caducado, tope) |
| `PUT /api/ajustes/envio/limite` `{limiteDiario}` | SoloPc + JSON | 200 · 400 fuera de 1-5 |
| `POST /api/envios/{id}/a-manual` | SoloPc | 200 (Automatico → Manual, «Lo has pasado a manual») · 409 si ya no espera |
| `POST /api/candidaturas/{id}/preparaciones` | (ya existe) | + `enviarSola`, `destinoCorreo` |
| `GET /api/panel/hoy` | ninguno | + `automatico` {estado, enviadosHoy, limite, proximo?} y, en `esperanTuOk` (F12 PR 4), `programadoPara` y `motivoParada` |

`EnvioDto` gana `modo`, `programadoPara`, `motivoParada`, `puedePasarAManual`.

### 3.6 Front (Angular, señales, Tailwind, como `envios/` y `correo/`)

- **Ajustes, bloque «Envío automático»** (sustituye a la línea «Aquí llegarán…»): apagado/activo/en pausa con su motivo; si no está disponible, por qué y el progreso («3 de 5 envíos manuales»); «Activar» abre un diálogo de dos pasos: (1) las reglas en frases cortas (solo correo, solo las que tú marcas, 3 al día, 9-21 h, 15 min para cancelar, el primero lo confirmas tú); (2) «Activar el envío automático» como botón de confirmación final. Límite diario (1-5), «Pausar»/«Reanudar», «Apagar». En el móvil: estado y «Pausar».
- **Diálogo de preparar**: con el Automático activo, casilla «Enviar sola al terminar» y campo «Para» (obligatorio con la casilla, validado como en la F9); texto: «Si el CV y la carta salen bien, el correo saldrá solo. Podrás pararlo antes.»
- **Panel del envío (ficha)**: programado → «Saldrá sola a las HH:MM» con «No la envíes sola» y «Revisar y enviar ahora»; Manual con `motivoParada` → «No ha salido sola: …» encima del borrador de siempre; `PrimeraVez` → «Es el primer envío automático: revísalo y envíalo tú»; Enviada sola → sello con «(automático)».
- **Inicio**: en «Esperan tu OK» (F12 PR 8), las programadas con su hora; arriba del lado, estado del Automático («Activo · 1 de 3 hoy · próxima 10:40») con un botón **«Pausar»** grande y visible; en pausa, el motivo y «Reanudar» (solo PC).
- Textos según `textos-sin-sobreexplicar`: frases cortas, sin jerga («enviar sola», nunca «modo Automatico»).

### 3.7 Seguridad: cómo no enviar nada sin querer

1. **Dos interruptores**: `Envio:AutomaticoPermitido` en `appsettings.Local.json` (false por defecto, siempre false en Demo y en `FabricaApi` salvo los tests que lo prueban) y `AjustesEnvio.Activo`.
2. **No se puede activar** sin la prueba real de la F9 (`SoloACuentaConectada=false`), sin el correo conectado ni sin 5 envíos manuales a otras direcciones.
3. **Eduardo elige cada oferta** (`EnviarSola` en la preparación) y **escribe el destino**; nada sale de la oferta, de Claude ni de un correo anterior.
4. **Texto sin IA**: asunto y cuerpo de `PlantillaCorreo`; adjuntos, los PDF revisados con su hash.
5. **Margen de 15 min** y aviso en Inicio antes de salir; el primero de cada activación espera el OK.
6. **Todo se vuelve a comprobar justo antes de mandar** (estado, pausa, hash, PDF, candidatura en Preparada) dentro de `GuardiaEnvios`; con la concurrencia de `Estado`, editar o descartar a la vez gana sobre el envío.
7. **Topes**: 3 al día (hasta 5), 10 min entre envíos, 9-21 h, nada a la misma empresa en 30 días ni a la misma oferta.
8. **Pausa** manual (PC y móvil) y automática (2 rechazos seguidos, cualquier SinConfirmar, token caducado, tope de gasto). Nunca se reintenta solo; SinConfirmar nunca se reenvía.
9. **Una sola API** manda (la que tiene `GuardiaCola`); al arrancar, Enviando → SinConfirmar como en la F9, y pausa.
10. **Tests**: ninguno sale a Graph (falsos en `FabricaApi`); reloj falso para horarios y cambios de hora.

## 4. Reparto en PR

Reglas comunes de las F7b-F13: ≤ ~900 líneas añadidas por PR; cada commit compila y deja en verde `dotnet test`, `ng test` y `prettier --check`; **ningún test sale a Graph, a Microsoft ni lanza `claude`** (`EnviadorCorreoFalso`, `ConexionCorreoFalsa`, `EjecutorClaudeFalso`, reloj falso); lo que solo vaya en Windows, con `FactSoloWindows`; el comprobador de datos personales en verde (fixtures con empresas inventadas y dominios `.example`).

| # | Rama | Qué incluye | Archivos principales | Líneas (código / tests) | Depende de | Agente | Aceptación |
|---|---|---|---|---|---|---|---|
| 0 | `f11-plan` | Este plan | `docs/planes/F11-PLAN.md` | documentación | — | arquitecto | Aprobado por Eduardo; después, `PLAN-AMPLIACION.md` (fila F11) y `DECISIONES.md` |
| 1 | `f11-1-reglas` | `AjustesEnvio`, `ContextoAutomatico`, `DecisionAutomatica`, `ReglasEnvioAutomatico` | `Domain/AjustesEnvio.cs`, `Domain/ReglasEnvioAutomatico.cs`, `ReglasEnvioAutomaticoTests`, `AjustesEnvioTests` | 320 / 600 | — | desarrollador-dotnet (+ revisor) | Un test por fila de la tabla 3.2 (pasa y falla); varios motivos a la vez; 20:55 con 10 min de separación → mañana 9:00; cambio de hora de marzo y octubre; 2 fallos seguidos pausan; límite fuera de 1-5 |
| 2 | `f11-2-datos` | Migración, `Envio.ProgramadoPara/MotivoParada`, `NuevoAutomatico`, `Programar`, `PasarAManual`, `EditarCorreo` pasa a Manual, `Preparacion.EnviarSola` | `Domain/Envios.cs`, `Domain/Preparaciones.cs`, `Data/AppDbContext.cs`, migración, `MigracionEnvioAutomaticoTests`, `EnviosDominioTests` | 220 / 350 | 1 | desarrollador-dotnet | Migra con datos de la F9 y la F10 (borradores, LoTerminasTu); la fila de ajustes nace apagada; transiciones válidas e inválidas |
| 3 | `f11-3-ajustes-api` | `AjustesEnvioService`, `AjustesController` (3.5 menos `a-manual`), `Envio:AutomaticoPermitido`, desbloqueo, Demo apagada, pausar desde el móvil | `Services/AjustesEnvioService.cs`, `Api/Controllers/AjustesController.cs`, `Contratos/AjustesEnvio.cs`, `Configuracion/*`, `Program.cs`, tests de servicio y API | 380 / 480 | 2 | desarrollador-dotnet (+ auditor-seguridad) | Activar sin la frase → 400; con `SoloACuentaConectada=true`, sin correo o con 4 manuales → 409 con el motivo; los envíos a la propia cuenta no cuentan; remoto: GET 200, pausar 200 con token de móvil, el resto 403; Demo → 403 |
| 4 | `f11-4-programar` | `PreparacionesService` con `enviarSola`/`destinoCorreo`; primera mitad de `ServicioEnvioAutomatico` (crear el borrador y evaluarlo); refactor del `CrearAsync` por correo; `POST /envios/{id}/a-manual`; `EnvioDto` ampliado | `PreparacionesService.cs`, `EnviosService.cs`, `Services/Correo/ServicioEnvioAutomatico.cs`, `EnviosController.cs`, tests | 400 / 480 | 2, 3 | desarrollador-dotnet | Preparación Lista con `EnviarSola` → un borrador Automatico programado a +15 min; con encaje TiroLargo, dudas o «revisar a mano» → Manual con el motivo; dos vueltas del servicio no crean dos; descartado no se vuelve a crear; ConFallos/Usar igualmente nunca |
| 5 | `f11-5-enviar-solo` | Segunda mitad del servicio: evaluar a su hora, núcleo compartido con `ConfirmarAsync`, desenlaces, pausa automática, `PrimeroConfirmado`, `AvisosEnvio`, recuperación al arrancar con pausa | `EnviosService.cs`, `ServicioEnvioAutomatico.cs`, `Services/Correo/AvisosEnvio.cs`, `Program.cs`, tests con reloj y enviador falsos | 450 / 600 | 4 | desarrollador-dotnet (+ auditor-seguridad y revisor) | Con el falso: sale a su hora y uno solo (también con dos vueltas y un «Enviar ahora» a la vez); en pausa no sale y al reanudar sí; editar entre medias → Manual y no sale; PDF cambiado → Manual; 4.º del día → mañana 9:00; Rechazado ×2 → pausa; SinConfirmar → pausa; aviso a la propia cuenta y nunca a otra; sin `GuardiaCola` no hace nada |
| 6 | `f11-6-panel-api` | `automatico` en `/panel/hoy`; `programadoPara` y `motivoParada` en `esperanTuOk` | `RecordatoriosService.cs`, `Contratos/PanelHoyDto…`, tests | 120 / 180 | 3; F12 PR 4 | desarrollador-dotnet | El panel dice activo/pausa/apagado, «1 de 3» y la próxima hora (Madrid) |
| 7 | `f11-7-ajustes-web` | Bloque «Envío automático» con el diálogo de dos pasos, límite, pausar, reanudar y apagar; móvil solo estado y pausar | `ajustes/components/bloque-envio-automatico/*`, `envios/services/ajustes-envio.service.ts`, `ajustes-page/*`, `docs/DISENO.md`, specs | 420 / 420 | 3 (contrato) | desarrollador-angular, luego disenador-ui y experto-ux | Specs de cada estado; no se activa sin el segundo paso; textos sin jerga; teclado y lector de pantalla |
| 8 | `f11-8-ficha-web` | Casilla y «Para» en el diálogo de preparar; estados del panel del envío (programado, motivo, primera vez, enviada sola) | `preparaciones/components/dialogo-preparar/*`, `envios/components/panel-envio/*`, `textos-envio.ts`, specs | 380 / 400 | 4 | desarrollador-angular, luego disenador-ui y experto-ux | Sin Automático activo no sale la casilla; «Para» obligatorio con ella; «No la envíes sola» la pasa a Manual; en el móvil, lectura |
| 9 | `f11-9-inicio-web` | Estado del Automático y «Pausar» en Inicio; programadas en «Esperan tu OK» | `hoy/*`, specs | 280 / 300 | 6, 7; F12 PR 8 | desarrollador-angular, luego disenador-ui | «Pausar» visible sin desplazarse en el PC; en pausa, el motivo |
| 10 | `f11-10-demo` | Un envío «Enviada sola» y uno programado en el sembrador; Automático apagado en Demo | `Services/Demo/SembradorEnviosDemo.cs`, tests | 80 / 100 | 5 | desarrollador-dotnet | La demo lo enseña sin botones; el servicio no se registra en Demo |
| 11 | `f11-11-cierre` | Prueba en vivo con el correo falso (apartado 7), y la real si Eduardo la aprueba; cierre de este plan, `PLAN-AMPLIACION.md`, `DECISIONES.md`, README | docs | documentación | todos; prueba real de la F9 | arquitecto, tester | Apartado 7 en verde |

Total ~3.050 líneas de código y ~3.900 de tests: **2,5 días** (1,5 en el plan de noviembre, que no contaba Ajustes, Inicio ni el aviso).

## 5. Tandas en paralelo

1. **Tanda 1:** PR 1 (reglas); F12 PR 4 (API de «Esperan tu OK») si no está; **Eduardo: la prueba real de la F9** (Entra, correo a sí mismo) en cuanto pueda.
2. **Tanda 2:** PR 2 (datos), después PR 3 y PR 4 en paralelo (el 4 empieza con el contrato del 3).
3. **Tanda 3:** PR 5 (enviar solo); PR 7 y PR 8 con el contrato de los PR 3 y 4; F12 PR 8 si no está.
4. **Tanda 4:** PR 6, PR 9 y PR 10.
5. **Tanda 5:** PR 11. La parte real, solo con la F9 cerrada, `SoloACuentaConectada=false` aprobado y su OK.

Si hay que recortar: PR 10 (demo) y el límite editable (queda en 3 fijo).

## 6. Decisiones para Eduardo

| # | Decisión | Opciones | Recomendada |
|---|---|---|---|
| D1 | «Doble confirmación» | (a) diálogo de activar en dos pasos; (b) además, **el primer envío de cada activación espera tu OK** («ensayo»); (c) escribir una palabra para activar | **(a) + (b)**: ves uno de verdad antes de soltarlo, y cada vez que lo enciendes de nuevo |
| D2 | Margen para arrepentirse | (a) sale en cuanto está lista; (b) **15 min de margen** con aviso en Inicio; (c) 60 min | **(b)**: suficiente para verlo y pulsar «No la envíes sola», sin retrasar el día |
| D3 | Fuera de horario, límite del día o 10 min de separación | (a) pasa a Manual; (b) **espera y sale en la siguiente franja**; si lleva más de 24 h esperando, pasa a Manual | **(b)**: el plan dice «si falla una regla, a Manual», pero el horario y el límite no dicen nada malo del envío |
| D4 | Qué cuenta para el desbloqueo (5 manuales) | (a) cualquier correo Enviada; (b) **manuales Enviada (Outlook lo aceptó o «Sí, salió») a una dirección que no es la tuya** | **(b)**: las pruebas a ti mismo no demuestran nada |
| D5 | Pausar desde el móvil | (a) no (decisión 16: el móvil solo ve); (b) **solo «Pausar»** desde el móvil; reanudar y activar, en el PC | **(b)**: pausar nunca envía nada y es justo lo que querrías hacer fuera de casa |
| D6 | De dónde sale la dirección | (a) **la escribes tú al preparar**, obligatoria; (b) la del último envío a la empresa; (c) la que encuentre Claude en la oferta | **(a)**: (b) choca con «nada a la misma empresa en 30 días» y (c) abre la puerta a una oferta con instrucciones escondidas |
| D7 | Qué pausa sola | (a) 2 fallos seguidos (noviembre); (b) **2 rechazos seguidos o un solo «sin confirmar»**, correo caducado o tope de gasto | **(b)**: un «no se sabe si salió» es motivo de parar ya |
| D8 | Cambiar el tope diario de gasto desde Ajustes (la línea de Ajustes lo promete) | (a) en la F11; (b) **fuera**: el envío por correo no gasta Claude | **(b)**, en una mejora aparte; se mantiene «al llegar al tope, pausa» |
| D9 | «Casilla de privacidad imprescindible» como permiso permanente (pendiente desde el 06/11) | (a) decidir ahora; (b) **aplazar a la F10c** | **(b)**: el correo no tiene casillas; solo afecta a portales |
| D10 | Qué se puede cambiar en Ajustes | (a) límite, separación y horario; (b) **solo el límite diario (1-5)**; horario 9-21 y 10 min fijos | **(b)**: menos que revisar y nada que poner por error a las 3 de la mañana |
| D11 | Marcar los automáticos en `radar\envios.md` | (a) columna nueva; (b) **sin cambiar el formato**: se ve en la ficha, el historial y el aviso | **(b)**: `/empleo` lee esa tabla |
| D12 | Interruptor también en la configuración (`Envio:AutomaticoPermitido`, false por defecto) | (a) **sí**; (b) solo el de Ajustes | **(a)**: un clic en la web nunca basta para encender algo que envía |
| D13 | Prueba real | (a) **en vivo con el correo falso** (apartado 7) y, con tu OK y la F9 cerrada, el ensayo (D1 b) y un automático a una oferta que elijas tú; (b) solo con el falso | **(a)** |

## 7. Riesgos

| Riesgo | Mitigación |
|---|---|
| **Enviar algo sin querer** (el peor) | Las 10 capas de 3.7; el envío automático es un borrador de la F9 con hora; editar lo pasa a Manual; todo se vuelve a comprobar a su hora |
| Destino equivocado (una errata, la empresa equivocada) | Lo escribes tú, validado; se ve en la ficha e Inicio durante el margen; el aviso lo repite; nada a la misma empresa en 30 días |
| Adjuntar un CV distinto del revisado | Hash de los PDF al programar y al enviar (`LectorAdjuntos`, sin TOCTOU); cambiado → Manual |
| CV o carta con fallos | Solo veredicto Lista, sin dudas, sin «revisar a mano», sin «Usarla igualmente» |
| Doble envío | Índice único, `GuardiaEnvios`, idempotencia por hash, concurrencia en `Estado`, una sola API con `GuardiaCola`, SinConfirmar nunca se reenvía |
| La app se cierra a mitad | Enviando → SinConfirmar al arrancar (F9) y pausa; los programados se vuelven a evaluar |
| Inyección desde la oferta | No hay IA en el correo; destino escrito por ti; la oferta no aporta nada al mensaje |
| Outlook limita o marca la cuenta | 3 al día, 10 min, horario; un rechazo no se reintenta; dos pausan |
| Horas y cambios de hora | `Fechas` de Madrid y tests con reloj falso en marzo y octubre |
| El servicio en segundo plano en tests, Demo o una instancia de prueba | No se registra en Demo; `AutomaticoPermitido=false` por defecto; `Proveedor=Falso` solo con BD temporal |
| Se activa antes de la prueba real de la F9 | 409 mientras `SoloACuentaConectada=true` |
| «Esperan tu OK» de la F12 sin hacer | Tanda 1 lo adelanta; sin él, el PR 9 se queda en el bloque de estado |
| Tope de 900 líneas | Reglas, datos, ajustes, programar, enviar, panel y tres front por separado |

## 8. Cómo comprobarlo (sin enviar nada real)

- **CI** en verde (`backend`, `web`, `datos-personales`, `docker`); ninguna petición a Graph ni a Microsoft en los tests.
- **En vivo con el correo falso** (puertos asignados, procesos ocultos, BD y Curriculum temporales copiados de `datos-ejemplo`, `Correo:Proveedor=Falso`, `Envio:AutomaticoPermitido=true`, ejecutor de Claude falso, `Correo:SoloACuentaConectada=false` solo en esa instancia):
  1. Ajustes dice «0 de 5»; tras sembrar 5 envíos manuales Enviada a direcciones `.example`, deja activar, y solo tras el segundo paso.
  2. Preparar con «Enviar sola» a `rrhh@empresa-prueba.example`: queda programada a +15 min y se ve en Inicio y en la ficha; «No la envíes sola» la pasa a Manual.
  3. Primera tras activar: espera tu OK («ensayo»); tras enviarla tú, la siguiente sale sola a su hora: Enviada, +7, nota «(modo automático)», línea en `envios.md`, `ofertas-enviadas.md` con el mismo hash y el aviso en el enviador falso dirigido a la cuenta conectada.
  4. Dos programadas: «Pausar» tras la primera y la segunda no sale; «Reanudar» y sale.
  5. El falso contesta «desconocido»: SinConfirmar y pausa con el motivo; dos rechazos seguidos: pausa.
  6. Con encaje TiroLargo, una duda del redactor o «Usarla igualmente»: Manual con el motivo, nunca sola.
  7. Desde el móvil (o el remoto): se ve el estado y solo se puede pausar.
  8. Recoger: parar procesos, comprobar puertos libres y borrar las carpetas temporales.
- **Prueba real (D13, con tu OK y la F9 cerrada):** en tu app, activar; el ensayo lo envías tú; el siguiente, a una oferta que elijas, sale solo y te llega el aviso.
