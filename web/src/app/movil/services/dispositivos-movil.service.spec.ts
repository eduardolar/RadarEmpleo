import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { DispositivoMovil } from '../interfaces/movil.interface';
import { DispositivosMovilService } from './dispositivos-movil.service';

const DIRECCION = 'radar-pc.tail0000.ts.net';
const ANA: DispositivoMovil = {
  id: 1,
  nombre: 'Móvil de Ana',
  fechaAlta: '2026-12-01T10:00:00Z',
  ultimoUso: null,
};
const LUIS: DispositivoMovil = { ...ANA, id: 2, nombre: 'Móvil de Luis' };

describe('DispositivosMovilService', () => {
  let http: HttpTestingController;
  let service: DispositivosMovilService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    service = TestBed.inject(DispositivosMovilService);
  });

  afterEach(() => http.verify());

  function cargar(lista: DispositivoMovil[], direccion: string | null = DIRECCION): void {
    service.cargar();
    http.expectOne('/api/movil/configuracion').flush({ direccionRemota: direccion });
    http.expectOne('/api/movil/dispositivos').flush(lista);
  }

  it('cargar trae la dirección y la lista a la vez', () => {
    expect(service.direccion()).toBeUndefined();
    cargar([ANA], null);

    expect(service.direccion()).toBeNull();
    expect(service.dispositivos()).toEqual([ANA]);
    expect(service.cargando()).toBe(false);
  });

  it('si falla, guarda el error y lo quita al volver a cargar bien', () => {
    service.cargar();
    http.expectOne('/api/movil/configuracion').flush(null, { status: 500, statusText: 'Error' });
    // La otra petición se corta: no deja media lista
    expect(http.expectOne('/api/movil/dispositivos').cancelled).toBe(true);

    expect(service.errorCarga()?.estado).toBe(500);
    expect(service.dispositivos()).toBeNull();

    cargar([ANA]);
    expect(service.errorCarga()).toBeNull();
  });

  it('crearVinculo manda el nombre', () => {
    let url = '';
    service.crearVinculo('Móvil de Ana').subscribe((v) => (url = v.url));

    const peticion = http.expectOne('/api/movil/vinculos');
    expect(peticion.request.body).toEqual({ nombre: 'Móvil de Ana' });
    peticion.flush({ url: `https://${DIRECCION}/vincular#c=x`, caduca: '2026-12-06T10:10:00Z' });
    expect(url).toContain(DIRECCION);
  });

  it('desvincular lo quita de la lista, también si ya no estaba (404)', () => {
    cargar([ANA, LUIS]);

    service.desvincular(1).subscribe();
    http.expectOne({ method: 'DELETE', url: '/api/movil/dispositivos/1' }).flush(null);
    expect(service.dispositivos()).toEqual([LUIS]);

    service.desvincular(2).subscribe();
    http
      .expectOne('/api/movil/dispositivos/2')
      .flush({ status: 404 }, { status: 404, statusText: 'Not Found' });
    expect(service.dispositivos()).toEqual([]);
  });

  it('una lista que ya venía de camino no vuelve a pintar el móvil recién desvinculado', () => {
    cargar([ANA, LUIS]);
    service.cargar();
    let comprobada: DispositivoMovil[] = [];
    service.actualizarLista().subscribe((lista) => (comprobada = lista));
    const [configuracion, enCamino, deLaComprobacion] = [
      http.expectOne('/api/movil/configuracion'),
      ...http.match('/api/movil/dispositivos'),
    ];

    service.desvincular(1).subscribe();
    http.expectOne('/api/movil/dispositivos/1').flush(null);
    configuracion.flush({ direccionRemota: DIRECCION });
    enCamino.flush([ANA, LUIS]);
    deLaComprobacion.flush([ANA, LUIS]);

    expect(service.dispositivos()).toEqual([LUIS]);
    expect(comprobada).toEqual([ANA, LUIS]);
  });

  it('si desvincular falla por otra cosa, la lista se queda y llega el error', () => {
    cargar([ANA]);
    let error: ErrorApi | undefined;
    service.desvincular(1).subscribe({ error: (e: ErrorApi) => (error = e) });

    http.expectOne('/api/movil/dispositivos/1').error(new ProgressEvent('error'));

    expect(error?.estado).toBe(0);
    expect(service.dispositivos()).toEqual([ANA]);
  });
});
