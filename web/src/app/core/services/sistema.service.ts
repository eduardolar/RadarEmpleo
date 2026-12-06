import { HttpClient } from '@angular/common/http';
import { computed, DOCUMENT, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter, fromEvent, Subscription } from 'rxjs';
import { environment } from '../../../environments/environment';
import { EstadoConexionApi, SistemaInfo } from '../interfaces/sistema-info.interface';
import { hayServiceWorker } from '../utils/hay-service-worker';

@Injectable({ providedIn: 'root' })
export class SistemaService {
  private readonly http = inject(HttpClient);
  private readonly documento = inject(DOCUMENT);

  private readonly _info = signal<SistemaInfo | null>(null);
  readonly info = this._info.asReadonly();
  /**
   * En la demo solo son de solo lectura las preparaciones, los documentos, la importación, el correo y
   * las propuestas del perfil: allí no se enseñan los botones que cambian algo. Las candidaturas, sus
   * notas y el texto de la oferta sí se pueden mover y editar
   */
  readonly demo = computed(() => this._info()?.modo === 'Demo');
  /**
   * El móvil vinculado (el canal remoto, fuera de la demo): de los documentos solo ve el nombre (D7 de la F12). La API
   * da 403 al archivo, a las sugerencias y a vincular, así que no se ofrece abrirlos, descargarlos ni buscarlos
   */
  readonly desdeElMovil = computed(() => !this.demo() && this._info()?.desdeElPc === false);

  private readonly _estado = signal<EstadoConexionApi>('comprobando');
  readonly estado = this._estado.asReadonly();
  private peticion?: Subscription;

  constructor() {
    // Con el service worker (la app instalada en el móvil) la app vuelve del segundo plano sin recargar y abre aunque el
    // PC no responda: puede haberse apagado o encendido mientras tanto. Se pregunta sin pasar por «Comprobando», para no
    // parpadear en cada vuelta. Sin él (ng serve, la demo, los tests) no hace falta: sin la API la app ni abre
    fromEvent(this.documento, 'visibilitychange')
      .pipe(
        filter(() => this.documento.visibilityState === 'visible' && hayServiceWorker()),
        takeUntilDestroyed(),
      )
      .subscribe(() => {
        // Solo si ya se preguntó alguna vez y no hay otra pregunta en el aire
        if (this.peticion?.closed === true) {
          this.preguntar();
        }
      });
  }

  /** Pide el modo, los agentes y la versión a la API. Si falla, el estado pasa a «sin-conexion» */
  cargarInfo(): void {
    this._estado.set('comprobando');
    this.preguntar();
  }

  private preguntar(): void {
    // La respuesta de una pregunta anterior no puede pisar la de esta
    this.peticion?.unsubscribe();
    this.peticion = this.http.get<SistemaInfo>(`${environment.apiUrl}/api/sistema/info`).subscribe({
      next: (info) => {
        this._info.set(info);
        this._estado.set('conectada');
      },
      error: () => {
        this._info.set(null);
        this._estado.set('sin-conexion');
      },
    });
  }

  /**
   * Como cargarInfo, pero no repite la petición si la API ya respondió (p. ej. al volver a Hoy) ni si
   * la pregunta sigue en el aire (el aviso de las preparaciones también pregunta al arrancar)
   */
  cargarInfoSiFalta(): void {
    if (this._estado() !== 'conectada' && this.peticion?.closed !== false) {
      this.cargarInfo();
    }
  }
}
