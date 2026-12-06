# Plan F9 «Enviar candidatura por correo» (modo Manual)

Plan del arquitecto del 04/12/2026, aprobado por Eduardo el mismo día (decisiones D1-D12, apartado 5). Sigue a `PLAN-AMPLIACION.md`, apartado 4. **Estado:** el código está cerrado (apartado 7); falta la prueba real (apartado 4).

## Resumen

Desde la ficha de una candidatura **Preparada** con su preparación **Lista**, «Enviar por correo» crea un borrador de `Envio` con la vista previa (para, asunto y cuerpo editables, y los PDF de la preparación como adjuntos) y su `hashResumen`. Solo «Enviar correo» (`POST /api/envios/{id}/confirmar {hashResumen}`) lo manda, con C# y Microsoft Graph (`POST /me/sendMail`), desde la cuenta Outlook.com que Eduardo conecta una vez en Ajustes con el código de dispositivo (MSAL, token cifrado con DPAPI). Al salir: `Envio` Enviada, candidatura Enviada con seguimiento a +7, nota en la ficha y `radar\envios.md` regenerado. Sin IA, sin coste de Claude y sin envíos reales en los tests.

---

## 2. Diseño técnico

### 2.1 Dominio (`src/RadarEmpleo.Domain/Envios.cs`, puro, sin BD ni reloj)

- `enum ModoEnvio { Manual, Automatico }`: en la F9 siempre `Manual` (hueco de la F11).
- `enum EstadoEnvio` con **todos** los del plan (se guardan como texto; así el filtro del índice no cambia en la F10): `Comprobando, Rellenando, EsperaTuOk, Enviando, Enviada, NecesitaTuAyuda, LoTerminasTu, SinConfirmar, Cancelada, Fallido, OfertaCerrada`. La F9 solo usa:
  ```
  (nuevo) → EsperaTuOk ─confirmar→ Enviando → Enviada                 (Graph 202)
                                    Enviando → EsperaTuOk + Error        (rechazo seguro: no salió)
                                    Enviando → SinConfirmar              (no se sabe, o la API se cerró)
  EsperaTuOk → Cancelada ;  SinConfirmar → Enviada («Sí, salió») | Fallido («No salió»)
  ```
- `class Envio`: `Id, CandidaturaId, PreparacionId, Canal, Modo, Estado (private set), Destino (254), Asunto (150), Cuerpo (5000), AdjuntosJson, HashResumen (64 hex), CuentaRemitente (254, la cuenta conectada al hacer o editar la vista previa: «De»; entra en el hash), FechaAlta, FechaEstado, ConfirmadoEn?, FechaEnvio?, TextoConfirmacion?, Error? (1000)`. Lo que solo usan los portales (`ResumenJson, ConsentimientosJson, SesionClaude, UrlFinal, MotivoParada, CosteUsd`) **llega en la F10** con su migración: nada de columnas muertas. Métodos: `Nuevo(…, de, …)`, `EditarCorreo(de, …)` (borra el `Error` de un rechazo), `EmpezarEnvio(cuentaConectada)` (si no es `CuentaRemitente` → 409 `CuentaCambiada`), `MarcarEnviada`, `Rechazar(error)`, `DejarSinConfirmar(motivo)`, `Cancelar`, `ConfirmarQueSalio`, `ConfirmarQueNoSalio`; cualquier otra transición lanza `ReglaNegocioException` con su código. `EstadosQueOcupan = [Rellenando, EsperaTuOk, Enviando, Enviada, SinConfirmar]` (D4).
- `static class CodigosEnvio` (los `codigo` de los 409):

  | Código | Cuándo |
  |---|---|
  | `EnvioActivo` (+ `envioActivoId`) | Ya hay un envío abierto, enviado o sin confirmar para la candidatura (el front lo abre) |
  | `YaEnviada` | La candidatura ya está en Enviada o más allá |
  | `CandidaturaNoPreparada` | No está en Preparada |
  | `SinPreparacionLista` | No hay preparación Lista |
  | `PreparacionActiva` | Hay una preparación trabajando (se reutiliza el de la F8) |
  | `SinAdjuntos` | Ningún PDF vigente de la preparación, o no está en disco |
  | `AdjuntoCambiado` | El SHA-256 del PDF en disco no es el `HashSha256` que dejó la revisión |
  | `AdjuntosDemasiadoGrandes` | Más de 2,5 MB en total |
  | `ResumenCambiado` | El `hashResumen` mandado no es el actual (otra pestaña, PDF cambiado): el front recarga la vista previa |
  | `EnvioNoEditable` / `EnvioNoConfirmable` | Editar o confirmar fuera de EsperaTuOk (salvo la idempotencia de 2.4) |
  | `CorreoSinConfigurar` | Falta `Correo:ClientId` |
  | `CorreoNoConectado` | Sin cuenta o token caducado: «Conecta tu correo en Ajustes» |
  | `DestinoNoPermitido` | Con `Correo:SoloACuentaConectada=true`, un destino que no es la cuenta conectada |
  | `CuentaCambiada` | La cuenta conectada al confirmar no es la que se vio en la vista previa (se reconectó otra): el front recarga la vista previa |
  | `CorreoEnMarcha` | *Añadido en el cierre.* Pasar la candidatura a Enviada a mano (`POST /candidaturas/{id}/estado`: «Marcar enviada», «Mover a…» o arrastrando en el tablero; al importar el registro, la fila sale como conflicto y, si el correo llega entre medias, el mismo 409) con un correo en EsperaTuOk («Hay un correo sin enviar para esta candidatura: ábrelo en la ficha y envíalo o descártalo.») o en Enviando o SinConfirmar («Antes, di en la ficha de la candidatura si el correo salió o no.»). Sin extensiones. El paso a Enviada del propio envío no pasa por ahí |

