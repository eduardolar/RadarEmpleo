import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
import { SistemaInfo } from '../../../core/interfaces/sistema-info.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { EstadoCorreo } from '../../interfaces/estado-correo.interface';
import {
  CorreoService,
  INTERVALO_SONDEO_CORREO_MS,
  MARGEN_TRAS_CADUCAR_MS,
} from '../../services/correo.service';
import {
  crearCaducado,
  crearConectado,
  crearConectando,
  crearConError,
  crearEstadoCorreo,
} from '../../utils/estado-correo-de-prueba';
import { TEXTO_SOLO_DESDE_EL_PC } from '../../utils/textos-correo';
import { BloqueCorreo } from './bloque-correo';

const URL_ESTADO = '/api/correo/estado';
// Las 11:00 en Madrid
const AHORA = new Date('2026-12-04T10:00:00Z');
const COPIAR_Y_ABRIR = 'Copiar el código y abrir microsoft.com/link';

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
    // Vuelve el portapapeles de verdad (el del prototipo) si algún test puso uno suyo
    Reflect.deleteProperty(navigator, 'clipboard');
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
  const avisoCopia = (): string =>
    elemento().querySelectorAll('[role="status"]')[1].textContent!.trim();

  function ponerPortapapeles(escribir: (texto: string) => Promise<void>): void {
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText: escribir },
      configurable: true,
    });
  }

  /** Pinta el bloque con la info dada y, si se da, responde el estado del correo */
  function pintar(estado: EstadoCorreo | null, info: Partial<SistemaInfo> = {}): void {
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo(info));
    fixture = TestBed.createComponent(BloqueCorreo);
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
    if (estado) {
      responder(estado);
    }
  }

  function responder(estado: EstadoCorreo): void {
    http.expectOne(URL_ESTADO).flush(estado);
    fixture.detectChanges();
  }

  it('mientras pregunta dice que lo está comprobando', () => {
    pintar(null);
    expect(estadoVisible()).toBe('Comprobando la conexión del correo…');
    responder(crearEstadoCorreo());
  });

  it('sin conectar: lo explica y ofrece «Conectar el correo»', () => {
    pintar(crearEstadoCorreo());

    expect(estadoVisible()).toContain('Sin conectar');
    expect(estadoVisible()).toContain('Recibirás un código para escribirlo en la web de Microsoft');
    expect(botones()).toEqual(['Conectar el correo']);
  });

  it('al conectar enseña los pasos, el código y la caducidad, con el foco en el botón principal', () => {
    pintar(crearEstadoCorreo());
    const conectar = boton('Conectar el correo');
    conectar.focus();
    conectar.click();
    fixture.detectChanges();
    expect(conectar.textContent!.trim()).toBe('Pidiendo el código…');
    expect(conectar.getAttribute('aria-disabled')).toBe('true');

    const peticion = http.expectOne('/api/correo/conectar');
    expect(peticion.request.body).toEqual({});
    peticion.flush(crearConectando(AHORA), { status: 202, statusText: 'Accepted' });
    fixture.detectChanges();

    expect(estadoVisible()).toBe('Falta escribir el código en Microsoft');
    expect(elemento().querySelectorAll('ol > li')).toHaveLength(3);
    expect(texto()).toContain('Vuelve aquí: se conectará solo.');
    expect(texto()).toContain('ver tu nombre y tu dirección; nunca verá tu contraseña.');
    expect(elemento().querySelector('.font-mono')!.textContent!.trim()).toBe('ABCD-1234');
    expect(texto()).toContain('Caduca a las 11:15 (quedan 15 min)');
    expect(botones()).toEqual([COPIAR_Y_ABRIR, 'Copiar código', 'Cancelar']);
    const principal = boton(COPIAR_Y_ABRIR);
    expect(principal.getAttribute('aria-label')).toMatch(/^Copiar el código y abrir microsoft/);
    expect(document.activeElement).toBe(principal);

    vi.advanceTimersByTime(1000);
    fixture.detectChanges();
    expect(texto()).toContain('(quedan 14 min 59 s)');
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    responder(crearConectado());
  });

  it('el botón principal copia el código y abre la web de Microsoft en otra pestaña', async () => {
    const escribir = vi.fn(() => Promise.resolve());
    ponerPortapapeles(escribir);
    const abrir = vi.spyOn(window, 'open').mockReturnValue(null);
    pintar(crearConectando(AHORA));
    expect(avisoCopia()).toBe('');

    boton(COPIAR_Y_ABRIR).click();
    // Antes de esperar nada: abrir la pestaña tras un await lo bloquearía el navegador
    expect(escribir).toHaveBeenCalledWith('ABCD-1234');
    expect(abrir).toHaveBeenCalledWith('https://microsoft.com/link', '_blank', 'noopener');

    await Promise.resolve();
    fixture.detectChanges();
    expect(avisoCopia()).toBe(
      'Código copiado. Pégalo en la pestaña de Microsoft que se acaba de abrir.',
    );
  });

  it('«Copiar código» solo copia; si no puede, dice qué hacer', async () => {
    const escribir = vi.fn(() => Promise.resolve());
    ponerPortapapeles(escribir);
    const abrir = vi.spyOn(window, 'open');
    pintar(crearConectando(AHORA));

    boton('Copiar código').click();
    await Promise.resolve();
    fixture.detectChanges();
    expect(escribir).toHaveBeenCalledWith('ABCD-1234');
    expect(abrir).not.toHaveBeenCalled();
    expect(avisoCopia()).toBe('Código copiado. Pégalo en microsoft.com/link.');

    escribir.mockReturnValue(Promise.reject(new Error('sin permiso')));
    boton('Copiar código').click();
    await Promise.resolve();
    await Promise.resolve();
    fixture.detectChanges();
    expect(avisoCopia()).toBe(
      'No se ha podido copiar. Escribe el código a mano en microsoft.com/link.',
    );
  });

  it.each(['https://evil.example/link', 'javascript:alert(1)'])(
    'con una dirección que no es de Microsoft (%s) no la abre ni la enlaza',
    (url) => {
      const abrir = vi.spyOn(window, 'open');
      pintar(crearConectando(AHORA, { url }));

      expect(botones()).toEqual(['Copiar código', 'Cancelar']);
      expect(elemento().querySelector('a')).toBeNull();
      expect(texto()).not.toContain(url);
      expect(texto()).toContain('Escribe el código en microsoft.com/link.');
      boton('Copiar código').click();
      expect(abrir).not.toHaveBeenCalled();
    },
  );

  it('el código caducado: tachado, sin copiar ni abrir, y «Pedir otro código» con el foco', () => {
    pintar(crearConectando(AHORA, { expiraEn: new Date(AHORA.getTime() + 1000).toISOString() }));
    boton(COPIAR_Y_ABRIR).focus();

    vi.advanceTimersByTime(2000);
    fixture.detectChanges();

    expect(estadoVisible()).toBe('El código ha caducado');
    expect(texto()).toContain('Comprobando si se llegó a escribir a tiempo…');
    expect(texto()).not.toContain('quedan');
    expect(elemento().querySelector('ol')).toBeNull();
    const codigo = elemento().querySelector('.font-mono')!;
    expect(codigo.classList).toContain('line-through');
    expect(codigo.textContent).toContain('(caducado)');
    expect(botones()).toEqual(['Pedir otro código', 'Cancelar']);
    expect(boton('Pedir otro código').hasAttribute('mat-flat-button')).toBe(true);
    expect(document.activeElement).toBe(boton('Pedir otro código'));
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    responder(crearConError());
  });

  it('si pasa el margen sin saber si se escribió, lo dice y «Pedir otro código» cancela y pide uno', () => {
    const conectando = crearConectando(AHORA, { expiraEn: AHORA.toISOString() });
    pintar(conectando);
    // El sondeo pregunta hasta que pasa el margen y la API sigue sin cambiar
    for (let pasado = 0; pasado < MARGEN_TRAS_CADUCAR_MS; pasado += INTERVALO_SONDEO_CORREO_MS) {
      vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
      http.match(URL_ESTADO).forEach((peticion) => peticion.flush(conectando));
    }
    fixture.detectChanges();

    expect(texto()).toContain('No se ha podido comprobar si se llegó a escribir el código.');
    expect(texto()).not.toContain('Comprobando si se llegó a escribir');
    boton('Pedir otro código').click();
    fixture.detectChanges();
    expect(boton('Pidiendo el código…')).toBeDefined();
    http.expectOne('/api/correo/cancelar-conexion').flush(crearEstadoCorreo());
    http
      .expectOne('/api/correo/conectar')
      .flush(crearConectando(new Date(), { codigo: 'WXYZ-9876' }));
    fixture.detectChanges();

    expect(elemento().querySelector('.font-mono')!.textContent!.trim()).toBe('WXYZ-9876');
    expect(texto()).toContain('(quedan 15 min)');
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    responder(crearConectado());
  });

  it('«Cancelar» corta la conexión, vuelve a ofrecer conectar y lleva el foco al título', () => {
    pintar(crearConectando(AHORA));
    const cancelar = boton('Cancelar');
    expect(cancelar.getAttribute('aria-label')).toBe('Cancelar la conexión del correo');
    cancelar.focus();

    cancelar.click();
    http.expectOne('/api/correo/cancelar-conexion').flush(crearEstadoCorreo());
    fixture.detectChanges();

    expect(estadoVisible()).toContain('Sin conectar');
    expect(botones()).toEqual(['Conectar el correo']);
    expect(document.activeElement).toBe(titulo());
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 2);
    http.expectNone(URL_ESTADO);
  });

  it('conectado: la cuenta, el modo prueba y «Desconectar»', () => {
    pintar(crearConectado());

    expect(estadoVisible()).toContain('Conectado');
    expect(estadoVisible()).toContain(
      'Las candidaturas saldrán de persona.ejemplo@hotmail.example, firmadas como Persona Ejemplo.',
    );
    expect(estadoVisible()).toContain(
      'De momento, en pruebas: los correos solo se envían a tu propia dirección, no a las empresas.',
    );
    expect(botones()).toEqual(['Desconectar']);
    expect(boton('Desconectar').getAttribute('aria-label')).toMatch(/^Desconectar/);
  });

  it('«Desconectar» pregunta antes (y dice dónde quitar el permiso) y, si no se confirma, no hace nada', () => {
    pintar(crearConectado({ soloACuentaConectada: false }));
    expect(texto()).not.toContain('en pruebas');

    boton('Desconectar').click();

    expect(abrirDialogo).toHaveBeenCalledTimes(1);
    const datos = (abrirDialogo.mock.lastCall as unknown[])[1] as { data: { mensaje: string } };
    expect(datos.data.mensaje).toContain('persona.ejemplo@hotmail.example');
    expect(datos.data.mensaje).toContain('account.live.com/consent/Manage');
    http.expectNone('/api/correo/desconectar');
  });

  it('«Desconectar» confirmado lo desconecta', () => {
    abrirDialogo.mockReturnValue({ afterClosed: () => of(true) });
    pintar(crearConectado());

    boton('Desconectar').click();
    http.expectOne('/api/correo/desconectar').flush(crearEstadoCorreo());
    fixture.detectChanges();

    expect(estadoVisible()).toContain('Sin conectar');
    expect(botones()).toEqual(['Conectar el correo']);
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
    responder(crearConectado());

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'No se ha podido borrar la sesión guardada.',
    );
    expect(botones()).toEqual(['Desconectar']);
  });

  it.each([
    ['Caducado', crearCaducado(), 'Hay que volver a conectar'],
    ['Error', crearConError(), 'No se ha podido conectar'],
  ])('%s: el motivo, «Volver a conectar» y «Desconectar»', (_, estado, etiqueta) => {
    pintar(estado);

    expect(estadoVisible()).toContain(etiqueta);
    expect(botones()).toEqual(['Volver a conectar', 'Desconectar']);
  });

  it('sin configurar: lo explica sin botones', () => {
    pintar(crearEstadoCorreo({ estado: 'SinConfigurar', configurado: false }));

    expect(estadoVisible()).toContain('Falta registrar RadarEmpleo en Microsoft');
    expect(botones()).toEqual([]);
  });

  it('desde el móvil: el estado sin botones ni código, y que el código se ve en el PC', () => {
    pintar(
      crearConectando(AHORA, { codigo: null, url: null, expiraEn: null, puedeCancelar: false }),
      { desdeElPc: false },
    );

    expect(estadoVisible()).toContain('Conectando el correo');
    expect(estadoVisible()).toContain(
      'El código para conectar el correo se ve en el PC: abre RadarEmpleo allí.',
    );
    expect(botones()).toEqual([]);
    expect(elemento().querySelector('ol')).toBeNull();
    expect(texto()).not.toContain(TEXTO_SOLO_DESDE_EL_PC);

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    responder(crearConectado({ puedeDesconectar: false }));
    expect(estadoVisible()).toContain('Conectado');
    expect(botones()).toEqual([]);
    expect(texto()).toContain('Para conectar o desconectar el correo, abre RadarEmpleo en el PC.');
  });

  it('al destruirse deja de sondear', () => {
    pintar(crearConectando(AHORA));

    fixture.destroy();
    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS * 5);
    http.expectNone(URL_ESTADO);
  });

  it('al volver con un Conectando de otra visita, lo comprueba antes de enseñar el código', () => {
    pintar(crearConectando(AHORA));
    fixture.destroy();

    fixture = TestBed.createComponent(BloqueCorreo);
    fixture.detectChanges();
    expect(estadoVisible()).toBe('Comprobando la conexión del correo…');
    expect(elemento().querySelector('.font-mono')).toBeNull();
    responder(crearConectado());
    expect(estadoVisible()).toContain('Conectado');
    expect(TestBed.inject(CorreoService).estado()?.estado).toBe('Conectado');
  });

  it('un cambio de estado no se lleva el foco si se está en otro sitio de la página', () => {
    const fuera = document.createElement('input');
    document.body.appendChild(fuera);
    pintar(crearConectando(AHORA));
    fuera.focus();

    vi.advanceTimersByTime(INTERVALO_SONDEO_CORREO_MS);
    responder(crearConectado());

    expect(estadoVisible()).toContain('Conectado');
    expect(document.activeElement).toBe(fuera);
  });

  it('un 403 al conectar enseña el motivo de la API', () => {
    pintar(crearEstadoCorreo());

    boton('Conectar el correo').click();
    http
      .expectOne('/api/correo/conectar')
      .flush(
        { detail: 'Esto solo se puede hacer desde el PC.' },
        { status: 403, statusText: 'Forbidden' },
      );
    responder(crearEstadoCorreo());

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

  it('si falla la consulta, lo avisa y «Reintentar» vuelve a preguntar y lleva el foco al título', () => {
    pintar(null);
    http.expectOne(URL_ESTADO).flush({ title: 'Fallo' }, { status: 500, statusText: 'Error' });
    fixture.detectChanges();

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'No se ha podido comprobar la conexión del correo.',
    );
    const reintentar = boton('Reintentar');
    reintentar.focus();
    reintentar.click();
    responder(crearEstadoCorreo());

    expect(elemento().querySelector('[role="alert"]')).toBeNull();
    expect(estadoVisible()).toContain('Sin conectar');
    expect(document.activeElement).toBe(titulo());
  });

  it('mientras se reintenta el aviso sigue con «Reintentando…» y, si vuelve a fallar, el foco se queda', () => {
    pintar(null);
    http.expectOne(URL_ESTADO).flush({ title: 'Fallo' }, { status: 500, statusText: 'Error' });
    fixture.detectChanges();

    const reintentar = boton('Reintentar');
    reintentar.focus();
    reintentar.click();
    fixture.detectChanges();
    expect(elemento().querySelector('[role="alert"]')).not.toBeNull();
    expect(reintentar.textContent!.trim()).toBe('Reintentando…');
    expect(reintentar.getAttribute('aria-disabled')).toBe('true');
    expect(estadoVisible()).toBe('');

    http.expectOne(URL_ESTADO).flush({ title: 'Fallo' }, { status: 500, statusText: 'Error' });
    fixture.detectChanges();
    expect(reintentar.isConnected).toBe(true);
    expect(reintentar.textContent!.trim()).toBe('Reintentar');
    expect(document.activeElement).toBe(reintentar);
  });

  it('si «Reintentar» da 403, pasa a «Solo desde el PC» con el foco en el título', () => {
    pintar(null);
    http.expectOne(URL_ESTADO).flush({ title: 'Fallo' }, { status: 500, statusText: 'Error' });
    fixture.detectChanges();

    const reintentar = boton('Reintentar');
    reintentar.focus();
    reintentar.click();
    http.expectOne(URL_ESTADO).flush(null, { status: 403, statusText: 'Forbidden' });
    fixture.detectChanges();

    expect(estadoVisible()).toContain('Solo desde el PC');
    expect(document.activeElement).toBe(titulo());
  });

  it('en la demo no pregunta nada', () => {
    pintar(null, { modo: 'Demo' });

    expect(estadoVisible()).toContain(
      'En la demo no se conecta ningún correo ni se envía nada a las empresas.',
    );
    expect(botones()).toEqual([]);
    http.expectNone(URL_ESTADO);
  });
});
