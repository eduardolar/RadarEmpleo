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
  let avisos: { exito: ReturnType<typeof vi.fn>; error: ReturnType<typeof vi.fn> };
  const detalle = signal<CandidaturaDetalle | null>(null);
  const candidaturas = signal<CandidaturaResumen[]>([]);

  beforeEach(() => {
    terminada = new Subject();
    avisos = { exito: vi.fn(), error: vi.fn() };
    detalle.set(null);
    candidaturas.set([]);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: '**', component: Pagina }]),
        { provide: PreparacionesService, useValue: { terminada$: terminada } },
        { provide: AvisosService, useValue: avisos },
        { provide: CandidaturasService, useValue: { detalle, candidaturas } },
      ],
    });
    TestBed.inject(AvisosPreparacionService);
  });

  async function ir(url: string): Promise<void> {
    await TestBed.inject(Router).navigateByUrl(url);
  }

  const preparacion = (cambios: Partial<Preparacion>) =>
    crearPreparacion({ candidaturaId: 12, ...cambios });

  it('fuera de su ficha, una Lista avisa con la empresa y «Ver ficha» lleva a ella', async () => {
    await ir('/tablero');
    detalle.set(crearDetalle({ id: 12, empresa: 'Acme' }));

    terminada.next(preparacion({ estado: 'Lista' }));

    expect(avisos.exito).toHaveBeenCalledExactlyOnceWith(
      'El CV y la carta para Acme están listos y revisados sin fallos.',
      { texto: 'Ver ficha', alPulsar: expect.any(Function) },
    );
    (avisos.exito.mock.calls[0][1] as AccionAviso).alPulsar();
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/candidaturas/12'));
  });

  it('con fallos o con error avisa como error, con la empresa de la lista del tablero', async () => {
    await ir('/inicio');
    candidaturas.set([{ ...crearDetalle({ id: 12, empresa: 'Globex' }) }]);

    terminada.next(preparacion({ estado: 'ConFallos', conCarta: false }));
    terminada.next(preparacion({ estado: 'Error' }));

    expect(avisos.error.mock.calls.map((c) => [c[0], (c[1] as AccionAviso).texto])).toEqual([
      ['La preparación del CV para Globex se ha quedado con fallos.', 'Ver ficha'],
      ['No ha salido la preparación del CV y la carta para Globex.', 'Ver ficha'],
    ]);
  });

  it('sin la empresa cargada, el aviso no la nombra', async () => {
    await ir('/tablero');

    terminada.next(preparacion({ estado: 'Lista', conCarta: false }));

    expect(avisos.exito.mock.calls[0][0]).toBe('El CV está listo y revisado.');
  });

  it('en la ficha de esa candidatura no avisa (ya avisa la ficha); en la de otra, sí', async () => {
    await ir('/candidaturas/12');
    terminada.next(preparacion({ estado: 'Lista' }));
    expect(avisos.exito).not.toHaveBeenCalled();

    await ir('/candidaturas/120');
    terminada.next(preparacion({ estado: 'Lista' }));
    expect(avisos.exito).toHaveBeenCalledTimes(1);
  });

  it('una cancelada no avisa', async () => {
    await ir('/tablero');

    terminada.next(preparacion({ estado: 'Cancelada' }));

    expect(avisos.exito).not.toHaveBeenCalled();
    expect(avisos.error).not.toHaveBeenCalled();
  });
});
