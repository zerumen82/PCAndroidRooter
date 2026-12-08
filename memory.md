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

## Bitácora 2026-12-05 — ejecutable publicado no arrancaba desde el Escritorio

- Evidencia del fallo: eventos `.NET Runtime` 1023 del 04/12 y 05/12 para `C:\Users\INdaHouse\Desktop\PCAndroidRooter.exe`: `The application to execute does not exist: 'C:\Users\INdaHouse\Desktop\PCAndroidRooter.dll'`. El ejecutable copiado medía 156672 bytes y no tenía el DLL junto a él.
- Causa raíz: `dotnet publish --self-contained` producía una carpeta con DLLs; copiar solo el host `.exe` no generaba un ejecutable autónomo.
- Corrección aprobada: `PublishSingleFile=true` e `IncludeNativeLibrariesForSelfExtract=true` en `PCAndroidRooter.csproj`; versión incrementada de 1.0.3 a 1.0.4.
- Verificación real: `dotnet publish PCAndroidRooter/PCAndroidRooter.csproj -c Release -r win-x64 --self-contained -o out_exe/publish_v1.0.4` correcto. La carpeta contiene `PCAndroidRooter.exe` (145943405 bytes) y `.pdb` opcional. Se copió solo el `.exe` a `out_exe/smoke_v1.0.4`, se inició: siguió vivo tras 8 segundos y tenía ventana WPF (`MainWindowHandle=20120958`). Se cerró únicamente ese proceso de prueba.
- `dotnet test PCAndroidRooter.sln --verbosity minimal`: 155 superadas, 0 errores. Un primer intento dentro del sandbox no avanzó y se interrumpió; el intento con acceso a NuGet pasó.
- Revisión `sd-reviewer`: APPROVE, sin cambios en los flujos de root ni riesgos nuevos observados. `git diff --check` terminó sin errores de espacios.
- Se reemplazó `C:\Users\INdaHouse\Desktop\PCAndroidRooter.exe` por el nuevo ejecutable (145943405 bytes). Prueba real desde esa ruta: el proceso siguió vivo tras 8 segundos y tenía ventana WPF (`MainWindowHandle=4010428`); se cerró el proceso de prueba.

## Bitácora 2026-12-06 — instalador 1.0.5, UI y logs

- El usuario aprobó el plan y la instalación de Inno Setup 7; pidió incluir los logs. Se creó `spec/00-PRINCIPIOS.md` a `spec/04-EJERCITO.md` antes de implementar. Inno Setup 7.1.1 quedó instalado; el compilador indicó licencia de uso no comercial.
- Revisión visual inicial (`out_exe/ui_review_2026-12-06.png`): textos españoles corruptos, contraste bajo, versión con hash, estado «Listo» sin teléfono y descarga de ADB fallando al mover archivos entre unidades. Se corrigieron en `MainWindow.xaml`, `MainViewModel.cs`, `DeviceInfo.cs`, `RootMethod.cs`, `AdbService.cs` y `PCAndroidRooter.csproj`. La UI ya no presenta el backup parcial como seguro ni promete recuperación automática.
- La detección visible de root y la verificación del arranque temporal exigen ahora `su -c id` con `uid=0`; tener Magisk instalado o el texto «running as root» no cuenta. Bootloader desconocido se conserva como `null` y se muestra como desconocido. La batería baja se advierte con el umbral compartido de 30 %; no se ejecutó root ni flash.
- Los logs, sesiones, imágenes originales y trabajo Magisk se guardan bajo `%LocalAppData%\PCAndroidRooter`. El botón LOGS abre esa carpeta; «Limpiar vista» no borra archivos. `BootSessionStore` lee sesiones portátiles de la carpeta antigua o del Escritorio, valida serial/ruta/imagen y copia el original válido al directorio nuevo. Los backups antiguos no se importan automáticamente.
- El instalador por usuario (`installer/PCAndroidRooter.iss`, `scripts/build-installer.ps1`) incluye el ejecutable autónomo, platform-tools 37.0.0 y `NOTICE.txt`, con accesos directos y desinstalador. `AppMutex` impide actualizar con la app abierta. Un primer intento de reinstalación falló (código 5) porque `adb.exe` seguía activo tras desinstalar; el log de Inno identificó el bloqueo. `PrepareToInstall` y `[UninstallRun]` detienen ADB antes de reemplazarlo o retirarlo. Reinstalación posterior con ADB activo: código 0, ADB 1→0.
- Verificación real: `dotnet test PCAndroidRooter.sln --no-restore --verbosity minimal` 162/162; `dotnet publish` e ISCC en verde, sin avisos finales; `git diff --check` sin errores. Instalación silenciosa correcta con exe, ADB, fastboot y NOTICE; desinstalación correcta conservando los logs (2→2). Actualización final conservó 3→3 logs. El exe instalado abrió ventana WPF (handle 1707434), versión de archivo 1.0.5.0, y creó logs nuevos (3→5). Captura visual final: `out_exe/ui_final_installed_tester.png`.
- Instalador final: `out_exe/installer/PCAndroidRooter_Setup_v1.0.5.exe`, 50336444 bytes, SHA256 `C4C16953FB6919291E55136A97C38DD5D711291D91535547952F7C279FBCDA98`. Reviewer `APPROVE` tras corregir migración de sesiones; tester independiente `PASS`. No se probó root, flash ni restauración en un teléfono real.
- Puerta de formato: `dotnet format whitespace ... --verify-no-changes` detectó dos líneas en el test nuevo; se aplicó el formato solo a ese archivo y la verificación posterior terminó en verde. La suite final siguió 162/162.

