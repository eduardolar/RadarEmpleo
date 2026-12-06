# F12. La app en el móvil

Plan del arquitecto del 05/12/2026, **aprobado por Eduardo el 05/12/2026 con las opciones recomendadas de las diez decisiones del apartado 7** (resumen al final; el porqué, en [DECISIONES.md](../DECISIONES.md#d49), D49 a D52). Sigue a `PLAN-AMPLIACION.md` (fila F12: «Móvil + vista de solo lectura de "Esperan tu OK" y envíos»), a `PLAN.md` §5, §9.2 y §11 y a `DECISIONES.md` D03, D04 y D16. Leído de `origin/main` en `d46b919`.

**Estado a 05/12/2026.** Hecho el PR 2 (#169), con los cuatro menores de la auditoría arreglados. El límite de 5 canjes por minuto está hecho en el #173, global hasta tener el informe del paso 0 (ver abajo); que sea global sigue pendiente de Eduardo ([D58](../DECISIONES.md#d58)). Pasa al PR 6 el aviso de los móviles sin usar en 60 días (la API ya da el último uso).

## 1. Resumen

El móvil entra en la API del PC por **Tailscale** (`tailscale serve` con HTTPS válido hacia el endpoint «Remoto», 5181), con un **token por dispositivo** que se vincula escaneando un QR en Ajustes del PC y se puede revocar o cambiar desde ahí. La app del móvil es **la misma web de Angular, instalada como PWA** y servida por la propia API (sin APK, sin CORS y siempre en la misma versión que el PC); Capacitor queda como paso posterior opcional. Desde el móvil se ve y se apunta todo lo que no es de Claude ni del correo; «Esperan tu OK» y los envíos se ven en lectura con «Confírmalo en el PC». Opcional: un aviso diario por Web Push y una caché de solo lectura para cuando el PC está apagado.

## 2. Qué hay hoy (en `main`)

| Pieza | Estado |
|---|---|
| Endpoints de Kestrel «Local» (`localhost:5180`) y «Remoto» (`localhost:5181`) | Hechos. El canal se marca por el nombre del endpoint (`ClasificadorCanalKestrel`); «Local» exige además IP de loopback. `Desconocido` falla cerrado |
| `[SoloPcConAgentes]`, `[SoloPc]`, `[LecturaAgentes]` | Hechos: por el remoto, 403 en agentes, preparaciones (también los GET), perfil (escribir), correo y todos los POST de envíos |
| **Token `X-Radar-Token`** | **No existe.** Hoy cualquier proceso del PC que llegue a `localhost:5181` puede leer y cambiar candidaturas, notas y recordatorios. Pendiente de la F7a (`PLAN.md` §11) |
| `/openapi` y `/scalar` por el remoto | Hecho: 404 fuera del canal Local (pendiente de la F7a ya resuelto; tachado en `PLAN.md` §11 el 05/12/2026) |
| `AllowedHosts` | `localhost;127.0.0.1;[::1]`. Si `tailscale serve` reenvía el `Host` original, el móvil recibirá 400 (pendiente de la F5a) |
| Servir la web desde la API | Hecho en la F13 (`UseStaticFiles` + `MapFallbackToFile` si existe `wwwroot`), pero en local Eduardo usa `ng serve` (4200) y no hay `wwwroot` |
| Front | `environment.apiUrl` vacío (mismo origen); sin interceptor; `provideHttpClient()` sin interceptores; `sistema/info` ya trae `desdeElPc`, y la ficha ya enseña el envío en lectura con «Confírmalo en el PC» (F9) |
| Capacitor | **No está** en `package.json` (solo una línea de `android/local.properties` en `.gitignore`) |
| Concurrencia | El PUT de la ficha ya va con la versión leída y da 409 (D27). Falta el `PATCH` que pedía `PLAN.md` §11 |
| Envíos | `GET /candidaturas/{id}/envios` y `GET /envios/{id}` sin filtro (el móvil ya los puede leer). Faltan `GET /envios?desde&estado` y «Esperan tu OK» en `/panel/hoy` (los dejó la F9 para la F12) |

## 3. Objetivo y alcance

**Criterio de la fila F12:** con datos móviles (wifi apagada), el tablero carga; una nota apuntada en el móvil aparece en el PC; un envío pendiente sale con «Confírmalo en el PC».

| Desde el móvil | Qué |
|---|---|
| **Sí** | Inicio (recordatorios: hecho, posponer, crear); Tablero en lista con filtro y «Mover a…»; ficha (ver, editar con la versión leída, notas, recordatorios, «Deshacer»); Apuntar (alta rápida, `Origen=Movil` lo decide la API); Rastreos (ver, «→ Detectada», «Ignorar»); Estadísticas; Perfil en lectura; documentos: solo el nombre (D7; el archivo, las sugerencias, vincular y quitar dan 403, y no llegan sus rutas, el texto de la carta de la hoja ni el del correo de un envío) |
| **En lectura** | «Esperan tu OK», envíos (con «Confírmalo en el PC»), preparaciones del CV y la carta (D6), propuestas del perfil |
| **No (solo PC)** | Todo lo de Claude (analizar, rastreo, preparar, mejorar perfil, extraer registro), el correo (conectar, vista previa, enviar, «Sí, salió»), editar el perfil, vincular móviles. Ya lo cierran los filtros; la F12 no abre ninguno |
| **Documentos** | Solo el nombre (decisión ya aprobada para la v1, D7) |
| Importación de la tabla | Se queda como está (hoy se puede desde el remoto; lo de Claude, no) |

Fuera de la F12: confirmar envíos desde el móvil (decisión 16 de `PLAN-AMPLIACION.md`: nunca), el `PATCH` (D8), iOS.

## 4. Diseño

### 4.1 Cómo llega el móvil al PC

```
Móvil (PWA, Tailscale encendido) ──HTTPS──> https://<pc>.<tailnet>.ts.net
   └─ tailscale serve --bg --https=443 http://127.0.0.1:5181  (TLS lo termina Tailscale)
        └─ Kestrel «Remoto» (solo loopback) ── middleware TokenMovil ── controladores (filtros de siempre)
```

- **Tailscale** (D2, ya recomendado y aprobado en `PLAN.md` §9.2): funciona fuera de casa, HTTPS con certificado válido (lo exige la PWA), nada abierto en el router ni en el firewall. Hay que activar MagicDNS y «HTTPS Certificates» en la consola de Tailscale. **Ojo:** el certificado deja el nombre de la máquina y de la tailnet en los registros públicos de Certificate Transparency: antes de activarlo, poner un nombre neutro a la máquina (D9).
- **Red local, descartada:** sin HTTPS (la PWA y el service worker no funcionan en `http://192.168…`), obliga a escuchar en `0.0.0.0` y a abrir el firewall, cualquiera de la wifi llega al puerto y no funciona fuera de casa.
- **Nunca `tailscale funnel`** (lo publicaría en internet) y **nunca `serve` hacia 5180 ni 4200** (el 4200 reenvía `/api` al canal Local por su proxy: el móvil tendría permisos de PC, Claude incluido). La API se defiende de los tres casos (4.3).
- **Kestrel no cambia:** los dos endpoints siguen en `localhost`. Nueva opción `Movil:DireccionRemota` (p. ej. `radar-pc.tailXXXX.ts.net`) en `appsettings.Local.json`, de la que salen el `Host` admitido por el remoto, la entrada que se añade a `AllowedHosts` y la URL del QR.
- **Paso 0 (antes de programar el PR 3):** comprobar con Tailscale de verdad qué cabeceras llegan a Kestrel: `Host`, `X-Forwarded-For/Proto/Host`, `Tailscale-User-Login/Name` y `Tailscale-Funnel-Request`. El diseño del 4.3 depende de ello.
- **Paso 0, confirmado con el código fuente (06/12/2026); falta la prueba con el móvil real.** El PR 3 se hizo sin Tailscale instalado. Después se leyó `ipn/ipnlocal/serve.go` (rama `main` de Tailscale): `reverseProxy.ServeHTTP` hace `r.Out.Host = r.In.Host` con los backends TCP, así que **conserva el `Host` `*.ts.net`**; `addProxyForwardedHeaders` pone con `Set` (no añade) `X-Forwarded-Host` = el `Host` de entrada, `X-Forwarded-For` = la IP de origen sin puerto y `X-Forwarded-Proto: https` solo si la conexión que entra es TLS; `addTailscaleIdentityHeaders` borra siempre las copias del cliente de `Tailscale-User-Login`, `Tailscale-User-Name`, `Tailscale-User-Profile-Pic`, `Tailscale-Funnel-Request` y `Tailscale-Headers-Info` (sin distinguir mayúsculas y tratando «_» como «-») y luego pone `Tailscale-Funnel-Request: ?1` solo por Funnel y la identidad solo para usuarios de la tailnet, no para nodos con etiqueta. Encaja con lo programado. **Con el móvil real, comprobar:** (1) que el `Host` llega igual que `Movil:DireccionRemota`, sin puerto o con `:443`; (2) que `X-Forwarded-For` es una sola IP `100.x.y.z` (por el `Set`, una puesta a mano desde el móvil no debería colarse; si se confirma, el limitador de `canjear` puede pasar a por IP, [D58](../DECISIONES.md#d58)); (3) que `serve` hacia 5180 da 403 `CanalNoPermitido` y hacia 5181 deja vincular; (4) que `tailscale funnel status` dice que Funnel está apagado (no se enciende ni para probarlo: el 403 `Funnel` lo cubren los tests). **Si el `Host` llegara distinto** (p. ej. `127.0.0.1:5181`), el móvil recibiría 403 en todo: el ajuste sería comparar `X-Forwarded-Host` con `Movil:DireccionRemota` **solo** en el remoto y solo si la conexión es de loopback (en `ClasificadorCanalKestrel.DelMovil`), sin tocar lo del canal Local.
- **`Movil:DireccionRemota` se lee una vez al arrancar** (la usan `AllowedHosts`, el clasificador del canal y el QR): si se cambia en `appsettings.Local.json`, hay que reiniciar la API.

### 4.2 Token y vinculación

- **Tabla `DispositivosMovil`**: `Id, Nombre (60), HashToken (SHA-256 hex, único), FechaAlta, UltimoUso?, FechaRevocado?`. El token nunca se guarda en claro ni sale en el log.
- **Token:** 32 bytes aleatorios (`RandomNumberGenerator`) en base64url. Comparación por hash (búsqueda por índice del hash, así no hay comparación de cadenas con tiempos distintos). `UltimoUso` se actualiza como mucho una vez por minuto.
- **Vincular (desde el PC, `[SoloPc]`):** Ajustes → «Móvil» → «Vincular un móvil» → `POST /api/movil/vinculos {nombre}` crea un **código de un solo uso** (32 bytes, 10 minutos, solo en memoria) y devuelve `https://<DireccionRemota>/vincular#c=<código>` para el QR. El móvil escanea con la cámara, Chrome abre `/vincular`, la página lee el fragmento (no viaja al servidor ni al historial: `history.replaceState`) y hace `POST /api/movil/canjear {codigo, nombre}`, el **único** `/api` del remoto sin token. La API crea el dispositivo y devuelve el token, que el móvil guarda en `localStorage`. Así el token nunca se ve en la pantalla del PC ni en una foto del QR.
- **Gestión (desde el PC, `[SoloPc]`):** `GET /api/movil/dispositivos` (nombre, alta, último uso), `DELETE /api/movil/dispositivos/{id}` («Desvincular», efecto inmediato). **Rotación:** «Cambiar el código» = desvincular y volver a vincular con un QR nuevo. Sin caducidad automática en la v1 (D3); Ajustes avisa de los dispositivos sin usar en 60 días.
- **Desde el móvil:** Ajustes → «Este móvil» → «Desvincular este móvil» (`DELETE /api/movil/yo`, con su token): borra token y cachés.
- **Middleware `TokenMovil`** (en `Program.cs`, tras `UseExceptionHandler`): si el canal es `Remoto` o `Desconocido` y la ruta empieza por `/api` o `/health` (salvo `canjear`), exige `X-Radar-Token` válido y no revocado; si no, **401** ProblemDetails con `codigo: "MovilNoVinculado"` y el mismo texto exista o no el dispositivo. Los archivos estáticos (la PWA, sin datos) pasan sin token, porque una navegación no puede llevar cabeceras. `Local` y `Publico` (la demo) no cambian.
- El token en una cabecera propia obliga al preflight de CORS, que la API no concede a nadie: una web ajena abierta en el PC no puede usar `localhost:5181` aunque lo intente.

### 4.3 Endurecer los canales (defensa en profundidad)

| Regla | Por qué |
|---|---|
| «Local» exige además `Host` de loopback (`localhost`, `127.0.0.1`, `[::1]`, con o sin puerto) y **ninguna** cabecera de proxy (`X-Forwarded-*`, `Forwarded`, `Tailscale-*`); si no, `Desconocido` | Un `tailscale serve` (o el proxy de `ng serve`) apuntado por error a 5180/4200 llega desde loopback: sin esto, el móvil sería «el PC» |
| «Remoto» exige `Host` = `Movil:DireccionRemota` (sin ella, todo el remoto da 401/400) | Un proceso o una web del PC que llame directo a `localhost:5181` no pasa, ni con un token robado |
| Cualquier petición con `Tailscale-Funnel-Request` → 403, en cualquier canal (solo en Local: en la demo no hay Tailscale) | Si alguien activa Funnel, la API no responde a internet |
| `AllowedHosts` = los de siempre + `DireccionRemota` (por `PostConfigure` de `HostFilteringOptions`); al arrancar en Local se rechaza `*` o un comodín | DNS rebinding |
| Log de cada 401 del remoto (sin token, con IP de `X-Forwarded-For` si la hay) | Ver intentos |

(Las cabeceras exactas, según el paso 0.) **Hecho en el PR 3 sin el paso 0** ([D66](../DECISIONES.md#d66)): lo que no cumple es «Desconocido» y recibe 403 `CanalNoPermitido` en todo (también con un código válido); Funnel, 403 `Funnel` en cualquier canal, solo en Local (en la demo no hay Tailscale, y así no se salta su limitador). Los avisos de esos 403 y de los 401 del remoto salen como mucho uno por minuto cada uno. Queda la prueba con el móvil real (§4.1).

### 4.4 Forma de la app

| | **A. PWA servida por la API** (recomendada) | B. Capacitor (Android, APK) |
|---|---|---|
| Qué es | La misma build de Angular en `wwwroot`; Chrome la instala con icono en la pantalla de inicio | La build dentro de una app Android nativa |
| Origen y CORS | Mismo origen (`https://<pc>.ts.net`): sin CORS | Origen `https://localhost` del WebView: hay que abrir CORS en el remoto y poner `apiUrl` configurable en Ajustes |
| Versión | Siempre la del PC: al recompilar, el service worker avisa «Hay una versión nueva» | Un APK nuevo para cada cambio del front, instalado a mano (orígenes desconocidos) |
| Herramientas | Ninguna nueva (`@angular/service-worker`, del mismo Angular) | Android SDK, JDK, Gradle, firma con keystore; `scripts/android-gradle.mjs` y `java-home.mjs` de StickerApp |
| Avisos | Web Push desde el PC (el PC tiene que estar encendido a la hora del aviso) | Notificaciones locales programadas en el móvil (funcionan con el PC apagado) |
| Sin conexión | Service worker (caché del shell y de lecturas) | Lo mismo, más `@capacitor/preferences` |
| Token | `localStorage` (riesgo si hubiera XSS; Angular sanea el `innerHTML` de `marked`) | `Preferences` (no es almacén cifrado tampoco) |
| Portfolio | «PWA instalable»; la demo pública también se instala (D10) | «Android con Capacitor» en el CV; APK de demo en Releases (F13 D9) |
| Líneas | ~300 + iconos | ~600 + proyecto `android/` generado + CORS y `apiUrl` en Ajustes |

**Recomendación:** A en la F12; B, si Eduardo lo quiere para el portfolio, como fase aparte después (todo lo de A le sirve: token, interceptor, vincular, lecturas). Se actualiza `DECISIONES.md` (D02/D03 nombran Capacitor) y `PLAN.md` §3.

**Cómo llega la build a `wwwroot` en el PC:** `scripts/compilar-web.ps1` (`npm ci` + `ng build` en `web/` y copia de `dist/radar-web/browser` a `src/RadarEmpleo.Api/wwwroot`, que entra en `.gitignore`). Eduardo lo corre tras cada `git pull`; el PC puede seguir usando `ng serve` en 4200 o pasar a `http://localhost:5180`. `index.html`, `ngsw.json` y `ngsw-worker.js` con `Cache-Control: no-cache`; comprobar el MIME de `.webmanifest`.

### 4.5 Avisos (D4, recortable)

- **Web Push desde el PC**: claves VAPID generadas la primera vez y guardadas con DPAPI en `%LOCALAPPDATA%\RadarEmpleo\avisos` (como el token del correo); tabla `SuscripcionesAviso` atada a `DispositivoMovil` (al desvincular, se borra). Librería C# de Web Push con licencia MIT (elegir y comprobar al empezar).
- **Qué se avisa**: un resumen al día a las 9:00 (Madrid) si hay algo: «Hoy: 2 recordatorios y 1 seguimiento» y, si los hay, «1 envío espera tu OK en el PC». **Solo números, sin empresas ni puestos** (el contenido va cifrado de punta a punta, pero así no queda nada en la pantalla de bloqueo). Si el PC estaba apagado a las 9:00, se manda al arrancar si aún no son las 21:00. Tocar el aviso abre Inicio.
- En el móvil, Ajustes → «Avisos en este móvil» (pide el permiso del navegador solo al pulsar).
- Alternativa sin código nuevo: ninguno (el móvil se abre y Inicio lo dice).

### 4.6 Sin conexión (D5)

- **Recomendado: solo lectura de lo último visto.** El service worker guarda el shell (siempre) y, con estrategia «red primero, 3 s y caché», `GET /api/panel/hoy`, `/api/candidaturas`, `/api/candidaturas/{id}` (las fichas abiertas), `/api/sistema/info` y `/api/estadisticas`, hasta 7 días. Con el PC sin responder, el aviso de `estado-api` pasa a «El PC no responde. Lo que ves es de las HH:MM.» (hora de la última respuesta buena, en `localStorage`). Los cambios no se encolan: fallan con el mensaje de siempre.
- Al desvincular o con un 401: se borran el token y las cachés de datos del service worker.
- Descartado: cola de cambios sin conexión (conflictos con el PC, y el 409 ya resuelve lo concurrente).

### 4.7 «Esperan tu OK» y envíos en lectura

- `GET /api/envios?desde&estado` (lista, sin filtro de canal: lectura) y `PanelHoyDto.esperanTuOk`: los envíos en `EsperaTuOk`, `SinConfirmar`, `NecesitaTuAyuda` y `LoTerminasTu`, con candidatura, empresa, puesto, canal y fecha. `LoTerminasTu` (F10, por un portal) entra porque también espera a Eduardo: tiene que solicitar él y decir «Ya la he enviado» desde el PC.
- Inicio, en el PC y en el móvil: bloque «Esperan tu OK» encima de los recordatorios. En el PC, cada fila lleva a la ficha; en el móvil, la fila dice «Confírmalo en el PC» y la ficha ya está en lectura (F9).
- Preparaciones en lectura desde el móvil (D6): `DisponibilidadAgentes.MotivoLectura` deja pasar GET/HEAD por el remoto en Local; el front ya pinta en lectura con `verPreparaciones` y sin `agentesDisponibles` (F13 8b).

## 5. Reparto en PR

| # | Rama | Qué incluye | Archivos principales | Líneas (código / tests) | Depende de | Agente | Aceptación |
|---|---|---|---|---|---|---|---|
| 0 · **hecho** | `f12-plan` | Este plan; tachar en `PLAN.md` §11 lo de `/openapi` por el remoto | `docs/planes/F12-PLAN.md`, `docs/planes/PLAN-AMPLIACION.md`, `docs/planes/PLAN.md` | documentación | — | arquitecto | Aprobado por Eduardo |
| 1 | — (sin rama) | **Paso 0 de Tailscale**: Eduardo instala Tailscale en el PC y en el móvil, pone el nombre neutro (D9), activa MagicDNS y HTTPS; `tailscale serve --bg --https=443 http://127.0.0.1:5191` hacia un eco de cabeceras en node (oculto, puerto asignado); se abre desde el móvil con datos móviles; `tailscale serve reset` y `tailscale funnel status` al acabar | informe fuera del repo | 0 | — | arquitecto con Eduardo | Informe con las cabeceras reales (`Host`, `X-Forwarded-*`, `Tailscale-*`, Funnel) y el tiempo de respuesta; serve apagado al terminar |
| 2 · **hecho (#169)** | `f12-2-token-movil` | `DispositivoMovil` y migración; `DispositivosMovilService` (código de vínculo en memoria, canjear, validar por hash, último uso, desvincular); middleware `TokenMovil`; `MovilController` (`vinculos`, `canjear`, `dispositivos`, `yo`); `OpcionesMovil` (`DireccionRemota`); test que recorre **todos** los endpoints de la API por el remoto sin token | `Domain/DispositivoMovil.cs`, `Data/…`, `Migraciones/…`, `Services/Movil/*`, `Api/Seguridad/TokenMovilMiddleware.cs`, `Api/Controllers/MovilController.cs`, `Program.cs`, `appsettings*.json`, tests | 420 / 480 (sin la migración generada) | — | desarrollador-dotnet (+ auditor-seguridad) | Por el remoto: sin token o revocado, 401 en cada `/api` y `/health` (test por reflexión de rutas); con token, los GET dan 200 y lo de `[SoloPc]` sigue en 403; el código caduca a los 10 min y no sirve dos veces; el token no aparece en log ni en BD; Local y Demo sin cambios |
| 3 · **hecho, sin el paso 0** | `f12-3-canales-tailscale` | Las reglas de 4.3: Local con `Host` de loopback y sin cabeceras de proxy; Remoto con `Host` = `DireccionRemota`; Funnel → 403; `AllowedHosts` + `DireccionRemota`; rechazo de `*` en Local | `Seguridad/ClasificadorCanalKestrel.cs`, `Configuracion/*`, `Program.cs`, `ClasificadorCanalTests.cs`, `CanalKestrelTests.cs` | 180 / 340 | 1 (cabeceras reales); en paralelo con 2 | desarrollador-dotnet (+ auditor-seguridad) | Una petición «Local» con `Tailscale-User-Login`, `X-Forwarded-For` o `Host` ajeno da 403 en `/api/agentes/estado`; Remoto con `Host: localhost` no pasa; Funnel → 403; arrancar con `AllowedHosts=*` en Local falla con mensaje claro |
| 4 · **hecho** | `f12-4-esperan-ok-api` | `GET /envios?desde&estado`; `esperanTuOk` en `/panel/hoy`; GET de preparaciones por el remoto (D6) | `EnviosController.cs`, `EnviosService.cs`, `RecordatoriosService.cs`, `Contratos/PanelHoyDto…`, `SoloPcConAgentesAttribute.cs` (`MotivoLectura`), `SistemaController.cs`, tests | 200 / 280 | — (los tests de remoto, con 2) | desarrollador-dotnet | El panel trae los envíos en EsperaTuOk/SinConfirmar/NecesitaTuAyuda/LoTerminasTu (este, porque también espera a Eduardo) y no los demás; por el remoto, `GET /preparaciones/{id}` 200 y `POST …/cancelar` 403 |
| 5 | `f12-5-vincular-web` | Interceptor funcional del token (solo a la propia API); `MovilService` (signal con el token, `localStorage`); página `/vincular` (fragmento, canjear, «Móvil vinculado»); un 401 `MovilNoVinculado` lleva a `/vincular` con «Este móvil ya no está vinculado»; comentario de `environment.example.ts` | `core/interceptors/token-movil.interceptor.ts`, `movil/services/movil.service.ts`, `movil/pages/vincular-page/*`, `app.config.ts`, `app.routes.ts`, specs | 280 / 320 | 2 | desarrollador-angular | Specs: con token, cada petición a `/api` lo lleva y a otra URL no; el fragmento se borra de la barra; 401 → `/vincular`; sin token en el PC no cambia nada |
| 6 | `f12-6-ajustes-movil` | Ajustes, sección «Móvil»: en el PC, la lista de dispositivos (último uso, aviso de 60 días), «Vincular un móvil» con el QR y su caducidad, «Desvincular» y «Cambiar el código»; sin `DireccionRemota`, cómo configurarla; en el móvil, «Este móvil» y «Desvincular este móvil». Dependencia `qrcode` (MIT) | `ajustes/components/bloque-movil/*`, `movil/components/dialogo-vincular/*`, `docs/DISENO.md`, specs | 320 / 300 | 2, 5 | desarrollador-angular, después disenador-ui (+ experto-ux) | Specs de los estados; QR legible en claro y oscuro; textos sin jerga («código», nunca «token») |
| 7 | `f12-7-pwa` | `@angular/service-worker` (`provideServiceWorker` solo en producción), `manifest.webmanifest`, iconos 192/512 y maskable, `ngsw-config.json` (shell + lecturas de 4.6), «Hay una versión nueva» con `SwUpdate`, aviso «El PC no responde. Lo que ves es de las HH:MM.», borrar cachés al desvincular; `scripts/compilar-web.ps1`, `wwwroot` en `.gitignore`, cabeceras `no-cache`; README «Usarla en el móvil» (Tailscale paso a paso) | `web/ngsw-config.json`, `web/public/manifest.webmanifest` e iconos, `index.html`, `app.config.ts`, `estado-api/*`, `scripts/compilar-web.ps1`, `Program.cs`, `README.md`, specs | 300 / 220 | 5 | desarrollador-angular (+ desarrollador-dotnet para las cabeceras) | Lighthouse (headless) da «instalable»; con la API parada, la app abre y enseña lo último con el aviso; tras desvincular, sin datos en la caché |
| 8 | `f12-8-esperan-ok-web` | Bloque «Esperan tu OK» en Inicio (PC: enlace a la ficha; móvil: «Confírmalo en el PC»); repaso de lo que el móvil no puede hacer (que no salga ningún botón que dé 403) | `hoy/*`, `recordatorios/services/recordatorios.service.ts`, `envios/*`, `docs/DISENO.md`, specs | 250 / 300 | 4 | desarrollador-angular, después disenador-ui | Specs con `desdeElPc=false`: ni un botón de acción en envíos y preparaciones; en el PC, el bloque enlaza a la ficha |
| 9a | `f12-9a-avisos-api` | Web Push (D4): VAPID con DPAPI, `SuscripcionAviso`, `POST/DELETE /api/movil/avisos` (con token), servicio en segundo plano del resumen de las 9:00 con `IClock`, envío al arrancar si no salió | `Services/Avisos/*`, `Api/Controllers/MovilController.cs`, migración, tests con un emisor falso | 420 / 380 | 2 | desarrollador-dotnet (+ auditor-seguridad) | Con `FakeClock`: un aviso al día como mucho, solo con números; nada si no hay pendientes; al desvincular se borra la suscripción; nunca sale una petición real en los tests |
| 9b | `f12-9b-avisos-web` | `SwPush`: «Avisos en este móvil» en Ajustes, permiso solo al pulsar, abrir Inicio al tocar | `ajustes/components/bloque-movil/*`, `movil/services/avisos.service.ts`, specs | 180 / 200 | 7, 9a | desarrollador-angular | Specs; en el móvil real, el aviso llega (punto 6.8) |
| 10 | `f12-10-cierre` | Prueba en el móvil real (apartado 6), `DECISIONES.md` (vínculo por QR, PWA, endurecimiento de canales), `PLAN.md` §3, §5 y §11, `PLAN-AMPLIACION.md` | `docs/*`, `README.md` | documentación | todos | arquitecto, tester | Lista del apartado 6 en verde con Eduardo |

Total aproximado: 2.550 líneas de código y 2.800 de tests (sin migraciones). **La estimación de 1,5 días se queda corta: calculo 3 días**, 2,5 sin los avisos (9a y 9b, lo primero que se recorta).

**En paralelo** (3-4 agentes):
- Primera tanda: 1 (Eduardo), 2 y 4.
- Segunda: 3 (con el informe del paso 0), 5 y 9a.
- Tercera: 6, 7 y 8.
- Cuarta: 9b. Última: 10.

## 6. Lo que hay que probar en un móvil real (Android, Chrome, con datos móviles y la wifi apagada)

1. **Vincular:** escanear el QR de Ajustes con la cámara → «Móvil vinculado»; el mismo QR otra vez → «Este código ya se ha usado»; tras 10 minutos → caducado.
2. **Instalar:** «Instalar app» / «Añadir a pantalla de inicio»; se abre sin barra del navegador, con icono, `theme-color` y la zona del notch bien (claro y oscuro).
3. **Uso:** Inicio, Tablero con filtro y «Mover a…», ficha, editar y guardar; **apuntar una nota → aparece en el PC** al recargar, con origen Móvil.
4. **Concurrencia:** abrir la misma ficha en el PC y en el móvil, guardar en uno y luego en el otro → 409 en el diálogo sin pisar nada.
5. **Envíos:** una candidatura con un borrador de correo (EsperaTuOk) sale en «Esperan tu OK» con «Confírmalo en el PC» y la ficha en lectura; ningún botón de Claude ni de correo.
6. **Pendientes de la F2:** el arrastre táctil del tablero y el teclado virtual (que no tape el campo ni el botón de guardar).
7. **PC apagado (o la API parada):** la app abre, enseña lo último con «El PC no responde…»; un cambio da su error y no se pierde nada al volver.
8. **Avisos (si D4 = sí):** permiso, aviso a la hora (con el reloj de prueba o adelantando la hora configurada), sin empresas en la pantalla de bloqueo; tocarlo abre Inicio.
9. **Desvincular desde el PC:** en el móvil, la siguiente petición → «Este móvil ya no está vinculado» y sin datos en caché. Volver a vincular.
10. **Versión nueva:** recompilar la web en el PC → el móvil dice «Hay una versión nueva» y al recargar la toma.
11. **Batería y VPN:** que Tailscale siga conectado tras horas en segundo plano; qué pasa con otra VPN encendida.
12. **Rendimiento:** tiempo de la primera carga y de abrir una ficha por datos móviles (anotarlo).

## 7. Decisiones para Eduardo

| # | Decisión | Opciones | Recomendación |
|---|---|---|---|
| D1 | Forma de la app | (a) PWA servida por la API; (b) Capacitor Android (APK); (c) PWA ahora y Capacitor en una fase aparte | **(a)**, y **(c)** solo si quieres el APK para el portfolio: sin APK que reinstalar, sin CORS, sin Android SDK y siempre en la versión del PC. Capacitor aprovecharía todo lo de la F12 |
| D2 | Cómo llega el móvil | Tailscale (`serve`, HTTPS); la wifi de casa | **Tailscale**, como ya aprobaste en `PLAN.md` §9.2. **Funnel nunca** (la API lo rechaza) |
| D3 | Token | (a) uno por móvil, guardado con hash en la BD, vinculado con un QR de un solo uso (10 min), sin caducidad, «Desvincular» y «Cambiar el código» desde el PC; (b) un token fijo en `appsettings.Local.json` (cambiarlo = editar y reiniciar); (c) como (a) y caducidad cada 90 días | **(a)**: el token nunca se ve, se revoca al momento y Ajustes enseña el último uso. La caducidad obligaría a re-escanear sin ganar mucho con Tailscale delante |
| D4 | Avisos | (a) Web Push con un resumen diario a las 9:00, solo números; (b) ninguno; (c) correo a ti mismo | **(a)**, en los PR 9a/9b, los primeros que se recortan si hay prisa. Con D1 (c), más adelante pasarían a notificaciones locales |
| D5 | Sin conexión | (a) solo lectura de lo último visto, hasta 7 días; (b) nada, solo el aviso de que el PC no responde; (c) cola de cambios | **(a)**: sirve para mirar una ficha antes de una llamada con el PC apagado. (c) no: choca con los cambios del PC |
| D6 | Preparaciones (CV y carta: cambios, dudas, veredicto) en el móvil | Ver en lectura; no verlas | **Ver en lectura**, como en la demo (el front ya lo sabe pintar) |
| D7 | PDF del CV en el móvil | Solo el nombre; «Descargar» con el token | **Solo el nombre** (ya aprobado para la v1); descargarlo, más adelante si lo echas de menos |
| D8 | El `PATCH` pendiente de `PLAN.md` §11 | No hacerlo; hacerlo | **No hacerlo**: el móvil usa el mismo diálogo y el PUT con la versión leída ya evita pisar cambios (D27). Se tacha del §11 |
| D9 | Nombre de la máquina en Tailscale | Uno neutro (p. ej. `radar-pc`) y la tailnet con su nombre aleatorio; el de ahora | **Neutro, antes de activar HTTPS**: el certificado publica el nombre en Certificate Transparency y el repo es público |
| D10 | La demo pública como PWA | Instalable; no | **Instalable** (sale gratis con D1 (a)): sustituye al «APK de demo» de la F13 D9 |

## 8. Riesgos de seguridad y cómo probarlos

| Riesgo | Mitigación | Cómo se prueba |
|---|---|---|
| El remoto abierto sin token (**hoy ya pasa**, solo desde el PC) | Middleware `TokenMovil`, falla cerrado también con `Desconocido` | Test que recorre todas las rutas de la API por el remoto sin token → 401; a mano, `curl` desde otro dispositivo de la tailnet sin cabecera → 401 |
| `tailscale serve` (o el proxy de `ng serve`) apuntado a 5180 o 4200: el móvil sería «el PC» y usaría Claude | «Local» exige `Host` de loopback y ninguna cabecera de proxy/Tailscale | Tests con esas cabeceras → 403 en agentes; en el paso 0, comprobar que esas cabeceras llegan de verdad |
| Funnel encendido por error: la API en internet | 403 con `Tailscale-Funnel-Request`; el token sigue haciendo falta; README lo prohíbe | Test de la cabecera; `tailscale funnel status` en la lista del cierre |
| Una web abierta en el PC llama a `localhost:5181` (CSRF, DNS rebinding) | Token en cabecera (preflight sin CORS), `Host` del remoto = `DireccionRemota`, `AllowedHosts` sin comodines | Test de `OPTIONS` con `Origin` ajeno sin `Access-Control-Allow-Origin`; `Host` ajeno → 400 |
| Robo del token (móvil perdido, foto del QR, XSS) | QR con código de un solo uso de 10 min; «Desvincular» inmediato; bloqueo de pantalla del móvil; Angular sanea el HTML de `marked`; CSP | Tests de canje doble y caducado; revocar y repetir la petición → 401 |
| El token en logs o en la BD | Solo el hash en BD; el middleware nunca registra la cabecera | Test que captura el log y busca el token |
| Fuerza bruta del token o del código | 256 bits; log de 401 (uno por minuto como mucho, con la IP y cuántos se han callado); limitador en `canjear` (5 por minuto **en total**, no por IP, hasta el paso 0: ver abajo) | Ráfaga a `canjear` → 429 (test `Canjear_UnaRafaga_ElSextoDa429_SinVincular_YLoDemasSigue`) |
| Datos en la caché del móvil | Solo lecturas, 7 días, se borran al desvincular o con un 401 | Prueba 6.9 |
| El código del móvil en la caché del service worker (riesgo aceptado, auditoría del 06/12/2026) | El service worker de Angular guarda cada lectura con su petición, y con ella la cabecera `X-Radar-Token` en claro, en la caché `ngsw` de «lecturas». Se acepta: está en el mismo origen que `localStorage`, donde ya va el código, y evitarlo pediría un service worker propio. Al desvincular se borra | Prueba 6.9: tras desvincular, sin cachés `ngsw` de datos |
| Nombre de la máquina publicado por el certificado | D9 antes de activar HTTPS | Mirar en crt.sh qué sale |
| Otros dispositivos de la tailnet | El token; opcional, ACL de Tailscale que solo deje al móvil | `curl` desde otro dispositivo → 401 |
| Contenido del aviso en la pantalla de bloqueo | Solo números | Prueba 6.8 |
| El remoto escucha fuera de loopback por un cambio de configuración | Kestrel en `localhost`; comprobación al arrancar como la de la demo (hecha: con «Local» o «Remoto» fuera de loopback, la API no arranca) | `netstat -ano` muestra 5181 solo en `127.0.0.1` y `[::1]` |

**Revisión:** auditor-seguridad en 2, 3 y 9a; prueba de intrusión a mano en el cierre (desde el móvil y desde otro equipo de la tailnet).

## 9. Otros riesgos

| Riesgo | Mitigación |
|---|---|
| `tailscale serve` cambia el `Host` o no manda las cabeceras esperadas | Confirmado en el código de Tailscale (conserva el `Host`); falta la prueba con el móvil real. Si el `Host` no llegara igual que `Movil:DireccionRemota`, el móvil daría 403 `CanalNoPermitido` en todo y habría que mirar `X-Forwarded-Host` en el remoto (§4.1) |
| El service worker se queda con una versión vieja | `SwUpdate` con aviso; `no-cache` en `index.html` y `ngsw.json`; en el PC, el SW solo con la build de `wwwroot` |
| Eduardo olvida recompilar la web tras un `git pull` | `compilar-web.ps1` y una línea en el README; `sistema/info` trae la versión y el móvil avisa si no coincide con la suya |
| El PC duerme o se apaga | Aviso con la hora de lo último; los avisos salen al arrancar |
| Batería o choque con otra VPN en el móvil | Prueba 6.11; si molesta, Tailscale solo cuando hace falta |
| El tope de 900 líneas | API en tres PR (2, 3, 4), web en cuatro (5-8), avisos aparte (9a, 9b) |
| Puertos y procesos en las pruebas de los agentes | Siempre 5190/5191 y 4290, BD temporal; el `tailscale serve` de verdad solo lo toca Eduardo |

## Decisiones de Eduardo (05/12/2026)

Todas las recomendadas (D1-D10):

1. La app del móvil es la web de Angular instalada como **PWA** y servida por la API. Capacitor, si hace falta para el portfolio, en una fase aparte.
2. El móvil llega por **Tailscale** (`tailscale serve` con HTTPS). Funnel nunca: la API lo rechaza.
3. **Un código por móvil**, guardado con hash en la BD y vinculado con un QR de un solo uso (10 min), sin caducidad, con «Desvincular» y «Cambiar el código» desde el PC.
4. Avisos por Web Push: un resumen al día a las 9:00, solo con números (PR 9a y 9b, lo primero que se recorta).
5. Sin conexión: solo lectura de lo último visto, hasta 7 días.
6. Preparaciones del CV y la carta en el móvil: en lectura.
7. PDF del CV en el móvil: solo el nombre.
8. El `PATCH` de `PLAN.md` §11 no se hace: el PUT con la versión leída ya evita pisar cambios. Tachado del §11.
9. Nombre neutro de la máquina en Tailscale, antes de activar HTTPS.
10. La demo pública, instalable como PWA: sustituye al «APK de demo» de la F13 (D9 de `F13-PLAN.md`).

**Limitador de `canjear` (06/12/2026):** 5 por minuto **globales** para todo `canjear` (política `canjear` con `[EnableRateLimiting]`, en Local y en la demo), no por IP: detrás de `tailscale serve` todo llega desde 127.0.0.1 y, hasta tener el informe del paso 0, no se sabe si `X-Forwarded-For` es fiable. Con un solo código pendiente a la vez, el global basta. Al pasarse, 429 con ProblemDetails en español y `Retry-After: 60`. Si el paso 0 confirma que Tailscale pone `X-Forwarded-For` y no se puede falsear desde el móvil, se puede pasar a por IP.
