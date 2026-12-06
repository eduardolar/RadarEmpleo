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
import { filter, skip, takeWhile } from 'rxjs';
import { AvisoDemo } from '../../components/aviso-demo/aviso-demo';
import { AvisoVersion } from '../../components/aviso-version/aviso-version';
import { BarraInferior } from '../../components/barra-inferior/barra-inferior';
import { MenuLateral } from '../../components/menu-lateral/menu-lateral';
import { CARGAR_AVISOS_PREPARACION } from '../../utils/cargar-avisos-preparacion';

@Component({
  imports: [RouterOutlet, MenuLateral, BarraInferior, AvisoDemo, AvisoVersion],
  selector: 'app-layout-page',
  templateUrl: './layout-page.component.html',
})
export default class LayoutPageComponent {
  private readonly principal = viewChild.required<ElementRef<HTMLElement>>('principal');
  private readonly injector = inject(EnvironmentInjector);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cargarAvisos = inject(CARGAR_AVISOS_PREPARACION);
  /** El trozo del aviso de las preparaciones se está cargando o ya está */
  private avisosPedidos = false;
  private avisosCargados = false;

  constructor() {
    this.cargarAvisosPreparacion();

    const navegaciones = inject(Router).events.pipe(
      filter((evento) => evento instanceof NavigationEnd),
      takeUntilDestroyed(),
    );
    // Si la descarga del aviso falló (sin conexión), se vuelve a probar en cada navegación
    navegaciones
      .pipe(takeWhile(() => !this.avisosCargados))
      .subscribe(() => this.cargarAvisosPreparacion());

    // Tras cambiar de página el foco se queda en el enlace del menú: se lleva a <main> para que
    // el lector de pantalla y el teclado empiecen por el contenido nuevo. En la primera carga no.
    navegaciones.pipe(skip(1)).subscribe(() => this.enfocarPrincipal());
  }

  /** El aviso de las preparaciones que acaban en cualquier pantalla, cargado aparte */
  private cargarAvisosPreparacion(): void {
    if (this.avisosPedidos) {
      return;
    }
    this.avisosPedidos = true;
    // Con dos funciones y no con catch: un error al crear el servicio no se confunde con una descarga
    // fallida (que se reintenta) y sale a la consola
    this.cargarAvisos().then(
      (servicio) => {
        this.avisosCargados = true;
        if (!this.destroyRef.destroyed) {
          this.injector.get(servicio);
        }
      },
      () => (this.avisosPedidos = false),
    );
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