- `static class ReglasEnvio` (pura, con tests): `Comprobar(candidatura, preparaciones, envios)` lanza con su código y devuelve la última preparación Lista; `AvisoMismaEmpresa(candidatura, candidaturasDeLaEmpresa, envios, ahora)` da un aviso (no bloquea) si a la misma empresa se le envió otra candidatura hace menos de 30 días, a mano (`Candidatura.FechaEnvio`) o por correo (Envio Enviada o SinConfirmar).
- `static class ValidacionCorreo` (pura): **Para**: una sola dirección; `MailAddress` + regla propia (`local@dominio.tld` sin espacios, `<>`, `,`, `;`, `:`, comillas, paréntesis ni corchetes), ≤254, sin nombre visible, sin controles, invisibles ni bidi (`Textos`), guardada en minúsculas y sin espacios alrededor. **Asunto**: 1-150, sin `\r`, `\n`, controles, invisibles ni bidi. **Cuerpo**: 1-5000, `\r\n`→`\n`, sin controles salvo `\n` y `\t`. Cada fallo → `ValidacionException` con su campo (400).
- `static class ResumenEnvio.Hash(de, destino, asunto, cuerpo, adjuntos[{documentoId, nombre, bytes, sha256}])`: SHA-256 hex de un JSON canónico `{de, para, asunto, cuerpo, adjuntos}` (orden fijo, cuenta y destino en minúsculas, cuerpo normalizado, adjuntos por `documentoId`; el nombre de cada adjunto, un `.pdf` sin carpetas ni controles). **No lleva `envioId` ni `candidaturaId`**: la confirmación ya va por id y así se calcula antes de guardar. Lo usan crear, editar y confirmar.
- `static class PlantillaCorreo.Proponer(puesto, empresa, nombreRemitente, conCarta)` (pura): asunto «Candidatura: {Puesto} – {Nombre}»; cuerpo corto y neutro («Hola: Os escribo para presentar mi candidatura al puesto de {Puesto} en {Empresa}. Adjunto mi CV{ y mi carta de presentación}. Quedo a vuestra disposición. Un saludo, {Nombre}»). `Nombre` = el `displayName` de la cuenta conectada (User.Read). D1.

### 2.2 Datos y migración (`AppDbContext`, migración `Envios`)

- Tabla `Envios`: enums como texto (20); `Estado` como **token de concurrencia** (igual que Preparaciones); FK a Candidatura **Cascade**; FK a Preparacion **NoAction** (cambio tras la revisión de A2: con Restrict SQLite comprueba fila a fila y la cascada desde Candidatura fallaría si una migración futura reconstruye `Preparaciones`; con NoAction se comprueba al final de la sentencia y una preparación con envíos sigue sin poder borrarse); `Estado` y `HashResumen` como tokens de concurrencia (A2: editar no cambia el estado); índice por `CandidaturaId`; **índice único filtrado** `IX_Envios_CandidaturaId_Ocupa` con `"Estado" IN ('Rellenando','EsperaTuOk','Enviando','Enviada','SinConfirmar')`. Dos peticiones a la vez → `DbUpdateException` única → el servicio la traduce a 409 `EnvioActivo`.
- La migración solo crea la tabla; se aplica con `MigracionConCopia`. `MigracionEnviosTests`: BD con la migración anterior y datos → migra → el índice rechaza un segundo envío que ocupa y admite uno Cancelado.

### 2.3 Correo: interfaces, MSAL, Graph y falsos (`src/RadarEmpleo.Services/Correo/`)

- `OpcionesCorreo` (sección `Correo`): `ClientId` (vacío = sin configurar), `Autoridad` = `https://login.microsoftonline.com/consumers`, `CarpetaToken` = `%LOCALAPPDATA%\RadarEmpleo\correo` (configurable: la prueba y los tests usan una temporal), `Proveedor` = `Graph|Falso`, `SoloACuentaConectada` (true hasta pasar la prueba real, D9), `MaximoAdjuntosBytes` = 2,5 MB, `TiempoEnvio` = 60 s.
- **`IConexionCorreo`** (singleton):
  - `Estado()` → `Sin configurar | Desconectado | Conectando{codigo, url, expiraEnUtc} | Conectado{cuenta, nombre} | Caducado | Error{motivo}`.
  - `EmpezarAsync()`: lanza en segundo plano `AcquireTokenWithDeviceCode(["Mail.Send","User.Read"], callback)` y vuelve en cuanto MSAL da el código (si ya estaba Conectando, devuelve el mismo: idempotente). Al terminar, `GET /me` para `displayName` y `mail`/`userPrincipalName`, que se guardan en `cuenta.json` junto a la caché.
  - `CancelarAsync()`; `DesconectarAsync()` (quita las cuentas de MSAL y borra la caché y `cuenta.json`).
  - `TokenAsync(ct)`: `AcquireTokenSilent`; con `MsalUiRequiredException` → `Caducado` y 409 `CorreoNoConectado`.
  - **`ConexionCorreoMsal`**: `PublicClientApplicationBuilder.Create(ClientId).WithAuthority(Autoridad).WithDefaultRedirectUri()`; caché con `MsalCacheHelper` (`StorageCreationPropertiesBuilder("msal.cache", CarpetaToken)`), que en Windows **cifra con DPAPI** (usuario actual) y bloquea entre procesos. Nunca se escribe en el log el token ni el código.
  - **`ConexionCorreoFalsa`**: estados que manejan los tests (código fijo «ABCD-1234», conectar al momento o tras una señal, caducar, error).
