# Comprobador de datos personales

Busca datos personales en el árbol de git (`arbol`: lo que hay en el índice, leído de git y no del disco, también el destino de los enlaces simbólicos), en una carpeta (`carpeta <ruta>`, también binarios y la `.db`) o en el historial (`historial`, solo informa; con `--rango <base>..<head>`, solo los commits de un PR, y entonces sale con 1 si encuentra algo). Se lanza con `scripts/comprobar-datos-personales.ps1`.

- **Patrones genéricos:** `scripts/datos-personales/patrones.json` (teléfonos, DNI y NIE con su letra, IBAN, correos de dominios no reservados, rutas con el usuario, LinkedIn, tokens y claves).
- **Excepciones:** `scripts/datos-personales/permitidos.json`, con el texto exacto, el archivo y el motivo. Nunca valen para la lista privada. Su `archivo` (y el `permitidoEn` de un patrón) tiene que nombrar una carpeta o un archivo: quitando una extensión final (`*.md`), algún trozo fijo entre comodines y barras tiene que tener al menos dos letras o cifras (`docs/*.md` y `**/*.spec.ts` valen; `**/*.cs`, `**/*s` y `*a*/**`, no). Es una comprobación heurística: `**/*on` pasa aunque cubra muchos archivos; las excepciones se revisan igual a mano.
- **Lista privada:** en la variable `DATOS_PERSONALES_PRIVADOS` o en un archivo con `--privados`, nunca en el repositorio. Sus hallazgos solo dicen dónde, nunca qué: un dato de los patrones en una línea que toca la lista privada sale solo como «lista privada», y si una excepción coincide con ella, el error no dice cuál.
- **Cifras de la lista privada:** una entrada de solo cifras se busca sin separadores (con `+34` o `0034` delante, también sin el prefijo) y solo como grupo entero: no vale si la toca otra cifra ni si la une a otra un `.`, `,`, `-`, `/` o `:` (así `280015` no sale en `12800151` ni en `3.280.015`), salvo que lo de delante sea el prefijo `34` o `0034` (`+34-612…`). Cada grupo tiene que tener al menos dos cifras: en un SVG (`M2 8 0 0 1 5`) no sale. Las de menos de 6 cifras no se buscan: darían falsos positivos en cualquier número; se avisa de que las hay, sin decir cuántas ni cuáles.
- **Salida:** `archivo:línea · tipo · texto tapado`. Sale con 0 si no hay nada, 1 si encuentra algo y 2 si no ha podido revisarlo todo.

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
