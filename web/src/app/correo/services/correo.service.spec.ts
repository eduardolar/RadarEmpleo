import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import {
  crearConectado,
  crearConectando,
  crearEstadoCorreo,
} from '../utils/estado-correo-de-prueba';
import { CorreoService, INTERVALO_SONDEO_CORREO_MS } from './correo.service';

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

  /** Carga el estado dado (por defecto, esperando el código) */
  function cargar(estado = crearConectando(AHORA)): void {
    service.cargar();
    http.expectOne(URL_ESTADO).flush(estado);
  }

  it('carga el estado y, si no está conectando, no vuelve a preguntar', () => {
    cargar(crearConectado());

    expect(service.estado()?.cuenta).toBe('persona.ejemplo@hotmail.com');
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

  it('deja de preguntar un intervalo después de que caduque el código', () => {
    cargar(crearConectando(AHORA, { expiraEn: new Date(AHORA.getTime() + 1000).toISOString() }));

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(service.estado()!);
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(service.estado()!);

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 3);
    http.expectNone(URL_ESTADO);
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
    service.cargar();
    http.expectOne(URL_ESTADO).flush({ title: 'Fallo' }, { status: 500, statusText: 'Error' });
    expect(service.errorCarga()?.estado).toBe(500);
    expect(service.rechazado()).toBe(false);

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
});
