import { HttpClient, HttpRequest, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { DatosSinConexionService } from '../services/datos-sin-conexion.service';
import { horaLecturasInterceptor, rutaDeLectura } from './hora-lecturas.interceptor';

describe('horaLecturasInterceptor', () => {
  let http: HttpTestingController;
  let cliente: HttpClient;
  let apuntar: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([horaLecturasInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    cliente = TestBed.inject(HttpClient);
    apuntar = vi.spyOn(TestBed.inject(DatosSinConexionService), 'apuntarLectura');
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('apunta la hora de la cabecera Date: la de cuando la API dio la lectura', () => {
    cliente.get('/api/candidaturas', { params: { estado: 'Enviada' } }).subscribe();

    http
      .expectOne('/api/candidaturas?estado=Enviada')
      .flush([], { headers: { Date: 'Fri, 04 Dec 2026 09:15:00 GMT' } });

    expect(apuntar).toHaveBeenCalledExactlyOnceWith(
      '/api/candidaturas',
      new Date('2026-12-04T09:15:00Z'),
    );
  });

  it('sin cabecera Date, la de ahora', () => {
    const antes = Date.now();
    cliente.get('/api/panel/hoy').subscribe();

    http.expectOne('/api/panel/hoy').flush({});

    expect(apuntar).toHaveBeenCalledTimes(1);
    const [ruta, fecha] = apuntar.mock.calls[0] as [string, Date];
    expect(ruta).toBe('/api/panel/hoy');
    expect(fecha.getTime()).toBeGreaterThanOrEqual(antes);
  });

  it('no apunta nada si la petición falla', () => {
    cliente.get('/api/estadisticas').subscribe({ error: () => undefined });

    http.expectOne('/api/estadisticas').error(new ProgressEvent('error'));

    expect(apuntar).not.toHaveBeenCalled();
  });

  it('no apunta lo que el service worker no guarda', () => {
    cliente.get('/api/sistema/info').subscribe();
    http
      .expectOne('/api/sistema/info')
      .flush({}, { headers: { Date: 'Fri, 04 Dec 2026 09:15:00 GMT' } });

    expect(apuntar).not.toHaveBeenCalled();
  });
});

describe('rutaDeLectura', () => {
  function ruta(url: string, metodo: 'GET' | 'POST' = 'GET', base = ''): string | null {
    return rutaDeLectura(new HttpRequest(metodo, url, null), base);
  }

  it('las cuatro lecturas que guarda el service worker, sin la consulta', () => {
    expect(ruta('/api/panel/hoy')).toBe('/api/panel/hoy');
    expect(ruta('/api/candidaturas')).toBe('/api/candidaturas');
    expect(ruta('/api/candidaturas?estado=Enviada')).toBe('/api/candidaturas');
    expect(ruta('/api/candidaturas/7')).toBe('/api/candidaturas/7');
    expect(ruta('/api/estadisticas')).toBe('/api/estadisticas');
    expect(ruta('http://pc:5180/api/estadisticas', 'GET', 'http://pc:5180')).toBe(
      '/api/estadisticas',
    );
  });

  it('nada más: ni otras rutas, ni lo que no es GET, ni otra dirección', () => {
    expect(ruta('/api/candidaturas/7/historial')).toBeNull();
    expect(ruta('/api/sistema/info')).toBeNull();
    expect(ruta('/api/panel/hoyx')).toBeNull();
    expect(ruta('/api/candidaturas', 'POST')).toBeNull();
    expect(ruta('https://otro.example/api/candidaturas', 'GET', 'http://pc:5180')).toBeNull();
  });
});
