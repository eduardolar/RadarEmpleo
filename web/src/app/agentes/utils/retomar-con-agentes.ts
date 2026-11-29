import { computed, effect, inject, untracked } from '@angular/core';
import { SistemaService } from '../../core/services/sistema.service';
import { AgentesService } from '../services/agentes.service';

/**
 * Para el constructor de una página que lanza una tarea de Claude: llama a `retomar` cuando hay
 * agentes disponibles (también al entrar directo o con F5, cuando /api/sistema/info aún no ha
 * contestado), con el estado de los agentes ya pedido. Si un 403 de otra visita los dejó como no
 * disponibles, vuelve a preguntar una vez.
 */
export function retomarConAgentes(retomar: () => void): void {
  const sistema = inject(SistemaService);
  const agentes = inject(AgentesService);
  // Aparte del effect: volver a guardar la misma info no repite la consulta
  const segunInfo = computed(() => sistema.info()?.agentesDisponibles === true);
  let comprobadoAlEntrar = false;

  sistema.cargarInfoSiFalta();
  effect(() => {
    const info = segunInfo();
    const disponibles = agentes.disponibles();
    untracked(() => {
      if (disponibles) {
        comprobadoAlEntrar = true;
        if (agentes.estado() === null && !agentes.cargandoEstado()) {
          agentes.cargarEstado();
        }
        retomar();
      } else if (info && !comprobadoAlEntrar) {
        comprobadoAlEntrar = true;
        agentes.cargarEstado();
      }
    });
  });
}
