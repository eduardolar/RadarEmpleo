import { FormControl } from '@angular/forms';
import {
  MAXIMO_CARACTERES_SECCION,
  problemaSeccion,
  validarSeccionPerfil,
} from './validar-seccion';

// Los mismos casos que DocumentoPerfilTests (ValidarSeccion) en la API: las dos tienen que decir lo mismo
describe('problemaSeccion', () => {
  it.each([
    '### Front\n- Angular',
    '    ## cuatro espacios: en Markdown es código',
    '---\n- Separador al principio',
    '- Uno\n\n---\n\n- Dos',
    'Texto\n\n===',
    '| a | b |\n|---|---|\n| 1 | 2 |',
    '- - -',
    '#### Cuatro',
    '- C#\tcon tabulador y emoji 😀, € y ñ',
    'texto con espacio\u00A0duro',
    'programadora \u{1F469}\u200D\u{1F4BB} y ❤\u200D\u{1F525}',
    '❤\uFE0F\u200D\u{1F525} y \u{1F3F3}\uFE0F\u200D\u{1F308}',
    '',
  ])('vale %j', (markdown) => {
    expect(problemaSeccion(markdown)).toBeNull();
  });

  it('no deja pasar de 20.000 caracteres', () => {
    expect(problemaSeccion('a'.repeat(MAXIMO_CARACTERES_SECCION))).toBeNull();
    expect(problemaSeccion('a'.repeat(MAXIMO_CARACTERES_SECCION + 1))).toBe(
      'La sección no puede pasar de 20.000 caracteres.',
    );
  });

  const FIN_TITULO =
    ' empieza por «#» o «##», que en el perfil son títulos. Para un apartado dentro de la sección usa «###».';
  const FIN_INVISIBLE =
    ' tiene un carácter invisible, de los que se cuelan al copiar de una web o un PDF. Borra esa línea y escríbela a mano.';

  it.each([
    ['texto\n## Otra', '## Otra'],
    ['##', '##'],
    ['##Pegado', '##Pegado'],
    ['# Título', '# Título'],
    ['uno\r\n\r\n#hashtag', '#hashtag'],
    ['uno\r#', '#'],
    [' ## con espacio delante', '## con espacio delante'],
    ['texto\n   ## tres espacios', '## tres espacios'],
    ['  # Título con dos', '# Título con dos'],
    ['## Una sección con un título muy largo de verdad', '## Una sección con un título m…'],
    ['## \u{1F469} y treinta caracteres justos', '## \u{1F469} y treinta caracteres just…'],
    ['## \u{1F469} y treinta caracteres just', '## \u{1F469} y treinta caracteres just'],
  ])('en %j la línea que empieza por %j es un título y sugiere «###»', (markdown, principio) => {
    expect(problemaSeccion(markdown)).toBe(`La línea que empieza por «${principio}»${FIN_TITULO}`);
  });

  it.each([
    ['Título\n===', '==='],
    ['Título\n---', '---'],
    ['uno\r\nTítulo\r\n   -- ', '--'],
    ['- elemento\n-', '-'],
  ])('en %j la línea que empieza por %j es una raya bajo un texto', (markdown, principio) => {
    expect(problemaSeccion(markdown)).toBe(
      `La línea que empieza por «${principio}» es una raya («===» o «---») justo debajo de un texto, y eso lo convierte en título. Deja una línea en blanco antes o usa «###».`,
    );
  });

  // Lo invisible no se enseña: la línea se nombra por lo que se ve
  it.each([
    ['uno\n\u200Bdos', 'dos'],
    ['pi\u0007tido', 'pitido'],
    ['\uFEFFhola', 'hola'],
    ['uno\u2028dos', 'unodos'],
    ['uno\u2029dos', 'unodos'],
    ['a\u202Eb', 'ab'],
    ['a\u{E0041}b', 'ab'],
    ['a\u3164b', 'ab'],
    ['a\u2800b', 'ab'],
    ['a\u115Fb', 'ab'],
    ['letra\u200Dletra', 'letraletra'],
    ['\u200D\u{1F4BB}', '\u{1F4BB}'],
    ['\u{1F469}\u200D', '\u{1F469}'],
    ['\u{1F469}\u200D a', '\u{1F469} a'],
    ['a\uFE0F\u200Db', 'a\uFE0Fb'],
    ['a\uD800b', 'ab'],
    ['a\uDC00', 'a'],
    ['medio \uD83D par', 'medio  par'],
    ['al final \uD83D', 'al final'],
    ['\u200B Remoto en toda España, con jornada intensiva', 'Remoto en toda España, con jor…'],
  ])('en %j la línea que empieza por %j lleva un invisible', (markdown, principio) => {
    expect(problemaSeccion(markdown)).toBe(
      `La línea que empieza por «${principio}»${FIN_INVISIBLE}`,
    );
  });

  // Si en la línea no queda nada que se vea, se dice su número
  it.each([
    ['x\n\u0085', 2],
    ['\u200B', 1],
    ['uno\n \t\u200B ', 2],
  ])('en %j la línea %i solo lleva invisibles', (markdown, linea) => {
    expect(problemaSeccion(markdown)).toBe(`La línea ${linea}${FIN_INVISIBLE}`);
  });
});

describe('validarSeccionPerfil', () => {
  it('deja el mensaje en el error, como espera mensajeError', () => {
    expect(validarSeccionPerfil(new FormControl('- Remoto'))).toBeNull();
    expect(validarSeccionPerfil(new FormControl('## Mal'))).toEqual({
      seccionPerfil: expect.stringContaining('La línea que empieza por «## Mal» empieza por «#»'),
    });
  });
});
