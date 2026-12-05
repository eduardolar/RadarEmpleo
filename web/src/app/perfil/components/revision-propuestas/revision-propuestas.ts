import {
  afterNextRender,
  afterRenderEffect,
  Component,
  computed,
  DestroyRef,
  DOCUMENT,
  ElementRef,
  inject,
  Injector,
  input,
  output,
  untracked,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import { SeccionPlegable } from '../../../shared/components/seccion-plegable/seccion-plegable';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { AvisosService } from '../../../shared/services/avisos.service';
import { CODIGOS_PERFIL } from '../../interfaces/perfil.interface';
import { PropuestasPerfilService } from '../../services/propuestas-perfil.service';
import { agruparPorSeccion } from '../../utils/agrupar-propuestas';
import { TarjetaPropuesta } from '../propuesta-perfil/propuesta-perfil';

/** Lo que se ha guardado: para anunciarlo y abrir sus secciones */
export interface PropuestasGuardadas {
  secciones: string[];
  anuncio: string;
}

/**
 * La tanda de propuestas a la vista: por sección, con su casilla, y «Guardar» o «Descartar todas».
 * No necesita los agentes: una tanda pendiente se revisa y se guarda aunque ya no se pueda pedir otra.
 * Quien la usa anuncia lo guardado y lleva el foco tras descartar
 */
@Component({
  imports: [FechaMadridPipe, MatButtonModule, SeccionPlegable, TarjetaPropuesta],
  selector: 'app-revision-propuestas',
  templateUrl: './revision-propuestas.html',
  host: { class: 'flex w-full flex-col gap-3 empty:hidden' },
})
export class RevisionPropuestas {
  private readonly servicio = inject(PropuestasPerfilService);
  /** En la demo se leen, sin guardarlas ni descartarlas */
  protected readonly demo = inject(SistemaService).demo;
  private readonly avisos = inject(AvisosService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly documento = inject(DOCUMENT);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);

  /** La sección que se está editando arriba: mientras, no se guardan propuestas (pisarían lo escrito) */
  readonly seccionEnEdicion = input<string | null>(null);
  readonly guardadas = output<PropuestasGuardadas>();
  /** Tras «Descartar todas» (la lista desaparece) */
  readonly descartadas = output<void>();
  /** Al fallar el guardado: lo anunciado antes ya no viene a cuento */
  readonly fallo = output<void>();

  protected readonly tanda = this.servicio.propuestas;
  protected readonly guardando = this.servicio.guardando;
  protected readonly marcadas = this.servicio.marcadas;
  protected readonly enConflicto = this.servicio.enConflicto;
  /** Si solo hay una, no choca con otra: es ella la que no cabe */
  protected readonly textoConflicto = computed(() =>
    this.enConflicto().size > 1
      ? 'No se puede guardar junto con las otras que tienen este aviso.'
      : 'Esta no se puede guardar. Desmárcala para guardar el resto.',
  );
  protected readonly grupos = computed(() => agruparPorSeccion(this.tanda()?.propuestas ?? []));

  /** Si ya lo dice el motivo de la tanda, no se repite */
  protected readonly errorGuardar = computed(() => {
    const error = this.servicio.errorGuardar();
    return error !== null && error === this.tanda()?.motivoNoAplicables ? null : error;
  });

  /**
   * Tras un fallo al guardar, el foco va al mensaje cuando ya se ha pintado lo que queda: si la API
   * pide volver a leer, la lista cambia después (sin casillas) y el botón con el foco desaparece entonces
   */
  private focoPendiente = false;

  constructor() {
    afterRenderEffect(() => {
      const leyendo = this.servicio.cargando();
      this.tanda();
      this.errorGuardar();
      untracked(() => {
        if (this.focoPendiente && !leyendo) {
          this.focoPendiente = false;
          this.enfocarMensaje();
        }
      });
    });
  }

  protected marcar(id: number, marcada: boolean): void {
    this.servicio.marcar(id, marcada);
  }

  protected guardar(): void {
    const tanda = this.tanda();
    const marcadas = this.marcadas();
    if (!tanda || this.guardando() || marcadas.size === 0 || this.seccionEnEdicion() !== null) {
      return;
    }
    const secciones = [
      ...new Set(tanda.propuestas.filter((p) => marcadas.has(p.id)).map((p) => p.seccion)),
    ];
    // Sin cancelar al salir de la página: lo que ya se está guardando tiene que acabar
    this.servicio.guardar().subscribe({
      next: () => this.alGuardar(textoGuardadas(marcadas.size, secciones), secciones),
      error: (error: ErrorApi) => {
        if (error.codigo === CODIGOS_PERFIL.guardadoSinComprobar) {
          this.alGuardar('Se ha guardado en el perfil, pero no se ha podido comprobar.', secciones);
          return;
        }
        if (!this.destroyRef.destroyed) {
          this.fallo.emit();
          this.focoPendiente = true;
        }
      },
    });
  }

  protected descartar(): void {
    if (this.guardando()) {
      return;
    }
    this.servicio.descartar();
    this.avisos.exito('Propuestas descartadas.', {
      texto: 'Deshacer',
      alPulsar: () => {
        this.servicio.recuperarDescartadas();
        this.enfocarTrasPintar('#revision-propuestas-inicio');
      },
    });
    this.descartadas.emit();
  }

  private alGuardar(anuncio: string, secciones: string[]): void {
    if (!this.destroyRef.destroyed) {
      this.guardadas.emit({ secciones, anuncio });
    }
  }

  /**
   * La casilla de la primera tarjeta que choca (lee también el mensaje), con la tarjeta a la vista; si no, el error; si es el mismo
   * que el motivo de la tanda, el motivo; si no hay nada, el principio
   */
  private enfocarMensaje(): void {
    const bloque = this.elemento.nativeElement;
    const activo = this.documento.activeElement;
    if (activo !== null && activo !== this.documento.body && !bloque.contains(activo)) {
      return;
    }
    const enConflicto = bloque.querySelector<HTMLElement>('[data-en-conflicto]');
    if (enConflicto) {
      enConflicto
        .querySelector<HTMLElement>('input[type="checkbox"]')
        ?.focus({ preventScroll: true });
      // jsdom no implementa scrollIntoView
      enConflicto.scrollIntoView?.({ block: 'nearest' });
      return;
    }
    const destino =
      bloque.querySelector<HTMLElement>('#revision-propuestas-error') ??
      bloque.querySelector<HTMLElement>('#revision-propuestas-motivo') ??
      bloque.querySelector<HTMLElement>('#revision-propuestas-inicio');
    destino?.focus({ preventScroll: true });
  }

  private enfocarTrasPintar(selector: string): void {
    if (this.destroyRef.destroyed) {
      return;
    }
    afterNextRender(
      () => {
        if (!this.destroyRef.destroyed) {
          this.elemento.nativeElement
            .querySelector<HTMLElement>(selector)
            ?.focus({ preventScroll: true });
        }
      },
      { injector: this.injector },
    );
  }
}

/** «Guardado 1 cambio en «Experiencia».» o «Guardados 3 cambios en «Experiencia» y «Habilidades».» */
function textoGuardadas(total: number, secciones: string[]): string {
  const nombres = secciones.map((s) => `«${s}»`);
  const donde =
    nombres.length > 1 ? `${nombres.slice(0, -1).join(', ')} y ${nombres.at(-1)}` : nombres[0];
  return total === 1 ? `Guardado 1 cambio en ${donde}.` : `Guardados ${total} cambios en ${donde}.`;
}