## Bitácora 2026-12-06 — corrección de backup y diagnóstico fastboot (1.0.6)

- Evidencia del usuario: `adb pull` devolvió `1 file pulled, 0 skipped` y la UI lo marcó `[ERROR]`; rutas reales con acentos, `@` y paréntesis se rechazaron. El teléfono salió de ADB hacia bootloader y no apareció en `fastboot devices` durante 30 segundos. En el tramo aportado no hay orden de desbloqueo ni flash. El intento guardó 50 APK, 111 archivos multimedia y 38 documentos, pero sigue siendo parcial y no protege del formateo.
- Causa raíz: `ExecuteBinary` enviaba casi todo stderr a `ErrorReceived`, aunque ADB escribe allí el progreso de transferencias exitosas. La allowlist de `IsValidRemoteFilePath` solo aceptaba ASCII y pocos signos. `GetFastbootDevices` separaba el serial solo por tabulador, de modo que una salida separada por espacios podía omitirse. `GetConnectedDevices` repetía ayuda cada 2 segundos al perder ADB. La consulta de contactos emitía nombres y números a la consola.
- Corrección aprobada: progreso de pull/push distinguido de errores; nombres Unicode y `@()` permitidos sin permitir traversal, comillas ni metacaracteres; parser fastboot acepta espacios/tabulaciones; ayuda de ADB solo una vez por desconexión; fallo fastboot informa que no se envió desbloqueo e indica revisar controlador USB y volver al arranque normal; datos de contactos no se emiten a consola. Versión 1.0.6.
- Pruebas: tests dirigidos fallaron antes del cambio por helpers ausentes y pasaron después (80/80). `dotnet test PCAndroidRooter.sln --no-restore --verbosity minimal`: 173/173. `scripts/build-installer.ps1` publicó el EXE y compiló `out_exe/installer/PCAndroidRooter_Setup_v1.0.6.exe`. Prueba real de arranque del EXE publicado: siguió vivo tras 6 segundos, versión de archivo 1.0.6.0 y ventana WPF con handle 7677156; se cerró solo esa instancia. `git diff --check` terminó sin errores de espacios. `dotnet format whitespace` del test modificado pasó; la verificación de los servicios señaló formato antiguo extendido fuera de esta corrección y no se aplicó un reformato masivo. La primera ejecución de format en sandbox falló por acceso denegado a NamedPipe; fuera del sandbox informó los problemas de formato anteriores.
- Revisión `sd-reviewer`: APPROVE. Verificación independiente `sd-tester`: PASS para el alcance sin teléfono. Instalador SHA256 `663D0A153D09A3DEDC343615362269398F7E77717B6A03581965F0F25C5A96B0`. La detección real en fastboot, el controlador USB y un recorrido de root/flash no se verificaron con teléfono; no declarar resuelto ese tramo. Los logs antiguos pueden contener datos de contactos: tratarlos como sensibles.
- El usuario confirmó que el teléfono volvió a Android y autorizó expresamente instalar 1.0.6. Instalación silenciosa: código 0 y log de Inno con `Installation process succeeded`, sin reinicio de Windows. EXE instalado con FileVersion 1.0.6.0 y hash `05558A255647E210DE1616DF5B997ED8E6D7D5C3A8D50CADDF8EB3DA7048E44C`; acceso de Inicio apunta al EXE instalado y la carpeta de backup del intento sigue presente. Prueba real de arranque desde la instalación: proceso vivo tras 6 segundos y ventana WPF con handle 2891394; se cerró solo la instancia de prueba. No se envió ningún comando de root, unlock ni flash.

