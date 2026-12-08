# Flujo de agentes

1. El coordinador lee `AGENTS.md`, `memory.md` y `spec/`; pregunta al usuario por alcance y dependencias.
2. El editor implementa solo el plan aprobado y añade pruebas que reproduzcan fallos reales.
3. El reviewer devuelve `APPROVE` o `CHANGES_REQUESTED` sobre seguridad, calidad y reglas del proyecto.
4. El tester ejecuta build, `dotnet test PCAndroidRooter.sln`, instalación, UI y logs reales; devuelve `PASS` o `FAIL` con evidencia.
5. Con `APPROVE` y `PASS`, se actualizan requisitos y `memory.md`. No se instalan herramientas ni se borran datos sin autorización.
