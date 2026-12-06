import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { CODIGOS_ENVIO } from '../interfaces/envio.interface';
import {
  MENSAJE_CODIGO_ENVIO,
  TEXTO_ADJUNTO_CAMBIADO_SIN_BOTON,
  nombreCanal,
  origenRespuesta,
  resumenRespuestas,
  tamanoAdjunto,
  textoErrorEnvio,
  textoErrorPortal,
} from './textos-envio';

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

  it('al enviar, CandidaturaNoPreparada dice que ha salido de Preparada y que se descarte; al crear, el de siempre', () => {
    const yaNo =
      'Esta candidatura ya no está como Preparada: el correo no se envía. Descártalo en la ficha.';

    expect(textoErrorEnvio(error409('CandidaturaNoPreparada'), 'enviar')).toBe(yaNo);
    expect(textoErrorEnvio(error409('CandidaturaNoPreparada'), 'confirmar')).toBe(yaNo);
    expect(textoErrorEnvio(error409('CandidaturaNoPreparada'), 'crear')).toBe(
      'Solo se puede enviar por correo una candidatura en el estado «Preparada».',
    );
  });

  it('con un PDF que falla da el detail de la API (qué PDF y cuánto ocupa), o el genérico sin él', () => {
    for (const codigo of ['AdjuntoCambiado', 'SinAdjuntos', 'AdjuntosDemasiadoGrandes']) {
      const conDetalle = { ...error409(codigo), detalle: 'CV_Acme.pdf ocupa 3,1 MB.' };
      expect(textoErrorEnvio(conDetalle)).toBe('CV_Acme.pdf ocupa 3,1 MB.');
      expect(textoErrorEnvio(error409(codigo), 'crear', true)).toBe(
        MENSAJE_CODIGO_ENVIO[codigo as keyof typeof MENSAJE_CODIGO_ENVIO],
      );
    }
    expect(textoErrorEnvio({ ...error409('ResumenCambiado'), detalle: 'Otro.' })).not.toBe('Otro.');
  });

  it('con un PDF cambiado sin detail, lleva a «Ya lo he corregido» de la ficha solo si está', () => {
    expect(textoErrorEnvio(error409('AdjuntoCambiado'), 'enviar', true)).toBe(
      'Un PDF ha cambiado en la carpeta desde que se revisó, así que no se envía. Si has corregido el Word, cierra esta ventana y pulsa «Ya lo he corregido» en la ficha.',
    );
    // Sin el botón (la demo, el móvil, los agentes apagados), como el aviso «revisar a mano» del borrador
    const sinBoton =
      'Un PDF ha cambiado en la carpeta desde que se revisó, así que no se envía. Si has corregido el Word, envíalo por tu cuenta, o pulsa «Ya lo he corregido» en la ficha desde el PC con los agentes encendidos.';
    expect(TEXTO_ADJUNTO_CAMBIADO_SIN_BOTON).toBe(sinBoton);
    expect(textoErrorEnvio(error409('AdjuntoCambiado'), 'enviar', false)).toBe(sinBoton);
    expect(textoErrorEnvio(error409('AdjuntoCambiado'))).toBe(sinBoton);
    // Con detail manda el de la API, que no nombra el botón
    expect(
      textoErrorEnvio(
        { ...error409('AdjuntoCambiado'), detalle: 'CV_Acme.pdf ha cambiado.' },
        'enviar',
      ),
    ).toBe('CV_Acme.pdf ha cambiado.');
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

  it('por un portal, los 409 dicen qué hacer con la solicitud y no hablan del correo', () => {
    expect(textoErrorPortal(error409('ResumenCambiado'))).toBe(
      'La hoja ha cambiado en otra pestaña o en la carpeta, y ya la ves al día. Si ya la has enviado, vuelve a pulsar «Ya la he enviado».',
    );
    const adjunto = { ...error409('AdjuntoCambiado'), detalle: 'Detalle del correo.' };
    expect(textoErrorPortal(adjunto)).toContain('prepara la candidatura otra vez');
    expect(textoErrorPortal(error409('OfertaCerrada'))).toContain(
      'pulsa «Enviar por el portal igualmente»',
    );
    expect(textoErrorPortal(error409('CandidaturaNoPreparada'))).toContain('Recarga la ficha');
    expect(textoErrorPortal(error409('EnvioActivo'))).toContain('lo ves aquí arriba');
    expect(textoErrorPortal(error409('EnvioNoConfirmable'))).toContain('ya no está pendiente');
    expect(textoErrorPortal(error409())).toBe('Mensaje de la API.');
  });

  it('nombra cada canal como se dice en una frase', () => {
    expect(
      ['LinkedIn', 'InfoJobs', 'WebEmpresa', 'Correo'].map((c) => nombreCanal(c as never)),
    ).toEqual(['LinkedIn', 'InfoJobs', 'la web de la empresa', 'el correo']);
  });

  it('resume las respuestas de Claude y dice de dónde sale cada una', () => {
    const r = (estado: 'Propuesta' | 'NecesitaTuRespuesta') => ({
      numero: 1,
      pregunta: '¿?',
      estado,
      respuesta: null,
      fuente: null,
      cita: null,
      motivo: null,
    });
    expect(resumenRespuestas([r('Propuesta')])).toBe('Claude ha respondido 1 pregunta.');
    expect(resumenRespuestas([r('Propuesta'), r('NecesitaTuRespuesta')])).toBe(
      'Claude ha respondido 2 preguntas. 1 necesita tu respuesta.',
    );
    expect(resumenRespuestas([r('NecesitaTuRespuesta'), r('NecesitaTuRespuesta')])).toBe(
      'Claude ha respondido 2 preguntas. 2 necesitan tu respuesta.',
    );
    expect(origenRespuesta({ fuente: 'Perfil', cita: 'Remoto' })).toBe('De tu perfil: «Remoto»');
    expect(
      origenRespuesta({ fuente: 'RespuestasHabituales', cita: '- **¿Salario?**: 24.000 €' }),
    ).toBe('De tus respuestas habituales');
    expect(origenRespuesta({ fuente: null, cita: 'x' })).toBeNull();
  });
});
