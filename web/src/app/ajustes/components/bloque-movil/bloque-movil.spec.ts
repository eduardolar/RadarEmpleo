import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MatDialog } from '@angular/material/dialog';
import { provideRouter, Router } from '@angular/router';
import { of } from 'rxjs';
import { SistemaInfo } from '../../../core/interfaces/sistema-info.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { crearSistemaInfo } from '../../../core/utils/sistema-de-prueba';
import { DialogoVincular } from '../../../movil/components/dialogo-vincular/dialogo-vincular';
import { DispositivoMovil } from '../../../movil/interfaces/movil.interface';
import { CLAVE_TOKEN_MOVIL } from '../../../movil/services/movil.service';
import { BloqueMovil } from './bloque-movil';

const DIRECCION = 'radar-pc.tail0000.ts.net';
const AHORA = new Date('2026-12-06T10:00:00Z');
const ANA: DispositivoMovil = {
  id: 1,
  nombre: 'Móvil de Ana',
  fechaAlta: '2026-11-01T10:00:00Z',
  ultimoUso: '2026-12-06T08:30:00Z',
};
const VIEJO: DispositivoMovil = {
  id: 2,
  nombre: 'Móvil viejo',
  fechaAlta: '2026-08-01T10:00:00Z',
  ultimoUso: '2026-09-01T10:00:00Z',
};

