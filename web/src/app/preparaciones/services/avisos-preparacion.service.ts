import { effect, inject, Injectable, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { CandidaturasService } from '../../candidaturas/services/candidaturas.service';
import { SistemaService } from '../../core/services/sistema.service';
import { AvisosService } from '../../shared/services/avisos.service';
import { Preparacion } from '../interfaces/preparacion.interface';
import { soloFaltaCopiar, textoAvisoTerminada } from '../utils/textos-preparacion';
import { PreparacionesService } from './preparaciones.service';

/**
 * El aviso de una preparación que termina mientras se está en otra pantalla, con «Ver ficha». En la ficha
 * de esa candidatura avisa la propia ficha (con la empresa y moviendo el foco): aquí no se repite. Una
 * sola suscripción para toda la app: lo crea el layout al arrancar, y entonces retoma las que estaban
 * trabajando (si no, solo avisarían las que se siguen desde su ficha)
 */
@Injectable({ providedIn: 'root' })
export class AvisosPreparacionService {
  private readonly router = inject(Router);
  private readonly avisos = inject(AvisosService);
  private readonly candidaturas = inject(CandidaturasService);
  private readonly preparaciones = inject(PreparacionesService);

  constructor() {
    inject(SistemaService).cargarInfoSiFalta();
    let retomadas = false;
    effect(() => {
      if (this.preparaciones.disponibles() && !retomadas) {
        retomadas = true;
        untracked(() => this.preparaciones.retomarActivas());
      }
    });

    this.preparaciones.terminada$.pipe(takeUntilDestroyed()).subscribe((p) => {
      // Lista pasa la candidatura a Preparada: el tablero, si se ha cargado, tiene que verlo
      if (p.estado === 'Lista') {
        this.candidaturas.refrescar();
      }
      // Cancelada es que alguien la ha cancelado: no hay nada que contar
      if (p.estado !== 'Cancelada' && !this.enSuFicha(p.candidaturaId)) {
        this.avisar(p);
      }
    });
  }

  private avisar(p: Preparacion): void {
    const id = p.candidaturaId;
    this.avisos.suelto({
      clave: `preparacion:${id}`,
      mensaje: textoAvisoTerminada(p, this.empresaDe(id)),
      accion: {
        texto: 'Ver ficha',
        alPulsar: () => void this.router.navigate(['/candidaturas', id]),
      },
      // Con fallos o con solo la copia pendiente no ha fallado nada: tono neutro, como en la ficha
      tono: p.estado === 'Error' && !soloFaltaCopiar(p) ? 'error' : 'neutro',
      // Si espera turno, al salir ya puede estar en su ficha o haber vuelto a trabajar
      vigente: () => !this.enSuFicha(id) && this.sigueSiendoLaUltima(p),
    });
  }

  private sigueSiendoLaUltima(p: Preparacion): boolean {
    const ultima = this.preparaciones.ultimaDe(p.candidaturaId);
    return ultima?.id === p.id && ultima.fechaEstado === p.fechaEstado;
  }

  private enSuFicha(candidaturaId: number): boolean {
    const segmentos =
      this.router.parseUrl(this.router.url).root.children['primary']?.segments ?? [];
    return (
      segmentos.length === 2 &&
      segmentos[0].path === 'candidaturas' &&
      Number(segmentos[1].path) === candidaturaId
    );
  }

  /** La de la última ficha abierta o la del tablero; null si no se ha cargado ninguna */
  private empresaDe(candidaturaId: number): string | null {
    const detalle = this.candidaturas.detalle();
    if (detalle?.id === candidaturaId) {
      return detalle.empresa;
    }
    return this.candidaturas.candidaturas().find((c) => c.id === candidaturaId)?.empresa ?? null;
  }
}