- **`IEnviadorCorreo`** (sin estado): `EnviarAsync(MensajeCorreo, string tokenAcceso, ct)` → `Aceptado | Rechazado{motivo, reconectar} | Desconocido{motivo}`. Recibe el token como parámetro: **no depende de la conexión** y se puede hacer en paralelo.
  - **`EnviadorGraph`** (`HttpClient` de `IHttpClientFactory`, base `https://graph.microsoft.com/v1.0/`, sin seguir redirecciones): `POST me/sendMail` con `{message:{subject, body:{contentType:"Text", content}, toRecipients:[{emailAddress:{address}}], attachments:[{"@odata.type":"#microsoft.graph.fileAttachment", name, contentType:"application/pdf", contentBytes}], internetMessageHeaders:[{name:"X-RadarEmpleo-Envio", value:"<id>"}]}, saveToSentItems:true}`. Cuerpo en **texto, nunca HTML**; sin CC/CCO/ReplyTo (no existen en el modelo). Clasificación:
    - 202 → Aceptado.
    - 400, 403, 404, 413, 415 → Rechazado (no salió); 401 → Rechazado con `reconectar`; 429/503 con `Retry-After` → Rechazado («Outlook pide esperar N min»).
    - `HttpRequestException` con `HttpRequestError.NameResolutionError` o `ConnectionError` (no llegó a conectar) → Rechazado («Sin conexión»).
    - Otros 5xx, tiempo agotado o conexión cortada después de mandar → **Desconocido** (nunca se reintenta solo).
  - **`EnviadorCorreoFalso`**: guarda los mensajes en memoria para los tests y devuelve lo que se le diga (Aceptado, Rechazado, Desconocido, con retraso para probar el doble clic).
- Selección en `Program.cs` (como `ConfiguracionAgentes`): `Proveedor=Falso` solo con BD temporal (reusar `ExigirFalsoPermitido`); `Graph` solo en modo Local y con `ClientId`. En Demo los filtros ya dan 403. `FabricaApi` usa siempre los falsos y una `CarpetaToken` temporal: **ningún test sale a Graph ni a login.microsoftonline.com**. Los de `EnviadorGraph`, con un `HttpMessageHandler` falso (JSON exacto, clasificación, sin redirecciones). Si se prueba la caché DPAPI real, con `FactSoloWindows` (en ubuntu `MsalCacheHelper` pediría libsecret).

### 2.4 Servicio de envíos (`Services/EnviosService.cs` + `Services/Correo/LectorAdjuntos.cs`)

