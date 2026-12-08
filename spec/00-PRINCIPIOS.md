# Principios y definición de listo

- `AGENTS.md` del proyecto y las reglas globales mandan. El usuario aprueba alcance, diseño y dependencias.
- Root sin perder datos es prioritario. Un bootloader cerrado confirmado requiere desbloqueo con factory reset; el backup parcial no lo evita. Estado desconocido bloquea desbloqueo y flash.
- No hardcode, no stub, no fake y local-first. Los mensajes de la UI deben reflejar estados comprobados, sin prometer recuperación ni backup completo.
- El instalador conserva datos y sesiones del usuario al actualizar o desinstalar. No modifica el teléfono.
- Listo exige compilación, pruebas, revisión APPROVE, verificación real de UI e instalación y evidencia fechada en `memory.md`.
