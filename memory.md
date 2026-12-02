# memory.md — PCAndroidRooter

> Memoria del proyecto. Resumen de AGENTS.md + estado real del código.
> Si este archivo y AGENTS.md discrepan, manda AGENTS.md.

## Qué es

App WPF (.NET 9, `net9.0-windows`) que rootea un Android propio desde el PC.
Stack: MaterialDesign, CommunityToolkit.Mvvm. Tests: xUnit (`dotnet test PCAndroidRooter.sln`).

## Restricción del usuario (gana a todo)

**Root sin perder datos.** En un Android moderno con bootloader cerrado no existe root sin formatear:
el desbloqueo OEM / `fastboot flashing unlock` / MTK `seccfg unlock` hace factory reset y ningún backup de esta app lo evita.

## Regla de planificación (cualquier CLI)

Funcionalidad nueva → primero plan, aprobación del usuario, después código. **AGENTS.md manda siempre** sobre cualquier idea del plan. Estructura: contexto, cumplimiento de AGENTS.md, pasos con archivos, riesgos/límites, **impacto** (no entorpecer el desarrollo, beneficiar al proyecto), verificación con tests. Detalle en `.agents/skills/plan/SKILL.md` y `.codebuff/commands/plan.md`.

## Regla de corrección de problemas (cualquier CLI)

Corregir bug → **plan básico primero** (petición del usuario con sus ideas, contexto + este archivo, causa probable, pasos con archivos, verificación, **impacto**, límites) y aprobación antes de editar. Luego: 100% receptivo a las ideas del usuario (probar su sospecha primero), respetar AGENTS.md, revisar este archivo para **no repetir** intentos fallidos, máximo esfuerzo (causa raíz, tests), buscar en internet soluciones nuevas si las conocidas no bastan e incluir chequeo de **impacto** (no entorpecer el desarrollo, beneficiar al proyecto). Detalle en `.agents/skills/fix/SKILL.md` y `.codebuff/commands/fix.md`.

## Regla de refactorización (cualquier CLI)

Refactor → plan aprobado antes de tocar código, **AGENTS.md manda**, revisar este archivo para no deshacer lo consolidado ni revivir código muerto, cero cambios de comportamiento, pasos pequeños con tests en verde tras cada uno. Detalle en `.agents/skills/refactor/SKILL.md`.

## Decisiones consolidadas (no deshacer)

### Seguridad
- El root automático desbloquea **solo** si el bootloader está cerrado confirmado (`MayUnlockDuringRoot`). Formatea; la UI avisa una vez antes de empezar.
- Bootloader abierto → solo Magisk, sin formatear. Estado desconocido → no desbloquear ni flashear.
- `sys.oem_unlock_allowed` / `ro.oem_unlock_supported` son el toggle de desarrollador, **no** el estado del bootloader.
- Prohibido: exploits, root temporal, `su` copiado a `/system`, reabrir `FindExploitablePid` / `ExploitPid`.
- La UI no promete "no perderás datos", "backup automático" ni "reversible" si el flujo formatea.

### Arquitectura de dos puertas
1. **Root**: `OneClickRoot` y `MagiskPatch` (recorrido completo). `FastbootBoot` no desbloquea.
2. **Desbloqueo (formatea)**: `BootloaderUnlock` y `MtkClientUnlock` son acciones separadas. Además, `MagiskRootService` puede llegar a `IUnlockDanger.EnsureBootloaderForRootAsync`: si el bootloader cerrado está confirmado, desbloquea y formatea tras el aviso previo. Estado desconocido bloquea el flujo. El backup no recupera cuentas, chats ni datos de apps.

### Estructura de servicios (paso 6, no deshacer)
- `MagiskRootService`: todo el recorrido de root. **Prohibido** meter aquí unlock, wipe, Download Mode de desbloqueo ni MTK.
- `UnlockDangerService`: zona de peligro (formatea). `IUnlockDanger` es la única puerta desde el root: `EnsureBootloaderForRootAsync` + `EnsureMinBatteryForRootAsync`.
- `RestoreService`: restauración de backups.
- `RootService`: fachada; MainViewModel solo conoce esta.
- `FlashSamsungDownloadAsync` vive en `MagiskRootService`: es **flash** de boot ya con bootloader abierto (no desbloquea ni formatea).

### Camino Magisk
- `ChooseBootPartition`: `init_boot` del slot activo gana a `boot`; nunca el slot contrario.
- `FlashBootViaFastboot` valida el nombre de partición (`init_boot_a`, `boot_b`, …) y rechaza el resto.
- En `boot`: prueba con `fastboot boot` + `su -c id` (`uid=0`) antes de `CommitPatchedBootAsync`. Si falla, no se flashea.
- En `init_boot`: sin prueba en RAM; se graba solo esa partición en el mismo paso, con original válido y bootloader confirmado.
- Tener la app Magisk instalada no cuenta como root: solo `uid=0`.
- Botón **Restaurar boot** → `RestoreOriginalBootAsync`; no restaura si el fingerprint no coincide.
- Imagen oficial de fallback: si no hay fingerprint del dispositivo o no puede verificarse la coincidencia exacta con la imagen, el flujo se detiene sin flashear.
- Samsung: `adb reboot download` + Volumen Arriba, flash con heimdall (`tools\heimdall.exe`). Sin interruptor OEM no se reinicia.
- Sesión por dispositivo en `boot_sessions/{serial}.json`.