- **`LectorAdjuntos.Leer(documentos)`**: de los Documentos con `Tipo` CV o Carta, `Vigente`, `Origen = Preparacion` y `PreparacionId` = la del envío: `RutaSegura.Resolver` dentro de Curriculum **y** dentro de `Candidaturas/<CarpetaSemana de la preparación>/`; extensión `.pdf`; abre con `FileShare.Read` y `ComprobarAbierto`; empieza por `%PDF-`; tamaño ≤ máximo; SHA-256 **de los mismos bytes que se mandan** (sin TOCTOU) comparado con `Documento.HashSha256` → `AdjuntoCambiado`. Nombre del adjunto = `NombreArchivo` (sin ruta ni controles). Máximo 2. El cliente **nunca manda rutas**: solo puede quitar la carta (lista de `documentoId` de esa preparación).
- **`CrearAsync(candidaturaId)`**: `ReglasEnvio.Comprobar` → última preparación Lista → adjuntos → `Destino` = el del último envío a esa empresa, o `Preparacion.DestinoCorreo`, o vacío (D2) → `PlantillaCorreo` → `Envio.Nuevo` en EsperaTuOk con su hash. Si ya hay uno que ocupa → 409 `EnvioActivo` con `envioActivoId`.
- **Preparación del envío (tras la revisión de A2):** la preparación de un envío (al crear, editar, releer adjuntos o confirmar) se carga **siempre filtrando también por `CandidaturaId`** (`p.Id == envio.PreparacionId && p.CandidaturaId == envio.CandidaturaId`), nunca solo por id; la FK no impide que un envío apunte a la preparación de otra candidatura. Test: un envío cuya `PreparacionId` es de otra candidatura no lee sus adjuntos ni se envía (409 `SinPreparacionLista`, sin tocar nada).
- **`EditarAsync(id, {para, asunto, cuerpo, adjuntosIds, hashResumen})`**: exige EsperaTuOk y el hash actual (si no, `ResumenCambiado`), valida, relee adjuntos, guarda y devuelve el hash nuevo. El `Destino` vacío se admite en el borrador, no al confirmar.
- **`ConfirmarAsync(id, hashResumen)`**, con un `SemaphoreSlim(1)` en un singleton `GuardiaEnvios` (un envío a la vez en todo el proceso):
  1. Carga. **Idempotencia**: si está en Enviando, Enviada o SinConfirmar **y** su `HashResumen` es el mandado → 200 con el estado actual, sin mandar nada (doble clic, reintento del navegador). Si no está en EsperaTuOk → `EnvioNoConfirmable`.
  2. Recalcula el hash con lo guardado y los PDF releídos → si no coincide, `AdjuntoCambiado` o `ResumenCambiado`.
  3. Destino vacío → 400; `SoloACuentaConectada` y destino distinto de la cuenta → `DestinoNoPermitido`.
  4. `TokenAsync` **antes** de tocar el estado (sin token → 409 `CorreoNoConectado`; sigue en EsperaTuOk).
  5. `EmpezarEnvio(cuenta del token)` (Enviando, `ConfirmadoEn`; si la cuenta no es la `CuentaRemitente` de la vista previa, 409 `CuentaCambiada` y sigue en EsperaTuOk). **Para el servicio:** (a) la cuenta que se pasa a `EmpezarEnvio` sale del **mismo** `TokenCorreo` (`.Cuenta`) con el que luego se llama a `IEnviadorCorreo`, nunca de otra lectura del estado de la conexión; (b) sin cuenta conectada (sin token) el servicio da su propio 409 `CorreoNoConectado` (punto 4) **antes** de llamar al dominio, así `CuentaCambiada` solo significa «hay otra cuenta»; (c) ante `CuentaCambiada`, el front lo explica y ofrece volver a guardar la vista previa (`PUT /envios/{id}/correo` con lo que hay, que pone la cuenta actual en «De» y da un `hashResumen` nuevo) antes de pulsar otra vez «Enviar correo» y `SaveChanges`: la concurrencia sobre `Estado` hace que de dos peticiones simultáneas solo pase una; la otra recarga y responde como en el punto 1.
  6. `IEnviadorCorreo.EnviarAsync` con los bytes del punto 2.
  7. Aceptado → en **una transacción**: `MarcarEnviada` (`FechaEnvio`, `TextoConfirmacion` «Outlook aceptó el correo»), `candidatura.CambiarEstado(Enviada, ahora, Origen.Agente, comentario: "Enviada por correo desde RadarEmpleo")` (con el seguimiento a +7) y una `Nota` (para, asunto, adjuntos). Después, fuera de la transacción, `IExportadorRadar.ExportarAsync()` (candidaturas.md y envios.md). Rechazado → vuelve a EsperaTuOk con `Error` (se puede volver a pulsar). Desconocido → SinConfirmar con el motivo.
  8. 200 con el `EnvioDto` final.
- **`YaEnviadaAsync`** (SinConfirmar → Enviada, y lo del punto 7), **`NoSalioAsync`** (SinConfirmar → Fallido «No salió», que libera el índice; en otro estado 409 `EnvioNoConfirmable`) y **`CancelarAsync`** (solo EsperaTuOk → Cancelada; en cualquier otro estado 409 `EnvioNoEditable` sin tocar nada). *Cambio del 04/12 (coordinador):* «No salió» va aparte porque con un solo `/cancelar` un «Descartar borrador» con datos viejos podía marcar como «no salió» un correo que sí salió. `CancelarAsync` va en C1; `YaEnviadaAsync` y `NoSalioAsync`, en C3.
- **Al arrancar** (`RecuperarAsync`, en `Program.cs` tras migrar, como el de las preparaciones): todo envío en Enviando → SinConfirmar «La app se cerró mientras enviaba: mira en Enviados de Outlook si salió.».
- **Radar (para C3, tras la revisión de C2):** `envios.md` enseña las Enviada y las SinConfirmar, así que hay que llamar a `IExportadorRadar.ExportarAsync()` (después de guardar, fuera de la transacción) cada vez que un envío **entra en** o **sale de** esos estados: al quedar **Enviada** (`ConfirmarAsync` aceptado), al quedar **SinConfirmar** (`ConfirmarAsync` desconocido), en **«ya enviada»** (`YaEnviadaAsync`, SinConfirmar → Enviada), en **«no salió»** (`NoSalioAsync`, SinConfirmar → Fallido, que lo quita de la tabla) y en **`RecuperarAsync`** al arrancar si ha pasado alguno de Enviando a SinConfirmar. Tests con el `ExportadorFalso` (`Llamadas`) en cada uno.
- Log: id, estado, código HTTP de Graph y su `request-id`; **nunca** token, cuerpo ni adjuntos; destino enmascarado (`e***@dominio`).

### 2.5 `radar\envios.md` (`ExportadorRadarMd`)

