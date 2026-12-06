import { DestroyRef, effect, inject, Injectable, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';
import { CandidaturasService } from '../../candidaturas/services/candidaturas.service';
import { SistemaService } from '../../core/services/sistema.service';
import { AvisosService } from '../../shared/services/avisos.service';
import { Preparacion } from '../interfaces/preparacion.interface';
import {
  soloFaltaCopiar,
  textoAvisoTerminada,
  textoFinRevision,
} from '../utils/textos-preparacion';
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
  private readonly destroyRef = inject(DestroyRef);
  /** Las empresas de las fichas abiertas: al terminar, quizá ya se está en otra ficha */
  private readonly empresas = new Map<number, string>();
  /** Fichas visitadas desde que se encoló su aviso: lo que contaba ya se ha visto allí */
  private readonly visitadas = new Set<number>();
  private retomadas = false;
  private retomando = false;

  constructor() {
    inject(SistemaService).cargarInfoSiFalta();
    effect(() => {
      if (this.preparaciones.disponibles()) {
        untracked(() => this.retomar());
      }
    });
    effect(() => {
      const detalle = this.candidaturas.detalle();
      if (detalle) {
        this.empresas.set(detalle.id, detalle.empresa);
      }
    });

    this.router.events
      .pipe(
        filter((evento) => evento instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe(() => {
        const id = this.fichaAbierta();
        if (id !== null) {
          this.visitadas.add(id);
          this.avisos.descartar(clave(id));
        }
        // Si al arrancar no se pudo, se vuelve a probar al cambiar de pantalla
        this.retomar();
      });

    this.preparaciones.terminada$.pipe(takeUntilDestroyed()).subscribe((p) => {
      // Lista pasa la candidatura a Preparada: el tablero, si se ha cargado, tiene que verlo
      if (p.estado === 'Lista') {
        this.candidaturas.refrescar();
      }
      // Cancelada (o su revisión otra vez) es que alguien la ha cancelado: no hay nada que contar
      const cancelada =
        p.estado === 'Cancelada' || this.preparaciones.finDeRevision(p) === 'cancelada';
      if (!cancelada && this.fichaAbierta() !== p.candidaturaId) {
        this.avisar(p);
      }
    });
  }

  private retomar(): void {
    if (this.retomadas || this.retomando || !this.preparaciones.disponibles()) {
      return;
    }
    this.retomando = true;
    this.preparaciones
      .retomarActivas()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        complete: () => {
          this.retomando = false;
          this.retomadas = true;
        },
        error: () => (this.retomando = false),
      });
  }

  private avisar(p: Preparacion): void {
    const id = p.candidaturaId;
    this.visitadas.delete(id);
    const finRevision = this.preparaciones.finDeRevision(p);
    this.avisos.suelto({
      clave: clave(id),
      mensaje: finRevision
        ? textoFinRevision(p, finRevision, this.empresaDe(id))
        : textoAvisoTerminada(p, this.empresaDe(id)),
      accion: {
        texto: 'Ver ficha',
        alPulsar: () => void this.router.navigate(['/candidaturas', id]),
      },
      // Con fallos o con solo la copia pendiente no ha fallado nada: tono neutro, como en la ficha
      tono: p.estado === 'Error' && !soloFaltaCopiar(p) ? 'error' : 'neutro',
      // Si espera turno, al salir ya puede haberse visto en su ficha o haber vuelto a trabajar
      vigente: () =>
        this.fichaAbierta() !== id && !this.visitadas.has(id) && this.sigueSiendoLaUltima(p),
    });
  }

  private sigueSiendoLaUltima(p: Preparacion): boolean {
    const ultima = this.preparaciones.ultimaDe(p.candidaturaId);
    return ultima?.id === p.id && ultima.fechaEstado === p.fechaEstado;
  }

  /** El id de la ficha a la vista («/candidaturas/012» es la 12); null fuera de una ficha */
  private fichaAbierta(): number | null {
    const segmentos =
      this.router.parseUrl(this.router.url).root.children['primary']?.segments ?? [];
    if (segmentos.length !== 2 || segmentos[0].path !== 'candidaturas') {
      return null;
    }
    const id = Number(segmentos[1].path);
    return Number.isInteger(id) ? id : null;
  }

  /** De una ficha abierta, del tablero o de las retomadas al arrancar; null si no se sabe */
  private empresaDe(candidaturaId: number): string | null {
    const detalle = this.candidaturas.detalle();
    return (
      (detalle?.id === candidaturaId ? detalle.empresa : undefined) ??
      this.empresas.get(candidaturaId) ??
      this.candidaturas.candidaturas().find((c) => c.id === candidaturaId)?.empresa ??
      this.preparaciones.empresaDe(candidaturaId)
    );
  }
}

const clave = (candidaturaId: number) => `preparacion:${candidaturaId}`;
