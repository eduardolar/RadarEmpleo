import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
import { SistemaInfo } from '../../../core/interfaces/sistema-info.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { EstadoCorreo } from '../../interfaces/estado-correo.interface';
import { INTERVALO_SONDEO_CORREO_MS } from '../../services/correo.service';
import {
  crearConectado,
  crearConectando,
  crearEstadoCorreo,
} from '../../utils/estado-correo-de-prueba';
import { BloqueCorreo } from './bloque-correo';

const URL_ESTADO = '/api/correo/estado';
// Las 11:00 en Madrid
const AHORA = new Date('2026-12-04T10:00:00Z');

describe('BloqueCorreo', () => {
  let http: HttpTestingController;
  let abrirDialogo: ReturnType<typeof vi.fn>;
  let fixture: ComponentFixture<BloqueCorreo>;

  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(AHORA);
    abrirDialogo = vi.fn(() => ({ afterClosed: () => of(false) }));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MatDialog, useValue: { open: abrirDialogo } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
    vi.restoreAllMocks();
    document.body.replaceChildren();
  });

  const elemento = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const texto = (): string => elemento().textContent!.replace(/\s+/g, ' ');
  const estadoVisible = (): string =>
    elemento().querySelector('[role="status"]')!.textContent!.replace(/\s+/g, ' ').trim();
  const botones = (): string[] =>
    [...elemento().querySelectorAll('button')].map((b) => b.textContent!.trim());
  const boton = (nombre: string): HTMLButtonElement =>
    [...elemento().querySelectorAll('button')].find((b) => b.textContent!.trim() === nombre)!;
  const titulo = (): HTMLElement => elemento().querySelector('h2')!;

  /** Pinta el bloque con la info dada y, si se da, responde el estado del correo */
  function pintar(estado: EstadoCorreo | null, info: Partial<SistemaInfo> = {}): void {
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo(info));
    fixture = TestBed.createComponent(BloqueCorreo);
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
    if (estado) {
      http.expectOne(URL_ESTADO).flush(estado);
      fixture.detectChanges();
    }
  }

  it('mientras pregunta dice que lo está comprobando', () => {
    pintar(null);
    expect(estadoVisible()).toBe('Comprobando el correo…');
    http.expectOne(URL_ESTADO).flush(crearEstadoCorreo());
  });

  it('sin conectar: lo explica y ofrece «Conectar mi correo»', () => {
    pintar(crearEstadoCorreo());

    expect(estadoVisible()).toContain('Sin conectar');
    expect(estadoVisible()).toContain('Conecta tu cuenta de Outlook o Hotmail');
    expect(botones()).toEqual(['Conectar mi correo']);
  });

  it('al conectar enseña el código, el enlace y la cuenta atrás, y lleva el foco al título', () => {
    pintar(crearEstadoCorreo());
    const conectar = boton('Conectar mi correo');
    conectar.focus();
    conectar.click();
    fixture.detectChanges();
    expect(conectar.textContent!.trim()).toBe('Pidiendo el código…');
    expect(conectar.getAttribute('aria-disabled')).toBe('true');

    const peticion = http.expectOne('/api/correo/conectar');
    expect(peticion.request.body).toEqual({});
    peticion.flush(crearConectando(AHORA), { status: 202, statusText: 'Accepted' });
    fixture.detectChanges();

    expect(estadoVisible()).toContain('Esperando a Microsoft');
    expect(estadoVisible()).toContain('nunca verá tu contraseña');
    expect(elemento().querySelector('.font-mono')!.textContent!.trim()).toBe('ABCD-1234');
    const enlace = elemento().querySelector<HTMLAnchorElement>('a')!;
    expect(enlace.href).toBe('https://microsoft.com/link');
    expect(enlace.target).toBe('_blank');
    expect(enlace.rel).toBe('noopener noreferrer');
    expect(enlace.textContent!.trim()).toBe('Abrir microsoft.com/link');
    expect(enlace.getAttribute('aria-label')).toMatch(/^Abrir microsoft\.com\/link/);
    expect(texto()).toContain('Vale hasta las 11:15 · quedan 15:00');
    expect(botones()).toEqual(['Copiar código', 'Cancelar']);
    expect(document.activeElement).toBe(titulo());

    vi.advanceTimersByTime(1000);
    fixture.detectChanges();
    expect(texto()).toContain('quedan 14:59');
    http.expectNone(URL_ESTADO);
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });

  it('el código caducado lo dice en lugar de la cuenta atrás', () => {
    pintar(crearConectando(AHORA, { expiraEn: new Date(AHORA.getTime() + 1000).toISOString() }));

    vi.advanceTimersByTime(2000);
    fixture.detectChanges();

    expect(texto()).toContain('El código ya ha caducado.');
    expect(texto()).not.toContain('quedan');
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearEstadoCorreo({ estado: 'Caducado' }));
  });

  it('«Copiar código» lo copia y lo dice; si no puede, dice qué hacer', async () => {
    const escribir = vi.fn(() => Promise.resolve());
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText: escribir },
      configurable: true,
    });
    pintar(crearConectando(AHORA));
    const avisoCopia = (): string =>
      elemento().querySelectorAll('[role="status"]')[1].textContent!.trim();
    expect(avisoCopia()).toBe('');

    boton('Copiar código').click();
    await Promise.resolve();
    fixture.detectChanges();
    expect(escribir).toHaveBeenCalledWith('ABCD-1234');
    expect(avisoCopia()).toBe('Código copiado.');

    escribir.mockReturnValue(Promise.reject(new Error('sin permiso')));
    boton('Copiar código').click();
    await Promise.resolve();
    await Promise.resolve();
    fixture.detectChanges();
    expect(avisoCopia()).toBe(
      'No se ha podido copiar. Escribe el código a mano en la web de Microsoft.',
    );
    Object.defineProperty(navigator, 'clipboard', { value: undefined, configurable: true });
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
  });

  it('«Cancelar» corta la conexión y vuelve a ofrecer conectar', () => {
    pintar(crearConectando(AHORA));
    const cancelar = boton('Cancelar');
    expect(cancelar.getAttribute('aria-label')).toBe('Cancelar la conexión del correo');
    cancelar.focus();

    cancelar.click();
    http.expectOne('/api/correo/cancelar-conexion').flush(crearEstadoCorreo());
    fixture.detectChanges();

    expect(estadoVisible()).toContain('Sin conectar');
    expect(botones()).toEqual(['Conectar mi correo']);
    expect(document.activeElement).toBe(titulo());
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 2);
    http.expectNone(URL_ESTADO);
  });

  it('conectado: la cuenta, el modo prueba y «Desconectar»', () => {
    pintar(crearConectado());

    expect(estadoVisible()).toContain('Conectado');
    expect(estadoVisible()).toContain('Como Persona Ejemplo (persona.ejemplo@hotmail.com).');
    expect(estadoVisible()).toContain('Modo prueba: por ahora los correos solo pueden ir');
    expect(botones()).toEqual(['Desconectar']);
    expect(boton('Desconectar').getAttribute('aria-label')).toMatch(/^Desconectar/);
  });

  it('«Desconectar» pregunta antes y, si no se confirma, no hace nada', () => {
    pintar(crearConectado({ soloACuentaConectada: false }));
    expect(texto()).not.toContain('Modo prueba');

    boton('Desconectar').click();

    expect(abrirDialogo).toHaveBeenCalledTimes(1);
    const datos = (abrirDialogo.mock.lastCall as unknown[])[1] as { data: { mensaje: string } };
    expect(datos.data.mensaje).toContain('persona.ejemplo@hotmail.com');
    http.expectNone('/api/correo/desconectar');
  });

  it('«Desconectar» confirmado lo desconecta', () => {
    abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
    pintar(crearConectado());

    boton('Desconectar').click();
    http.expectOne('/api/correo/desconectar').flush(crearEstadoCorreo());
    fixture.detectChanges();

    expect(estadoVisible()).toContain('Sin conectar');
    expect(botones()).toEqual(['Conectar mi correo']);
  });

  it('si no se puede desconectar, lo avisa y enseña el estado que hay', () => {
    abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
    pintar(crearConectado());

    boton('Desconectar').click();
    http
      .expectOne('/api/correo/desconectar')
      .flush(
        { detail: 'No se ha podido borrar la sesión guardada.' },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne(URL_ESTADO).flush(crearConectado());
    fixture.detectChanges();

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'No se ha podido borrar la sesión guardada.',
    );
    expect(botones()).toEqual(['Desconectar']);
  });

  it.each([
    ['Caducado' as const, 'El código ha caducado'],
    ['Error' as const, 'No se ha podido conectar'],
  ])('%s: el motivo y «Volver a conectar»', (estado, etiqueta) => {
    pintar(crearEstadoCorreo({ estado, motivo: 'Motivo de la API.' }));

    expect(estadoVisible()).toContain(etiqueta);
    expect(estadoVisible()).toContain('Motivo de la API.');
    expect(botones()).toEqual(['Volver a conectar']);
  });

  it('sin configurar: lo explica sin botones', () => {
    pintar(crearEstadoCorreo({ estado: 'SinConfigurar', configurado: false }));

    expect(estadoVisible()).toContain('Falta registrar RadarEmpleo en Microsoft');
    expect(botones()).toEqual([]);
  });

  it('desde el móvil: el estado sin botones ni código y que se cambia desde el PC', () => {
    pintar(
      crearConectando(AHORA, {
        codigo: null,
        url: null,
        expiraEn: null,
        puedeCancelar: false,
      }),
      { desdeElPc: false },
    );

    expect(estadoVisible()).toContain('Se está conectando la cuenta desde el PC.');
    expect(botones()).toEqual([]);
    expect(elemento().querySelector('a')).toBeNull();
    expect(texto()).toContain('El correo se conecta y se desconecta desde el PC.');

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado({ puedeDesconectar: false }));
    fixture.detectChanges();
    expect(estadoVisible()).toContain('Conectado');
    expect(botones()).toEqual([]);
  });

  it('un cambio de estado no se lleva el foco si se está en otro sitio de la página', () => {
    const fuera = document.createElement('input');
    document.body.appendChild(fuera);
    pintar(crearConectando(AHORA));
    fuera.focus();

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    http.expectOne(URL_ESTADO).flush(crearConectado());
    fixture.detectChanges();

    expect(estadoVisible()).toContain('Conectado');
    expect(document.activeElement).toBe(fuera);
  });

  it('un 403 al conectar enseña el motivo de la API', () => {
    pintar(crearEstadoCorreo());

    boton('Conectar mi correo').click();
    http
      .expectOne('/api/correo/conectar')
      .flush(
        { detail: 'Esto solo se puede hacer desde el PC.' },
        { status: 403, statusText: 'Forbidden' },
      );
    http.expectOne(URL_ESTADO).flush(crearEstadoCorreo());
    fixture.detectChanges();

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'Esto solo se puede hacer desde el PC.',
    );
  });

  it('si la API no deja consultar el estado (403): «Solo desde el PC», sin botones', () => {
    pintar(null);
    http.expectOne(URL_ESTADO).flush(null, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();

    expect(estadoVisible()).toContain('Solo desde el PC');
    expect(botones()).toEqual([]);
  });

  it('si falla la consulta, lo avisa y «Reintentar» vuelve a preguntar', () => {
    pintar(null);
    http.expectOne(URL_ESTADO).flush({ title: 'Fallo' }, { status: 500, statusText: 'Error' });
    fixture.detectChanges();

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'No se ha podido consultar el correo.',
    );
    boton('Reintentar').click();
    http.expectOne(URL_ESTADO).flush(crearEstadoCorreo());
    fixture.detectChanges();

    expect(elemento().querySelector('[role="alert"]')).toBeNull();
    expect(estadoVisible()).toContain('Sin conectar');
  });

  it('en la demo no pregunta nada', () => {
    pintar(null, { modo: 'Demo' });

    expect(estadoVisible()).toContain('En la demo no se conecta ningún correo.');
    expect(botones()).toEqual([]);
    http.expectNone(URL_ESTADO);
  });
});