`ExportarAsync` escribe también `radar\envios.md` con el mismo temporal + mover y el mismo semáforo: cabecera «NO EDITAR: lo genera RadarEmpleo. `/empleo` lo pasa a `ofertas-enviadas.md`.» y una tabla regenerada desde la BD, una línea por envío Enviada (y las SinConfirmar marcadas «sin confirmar»): Fecha (Madrid) | Empresa | Puesto | Canal | Para | Asunto | Adjuntos | Enlace. **La app nunca abre `ofertas-enviadas.md`** (test con su hash antes y después). Fuera del repo, con el OK de Eduardo: ampliar la línea de `SKILL.md`, `cazador-ofertas.md` y `analista-ofertas.md` («Lee también `radar/envios.md`…»).

### 2.6 Endpoints

Todos bajo `/api`. Los que cambian algo: `[SoloPc]` (desde el móvil, la Demo o una web ajena, 403 antes de leer el cuerpo) + `[CorreoActivado]` donde haga falta el correo; los que llevan cuerpo, `[Consumes("application/json")]` (fuerza el preflight).

| Método y ruta | Filtros | Respuesta |
|---|---|---|
| `GET /correo/estado` | SoloPc | `{configurado, estado, codigo?, url?, expiraEn?, cuenta?, nombre?, motivo?, soloACuentaConectada}` |
| `POST /correo/conectar` | SoloPc + CorreoActivado | 202 con el estado Conectando (idempotente) |
| `POST /correo/cancelar-conexion` | SoloPc | 200 con el estado |
| `POST /correo/desconectar` | SoloPc | 200 con el estado |
| `POST /candidaturas/{id}/envios` `{canal:"Correo"}` | SoloPc + CorreoActivado + JSON | 201 `EnvioDto` · 409 `EnvioActivo` (+`envioActivoId`), `YaEnviada`, `CandidaturaNoPreparada`, `SinPreparacionLista`, `PreparacionActiva`, `SinAdjuntos`, `AdjuntoCambiado`, `AdjuntosDemasiadoGrandes` |
| `GET /candidaturas/{id}/envios` | ninguno (el móvil los ve) | `EnvioDto[]` |
| `GET /envios/{id}` | ninguno | `EnvioDto` (`puede*` a false si no viene del PC) |
| `PUT /envios/{id}/correo` `{para, asunto, cuerpo, adjuntosIds, hashResumen}` | SoloPc + JSON | 200 `EnvioDto` · 400 por campo · 409 `ResumenCambiado`, `EnvioNoEditable` |
| `POST /envios/{id}/confirmar` `{hashResumen}` | SoloPc + CorreoActivado + JSON | 200 `EnvioDto` (Enviada / SinConfirmar / EsperaTuOk con `error`) · 409 `ResumenCambiado`, `AdjuntoCambiado`, `EnvioNoConfirmable`, `SinPreparacionLista`, `CandidaturaNoPreparada` (*cierre:* la candidatura ha salido de Preparada con el borrador abierto; no se manda nada y el borrador sigue en EsperaTuOk para descartarlo), `CorreoNoConectado`, `DestinoNoPermitido`, `CuentaCambiada` |
| `POST /envios/{id}/ya-enviada` | SoloPc | 200 · 409 `EnvioNoConfirmable` |
| `POST /envios/{id}/no-salio` | SoloPc | 200 (SinConfirmar → Fallido) · 409 `EnvioNoConfirmable` |
| `POST /envios/{id}/cancelar` | SoloPc | 200 (solo EsperaTuOk → Cancelada) · 409 `EnvioNoEditable` en cualquier otro estado, también SinConfirmar |

`EnvioDto`: `id, candidaturaId, preparacionId, canal, modo, estado, para, asunto, cuerpo, adjuntos[{documentoId, nombre, bytes, tipo}], adjuntosDisponibles[{documentoId, nombre, bytes, tipo}], hashResumen, avisos[], error?, cuentaRemitente?, fechaAlta, fechaEstado, confirmadoEn?, fechaEnvio?, textoConfirmacion?, puedeEditar, puedeConfirmar, puedeCancelar, puedeMarcarEnviada`. *Cambio del 04/12 (coordinador, C1):* `adjuntos` es lo que va adjunto y `adjuntosDisponibles` el CV y la carta vigentes de la preparación que se pueden adjuntar, vayan o no (tras quitar la carta, el front sabe su `documentoId` para volver a ponerla; su tamaño es el guardado si va adjunto o el del disco, 0 si no está). *Cambio del 04/12 (coordinador, C1):* cada adjunto lleva `tipo`: `"Cv"` o `"Carta"` (sale del `TipoDocumento` del documento; ojo, los `DocumentoDto` siguen diciendo `"CV"`), y `null` si el documento ya no está en la ficha; así el front sabe cuál es la carta sin mirar el nombre. `GET /envios?desde&estado` y «Esperan tu OK» en `/panel/hoy` quedan para la F12.

### 2.7 Front (Angular 22, señales, Tailwind, como `preparaciones/`)

