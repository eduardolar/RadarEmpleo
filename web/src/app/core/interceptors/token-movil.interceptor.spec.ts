import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { CLAVE_TOKEN_MOVIL, MovilService } from '../../movil/services/movil.service';
import {
  CABECERA_TOKEN_MOVIL,
  CODIGO_MOVIL_NO_VINCULADO,
  esDeLaApi,
  tokenMovilInterceptor,
} from './token-movil.interceptor';

const TOKEN = 'codigo-de-acceso-inventado';

const NO_VINCULADO = {
  status: 401,
  title: 'Este móvil no está vinculado.',
  detail: 'Este móvil ya no está vinculado. Vincúlalo otra vez desde Ajustes, en el PC.',
  codigo: CODIGO_MOVIL_NO_VINCULADO,
};

describe('tokenMovilInterceptor', () => {
  let http: HttpTestingController;
  let cliente: HttpClient;
  let navegar: ReturnType<typeof vi.spyOn>;

  function configurar(token: string | null): void {
    if (token !== null) {
      localStorage.setItem(CLAVE_TOKEN_MOVIL, token);
    }
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([tokenMovilInterceptor])),
        provideHttpClientTesting(),
        provideRouter([]),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    cliente = TestBed.inject(HttpClient);
    navegar = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  }

  beforeEach(() => localStorage.clear());
  afterEach(() => {
    http.verify();
    localStorage.clear();
  });

  describe('en el móvil, con código', () => {
    beforeEach(() => configurar(TOKEN));

    it('lo pone en cada petición a /api y a /health', () => {
      cliente.get('/api/candidaturas').subscribe();
      cliente.post('/api/candidaturas/1/notas', { texto: 'Hola' }).subscribe();
      cliente.get('/health').subscribe();

      for (const url of ['/api/candidaturas', '/api/candidaturas/1/notas', '/health']) {
        expect(http.expectOne(url).request.headers.get(CABECERA_TOKEN_MOVIL)).toBe(TOKEN);
      }
    });

    it('no lo pone en peticiones a otras direcciones', () => {
      const ajenas = [
        'https://otra-web.example/api/candidaturas',
        '//otra-web.example/api/candidaturas',
        '/apis/candidaturas',
        '/assets/iconos.svg',
      ];
      ajenas.forEach((url) => cliente.get(url).subscribe());

      for (const url of ajenas) {
        expect(http.expectOne(url).request.headers.has(CABECERA_TOKEN_MOVIL)).toBe(false);
      }
    });

    it('con un 401 «no vinculado», olvida el código y lleva a /vincular', () => {
      const movil = TestBed.inject(MovilService);
      let error: unknown;
      cliente.get('/api/panel/hoy').subscribe({ error: (e: unknown) => (error = e) });

      http
        .expectOne('/api/panel/hoy')
        .flush(NO_VINCULADO, { status: 401, statusText: 'Unauthorized' });

      expect(navegar).toHaveBeenCalledWith('/vincular');
      expect(movil.token()).toBeNull();
      expect(movil.desvinculado()).toBe(true);
      expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBeNull();
      // Quien hizo la petición sigue recibiendo su error
      expect(error).toBeTruthy();

      cliente.get('/api/candidaturas').subscribe({ error: () => undefined });
      expect(http.expectOne('/api/candidaturas').request.headers.has(CABECERA_TOKEN_MOVIL)).toBe(
        false,
      );
    });

    it('un 401 «no vinculado» con un código ya sustituido no lleva a /vincular ni lo borra', () => {
      cliente.get('/api/panel/hoy').subscribe({ error: () => undefined });
      const peticion = http.expectOne('/api/panel/hoy');
      // Mientras tanto, otra pestaña vuelve a vincular el móvil
      localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-nuevo');
      window.dispatchEvent(new StorageEvent('storage', { key: CLAVE_TOKEN_MOVIL }));

      peticion.flush(NO_VINCULADO, { status: 401, statusText: 'Unauthorized' });

      expect(navegar).not.toHaveBeenCalled();
      expect(TestBed.inject(MovilService).token()).toBe('codigo-nuevo');
      expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBe('codigo-nuevo');
    });

    it('al canjear un QR nuevo manda el código de antes (el PC lo da de baja) y guarda el nuevo', () => {
      const movil = TestBed.inject(MovilService);
      movil.canjear('codigo-del-qr').subscribe();

      const canje = http.expectOne('/api/movil/canjear');
      expect(canje.request.headers.get(CABECERA_TOKEN_MOVIL)).toBe(TOKEN);
      canje.flush({ id: 2, nombre: 'Móvil de Ana', token: 'codigo-nuevo' });

      expect(movil.token()).toBe('codigo-nuevo');
      expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBe('codigo-nuevo');
    });

    it('otros 401 y otros errores no llevan a /vincular ni borran el código', () => {
      cliente.get('/api/candidaturas').subscribe({ error: () => undefined });
      cliente.get('/api/agentes/estado').subscribe({ error: () => undefined });

      http
        .expectOne('/api/candidaturas')
        .flush({ status: 401, title: 'Otro' }, { status: 401, statusText: 'Unauthorized' });
      http
        .expectOne('/api/agentes/estado')
        .flush({ status: 403, codigo: 'SoloPc' }, { status: 403, statusText: 'Forbidden' });

      expect(navegar).not.toHaveBeenCalled();
      expect(TestBed.inject(MovilService).token()).toBe(TOKEN);
    });
  });

  describe('en el PC, sin código', () => {
    beforeEach(() => configurar(null));

    it('las peticiones salen sin la cabecera', () => {
      cliente.get('/api/candidaturas').subscribe();

      expect(http.expectOne('/api/candidaturas').request.headers.has(CABECERA_TOKEN_MOVIL)).toBe(
        false,
      );
    });

    it('un 401 «no vinculado» sin código (el móvil nunca se vinculó) lleva a /vincular', () => {
      cliente.get('/api/panel/hoy').subscribe({ error: () => undefined });

      http
        .expectOne('/api/panel/hoy')
        .flush(NO_VINCULADO, { status: 401, statusText: 'Unauthorized' });

      expect(navegar).toHaveBeenCalledWith('/vincular');
      expect(TestBed.inject(MovilService).desvinculado()).toBe(false);
    });

    it('un 401 sin «no vinculado» no lleva a ninguna parte', () => {
      cliente.get('/api/candidaturas').subscribe({ error: () => undefined });

      http
        .expectOne('/api/candidaturas')
        .flush('Error', { status: 401, statusText: 'Unauthorized' });

      expect(navegar).not.toHaveBeenCalled();
      expect(TestBed.inject(MovilService).desvinculado()).toBe(false);
    });
  });
});

describe('esDeLaApi', () => {
  it('reconoce /api y /health de la propia API y nada más', () => {
    expect(esDeLaApi('/api')).toBe(true);
    expect(esDeLaApi('/api/candidaturas?estado=Enviada')).toBe(true);
    expect(esDeLaApi('/health')).toBe(true);
    expect(esDeLaApi('/healthz')).toBe(false);
    expect(esDeLaApi('/vincular')).toBe(false);
    expect(esDeLaApi('https://otra-web.example/api')).toBe(false);
  });

  it('con una base absoluta, solo esa dirección exacta', () => {
    const base = 'http://pc:5180';

    expect(esDeLaApi('http://pc:5180/api/x', base)).toBe(true);
    expect(esDeLaApi('http://pc:5180.evil.com/api', base)).toBe(false);
    expect(esDeLaApi('http://pc:5180@example.com/api', base)).toBe(false);
    expect(esDeLaApi('/api', base)).toBe(false);
  });
});
