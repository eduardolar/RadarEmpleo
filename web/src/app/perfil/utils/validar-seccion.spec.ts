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
    ' empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.';
  const FIN_INVISIBLE =
    ' tiene un carácter invisible, de los que se cuelan al copiar de una web o un PDF. Borra esa línea y escríbela a mano.';

  it.each([
    ['texto\n## Otra', '## Otra', 2],
    ['##', '##', 1],
    ['##Pegado', '##Pegado', 1],
    ['# Título', '# Título', 1],
    ['uno\r\n\r\n#hashtag', '#hashtag', 3],
    ['uno\r#', '#', 2],
    [' ## con espacio delante', '## con espacio delante', 1],
    ['texto\n   ## tres espacios', '## tres espacios', 2],
    ['  # Título con dos', '# Título con dos', 1],
    ['## Una sección con un título muy largo de verdad', '## Una sección con un título m…', 1],
    ['## \u{1F469} y treinta caracteres justos', '## \u{1F469} y treinta caracteres just…', 1],
    ['## \u{1F469} y treinta caracteres just', '## \u{1F469} y treinta caracteres just', 1],
  ])('en %j la línea %j (la %i) es un título y sugiere «###»', (markdown, principio, linea) => {
    expect(problemaSeccion(markdown)).toBe(`La línea ${linea} («${principio}»)${FIN_TITULO}`);
  });

  it.each([
    ['Título\n===', '===', 2],
    ['Título\n---', '---', 2],
    ['uno\r\nTítulo\r\n   -- ', '--', 3],
    ['- elemento\n-', '-', 2],
  ])('en %j la línea %j (la %i) es una raya bajo un texto', (markdown, principio, linea) => {
    expect(problemaSeccion(markdown)).toBe(
      `La línea ${linea} («${principio}») es una raya justo debajo de un texto, y eso convierte ese texto en un título. Deja una línea en blanco antes de la raya.`,
    );
  });

  // Lo invisible no se enseña: la línea se nombra por lo que se ve
  it.each([
    ['uno\n\u200Bdos', 'dos', 2],
    ['pi\u0007tido', 'pitido', 1],
    ['\uFEFFhola', 'hola', 1],
    ['uno\u2028dos', 'unodos', 1],
    ['uno\u2029dos', 'unodos', 1],
    ['a\u202Eb', 'ab', 1],
    ['a\u{E0041}b', 'ab', 1],
    ['a\u3164b', 'ab', 1],
    ['a\u2800b', 'ab', 1],
    ['a\u115Fb', 'ab', 1],
    ['letra\u200Dletra', 'letraletra', 1],
    ['\u200D\u{1F4BB}', '\u{1F4BB}', 1],
    ['\u{1F469}\u200D', '\u{1F469}', 1],
    ['\u{1F469}\u200D a', '\u{1F469} a', 1],
    ['a\uFE0F\u200Db', 'a\uFE0Fb', 1],
    ['a\uD800b', 'ab', 1],
    ['a\uDC00', 'a', 1],
    ['medio \uD83D par', 'medio  par', 1],
    ['al final \uD83D', 'al final', 1],
    ['\u200B Remoto en toda España, con jornada intensiva', 'Remoto en toda España, con jor…', 1],
  ])('en %j la línea %j (la %i) lleva un invisible', (markdown, principio, linea) => {
    expect(problemaSeccion(markdown)).toBe(`La línea ${linea} («${principio}»)${FIN_INVISIBLE}`);
  });

  // Un invisible justo en la posición 30 se quita antes de cortar: salen 30 caracteres que se ven
  // (con el «3» de después) y no 29. Igual en DocumentoPerfilTests.
  it('quita un invisible en la posición 30 antes de cortar', () => {
    expect(problemaSeccion('uno\nabcdefghijklmnopqrstuvwxyz012\u200B3456')).toBe(
      `La línea 2 («abcdefghijklmnopqrstuvwxyz0123…»)${FIN_INVISIBLE}`,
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
      seccionPerfil:
        'La línea 1 («## Mal») empieza como un título de sección: una línea dentro de la sección no puede empezar así. Quita los signos del principio.',
    });
  });
});
