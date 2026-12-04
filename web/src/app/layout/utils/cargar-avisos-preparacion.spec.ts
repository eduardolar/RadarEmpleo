import { TestBed } from '@angular/core/testing';
import { AvisosPreparacionService } from '../../preparaciones/services/avisos-preparacion.service';
import { CARGAR_AVISOS_PREPARACION } from './cargar-avisos-preparacion';

describe('CARGAR_AVISOS_PREPARACION', () => {
  it('por defecto descarga el aviso de las preparaciones', async () => {
    const cargar = TestBed.inject(CARGAR_AVISOS_PREPARACION);

    await expect(cargar()).resolves.toBe(AvisosPreparacionService);
  });
});
