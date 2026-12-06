import { MAXIMO_PREGUNTA, preguntaHabitual } from './respuestas-habituales';

describe('preguntaHabitual', () => {
  it('quita los asteriscos, la «\» y los «:» del final y los espacios', () => {
    expect(preguntaHabitual('  ¿Nivel de **inglés**?: ')).toBe('¿Nivel de inglés?');
    expect(preguntaHabitual('¿Ruta C:\\')).toBe('¿Ruta C:');
  });

  it('una pregunta de más de 200 caracteres se recorta con «…»', () => {
    const larga = preguntaHabitual('a'.repeat(450));
    expect(larga).toHaveLength(MAXIMO_PREGUNTA);
    expect(larga.endsWith('…')).toBe(true);
    expect(preguntaHabitual('b'.repeat(MAXIMO_PREGUNTA))).toBe('b'.repeat(MAXIMO_PREGUNTA));
  });
});
