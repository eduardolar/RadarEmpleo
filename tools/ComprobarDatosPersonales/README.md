# Comprobador de datos personales

Busca datos personales en el árbol de git (`arbol`: lo que hay en el índice, leído de git y no del disco, también el destino de los enlaces simbólicos), en una carpeta (`carpeta <ruta>`, también binarios y la `.db`) o en el historial (`historial`, solo informa; con `--rango <base>..<head>`, solo los commits de un PR, y entonces sale con 1 si encuentra algo). Se lanza con `scripts/comprobar-datos-personales.ps1`.

- **Patrones genéricos:** `scripts/datos-personales/patrones.json` (teléfonos, DNI y NIE con su letra, IBAN, correos de dominios no reservados salvo las de servicio con las que GitHub firma los commits de sus bots: los buzones `support` y `noreply` de `github.com` exacto; rutas con el usuario, LinkedIn, tokens y claves).
- **Excepciones:** `scripts/datos-personales/permitidos.json`, con el texto exacto, el archivo y el motivo. Nunca valen para la lista privada. Su `archivo` (y el `permitidoEn` de un patrón) tiene que nombrar una carpeta o un archivo: quitando una extensión final (`*.md`), algún trozo fijo entre comodines y barras tiene que tener al menos dos letras o cifras (`docs/*.md` y `**/*.spec.ts` valen; `**/*.cs`, `**/*s` y `*a*/**`, no). Es una comprobación heurística: `**/*on` pasa aunque cubra muchos archivos; las excepciones se revisan igual a mano.
- **Lista privada:** en la variable `DATOS_PERSONALES_PRIVADOS` o en un archivo con `--privados`, nunca en el repositorio. Sus hallazgos solo dicen dónde, nunca qué: un dato de los patrones en una línea que toca la lista privada sale solo como «lista privada», y si una excepción coincide con ella, el error no dice cuál.
- **Cifras de la lista privada:** una entrada de solo cifras se busca sin separadores (con `+34` o `0034` delante, también sin el prefijo) y solo como grupo entero: no vale si la toca otra cifra ni si la une a otra un `.`, `,`, `-`, `/` o `:` (así `280015` no sale en `12800151` ni en `3.280.015`), salvo que lo de delante sea el prefijo `34` o `0034` (`+34-612…`). Cada grupo tiene que tener al menos dos cifras: en un SVG (`M2 8 0 0 1 5`) no sale. Las de menos de 6 cifras no se buscan: darían falsos positivos en cualquier número; se avisa de que las hay, sin decir cuántas ni cuáles.
- **Salida:** `archivo:línea · tipo · texto tapado`. Sale con 0 si no hay nada, 1 si encuentra algo y 2 si no ha podido revisarlo todo.

## En el CI

El trabajo «Datos personales» de `.github/workflows/ci.yml` corre en cada PR (al abrirlo, con cada push y al editar su título o su descripción) y en cada push a `main`, nunca con `pull_request_target`:

- Compila el comprobador y lee `patrones.json` y `permitidos.json` **de la rama base** (`--config`); el PR solo aporta lo que se revisa (`--repo`). Avisa si el PR cambia el comprobador o sus reglas.
- Revisa `arbol` (los archivos) y `historial --rango` con los commits nuevos y sus mensajes: los del PR (`<base>..<head>`) o los del push a `main` (`<before>..<sha>`; si es una rama nueva, sin commit anterior, se salta con un aviso). En un PR, también su título y su descripción (`carpeta`, pasados por `env:` a un archivo temporal).
- Falla si hay submódulos, punteros de Git LFS o un `.gitattributes` con `working-tree-encoding`, `filter` o `ident`.
- Mientras corre el comprobador, los comandos de workflow están parados (`::stop-commands::` con un testigo aleatorio): una ruta o un mensaje con «::error::» o «::add-mask::» no hace nada.
- La lista privada sale del secreto `DATOS_PERSONALES_PRIVADOS`, solo en el `env:` del paso que la usa.
- La salida va tapada y nunca se sube a artefactos ni a comentarios.

**Forks y Dependabot (riesgo aceptado):** no reciben el secreto. Su revisión se hace solo con los patrones genéricos, **sale en verde** y avisa de que **no** se ha revisado con la lista privada. Antes de fusionar uno de esos PR, revísalo a mano con `--privados` (`arbol` e `historial --rango`).

### Configuración en GitHub (la hace Eduardo)

