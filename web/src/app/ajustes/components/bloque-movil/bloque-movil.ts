import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { Router } from '@angular/router';
import { filter, Observable, switchMap } from 'rxjs';
import { ErrorApi } from '../../../core/interfaces/error-api.interface';
import { SistemaService } from '../../../core/services/sistema.service';
import {
  DatosVincular,
  DialogoVincular,
} from '../../../movil/components/dialogo-vincular/dialogo-vincular';
import { DispositivoMovil } from '../../../movil/interfaces/movil.interface';
import { DispositivosMovilService } from '../../../movil/services/dispositivos-movil.service';
import { MovilService } from '../../../movil/services/movil.service';
import { diasSinUso, textoUltimoUso } from '../../../movil/utils/textos-movil';
import { confirmar } from '../../../shared/components/dialogo-confirmacion/dialogo-confirmacion';
import { FechaActualService } from '../../../shared/services/fecha-actual.service';

/**
 * Bloque «Móvil» de Ajustes. En el PC: los móviles vinculados, vincular uno con un QR, desvincularlo
 * y cambiarle el código. En el móvil: «Desvincular este móvil». En la demo, nada
 */
@Component({
  imports: [MatButtonModule],
  selector: 'app-bloque-movil',
  templateUrl: './bloque-movil.html',
})
export class BloqueMovil {
  private readonly sistema = inject(SistemaService);
  private readonly servicio = inject(DispositivosMovilService);
  private readonly movil = inject(MovilService);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly fecha = inject(FechaActualService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);

  protected readonly demo = this.sistema.demo;
  protected readonly desdeElPc = computed(() => this.sistema.info()?.desdeElPc !== false);
  protected readonly direccion = this.servicio.direccion;
  protected readonly cargando = this.servicio.cargando;
  protected readonly errorCarga = this.servicio.errorCarga;

  protected readonly filas = computed(() => {
    const ahora = this.fecha.ahora();
    return (
      this.servicio.dispositivos()?.map((dispositivo) => ({
        ...dispositivo,
        uso: textoUltimoUso(dispositivo),
        sinUso: diasSinUso(dispositivo, ahora),
      })) ?? null
    );
  });

  /** El móvil que se está desvinculando (`'este'`, desde el propio móvil) */
  protected readonly operando = signal<number | 'este' | null>(null);
  protected readonly errorOperacion = signal<string | null>(null);

  private readonly titulo = viewChild.required<ElementRef<HTMLElement>>('titulo');
  private readonly reintentando = signal(false);

  constructor() {
    if (!this.demo() && this.desdeElPc()) {
      this.servicio.cargar();
    }
    // Si «Reintentar» sale bien, su botón desaparece: el foco va al título
    effect(() => {
      if (this.reintentando() && !this.cargando()) {
        untracked(() => {
          this.reintentando.set(false);
          if (this.errorCarga() === null) {
            afterNextRender(() => this.enfocarTitulo(), { injector: this.injector });
          }
        });
      }
    });
  }

  protected reintentarCarga(): void {
    this.reintentando.set(true);
    this.servicio.cargar();
  }

  protected vincular(): void {
    this.abrirDialogo({}, true);
  }

  protected desvincular(dispositivo: DispositivoMovil): void {
    this.preguntarYDesvincular(
      dispositivo.id,
      {
        titulo: `¿Desvincular «${dispositivo.nombre}»?`,
        mensaje: 'Deja de entrar al momento. Para volver a usarlo, vincúlalo con otro QR.',
        confirmar: 'Desvincular',
      },
      this.servicio.desvincular(dispositivo.id),
      // Su fila (con el botón pulsado) desaparece: el foco va al título y no a <body>
      () => afterNextRender(() => this.enfocarTitulo(), { injector: this.injector }),
    );
  }

  /** Desvincular y volver a vincular con el mismo nombre: el QR nuevo sale al momento */
  protected cambiarCodigo(dispositivo: DispositivoMovil): void {
    this.preguntarYDesvincular(
      dispositivo.id,
      {
        titulo: `¿Cambiar el código de «${dispositivo.nombre}»?`,
        mensaje: 'El código actual deja de valer ya. Después escanea el QR nuevo con ese móvil.',
        confirmar: 'Cambiar el código',
      },
      this.servicio.desvincular(dispositivo.id),
      () => this.abrirDialogo({ nombre: dispositivo.nombre }, false),
    );
  }

  protected desvincularEste(): void {
    this.preguntarYDesvincular(
      'este',
      {
        titulo: '¿Desvincular este móvil?',
        mensaje: 'Dejará de ver tus datos. Para volver a usarlo, escanea otro QR desde el PC.',
        confirmar: 'Desvincular',
      },
      this.movil.desvincularEste(),
      () => void this.router.navigateByUrl('/vincular'),
    );
  }

  private preguntarYDesvincular(
    quien: number | 'este',
    textos: { titulo: string; mensaje: string; confirmar: string },
    peticion: Observable<void>,
    hecho: () => void,
  ): void {
    if (this.operando() !== null) {
      return;
    }
    confirmar(this.dialog, textos)
      .pipe(
        filter(Boolean),
        switchMap(() => {
          this.errorOperacion.set(null);
          this.operando.set(quien);
          return peticion;
        }),
      )
      // Sin cortarla al salir de Ajustes: el móvil ya no entra aunque no se vea el resultado
      .subscribe({
        next: () => {
          this.operando.set(null);
          if (!this.destroyRef.destroyed) {
            hecho();
          }
        },
        error: (error: ErrorApi) => {
          this.operando.set(null);
          this.errorOperacion.set(error.mensaje);
        },
      });
  }

  /** Al cerrar, la lista al día. Si el botón que lo abrió ya no existe, el foco va al título */
  private abrirDialogo(datos: DatosVincular, volverAlBoton: boolean): void {
    this.dialog
      .open<DialogoVincular, DatosVincular>(DialogoVincular, {
        data: datos,
        width: '26rem',
        maxWidth: '95vw',
        restoreFocus: volverAlBoton,
      })
      .afterClosed()
      .subscribe(() => {
        if (!this.destroyRef.destroyed) {
          this.servicio.cargar();
          if (!volverAlBoton) {
            this.enfocarTitulo();
          }
        }
      });
  }

  private enfocarTitulo(): void {
    this.titulo().nativeElement.focus();
  }
}
