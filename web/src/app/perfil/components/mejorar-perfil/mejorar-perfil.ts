import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  DOCUMENT,
  ElementRef,
  inject,
  Injector,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { catchError, finalize, throwError } from 'rxjs';
import { EstadoEjecucion } from '../../../agentes/components/estado-ejecucion/estado-ejecucion';
import { EjecucionAgente } from '../../../agentes/interfaces/ejecucion.interface';
import { AgentesService, esTerminal } from '../../../agentes/services/agentes.service';
import { AVISO_GASTO } from '../../../agentes/utils/textos-ejecucion';
import { retomarConAgentes } from '../../../agentes/utils/retomar-con-agentes';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { CODIGOS_PROPUESTAS, PropuestasPerfil } from '../../interfaces/propuestas-perfil.interface';
import { PropuestasPerfilService } from '../../services/propuestas-perfil.service';
import {
  PropuestasGuardadas,
  RevisionPropuestas,
} from '../revision-propuestas/revision-propuestas';

/**
 * «Mejorar el perfil con Claude» dentro de la página del perfil (solo donde se puede editar): pedir
 * propuestas, seguir la tarea mientras se sigue usando la página y, al terminar, revisarlas por
 * sección y guardar las marcadas. Al entrar retoma la que siga en marcha o la última tanda pendiente.
 * Pedir y seguir la tarea necesitan los agentes; revisar y guardar una tanda, no
 */