## Bitácora 2026-12-06 — guía Root automático 1.0.7

- El usuario pidió conectar el móvil y obtener un recorrido de root intuitivo y lo más automático posible. Aclaró que la app sí mostraba HUAWEI ANE-LX1; faltaba una explicación principal del método y del riesgo. Se aprobó el plan corregido: un botón claro, decisión según estado confirmado, acciones técnicas avanzadas y aviso obligatorio antes de cualquier desbloqueo.
- Se especificó UI-02 antes de implementar. `RootSafetyPolicy.ChooseAutomaticRootAction` decide sin ejecutar comandos según identidad del móvil, `uid=0`, batería fiable, bootloader confirmado y disponibilidad de Heimdall en Samsung. El modelo y fabricante se muestran; la compatibilidad de imagen de ese modelo queda pendiente de validación durante el flujo, sin prometer éxito. La UI presenta un candidato Magisk con bootloader abierto, aviso de borrado con bootloader cerrado, o bloquea la acción cuando falta evidencia. Las acciones técnicas quedaron bajo «Opciones avanzadas».
- `MainViewModel` desactiva el botón y las opciones Root avanzadas en estados bloqueados, limpia datos/recomendaciones al cambiar de móvil o desconectar y evita aplicar lecturas ADB tardías a otro móvil. `UnlockDangerService.UnlockBootloaderAsync` detiene estado desconocido antes del reinicio y evita repetir unlock si ya está abierto. `AdbService` no muestra como error el `su: not found` esperado al comprobar root.
- Tests de política nuevos: primero fallaron por API inexistente, luego pasaron; suite final `dotnet test PCAndroidRooter.sln --no-restore --verbosity minimal -m:1`: 183/183. El primer intento tras cambios quedó esperando nodos MSBuild; se detuvieron solo los procesos de test huérfanos y el verificador de formato antiguo, y el reintento con `-m:1` pasó. `dotnet format whitespace` del test nuevo y `git diff --check` verdes. Publicación e instalador `out_exe/installer/PCAndroidRooter_Setup_v1.0.7.exe` correctos (50345691 bytes, SHA256 `C451143F19E2EA46C221C022B527C647287838175C3EB58F69890D10F5C3F946`). EXE publicado: FileVersion 1.0.7.0.
- Verificación real de UI sin Root: EXE 1.0.7 arrancó con ventana WPF y el HUAWEI conectado. La lectura de accesibilidad confirmó modelo visible, botón «Root automático (BORRA DATOS)» y explicación de que no hay root que conserve datos con bootloader cerrado. Se cerraron solo las instancias de prueba. `sd-reviewer` pidió tres ajustes, se corrigieron y dio APPROVE; `sd-tester` dio PASS. No se comprobó root, flash, desbloqueo ni fastboot real.

## Bitácora 2026-12-06 — botón Root y fallo fastboot (1.0.8)

