import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { SwRegistrationOptions } from '@angular/service-worker';
import { Observable } from 'rxjs';
import { SistemaService } from '../services/sistema.service';
import { opcionesServiceWorker } from './opciones-service-worker';
import { crearSistemaInfo } from './sistema-de-prueba';

describe('opcionesServiceWorker', () => {
  let http: HttpTestingController;
  let registrar: () => void;

  function crear(desarrollo?: boolean): SwRegistrationOptions {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: SwRegistrationOptions, useFactory: () => opcionesServiceWorker(desarrollo) },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    registrar = vi.fn();
    const opciones = TestBed.inject(SwRegistrationOptions);
    const estrategia = opciones.registrationStrategy as () => Observable<unknown>;
    estrategia().subscribe(registrar);
    TestBed.inject(SistemaService).cargarInfo();
    return opciones;
  }

  afterEach(() => http.verify());

  it('con ng serve y en los tests (modo desarrollo) no hay service worker', () => {
    expect(crear().enabled).toBe(false);
    http.expectOne('/api/sistema/info');
  });

  it('con el build de producción y en modo Local, está activado y se registra', () => {
    const opciones = crear(false);
    expect(opciones.enabled).toBe(true);

    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    TestBed.tick();

    expect(registrar).toHaveBeenCalledTimes(1);
  });

  it('se registra en modo Local cuando la API ha respondido, una vez', () => {
    crear();
    TestBed.tick();
    expect(registrar).not.toHaveBeenCalled();

    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    TestBed.tick();
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo());
    TestBed.tick();

    expect(registrar).toHaveBeenCalledTimes(1);
  });

  it('en la demo, o sin respuesta de la API, no se registra', () => {
    crear();
    http.expectOne('/api/sistema/info').error(new ProgressEvent('error'));
    TestBed.tick();
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo({ modo: 'Demo' }));
    TestBed.tick();

    expect(registrar).not.toHaveBeenCalled();
  });
});
