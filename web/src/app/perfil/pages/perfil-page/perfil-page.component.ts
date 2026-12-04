import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  linkedSignal,
  untracked,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Observable, tap } from 'rxjs';
import { CabeceraPagina } from '../../../shared/components/cabecera-pagina/cabecera-pagina';
import { confirmarSalirSinGuardar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { EnlaceVolver } from '../../../shared/components/enlace-volver/enlace-volver';
import { SeccionPlegable } from '../../../shared/components/seccion-plegable/seccion-plegable';
import { TextoMarkdown } from '../../../shared/components/texto-markdown/texto-markdown';
import { ConCambiosSinGuardar } from '../../../shared/guards/sin-cambios.guard';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { EditorSeccion } from '../../components/editor-seccion/editor-seccion';
import { Perfil } from '../../interfaces/perfil.interface';
import { PerfilService } from '../../services/perfil.service';

@Component({
  imports: [
    CabeceraPagina,
    EditorSeccion,
    EnlaceVolver,
    FechaMadridPipe,
    MatButtonModule,
    MatProgressBarModule,
    SeccionPlegable,
    TextoMarkdown,
  ],
  selector: 'app-perfil-page',
  templateUrl: './perfil-page.component.html',
  host: { '(window:beforeunload)': 'alCerrarPestana($event)' },
})
export default class PerfilPageComponent implements ConCambiosSinGuardar {
  private readonly perfilService = inject(PerfilService);
  private readonly dialog = inject(MatDialog);
  private readonly injector = inject(Injector);
  private readonly elemento = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly editor = viewChild(EditorSeccion);

  protected readonly perfil = this.perfilService.perfil;
  protected readonly cargando = this.perfilService.cargando;
  protected readonly error = this.perfilService.error;
  protected readonly aviso = this.perfilService.aviso;

  /** Se puede editar desde aquí (desde el PC) y el archivo se deja guardar */
  protected readonly sePuedeEditar = computed(() => {
    const perfil = this.perfil();
    return !!perfil?.editable && !perfil.noGuardable;
  });

  /**
   * La posición de la sección que se está editando (solo una a la vez). Al volver a leer el perfil,
   * si esa sección se ha movido, el editor se va con ella (lo escrito sigue en el borrador del
   * servicio); si ya no está, se queda donde estaba avisando de que no se puede guardar ahí
   */
  protected readonly enEdicion = linkedSignal<Perfil | null, number | null>({
    source: () => this.perfil(),
    computation: (perfil, previo) => {
      const indice = previo?.value ?? null;
      const titulo = untracked(() => this.perfilService.borrador()?.titulo);
      if (perfil === null || indice === null || titulo === undefined) {
        return indice;
      }
      if (perfil.secciones[indice]?.titulo === titulo) {
        return indice;
      }
      const movida = perfil.secciones.findIndex((s) => s.titulo === titulo);
      return movida >= 0 ? movida : indice;
    },
  });

  /** El editor cuando su sección ya no existe (el perfil tiene ahora menos secciones) */
  protected readonly editorSinSitio = computed(() => {
    const indice = this.enEdicion();
    return indice !== null && indice >= (this.perfil()?.secciones.length ?? 0);
  });

  /** Para decir a las demás secciones cuál hay que terminar antes */
  protected readonly tituloEnEdicion = computed(() => {
    const indice = this.enEdicion();
    if (indice === null) {
      return null;
    }
    return this.perfilService.borrador()?.titulo ?? this.perfil()?.secciones[indice]?.titulo ?? '';
  });

  constructor() {
    this.perfilService.cargar();
  }

  /**
   * Los filtros son lo que se viene a mirar: van abiertos y el resto plegado. Vale «Filtros de
   * búsqueda», «3. Filtros» o «Mis filtros»; si ninguna sección habla de filtros, se abre la primera
   * para que la página no salga toda cerrada.
   */
  protected readonly abiertas = computed(() => {
    const secciones = this.perfil()?.secciones ?? [];
    const filtros = secciones.flatMap((s, i) => (/filtros?/i.test(s.titulo) ? [i] : []));
    return new Set(filtros.length > 0 ? filtros : [0]);
  });

  protected reintentar(): void {
    this.perfilService.cargar();
  }

  /** Para el candado de la ruta: si hay una sección con cambios sin guardar, pregunta */
  puedeSalir(): boolean | Observable<boolean> {
    const editor = this.editor();
    if (!editor?.hayCambiosSinGuardar()) {
      return true;
    }
    return confirmarSalirSinGuardar(
      this.dialog,
      `Lo que has cambiado en «${editor.titulo()}» se perderá.`,
    ).pipe(
      tap((sale) => {
        if (sale) {
          this.perfilService.descartarBorrador();
        }
      }),
    );
  }

  /** Al cerrar o recargar la pestaña con cambios, el navegador pregunta con su propio aviso */
  protected alCerrarPestana(evento: BeforeUnloadEvent): void {
    if (this.editor()?.hayCambiosSinGuardar()) {
      evento.preventDefault();
    }
  }

  protected editar(indice: number): void {
    if (this.enEdicion() === null) {
      this.enEdicion.set(indice);
    }
  }

  /**
   * Al desaparecer el editor, el foco va al aviso si lo hay (hay que leerlo); si no, al botón «Editar»
   * de esa sección para seguir desde ahí; y si ya no existe, al título de la página
   */
  protected cerrarEdicion(indice: number): void {
    this.enEdicion.set(null);
    afterNextRender(
      () => {
        const pagina = this.elemento.nativeElement;
        const aviso = pagina.querySelector<HTMLElement>('[data-aviso-guardado]');
        if (aviso) {
          // jsdom no implementa scrollIntoView
          aviso.scrollIntoView?.({ block: 'nearest' });
          aviso.focus({ preventScroll: true });
          return;
        }
        const destino =
          pagina.querySelector<HTMLElement>(`#editar-seccion-${indice}`) ??
          pagina.querySelector<HTMLElement>('h1');
        if (destino?.tagName === 'H1') {
          destino.tabIndex = -1;
        }
        destino?.focus();
      },
      { injector: this.injector },
    );
  }
}
