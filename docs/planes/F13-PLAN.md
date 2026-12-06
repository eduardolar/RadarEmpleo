# F13. Demo pública y portfolio

Plan del arquitecto del 04/12/2026, hecho sobre `main` (bc5f638). Sustituye a la F8 de `PLAN.md` (apartado 8) y cubre lo que `PLAN-AMPLIACION.md` le asigna a la F13: «Demo y portfolio + preparaciones y envíos de ejemplo, envío y correo apagados en Demo». También cierra los dos pendientes que le tocan: Scalar en Demo y los datos personales del historial.

**Hecho cuando:** hay una URL pública con datos inventados, el CI está en verde y el script no encuentra datos personales.

## Estado a 05/12/2026

| PR | Qué | Estado |
|---|---|---|
| 1 | Comprobador de datos personales | Hecho: #118 |
| 1b | El comprobador lee zips, PDF y los binarios del historial (salió del PR 1 al pasar del tope de líneas) | Hecho: #119 |
| 4 | Demo cerrada por construcción | Hecho: #117 (además, `appsettings.Local.json` no se carga en Demo y solo arranca en Production) |
| 2 | Limpiar el árbol y el comprobador en el CI | Hecho: #123 y #125 (trabajo «Datos personales» en `ci.yml`) |
| 5 | Sembrador base de la demo | Hecho: #128 |
| 6 | Preparaciones, análisis y propuestas de ejemplo | Hecho: #138 |
| 8a | Lectura de preparaciones y solo lectura de documentos e importación (API) | Hecho: #129 (y #132, arreglo de su test) |
| 8b | La web en solo lectura en la demo | Hecho: #141 |
| 10 | Aviso fijo de la demo y sus textos | Hecho: #140 |
| 9 | Publicar (`wwwroot`, Docker, Render, limitador, cuerpo de 64 KB) | Hecho: #148 |
| 9b | Lo que faltaba del PR 9, de la auditoría de seguridad: topes de filas en Demo (`Demo:Topes`, 409 «La demo admite como mucho…»), limitador aparte de 30 escrituras por minuto e IP, el radar sin escribir en la demo y `VACUUM` tras sembrar | Hecho: #162 |
| 7 | Envíos de ejemplo (Enviada, EsperaTuOk y SinConfirmar) con `radar/envios.md` | Hecho: #158 |
| 3 y 11 | Auditoría del historial y cierre (con la publicación en Render, que hace Eduardo) | Pendientes |

