import { inject, Injectable } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { filter } from 'rxjs';
import { CandidaturasService } from '../../candidaturas/services/candidaturas.service';
import { AccionAviso, AvisosService } from '../../shared/services/avisos.service';
import { Preparacion } from '../interfaces/preparacion.interface';
import { textoAvisoTerminada } from '../utils/textos-preparacion';
import { PreparacionesService } from './preparaciones.service';

/**
 * El aviso de una preparación que termina mientras se está en otra pantalla, con «Ver ficha». En la ficha
 * de esa candidatura avisa la propia ficha (con la empresa y moviendo el foco): aquí no se repite. Una
 * sola suscripción para toda la app: lo crea el layout al arrancar
 */
@Injectable({ providedIn: 'root' })
export class AvisosPreparacionService {
  private readonly router = inject(Router);
  private readonly avisos = inject(AvisosService);
  private readonly candidaturas = inject(CandidaturasService);

  constructor() {
    inject(PreparacionesService)
      .terminada$.pipe(
        // Cancelada es que alguien la ha cancelado: no hay nada que contar
        filter((p) => p.estado !== 'Cancelada' && !this.enSuFicha(p.candidaturaId)),
        takeUntilDestroyed(),
      )
      .subscribe((p) => this.avisar(p));
  }

  private avisar(p: Preparacion): void {
    const texto = textoAvisoTerminada(p, this.empresaDe(p.candidaturaId));
    const verFicha: AccionAviso = {
      texto: 'Ver ficha',
      alPulsar: () => void this.router.navigate(['/candidaturas', p.candidaturaId]),
    };
    if (p.estado === 'Lista') {
      this.avisos.exito(texto, verFicha);
    } else {
      this.avisos.error(texto, verFicha);
    }
  }

  private enSuFicha(candidaturaId: number): boolean {
    const segmentos =
      this.router.parseUrl(this.router.url).root.children['primary']?.segments ?? [];
    return (
      segmentos.length === 2 &&
      segmentos[0].path === 'candidaturas' &&
      segmentos[1].path === String(candidaturaId)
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
