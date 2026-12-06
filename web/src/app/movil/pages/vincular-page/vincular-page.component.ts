import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { CabeceraPagina } from '../../../shared/components/cabecera-pagina/cabecera-pagina';
import { MovilService } from '../../services/movil.service';

type EstadoVincular = 'sin-codigo' | 'vinculado' | 'error';

/**
 * Adonde lleva el QR de «Vincular un móvil» del PC (/vincular#c=<código>), y adonde va el móvil si el
 * PC deja de aceptarlo. Va fuera del layout: sin vincular, ninguna otra pantalla puede cargar nada
 */
@Component({
  imports: [CabeceraPagina, MatButtonModule, RouterLink],
  selector: 'app-vincular-page',
  templateUrl: './vincular-page.component.html',
})
export default class VincularPageComponent {
  private readonly movil = inject(MovilService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  protected readonly vinculado = this.movil.vinculado;
  protected readonly desvinculado = this.movil.desvinculado;

  protected readonly estado = signal<EstadoVincular>('sin-codigo');
  protected readonly vinculando = signal(false);
  protected readonly nombre = signal('');
  protected readonly error = signal<ErrorApi | null>(null);

  /** Lo que lee el lector de pantalla, en un único contenedor que no desaparece al cambiar de estado */
  protected readonly anuncio = computed(() => {
    if (this.vinculando()) {
      return 'Vinculando este móvil…';
    }
    const error = this.error();
    if (this.estado() === 'error' && error !== null) {
      return `No se ha podido vincular. ${error.mensaje}`;
    }
    return this.estado() === 'vinculado'
      ? `Móvil vinculado. En el PC sale como «${this.nombre()}».`
      : '';
  });

  private readonly resultado = viewChild<ElementRef<HTMLElement>>('resultado');
  private codigo: string | null = null;

  constructor() {
    const fragmento = inject(ActivatedRoute).snapshot.fragment;
    this.codigo = leerCodigo(fragmento);
    if (fragmento !== null) {
      // El código no se queda en la barra ni en el historial (ni en una captura de la pantalla)
      void inject(Router).navigateByUrl('/vincular', { replaceUrl: true });
    }
    if (this.codigo !== null) {
      this.canjear();
    }
  }

  /** Solo tras un fallo de conexión o de la API: si el código no vale, el PC tiene que dar otro */
  protected reintentable(error: ErrorApi): boolean {
    return error.estado === 0 || error.estado >= 500;
  }

  /** Al entrar con el código y con «Volver a probar» */
  protected canjear(): void {
    if (this.codigo === null || this.vinculando()) {
      return;
    }
    const reintento = this.estado() === 'error';
    this.vinculando.set(true);
    this.movil
      .canjear(this.codigo)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (vinculado) => {
          this.codigo = null;
          this.nombre.set(vinculado.nombre);
          this.error.set(null);
          this.estado.set('vinculado');
          this.vinculando.set(false);
          // «Volver a probar» desaparece con el aviso: el foco va al resultado y no a <body>
          if (reintento) {
            afterNextRender(() => this.resultado()?.nativeElement.focus(), {
              injector: this.injector,
            });
          }
        },
        error: (error: ErrorApi) => {
          this.error.set(error);
          this.estado.set('error');
          this.vinculando.set(false);
        },
      });
  }
}

/** El fragmento del QR es «c=<código>» */
function leerCodigo(fragmento: string | null): string | null {
  const codigo = new URLSearchParams(fragmento ?? '').get('c')?.trim();
  return codigo ? codigo : null;
}
