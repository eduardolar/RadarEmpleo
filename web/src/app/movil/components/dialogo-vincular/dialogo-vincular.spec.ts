import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { DispositivoMovil } from '../../interfaces/movil.interface';
import { DispositivosMovilService } from '../../services/dispositivos-movil.service';
import { DatosVincular, DialogoVincular, INTERVALO_COMPROBAR_MS } from './dialogo-vincular';

// Las 11:00 en Madrid
const AHORA = new Date('2026-12-06T10:00:00Z');
const VINCULO = {
  url: 'https://radar-pc.tail0000.ts.net/vincular#c=codigo-de-prueba',
  caduca: '2026-12-06T10:10:00Z',
};
const VIEJO: DispositivoMovil = {
  id: 1,
  nombre: 'Móvil viejo',
  fechaAlta: '2026-11-01T10:00:00Z',
  ultimoUso: null,
};

describe('DialogoVincular', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<DialogoVincular>;

  function crear(datos: DatosVincular = {}): void {
    vi.useFakeTimers();
    vi.setSystemTime(AHORA);
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: MAT_DIALOG_DATA, useValue: datos },
        { provide: MatDialogRef, useValue: { close: vi.fn() } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    // La lista que ya había cargado Ajustes
    const servicio = TestBed.inject(DispositivosMovilService);
    servicio.cargar();
    http
      .expectOne('/api/movil/configuracion')
      .flush({ direccionRemota: 'radar-pc.tail0000.ts.net' });
    http.expectOne('/api/movil/dispositivos').flush([VIEJO]);
    fixture = TestBed.createComponent(DialogoVincular);
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
  }

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
    document.body.replaceChildren();
  });

  const elemento = (): HTMLElement => fixture.nativeElement as HTMLElement;
  const texto = (): string => elemento().textContent!.replace(/\s+/g, ' ');
  const anuncio = (): string => elemento().querySelector('[role="status"]')!.textContent!.trim();
  const botones = (): string[] =>
    [...elemento().querySelectorAll('button')].map((b) => b.textContent!.trim());
  const qr = (): SVGElement | null => elemento().querySelector('svg[role="img"]');

  function escribirYCrear(nombre: string): void {
    const campo = elemento().querySelector('input')!;
    campo.value = nombre;
    campo.dispatchEvent(new Event('input'));
    elemento().querySelector<HTMLButtonElement>('button[type="submit"]')!.click();
    fixture.detectChanges();
  }

  function responderVinculo(): void {
    http.expectOne('/api/movil/vinculos').flush(VINCULO);
    fixture.detectChanges();
  }

  it('sin nombre no pide nada y lo dice en el campo', () => {
    crear();
    escribirYCrear('   ');

    expect(texto()).toContain('Ponle un nombre al móvil.');
    http.expectNone('/api/movil/vinculos');
  });

  it('pinta el QR con su texto alternativo, la caducidad y la cuenta atrás, y el foco va al QR', () => {
    crear();
    escribirYCrear(' Móvil de Ana ');
    expect(botones()).toContain('Creando el QR…');
    expect(anuncio()).toBe('Creando el QR…');
    const peticion = http.expectOne('/api/movil/vinculos');
    expect(peticion.request.body).toEqual({ nombre: 'Móvil de Ana' });
    peticion.flush(VINCULO);
    fixture.detectChanges();

    expect(qr()!.getAttribute('aria-label')).toBe('Código QR para vincular el móvil');
    expect(qr()!.querySelector('path')!.getAttribute('d')).toMatch(/^M4 4h1v1h-1z/);
    expect(document.activeElement).toBe(qr());
    expect(texto()).toContain('Caduca a las 11:10 (quedan 10 min)');
    expect(anuncio()).toBe('QR listo. Caduca a las 11:10.');
    expect(botones()).toEqual(['Cerrar']);

    // La cuenta atrás se ve, pero no se anuncia cada segundo
    vi.advanceTimersByTime(1000);
    fixture.detectChanges();
    expect(texto()).toContain('(quedan 9 min 59 s)');
    expect(anuncio()).toBe('QR listo. Caduca a las 11:10.');
  });

  it('en cuanto aparece el móvil nuevo en la lista, lo dice y deja de mirar', () => {
    crear();
    escribirYCrear('Móvil de Ana');
    responderVinculo();

    vi.advanceTimersByTime(INTERVALO_COMPROBAR_MS);
    http.expectOne('/api/movil/dispositivos').flush([VIEJO]);
    fixture.detectChanges();
    expect(qr()).not.toBeNull();

    vi.advanceTimersByTime(INTERVALO_COMPROBAR_MS);
    http
      .expectOne('/api/movil/dispositivos')
      .flush([{ ...VIEJO, id: 2, nombre: 'Móvil de Ana' }, VIEJO]);
    fixture.detectChanges();

    expect(qr()).toBeNull();
    expect(texto()).toContain('«Móvil de Ana» ya está vinculado.');
    expect(anuncio()).toBe('«Móvil de Ana» ya está vinculado.');
    expect(document.activeElement!.textContent!.trim()).toBe('Hecho');
    vi.advanceTimersByTime(INTERVALO_COMPROBAR_MS * 3);
    http.expectNone('/api/movil/dispositivos');
  });

  it('avisa una vez en el último minuto y, al caducar, quita el QR y ofrece otro', () => {
    crear();
    escribirYCrear('Móvil de Ana');
    responderVinculo();

    // Las comprobaciones de la lista no traen nada nuevo
    const responderLista = (): void =>
      http.match('/api/movil/dispositivos').forEach((p) => p.flush([VIEJO]));
    for (let segundos = 0; segundos < 9 * 60; segundos += 3) {
      vi.advanceTimersByTime(3000);
      responderLista();
    }
    fixture.detectChanges();
    expect(anuncio()).toBe('Queda menos de un minuto para que caduque el QR.');

    vi.advanceTimersByTime(60_000);
    responderLista();
    fixture.detectChanges();

    expect(qr()).toBeNull();
    expect(texto()).toContain('El QR ha caducado.');
    expect(anuncio()).toBe('El QR ha caducado.');
    expect(document.activeElement!.textContent!.trim()).toBe('Crear otro QR');
    vi.advanceTimersByTime(INTERVALO_COMPROBAR_MS * 2);
    http.expectNone('/api/movil/dispositivos');

    (document.activeElement as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(http.expectOne('/api/movil/vinculos').request.body).toEqual({ nombre: 'Móvil de Ana' });
  });

  it('«Cambiar el código» crea el QR al abrir, con el mismo nombre', () => {
    crear({ nombre: 'Móvil viejo' });

    expect(http.expectOne('/api/movil/vinculos').request.body).toEqual({ nombre: 'Móvil viejo' });
    expect(elemento().querySelector('h2')!.textContent!.trim()).toBe('Cambiar el código');
  });

  it('un error de la API se enseña y deja volver a probar; el del nombre va en el campo', () => {
    crear();
    escribirYCrear('Móvil de Ana');
    http
      .expectOne('/api/movil/vinculos')
      .flush(
        { status: 409, detail: 'Falta la dirección del PC en Tailscale.' },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();
    expect(elemento().querySelector('[role="alert"]')!.textContent).toContain(
      'Falta la dirección del PC en Tailscale.',
    );
    expect(botones()).toContain('Crear el QR');

    escribirYCrear('Móvil de Ana');
    http
      .expectOne('/api/movil/vinculos')
      .flush(
        { status: 400, errors: { nombre: ['El nombre no puede tener más de 60 caracteres.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    fixture.detectChanges();
    expect(texto()).toContain('El nombre no puede tener más de 60 caracteres.');
    expect(elemento().querySelector('[role="alert"]')).toBeNull();
  });
});
