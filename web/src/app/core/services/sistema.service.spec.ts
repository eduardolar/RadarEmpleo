import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { crearSistemaInfo } from '../utils/sistema-de-prueba';
import { SistemaService } from './sistema.service';

const INFO_LOCAL = crearSistemaInfo();

describe('SistemaService', () => {
  let service: SistemaService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(SistemaService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.restoreAllMocks();
    // Lo deja como estaba: jsdom no trae service worker
    delete (navigator as { serviceWorker?: unknown }).serviceWorker;
    http.verify();
  });

  /** Como cuando la app vuelve del segundo plano (o se oculta, con `'hidden'`) */
  function cambiarVisibilidad(estado: DocumentVisibilityState): void {
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue(estado);
    document.dispatchEvent(new Event('visibilitychange'));
  }

  it('empieza comprobando y sin información', () => {
    expect(service.estado()).toBe('comprobando');
    expect(service.info()).toBeNull();
  });

  it('pide GET /api/sistema/info y guarda la respuesta', () => {
    service.cargarInfo();

    const request = http.expectOne('/api/sistema/info');
    expect(request.request.method).toBe('GET');
    expect(service.estado()).toBe('comprobando');

    request.flush(INFO_LOCAL);

    expect(service.estado()).toBe('conectada');
    expect(service.info()).toEqual(INFO_LOCAL);
  });

  it('marca sin conexión y borra la información si la API no responde', () => {
    service.cargarInfo();
    http.expectOne('/api/sistema/info').flush(INFO_LOCAL);

    service.cargarInfo();
    http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));

    expect(service.estado()).toBe('sin-conexion');
    expect(service.info()).toBeNull();
  });

  it('marca sin conexión si la API contesta con un error', () => {
    service.cargarInfo();
    http
      .expectOne('/api/sistema/info')
      .flush('Error', { status: 500, statusText: 'Internal Server Error' });

    expect(service.estado()).toBe('sin-conexion');
  });

  it('cargarInfoSiFalta no repite la petición si la API ya respondió', () => {
    service.cargarInfoSiFalta();
    http.expectOne('/api/sistema/info').flush(INFO_LOCAL);

    service.cargarInfoSiFalta();

    http.expectNone('/api/sistema/info');
    expect(service.estado()).toBe('conectada');
  });

  it('cargarInfoSiFalta no repite la petición mientras la anterior no ha contestado', () => {
    service.cargarInfoSiFalta();
    service.cargarInfoSiFalta();

    http.expectOne('/api/sistema/info').flush(INFO_LOCAL);
    expect(service.estado()).toBe('conectada');
  });

  it('cargarInfo deja sin efecto la pregunta anterior que sigue en el aire', () => {
    service.cargarInfo();
    const primera = http.expectOne('/api/sistema/info');

    service.cargarInfo();

    expect(primera.cancelled).toBe(true);
    http.expectOne('/api/sistema/info').flush(INFO_LOCAL);
    expect(service.estado()).toBe('conectada');
  });

  it('cargarInfoSiFalta vuelve a preguntar si la última vez no hubo conexión', () => {
    service.cargarInfoSiFalta();
    http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));

    service.cargarInfoSiFalta();

    http.expectOne('/api/sistema/info').flush(INFO_LOCAL);
    expect(service.estado()).toBe('conectada');
  });

  describe('al volver la app del segundo plano, con el service worker', () => {
    beforeEach(() => {
      Object.defineProperty(navigator, 'serviceWorker', {
        value: { controller: {} },
        configurable: true,
      });
    });

    it('vuelve a preguntar sin pasar por «Comprobando» y ve que el PC ya no responde', () => {
      service.cargarInfo();
      http.expectOne('/api/sistema/info').flush(INFO_LOCAL);

      cambiarVisibilidad('visible');

      const request = http.expectOne('/api/sistema/info');
      expect(service.estado()).toBe('conectada');
      request.error(new ProgressEvent('error'));
      expect(service.estado()).toBe('sin-conexion');
      expect(service.info()).toBeNull();
    });

    it('ve que el PC vuelve a responder sin pulsar «Reintentar»', () => {
      service.cargarInfo();
      http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));

      cambiarVisibilidad('visible');

      const request = http.expectOne('/api/sistema/info');
      expect(service.estado()).toBe('sin-conexion');
      request.flush(INFO_LOCAL);
      expect(service.estado()).toBe('conectada');
      expect(service.info()).toEqual(INFO_LOCAL);
    });

    it('sin service worker (ng serve, la demo) no pregunta', () => {
      service.cargarInfo();
      http.expectOne('/api/sistema/info').flush(INFO_LOCAL);
      delete (navigator as { serviceWorker?: unknown }).serviceWorker;

      cambiarVisibilidad('visible');

      http.expectNone('/api/sistema/info');
    });

    it('no pregunta al ocultarse', () => {
      service.cargarInfo();
      http.expectOne('/api/sistema/info').flush(INFO_LOCAL);

      cambiarVisibilidad('hidden');

      http.expectNone('/api/sistema/info');
    });

    it('no pregunta si nadie había preguntado aún ni si la pregunta sigue en el aire', () => {
      cambiarVisibilidad('visible');
      http.expectNone('/api/sistema/info');

      service.cargarInfo();
      const enElAire = http.expectOne('/api/sistema/info');
      cambiarVisibilidad('visible');

      http.expectNone('/api/sistema/info');
      expect(enElAire.cancelled).toBe(false);
      enElAire.flush(INFO_LOCAL);
      expect(service.estado()).toBe('conectada');
    });
  });
});
