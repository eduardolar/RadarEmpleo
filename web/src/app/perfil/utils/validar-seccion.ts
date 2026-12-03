import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

// Las mismas reglas y textos que DocumentoPerfil.ValidarSeccion en la API: así el error sale al
// escribir, antes de guardar. Si cambian allí, hay que cambiarlas aquí.

/** Lo más largo que puede ser el cuerpo de una sección, en caracteres (unidades UTF-16, como en .NET) */
export const MAXIMO_CARACTERES_SECCION = 20_000;

const SALTO_DE_LINEA = /\r\n|\r|\n/;

/** «#» o «##» al principio, también con hasta tres espacios delante: en el perfil son títulos */
const TITULO = /^ {0,3}##?(?!#)/;

/** Una raya de «=» o «-»: debajo de una línea con texto, Markdown la convierte en título */
const RAYA_DE_TITULO = /^ {0,3}(=+|-+)[ \t]*$/;

/** Control (salvo el tabulador), formato invisible y separadores de línea o párrafo */
const INVISIBLE = /^(?:\p{Cc}|\p{Cf}|\p{Zl}|\p{Zp})$/u;

/** Rellenos que se ven en blanco */
const RELLENOS = new Set([0x115f, 0x2800, 0x3164]);

const SIMBOLO = /^\p{So}$/u;

/** U+200D une dos emojis en uno: solo vale entre dos emojis */
const UNIDOR_EMOJIS = 0x200d;

/** U+FE0F pide dibujar como emoji el carácter de antes: no cuenta como vecino del unidor */
const SELECTOR_EMOJI = 0xfe0f;

/** Cuántos caracteres de la línea con el problema se enseñan para encontrarla */
const PRINCIPIO_LINEA = 30;

interface Problema {
  mensaje: string;
  /** La línea donde está, o null si es de toda la sección (demasiado larga) */
  linea: string | null;
}

/**
 * Qué le pasa al cuerpo de una sección del perfil, con el mismo texto que daría la API, o null si
 * vale. Va línea a línea y para en el primer problema.
 */
export function problemaSeccion(markdown: string): string | null {
  return buscarProblema(markdown)?.mensaje ?? null;
}

/**
 * El principio de la línea con el problema («## Otra secci…»), para encontrarla sin contar líneas,
 * o null si el problema no es de una línea
 */
export function principioLineaConProblema(markdown: string): string | null {
  const linea = buscarProblema(markdown)?.linea ?? null;
  if (linea === null) {
    return null;
  }
  const caracteres = [...linea];
  return caracteres.length > PRINCIPIO_LINEA
    ? caracteres.slice(0, PRINCIPIO_LINEA).join('') + '…'
    : linea;
}

function buscarProblema(markdown: string): Problema | null {
  if (markdown.length > MAXIMO_CARACTERES_SECCION) {
    return { mensaje: 'La sección no puede pasar de 20.000 caracteres.', linea: null };
  }

  const lineas = markdown.split(SALTO_DE_LINEA);
  for (let n = 0; n < lineas.length; n++) {
    const linea = lineas[n];
    const conLinea = (mensaje: string): Problema => ({ mensaje, linea });
    if (TITULO.test(linea)) {
      return conLinea(
        `La línea ${n + 1} empieza por «#» o «##», que en el perfil son títulos. Para un apartado dentro de la sección usa «###».`,
      );
    }
    if (n > 0 && RAYA_DE_TITULO.test(linea) && !esVacia(lineas[n - 1])) {
      return conLinea(
        `La línea ${n + 1} es una raya («===» o «---») justo debajo de un texto, y eso lo convierte en título. Deja una línea en blanco antes o usa «###».`,
      );
    }
    const invisible = caracterInvisible(linea);
    if (invisible !== null) {
      const codigo = invisible.toString(16).toUpperCase().padStart(4, '0');
      return conLinea(
        `La línea ${n + 1} lleva un carácter de control o invisible (U+${codigo}). Quítalo y vuelve a guardar.`,
      );
    }
  }
  return null;
}

/** Validador para el cuadro de texto: el error lleva el mensaje, como espera `mensajeError` */
export const validarSeccionPerfil: ValidatorFn = (
  control: AbstractControl,
): ValidationErrors | null => {
  const problema = typeof control.value === 'string' ? problemaSeccion(control.value) : null;
  return problema ? { seccionPerfil: problema } : null;
};

/** El código del primer carácter que no vale en la línea, o null */
function caracterInvisible(linea: string): number | null {
  let anterior: number | null = null;
  let i = 0;
  while (i < linea.length) {
    const codigo = linea.codePointAt(i)!;
    // Un medio par suplente suelto: codePointAt da la unidad sola, y no vale
    if (codigo >= 0xd800 && codigo <= 0xdfff) {
      return codigo;
    }
    i += codigo > 0xffff ? 2 : 1;
    const siguiente = i < linea.length ? linea.codePointAt(i)! : null;
    const unidorValido =
      codigo === UNIDOR_EMOJIS && esEmoji(anterior) && esEmoji(sinSuplenteSuelto(siguiente));
    if (esInvisible(codigo) && !unidorValido) {
      return codigo;
    }
    // En «❤ + U+FE0F + U+200D + 🔥» cuenta el ❤
    if (codigo !== SELECTOR_EMOJI) {
      anterior = codigo;
    }
  }
  return null;
}

function esInvisible(codigo: number): boolean {
  if (codigo === 0x09) {
    return false;
  }
  return RELLENOS.has(codigo) || INVISIBLE.test(String.fromCodePoint(codigo));
}

/** Fuera del plano básico o símbolo (So): lo que puede ir a cada lado de un unidor */
function esEmoji(codigo: number | null): boolean {
  return codigo !== null && (codigo > 0xffff || SIMBOLO.test(String.fromCodePoint(codigo)));
}

function sinSuplenteSuelto(codigo: number | null): number | null {
  return codigo !== null && codigo >= 0xd800 && codigo <= 0xdfff ? null : codigo;
}

/** Como string.Trim() de .NET: solo espacios (o nada) */
function esVacia(linea: string): boolean {
  return linea.trim().length === 0;
}