- El usuario informó que el botón principal de Root aparecía blanco sin letras y que el HUAWEI ANE-LX1 quedaba en «FASTBOOT & RESCUE MODE». En el log de 20:48–20:52, `fastboot devices` no devolvió equipos tras `adb reboot bootloader`; no se envió desbloqueo ni flash. Windows detectó `Fastboot2.0` (`USB\VID_18D1&PID_D00D`) con problema 28, sin servicio ni INF: falta el controlador de fastboot en este PC. La app no puede remediar por sí sola un driver ausente.
- También se comprobó que `OneClickRootAsync` imprimía mensajes falsos de «sin desbloquear» y «no solicita el borrado», aunque el recorrido puede desbloquear y borrar datos con estado cerrado confirmado tras la confirmación previa. Se sustituyeron por mensajes condicionales veraces.
- Corrección aprobada por el usuario: botón principal con Content y plantilla/contraste explícitos también al estar deshabilitado; fallo fastboot explica cómo comprobar el error 28 en Windows, volver a Android con Encendido y no repetir Root hasta detectar fastboot. No se instaló ningún controlador ni se ejecutó Root.
- Verificación: `dotnet test PCAndroidRooter.sln --no-restore --verbosity minimal -m:1` 183/183; `dotnet publish` Release win-x64 correcto; instalador `out_exe/installer/PCAndroidRooter_Setup_v1.0.8.exe` compilado, SHA256 `FB7BE72FE0631CDF8C9C357B3EE572A18205A55F70CD6067320D6DD86A95E7A1`. `git diff --check` verde. `sd-reviewer`: APPROVE estático. `sd-tester`: PASS para botón y mensajes. Prueba real de UI del EXE 1.0.8 con HUAWEI ANE-LX1 conectado: UIAutomation detectó exactamente un botón principal habilitado «Root automático (BORRA DATOS)» y el aviso; la captura `out_exe/ui_button_v1.0.8_tester.png` muestra texto oscuro visible. La captura de ventana oculta mostró un overlay que no se pudo evaluar de forma fiable mediante PrintWindow; no se afirma que su estado sea correcto. No se ejecutó Root. La detección real en fastboot requiere instalar un driver compatible con autorización del usuario.
- El usuario autorizó instalar 1.0.8 y después pidió instalar el controlador. Instalador 1.0.8: código 0, log `Installation process succeeded`, EXE instalado 1.0.8.0, SHA256 `3524707001EC8950893665531CFCD641021FC22C1C08172E3AD315139F8CADD6`; apertura real de su ventana con handle 991470 y proceso vivo, cerrado solo la instancia de prueba. ADB detectó el HUAWEI en Android.
- Se descargó HiSuite 14.0.0.380 desde Huawei; SHA256 `28F0786004358BEAB5DBA1DCA82A734D36BF6A95B5B13F148C5FBF662E0BF7CC` idéntico al publicado por Huawei, firma del EXE válida de Huawei. Se extrajo solo su controlador x64 `hw_goadb.inf`: incluye exactamente `USB\VID_18D1&PID_D00D`; `androidwinusb.cat` tiene firma válida de Microsoft Windows Hardware Compatibility Publisher. No se instaló la aplicación HiSuite completa. `pnputil /add-driver ... /install` sin elevación falló con acceso denegado; con UAC aceptado terminó 0 y Windows publicó `oem407.inf`.
- Verificación real sin Root: `adb reboot bootloader`, `fastboot devices` reconoció `89UDU18423002916` en el sexto sondeo; `fastboot -s 89UDU18423002916 reboot` devolvió OKAY; `adb get-state` devolvió `device` de nuevo tras 9 sondeos. `pnputil /enum-devices /instanceid ... /drivers` mostró coincidencia exacta `USB\VID_18D1&PID_D00D`, `oem407.inf` instalado y firmado. No se ejecutó desbloqueo, borrado ni flash. El teléfono quedó en Android.
- Revisión independiente posterior: `sd-reviewer` APPROVE del origen, hash, firmas e INF; `sd-tester` PASS del instalador 1.0.8, controlador asociado y ADB con el HUAWEI en estado `device`, 183/183. El tester no repitió el reinicio del teléfono; la detección fastboot procede de la prueba real anterior. No se verificó Root.

## Bitácora 2026-12-07 — rechazo de desbloqueo con credencial (1.0.9)

