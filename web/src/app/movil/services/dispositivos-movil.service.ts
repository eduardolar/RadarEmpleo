import { HttpClient } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import {
  catchError,
  finalize,
  forkJoin,
  Observable,
  of,
  Subscription,
  tap,
  throwError,
} from 'rxjs';
import { environment } from '../../../environments/environment';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { conErrorApi } from '../../core/utils/error-api';
import { ConfiguracionMovil, DispositivoMovil, VinculoMovil } from '../interfaces/movil.interface';

const URL_MOVIL = `${environment.apiUrl}/api/movil`;

/** Los móviles vinculados, vistos desde Ajustes del PC: la lista, vincular uno y desvincularlo */
@Injectable({ providedIn: 'root' })
export class DispositivosMovilService {
  private readonly http = inject(HttpClient);

  /** La dirección del PC en Tailscale; null si falta y undefined hasta que conteste la API */
  private readonly _direccion = signal<string | null | undefined>(undefined);
  readonly direccion = this._direccion.asReadonly();

  private readonly _dispositivos = signal<DispositivoMovil[] | null>(null);
  readonly dispositivos = this._dispositivos.asReadonly();

  private readonly _cargando = signal(false);
  readonly cargando = this._cargando.asReadonly();

  private readonly _errorCarga = signal<ErrorApi | null>(null);
  readonly errorCarga = this._errorCarga.asReadonly();

  private carga?: Subscription;
  /**
   * Los desvinculados desde aquí: una lista que ya venía de camino al desvincular no los vuelve a
   * pintar. La API no reutiliza los ids, así que basta con apartarlos
   */
  private readonly desvinculados = new Set<number>();

  cargar(): void {
    this.carga?.unsubscribe();
    this._cargando.set(true);
    this.carga = forkJoin([
      this.http.get<ConfiguracionMovil>(`${URL_MOVIL}/configuracion`),
      this.http.get<DispositivoMovil[]>(`${URL_MOVIL}/dispositivos`),
    ])
      .pipe(
        conErrorApi(),
        finalize(() => this._cargando.set(false)),
      )
      .subscribe({
        next: ([configuracion, dispositivos]) => {
          this._direccion.set(configuracion.direccionRemota);
          this.ponerLista(dispositivos);
          this._errorCarga.set(null);
        },
        error: (error: ErrorApi) => this._errorCarga.set(error),
      });
  }

  /** Solo la lista: mientras el QR está a la vista, para saber cuándo se ha vinculado el móvil */
  actualizarLista(): Observable<DispositivoMovil[]> {
    return this.http.get<DispositivoMovil[]>(`${URL_MOVIL}/dispositivos`).pipe(
      conErrorApi(),
      tap((dispositivos) => this.ponerLista(dispositivos)),
    );
  }

  /** Un código nuevo para el QR (el anterior, si lo había, deja de valer) */
  crearVinculo(nombre: string): Observable<VinculoMovil> {
    return this.http.post<VinculoMovil>(`${URL_MOVIL}/vinculos`, { nombre }).pipe(conErrorApi());
  }

  /** El móvil deja de entrar al momento. Si ya no estaba (otra pestaña), también sale de la lista */
  desvincular(id: number): Observable<void> {
    return this.http.delete<void>(`${URL_MOVIL}/dispositivos/${id}`).pipe(
      conErrorApi(),
      catchError((error: ErrorApi) =>
        error.estado === 404 ? of(undefined) : throwError(() => error),
      ),
      tap(() => {
        this.desvinculados.add(id);
        this._dispositivos.update((lista) => lista?.filter((d) => d.id !== id) ?? null);
      }),
    );
  }

  private ponerLista(dispositivos: DispositivoMovil[]): void {
    this._dispositivos.set(dispositivos.filter((d) => !this.desvinculados.has(d.id)));
  }
}
