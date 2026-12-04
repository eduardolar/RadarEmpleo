import { TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialog } from '@angular/material/dialog';
import { of, Subject } from 'rxjs';
import {
  confirmar,
  confirmarSalirSinGuardar,
  DatosConfirmacion,
  DialogoConfirmacion,
  intentosDeCerrar,
} from './dialogo-confirmacion';

describe('confirmar', () => {
  const DATOS = { titulo: 'Borrar nota', mensaje: 'No se puede deshacer.', confirmar: 'Borrar' };

  function abrir(respuesta: unknown): { open: ReturnType<typeof vi.fn>; emitido: unknown } {
    const open = vi.fn(() => ({ afterClosed: () => of(respuesta) }));
    let emitido: unknown;
    confirmar({ open } as unknown as MatDialog, DATOS).subscribe((r) => (emitido = r));
    return { open, emitido };
  }

  it('solo emite true si se pulsa el botón de confirmar', () => {
    expect(abrir(true).emitido).toBe(true);
    expect(abrir(false).emitido).toBe(false);
    expect(abrir(undefined).emitido).toBe(false);
  });

  it('el alertdialog apunta con aria-describedby al texto que se pinta', async () => {
    const config = abrir(true).open.mock.lastCall![1] as {
      role: string;
      ariaDescribedBy: string;
    };
    TestBed.configureTestingModule({
      imports: [DialogoConfirmacion],
      providers: [{ provide: MAT_DIALOG_DATA, useValue: DATOS }],
    });
    const fixture = TestBed.createComponent(DialogoConfirmacion);
    await fixture.whenStable();

    const descripcion = (fixture.nativeElement as HTMLElement).querySelector(
      `#${config.ariaDescribedBy}`,
    );

    expect(config.role).toBe('alertdialog');
    expect(descripcion?.textContent).toContain('No se puede deshacer.');
  });

  it('el botón que no hace nada dice «Cancelar» o lo que se pida', async () => {
    async function textoCancelar(datos: DatosConfirmacion): Promise<string | undefined> {
      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        imports: [DialogoConfirmacion],
        providers: [{ provide: MAT_DIALOG_DATA, useValue: datos }],
      });
      const fixture = TestBed.createComponent(DialogoConfirmacion);
      await fixture.whenStable();
      return (fixture.nativeElement as HTMLElement).querySelector('button')?.textContent?.trim();
    }

    expect(await textoCancelar(DATOS)).toBe('Cancelar');
    expect(await textoCancelar({ ...DATOS, cancelar: 'Seguir editando' })).toBe('Seguir editando');
  });
});

describe('confirmarSalirSinGuardar', () => {
  function datos(textos?: Parameters<typeof confirmarSalirSinGuardar>[1]): unknown {
    const open = vi.fn(() => ({ afterClosed: () => of(false) }));
    confirmarSalirSinGuardar({ open } as unknown as MatDialog, textos).subscribe();
    return (open.mock.lastCall as unknown[])[1] as { data: unknown };
  }

  it('pregunta lo mismo en todos los formularios y deja cambiar los textos', () => {
    expect(datos()).toEqual(
      expect.objectContaining({
        data: {
          titulo: '¿Salir sin guardar?',
          mensaje: 'Lo que has escrito en el formulario se perderá.',
          confirmar: 'Salir sin guardar',
        },
      }),
    );
    expect(datos({ mensaje: 'Se pierde «X».', cancelar: 'Seguir editando' })).toEqual(
      expect.objectContaining({
        data: {
          titulo: '¿Salir sin guardar?',
          mensaje: 'Se pierde «X».',
          confirmar: 'Salir sin guardar',
          cancelar: 'Seguir editando',
        },
      }),
    );
  });
});

describe('intentosDeCerrar', () => {
  let teclas: Subject<KeyboardEvent>;
  let clicFuera: Subject<MouseEvent>;
  let intentos: Event[];

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    teclas = new Subject();
    clicFuera = new Subject();
    intentos = [];
    intentosDeCerrar({
      keydownEvents: () => teclas,
      backdropClick: () => clicFuera,
    }).subscribe((evento) => intentos.push(evento));
  });

  afterEach(() => vi.useRealTimers());

  it('Esc cuenta desde el primer momento y no deja que el navegador lo use', () => {
    const esc = new KeyboardEvent('keydown', { key: 'Escape', cancelable: true });

    teclas.next(esc);

    expect(intentos).toEqual([esc]);
    expect(esc.defaultPrevented).toBe(true);
  });

  it('otras teclas y Esc con modificadores no cuentan', () => {
    teclas.next(new KeyboardEvent('keydown', { key: 'a' }));
    teclas.next(new KeyboardEvent('keydown', { key: 'Escape', shiftKey: true }));

    expect(intentos).toEqual([]);
  });

  it('el clic fuera no cuenta durante el margen del doble clic y luego sí', () => {
    vi.setSystemTime(Date.now() + 499);
    clicFuera.next(new MouseEvent('click'));
    expect(intentos).toHaveLength(0);

    vi.setSystemTime(Date.now() + 1);
    clicFuera.next(new MouseEvent('click'));
    expect(intentos).toHaveLength(1);
  });
});
