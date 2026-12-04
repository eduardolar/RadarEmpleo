import {
  Component,
  DestroyRef,
  ElementRef,
  EnvironmentInjector,
  inject,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, skip } from 'rxjs';
import { BarraInferior } from '../../components/barra-inferior/barra-inferior';
import { MenuLateral } from '../../components/menu-lateral/menu-lateral';

@Component({
  imports: [RouterOutlet, MenuLateral, BarraInferior],
  selector: 'app-layout-page',
  templateUrl: './layout-page.component.html',
})
export default class LayoutPageComponent {
  private readonly principal = viewChild.required<ElementRef<HTMLElement>>('principal');
  private readonly injector = inject(EnvironmentInjector);
  private readonly destroyRef = inject(DestroyRef);
  /** El trozo del aviso de las preparaciones ya está cargado (o se está cargando) */
  private avisosPedidos = false;

  constructor() {
    this.cargarAvisosPreparacion();

    // Tras cambiar de página el foco se queda en el enlace del menú: se lleva a <main> para que
    // el lector de pantalla y el teclado empiecen por el contenido nuevo. En la primera carga no.
    inject(Router)
      .events.pipe(
        filter((evento) => evento instanceof NavigationEnd),
        skip(1),
        takeUntilDestroyed(),
      )
      .subscribe(() => {
        this.enfocarPrincipal();
        this.cargarAvisosPreparacion();
      });
  }

  /**
   * El aviso de las preparaciones que acaban en cualquier pantalla. Con import(): arrastra los servicios
   * de candidaturas y preparaciones, que no hacen falta para pintar la primera pantalla (170 kB). Si la
   * descarga falla (sin conexión), se vuelve a probar en la siguiente navegación
   */
  private cargarAvisosPreparacion(): void {
    if (this.avisosPedidos) {
      return;
    }
    this.avisosPedidos = true;
    import('../../../preparaciones/services/avisos-preparacion.service')
      .then((m) => {
        if (!this.destroyRef.destroyed) {
          this.injector.get(m.AvisosPreparacionService);
        }
      })
      .catch(() => (this.avisosPedidos = false));
  }

  protected saltarAlContenido(evento: Event): void {
    evento.preventDefault();
    this.enfocarPrincipal();
  }

  private enfocarPrincipal(): void {
    // Sin desplazar: del scroll ya se encarga withInMemoryScrolling
    this.principal().nativeElement.focus({ preventScroll: true });
  }
}
