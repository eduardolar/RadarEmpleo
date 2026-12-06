import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { DatosSinConexionService } from '../../core/services/datos-sin-conexion.service';
import { CLAVE_TOKEN_MOVIL, MovilService } from './movil.service';

const VINCULADO = { id: 3, nombre: 'Móvil de prueba', token: 'codigo-de-acceso-nuevo' };

describe('MovilService', () => {
  let http: HttpTestingController;

  function crear(): MovilService {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    return TestBed.inject(MovilService);
  }

  beforeEach(() => localStorage.clear());
  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  it('sin nada guardado (el PC), no hay código', () => {
    const service = crear();

    expect(service.token()).toBeNull();
    expect(service.vinculado()).toBe(false);
    expect(service.desvinculado()).toBe(false);
  });

  it('lee el código guardado en el dispositivo', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-guardado');

    expect(crear().token()).toBe('codigo-guardado');
  });

  it('canjear manda el código del QR y guarda el de acceso', () => {
    const service = crear();
    let respuesta: unknown;
    service.canjear('codigo-del-qr').subscribe((r) => (respuesta = r));

    const peticion = http.expectOne('/api/movil/canjear');
    expect(peticion.request.method).toBe('POST');
    expect(peticion.request.body).toEqual({ codigo: 'codigo-del-qr' });
    peticion.flush(VINCULADO);

    expect(respuesta).toEqual(VINCULADO);
    expect(service.token()).toBe(VINCULADO.token);
    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBe(VINCULADO.token);
  });

  it('si el código no vale, no guarda nada y da el mensaje de la API', () => {
    const service = crear();
    let error: ErrorApi | undefined;
    service.canjear('codigo-usado').subscribe({ error: (e: ErrorApi) => (error = e) });

    http
      .expectOne('/api/movil/canjear')
      .flush(
        { status: 409, detail: 'Este código ya se ha usado.', codigo: 'CodigoUsado' },
        { status: 409, statusText: 'Conflict' },
      );

    expect(error?.mensaje).toBe('Este código ya se ha usado.');
    expect(service.token()).toBeNull();
  });

  it('olvidar borra el código si es el que se mandó, y no si ya hay otro', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-viejo');
    const service = crear();

    expect(service.olvidar('otro-codigo')).toBe(false);
    expect(service.token()).toBe('codigo-viejo');

    expect(service.olvidar('codigo-viejo')).toBe(true);
    expect(service.token()).toBeNull();
    expect(service.desvinculado()).toBe(true);
    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBeNull();
  });

  it('al olvidar el código borra también lo guardado para verse sin el PC, y solo entonces', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-viejo');
    const service = crear();
    const borrar = vi.spyOn(TestBed.inject(DatosSinConexionService), 'borrar');

    service.olvidar('otro-codigo');
    expect(borrar).not.toHaveBeenCalled();

    service.olvidar('codigo-viejo');
    expect(borrar).toHaveBeenCalledTimes(1);
  });

  it('si borrar lo guardado falla, olvidar no deja el error sin atender', async () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-viejo');
    const service = crear();
    const fallo = Promise.reject(new Error('Cache Storage roto'));
    const capturado = vi.spyOn(fallo, 'catch');
    vi.spyOn(TestBed.inject(DatosSinConexionService), 'borrar').mockReturnValue(fallo);

    expect(service.olvidar('codigo-viejo')).toBe(true);

    expect(capturado).toHaveBeenCalledTimes(1);
    await expect(capturado.mock.results[0].value).resolves.toBeUndefined();
  });

  it('volver a vincular cancela el borrado pendiente de lo guardado', () => {
    const service = crear();
    const cancelar = vi.spyOn(TestBed.inject(DatosSinConexionService), 'cancelarBorrado');

    service.canjear('codigo-del-qr').subscribe();
    expect(cancelar).not.toHaveBeenCalled();
    http.expectOne('/api/movil/canjear').flush(VINCULADO);

    expect(cancelar).toHaveBeenCalledTimes(1);
  });

  it('olvidar no borra el código que otra pestaña acaba de guardar, y pasa a usarlo', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'T1');
    const service = crear();
    // Otra pestaña se vincula de nuevo sin que llegue el evento «storage»
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'T2');

    expect(service.olvidar('T1')).toBe(false);

    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBe('T2');
    expect(service.token()).toBe('T2');
    expect(service.desvinculado()).toBe(false);
  });

  it('se entera de lo que otra pestaña guarda o borra', () => {
    const service = crear();

    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'T2');
    window.dispatchEvent(new StorageEvent('storage', { key: CLAVE_TOKEN_MOVIL }));
    expect(service.token()).toBe('T2');

    localStorage.removeItem(CLAVE_TOKEN_MOVIL);
    window.dispatchEvent(new StorageEvent('storage', { key: CLAVE_TOKEN_MOVIL }));
    expect(service.token()).toBeNull();
    // Otra pestaña lo ha desvinculado: /vincular lo dirá igual que con un 401
    expect(service.desvinculado()).toBe(true);

    // Otras claves no le afectan
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'T3');
    window.dispatchEvent(new StorageEvent('storage', { key: 'otra-clave' }));
    expect(service.token()).toBeNull();
  });

  it('desvincularEste lo pide a la API y, si sale bien, borra el código de aquí', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-guardado');
    const service = crear();
    let hecho = false;
    service.desvincularEste().subscribe(() => (hecho = true));

    const peticion = http.expectOne('/api/movil/yo');
    expect(peticion.request.method).toBe('DELETE');
    expect(service.token()).toBe('codigo-guardado');
    peticion.flush(null, { status: 204, statusText: 'No Content' });

    expect(hecho).toBe(true);
    expect(service.token()).toBeNull();
    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBeNull();
  });

  it('si el PC ya no conocía este móvil (404), desvincularEste también borra el código', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-guardado');
    const service = crear();
    let hecho = false;
    service.desvincularEste().subscribe(() => (hecho = true));

    http
      .expectOne('/api/movil/yo')
      .flush({ status: 404 }, { status: 404, statusText: 'Not Found' });

    expect(hecho).toBe(true);
    expect(service.token()).toBeNull();
    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBeNull();
  });

  it('si desvincularEste falla, el código se queda', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-guardado');
    const service = crear();
    service.desvincularEste().subscribe({ error: () => undefined });

    http.expectOne('/api/movil/yo').flush(null, { status: 500, statusText: 'Error' });

    expect(service.token()).toBe('codigo-guardado');
  });

  it('volver a vincular quita el aviso de desvinculado', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-viejo');
    const service = crear();
    service.olvidar('codigo-viejo');

    service.canjear('codigo-del-qr').subscribe();
    http.expectOne('/api/movil/canjear').flush(VINCULADO);

    expect(service.desvinculado()).toBe(false);
    expect(service.vinculado()).toBe(true);
  });
});