- **`web/src/app/correo/`**: `CorreoService` (señal `estado`; `conectar()`, `cancelar()`, `desconectar()`; sondeo cada 3 s solo mientras Conectando y con la pestaña visible) y **`bloque-correo`** en **Ajustes** (la línea de debajo queda en «Aquí llegarán el envío automático y el cambio del tope diario.»). *Textos finales del cierre:*
  - Sin configurar: «Aún no se puede conectar» y que falta registrar RadarEmpleo en Microsoft, un paso que se hace una sola vez.
  - Desconectado: «Sin conectar» y «Conectar el correo» (con borde).
  - Conectando: tres pasos numerados, el código grande en monoespaciada, «Copiar el código y abrir microsoft.com/link» (otra pestaña, `noopener noreferrer`) y «Copiar código», la hora a la que caduca con la cuenta atrás y «Cancelar». Texto: «RadarEmpleo solo podrá enviar correos en tu nombre y ver tu nombre y tu dirección; nunca verá tu contraseña.» Un código caducado sale tachado, con «Pedir otro código».
  - Conectado: con qué cuenta y «Desconectar» (con confirmación). Caducado («Hay que volver a conectar») o Error: el motivo y «Volver a conectar». En modo prueba, una línea más: los correos solo van a tu propia dirección.
- **`web/src/app/envios/`**: `interfaces/envio.interface.ts`; `EnviosService` (crear, obtener, editar, confirmar, ya-enviada, cancelar) y `utils/textos-envio.ts` (mensaje por `codigo`, como `textos-preparacion.ts`); **`dialogo-enviar-correo`** (vista previa: De (cuenta), Para, Asunto, Cuerpo en textarea, adjuntos con tamaño y enlace al visor `GET /documentos/{id}/archivo`, casilla «Adjuntar la carta», avisos —misma empresa hace menos de 30 días; «modo prueba: solo a tu propia cuenta»—; «Enviar correo» hace `PUT` si hay cambios y luego `confirmar` con el hash devuelto; mientras, «Enviando…» y el botón desactivado; un `ResumenCambiado` recarga la vista previa y lo dice); **`panel-envio`** en la ficha (EsperaTuOk: «Borrador sin enviar» con «Revisar y enviar» y «Descartar borrador»; Enviada: fecha, para, asunto y adjuntos; SinConfirmar: «No sabemos si salió. Míralo en Enviados de Outlook.» con «Sí, salió» / «No salió»; en el móvil todo en lectura y «Confírmalo en el PC»).
- **Ficha**: en Preparada, con preparación Lista y desde el PC, «Enviar por correo» abre el diálogo (si el correo no está conectado, el diálogo lo dice con enlace a Ajustes). Tras enviar: sello ENVIADA y aviso del seguimiento a 7 días, **sin «Deshacer»** (D7). Un solo relleno lima: lo decide el diseñador (propuesta: «Enviar por correo» es el principal en Preparada y «Marcar enviada» pasa a borde).

### 2.8 Seguridad

- **Token**: solo en `%LOCALAPPDATA%\RadarEmpleo\correo\msal.cache`, cifrado con DPAPI (usuario actual) por `MsalCacheHelper`; nunca en la BD, la API, el log ni el front. Permisos mínimos `Mail.Send` + `User.Read` (+ `offline_access`, que pone MSAL). Cliente público, sin secreto. `ClientId` en `appsettings.Local.json` (fuera de git). «Desconectar» borra la caché; para revocar del todo, `account.live.com/consent/Manage`.
- **Inyección de cabeceras**: Graph recibe JSON, no cabeceras SMTP, pero aun así: un único destinatario validado (sin `,` `;` `<>`, comillas, nombre visible, controles, invisibles ni bidi), asunto sin saltos de línea ni controles, cuerpo como **texto** (nunca HTML), sin CC/CCO/ReplyTo en el modelo; la única cabecera propia es `X-RadarEmpleo-Envio` con el id numérico.
- **Adjuntos**: los elige el servidor (Documentos de la preparación, vigentes, `.pdf`, `%PDF-`, dentro de `Candidaturas/<CarpetaSemana>` con `RutaSegura`), hash igual al publicado, máximo 2 y 2,5 MB en total (Graph admite hasta 4 MB por petición contando el base64).
- **Web ajena / CSRF**: `[SoloPc]` (Sec-Fetch-Site/Origin), JSON obligatorio, `hashResumen`, sin CORS ajeno.
- **Móvil**: solo GET; `puede*` a false; los POST dan 403.
- **Tests y demo**: falsos solo con BD temporal; Graph solo en modo Local con `ClientId`; carpeta del token configurable y temporal en las pruebas.


## 3. Cómo se hizo

Un PR por pieza, de menos de 900 líneas: plan y contrato; dominio (`Envios.cs`, `ReglasEnvio`, `ValidacionCorreo`, `ResumenEnvio`, `PlantillaCorreo`); migración `Envios`; conexión con MSAL; enviador de Graph; API del correo; borrador del envío; `radar\envios.md`; confirmar el envío; API de envíos; en el front, conectar el correo en Ajustes, el servicio de envíos, el diálogo de vista previa y el panel de la ficha; y el cierre (este documento, la regla `CorreoEnMarcha` y la documentación). Queda opcional la copia `Correo_<Empresa>.txt` en la carpeta de la semana (D8).

---

## 4. La prueba real

### Lo que hace Eduardo (nadie lo hace por él)

