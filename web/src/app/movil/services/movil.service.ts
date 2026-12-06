import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, fromEvent, Observable, of, tap, throwError } from 'rxjs';
import { environment } from '../../../environments/environment';
import { ErrorApi } from '../../core/interfaces/error-api.interface';
import { DatosSinConexionService } from '../../core/services/datos-sin-conexion.service';
import { conErrorApi } from '../../core/utils/error-api';
import { MovilVinculado } from '../interfaces/movil.interface';

export const CLAVE_TOKEN_MOVIL = 'radar-empleo.movil-token';

/**
 * El código de acceso de este móvil (F12), guardado en el dispositivo. En el PC no hay ninguno y las
 * peticiones salen como siempre
 */
@Injectable({ providedIn: 'root' })
export class MovilService {
  private readonly http = inject(HttpClient);
  private readonly datosSinConexion = inject(DatosSinConexionService);

  private readonly _token = signal<string | null>(leerToken());
  readonly token = this._token.asReadonly();
  readonly vinculado = computed(() => this._token() !== null);

  /** El PC ha dejado de aceptar el código guardado: la página de vincular lo explica */
  private readonly _desvinculado = signal(false);
  readonly desvinculado = this._desvinculado.asReadonly();

  constructor() {
    // Lo que otra pestaña guarde o borre vale también aquí: si no, mandaría un código ya sustituido
    fromEvent<StorageEvent>(window, 'storage')
      .pipe(takeUntilDestroyed())
      .subscribe((evento) => {
        if (evento.key === CLAVE_TOKEN_MOVIL || evento.key === null) {
          const token = leerToken();
          const habia = this._token() !== null;
          this._token.set(token);
          // Otra pestaña lo ha desvinculado: aquí también se dice, no solo se olvida el código
          this._desvinculado.set(token === null && (habia || this._desvinculado()));
        }
      });
  }

  /**
   * Canjea el código del QR. Bien: guarda el código de acceso que devuelve la API. Si el móvil ya
   * estaba vinculado, el interceptor manda el código de antes y el PC lo da de baja en el mismo canje
   */
  canjear(codigo: string): Observable<MovilVinculado> {
    return this.http
      .post<MovilVinculado>(`${environment.apiUrl}/api/movil/canjear`, { codigo })
      .pipe(
        conErrorApi(),
        tap((vinculado) => {
          guardarToken(vinculado.token);
          this._token.set(vinculado.token);
          this._desvinculado.set(false);
          this.datosSinConexion.cancelarBorrado();
        }),
      );
  }

  /** «Desvincular este móvil»: el PC deja de aceptar su código y aquí se borra */
  desvincularEste(): Observable<void> {
    const token = this._token();
    return this.http.delete<void>(`${environment.apiUrl}/api/movil/yo`).pipe(
      conErrorApi(),
      // 404: el PC ya no lo conocía. El resultado es el mismo: aquí se borra
      catchError((error: ErrorApi) =>
        error.estado === 404 ? of(undefined) : throwError(() => error),
      ),
      tap(() => this.olvidar(token)),
    );
  }

  /**
   * La API ha contestado «no vinculado» a una petición que llevaba `tokenEnviado`. Solo se borra si
   * sigue siendo el guardado, aquí y en el dispositivo: una respuesta tardía con el código viejo (de
   * esta pestaña o de otra) no puede borrar el de un vínculo recién hecho. Al borrarlo se van también las
   * lecturas guardadas para verse sin el PC. Devuelve si lo ha borrado
   */
  olvidar(tokenEnviado: string | null): boolean {
    const guardado = leerToken();
    if (guardado !== null && guardado !== tokenEnviado) {
      // Otra pestaña ya se ha vinculado de nuevo: se usa su código
      this._token.set(guardado);
      return false;
    }
    if (tokenEnviado === null || tokenEnviado !== this._token()) {
      return false;
    }
    borrarToken();
    this._token.set(null);
    this._desvinculado.set(true);
    this.datosSinConexion.borrar().catch(() => undefined);
    return true;
  }
}

function leerToken(): string | null {
  try {
    const valor = localStorage.getItem(CLAVE_TOKEN_MOVIL);
    return valor !== null && valor.trim() !== '' ? valor : null;
  } catch {
    return null;
  }
}

function guardarToken(token: string): void {
  try {
    localStorage.setItem(CLAVE_TOKEN_MOVIL, token);
  } catch {
    // Sin almacenamiento (modo privado estricto) el vínculo dura hasta cerrar la pestaña
  }
}

function borrarToken(): void {
  try {
    localStorage.removeItem(CLAVE_TOKEN_MOVIL);
  } catch {
    // Sin almacenamiento no había nada guardado
  }
}
