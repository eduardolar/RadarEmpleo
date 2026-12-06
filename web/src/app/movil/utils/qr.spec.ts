import { dibujarQr, MARGEN_QR } from './qr';

const URL =
  'https://radar-pc.tail0000.ts.net/vincular#c=abcdefghijklmnopqrstuvwxyzABCDEFGHIJ0123-_6';

describe('dibujarQr', () => {
  it('deja el margen de 4 módulos y empieza por la esquina de arriba a la izquierda', () => {
    const { lado, camino } = dibujarQr(URL);
    const modulos = lado - 2 * MARGEN_QR;

    // Versión 1 a 40: de 21 a 177 módulos, de 4 en 4
    expect((modulos - 21) % 4).toBe(0);
    expect(camino.startsWith(`M${MARGEN_QR} ${MARGEN_QR}h1v1h-1z`)).toBe(true);
    // Las tres esquinas de búsqueda: el último módulo de la fila 0 y el de la columna 0, oscuros
    expect(camino).toContain(`M${lado - MARGEN_QR - 1} ${MARGEN_QR}h1v1h-1z`);
    expect(camino).toContain(`M${MARGEN_QR} ${lado - MARGEN_QR - 1}h1v1h-1z`);
  });

  it('el mismo texto da el mismo dibujo, y otro texto, otro', () => {
    expect(dibujarQr(URL)).toEqual(dibujarQr(URL));
    expect(dibujarQr(URL).camino).not.toBe(dibujarQr(`${URL}x`).camino);
  });
});
