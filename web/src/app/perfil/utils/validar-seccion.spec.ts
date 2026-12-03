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
    'texto con espacio duro',
    'programadora \u{1F469}‍\u{1F4BB} y ❤‍\u{1F525}',
    '❤️‍\u{1F525} y \u{1F3F3}️‍\u{1F308}',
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

  it.each([
    ['texto\n## Otra', 2],
    ['##', 1],
    ['##Pegado', 1],
    ['# Título', 1],
    ['uno\r\n\r\n#hashtag', 3],
    ['uno\r#', 2],
    [' ## con espacio delante', 1],
    ['texto\n   ## tres espacios', 2],
    ['  # Título con dos', 1],
  ])('en %j la línea %i es un título y sugiere «###»', (markdown, linea) => {
    expect(problemaSeccion(markdown)).toBe(
      `La línea ${linea} empieza por «#» o «##», que en el perfil son títulos. Para un apartado dentro de la sección usa «###».`,
    );
  });

  it.each([
    ['Título\n===', 2],
    ['Título\n---', 2],
    ['uno\r\nTítulo\r\n   -- ', 3],
    ['- elemento\n-', 2],
  ])('en %j la línea %i es una raya bajo un texto', (markdown, linea) => {
    expect(problemaSeccion(markdown)).toBe(
      `La línea ${linea} es una raya («===» o «---») justo debajo de un texto, y eso lo convierte en título. Deja una línea en blanco antes o usa «###».`,
    );
  });

  it.each([
    ['uno\n​dos', 2, '200B'],
    ['pi\u0007tido', 1, '0007'],
    ['﻿hola', 1, 'FEFF'],
    ['uno dos', 1, '2028'],
    ['uno dos', 1, '2029'],
    ['a‮b', 1, '202E'],
    ['x\n\u0085', 2, '0085'],
    ['a\u{E0041}b', 1, 'E0041'],
    ['aㅤb', 1, '3164'],
    ['a⠀b', 1, '2800'],
    ['aᅟb', 1, '115F'],
    ['letra‍letra', 1, '200D'],
    ['‍\u{1F4BB}', 1, '200D'],
    ['\u{1F469}‍', 1, '200D'],
    ['\u{1F469}‍ a', 1, '200D'],
    ['a️‍b', 1, '200D'],
    ['a\uD800b', 1, 'D800'],
    ['a\uDC00', 1, 'DC00'],
  ])('en %j la línea %i lleva U+%s', (markdown, linea, codigo) => {
    expect(problemaSeccion(markdown)).toBe(
      `La línea ${linea} lleva un carácter de control o invisible (U+${codigo}). Quítalo y vuelve a guardar.`,
    );
  });
});

describe('validarSeccionPerfil', () => {
  it('deja el mensaje en el error, como espera mensajeError', () => {
    expect(validarSeccionPerfil(new FormControl('- Remoto'))).toBeNull();
    expect(validarSeccionPerfil(new FormControl('## Mal'))).toEqual({
      seccionPerfil: expect.stringContaining('La línea 1 empieza por «#»'),
    });
  });
});
