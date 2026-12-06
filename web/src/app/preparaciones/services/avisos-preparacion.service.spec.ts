import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { firstValueFrom, Observable, of, Subject, throwError } from 'rxjs';
import {
  CandidaturaDetalle,
  CandidaturaResumen,
} from '../../candidaturas/interfaces/candidatura.interface';
import { CandidaturasService } from '../../candidaturas/services/candidaturas.service';
import { crearDetalle } from '../../candidaturas/utils/candidatura-de-prueba';
import { SistemaService } from '../../core/services/sistema.service';
import { AvisoSueltoPedido, AvisosService } from '../../shared/services/avisos.service';
import { FinRevision, Preparacion } from '../interfaces/preparacion.interface';
import { crearPreparacion } from '../utils/preparacion-de-prueba';
import { AvisosPreparacionService } from './avisos-preparacion.service';
import { PreparacionesService } from './preparaciones.service';

@Component({ template: '' })
class Pagina {}

describe('AvisosPreparacionService', () => {
  let terminada: Subject<Preparacion>;
  let avisos: { suelto: ReturnType<typeof vi.fn>; descartar: ReturnType<typeof vi.fn> };
  let refrescar: ReturnType<typeof vi.fn>;
  let retomarActivas: ReturnType<typeof vi.fn<() => Observable<void>>>;
  /** La empresa que sabe PreparacionesService de las preparaciones retomadas al arrancar */
  let empresaRetomada: string | null;
  let cargarInfoSiFalta: ReturnType<typeof vi.fn>;
  const disponibles = signal(false);
  /** Lo que devuelve `ultimaDe`: por defecto, la que acaba de terminar */
  let ultima: Preparacion | null | undefined;
  const detalle = signal<CandidaturaDetalle | null>(null);
  const candidaturas = signal<CandidaturaResumen[]>([]);
  /** Las que acaban una «Volver a revisar», con cómo ha acabado */
  const finesDeRevision = new Map<Preparacion, FinRevision>();

  beforeEach(() => {
    finesDeRevision.clear();
    terminada = new Subject();
    avisos = { suelto: vi.fn(), descartar: vi.fn() };
    refrescar = vi.fn();
    retomarActivas = vi.fn(() => of(undefined));
    empresaRetomada = null;
    cargarInfoSiFalta = vi.fn();
    disponibles.set(false);
    ultima = undefined;
    detalle.set(null);
    candidaturas.set([]);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: '**', component: Pagina }]),
        {
          provide: PreparacionesService,
          useValue: {
            terminada$: terminada,
            disponibles,
            retomarActivas,
            ultimaDe: () => ultima,
            empresaDe: () => empresaRetomada,
            finDeRevision: (p: Preparacion) => finesDeRevision.get(p) ?? null,
          },
        },
        { provide: SistemaService, useValue: { cargarInfoSiFalta } },
        { provide: AvisosService, useValue: avisos },
        {
          provide: CandidaturasService,
          useValue: { detalle, candidaturas, refrescar },
        },
      ],
    });
    TestBed.inject(AvisosPreparacionService);
  });

  async function ir(url: string): Promise<void> {
    await TestBed.inject(Router).navigateByUrl(url);
  }

  /** Como la de verdad, `ultimaDe` ya la tiene cuando sale por terminada$ */
  function terminar(cambios: Partial<Preparacion>): Preparacion {
    const p = crearPreparacion({
      candidaturaId: 12,
      activa: false,
      ...cambios,
    });
    ultima = p;
    terminada.next(p);
    return p;
  }

  const pedido = (llamada = 0) => avisos.suelto.mock.calls[llamada][0] as AvisoSueltoPedido;

  it.each([
    [
      'noSalio',
      'No salió la nueva revisión del CV y la carta para Acme: Claude ha tardado demasiado.',
    ],
    ['lista', 'Revisados otra vez: el CV y la carta para Acme están sin fallos.'],
    ['conFallos', 'La nueva revisión ha encontrado fallos en el CV y la carta para Acme.'],
  ] as const)(
    'al acabar una «Volver a revisar» (%s) lo dice así, en tono neutro',
    async (fin, texto) => {
      await ir('/tablero');
      detalle.set(crearDetalle({ id: 12, empresa: 'Acme' }));
      const p = crearPreparacion({
        candidaturaId: 12,
        estado: fin === 'conFallos' ? 'ConFallos' : 'Lista',
        avisoRevision: fin === 'noSalio' ? 'Claude ha tardado demasiado' : null,
      });
      finesDeRevision.set(p, fin);
      ultima = p;

      terminada.next(p);

      expect(pedido().mensaje).toBe(texto);
      expect(pedido().tono).toBe('neutro');
    },
  );

  it('una «Volver a revisar» cancelada no avisa: la ha cancelado quien lo usa', async () => {
    await ir('/tablero');
    const p = crearPreparacion({ candidaturaId: 12, estado: 'Lista', revisionCancelada: true });
    finesDeRevision.set(p, 'cancelada');
    ultima = p;

    terminada.next(p);

    expect(avisos.suelto).not.toHaveBeenCalled();
  });

  it('fuera de su ficha, una Lista avisa con la empresa, en tono neutro, y «Ver ficha» lleva a ella', async () => {
    await ir('/tablero');
    detalle.set(crearDetalle({ id: 12, empresa: 'Acme' }));

    terminar({ estado: 'Lista' });

    expect(avisos.suelto).toHaveBeenCalledExactlyOnceWith({
      clave: 'preparacion:12',
      mensaje: 'El CV y la carta para Acme están listos y revisados sin fallos.',
      accion: { texto: 'Ver ficha', alPulsar: expect.any(Function) },
      tono: 'neutro',
      vigente: expect.any(Function),
    });
    pedido().accion.alPulsar();
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/candidaturas/12'));
  });

  it('con fallos en tono neutro y con error como error, con la empresa del tablero', async () => {
    await ir('/inicio');
    candidaturas.set([{ ...crearDetalle({ id: 12, empresa: 'Globex' }) }]);

    terminar({ estado: 'ConFallos', conCarta: false });
    terminar({ estado: 'Error' });

    expect(
      avisos.suelto.mock.calls.map((_, i) => [
        pedido(i).mensaje,
        pedido(i).accion.texto,
        pedido(i).tono,
      ]),
    ).toEqual([
      ['La preparación del CV para Globex se ha quedado con fallos.', 'Ver ficha', 'neutro'],
      ['No ha salido la preparación del CV y la carta para Globex.', 'Ver ficha', 'error'],
    ]);
  });

  it('sin la empresa cargada, el aviso no la nombra', async () => {
    await ir('/tablero');

    terminar({ estado: 'Lista', conCarta: false });

    expect(pedido().mensaje).toBe('El CV está listo y revisado.');
  });

  it('en la ficha de esa candidatura no avisa (ya avisa la ficha); en la de otra, sí', async () => {
    await ir('/candidaturas/12');
    terminar({ estado: 'Lista' });
    await ir('/candidaturas/012');
    terminar({ estado: 'Lista' });
    expect(avisos.suelto).not.toHaveBeenCalled();

    await ir('/candidaturas/120');
    terminar({ estado: 'Lista' });
    expect(avisos.suelto).toHaveBeenCalledTimes(1);
  });

  it('una Lista refresca la lista del tablero, también estando en su ficha; las demás no', async () => {
    await ir('/candidaturas/12');

    terminar({ estado: 'Lista' });
    expect(refrescar).toHaveBeenCalledTimes(1);

    terminar({ estado: 'ConFallos' });
    terminar({ estado: 'Error' });
    expect(refrescar).toHaveBeenCalledTimes(1);
  });

  it('una cancelada no avisa', async () => {
    await ir('/tablero');

    terminar({ estado: 'Cancelada' });

    expect(avisos.suelto).not.toHaveBeenCalled();
    expect(refrescar).not.toHaveBeenCalled();
  });

  it('si solo falta copiar los documentos aprobados, el aviso va en tono neutro', async () => {
    await ir('/tablero');

    terminar({ estado: 'Error', estadoAlFallar: 'Lista' });

    expect(pedido().tono).toBe('neutro');
    expect(pedido().mensaje).toContain('falta dejarlos en la carpeta de la semana');
  });

  it('si al tocarle el turno ya se está en su ficha, deja de valer', async () => {
    await ir('/tablero');
    terminar({ estado: 'Lista' });
    expect(pedido().vigente()).toBe(true);

    await ir('/candidaturas/12');

    expect(pedido().vigente()).toBe(false);
  });

  it('si al tocarle el turno ya no es la última terminada (se reintentó, hay otra), deja de valer', async () => {
    await ir('/tablero');
    const p = terminar({ estado: 'ConFallos' });

    ultima = {
      ...p,
      estado: 'Redactando',
      activa: true,
      fechaEstado: '2026-12-04T10:00:00Z',
    };
    expect(pedido().vigente()).toBe(false);

    ultima = crearPreparacion({
      id: p.id + 1,
      candidaturaId: 12,
      estado: 'Lista',
    });
    expect(pedido().vigente()).toBe(false);
  });

  it('al arrancar pregunta si hay agentes y, en cuanto los hay, retoma las activas una sola vez', () => {
    expect(cargarInfoSiFalta).toHaveBeenCalledTimes(1);
    TestBed.tick();
    expect(retomarActivas).not.toHaveBeenCalled();

    disponibles.set(true);
    TestBed.tick();
    disponibles.set(false);
    TestBed.tick();
    disponibles.set(true);
    TestBed.tick();

    expect(retomarActivas).toHaveBeenCalledTimes(1);
  });

  it('si no se pudieron retomar, se vuelve a probar al cambiar de pantalla, y ya no más', async () => {
    retomarActivas.mockReturnValueOnce(throwError(() => new Error('Sin conexión')));
    disponibles.set(true);
    TestBed.tick();
    expect(retomarActivas).toHaveBeenCalledTimes(1);

    await ir('/tablero');
    expect(retomarActivas).toHaveBeenCalledTimes(2);

    await ir('/inicio');
    expect(retomarActivas).toHaveBeenCalledTimes(2);
  });

  it('nombra la empresa aunque el tablero no esté cargado: de una ficha ya cerrada o de las retomadas', async () => {
    await ir('/candidaturas/12');
    detalle.set(crearDetalle({ id: 12, empresa: 'Acme' }));
    TestBed.tick();
    await ir('/candidaturas/13');
    detalle.set(crearDetalle({ id: 13, empresa: 'Globex' }));
    TestBed.tick();
    terminar({ estado: 'Lista', conCarta: false });
    expect(pedido().mensaje).toBe('El CV para Acme está listo y revisado sin fallos.');

    empresaRetomada = 'Initech';
    terminar({ candidaturaId: 14, estado: 'Lista', conCarta: false });
    expect(pedido(1).mensaje).toBe('El CV para Initech está listo y revisado sin fallos.');
  });

  it('al entrar en la ficha de una, quita su aviso; si se visita y se vuelve, el que esperaba ya no vale', async () => {
    await ir('/tablero');
    terminar({ estado: 'Lista' });

    await ir('/candidaturas/12');
    expect(avisos.descartar).toHaveBeenCalledWith('preparacion:12');
    await ir('/tablero');
    expect(pedido().vigente()).toBe(false);

    // Uno nuevo de esa candidatura vuelve a contar
    terminar({ estado: 'ConFallos' });
    expect(pedido(1).vigente()).toBe(true);
  });
});

