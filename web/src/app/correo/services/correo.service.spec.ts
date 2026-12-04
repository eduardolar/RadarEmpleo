import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import {
  crearConectado,
  crearConectando,
  crearEstadoCorreo,
} from '../utils/estado-correo-de-prueba';
import {
  CorreoService,
  INTERVALO_SONDEO_CON_FALLOS_MS,
  INTERVALO_SONDEO_CORREO_MS,
  MARGEN_TRAS_CADUCAR_MS,
} from './correo.service';

const URL_ESTADO = '/api/correo/estado';
const AHORA = new Date('2026-12-04T10:00:00Z');

describe('CorreoService', () => {
  let service: CorreoService;
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(AHORA);
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(CorreoService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  function visibilidad(estado: DocumentVisibilityState): void {
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue(estado);
    document.dispatchEvent(new Event('visibilitychange'));
  }

  /** Empieza a seguirlo y responde con el estado dado (por defecto, esperando el código) */
  function cargar(estado = crearConectando(AHORA)): () => void {
    const fin = service.seguir();
    http.expectOne(URL_ESTADO).flush(estado);
    return fin;
  }

  /** Avanza intervalos respondiendo lo mismo y dice cuántas consultas ha habido */
  function consultasHasta(ms: number, respuesta: () => object): number {
    let consultas = 0;
    for (let pasado = 0; pasado < ms; pasado += INTERVALO_SONDEO_CORREO_MS) {
      vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
      http.match(URL_ESTADO).forEach((peticion) => {
        consultas++;
        peticion.flush(respuesta());
      });
    }
    return consultas;
  }

  it('carga el estado y, si no está conectando, no vuelve a preguntar', () => {
    cargar(crearConectado());

    expect(service.estado()?.cuenta).toBe('persona.ejemplo@hotmail.example');
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 3);
    http.expectNone(URL_ESTADO);
  });

  it('mientras está conectando pregunta cada 3 s y para al pasar a Conectado', () => {
    cargar();

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS - 1);
    http.expectNone(URL_ESTADO);
    vi.advanceTimersByTime(1);
    http.expectOne(URL_ESTADO).flush(crearConectando(AHORA));

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());

    expect(service.estado()?.estado).toBe('Conectado');
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 3);
    http.expectNone(URL_ESTADO);
  });

  it('sigue preguntando hasta un minuto después de que caduque el código y entonces para', () => {
    const conectando = crearConectando(AHORA, {
      expiraEn: new Date(AHORA.getTime() + 1000).toISOString(),
    });
    cargar(conectando);

    expect(consultasHasta(MARGEN_TRAS_CADUCAR_MS - 3000, () => conectando)).toBe(19);
    expect(consultasHasta(INTERVALO_SONDEO_CORREO_MS * 10, () => conectando)).toBe(2);
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 10);
    http.expectNone(URL_ESTADO);
  });

  it('al volver a la pestaña pregunta aunque haya pasado el margen y, si sigue igual, no insiste', () => {
    const conectando = crearConectando(AHORA, { expiraEn: AHORA.toISOString() });
    cargar(conectando);
    visibilidad('hidden');
    vi.advanceTimersByTime(MARGEN_TRAS_CADUCAR_MS * 2);

    visibilidad('visible');
    http.expectOne(URL_ESTADO).flush(conectando);

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 3);
    http.expectNone(URL_ESTADO);
  });

  it('sin nadie que lo siga no pregunta: ni al dejar de seguirlo ni al volver a la pestaña', () => {
    const fin = cargar(crearConectando(AHORA, { expiraEn: null }));

    fin();
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 5);
    visibilidad('hidden');
    visibilidad('visible');
    http.expectNone(URL_ESTADO);
  });

  it('tras tres fallos seguidos del sondeo pregunta cada 30 s, y al contestar vuelve a 3 s', () => {
    cargar(crearConectando(AHORA, { expiraEn: null }));
    for (let i = 0; i < 3; i++) {
      vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
      http.expectOne(URL_ESTADO).error(new ProgressEvent('error'));
    }

    vi.advanceTimersByTime(INTERVALO_SONDEO_CON_FALLOS_MS - 1);
    http.expectNone(URL_ESTADO);
    vi.advanceTimersByTime(1);
    http.expectOne(URL_ESTADO).flush(crearConectando(AHORA, { expiraEn: null }));

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });

  it('un Conectando de otra visita se olvida hasta que contesta la API', () => {
    const fin = cargar();
    fin();

    const otraVez = service.seguir();
    expect(service.estado()).toBeNull();
    http.expectOne(URL_ESTADO).flush(crearConectado());
    expect(service.estado()?.estado).toBe('Conectado');
    otraVez();
  });

  it('con la pestaña oculta no pregunta y, al volver, pregunta al momento', () => {
    cargar();
    visibilidad('hidden');

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 3);
    http.expectNone(URL_ESTADO);

    visibilidad('visible');
    http.expectOne(URL_ESTADO).flush(crearConectado());
    expect(service.estado()?.estado).toBe('Conectado');
  });

  it('un fallo del sondeo no borra el estado ni avisa, y se vuelve a probar', () => {
    cargar();

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).error(new ProgressEvent('error'));

    expect(service.estado()?.estado).toBe('Conectando');
    expect(service.errorCarga()).toBeNull();
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });

  it('si falla la carga, lo guarda como error; un 403 la da por rechazada y no sondea', () => {
    service.seguir();
    http.expectOne(URL_ESTADO).flush({ title: 'Fallo' }, { status: 500, statusText: 'Error' });
    expect(service.errorCarga()?.estado).toBe(500);
    expect(service.rechazado()).toBe(false);

    // Mientras se vuelve a pedir, el error sigue a la vista
    service.cargar();
    expect(service.errorCarga()?.estado).toBe(500);
    http.expectOne(URL_ESTADO).flush({ title: 'Fallo' }, { status: 503, statusText: 'Error' });
    expect(service.errorCarga()?.estado).toBe(503);

    cargar();
    expect(service.errorCarga()).toBeNull();

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(null, { status: 403, statusText: 'Forbidden' });
    expect(service.rechazado()).toBe(true);
    expect(service.estado()).toBeNull();
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 3);
    http.expectNone(URL_ESTADO);
  });

  it('conectar manda {} y empieza a sondear con el estado que devuelve', () => {
    cargar(crearEstadoCorreo());

    service.conectar().subscribe();
    const peticion = http.expectOne('/api/correo/conectar');
    expect(peticion.request.method).toBe('POST');
    expect(peticion.request.body).toEqual({});
    peticion.flush(crearConectando(AHORA), { status: 202, statusText: 'Accepted' });

    expect(service.estado()?.codigo).toBe('ABCD-1234');
    expect(service.operando()).toBeNull();
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });

  it('no repite una operación mientras otra espera a la API', () => {
    cargar(crearEstadoCorreo());

    service.conectar().subscribe();
    expect(service.operando()).toBe('conectar');
    service.conectar().subscribe();
    service.desconectar().subscribe();

    http.expectOne('/api/correo/conectar').flush(crearConectando(AHORA));
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });

  it('cancelar corta la consulta en vuelo: una respuesta vieja no vuelve a Conectando', () => {
    cargar();
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    const vieja = http.expectOne(URL_ESTADO);

    service.cancelar().subscribe();
    expect(vieja.cancelled).toBe(true);
    http.expectOne('/api/correo/cancelar-conexion').flush(crearEstadoCorreo());

    expect(service.estado()?.estado).toBe('Desconectado');
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 3);
    http.expectNone(URL_ESTADO);
  });

  it('desconectar con un 409 da el error y vuelve a pedir el estado', () => {
    cargar(crearConectado());
    let error: ErrorApi | undefined;

    service.desconectar().subscribe({ error: (e: ErrorApi) => (error = e) });
    http
      .expectOne('/api/correo/desconectar')
      .flush(
        { detail: 'No se ha podido borrar la sesión guardada.' },
        { status: 409, statusText: 'Conflict' },
      );

    expect(error?.mensaje).toBe('No se ha podido borrar la sesión guardada.');
    expect(service.operando()).toBeNull();
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });

  it('conectar sin la app registrada (409 CorreoSinConfigurar) trae el código y el estado nuevo', () => {
    cargar(crearEstadoCorreo());
    let error: ErrorApi | undefined;

    service.conectar().subscribe({ error: (e: ErrorApi) => (error = e) });
    http
      .expectOne('/api/correo/conectar')
      .flush({ codigo: 'CorreoSinConfigurar' }, { status: 409, statusText: 'Conflict' });

    expect(error?.codigo).toBe('CorreoSinConfigurar');
    http
      .expectOne(URL_ESTADO)
      .flush(crearEstadoCorreo({ estado: 'SinConfigurar', configurado: false }));
    expect(service.estado()?.estado).toBe('SinConfigurar');
  });

  it('si falla una operación sin estado a la vista (se salió y se volvió mientras tanto), lo vuelve a pedir', () => {
    // Se cancela, se sale de Ajustes y se vuelve antes de que conteste
    const fin = cargar();
    let error: ErrorApi | undefined;
    service.cancelar().subscribe({ error: (e: ErrorApi) => (error = e) });
    fin();
    service.seguir();
    expect(service.estado()).toBeNull();
    http.expectNone(URL_ESTADO);

    http
      .expectOne('/api/correo/cancelar-conexion')
      .flush({ title: 'Fallo' }, { status: 500, statusText: 'Error' });

    expect(error?.estado).toBe(500);
    http.expectOne(URL_ESTADO).flush(crearEstadoCorreo());
    expect(service.estado()?.estado).toBe('Desconectado');
  });

  it('una operación que contesta bien también pone a cero los fallos del sondeo', () => {
    cargar(crearConectando(AHORA, { expiraEn: null }));
    for (let i = 0; i < 3; i++) {
      vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
      http.expectOne(URL_ESTADO).error(new ProgressEvent('error'));
    }

    service.conectar().subscribe();
    http.expectOne('/api/correo/conectar').flush(crearConectando(AHORA, { expiraEn: null }));

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });

  it('«pedir otro código» cancela y vuelve a conectar como una sola operación', () => {
    const caducado = crearConectando(AHORA, { expiraEn: AHORA.toISOString() });
    cargar(caducado);

    service.pedirOtroCodigo().subscribe();
    expect(service.operando()).toBe('conectar');
    http.expectOne('/api/correo/cancelar-conexion').flush(crearEstadoCorreo());
    expect(service.operando()).toBe('conectar');
    http.expectOne('/api/correo/conectar').flush(crearConectando(AHORA, { codigo: 'WXYZ-9876' }), {
      status: 202,
      statusText: 'Accepted',
    });

    expect(service.estado()?.codigo).toBe('WXYZ-9876');
    expect(service.operando()).toBeNull();
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });
});
