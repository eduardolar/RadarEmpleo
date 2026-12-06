import { TestBed } from '@angular/core/testing';
import { SwUpdate, VersionEvent } from '@angular/service-worker';
import { Subject } from 'rxjs';
import { ActualizacionService } from './actualizacion.service';

describe('ActualizacionService', () => {
  let versiones: Subject<VersionEvent>;
  let irrecuperable: Subject<unknown>;
  let checkForUpdate: ReturnType<typeof vi.fn>;

  function crear(isEnabled = true): ActualizacionService {
    versiones = new Subject();
    irrecuperable = new Subject();
    checkForUpdate = vi.fn().mockResolvedValue(false);
    TestBed.configureTestingModule({
      providers: [
        {
          provide: SwUpdate,
          useValue: {
            isEnabled,
            versionUpdates: versiones,
            unrecoverable: irrecuperable,
            checkForUpdate,
          },
        },
      ],
    });
    return TestBed.inject(ActualizacionService);
  }

  function hacerVisible(): void {
    document.dispatchEvent(new Event('visibilitychange'));
  }

  afterEach(() => {
    vi.restoreAllMocks();
    // Lo deja como estaba: jsdom no trae service worker
    delete (navigator as { serviceWorker?: unknown }).serviceWorker;
  });

  it('avisa cuando la versión nueva está lista, no al detectarla ni si no hay ninguna', () => {
    const service = crear();

    versiones.next({ type: 'NO_NEW_VERSION_DETECTED', version: { hash: 'a' } });
    versiones.next({ type: 'VERSION_DETECTED', version: { hash: 'b' } });
    expect(service.aviso()).toBeNull();

    versiones.next({
      type: 'VERSION_READY',
      currentVersion: { hash: 'a' },
      latestVersion: { hash: 'b' },
    });
    expect(service.aviso()).toBe('nueva');
  });

  it('si la versión guardada ya no sirve, pide recargar', () => {
    const service = crear();

    irrecuperable.next({ type: 'UNRECOVERABLE_STATE', reason: 'Falta un archivo' });

    expect(service.aviso()).toBe('rota');
  });

  it('al volver a la app pregunta si hay otra versión, solo si hay service worker', () => {
    crear();
    hacerVisible();
    expect(checkForUpdate).not.toHaveBeenCalled();

    Object.defineProperty(navigator, 'serviceWorker', {
      value: { controller: {} },
      configurable: true,
    });
    hacerVisible();
    expect(checkForUpdate).toHaveBeenCalledTimes(1);
  });

  it('al ocultarse la app no pregunta', () => {
    crear();
    Object.defineProperty(navigator, 'serviceWorker', {
      value: { controller: {} },
      configurable: true,
    });
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden');

    hacerVisible();

    expect(checkForUpdate).not.toHaveBeenCalled();
  });

  it('sin service worker (ng serve, los tests) no avisa nunca', () => {
    const service = crear(false);

    versiones.next({
      type: 'VERSION_READY',
      currentVersion: { hash: 'a' },
      latestVersion: { hash: 'b' },
    });

    expect(service.aviso()).toBeNull();
  });
});