describe('AvisosPreparacionService con los avisos de verdad', () => {
  let terminada: Subject<Preparacion>;
  let ultima: Preparacion | null = null;

  beforeEach(() => {
    terminada = new Subject();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: '**', component: Pagina }]),
        { provide: MatDialog, useValue: { openDialogs: [] } },
        {
          provide: PreparacionesService,
          useValue: {
            terminada$: terminada,
            disponibles: signal(false),
            retomarActivas: () => of(undefined),
            ultimaDe: () => ultima,
            empresaDe: () => null,
            finDeRevision: () => null,
          },
        },
        { provide: SistemaService, useValue: { cargarInfoSiFalta: vi.fn() } },
        {
          provide: CandidaturasService,
          useValue: { detalle: signal(null), candidaturas: signal([]), refrescar: vi.fn() },
        },
      ],
    });
    TestBed.inject(AvisosPreparacionService);
  });

  afterEach(() => TestBed.inject(MatSnackBar).dismiss());

  it('un aviso que esperaba no sale si entre medias se ha visitado su ficha', async () => {
    const avisos = TestBed.inject(AvisosService);
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/tablero');
    avisos.exito('Nota añadida.', { texto: 'Ver', alPulsar: vi.fn() });
    const visible = avisos.abierto!;
    ultima = crearPreparacion({ candidaturaId: 12, estado: 'Lista', activa: false });
    terminada.next(ultima);

    await router.navigateByUrl('/candidaturas/12');
    await router.navigateByUrl('/tablero');
    visible.dismiss();
    await firstValueFrom(visible.afterDismissed());

    expect(avisos.abierto).toBeNull();
  });

  it('si su aviso está a la vista y se entra en su ficha, se cierra', async () => {
    const avisos = TestBed.inject(AvisosService);
    const router = TestBed.inject(Router);
    await router.navigateByUrl('/tablero');
    ultima = crearPreparacion({ candidaturaId: 12, estado: 'Lista', activa: false });
    terminada.next(ultima);
    const visible = avisos.abierto!;
    expect(visible).not.toBeNull();

    await router.navigateByUrl('/candidaturas/12');
    await firstValueFrom(visible.afterDismissed());

    expect(avisos.abierto).toBeNull();
  });
});