Las decisiones que salieron al construir están en [DECISIONES.md](../DECISIONES.md#d40) (D40, D41 y D54).

## 1. Resumen

Se publica la app real (la API .NET en modo Demo, que sirve el front desde `wwwroot`) en un contenedor gratuito. Al arrancar, y luego cada hora, se rellena con datos inventados con fechas relativas a hoy: candidaturas en todos los estados, rastreos, preparaciones de CV y carta, propuestas de perfil y envíos. Todo lo que lanza procesos o sale a internet (Claude, Word, Graph, MSAL, la descarga de ofertas) se sustituye en Demo por implementaciones **apagadas** que nunca hacen nada, y unas comprobaciones al arrancar impiden que la demo use la BD o la carpeta Curriculum reales. Un comprobador de datos personales (patrones genéricos en el repo y lista privada en un secreto de GitHub) corre en el CI sobre el árbol y sobre los datos que se generan.

**Hallazgo importante:** el repositorio `RadarEmpleo` **ya es público** (lo dice `gh repo view`: 0 forks, 0 estrellas, creado el 11/11). La decisión 4 de `PLAN.md` («privado hasta pasar la comprobación») no se ha cumplido, así que limpiar el historial ya solo sirve para reducir el daño (ver D2 y los riesgos).

## 2. Qué hay hoy y qué falta

### 2.1 Qué hay

| Pieza | Estado en `main` |
|---|---|
| `RadarEmpleo:Modo` (`Local`/`Demo`, `OpcionesRadar.cs`) | Existe. En Demo: `DisponibilidadAgentes.Encendidos` es false (403 en agentes, preparaciones, extraer e importar con Claude); `[SoloPc]` exige modo Local (perfil y correo); `Correo:ClientId` se borra en `PostConfigure`; el ejecutor y el correo **falsos** no arrancan en Demo |
| `/api/sistema/info` | Devuelve `modo`, `agentesDisponibles`, `desdeElPc` y `correoDisponible`. El front ya oculta los botones de Claude y `bloque-correo.ts` tiene su `demo` |
| Scalar y `/openapi` | Solo en Development **y** por el endpoint «Local» (`Program.cs`, `DocumentacionApiTests`). En Production no se sirven. Falta que estén apagados siempre en Demo, aunque el entorno sea Development (pendiente de `PLAN.md` §11) |
| Datos de ejemplo | `datos-ejemplo/`: registro, perfil, un rastreo, un PDF de CV de 606 bytes, respuestas del ejecutor falso y las 20 ofertas del encaje. **No hay sembrador**: los vídeos se grabaron con una BD temporal montada a mano |
| Servir el front desde la API | **No existe**: no hay `UseStaticFiles` ni `MapFallbackToFile`, aunque `environment.ts` ya da por hecho el mismo origen |
| Dockerfile, `render.yaml`, limitador, cabeceras de proxy | No existen. `AllowedHosts` solo admite localhost y Kestrel escucha en `localhost:5180/5181` |
| Comprobador de datos personales | **No existe** (`PLAN.md` §5 lo nombraba `scripts/comprobar-datos-personales.ps1`). `.gitignore` ya excluye `*.db` y `appsettings.Local.json` |
| CI | `ci.yml`: un trabajo para .NET y otro para Angular (prettier, tests y build) en ubuntu. No construye Docker ni busca datos personales |
| Escaparate | `RadarEmpleo-web` (otro repo, GitHub Pages): página estática con vídeos. Enlaza al repo; no hay demo en vivo |
| F9 (envíos) | `EnviosController` y el panel de la ficha siguen en ramas (`f9-9-controlador-envios`, `f9-13-panel-envio-ficha`); en `main` solo está el servicio |

### 2.2 Qué falta para una demo pública y segura

**A. Nada de datos personales** (árbol actual, encontrado con una búsqueda rápida):
- Nombre completo dentro del código: `Domain/Documentos.cs` (`NombrePersona`) y `web/src/app/documentos/utils/nombre-legible.ts` (`NOMBRE_PERSONA`), además de tests y specs que lo usan. `NombresCandidatura` ya lo saca de `Preparacion:NombreArchivos`: hay que hacer lo mismo aquí.
- Rutas locales con el usuario de Windows y `Desktop\Curriculum` en `docs/planes/cerrados/F6-PLAN.md` y `docs/planes/cerrados/F7-PLAN.md`.
- Correos de proveedores reales en tests (`…@hotmail.com`), que no son reales pero tampoco son de dominios reservados.
- Posibles empresas reales en comentarios y docs: lo dirá la lista privada.
- Nombre «Eduardo» en 123 archivos: es el rol del usuario y el autor del portfolio (README, «Autor»). **No es dato sensible**, pero hay que decidir dónde se permite (D4).
- El historial: por lo menos lo anterior. Puede haber más: se audita en el PR 3.

**B. Nada que lance Claude, Word, Graph ni el correo en Demo.** Hoy dependen de banderas que se comprueban en cada petición (`Encendidos`, `[SoloPc]`, `ClientId` vacío). Falta una **segunda barrera por construcción**: en Demo, el contenedor de servicios registra versiones apagadas de `IEjecutorClaude`, `IConversorPdf`, `IDescargadorOfertas`, `IIdentidadCorreo` e `IEnviadorCorreo`, que lanzan `InvalidOperationException` sin crear procesos ni sockets, y `ProcesadorEjecuciones` no se registra. Un test resuelve cada servicio con `Modo=Demo` y comprueba su tipo.

**C. Arranque seguro.** En Demo la app **borra y vuelve a sembrar la BD**. Por eso, al arrancar en Demo se exige:
- `RutaBaseDatos` explícita y distinta de la de por defecto (`%LOCALAPPDATA%\RadarEmpleo\radar.db`);
- una carpeta Curriculum generada por la propia demo (copia de `datos-ejemplo`), nunca la configurada a mano;
- ni endpoint «Local» ni `Agentes:Habilitado`;
- y, al revés, el sembrador nunca corre con `Modo=Local`.

**D. Preparaciones (F8), perfil y propuestas (F14) y envíos (F9) de ejemplo, de solo lectura:**
- `PreparacionesController` lleva `[SoloPcConAgentes]` en toda la clase, así que en Demo hasta los GET dan 403, y `preparaciones.service.ts` no pide nada sin `agentesDisponibles`. Falta un atributo de lectura (`[LecturaAgentes]`: PC con agentes **o** modo Demo) en los GET y un `verPreparaciones` en `/sistema/info` para el front. Los POST siguen como están.
- Propuestas de perfil: `GET /perfil/propuestas` ya está abierto y `aplicar` lleva `[SoloPc]` (403 en Demo). Falta sembrarlas con el hash del perfil de la demo y que el front las enseñe sin «Aceptar».
- Envíos: los GET de la F9 ya se pueden ver «desde el móvil sin acciones». Falta sembrarlos (Enviada con confirmación, EsperaTuOk, SinConfirmar) en cuanto la F9 esté en `main`.
- Documentos: los PDF de CV y carta de las preparaciones tienen que existir en la carpeta de la semana actual de la demo, con su hash.

**E. Publicación:** servir `web/dist` desde `wwwroot`, Dockerfile, configuración de Demo (`appsettings.Demo.json`), `AllowedHosts` del dominio público, cabeceras del proxy, limitador de peticiones, tope de tamaño del cuerpo y de filas, resembrado periódico, aviso «Demo» en el front y enlaces desde el README y el escaparate.

**F. Fuera de la F13:** el APK de demo (la F12, móvil, no está hecha: Capacitor aún no está en `package.json`) y la página Agentes en la demo (`DISENO.md`: «en el móvil y en la demo siguen siendo cuatro» tarjetas).

## 3. Dónde se aloja la URL pública

| Opción | Qué es | Coste | A favor | Riesgos |
|---|---|---|---|---|
| **A. Render, plan gratuito con Docker** (aprobada en `PLAN.md` §9.5) | La API en Demo sirve el front; un contenedor | 0 € (750 h al mes, 512 MB; comprobar las condiciones al empezar) | La app de verdad, con su API y sus reglas; el disco efímero ayuda (cada despliegue arranca limpio); se despliega desde GitHub sin secretos; HTTPS incluido | Se duerme a los 15 min sin visitas y tarda unos 30-60 s en despertar; la BD es compartida entre visitantes; superficie pública (la mitigan el limitador y los topes); las condiciones del plan gratuito pueden cambiar |
| B. Google Cloud Run | El mismo contenedor, con escala a cero | 0 € dentro de la capa gratuita; pide tarjeta | Arranque en frío de pocos segundos | Factura si alguien abusa (se mitiga con `max-instances=1` y una alerta de presupuesto); cuenta y facturación de Google |
| C. Azure App Service F1 | La API sin contenedor | 0 €; pide tarjeta | Stack Microsoft (encaja con el CV .NET) | 60 min de CPU al día; F1 no admite contenedores propios; más configuración |
| D. GitHub Pages, solo el front con la API simulada | Build `demo` de Angular con un interceptor que responde con JSON capturados de la API real | 0 € | Sin servidor: no hay nada que atacar, no se duerme y nada puede lanzar Claude | No enseña la API; o es de solo lectura (no se puede arrastrar ni apuntar) o hay que copiar las reglas del dominio en TypeScript (~1.500 líneas, y se desincronizan); hay que regenerar las capturas en cada cambio |
| E. Fly.io, Railway, Koyeb | Contenedor | Fly y Railway, de 2 a 5 USD al mes; Koyeb tiene un plan gratuito pequeño (comprobar) | Arranque rápido | De pago o con condiciones poco claras |

**Recomendación: A (Render gratuito con Docker)**, como ya se aprobó, con el subdominio `*.onrender.com` y, como plan B, Cloud Run con el mismo Dockerfile. Para el arranque en frío: el escaparate (`RadarEmpleo-web`) pide `/health` de la demo en segundo plano al cargarse, así que, cuando alguien pulsa «Probar la demo», ya está despierta. No se hace ping periódico para mantenerla despierta. Mientras despierta, el escaparate dice «La demo tarda unos segundos en arrancar».

## 4. Datos de ejemplo y comprobador de datos personales

### 4.1 Una sola fuente de los datos de la demo (C#)

- `Services/Demo/PreparadorCarpetaDemo`: copia `datos-ejemplo/` a una carpeta temporal, renombra `registro-ejemplo.md` a `ofertas-enviadas.md` y `perfil-ejemplo.md` a `perfil-busqueda.md`, y crea `Candidaturas/<CarpetaSemana(hoy)>/` con los CV y cartas de las preparaciones (y la semana anterior para las enviadas).
- `Services/Demo/SembradorDemo`: vacía la BD (dentro de una transacción) y la rellena **con los métodos del dominio** (`CambiarEstado`, los de `Preparacion` y `Envio`), nunca con un `INSERT` a mano, así que una regla nueva del dominio rompe el sembrador en los tests y no en la demo. Las fechas van relativas a `IClock` en hora de Madrid: Inicio siempre tiene algo vencido, algo para hoy y algo para esta semana.
- Qué siembra: unas 25 candidaturas inventadas en los 7 estados, con historial, notas, motivos de descarte y documentos; recordatorios de todos los tipos; un rastreo con ofertas pendientes (una con «Puede que ya la tengas»); ejecuciones de ejemplo (AnalizarEncaje con su análisis, ExtraerRegistro); 3 preparaciones (Lista con veredicto, cambios, puentes y dudas; ConFallos; Error «se interrumpió»); 1 ejecución de MejorarPerfil con propuestas atadas al hash del perfil de la demo; 3 envíos (Enviada con `TextoConfirmacion`, EsperaTuOk con su borrador, SinConfirmar). La API los genera al arrancar y cada hora (D3).
- PDFs: CV y carta de «Persona Ejemplo» en `datos-ejemplo/Candidaturas/plantillas/` (`.docx` y `.pdf`). Se hacen una vez con `scripts/convertir-pdf.ps1` a partir de un `.docx` inventado y se les quitan los metadatos de autor (D7). El comprobador lee el `.docx` (el XML del zip) y los metadatos y flujos del PDF.

### 4.2 El script que regenera

`scripts/regenerar-datos-demo.ps1` (PowerShell 7: funciona en Windows y en ubuntu, donde los runners ya lo traen) llama a `dotnet run --project tools/RadarEmpleo.Demo -- generar --salida <carpeta>`. La consola `tools/RadarEmpleo.Demo` (como `tests/EvaluacionEncaje`) usa el mismo `PreparadorCarpetaDemo` y el mismo `SembradorDemo` que la API y deja en `<carpeta>` el `Curriculum/` de la demo y `radar-demo.db`. Después ejecuta el comprobador sobre la salida y falla si encuentra algo. Nunca escribe en `datos-ejemplo/` ni en la BD real: la salida tiene que ser una carpeta nueva o vacía y fuera del repo.

### 4.3 El comprobador

`tools/ComprobarDatosPersonales` (consola .NET, con tests en `RadarEmpleo.Tests`; se cambia el `.ps1` de `PLAN.md` por C# para poder probarlo con xUnit y que corra igual en Windows y en ubuntu), más el envoltorio `scripts/comprobar-datos-personales.ps1`.

- **Modos:** `arbol` (los archivos de `git ls-files`), `carpeta <ruta>` (la salida del regenerador, incluida la `.db`, que SQLite guarda en UTF-8) e `historial` (`git log -p --all`, solo informe: no falla y no escribe nada en el repo).
- **Patrones genéricos, en el repo** (`scripts/datos-personales/patrones.json`):
  - teléfonos españoles con y sin `+34`;
  - DNI y NIE con la letra de control válida (así hay menos falsos positivos);
  - IBAN `ES`;
  - correos cuyo dominio no sea reservado (`example.*`, `ejemplo.*`, `.test`, `.invalid`, `localhost`);
  - rutas `X:\Users\<algo>\` y `/home/<algo>/` que no sean un marcador (`%USERPROFILE%`, `<usuario>`);
  - `Desktop\Curriculum` y `%LOCALAPPDATA%\RadarEmpleo\radar.db` fuera de la documentación de configuración;
  - direcciones de perfiles de LinkedIn;
  - claves y tokens (`ClientId` con forma de GUID, `Bearer `, `eyJ…`).
- **Excepciones, en el repo** (`scripts/datos-personales/permitidos.json`): por archivo y texto exacto, cada una con su motivo (por ejemplo, el «Autor» del README, o un teléfono inventado en los tests). Una excepción sin motivo es un error.
- **Lista privada, fuera del repo:** el teléfono, el correo personal, el DNI, la dirección, los apellidos, las empresas reales a las que se ha presentado, los nombres de los CV reales… Se lee de la variable `DATOS_PERSONALES_PRIVADOS` (una entrada por línea; en el CI, un **secreto de GitHub Actions**) o, en el PC, de un archivo fuera del repo. Se compara sin tildes y sin distinguir mayúsculas. **No se guardan hashes en el repo:** un teléfono o un DNI se sacan por fuerza bruta de su hash en minutos.
- **Binarios:** `.docx`/`.xlsx` (el XML de dentro), `.pdf` (metadatos y flujos `FlateDecode` descomprimidos con `ZLibStream`), PNG/GIF/MP4 (los textos de metadatos y las cadenas UTF-8/UTF-16 en bruto). Lo que se ve **dentro** de las imágenes y los vídeos no se puede comprobar así: se revisa a ojo antes de cada vídeo nuevo, como hasta ahora.
- **Salida:** `archivo:línea · tipo de patrón · texto tapado` (`6** *** *45`): nunca el dato entero en el log público del CI.
- **CI:** trabajo nuevo `datos-personales` en `ci.yml` con `fetch-depth: 1`: el modo `arbol` y, con el secreto, la lista privada. Si el secreto no está (un PR desde un fork), solo los patrones genéricos, con un aviso. En el trabajo de Docker (PR 9), `regenerar-datos-demo.ps1` y el modo `carpeta` sobre lo que genera.

## 5. Reparto en PR

Reglas comunes (las de la F7b): como mucho unas 900 líneas añadidas por PR (`git diff --shortstat`); cada commit compila y deja en verde `dotnet test`, `ng test` y `prettier --check src`; ningún test lanza `claude`, Word ni Graph ni sale a internet; lo que solo funcione en Windows va con `FactSoloWindows`.

**Dependencias externas:** la F9 en `main` (`EnviosController` y el panel de la ficha) para los PR 7 y 8b; la F14b en `main` para las propuestas del PR 6.

| # | Rama | Qué incluye | Archivos principales | Líneas (código / tests) | Depende de | Agente | Aceptación |
|---|---|---|---|---|---|---|---|
| 0 | `f13-plan` | Este plan | `docs/planes/F13-PLAN.md`, `docs/planes/PLAN-AMPLIACION.md`, `docs/planes/PLAN.md` §8 y §11 | documentación | — | — | Aprobado por Eduardo |
| 1 | `f13-1-comprobador` | Comprobador de datos personales (modos `arbol`, `carpeta` e `historial`), patrones, excepciones, lista privada por variable o archivo, binarios, salida tapada; todavía no entra en el CI | `tools/ComprobarDatosPersonales/`, `scripts/datos-personales/*.json`, `scripts/comprobar-datos-personales.ps1`, `RadarEmpleo.slnx` | 380 / 350 | — | desarrollador-dotnet (+ auditor-seguridad) | Tests con un repo de prueba: detecta cada patrón y no da falsos positivos con los marcadores; la letra del DNI se valida; una excepción sin motivo falla; nunca imprime el dato entero; sin lista privada, aviso y no falla |
| 2 | `f13-2-limpiar-arbol` | El nombre sale de la configuración (`Preparacion:NombreArchivos`, también en `/sistema/info` para `nombre-legible.ts`); rutas de los docs a `%USERPROFILE%`; correos de los tests a dominios reservados; excepciones justificadas; **trabajo `datos-personales` en el CI** | `Domain/Documentos.cs`, `documentos/utils/nombre-legible.ts`, `SistemaController.cs`, tests y specs afectados, `docs/planes/cerrados/F6-PLAN.md`, `docs/planes/cerrados/F7-PLAN.md`, `ci.yml` | 250 / 250 | 1 | desarrollador-dotnet + desarrollador-angular | El CI falla con un teléfono inventado en un commit de prueba y pasa sin él; `arbol` en verde con la lista privada en el PC de Eduardo |
| 3 | — (sin rama) | **Auditoría del historial**: `historial` con la lista privada en el PC; informe fuera del repo (nunca en él) | — | 0 | 1 | arquitecto con Eduardo | Informe con qué se encontró, en qué commits y si está también en los PR. Con él Eduardo decide D2 |
| 4 | `f13-4-demo-cerrada` | Implementaciones apagadas en Demo (ejecutor, conversor, descargador, identidad y enviador de correo) y sin `ProcesadorEjecuciones`; comprobaciones de arranque del punto 2.2 C; canal `Publico` (ni Local ni Remoto, falla cerrado); Scalar y `/openapi` dan 404 en Demo aunque sea Development | `Configuracion/ConfiguracionDemo.cs`, `ConfiguracionAgentes.cs`, `ConfiguracionCorreo.cs`, `Seguridad/CanalPeticion.cs`, `ClasificadorCanalKestrel.cs`, `Program.cs`, `Services/Demo/Apagados.cs`, `Api/DemoSeguridadApiTests.cs` | 300 / 420 | — (en paralelo con 1) | desarrollador-dotnet (+ auditor-seguridad) | Con `Modo=Demo`, cada servicio peligroso resuelto es el apagado; todos los POST de agentes, preparaciones, correo, perfil y envíos dan 403; no arranca con la BD por defecto, con endpoint «Local» ni con `Habilitado`; `/scalar` da 404 en Demo+Development |
| 5 | `f13-5-sembrador-base` | `PreparadorCarpetaDemo` y `SembradorDemo` (empresas, candidaturas, historial, notas, recordatorios, rastreo y documentos), con fechas relativas; se siembra al arrancar en Demo; consola `tools/RadarEmpleo.Demo` y `scripts/regenerar-datos-demo.ps1` | `Services/Demo/*`, `tools/RadarEmpleo.Demo/`, `scripts/regenerar-datos-demo.ps1`, `Program.cs`, `SembradorDemoTests.cs` | 480 / 330 | 4 | desarrollador-dotnet | Con `FakeClock` en dos fechas distintas, Inicio tiene vencidos, hoy y semana; todos los estados presentes; sembrar dos veces da lo mismo; el comprobador pasa sobre la salida; **nunca** siembra con `Modo=Local` |
| 6 | `f13-6-sembrador-agentes` | Ejecuciones de ejemplo, preparaciones (Lista, ConFallos y Error) con documentos y hashes, PDFs y `.docx` de plantilla, propuestas de perfil atadas al hash | `Services/Demo/SembradorAgentesDemo.cs`, `datos-ejemplo/Candidaturas/plantillas/*`, tests | 380 + datos / 300 | 5; F14b en `main` | desarrollador-dotnet | `GET /preparaciones/{id}` (con el PR 8a) devuelve el informe completo; el PDF se abre por `/documentos/{id}/archivo`; las propuestas no salen como «el perfil ha cambiado» |
| 7 | `f13-7-sembrador-envios` | Envíos de ejemplo (Enviada, EsperaTuOk y SinConfirmar), con `radar\envios.md` generado | `Services/Demo/SembradorEnviosDemo.cs`, tests | 180 / 200 | 6; F9 en `main` | desarrollador-dotnet | La ficha (API) enseña los tres envíos; `RecuperarAsync` al arrancar no los toca; ningún envío en `Enviando` |
| 8a | `f13-8a-lectura-api` | `[LecturaAgentes]` en los GET de preparaciones; `verPreparaciones` en `/sistema/info` | `Seguridad/LecturaAgentesAttribute.cs`, `PreparacionesController.cs`, `SistemaController.cs`, tests | 90 / 220 | 4 | desarrollador-dotnet | En Demo, los GET dan 200 y los POST 403; por el remoto en Local sigue el 403 de hoy |
| 8b | `f13-8b-lectura-front` | Ficha, panel «CV y carta», propuestas de perfil y envíos de solo lectura con `verPreparaciones`, sin botones de acción | `preparaciones/services/preparaciones.service.ts`, `ficha-page/*`, `perfil/*`, `envios/*`, `core/interfaces/sistema-info.interface.ts`, specs | 260 / 380 | 8a; F9 en `main` | desarrollador-angular, después disenador-ui | Specs: con la info de Demo se ven los resultados y ningún «Preparar», «Aceptar» ni «Enviar correo»; en Local no cambia nada |
| 9 | `f13-9-publicar` | Servir `wwwroot` (`UseDefaultFiles`, `UseStaticFiles`, `MapFallbackToFile` solo si existe la carpeta, con la CSP); en Demo: cabeceras del proxy, limitador por IP, cuerpo de 64 KB como mucho, tope de filas y resembrado cada hora; `appsettings.Demo.json`; Dockerfile multietapa y `.dockerignore`; `render.yaml`; CI con `docker build`, regenerador y comprobador en modo `carpeta` | `Program.cs`, `Configuracion/ConfiguracionDemo.cs`, `Services/Demo/ResembradoDemo.cs`, `appsettings.Demo.json`, `Dockerfile`, `.dockerignore`, `render.yaml`, `ci.yml`, tests | 380 / 300 | 5 | desarrollador-dotnet (+ auditor-seguridad) | `docker run` en un puerto de prueba: la app carga en `/`, recargar `/tablero` funciona, ráfaga → 429, cuerpo grande → 413, tras el resembrado vuelven los datos; el CI construye la imagen |
| 10 | `f13-10-aviso-demo` | Aviso fijo «Demo con datos inventados: se restablece cada hora», textos de «En la demo no se guarda / no se usa Claude», Ajustes y correo en Demo | `layout/*`, `core/components/estado-api/*`, `ajustes-page/*`, `textos-ejecucion.ts`, `docs/DISENO.md` | 150 / 160 | 8b | disenador-ui (+ experto-ux) | Aviso legible con contraste AA en claro y oscuro y en el móvil, sin tapar la barra inferior |
| 11 | `f13-11-cierre` | Publicación en Render (la hace Eduardo en el panel), README («Probar la demo»), PR aparte en `RadarEmpleo-web` (botón y `/health` en segundo plano), prueba en vivo con Chrome headless contra la URL, cierre en los planes | `README.md`, `docs/*`; otro repo: `index.html`, `js/main.js` | ~80 + documentación | 2, 7, 9, 10 y D2 hecha | arquitecto, tester | La URL carga con datos inventados; el comprobador del CI en verde; prueba en vivo: ficha con preparación y envío, 403 al intentar lanzar algo con `curl` |

Total aproximado: 3.000 líneas de código y 3.100 de tests. **La estimación de 1,5 días se queda corta: calculo 3 días**, sobre todo por el sembrador y la lectura en Demo de lo que han añadido F8, F9 y F14.

**En paralelo** (3-4 agentes):
- Primera tanda: 1 (privacidad) y 4 (demo cerrada).
- Segunda: 2, 5 y 8a; el PR 3 en cuanto esté el 1.
- Tercera: 6, 9 y 8b (este, en cuanto esté la F9).
- Cuarta: 7 y 10.
- Última: 11.

## 6. Decisiones para Eduardo

| # | Decisión | Opciones | Recomendación |
|---|---|---|---|
| D1 | Dónde se aloja | Render gratis; Cloud Run; Azure F1; Pages con la API simulada | **Render gratis con Docker** (ya aprobado en `PLAN.md` §9.5), subdominio `onrender.com`, despertarla desde el escaparate; Cloud Run como plan B |
| D2 | Historial (**el repo ya es público**) | (a) aceptarlo y limpiar solo el árbol; (b) reescribir con `git filter-repo` y `push --force` (los `refs/pull/*` de los 111 PR **no** se reescriben: siguen enseñando el contenido viejo); (c) repo nuevo con un solo commit inicial limpio y el actual, renombrado y privado | **Decidir con el informe del PR 3.** Si solo aparecen el nombre (público a propósito), el usuario de Windows y empresas: (a). Si aparece teléfono, correo personal, DNI, dirección o contenido real del registro o del CV: (c), sabiendo que lo que ya se haya copiado no se puede recuperar. (b) no: es el más arriesgado y no limpia los PR |
| D3 | Qué pueden hacer los visitantes | (a) cambiar cosas en una BD compartida, que se restablece; (b) solo lectura | **(a)**, con resembrado **cada hora** y al arrancar, limitador y topes: arrastrar en el tablero es lo que mejor enseña la app. El aviso lo dice |
| D4 | Dónde puede salir el nombre completo | En todas partes; solo README y escaparate; en ningún sitio | **Solo en el README («Autor») y en el escaparate.** En el código, de `Preparacion:NombreArchivos`; en los docs, «Eduardo» a secas como rol |
| D5 | Dónde va la lista privada | Secreto de GitHub; hashes en el repo; solo en el PC | **Secreto de GitHub** (y un archivo fuera del repo para el PC). Los hashes, no: un teléfono o un DNI se sacan por fuerza bruta |
| D6 | Scalar en la demo | Oculto; visible | **Oculto**, como dice `PLAN.md` §11 (Scalar no añade riesgo, pero sí ruido, y enseña los endpoints de agentes). Se puede abrir más adelante sin cambiar el diseño |
| D7 | PDFs de ejemplo | Hechos una vez en Word a partir de un `.docx` inventado; generados por código | **En Word una vez**, sin metadatos de autor: en la ficha se ven como un CV de verdad. El `.docx` va al lado para que el comprobador lo lea |
| D8 | Página Agentes en la demo | No; sí, de solo lectura | **No** (`DISENO.md`: cuatro tarjetas en la demo). Los resultados de Claude se ven en la ficha y en el perfil |
| D9 | APK de demo | En la F13; después de la F12 | **Después de la F12**: hoy no hay Capacitor |
| D10 | Despliegue | Automático en cada push a `main`; cuando el CI pasa; a mano | **Cuando el CI pasa** (la opción de Render de desplegar después de los checks; comprobar que sigue existiendo) |

## 7. Riesgos

| Riesgo | Mitigación |
|---|---|
| La demo borra una BD real (alguien arranca en Demo con su configuración) | Comprobaciones al arrancar (BD por defecto, Curriculum propia, sin «Local»), sembrador vetado en Local y tests de las tres cosas |
| Algo de la demo lanza Claude, Word o Graph | Dos barreras: las banderas de hoy y los servicios apagados por construcción, con un test que resuelve cada servicio; `ProcesadorEjecuciones` no registrado |
| Datos personales ya publicados (el repo es público desde el 11/11) | Auditoría (PR 3) y D2. Lo que ya se haya clonado o archivado (GH Archive, Software Heritage) no se recupera: si salen datos sensibles, cambiar lo que se pueda cambiar (correo, token, ClientId) |
| El comprobador da falsos positivos y el equipo llena `permitidos.json` | Excepción con motivo obligatorio y revisada en el PR; los patrones más finos (letra del DNI, dominios reservados) |
| El comprobador no ve lo que hay dentro de imágenes y vídeos | Revisión a ojo de cada vídeo nuevo; grabar siempre con la carpeta de la demo |
| Abuso: textos ofensivos, BD que crece, peticiones en ráfaga | Limitador por IP (y otro más estricto para las escrituras), cuerpo de 64 KB, topes de filas en Demo, sin exportar el radar, resembrado cada hora con `VACUUM` y disco efímero |
| La IP real detrás del proxy de Render (para el limitador) | `ForwardedHeaders` solo en Demo, con el número de saltos fijo; comprobarlo en el PR 9 (puede haber Cloudflare delante) |
| Arranque en frío (30-60 s) y quien la abre se va | Despertarla desde el escaparate; los vídeos siguen siendo lo principal |
| Las condiciones del plan gratuito cambian | Dockerfile estándar y Cloud Run de plan B |
| El código de Windows falla en Linux (DPAPI, Word, `claude.exe`) | En Demo no se resuelve ninguno (PR 4); el PR 9 lo prueba en un contenedor Linux |
| La F9 o la F14b se retrasan | El PR 7 y la parte de envíos del 8b esperan; lo demás sigue y la URL se puede publicar sin envíos de ejemplo si hace falta |
| El tope de 900 líneas por PR | El sembrador va en tres PR (5, 6 y 7) y la lectura en dos (8a y 8b) |
| Las dos fuentes de datos de ejemplo se desincronizan | Una sola fuente en C# (`SembradorDemo`), que usan la API y el regenerador |

## 8. Cómo comprobarlo

- **CI:** `backend`, `web`, `datos-personales` y `docker` en verde.
- **Comprobador:** un PR de prueba con un teléfono o un correo inventados en un archivo hace fallar el CI.
- **En local:** `regenerar-datos-demo.ps1` en una carpeta temporal y después `docker run` en un puerto asignado (p. ej. 4290). Hay que ver:
  - Inicio con vencidos de hoy;
  - en el tablero, todos los estados;
  - una ficha con su preparación Lista (PDF en la pestaña CV, veredicto y dudas) y un envío Enviado con su confirmación;
  - en el Perfil, propuestas sin «Aceptar»;
  - en Ajustes, «En la demo el correo está apagado»;
  - el aviso de Demo.
- **Con `curl` contra la URL pública:**
  - `POST /api/candidaturas/{id}/preparaciones`, `/api/agentes/analizar/{id}`, `/api/correo/conectar` y `/api/perfil/secciones/0` → 403;
  - `/scalar` y `/openapi/v1.json` → 404;
  - ráfaga → 429.
- **Después de una hora,** lo que haya cambiado un visitante ha vuelto a los datos de ejemplo.

## Pendientes de la auditoría del PR 4 (04/12) para otros PR
- PR5: Curriculum de la demo regenerada cada hora con la BD; nada real en lo sembrado (A1).
- PR8: decidir si documentos/importación son solo lectura en Demo (A1).
- PR9: AllowedHosts concreto (nunca *) exigido al arrancar (A2); MaxRequestBodySize ~64KB + AddRateLimiter por IP (M1); la imagen no copia appsettings.Local.json.
## Pendientes de la revisión del PR 1 para los PR 2 y 3
- Auditoría historial: traer refs/pull/* antes (git fetch origin "+refs/pull/*:refs/remotes/origin/pr/*").
## PR 2 (CI del comprobador), de la auditoría del 04/12: obligatorio
- Solo `pull_request`, NUNCA `pull_request_target` ni workflow_run que pase el secret (oráculo de la lista privada).
- Compilar el comprobador y leer patrones/permitidos desde la rama BASE (checkout aparte de main) y revisar el checkout del PR con --config de la base.
- CODEOWNERS: tools/ComprobarDatosPersonales/**, scripts/datos-personales/**, scripts/comprobar-datos-personales.ps1, .github/workflows/**.
- Avisar visible si el PR toca permitidos/patrones. Secret solo como env: del paso, nunca echo. Nunca subir la salida a artefactos/comentarios.
- Fallar si hay gitlink (160000) o LFS. Forks: decir claro «sin lista privada».
- PR5 (de la 2.ª auditoría de PR4): B1 en Demo rechazar enlaces duros/simbólicos al leer perfil, registro e informes (o el sembrador copia y comprueba); B2 marca `.radar-demo` en la raíz de la Curriculum de la demo.
- PR9: comprobar que ASPNETCORE_HTTP_PORTS de la imagen no abre otro puerto (PR4 ya lo rechaza; verificar en Docker).
- PR9: preferHostingUrls=1 no se rechaza (bool.TryParse); rechazar todo lo que no sea vacío/false. Dockerfile: ENV ASPNETCORE_HTTP_PORTS= y Kestrel__Endpoints__Publico__Url=http://0.0.0.0:<puerto>.
- Comprobador (bajo, tras 4.ª revisión): TrasPrefijo — el prefijo 34 solo para entradas de 9 cifras (Buscador.cs:152). Meterlo en la 1b o en el PR2.
- Comprobador: no lee como texto los flujos NO comprimidos de un PDF (visto en PR5). Arreglar en PR2 o aparte.