- Evidencia del intento aportado por el usuario: fastboot detectó el HUAWEI ANE-LX1; `oem unlock` respondió `Command not allowed`, `flashing unlock` y `flashing unlock_critical` respondieron `check password failed!`. Después volvió a Android con `ro.boot.vbmeta.device_state=locked` y `ro.boot.flash.locked=1`; no hay root verificado. El backup guardó 50 APK base, 0 medios y 0 documentos, sin datos de apps ni APK divididos. No es una copia que evite o revierta un borrado.
- El usuario aprobó una corrección genérica, no específica de Huawei. Causa: fastboot comunica los rechazos en stderr, pero el flujo solo mostraba stdout vacío; además probaba `unlock_critical` como tercer intento y sugería repetir Root sin resolver el requisito.
- `RootSafetyPolicy.UnlockRequiresCredential` reconoce textos de clave, código o token sin consultar el fabricante. `UnlockDangerService` combina stdout y stderr, detiene la secuencia si aparece ese requisito, conserva el segundo intento estándar solo para otros rechazos, elimina el intento automático de `unlock_critical` y explica que el backup parcial no protege de un borrado. No se instalaron dependencias ni se tocaron los flujos Magisk de bootloader abierto.
- Prueba nueva: falló primero al no existir la política (CS0117) y luego pasó 8/8. Suite completa `dotnet test PCAndroidRooter.sln --no-restore -m:1 --verbosity minimal`: 191/191. `dotnet publish PCAndroidRooter/PCAndroidRooter.csproj -c Release -r win-x64 --self-contained --no-restore -o out_exe/publish_v1.0.9` correcto; EXE de 145951597 bytes, FileVersion 1.0.9.0. `git diff --check` de archivos tocados pasó con Git para Windows; Git de Cygwin falló por Win32 error 5.
- `dotnet format whitespace --verify-no-changes` llegó a ejecutarse fuera del sandbox (dentro falló por NamedPipe), pero señaló formato preexistente en varias zonas de `UnlockDangerService.cs`. No se reformateó el archivo entero para preservar el alcance. `sd-reviewer`: APPROVE tras ajustar en la especificación que la app solicita el reinicio, sin prometer que se complete. `sd-tester`: PASS; repitió la suite sin build (191/191) y abrió el EXE publicado: proceso 9492 vivo tras 6 s, ventana WPF con handle 2491306; cerró solo esa instancia. No se envió ningún comando de desbloqueo ni flash durante esta corrección.

## Bitácora 2026-12-08 — consola tapada y sondeo ADB repetido (1.0.10)

- El usuario informó que el cartel de operación tapaba los logs, `adb devices` parecía repetirse indefinidamente y no quedaba visible el error. El último log disponible (`root_2026-12-07_23-01-32.log`) mostró batería 47 %, rechazo de unlock `check password failed!` a las 23:03:55 y sondeos `adb devices -l` cada dos segundos hasta las 23:24:20. No se verificó root; el sondeo posterior era detección normal, no un root activo.
- Causa UI: el overlay abarcaba las cuatro filas de la ventana, incluida la consola. Causa del ruido: `GetConnectedDevices` pedía salida silenciosa, pero `ExecuteBinary` enviaba `CommandExecuting` de todos modos. Se restringió el overlay a la fila principal y se añadió `reportCommand` para callar solo el sondeo periódico. El resultado fallido repite hasta tres errores registrados por el servicio, sin atribuir una causa definitiva a un error recuperable.
- `dotnet test PCAndroidRooter.sln --no-restore -m:1 --verbosity minimal`: 191/191 tras el ajuste. `sd-reviewer`: APPROVE tras corregir una primera propuesta que atribuía el primer error como causa. No se ejecutó Root, unlock ni flash con un teléfono durante esta corrección.
- `scripts/build-installer.ps1` publicó el EXE 1.0.10 y compiló `out_exe/installer/PCAndroidRooter_Setup_v1.0.10.exe` (50 350 097 bytes, SHA256 `8E31E9C0EAFDB8829515D8555900F37802A75A23FA1C298A891BEF6077F33891`). Prueba real de arranque del EXE publicado: proceso vivo tras 6 segundos, ventana WPF con handle 15608500 y FileVersion 1.0.10.0; se cerró solo esa instancia. La visibilidad durante un Root real sigue pendiente de prueba con teléfono; no se atribuye éxito de root.
- Verificación independiente `sd-tester`: PASS para 191/191 pruebas, artefacto 1.0.10 y criterio LOG-02 por inspección; señaló y se eliminó una sección LOG-02 duplicada en la especificación. No se repitió Root con el teléfono. Commit de código `0192711`, subido a `main`; `code_diff.txt` preexistente queda sin incluir.
- El usuario pidió instalar 1.0.10. Instalador SHA256 `8E31E9C0EAFDB8829515D8555900F37802A75A23FA1C298A891BEF6077F33891`, ejecución silenciosa con código 0 y log `Installation process succeeded`, sin reinicio de Windows. EXE instalado en `%LocalAppData%\Programs\PCAndroidRooter\PCAndroidRooter.exe`: FileVersion 1.0.10.0, SHA256 `492D0F42F70A9CE7CDAFB0E03E642D2BA2AC74DF57C73CECEA8EEA0FEEA54CD0`. Prueba real de arranque: proceso vivo tras 6 segundos y ventana WPF con handle 14362750; se cerró solo esa instancia. Persistían 18 archivos de log. No se ejecutó Root, unlock ni flash.