1. **El secreto, solo en el Environment:** Settings → Environments → New environment `datos-personales` → Environment secrets → `DATOS_PERSONALES_PRIVADOS`, una entrada por línea (3 caracteres o más; las de solo cifras, 6 o más). **Solo ahí:** si existe como *repository secret* (Settings → Secrets and variables → Actions), bórralo, porque cualquier trabajo podría leerlo sin pasar por el revisor. **Nunca como variable**: las variables se leen en claro.
2. **En ese Environment:**
   - «Required reviewers», **obligatorio**, contigo. Cada ejecución del trabajo espera a que la apruebes; así una rama del propio repositorio con otro `ci.yml` no saca el secreto sin que lo veas.
   - **No** marques «Prevent self-review»: tienes que poder aprobar tus propias ejecuciones.
   - «Deployment branches and tags»: **No restriction**. Con una restricción se rechazan los PR, que corren en `refs/pull/N/merge`.
   - **Antes de aprobar** la ejecución de un PR que toque `.github/`, mira el diff del workflow: es el `ci.yml` del PR el que recibiría el secreto.
3. **Forks:** Settings → Actions → General → «Require approval for all external contributors». No actives «Send secrets to workflows from fork pull requests».
4. **Ruleset de `main`:** exigir PR y los tres checks («Backend (.NET)», «Web (Angular)» y «Datos personales»), con **«Repository admin» en la bypass list**: hace falta para fusionar un PR que añade una excepción (ver «Añadir una excepción»).
5. **CODEOWNERS:** **no** marques «Require review from Code Owners» mientras seas el único colaborador: GitHub no deja aprobar tu propio PR y bloquearía los tuyos. `.github/CODEOWNERS` queda preparado para cuando haya terceros.

## Añadir una excepción

Antes, intenta no necesitarla: un correo de ejemplo va con un dominio reservado (`.example`, `.test`), una ruta con `%USERPROFILE%` o `<usuario>`, y un dato real se quita (nunca se permite).

1. Añade a `scripts/datos-personales/permitidos.json` el texto exacto que sale (sin tapar, tal como está en el archivo, escapado como en JSON), el archivo concreto donde está (no un glob amplio) y el motivo.
2. En local, `scripts/comprobar-datos-personales.ps1` (o `arbol` con `--privados` y la lista privada) tiene que salir con 0.
3. Abre el PR. **Saldrá en rojo** en «Datos personales»: el CI revisa con el `permitidos.json` de `main`, así que la excepción nueva todavía no vale, y avisa de que el PR toca las reglas.
4. Eduardo revisa a mano cada excepción nueva (que el texto sea inventado y el archivo, el justo) y lo fusiona con el bypass de administrador. **Es la única excepción a «solo se fusiona en verde»**: solo vale si lo único que falla es «Datos personales», y solo por las excepciones que el PR añade.
5. A partir de ahí, `main` ya la tiene y los PR siguientes pasan en verde.

## Lo que no ve

No es una garantía: pasar el comprobador no quiere decir que no haya datos personales. Estas son las formas conocidas de que se le escape un dato:

- **Homoglifos:** letras de otros alfabetos que se parecen a las latinas (una «а» cirílica en un apellido) o cifras de otros sistemas. FormKD solo normaliza las formas de ancho completo y similares.
- **Codificaciones:** base64, hexadecimal, URL-encoding, ROT13, texto comprimido que no esté en un zip (de dos niveles como mucho) ni en un flujo FlateDecode de un PDF. Las imágenes de dentro de un zip no se miran.
- **Datos partidos:** un patrón genérico partido entre dos líneas (la lista privada sí se busca a través de los saltos), o un dato repartido entre varios archivos, celdas o variables.
- **Datos escritos de otra forma:** un teléfono con otros separadores o en palabras, un DNI sin su letra, un correo con «(arroba)»…
- **Imágenes y vídeos:** lo que se ve dentro (una captura con un nombre) no se puede leer; solo sus metadatos y cadenas en bruto. Se revisan a ojo.
- **PDF:** el texto con fuentes Identity-H o filtros que no sean FlateDecode no se lee: sale el aviso «PDF: revisar a mano», que se puede permitir en `permitidos.json` cuando ya se ha revisado.
- **Historial:** lo que solo esté en ramas o PR que no se hayan traído (`refs/pull/*`) no se ve. Cada blob binario se lee con la primera ruta que tuvo. Los objetos que ya no alcanza ninguna rama tampoco se miran.
- **Git LFS:** un puntero LFS sale como aviso; el archivo real hay que revisarlo a mano.
