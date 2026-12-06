import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { CorreoEnvio } from '../interfaces/envio.interface';
import { crearEnvio } from '../utils/envio-de-prueba';
import { EnviosService, INTERVALO_RELECTURA_MS, RELECTURAS } from './envios.service';

const URL_CANDIDATURA = '/api/candidaturas/12/envios';
const URL_ENVIO = '/api/envios/5';

const CORREO: CorreoEnvio = {
  para: 'personas@acme.example',
  asunto: 'Candidatura: Desarrollador .NET',
  cuerpo: 'Hola:\n\nOs adjunto mi CV.',
  adjuntosIds: [31],
};

describe('EnviosService', () => {
  let service: EnviosService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(EnviosService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function conflicto(extensiones: object): [object, { status: number; statusText: string }] {
    return [
      { detail: 'No se puede.', ...extensiones },
      { status: 409, statusText: 'Conflict' },
    ];
  }

  /** Deja el envío conocido, como si se hubiera abierto la ficha */
  function conocer(envio = crearEnvio()): void {
    service.obtener(envio.id).subscribe();
    http.expectOne(`/api/envios/${envio.id}`).flush(envio);
  }

  it('crea el borrador por correo y lo deja como el último de la candidatura', () => {
    let creado = null;
    service.crear(12).subscribe((envio) => (creado = envio));

    const peticion = http.expectOne(URL_CANDIDATURA);
    expect(peticion.request.method).toBe('POST');
    expect(peticion.request.body).toEqual({ canal: 'Correo' });
    expect(service.creando(12)).toBe(true);
    peticion.flush(crearEnvio(), { status: 201, statusText: 'Created' });

    expect(creado).toEqual(crearEnvio());
    expect(service.creando(12)).toBe(false);
    expect(service.ultimoDe(12)?.id).toBe(5);
  });

  it('no pide dos veces el mismo borrador si se pulsa dos veces', () => {
    service.crear(12).subscribe();
    service.crear(12).subscribe();

    http.expectOne(URL_CANDIDATURA).flush(crearEnvio());
  });

  it('con EnvioActivo da el error con su código y trae el que ya ocupa la candidatura', () => {
    let error: ErrorApi | null = null;
    service.crear(12).subscribe({ error: (e: ErrorApi) => (error = e) });

    http
      .expectOne(URL_CANDIDATURA)
      .flush(...conflicto({ codigo: 'EnvioActivo', envioActivoId: 7 }));
    http.expectOne('/api/envios/7').flush(crearEnvio({ id: 7, estado: 'SinConfirmar' }));

    expect(error).toMatchObject({ estado: 409, codigo: 'EnvioActivo', envioActivoId: 7 });
    expect(service.ultimoDe(12)?.estado).toBe('SinConfirmar');
  });

  it('carga los de la candidatura y el último es el de id más alto', () => {
    service.cargarDeCandidatura(12).subscribe();
    http
      .expectOne(URL_CANDIDATURA)
      .flush([crearEnvio({ id: 9 }), crearEnvio({ id: 3, estado: 'Cancelada' })]);

    expect(service.envios().size).toBe(2);
    expect(service.ultimoDe(12)?.id).toBe(9);
    expect(service.ultimoDe(13)).toBeNull();
  });

  it('olvida un envío que la API ya no encuentra', () => {
    conocer();

    service.obtener(5).subscribe({ error: () => undefined });
    http.expectOne(URL_ENVIO).flush(null, { status: 404, statusText: 'Not Found' });

    expect(service.ultimoDe(12)).toBeNull();
  });

  it('edita el borrador mandando el hash del que se estaba viendo', () => {
    const envio = crearEnvio();
    conocer(envio);

    service.editar(envio, CORREO).subscribe();
    const peticion = http.expectOne(`${URL_ENVIO}/correo`);
    expect(peticion.request.method).toBe('PUT');
    expect(peticion.request.body).toEqual({ ...CORREO, hashResumen: envio.hashResumen });
    expect(service.operacionEn(5)).toBe('editar');
    peticion.flush(crearEnvio({ para: CORREO.para, hashResumen: 'b'.repeat(64) }));

    expect(service.operacionEn(5)).toBeNull();
    expect(service.ultimoDe(12)?.hashResumen).toBe('b'.repeat(64));
  });

  it('confirma con el hash del envío y un doble clic no manda dos correos', () => {
    const envio = crearEnvio();

    service.confirmar(envio).subscribe();
    service.confirmar(envio).subscribe();
    const peticion = http.expectOne(`${URL_ENVIO}/confirmar`);
    expect(peticion.request.body).toEqual({ hashResumen: envio.hashResumen });
    expect(service.operacionEn(5)).toBe('confirmar');
    peticion.flush(crearEnvio({ estado: 'Enviada', fechaEnvio: '2026-12-04T10:05:00Z' }));

    expect(service.ultimoDe(12)?.estado).toBe('Enviada');
  });

  it('con ResumenCambiado da el error y recarga el envío para la vista previa', () => {
    const envio = crearEnvio();
    conocer(envio);
    let error: ErrorApi | null = null;

    service.confirmar(envio).subscribe({ error: (e: ErrorApi) => (error = e) });
    http.expectOne(`${URL_ENVIO}/confirmar`).flush(...conflicto({ codigo: 'ResumenCambiado' }));
    http.expectOne(URL_ENVIO).flush(crearEnvio({ asunto: 'Otro', hashResumen: 'c'.repeat(64) }));

    expect(error).toMatchObject({ estado: 409, codigo: 'ResumenCambiado' });
    expect(service.ultimoDe(12)?.hashResumen).toBe('c'.repeat(64));
    expect(service.operacionEn(5)).toBeNull();
  });

  it('con un 403 (desde el móvil) no vuelve a pedir el envío', () => {
    let error: ErrorApi | null = null;
    service.cancelar(crearEnvio()).subscribe({ error: (e: ErrorApi) => (error = e) });

    http.expectOne(`${URL_ENVIO}/cancelar`).flush(null, { status: 403, statusText: 'Forbidden' });

    expect(error).toMatchObject({ estado: 403 });
  });

  it('una consulta pedida antes de editar no deshace lo editado', () => {
    const envio = crearEnvio();
    conocer(envio);

    service.cargarDeCandidatura(12).subscribe();
    service.editar(envio, CORREO).subscribe();
    http.expectOne(`${URL_ENVIO}/correo`).flush(crearEnvio({ hashResumen: 'b'.repeat(64) }));
    http.expectOne(URL_CANDIDATURA).flush([envio]);

    expect(service.ultimoDe(12)?.hashResumen).toBe('b'.repeat(64));
  });

  it('dice que salió o descarta el borrador con un POST sin datos', () => {
    service.marcarYaEnviada(crearEnvio({ estado: 'SinConfirmar' })).subscribe();
    const salio = http.expectOne(`${URL_ENVIO}/ya-enviada`);
    expect(salio.request.body).toEqual({});
    salio.flush(crearEnvio({ estado: 'Enviada' }));
    expect(service.ultimoDe(12)?.estado).toBe('Enviada');

    service.cancelar(crearEnvio({ id: 6 })).subscribe();
    const descartar = http.expectOne('/api/envios/6/cancelar');
    expect(descartar.request.body).toEqual({});
    descartar.flush(crearEnvio({ id: 6, estado: 'Cancelada' }));
    expect(service.envios().get(6)?.estado).toBe('Cancelada');
  });

  it('«No salió» va a /no-salio solo en un envío sin confirmar y lo deja en Fallido', () => {
    let emitido = false;
    service.noSalio(crearEnvio()).subscribe(() => (emitido = true));
    http.expectNone(`${URL_ENVIO}/no-salio`);
    expect(emitido).toBe(false);

    service.noSalio(crearEnvio({ estado: 'SinConfirmar' })).subscribe();
    const peticion = http.expectOne(`${URL_ENVIO}/no-salio`);
    expect(peticion.request.body).toEqual({});
    expect(service.operacionEn(5)).toBe('no-salio');
    peticion.flush(crearEnvio({ estado: 'Fallido', error: 'No salió (lo has confirmado tú).' }));

    expect(service.ultimoDe(12)?.estado).toBe('Fallido');
  });

  it('«Descartar borrador» con un envío que ya no es borrador no pide ni emite nada', () => {
    let emitido = false;
    let terminado = false;
    service
      .cancelar(crearEnvio({ estado: 'SinConfirmar' }))
      .subscribe({ next: () => (emitido = true), complete: () => (terminado = true) });

    http.expectNone(`${URL_ENVIO}/cancelar`);
    expect(emitido).toBe(false);
    expect(terminado).toBe(true);
  });

  it('una consulta pedida después de editar sí se aplica, con obtener y con la lista', () => {
    const envio = crearEnvio();
    conocer(envio);
    service.editar(envio, CORREO).subscribe();
    http.expectOne(`${URL_ENVIO}/correo`).flush(crearEnvio({ hashResumen: 'b'.repeat(64) }));

    service.obtener(5).subscribe();
    http.expectOne(URL_ENVIO).flush(crearEnvio({ hashResumen: 'c'.repeat(64) }));
    expect(service.ultimoDe(12)?.hashResumen).toBe('c'.repeat(64));

    service.cargarDeCandidatura(12).subscribe();
    http.expectOne(URL_CANDIDATURA).flush([crearEnvio({ hashResumen: 'd'.repeat(64) })]);
    expect(service.ultimoDe(12)?.hashResumen).toBe('d'.repeat(64));
  });

  it('de dos consultas, la más vieja no pisa a la más nueva, tampoco con un 404', () => {
    conocer();
    service.obtener(5).subscribe({ error: () => undefined });
    service.obtener(5).subscribe();
    const [vieja, nueva] = http.match(URL_ENVIO);

    nueva.flush(crearEnvio({ estado: 'Enviada' }));
    vieja.flush(null, { status: 404, statusText: 'Not Found' });

    expect(service.ultimoDe(12)?.estado).toBe('Enviada');
  });

  it('un 409 al editar vuelve a pedir el envío', () => {
    const envio = crearEnvio();
    service.editar(envio, CORREO).subscribe({ error: () => undefined });

    http.expectOne(`${URL_ENVIO}/correo`).flush(...conflicto({ codigo: 'EnvioNoEditable' }));
    http.expectOne(URL_ENVIO).flush(crearEnvio({ estado: 'Enviada' }));

    expect(service.ultimoDe(12)?.estado).toBe('Enviada');
  });

  it('si confirmar se queda sin respuesta, vuelve a pedir el envío: pudo salir', () => {
    let error: ErrorApi | null = null;
    service.confirmar(crearEnvio()).subscribe({ error: (e: ErrorApi) => (error = e) });

    http
      .expectOne(`${URL_ENVIO}/confirmar`)
      .error(new ProgressEvent('error'), { status: 0, statusText: '' });
    http.expectOne(URL_ENVIO).flush(crearEnvio({ estado: 'SinConfirmar' }));

    expect(error).toMatchObject({ estado: 0 });
    expect(service.ultimoDe(12)?.estado).toBe('SinConfirmar');
  });

  it('un 404 en una operación borra el envío', () => {
    conocer();

    service.marcarYaEnviada(crearEnvio()).subscribe({ error: () => undefined });
    http.expectOne(`${URL_ENVIO}/ya-enviada`).flush(null, { status: 404, statusText: 'Not Found' });

    expect(service.ultimoDe(12)).toBeNull();
  });

  it('un crear con 409 sin envioActivoId no pide nada más', () => {
    service.crear(12).subscribe({ error: () => undefined });

    http.expectOne(URL_CANDIDATURA).flush(...conflicto({ codigo: 'EnvioActivo' }));
    http.expectNone((peticion) => peticion.url.startsWith('/api/envios'));
  });

  it('«Enviar correo» con cambios guarda y confirma una sola vez con el hash del guardado', () => {
    const envio = crearEnvio();
    const enviados: string[] = [];

    service.enviar(envio, CORREO).subscribe((final) => enviados.push(final.estado));
    const guardar = http.expectOne(`${URL_ENVIO}/correo`);
    expect(guardar.request.body).toEqual({ ...CORREO, hashResumen: envio.hashResumen });
    expect(service.operacionEn(5)).toBe('enviar');
    service.enviar(envio, CORREO).subscribe();
    service.confirmar(envio).subscribe();
    guardar.flush(crearEnvio({ para: CORREO.para, hashResumen: 'b'.repeat(64) }));

    const confirmar = http.expectOne(`${URL_ENVIO}/confirmar`);
    expect(confirmar.request.body).toEqual({ hashResumen: 'b'.repeat(64) });
    expect(service.ultimoDe(12)?.hashResumen).toBe('b'.repeat(64));
    confirmar.flush(crearEnvio({ estado: 'Enviada', hashResumen: 'b'.repeat(64) }));

    http.expectNone(`${URL_ENVIO}/correo`);
    expect(enviados).toEqual(['Enviada']);
    expect(service.operacionEn(5)).toBeNull();
  });

  it('«Enviar correo» sin cambios solo confirma', () => {
    const envio = crearEnvio();

    service.enviar(envio, null).subscribe();
    http.expectNone(`${URL_ENVIO}/correo`);
    const confirmar = http.expectOne(`${URL_ENVIO}/confirmar`);

    expect(confirmar.request.body).toEqual({ hashResumen: envio.hashResumen });
    confirmar.flush(crearEnvio({ estado: 'Enviada' }));
  });

  it('un doble clic mientras se confirma (tras guardar) no manda nada más', () => {
    const envio = crearEnvio();
    service.enviar(envio, CORREO).subscribe();
    http.expectOne(`${URL_ENVIO}/correo`).flush(crearEnvio({ hashResumen: 'b'.repeat(64) }));
    const confirmar = http.expectOne(`${URL_ENVIO}/confirmar`);

    service.enviar(envio, CORREO).subscribe();
    service.enviar(envio, null).subscribe();
    service.confirmar(envio).subscribe();

    http.expectNone(`${URL_ENVIO}/correo`);
    http.expectNone(`${URL_ENVIO}/confirmar`);
    confirmar.flush(crearEnvio({ estado: 'Enviada' }));
  });

  it('con un 400 no vuelve a pedir el envío', () => {
    service.editar(crearEnvio(), CORREO).subscribe({ error: () => undefined });

    http
      .expectOne(`${URL_ENVIO}/correo`)
      .flush({ errors: { para: ['No es válido.'] } }, { status: 400, statusText: 'Bad Request' });
    http.expectNone(URL_ENVIO);
  });

  describe('al releer tras un fallo', () => {
    beforeEach(() => vi.useFakeTimers());
    afterEach(() => vi.useRealTimers());

    const sinRespuesta = { status: 0, statusText: '' };

    function confirmarSinRespuesta(): void {
      service.confirmar(crearEnvio()).subscribe({ error: () => undefined });
      http.expectOne(`${URL_ENVIO}/confirmar`).error(new ProgressEvent('error'), sinRespuesta);
    }

    it('si la relectura falla (error 0), vuelve a probar y se queda con SinConfirmar', () => {
      confirmarSinRespuesta();
      http.expectOne(URL_ENVIO).error(new ProgressEvent('error'), sinRespuesta);

      vi.advanceTimersByTime(INTERVALO_RELECTURA_MS - 1);
      http.expectNone(URL_ENVIO);
      vi.advanceTimersByTime(1);
      http.expectOne(URL_ENVIO).flush(crearEnvio({ estado: 'SinConfirmar' }));

      expect(service.ultimoDe(12)?.estado).toBe('SinConfirmar');
      vi.advanceTimersByTime(INTERVALO_RELECTURA_MS * 10);
      http.expectNone(URL_ENVIO);
    });

    it('si sigue Enviando, lo enseña y vuelve a preguntar hasta verlo Enviada', () => {
      confirmarSinRespuesta();
      http.expectOne(URL_ENVIO).flush(crearEnvio({ estado: 'Enviando' }));
      expect(service.ultimoDe(12)?.estado).toBe('Enviando');

      vi.advanceTimersByTime(INTERVALO_RELECTURA_MS);
      http.expectOne(URL_ENVIO).flush(crearEnvio({ estado: 'Enviada' }));

      expect(service.ultimoDe(12)?.estado).toBe('Enviada');
      vi.advanceTimersByTime(INTERVALO_RELECTURA_MS * 10);
      http.expectNone(URL_ENVIO);
    });

    it('se rinde tras unas pocas relecturas', () => {
      confirmarSinRespuesta();
      for (let vez = 0; vez <= RELECTURAS; vez++) {
        http.expectOne(URL_ENVIO).flush(crearEnvio({ estado: 'Enviando' }));
        vi.advanceTimersByTime(INTERVALO_RELECTURA_MS);
      }

      http.expectNone(URL_ENVIO);
    });
  });

  describe('por un portal', () => {
    const portal = (cambios = {}) =>
      crearEnvio({ canal: 'LinkedIn', estado: 'LoTerminasTu', para: '', asunto: '', ...cambios });

    it('crea la solicitud con su canal y, si se pide, aunque la oferta parezca cerrada', () => {
      service.crear(12, 'LinkedIn').subscribe({ error: () => undefined });
      const primera = http.expectOne(URL_CANDIDATURA);
      expect(primera.request.body).toEqual({ canal: 'LinkedIn' });
      primera.flush(...conflicto({ codigo: 'OfertaCerrada' }));

      service.crear(12, 'LinkedIn', true).subscribe();
      const segunda = http.expectOne(URL_CANDIDATURA);
      expect(segunda.request.body).toEqual({ canal: 'LinkedIn', usarIgualmente: true });
      segunda.flush(portal());
      expect(service.ultimoDe(12)?.estado).toBe('LoTerminasTu');
    });

    it('lee los canales, que se quedan para la candidatura, y la hoja', () => {
      const canales = {
        canalPrevisto: 'InfoJobs' as const,
        canalSugerido: 'InfoJobs' as const,
        permitidos: ['Correo' as const, 'InfoJobs' as const],
      };
      expect(service.canalesDe(12)).toBeNull();
      service.canales(12).subscribe();
      const peticion = http.expectOne(`${URL_CANDIDATURA}/canales`);
      expect(peticion.request.method).toBe('GET');
      peticion.flush(canales);
      expect(service.canalesDe(12)).toEqual(canales);
      expect(service.canalesDe(13)).toBeNull();
      service.hoja(5).subscribe();
      expect(http.expectOne(`${URL_ENVIO}/hoja`).request.method).toBe('GET');
    });

    it('lee las respuestas de Claude a las preguntas del formulario', () => {
      service.respuestasFormulario(5, 9).subscribe();
      expect(http.expectOne(`${URL_ENVIO}/preguntas/9`).request.method).toBe('GET');
    });

    it('lee las últimas respuestas de la solicitud, y null sin ninguna (204)', () => {
      const leidas: unknown[] = [];
      service.ultimasRespuestasFormulario(5).subscribe((r) => leidas.push(r));
      const peticion = http.expectOne(`${URL_ENVIO}/preguntas/ultima`);
      expect(peticion.request.method).toBe('GET');
      peticion.flush(null, { status: 204, statusText: 'No Content' });
      expect(leidas).toEqual([null]);
    });

    it('«Ya la he enviado» manda el hash de la hoja y el texto sin espacios, o solo el hash', () => {
      service.yaLaHeEnviado(portal(), 'b'.repeat(64), '  Solicitud enviada  ').subscribe();
      const conTexto = http.expectOne(`${URL_ENVIO}/ya-la-he-enviado`);
      expect(conTexto.request.body).toEqual({
        hashResumen: 'b'.repeat(64),
        textoConfirmacion: 'Solicitud enviada',
      });
      expect(service.operacionEn(5)).toBe('ya-la-he-enviado');
      conTexto.flush(portal({ estado: 'Enviada' }));

      service.yaLaHeEnviado(portal({ id: 6 }), 'c'.repeat(64), ' ').subscribe();
      expect(http.expectOne('/api/envios/6/ya-la-he-enviado').request.body).toEqual({
        hashResumen: 'c'.repeat(64),
      });
    });

    it('«Ya la he enviado» de una que ya no está pendiente no pide nada; descartarla sí', () => {
      let emitido = false;
      service
        .yaLaHeEnviado(portal({ estado: 'Enviada' }), 'b'.repeat(64), '')
        .subscribe(() => (emitido = true));
      http.expectNone(`${URL_ENVIO}/ya-la-he-enviado`);
      expect(emitido).toBe(false);

      service.cancelar(portal()).subscribe();
      http.expectOne(`${URL_ENVIO}/cancelar`).flush(portal({ estado: 'Cancelada' }));
    });

    it('con ResumenCambiado vuelve a pedir el envío para enseñar la hoja al día', () => {
      let error: ErrorApi | null = null;
      service
        .yaLaHeEnviado(portal(), 'b'.repeat(64), '')
        .subscribe({ error: (e: ErrorApi) => (error = e) });
      http
        .expectOne(`${URL_ENVIO}/ya-la-he-enviado`)
        .flush(...conflicto({ codigo: 'ResumenCambiado' }));
      http.expectOne(URL_ENVIO).flush(portal({ hashResumen: 'd'.repeat(64) }));

      expect(error).toMatchObject({ codigo: 'ResumenCambiado' });
      expect(service.envios().get(5)?.hashResumen).toBe('d'.repeat(64));
    });
  });
});
