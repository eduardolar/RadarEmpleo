import { nombreCanal } from '../../envios/utils/textos-envio';
import { EnvioEsperaTuOk } from '../interfaces/panel-hoy.interface';

/** Lo que le falta a un envío de «Esperan tu OK», en pocas palabras: «Correo sin enviar», «Envíala por LinkedIn»… */
export function textoEsperaTuOk({
  estado,
  canal,
}: Pick<EnvioEsperaTuOk, 'estado' | 'canal'>): string {
  const correo = canal === 'Correo';
  switch (estado) {
    case 'EsperaTuOk':
      return correo ? 'Correo sin enviar' : `Sin enviar por ${nombreCanal(canal)}`;
    case 'LoTerminasTu':
      return `Envíala por ${nombreCanal(canal)}`;
    case 'NecesitaTuAyuda':
      return 'Necesita tu ayuda';
    case 'SinConfirmar':
      return correo ? '¿Salió el correo?' : '¿Salió la solicitud?';
  }
}