@Component({
  imports: [EstadoEjecucion, MatButtonModule, RevisionPropuestas],
  selector: 'app-mejorar-perfil',
  templateUrl: './mejorar-perfil.html',
  host: { class: 'block' },
})
export class MejorarPerfil {
  private readonly agentes = inject(AgentesService);
  private readonly servicio = inject(PropuestasPerfilService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly documento = inject(DOCUMENT);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly tarjeta = viewChild(EstadoEjecucion);

  /** La sección que se está editando arriba: mientras, no se guardan propuestas (pisarían lo escrito) */
  readonly seccionEnEdicion = input<string | null>(null);
  /** Tras guardar, los títulos de las secciones cambiadas, para abrirlas */
  readonly guardadas = output<string[]>();

  protected readonly avisoGasto = AVISO_GASTO;
  protected readonly puedeLanzar = this.agentes.puedeLanzar;
  protected readonly tanda = this.servicio.propuestas;
  protected readonly cargando = this.servicio.cargando;
  protected readonly errorLeer = this.servicio.error;

  /** La que se enseña: la pedida aquí o la que seguía en marcha al entrar */
  protected readonly ejecucion = signal<EjecucionAgente | null>(null);
  private readonly perdidaId = signal<number | null>(null);
  protected readonly lanzando = signal(false);
  protected readonly errorPedir = signal<string | null>(null);
  /** Hasta saber si hay una en marcha no se ofrece pedir otra */
  private readonly comprobando = signal(true);
  /** Lo que se anuncia (role="status") al terminar, tras guardar... */
  protected readonly anuncio = signal('');
  /** La última lectura de propuestas, para «Volver a intentarlo» */
  private ultimaLectura: () => void = () => this.servicio.cargarUltimas();

  private readonly actual = computed(() => {
    const e = this.ejecucion();
    return e && this.perdidaId() !== e.id ? (this.agentes.ejecuciones().get(e.id) ?? e) : null;
  });
  protected readonly enMarcha = computed(() => {
    const e = this.actual();
    return e !== null && !esTerminal(e);
  });

  /** Sin propuestas que decidir, y sin una tarea en marcha o que ofrezca «Reintentar» */
  protected readonly verBoton = computed(() => {
    const e = this.actual();
    const libre = e === null || (esTerminal(e) && !e.puedeReintentar);
    const tanda = this.tanda();
    return (
      this.puedeLanzar() &&
      !this.cargando() &&
      !this.comprobando() &&
      libre &&
      (tanda === null || !tanda.aplicables || tanda.propuestas.length === 0)
    );
  });
  protected readonly textoBoton = computed(() =>
    this.tanda() ? 'Pedir otras propuestas' : 'Mejorar el perfil con Claude',
  );

  /** Con agentes, o con una tanda o un error que enseñar aunque ya no se puedan lanzar */
  protected readonly visible = computed(
    () =>
      this.puedeLanzar() ||
      this.ejecucion() !== null ||
      this.tanda() !== null ||
      this.servicio.errorGuardar() !== null ||
      this.errorLeer() !== null,
  );

  constructor() {
    // Lo de otra visita (un error al guardar de ayer) no se queda; lo descartado sí, por si el aviso
    // con «Deshacer» sigue abierto
    this.servicio.olvidar(true);
    this.servicio.cargarUltimas();
    let retomado = false;
    retomarConAgentes(() => {
      if (!retomado) {
        retomado = true;
        this.retomar();
      }
    });
  }

  protected pedir(): void {
    if (this.lanzando()) {
      return;
    }
    this.lanzando.set(true);
    this.errorPedir.set(null);
    this.agentes
      .lanzarMejoraPerfil()
      .pipe(
        // «Ya hay una en marcha»: se sigue esa, con el id que da la API
        catchError((error: ErrorApi) =>
          error.codigo === CODIGOS_PROPUESTAS.enMarcha && error.ejecucionId !== undefined
            ? this.agentes
                .obtener(error.ejecucionId)
                .pipe(catchError(() => throwError(() => error)))
            : throwError(() => error),
        ),
        finalize(() => this.lanzando.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (e) => (e.estado === 'Ok' ? this.leerDe(e.id) : this.mostrar(e)),
        error: (error: ErrorApi) => this.errorPedir.set(error.mensaje),
      });
  }

  /** También para `reintentada`: la tarjeta pasa a la nueva */
  protected guardarEjecucion(e: EjecucionAgente): void {
    this.ejecucion.set(e);
  }

  protected alTerminar(e: EjecucionAgente): void {
    if (e.estado !== 'Ok') {
      this.ejecucion.set(e);
      return;
    }
    this.leerDe(e.id);
    this.enfocarSiSeCae('#mejorar-perfil-titulo');
  }

  protected alPerder(id: number): void {
    this.perdidaId.set(id);
  }

  protected volverALeer(): void {
    this.ultimaLectura();
  }

  protected alGuardar({ secciones, anuncio }: PropuestasGuardadas): void {
    this.anuncio.set(anuncio);
    this.guardadas.emit(secciones);
    this.enfocarSiSeCae('#mejorar-perfil-estado');
  }

  /** La lista desaparece: el foco pasa a pedir otras */
  protected alDescartar(): void {
    this.anuncio.set('');
    this.enfocarSiSeCae('#mejorar-perfil-boton');
  }

  private retomar(): void {
    this.agentes
      .ultimaDe('MejorarPerfil')
      .pipe(
        finalize(() => this.comprobando.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (e) => {
          // Mientras se preguntaba se ha podido pedir otra
          if (e && !esTerminal(e) && this.ejecucion() === null) {
            // Lo que había de antes queda viejo: al terminar llegan las nuevas
            this.servicio.olvidar();
            this.ejecucion.set(e);
          }
        },
        error: () => undefined,
      });
  }

  /** Las propuestas de una que ha terminado bien, anunciando lo que trae (si falla, solo la alerta) */
  private leerDe(id: number): void {
    this.ejecucion.set(null);
    this.anuncio.set('');
    this.ultimaLectura = () => this.leerDe(id);
    this.servicio.cargar(id, (tanda) => this.anunciarTanda(tanda));
  }

  private anunciarTanda(tanda: PropuestasPerfil): void {
    if (this.destroyRef.destroyed) {
      return;
    }
    const n = tanda.propuestas.length;
    this.anuncio.set(
      n === 0
        ? 'Claude ha terminado y no ha encontrado nada que mejorar.'
        : `Claude ha terminado: propone ${n === 1 ? '1 cambio' : `${n} cambios`}.`,
    );
  }

  private mostrar(e: EjecucionAgente): void {
    this.servicio.olvidar();
    this.perdidaId.set(null);
    this.ejecucion.set(e);
    this.anuncio.set('');
    // El botón desaparece: el foco pasa a la tarjeta y no cae en <body>
    afterNextRender(
      () => {
        if (!this.destroyRef.destroyed) {
          this.tarjeta()?.enfocar();
        }
      },
      { injector: this.injector },
    );
  }

  /**
   * Lo que tenía el foco desaparece (la tarjeta, la lista): tras pintar pasa a `selector` y no se queda
   * en <body>. Si mientras tanto está en otra parte de la página (escribiendo en una sección), no se toca
   */
  private enfocarSiSeCae(selector: string): void {
    if (this.destroyRef.destroyed) {
      return;
    }
    afterNextRender(
      () => {
        const activo = this.documento.activeElement;
        if (!this.destroyRef.destroyed && (activo === null || activo === this.documento.body)) {
          this.elemento.nativeElement
            .querySelector<HTMLElement>(selector)
            ?.focus({ preventScroll: true });
        }
      },
      { injector: this.injector },
    );
  }
}
