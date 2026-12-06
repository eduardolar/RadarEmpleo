# Documentación de RadarEmpleo

Qué hay en esta carpeta y por dónde empezar. Qué hace la app y cómo se arranca está en el [README del repositorio](../README.md).

## Por dónde empezar

| Si quieres saber…        | Lee                                | Qué es                                                                                   |
| ------------------------ | ---------------------------------- | ---------------------------------------------------------------------------------------- |
| cómo ha ido el proyecto  | [HISTORIA.md](HISTORIA.md)         | La cronología por fases: qué se buscaba, qué se hizo, los PR y los problemas del camino. |
| por qué está hecho así   | [DECISIONES.md](DECISIONES.md)     | El registro de decisiones (D01, D02…), al estilo ADR: contexto, decisión y alternativas. |
| cómo funciona por dentro | [ARQUITECTURA.md](ARQUITECTURA.md) | La visión general y recorridos guiados por el código, con enlaces a los archivos.        |
| cómo se trabaja          | [PROCESO.md](PROCESO.md)           | El equipo de agentes, el reparto de papeles, las reglas y las lecciones aprendidas.      |
| cómo se ve y por qué     | [DISENO.md](DISENO.md)             | La guía de diseño (colores, tipografía, componentes), aplicada tal cual en `web/`.       |

Si un plan y la historia no dicen lo mismo, manda la historia: los planes se escriben antes de cada fase y la historia cuenta lo que pasó de verdad.

## Planes

Los escribe el arquitecto antes de cada fase y Eduardo aprueba sus decisiones. Están en [planes/](planes/).

**Hoja de ruta**

- [PLAN.md](planes/PLAN.md): el plan de arquitectura de la versión 1 (27/10/2026). Alcance, arquitectura, dónde viven los datos, seguridad con Claude y modelo de datos. Sigue valiendo salvo las fases de la F4 en adelante de su apartado 8.
- [PLAN-AMPLIACION.md](planes/PLAN-AMPLIACION.md): la ampliación «Preparar y enviar» (06/11/2026). Sustituye esas fases del plan inicial y su tabla de fases (F4 a F16) dice en qué está cada una.

**Planes vivos** (estado a 06/12/2026)

| Plan                                                | De qué va                                                      | En qué está                            |
| --------------------------------------------------- | -------------------------------------------------------------- | -------------------------------------- |
| [F9](planes/F9-PLAN.md)                             | Enviar la candidatura por correo                               | Código cerrado; falta la prueba real   |
| [F10](planes/F10-PLAN.md)                           | Enviar por un portal                                           | En marcha                              |
| [F12](planes/F12-PLAN.md)                           | La app en el móvil                                             | En marcha                              |
| [F13](planes/F13-PLAN.md)                           | Demo pública y portfolio                                       | En marcha                              |
| [Volver a revisar](planes/VOLVER-A-REVISAR-PLAN.md) | Pasar otra vez el revisor sobre una preparación (amplía la F8) | Hecha la API; la pantalla, en revisión |

**Planes cerrados**, en [planes/cerrados/](planes/cerrados/): [F6](planes/cerrados/F6-PLAN.md) (Inicio, recordatorios, estadísticas y Ajustes), [F7](planes/cerrados/F7-PLAN.md) (agentes base y cola de tareas de Claude), [F8](planes/cerrados/F8-PLAN.md) (preparar el CV y la carta) y [F14](planes/cerrados/F14-PLAN.md) (el perfil desde la app). Las fases F0 a F5 no tienen plan propio: están en los dos planes de la hoja de ruta.

Cuando una fase se cierra, su plan pasa a `planes/cerrados/` con `git mv` y se arreglan los enlaces que apuntan a él.

## Imágenes y vídeos

- [img/](img/): capturas de la app para el README.
- [demo/](demo/): vídeos cortos de la app (GIF y MP4), siempre con datos inventados.
