# Cómo se trabaja en RadarEmpleo

RadarEmpleo lo construyo con Claude Code y un equipo de agentes con papeles fijos. Yo decido qué se hace y en qué orden, apruebo las decisiones de cada plan y doy el OK a todo lo que gasta uso de Claude de verdad o toca mis archivos. Aquí está cómo se organiza ese trabajo y lo que hemos aprendido por el camino. La historia está en [HISTORIA.md](HISTORIA.md) y las decisiones en [DECISIONES.md](DECISIONES.md).

## El equipo

La sesión principal de Claude Code hace de jefe de proyecto. Los subagentes no pueden llamarse entre ellos, así que la sesión principal reparte el trabajo, junta los resultados y me pasa las decisiones.

| Papel | Qué hace | Qué no hace |
|---|---|---|
| **Arquitecto** | Lee el código y los planes y prepara el plan de la fase: modelo, endpoints, pantallas, riesgos, tests y PR en los que se trocea. Deja las decisiones abiertas con una opción recomendada. | No escribe código. |
| **Desarrollador .NET** y **desarrollador Angular** | Implementan un PR del plan en su rama, con build y tests en verde. | No suben nada a GitHub. |
| **Revisor .NET** y **revisor Angular** | Buscan errores reales y los clasifican en grave, medio y menor, con el archivo y la línea. | No modifican código. |
| **Experto en UX** | Revisa los flujos y los textos para que se entiendan sin ayuda y con pocos pasos. Puede trabajar solo en modo auditoría. | |
| **Tester** | Compila, pasa los tests y prueba la app en un Chrome sin ventana, por script, con BD y carpetas temporales. Informa de los fallos con los pasos para reproducirlos. | No arregla código. |
| **Auditor de seguridad** | Al cerrar cada fase que lanza procesos o escribe archivos, busca fallos como lo haría un atacante en toda la app y reproduce cada uno. | No modifica código. |

Desde el 29/11 las normas fijas van dentro de la definición de cada agente: worktree, commits, puertos, BD temporal, nada de navegadores visibles y nada de Claude real sin permiso. Así los encargos solo dicen la rama, los puertos y la tarea.

## Una fase de principio a fin

1. **Plan.** El arquitecto escribe el plan de la fase (están en [planes/](planes/); los de las fases cerradas, en [planes/cerrados/](planes/cerrados/)) con sus decisiones. Yo las apruebo, casi siempre la opción recomendada, y quedan apuntadas en el plan.
2. **Troceo.** El plan ya llega partido en PR pequeños. Indica cuáles pueden ir en paralelo y cuáles dependen de otro. Por ejemplo, la F8 tiene frentes A (documentos), B (dominio y reglas), C (tareas), D (orquestador, en serie) y E (front).
3. **Desarrollo.** Cada PR en su rama y en su propio worktree.
4. **Revisión.** El revisor de código, el tester y el experto en UX trabajan a la vez.
5. **Arreglos.** Se arregla lo grave y lo medio. Lo menor va a una lista de pendientes en el plan.
6. **Revisión solo de lo corregido.** El revisor mira el diff de los arreglos y el tester repite solo los casos que fallaron, con los scripts que guardó.
7. **CI.** Push, PR contra `main` y esperar a GitHub Actions.
8. **Comprobar el commit.** Antes de fusionar, se compara el último commit del PR en GitHub con el que se revisó (`gh pr view N --json headRefOid` frente a `git rev-parse HEAD`). Si no coinciden, se sube y se vuelve a esperar al CI. Y se espera a la ejecución del código, no a cualquiera: al editar la descripción se lanza otra que solo pasa «Datos personales» y deja los demás trabajos como omitidos, así que puede salir en verde con los tests aún corriendo. Si `main` ha avanzado mientras tanto, se pone el PR al día con `gh pr update-branch N`, que añade un merge de `main` en la rama, y se espera otra vez al CI: así lo que se fusiona ha pasado los tests junto con lo último de `main`.
9. **Fusionar.** Un PR revisado, sin nada grave ni medio y con el CI en verde se fusiona sin esperar a que yo lo mire.
10. **Cierre de la fase.** Auditoría de seguridad, repaso de UX general, documentación (plan, guía de diseño, README) y pruebas con Claude de verdad, cada una con mi OK y su tope.

## Worktrees en paralelo

Al principio el trabajo iba en fila: cada PR se apoyaba en el anterior. Desde el 29/11, cada frente que no choca con otro va en su propio `git worktree`, en una carpeta temporal fuera del repo (`radar-wt/<frente>`), y varios agentes trabajan a la vez. Con la F8 y la F14 llegó a haber cinco frentes en marcha.