describe('BloqueMovil', () => {
  let http: HttpTestingController;
  let abrir: ReturnType<typeof vi.fn>;
  let fixture: ComponentFixture<BloqueMovil>;

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(AHORA);
    abrir = vi.fn(() => ({ afterClosed: () => of(true) }));
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: MatDialog, useValue: { open: abrir } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
    localStorage.clear();
    document.body.replaceChildren();
  });

  const elemento = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const texto = (): string => elemento().textContent!.replace(/\s+/g, ' ');
  const botones = (): string[] =>
    [...elemento().querySelectorAll('button')].map((b) => b.textContent!.trim());
  const boton = (nombre: string): HTMLButtonElement =>
    [...elemento().querySelectorAll('button')].find(
      (b) => (b.getAttribute('aria-label') ?? b.textContent!.trim()) === nombre,
    )!;

  function pintar(info: Partial<SistemaInfo> = {}): void {
    TestBed.inject(SistemaService).cargarInfo();
    http.expectOne('/api/sistema/info').flush(crearSistemaInfo(info));
    fixture = TestBed.createComponent(BloqueMovil);
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
  }

  function responder(lista: DispositivoMovil[], direccion: string | null = DIRECCION): void {
    http.expectOne('/api/movil/configuracion').flush({ direccionRemota: direccion });
    http.expectOne('/api/movil/dispositivos').flush(lista);
    fixture.detectChanges();
  }

  it('en el PC: cada móvil con su último uso, el aviso de los 60 días y sus botones', () => {
    pintar();
    expect(texto()).toContain('Comprobando los móviles…');
    responder([ANA, VIEJO]);

    expect(elemento().querySelector('h2')!.textContent!.trim()).toBe('Móvil');
    expect(texto()).toContain('Móvil de AnaÚltimo uso: 6 dic 2026, 09:30');
    expect(texto()).not.toContain('Lleva 66');
    expect(texto()).toContain(
      'Móvil viejoÚltimo uso: 1 sept 2026, 12:00 Lleva 96 días sin usarse. Si ya no lo usas, desvincúlalo.',
    );
    expect(boton('Desvincular Móvil viejo')).toBeTruthy();
    expect(boton('Cambiar el código de Móvil viejo')).toBeTruthy();
    expect(botones().at(-1)).toBe('Vincular un móvil');
    expect(texto()).toContain(`Por Tailscale: ${DIRECCION}`);
  });

  it('sin dirección en Tailscale: explica cómo ponerla y no deja vincular', () => {
    pintar();
    responder([], null);

    expect(texto()).toContain('Falta la dirección del PC en Tailscale.');
    expect(texto()).toContain(
      'Ponla en Movil:DireccionRemota de appsettings.Local.json (por ejemplo, radar-pc.tail0000.ts.net) y reinicia la app.',
    );
    expect(texto()).toContain('Ningún móvil vinculado.');
    expect(botones()).toEqual([]);
  });

  it('«Vincular un móvil» abre el diálogo y, al cerrarlo, vuelve a pedir la lista', () => {
    pintar();
    responder([]);

    boton('Vincular un móvil').click();

    expect(abrir).toHaveBeenCalledWith(
      DialogoVincular,
      expect.objectContaining({ data: {}, restoreFocus: true }),
    );
    responder([ANA]);
    expect(texto()).toContain('Móvil de Ana');
  });

  it('«Desvincular» pregunta, lo quita de la lista y deja el foco en el título', async () => {
    pintar();
    responder([ANA, VIEJO]);
    boton('Desvincular Móvil viejo').focus();

    boton('Desvincular Móvil viejo').click();
    expect(abrir.mock.calls[0][1].data.titulo).toBe('¿Desvincular «Móvil viejo»?');
    http.expectOne({ method: 'DELETE', url: '/api/movil/dispositivos/2' }).flush(null);
    fixture.detectChanges();
    await fixture.whenStable();

    expect(texto()).not.toContain('Móvil viejo');
    expect(document.activeElement).toBe(elemento().querySelector('h2'));
  });

  it('«Cambiar el código» desvincula y abre el diálogo con el mismo nombre', () => {
    pintar();
    responder([VIEJO]);

    boton('Cambiar el código de Móvil viejo').click();
    http.expectOne({ method: 'DELETE', url: '/api/movil/dispositivos/2' }).flush(null);

    expect(abrir).toHaveBeenLastCalledWith(
      DialogoVincular,
      expect.objectContaining({ data: { nombre: 'Móvil viejo' }, restoreFocus: false }),
    );
    responder([]);
    expect(document.activeElement).toBe(elemento().querySelector('h2'));
  });

  it('si no se puede desvincular, lo dice y el móvil sigue en la lista', () => {
    pintar();
    responder([ANA]);

    boton('Desvincular Móvil de Ana').click();
    http
      .expectOne('/api/movil/dispositivos/1')
      .flush({ status: 500 }, { status: 500, statusText: 'Error' });
    fixture.detectChanges();

    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain('código 500');
    expect(texto()).toContain('Móvil de Ana');
  });

  it('si falla la carga, «Reintentar» la vuelve a pedir y lleva el foco al título', async () => {
    pintar();
    http.expectOne('/api/movil/configuracion').error(new ProgressEvent('error'));
    http.expectOne('/api/movil/dispositivos');
    fixture.detectChanges();
    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'No se han podido cargar los móviles.',
    );

    boton('Reintentar').focus();
    boton('Reintentar').click();
    fixture.detectChanges();
    expect(botones()).toEqual(['Reintentando…']);
    responder([ANA]);
    await fixture.whenStable();

    expect(document.activeElement).toBe(elemento().querySelector('h2'));
  });

  it('en el móvil: «Desvincular este móvil» pregunta, avisa a la API, borra el código y lleva a /vincular', () => {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, 'codigo-de-prueba');
    const navegar = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    pintar({ desdeElPc: false });

    expect(elemento().querySelector('h2')!.textContent!.trim()).toBe('Este móvil');
    expect(botones()).toEqual(['Desvincular este móvil']);
    boton('Desvincular este móvil').click();
    expect(abrir.mock.calls[0][1].data.titulo).toBe('¿Desvincular este móvil?');
    http.expectOne({ method: 'DELETE', url: '/api/movil/yo' }).flush(null);

    expect(localStorage.getItem(CLAVE_TOKEN_MOVIL)).toBeNull();
    expect(navegar).toHaveBeenCalledWith('/vincular');
  });

  it('en la demo: apagado y sin preguntar nada a la API', () => {
    pintar({ modo: 'Demo', desdeElPc: false });

    expect(elemento().querySelector('h2')!.textContent!.trim()).toBe('Móvil');
    expect(texto()).toContain('ApagadoEn la demo no se vincula ningún móvil.');
    expect(botones()).toEqual([]);
  });
});