### Protecciones ya aplicadas (commit `594afa0` + camino Magisk)
- One-Click llega al gate de unlock a través del recorrido Magisk y `IUnlockDanger`; bootloader cerrado confirmado puede desbloquearse y formatear tras la confirmación previa. No llama directamente a `SamsungUnlockFlowAsync`.
- `ExecuteMethodAsync` corta `KernelSU`, `CustomRecovery`, `TemporaryRoot` y `AdbExploit` con `RootSafetyPolicy.IsFakeOrUnsupported`.
- Esos 4 métodos están `NotSupported` y su botón Ejecutar sale deshabilitado.
- Recomendación: bootloader cerrado → nada; abierto → Magisk.
- Backup: carpeta nueva por intento (`CreateFreshBackupDirectory`); el gate de unlock/MTK exige `BackupHasUserFiles` de **este** intento (un `contacts.txt` solo no autoriza). Sin `skipBackup`.
- Tests de política: `PCAndroidRooter.Tests/RootSafetyPolicyTests.cs`.

## Estado de la implementación

Pasos 1–9 hechos:

1. ✅ `MayBeginRoot`, `MayFlashPermanent`, `MayUnlockDuringRoot`, `MayRestoreOriginal`.
2. ✅ `ChooseBootPartition` + `IsFlashableBootPartition`.
3. ✅ Prueba `fastboot boot` + `uid=0`; en `init_boot` graba en el mismo paso. (No usar `VerifyRoot` para decidir el flash: da por bueno el paquete Magisk sin `su`.)
4. ✅ Botón Restaurar boot.
5. ✅ Métodos falsos fuera de la ventana.
6. ✅ `RootService` partida: `RootServiceBase` (log/eventos), `MagiskRootService` (parche, One-Click, fastboot boot, commit, restaurar boot, heimdall Samsung), `UnlockDangerService` (unlock OEM, MTK, Samsung Download unlock, backups) y `RestoreService` (restaurar backup). `RootService` = fachada, misma API. El root llega al unlock solo vía `IUnlockDanger`; sin `flashing unlock`/`oem unlock`/MTK en el root.
7. ✅ **Fall back a imagen oficial**: si `dd`/`exec-out` fallan, se lee `ro.build.fingerprint` y se pide al usuario el `init_boot.img` / `boot.img` oficial de esa build; se valida fingerprint antes de continuar.
8. ✅ **Limpieza garantizada (try/finally scope)**: `CleanupScope` en `RootServiceBase` asegura limpieza de `/data/local/tmp/` en **cualquier** salida (éxito, fallo, cancelación) en `MagiskRootAsync` y `FastbootBootAsync`. Elimina llamadas manuales dispersas. Tests: `CleanupScopeTests.cs` (5 tests).
9. ✅ **Descarga Magisk en paralelo**: `MagiskService.DownloadMagiskAsync(CancellationToken)` inicia descarga al inicio del flujo y se `await` en PASO 3; cache de versión (TTL 5 min); evita descargas duplicadas; tests: `MagiskServiceTests.cs` (6 tests).

## Pendientes / conocidos

- Backup de fotos y APK parcial (`Take(50)`, `head`): no es copia del teléfono ni autoriza un wipe.
- Código muerto que **no** hay que recablear al root: `SamsungUnlockFlowAsync`, `AdbExploitRootAsync`, `TemporaryRootAsync`, `KernelSURootAsync`, `CustomRecoveryRootAsync`.

## Reglas al tocar código

- No meter unlock, wipe, Download Mode ni MTK dentro de One-Click, Magisk o Fastboot Boot.
- No flashear si `ParseBootloaderUnlocked` no es `true`, ni imágenes sin magic Android válido o sin parche Magisk (`BootImageValidator`). La imagen oficial de fallback requiere fingerprint verificable coincidente; en otro caso, detenerse.
- No marcar `Success` sin root verificado; `WaitingDevice` no es root completado.
- Batería fail-closed: lectura fiable ≥ 30 % antes de flash (`EnsureMinBatteryAsync`).
- Cancelar mata procesos hijos (MTK) y no deja el teléfono en fastboot sin flashear.
- Serial/rutas: `AdbService.IsValidSerial`, `SanitizeSerialForPath`, `IsValidBlockPath`, `IsValidRemoteFilePath`. Rechazar `..`.
- UI: ADB/fastboot en `Task.Run`; sin `Thread.Sleep` / `.Wait()` en comandos de vista.
- Tests nuevos de política en `PCAndroidRooter.Tests`, sin dispositivo; `dotnet test PCAndroidRooter.sln` en verde.

## Git

- Remoto: `git@github.com:zerumen82/PCAndroidRooter.git`, rama `main`. Sin force-push.
- No commitear `bin/`, `obj/`, `dist/`, `out_exe/`, `mtkclient/`, `backup/` (bin/ y obj/ siguen trackeados de antes: no añadir más binarios).