Desde el 04/12 la regla es que siempre haya tres o cuatro agentes construyendo. Para que nadie espere, la revisión de una subfase se lanza mientras se arregla la anterior, y la subfase siguiente puede partir de la rama de otra que aún no se ha fusionado. Ese día, por ejemplo, el panel de progreso de la F8 (E3) seguía en revisión mientras el aviso global (E3b) ya se construía encima de su rama.

Lo que hace falta para que funcione:
- **Cada agente con su carpeta temporal y sus puertos.** El 14/11, el tester y el auditor compartieron carpeta y puertos y el tester borró archivos y tocó la BD del auditor.
- **Ponerse al día con `main` antes de la última revisión.** Dos PR pueden no chocar en el texto y aun así romperse juntos: C2 y D1 tocaban las mismas definiciones de tareas. Antes de fusionar el segundo, se compila y se pasan los tests con los dos juntos.
- **Lo que cruza fases, cuanto antes.** El plan de la F14 tiene un PR de «enganche» (`f14b-1`) con todo lo que también toca la F8 (el enum de tareas, las definiciones, la configuración), para fusionarlo pronto y no pelearse después.
- **Los worktrees se crean a mano** con `git worktree add`. Los automáticos fallaban en Windows por la letra de la unidad (`c:` frente a `C:`).
- **Las migraciones, en fila aunque las ramas vayan en paralelo.** EF ordena las migraciones por la fecha de su nombre y cada una guarda en su `.Designer.cs` el modelo entero. El 05/12, tres ramas en paralelo (#165, #168 y #169) traían cada una su migración. Al apilar, la de cada rama se borró y se volvió a generar encima de la anterior, ya fusionada o de la rama de debajo: así cada una tiene una fecha posterior y un modelo completo, con las columnas de las otras. Dejarla como estaba habría dejado un `.Designer.cs` sin los cambios de las otras dos.

## Commits pequeños y un PR por subfase

- Un commit por paso lógico (dominio con sus tests, migración, servicio, API, una pantalla, documentación), y cada uno compila y pasa sus tests.
- Las migraciones generadas (`.Designer.cs` y el snapshot) van en su propio commit.
- Los PR tienen como mucho unas 800–1.000 líneas sin lo generado. Si una subfase pasa de eso, se trocea en PR encadenados.
- Los mensajes de commit dicen en español qué cambia para quien usa la app o para el código: «un .docx con partes partidas en trozos se rechaza antes de abrirlo, y pide guardarlo de nuevo en Word». Los arreglos de una revisión lo dicen: «(revisión)».
- La descripción de cada PR cuenta qué cambia, cómo se ha probado, qué dijo la revisión y qué queda para después.

Esto no fue así desde el principio: los commits de F0 a F6 tenían miles de líneas (ver [D09](DECISIONES.md#d09)).

**PR apilados.** Cuando una pieza pasa del tope de unas 900 líneas, se parte en PR que se apoyan uno en otro, cada uno con su revisión, y se fusionan en orden. El front de la F14b fue en cuatro (#100 → #102 → #104 → #106): el servicio, las tarjetas, el bloque para pedir y la página. El panel y el aviso de la F8 fueron en dos (#103 → #105), y el lector de adjuntos y el borrador de la F9 también (#99 → #101). Si uno se pasa un poco, la descripción lo dice y por qué: el #84 llegó a 974 líneas, casi todo tests de la revisión. El PR 7 de la F10 se partió al construirlo: los servicios en el #208 y la hoja que los usa en el #209, que aun así pasó de lo habitual por los tests.

**Nada se sube sin las tres miradas.** Antes del push, cada PR pasa por el revisor de código, el experto en UX y el tester con Chrome sin ventana. Si sale algo grave o medio, se arregla y se repite solo lo que falló. Con esa cadena en paralelo, el 04/12 se fusionaron 45 PR (del #78 al #122): la F8 con su prueba real, la F14 y la F9 cerradas en el código y los dos primeros trozos de la F13.

## Pruebas sin tocar nada real

- **Siempre con una BD y carpetas temporales.** La app arranca con `--RadarEmpleo:RutaBaseDatos` y `--RadarEmpleo:CarpetaCurriculum` apuntando a una carpeta temporal con `datos-ejemplo/`. Nunca con la BD de verdad ni con la carpeta Curriculum de verdad. Los tests de la API hacen lo mismo con `FabricaApi`, que además aplica las migraciones en cada arranque.
- **Puertos reservados.** La demo local con datos inventados usa sus propios puertos, y cada agente de pruebas recibe los suyos.
- **Procesos ocultos.** Sin ventanas y sin traer nada al frente: nada de abrir el navegador de quien está trabajando. Las comprobaciones en navegador van con Chrome `--headless=new` por script.
- **Claude falso por defecto.** `Agentes:Ejecutor=Falso` responde lo programado sin lanzar nada, y la descarga de ofertas también es falsa. El falso solo arranca con una BD que no sea la de por defecto, y solo escribe bajo la carpeta temporal del sistema. Lo mismo pasa con `ConversorPdfFalso` para Word.
- **Claude y Word de verdad, solo con permiso.** Cada prueba real tiene su OK, su tope de gasto y su plan («si se corta, no se relanza sin preguntar»). Se hace sobre copias, y al terminar se comprueba que el hash de los originales no ha cambiado. Los tests con Word real están marcados y solo corren con `RADAR_PRUEBA_WORD=1`.

## Prettier y el CI

El CI (GitHub Actions) corre en ubuntu, en cada PR y en cada push a `main`, con cuatro trabajos: .NET (restore, build en Release, tests), Angular (`npm ci`, `npx prettier --check src`, tests con Vitest y `ng build`), «Datos personales» (el comprobador) e «Imagen de la demo» (construye la imagen de Docker y la prueba).

Desde el 06/12 ([D64](DECISIONES.md#d64)), un push nuevo a un PR cancela la ejecución anterior (en `main` no), cada trabajo tiene un tiempo máximo, el build de .NET trata los avisos como errores y el paso de tests exige un mínimo de tests descubiertos. Dependabot propone cada semana los parches y las menores de NuGet, npm, Docker y Actions; los saltos de versión mayor se hacen a mano.

- **Desde el #18 hay `.gitattributes`** con `* text=auto eol=lf`. La copia de trabajo de Windows va en LF, igual que el CI, y basta con `cd web && npx prettier --check src` antes de subir.
- CRLF solo en `.ps1`, `.cmd` y `.bat`, porque Windows PowerShell 5.1 los quiere así. Los binarios están marcados: el PDF de ejemplo se dañaba al tratarse como texto.
- `git add --renormalize .` puede meter en el índice binarios mal tratados. Hay que mirar `git status` antes de confirmar.
- **Linux es el árbitro.** Lo que solo tiene sentido en Windows (enlaces, Job Objects, Word) va con `FactSoloWindows` y sale como omitido con su motivo, nunca con un `return` que lo da por bueno.

## Lecciones aprendidas

- **Un test en verde no prueba nada si no puede fallar.** Unos 30 tests salían verdes en Linux sin ejecutar nada (#16). En el #70, un test pasaba en Windows porque el sistema no deja borrar un archivo abierto, no porque la regla funcionara. Para cada test importa saber qué lo haría fallar. En la F8 volvió a pasar en el front: un test de foco seguía en verde aunque se borrara la lógica que debía probar.
- **Los tests pueden salir en rojo sin que falle ninguno.** Un `import()` sin `.catch` terminaba después de destruir el entorno de pruebas (NG0205), y la ejecución salía con error aunque todos los tests pasaran. En el CI eso es rojo.
- **Comprobar lo que dice la documentación antes de construir encima.** El paso 0 de la F7 cambió el diseño en cuatro sitios, y la F8 se replanteó por lo que salió ahí ([D05](DECISIONES.md#d05), [D10](DECISIONES.md#d10)).
- **Lo caro de un LLM puede ser la salida, no la entrada.** Partir el texto no bastó; hubo que recortar lo que devuelve ([D18](DECISIONES.md#d18)).
- **Un alias de modelo puede no ser el modelo que crees.** Se escribe el id completo y se deja configurable.
- **Lo que propone Claude no se aplica solo.** Ni estados, ni candidaturas, ni cambios en mis archivos ([D19](DECISIONES.md#d19)).
- **Un archivo pequeño puede tirar el proceso.** Un .docx de 30 KB con tablas anidadas provocaba un `Stack overflow` imposible de capturar. Con lo que viene de fuera se revisa la estructura antes de dárselo a una librería.
- **Lo que se fusiona tiene que ser lo que se revisó.** El #44 se fusionó sin sus arreglos. Ahora se comprueba el commit antes de fusionar.
- **Los avisos de Prettier no se descartan «porque será el CRLF».** El 14/11 el CI se rompió así dos veces seguidas.
- **Las revisiones en serie son el cuello de botella.** Revisar en paralelo, bloquear solo por lo grave y lo medio y repetir solo lo que falló ([D22](DECISIONES.md#d22)).
- **«Reintentar» solo debe repetir lo que falló.** En la F8, un fallo al copiar archivos hacía repetir también la revisión con Claude, que ya estaba pagada y aprobada ([D31](DECISIONES.md#d31)).
- **Una errata puede no estar escrita en ningún sitio.** «La ruta de el CV de partida» no aparecía en el código: salía al juntar «La ruta de {nombre}» con un nombre que empezaba por «el». Buscar en los literales no la encontraba; hay que leer los textos tal como salen (#107).
- **Lo que no se puede deshacer lleva otra regla.** En la app casi todo tiene «Deshacer», así que Intro para guardar es cómodo. En el correo no hay vuelta atrás y el Intro deja de enviar ([D35](DECISIONES.md#d35)).
- **Dos PR en verde pueden salir en rojo juntos, también por un texto.** El #112 pasó los avisos a impersonal («No he podido leer…» a «No se ha podido leer…») mientras el #111 traía un test que esperaba el texto viejo. Cada uno pasaba solo; juntos, el CI del #112 salió en rojo. Es la misma lección de C2 y D1: antes de fusionar, compilar y pasar los tests con `main` al día.
- **Un test que falla a veces se arregla, no se relanza.** Volver a lanzar el CI saca un PR adelante, pero el fallo sigue ahí para el siguiente. El CI de la demo cerrada (#117) salió en rojo por el test de rastreo («Expected Null, Actual Number») y pasó al relanzarlo. Ese test dependía de quién llegaba antes, la API o el Claude falso; se arregló haciendo que el falso espere al test, sin pausas ni reintentos, y se ejecutó 30 veces seguidas (#122).
- **La prueba real encuentra lo que el falso no puede.** Con `claude` y Word de verdad salieron la fecha de la carta, los nombres de archivo con stacks de varias palabras, el límite de uso de Claude y las sugerencias sobre partes fijas que nadie aplicaba (#116, #121). Ningún test los habría pillado, porque los tests responden lo que se les programa.
- **Lo que no debe pasar, que no pueda pasar.** En la demo, un archivo de configuración local de más bastaba para enseñar datos reales. El arreglo no fue «acordarse de no ponerlo», sino que la demo lo quite y no arranque si algo podría tocar datos de verdad ([D40](DECISIONES.md#d40)).
- **El comprobador de datos personales también lee la descripción del PR.** El trabajo «Datos personales» del CI revisa el árbol, cada commit con su mensaje, el título y la descripción. Se relanza solo al editar el título o la descripción (`types: [..., edited]` en `ci.yml`), sin repetir los demás trabajos; así, corregir un dato en la descripción se comprueba al momento. Y como mira cada commit, un dato que entró en uno no se arregla con otro encima: el #163 se cerró y su rama se rehízo sin la ruta de ejemplo con nombre de usuario que llevaba un test (#164).
- **Un comprobador de seguridad también se revisa como un atacante.** El de datos personales pasó cuatro rondas, y cada una encontró una forma nueva de que se le escapara un dato o de tirarlo (un emoji, un zip que se infla al abrirlo, un archivo renombrado en el historial). Por eso su README dice lo que no ve.
- **Un dato inventado también tiene que parecer inventado.** Un test que comprueba que el token del móvil no sale hacia una dirección con una `@` tras el puerto llevaba un dominio cualquiera, y el comprobador lo leyó como un correo. Con los tests de las respuestas de formulario pasa al revés: necesitan teléfonos y DNI inventados que sí cuenten como dato personal, y el comprobador los frena (#192). La salida es la misma en los dos casos: dominios reservados como `example.com`, y si el dato tiene que parecer real, una excepción en `permitidos.json` con su texto exacto y su motivo, que llegue a `main` antes que el test, porque el CI lee la configuración de la rama base.
- **Un check en verde no es lo mismo que los tests en verde.** El #210 se fusionó cuando terminó en verde la ejecución corta que lanzó editar su descripción, con el trabajo de .NET de la ejecución del código aún en marcha. Pasó, y `main` siguió en verde, pero se fusionó sin esperar a los tests. Antes de fusionar hay que mirar que Backend, Web e Imagen de la demo hayan terminado en el último commit, no solo que no haya nada en rojo.
- **En un cerrojo, todo lo que decide va dentro, también la hora.** El límite de canjes del QR se comprobaba con un cerrojo, pero la hora se leía antes de tomarlo. Con muchas peticiones a la vez, una con la hora un poco anterior entraba después y el límite creía que el reloj iba hacia atrás y vaciaba la cuenta (#206). Ahora lo prueba un test que lanza 64 canjes a la vez y exige exactamente 5 fallos: con uno o dos a la vez el fallo no sale nunca.
- **Un test con un tope de tiempo fijo acaba fallando con el PC cargado.** Tres tests medían en segundos y fallaban cuando el equipo iba lento (#189). Lo que se quiere probar es que el coste no se dispara, así que ahora se mide en proporción, con un tope alto solo para un atasco de verdad.
- **Planificar en trozos desde el principio sale mejor que partir al final.**
- **Primero que funcione, luego que sea barato** ([D13](DECISIONES.md#d13)). Pero con topes desde el primer día, para que «que funcione» nunca pueda salir caro.
- **El plan siempre se queda corto en tiempo.** La F7 estaba en 2,5 días y llevó unas dos semanas, con pruebas reales y auditorías de seguridad, de tests y de UX. Las estimaciones ahora parten de lo que de verdad ha costado.
