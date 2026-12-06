import { HttpErrorResponse } from '@angular/common/http';
import { CLAVE_TOKEN_MOVIL } from '../../movil/utils/token-guardado';
import { convertirErrorApi } from './error-api';

function respuesta(status: number, error: unknown): HttpErrorResponse {
  return new HttpErrorResponse({ status, error });
}

describe('convertirErrorApi', () => {
  it('usa el detail del ProblemDetails y los errores por campo de un 400', () => {
    const error = convertirErrorApi(
      respuesta(400, {
        title: 'Hay datos que no son válidos.',
        detail: 'La empresa es obligatoria. El puesto es obligatorio.',
        errors: { empresa: ['La empresa es obligatoria.'], puesto: ['El puesto es obligatorio.'] },
      }),
    );

    expect(error).toEqual({
      estado: 400,
      mensaje: 'La empresa es obligatoria. El puesto es obligatorio.',
      errores: { empresa: ['La empresa es obligatoria.'], puesto: ['El puesto es obligatorio.'] },
      detalle: 'La empresa es obligatoria. El puesto es obligatorio.',
    });
  });

  it('usa el detail de un 409', () => {
    const error = convertirErrorApi(
      respuesta(409, {
        title: 'No se puede hacer esa operación',
        detail: 'No se puede volver de «Enviada» a «Detectada»: los estados solo avanzan.',
      }),
    );

    expect(error.mensaje).toBe(
      'No se puede volver de «Enviada» a «Detectada»: los estados solo avanzan.',
    );
    expect(error.errores).toEqual({});
  });

  it('usa el title si no hay detail', () => {
    expect(convertirErrorApi(respuesta(404, { title: 'No se ha encontrado.' })).mensaje).toBe(
      'No se ha encontrado.',
    );
  });

  it('da un mensaje genérico si no hay ProblemDetails', () => {
    expect(convertirErrorApi(respuesta(404, null)).mensaje).toBe('No se ha encontrado.');
    expect(convertirErrorApi(respuesta(500, 'Error')).mensaje).toBe(
      'Ha ocurrido un error inesperado (código 500). Vuelve a probar en un momento.',
    );
  });

  it('en un 500 con título añade qué hacer', () => {
    const error = convertirErrorApi(respuesta(500, { title: 'Ha ocurrido un error inesperado.' }));

    expect(error.mensaje).toBe(
      'Ha ocurrido un error inesperado (código 500). Vuelve a probar en un momento.',
    );
  });

  it('trata un 502-504 sin ProblemDetails (proxy sin API detrás) como falta de conexión', () => {
    expect(convertirErrorApi(respuesta(502, 'Bad Gateway')).mensaje).toContain(
      'No se puede conectar con RadarEmpleo',
    );
    expect(convertirErrorApi(respuesta(504, null)).mensaje).toContain(
      'No se puede conectar con RadarEmpleo',
    );
  });

  it('avisa de que no hay conexión si no hubo respuesta', () => {
    const error = convertirErrorApi(respuesta(0, new ProgressEvent('error')));

    expect(error.estado).toBe(0);
    expect(error.mensaje).toContain('No se puede conectar con RadarEmpleo');
  });

  describe('en un móvil vinculado', () => {
    beforeEach(() => localStorage.setItem(CLAVE_TOKEN_MOVIL, 'token-de-prueba'));
    afterEach(() => localStorage.removeItem(CLAVE_TOKEN_MOVIL));

    it('sin respuesta, o con un 502-504 sin cuerpo, dice que el PC no responde', () => {
      const texto =
        'El PC no responde. Comprueba que RadarEmpleo está abierto en el PC y vuelve a probar.';

      expect(convertirErrorApi(respuesta(0, new ProgressEvent('error'))).mensaje).toBe(texto);
      expect(convertirErrorApi(respuesta(503, null)).mensaje).toBe(texto);
    });
  });

  it('transporta las extensiones codigo y preparacionActivaId del ProblemDetails', () => {
    const error = convertirErrorApi(
      respuesta(409, {
        detail: 'Ya hay una.',
        codigo: 'PreparacionActiva',
        preparacionActivaId: 4,
      }),
    );

    expect(error).toEqual({
      estado: 409,
      mensaje: 'Ya hay una.',
      errores: {},
      detalle: 'Ya hay una.',
      codigo: 'PreparacionActiva',
      preparacionActivaId: 4,
    });
  });

  it('transporta el ejecucionId del 409 de «ya se está mejorando el perfil»', () => {
    const error = convertirErrorApi(
      respuesta(409, {
        detail: 'Ya está en marcha.',
        codigo: 'MejoraPerfilEnMarcha',
        ejecucionId: 9,
      }),
    );

    expect(error.codigo).toBe('MejoraPerfilEnMarcha');
    expect(error.ejecucionId).toBe(9);
  });

  it('sin extensiones (o con tipos raros) no añade codigo, preparacionActivaId ni ejecucionId', () => {
    const error = convertirErrorApi(
      respuesta(409, { codigo: 3, preparacionActivaId: '4', ejecucionId: 1.5 }),
    );

    expect('codigo' in error).toBe(false);
    expect('preparacionActivaId' in error).toBe(false);
    expect('ejecucionId' in error).toBe(false);
  });

  it('transporta envioActivoId del 409 EnvioActivo, solo si es un entero', () => {
    const error = convertirErrorApi(respuesta(409, { codigo: 'EnvioActivo', envioActivoId: 7 }));
    const raro = convertirErrorApi(respuesta(409, { codigo: 'EnvioActivo', envioActivoId: 7.5 }));

    expect(error.envioActivoId).toBe(7);
    expect('envioActivoId' in raro).toBe(false);
  });

  it('transporta propuestasEnConflicto del 400 solo si es una lista de enteros', () => {
    const error = convertirErrorApi(
      respuesta(400, { detail: 'No caben.', propuestasEnConflicto: [2, 5] }),
    );
    const raros = [{ propuestasEnConflicto: [2, '5'] }, { propuestasEnConflicto: 2 }, {}].map((p) =>
      convertirErrorApi(respuesta(400, p)),
    );

    expect(error.propuestasEnConflicto).toEqual([2, 5]);
    expect(raros.every((e) => !('propuestasEnConflicto' in e))).toBe(true);
  });

  it('transporta el detail como detalle, solo si llega', () => {
    const conDetalle = convertirErrorApi(
      respuesta(409, { title: 'Conflicto', detail: 'Ocupa 3 MB.' }),
    );
    const sinDetalle = convertirErrorApi(respuesta(409, { title: 'Conflicto' }));

    expect(conDetalle.detalle).toBe('Ocupa 3 MB.');
    expect('detalle' in sinDetalle).toBe(false);
  });

  it('ignora errores por campo que no son listas de textos', () => {
    const error = convertirErrorApi(respuesta(400, { errors: { a: 'x', b: [1, 'Mal.'] } }));

    expect(error.errores).toEqual({ b: ['Mal.'] });
  });
});