1. **Registrar la app en Microsoft Entra** (`entra.microsoft.com` → Registros de aplicaciones → Nuevo registro):
   - Nombre «RadarEmpleo»; cuentas admitidas: **«Solo cuentas personales de Microsoft»** (o «cualquier directorio y cuentas personales»).
   - Sin URI de redirección (o «Cliente móvil y de escritorio» con `https://login.microsoftonline.com/common/oauth2/nativeclient`).
   - Autenticación → **«Permitir flujos de cliente público»: Sí** (lo pide el código de dispositivo).
   - Permisos de API → Microsoft Graph → **delegados** `Mail.Send` y `User.Read`. Sin secreto ni certificado.
   - Copiar el **Id. de aplicación (cliente)** a `appsettings.Local.json` → `"Correo": { "ClientId": "…" }` (o dárselo al equipo para la instancia de prueba).
   - **Ojo:** Microsoft restringe registrar apps con una cuenta personal **fuera de un directorio**; si el portal no le deja, ver D11. Conviene que lo intente **ya**, mientras se programan A1/B1/B2.
2. **Conectar la cuenta** cuando el equipo avise: en Ajustes de la instancia de prueba, «Conectar correo», abrir `microsoft.com/link` en su navegador, iniciar sesión con su hotmail (la contraseña la teclea él en la web de Microsoft), escribir el código y aceptar el consentimiento.
3. **Dar el permiso expreso** para enviar **un** correo de prueba a sí mismo, y pulsar él «Enviar correo».

### Lo que hace el equipo

1. Instancia de prueba en los puertos asignados (p. ej. 4290/5190/5191), procesos ocultos, BD y Curriculum **temporales** (copia de `datos-ejemplo` con `perfil-ejemplo.md`→`perfil-busqueda.md` y `registro-ejemplo.md`→`ofertas-enviadas.md`), `Correo:Proveedor=Graph`, `Correo:CarpetaToken` temporal y `Correo:SoloACuentaConectada=true`.
2. Candidatura «Empresa Prueba RadarEmpleo» con su preparación **Lista** hecha con el ejecutor y el conversor falsos (o el CV de ejemplo de Marco Talento en PDF): **sin gastar Claude**.
3. Antes de enviar: el código sale y pasa a «Conectado como …»; `GET /api/correo/estado` por el remoto da 200 sin `codigo`, `url` ni `expiraEn` y con los `puede*` a false; la vista previa trae la plantilla y el PDF.
4. Envío: Para = su propia dirección; asunto «[Prueba RadarEmpleo] …»; Eduardo pulsa «Enviar correo» (también con doble clic).
5. Comprobar: el correo aparece **una sola vez** en Enviados y en la Bandeja de entrada, con el PDF que se abre; la ficha pasa a **Enviada** con el sello y el seguimiento a **+7 días**; `radar\envios.md` de la carpeta temporal tiene la línea; `ofertas-enviadas.md` con el mismo hash; un segundo `confirmar` con el mismo hash (curl) da 200 sin mandar otro.
6. Recoger: «Desconectar», borrar la carpeta del token, la BD y el Curriculum temporales; matar los procesos y comprobar que los puertos quedan libres. Para el uso real, Eduardo conecta luego su propia app con la carpeta por defecto.

---

## 5. Riesgos y decisiones abiertas para Eduardo

### Decisiones (con la recomendación)

| # | Pregunta | Recomendación |
|---|---|---|
| D1 | ¿De dónde salen el asunto y el cuerpo? (a) plantilla fija de la app, editable en la vista previa; (b) que Redactar los proponga (`ConCorreo=true`, guardarlos en la preparación y que el revisor los mire): más gasto y toca prompts de la F8 | **(a) en la F9**; (b) como mejora de la F8b. Cero coste y nada nuevo que revisar |
| D2 | ¿De dónde sale la dirección de destino? | **La escribe Eduardo en la vista previa**, rellenada con la del último envío a esa empresa (o `Preparacion.DestinoCorreo` si la hubiera). Sin sacarla de la oferta |
| D3 | ¿Crear ya `AjustesEnvio`? | **No**: en la F9 no hay nada que ajustar. Se crea en la F11; el hueco del Automático es `Envio.Modo` |
| D4 | ¿Un envío **SinConfirmar** impide otro para la misma candidatura? | **Sí** (entra en el índice) hasta que Eduardo diga «Sí, salió» o «No salió» |
| D5 | ¿La carta va adjunta o en el cuerpo? | **Adjunta** (CV + carta si la hay), con casilla para quitarla |
| D6 | ¿Enviar sin preparación Lista (con un CV vinculado a mano)? | **No en la F9** (las reglas piden el PDF revisado con su hash) |
| D7 | Tras enviar, ¿«Deshacer» del paso a Enviada? | **No**: el correo ya ha salido |
| D8 | ¿Copia `Correo_<Empresa>.txt` en la carpeta de la semana (como hacía `/empleo`) vinculada como Documento? | **Sí, en un PR opcional al final**; si hay prisa, fuera |
| D9 | ¿Empezar con «solo a mi propia cuenta» (`Correo:SoloACuentaConectada=true`)? | **Sí** hasta pasar la prueba real; se apaga en el cierre |
| D10 | Origen del paso a Enviada | **`Agente`** con el comentario «Enviada por correo desde RadarEmpleo» (como Preparada al acabar la preparación) |
| D11 | Si Entra no le deja registrar la app con su hotmail | Probar ya; si no deja, **crear un inquilino gratuito de Entra** y registrar ahí con «cuentas personales»; si tampoco, **plan B**: agente con Chrome en outlook.live.com (con el clic final suyo, como en la F10) |
| D12 | ¿El envío va dentro de la petición o en una cola? | **Dentro de la petición** (Graph tarda 1-3 s; tope 60 s): menos piezas, y la respuesta ya dice cómo acabó |

