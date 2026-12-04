import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { CODIGOS_ENVIO } from '../interfaces/envio.interface';
import { MENSAJE_CODIGO_ENVIO, tamanoAdjunto, textoErrorEnvio } from './textos-envio';

function error409(codigo?: string): ErrorApi {
  const error: ErrorApi = { estado: 409, mensaje: 'Mensaje de la API.', errores: {} };
  if (codigo !== undefined) {
    error.codigo = codigo;
  }
  return error;
}

describe('textos-envio', () => {
  it('tiene un mensaje para cada código del contrato, sin repetir ninguno', () => {
    const codigos = Object.values(CODIGOS_ENVIO);

    expect(Object.keys(MENSAJE_CODIGO_ENVIO).sort()).toEqual([...codigos].sort());
    const mensajes = Object.values(MENSAJE_CODIGO_ENVIO);
    expect(new Set(mensajes).size).toBe(mensajes.length);
    mensajes.forEach((mensaje) => expect(mensaje).toMatch(/^[A-ZÁÉÍÓÚ].*\.$/));
  });

  it('con un código conocido da su mensaje en vez del de la API', () => {
    expect(textoErrorEnvio(error409('ResumenCambiado'))).toBe(
      'El correo ha cambiado mientras tanto: revisa cómo está ahora y vuelve a enviarlo.',
    );
    expect(textoErrorEnvio(error409('CorreoNoConectado'))).toBe(
      'Tu correo no está conectado. Conéctalo en Ajustes y vuelve a probar.',
    );
    expect(textoErrorEnvio(error409('CuentaCambiada'))).toContain(
      'revisa el correo con la cuenta nueva',
    );
  });

  it('con «Sí, salió» o «No salió», EnvioNoConfirmable dice que tiene que estar sin confirmar', () => {
    const sinConfirmar = 'Solo se puede decir si salió de un correo que está sin confirmar.';

    expect(textoErrorEnvio(error409('EnvioNoConfirmable'), 'ya-enviada')).toBe(sinConfirmar);
    expect(textoErrorEnvio(error409('EnvioNoConfirmable'), 'no-salio')).toBe(sinConfirmar);
    expect(textoErrorEnvio(error409('EnvioNoConfirmable'), 'confirmar')).toBe(
      'Este correo ya no está pendiente: se ha enviado, se está enviando o se ha descartado.',
    );
  });

  it('sin código, o con uno que no conoce, da el mensaje de la API', () => {
    expect(textoErrorEnvio(error409())).toBe('Mensaje de la API.');
    expect(textoErrorEnvio(error409('OtroCodigo'))).toBe('Mensaje de la API.');
    expect(textoErrorEnvio(error409('toString'))).toBe('Mensaje de la API.');
  });

  it('da el tamaño de un adjunto en bytes, KB o MB', () => {
    expect(tamanoAdjunto(512)).toBe('512 bytes');
    expect(tamanoAdjunto(182_000)).toBe('178 KB');
    expect(tamanoAdjunto(1024 * 1024 - 1)).toBe('1 MB');
    expect(tamanoAdjunto(1_258_291)).toBe('1,2 MB');
  });
});
