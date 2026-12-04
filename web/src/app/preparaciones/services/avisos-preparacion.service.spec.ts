import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { Subject } from 'rxjs';
import {
  CandidaturaDetalle,
  CandidaturaResumen,
} from '../../candidaturas/interfaces/candidatura.interface';
import { CandidaturasService } from '../../candidaturas/services/candidaturas.service';
import { crearDetalle } from '../../candidaturas/utils/candidatura-de-prueba';
import { AccionAviso, AvisosService } from '../../shared/services/avisos.service';
import { Preparacion } from '../interfaces/preparacion.interface';
import { crearPreparacion } from '../utils/preparacion-de-prueba';
import { AvisosPreparacionService } from './avisos-preparacion.service';
import { PreparacionesService } from './preparaciones.service';

@Component({ template: '' })
class Pagina {}

describe('AvisosPreparacionService', () => {
  let terminada: Subject<Preparacion>;
  let avisos: { suelto: ReturnType<typeof vi.fn> };
  let refrescar: ReturnType<typeof vi.fn>;
  const detalle = signal<CandidaturaDetalle | null>(null);
  const candidaturas = signal<CandidaturaResumen[]>([]);

  beforeEach(() => {
    terminada = new Subject();
    avisos = { suelto: vi.fn() };
    refrescar = vi.fn();
    detalle.set(null);
    candidaturas.set([]);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: '**', component: Pagina }]),
        { provide: PreparacionesService, useValue: { terminada$: terminada } },
        { provide: AvisosService, useValue: avisos },
        { provide: CandidaturasService, useValue: { detalle, candidaturas, refrescar } },
      ],
    });
    TestBed.inject(AvisosPreparacionService);
  });

  async function ir(url: string): Promise<void> {
    await TestBed.inject(Router).navigateByUrl(url);
  }

  const preparacion = (cambios: Partial<Preparacion>) =>
    crearPreparacion({ candidaturaId: 12, ...cambios });

  it('fuera de su ficha, una Lista avisa con la empresa, en tono neutro, y «Ver ficha» lleva a ella', async () => {
    await ir('/tablero');
    detalle.set(crearDetalle({ id: 12, empresa: 'Acme' }));

    terminada.next(preparacion({ estado: 'Lista' }));

    expect(avisos.suelto).toHaveBeenCalledExactlyOnceWith(
      'El CV y la carta para Acme están listos y revisados sin fallos.',
      { texto: 'Ver ficha', alPulsar: expect.any(Function) },
      'neutro',
    );
    (avisos.suelto.mock.calls[0][1] as AccionAviso).alPulsar();
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/candidaturas/12'));
  });

  it('con fallos en tono neutro y con error como error, con la empresa del tablero', async () => {
    await ir('/inicio');
    candidaturas.set([{ ...crearDetalle({ id: 12, empresa: 'Globex' }) }]);

    terminada.next(preparacion({ estado: 'ConFallos', conCarta: false }));
    terminada.next(preparacion({ estado: 'Error' }));

    expect(avisos.suelto.mock.calls.map((c) => [c[0], (c[1] as AccionAviso).texto, c[2]])).toEqual([
      ['La preparación del CV para Globex se ha quedado con fallos.', 'Ver ficha', 'neutro'],
      ['No ha salido la preparación del CV y la carta para Globex.', 'Ver ficha', 'error'],
    ]);
  });

  it('sin la empresa cargada, el aviso no la nombra', async () => {
    await ir('/tablero');

    terminada.next(preparacion({ estado: 'Lista', conCarta: false }));

    expect(avisos.suelto.mock.calls[0][0]).toBe('El CV está listo y revisado.');
  });

  it('en la ficha de esa candidatura no avisa (ya avisa la ficha); en la de otra, sí', async () => {
    await ir('/candidaturas/12');
    terminada.next(preparacion({ estado: 'Lista' }));
    await ir('/candidaturas/012');
    terminada.next(preparacion({ estado: 'Lista' }));
    expect(avisos.suelto).not.toHaveBeenCalled();

    await ir('/candidaturas/120');
    terminada.next(preparacion({ estado: 'Lista' }));
    expect(avisos.suelto).toHaveBeenCalledTimes(1);
  });

  it('una Lista refresca la lista del tablero, también estando en su ficha; las demás no', async () => {
    await ir('/candidaturas/12');

    terminada.next(preparacion({ estado: 'Lista' }));
    expect(refrescar).toHaveBeenCalledTimes(1);

    terminada.next(preparacion({ estado: 'ConFallos' }));
    terminada.next(preparacion({ estado: 'Error' }));
    expect(refrescar).toHaveBeenCalledTimes(1);
  });

  it('una cancelada no avisa', async () => {
    await ir('/tablero');

    terminada.next(preparacion({ estado: 'Cancelada' }));

    expect(avisos.suelto).not.toHaveBeenCalled();
    expect(refrescar).not.toHaveBeenCalled();
  });
});