### Riesgos

| Riesgo | Mitigación |
|---|---|
| Registro en Entra restringido para cuentas personales, o `Mail.Send` que no va con su hotmail (la F4-6 no se hizo) | Que Eduardo lo intente ya; D11 |
| Doble envío (doble clic, dos pestañas, reintento del navegador, la API cae a medias) | Concurrencia sobre `Estado`, semáforo de proceso, idempotencia por `hashResumen`, índice único con SinConfirmar, Enviando → SinConfirmar al arrancar, nunca se reintenta solo, cabecera `X-RadarEmpleo-Envio` para buscarlo en Enviados |
| Graph da 202 pero el correo no llega (spam, rebote) | Se dice «Outlook lo aceptó»; queda en Enviados; el seguimiento a +7 lo recuerda. Sin `Mail.Read` no se ven rebotes |
| Límites de Outlook.com o cuenta marcada | Volumen bajo y manual; el 4xx se enseña y no se reintenta |
| Token caducado (unos 90 días sin uso) o DPAPI ligado al usuario de Windows | Estado «Caducado» y «Volver a conectar»; nunca un 500 |
| Tests, demo o instancias de prueba con el token real | Falsos en `FabricaApi` y solo con BD temporal; Graph solo en Local con `ClientId`; carpeta del token configurable; Demo con 403 |
| CI en ubuntu: `MsalCacheHelper` sin libsecret | Lo de DPAPI con `FactSoloWindows`; lo demás con falsos |
| PDF retocado tras la revisión (en Word) | 409 `AdjuntoCambiado` con texto claro; «Revisar otra vez» (F8b) rehará el hash |
| Tamaño de los PDF (4 MB por petición en Graph) | 2,5 MB en total; un CV de una página ocupa 100-400 KB |
| Se deshace a mano un cambio de estado con un envío ya Enviada | El envío sigue ocupando: no se puede reenviar por error; si hay que reenviar, se decide en F10/F11 |
| «Un solo relleno lima» frente a «Marcar enviada» | Lo decide el diseñador en D4 (propuesta en 2.7) |

---

## 6. Cómo comprobarlo al terminar

- Ajustes enseña «Correo»: conectar con el código, ver la cuenta, desconectar.
- Candidatura Preparada con preparación Lista: «Enviar por correo» → vista previa (para, asunto, cuerpo, adjuntos, avisos) → «Enviar correo» → sello ENVIADA, seguimiento a 7 días, nota en la ficha, línea en `radar\envios.md`, `ofertas-enviadas.md` intacto.
- Desde el móvil: el envío se ve y dice «Confírmalo en el PC»; ningún botón de enviar.
- Tests: cada 409 con su `codigo`; doble `confirmar` = un solo mensaje en el enviador falso; SinConfirmar tras cortar la API; ninguna petición a Graph en `dotnet test`.
- Prueba real (apartado 4), con el OK de Eduardo: un correo a sí mismo, una sola vez, con el PDF.

## Decisiones de Eduardo (4/12/2026)
Todas las recomendadas (D1–D12) aprobadas. Cambio tras la revisión de B2: un 503 de Graph, con o sin Retry-After, es «sin confirmar», nunca rechazo seguro.
Cambio tras la revisión de B3: GET /api/correo/estado se ve por el remoto (200) sin codigo/url/expiraEn y con puede* a false; corregir el paso 3 de la prueba real (ya no 403). Tests pendientes para B3 tras rebasar: GET estado con Sec-Fetch-Site cross-site en Conectando sin código; remoto con ClientId vacío da 403 y no 409.

## 7. Cierre (04/12/2026)

- **Hecho:** todo el código de los apartados 2 y 3, con sus tests (ninguno sale a Graph ni a Microsoft: falsos en `FabricaApi` y `HttpMessageHandler` de prueba), y `DISENO.md` («Correo y envío»), `PLAN.md`, `PLAN-AMPLIACION.md` y el README (cómo conectar el correo, con marcadores).
- **Regla añadida en el cierre:** antes solo la ficha impedía marcar Enviada con el correo a medias; ahora lo impide la API (409 `CorreoEnMarcha`), así que el tablero también lo respeta: enseña el texto y la tarjeta vuelve a su columna. La importación del registro tampoco la pasa a Enviada. Y «Enviar correo» comprueba que la candidatura sigue en Preparada (409 `CandidaturaNoPreparada`, sin mandar nada); «Sí, salió» y «No salió» no lo miran.
- **Falta:** la prueba real del apartado 4 (registrar la app en Entra, conectar la cuenta y un correo de Eduardo a sí mismo, con su permiso). Hasta entonces `Correo:SoloACuentaConectada` sigue en `true`; se pasa a `false` solo si la prueba sale bien y Eduardo lo aprueba.
- **Para la F12:** `GET /envios?desde&estado` y «Esperan tu OK» en `/panel/hoy`.
