import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  ActualizacionService,
  AvisoActualizacion,
} from '../../../core/services/actualizacion.service';
import { AvisoVersion } from './aviso-version';

describe('AvisoVersion', () => {
  let fixture: ComponentFixture<AvisoVersion>;
  const aviso = signal<AvisoActualizacion | null>(null);
  const recargar = vi.fn();

  function elemento(): HTMLElement {
    return fixture.nativeElement as HTMLElement;
  }

  function region(): HTMLElement | null {
    return elemento().querySelector('[role="status"]');
  }

  beforeEach(async () => {
    aviso.set(null);
    recargar.mockReset();
    TestBed.configureTestingModule({
      imports: [AvisoVersion],
      providers: [{ provide: ActualizacionService, useValue: { aviso, recargar } }],
    });
    fixture = TestBed.createComponent(AvisoVersion);
    await fixture.whenStable();
  });

  it('sin versión nueva no enseña nada, pero la región ya está', () => {
    expect(region()?.getAttribute('aria-live')).toBe('polite');
    expect(region()?.textContent?.trim()).toBe('');
    expect(elemento().querySelector('button')).toBeNull();
  });

  it('con versión nueva lo dice en la región y deja recargar', async () => {
    const regionInicial = region();
    aviso.set('nueva');
    await fixture.whenStable();

    expect(region()).toBe(regionInicial);
    expect(region()?.textContent?.trim()).toBe('Hay una versión nueva.');
    const boton = elemento().querySelector('button');
    expect(boton?.textContent?.trim()).toBe('Recargar');
    // Fuera de la región: si no, el lector de pantalla leería «Recargar» con el aviso
    expect(region()?.contains(boton)).toBe(false);

    boton?.click();
    expect(recargar).toHaveBeenCalledTimes(1);
  });

  it('si la versión guardada ya no sirve, pide recargar', async () => {
    aviso.set('rota');
    await fixture.whenStable();

    expect(region()?.textContent?.trim()).toBe('Hay que recargar la app para seguir.');
    expect(elemento().querySelector('button')?.textContent?.trim()).toBe('Recargar');
  });
});
