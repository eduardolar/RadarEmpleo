import qrcode from 'qrcode-generator';

/** El margen blanco alrededor, en módulos: los lectores necesitan 4 para encontrar el código */
export const MARGEN_QR = 4;

export interface DibujoQr {
  /** Lado del `viewBox`, en módulos, con el margen */
  lado: number;
  /** Todos los módulos oscuros en un solo camino SVG */
  camino: string;
}

/**
 * Dibuja el QR de `texto` para pintarlo con un `<path>` (sin `innerHTML`). Corrección M: aguanta
 * reflejos y una pantalla algo sucia sin que el código crezca mucho
 */
export function dibujarQr(texto: string): DibujoQr {
  const qr = qrcode(0, 'M');
  qr.addData(texto);
  qr.make();
  const modulos = qr.getModuleCount();
  const partes: string[] = [];
  for (let fila = 0; fila < modulos; fila++) {
    for (let columna = 0; columna < modulos; columna++) {
      if (qr.isDark(fila, columna)) {
        partes.push(`M${columna + MARGEN_QR} ${fila + MARGEN_QR}h1v1h-1z`);
      }
    }
  }
  return { lado: modulos + 2 * MARGEN_QR, camino: partes.join('') };
}
