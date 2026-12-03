import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  linkedSignal,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Observable } from 'rxjs';
import { CabeceraPagina } from '../../../shared/components/cabecera-pagina/cabecera-pagina';
import { confirmarSalirSinGuardar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { EnlaceVolver } from '../../../shared/components/enlace-volver/enlace-volver';
import { SeccionPlegable } from '../../../shared/components/seccion-plegable/seccion-plegable';
import { TextoMarkdown } from '../../../shared/components/texto-markdown/texto-markdown';
import { ConCambiosSinGuardar } from '../../../shared/guards/sin-cambios.guard';
import { FechaMadridPipe } from '../../../shared/pipes/fecha-madrid.pipe';
import { EditorSeccion } from '../../components/editor-seccion/editor-seccion';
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
   * La sección que se está editando (solo una a la vez). Se olvida si el perfil desaparece o ya no
   * tiene esa sección; al volver a leerlo con las mismas secciones, el editor sigue con lo escrito
   */
  protected readonly enEdicion = linkedSignal<number | null, number | null>({
    source: () => this.perfil()?.secciones.length ?? null,
    computation: (total, previo) => {
      const indice = previo?.value ?? null;
      return total !== null && indice !== null && indice < total ? indice : null;
    },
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
    return !this.editor()?.hayCambiosSinGuardar() || confirmarSalirSinGuardar(this.dialog);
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

  /** Al desaparecer el editor, el foco vuelve a su botón «Editar» para seguir desde ahí */
  protected cerrarEdicion(indice: number): void {
    this.enEdicion.set(null);
    afterNextRender(
      () =>
        this.elemento.nativeElement
          .querySelector<HTMLButtonElement>(`#editar-seccion-${indice}`)
          ?.focus(),
      { injector: this.injector },
    );
  }
}
