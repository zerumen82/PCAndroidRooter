# Requisitos verificables

## INST-01 — Instalador Windows x64

- Instala la versión visible de la app, crea accesos directos y entrada de desinstalación sin requerir administrador.
- Incluye `adb.exe`, `fastboot.exe`, DLLs y `NOTICE.txt` de platform-tools 37.0.0; la app inicia ADB sin descarga en la instalación nueva.
- Instalar, actualizar y desinstalar no borran logs, backups ni sesiones del usuario.
- Si ADB quedó ejecutándose tras cerrar la app, la actualización puede detener ese servidor antes de reemplazar sus archivos; el instalador bloquea cambios mientras la app está abierta.

## UI-01 — Estado y texto veraz

- Los textos españoles se ven sin caracteres corruptos y con contraste legible en tema oscuro.
- Se muestra solo la versión semántica del ensamblado. Sin teléfono, las acciones no indican «Listo».
- Bootloader desconocido se muestra como desconocido; solo estado confirmado permite describirlo como abierto o cerrado.
- La UI muestra root únicamente cuando `su -c id` devuelve `uid=0`; tener Magisk instalado no basta.
- Los mensajes de backup, restauración y ayuda no prometen copia completa ni recuperación automática.

## LOG-01 — Bitácora utilizable

- Los logs y crash logs se escriben en un directorio de usuario, y el botón «LOGS» abre ese mismo directorio.
- La sesión de restauración del boot se conserva en un directorio de usuario entre actualizaciones.
- El registro de prueba de arranque se genera y se puede leer tras instalar.

## ADB-01 — Descarga recuperable

- Si faltan platform-tools, la descarga funciona aunque `%TEMP%` y el destino estén en unidades distintas y no elimina la instalación válida antes de validar el reemplazo.

## UI-02 — Recorrido automático comprensible

- Al conectar un móvil, la pantalla principal muestra fabricante/modelo, estado confirmado del bootloader y el siguiente paso de Root automático sin exigir que el usuario elija un método técnico.
- Bootloader abierto y batería fiable suficiente: propone Magisk e indica que no hace falta desbloquear. Bootloader cerrado confirmado: indica antes del botón que continuar requiere desbloquear y borrar los datos; conserva la confirmación existente. Estado desconocido o batería insuficiente/desconocida: explica el bloqueo y no inicia Root.
- Un teléfono ya rooteado no ofrece volver a rootearlo. Un teléfono desconectado no muestra una recomendación lista para ejecutar.
- Las acciones técnicas permanecen accesibles como opciones avanzadas, fuera del recorrido principal. La recomendación nunca ejecuta comandos por sí misma y no garantiza compatibilidad ni éxito sin verificar boot, parche y `uid=0`.

## UNLOCK-01 — Rechazo de fastboot comprensible

- Si fastboot exige una clave, código o token de desbloqueo, la app lee también stderr, informa del requisito y detiene los intentos de desbloqueo, independientemente del fabricante.
- Si `oem unlock` falla por otra razón, puede probar `flashing unlock`; si este también falla, informa del rechazo y solicita el reinicio a Android. No ejecuta `flashing unlock_critical` automáticamente.
- Tras un rechazo, no invita a repetir Root sin resolver la causa y recuerda que el backup parcial no protege de un borrado.

## LOG-02 — Errores de Root visibles

- Durante Root, el indicador de progreso deja la consola y sus controles accesibles.
- El sondeo periódico `adb devices -l` no llena el registro de comandos.
- Si Root falla, la consola muestra al final los últimos errores registrados en ese intento sin presentar un error recuperable como causa definitiva.

## LOG-02 — Errores de Root visibles

- Durante Root, el indicador de progreso deja la consola y sus controles accesibles.
- El sondeo periódico `adb devices -l` no llena el registro de comandos.
- Si Root falla, la consola muestra al final los últimos errores registrados en ese intento sin presentar un error recuperable como causa definitiva.

## Verificación 2026-12-06

- INST-01: instalador 1.0.5 compilado, instalación y desinstalación reales correctas; logs conservados (2 antes y después). Actualización con ADB activo correcta (1 proceso antes, 0 después; 3 logs antes y después).
- UI-01: captura de la app instalada en `out_exe/ui_final_installed_tester.png`; versión 1.0.5, textos legibles y estado «Sin dispositivo». La política de root y bootloader se comprobó sin flashear.
- LOG-01: apertura real de la app instalada creó logs nuevos bajo `%LocalAppData%/PCAndroidRooter/logs` (3 a 5 archivos); migración de sesión heredada y rechazo de serial o ruta ajena cubiertos por pruebas.
- ADB-01: ZIP válido e inválido cubiertos por tests; la instalación incluye platform-tools 37.0.0 y ADB inició desde la app instalada.
- Suite completa: 162/162; formato de los archivos nuevos y `git diff --check` verdes; reviewer `APPROVE`; tester `PASS`. Root, flash y restauración en dispositivo real no se ejecutaron.

## Verificación 2026-12-06

- INST-01: instalador 1.0.5 compilado, instalación y desinstalación reales correctas; logs conservados (2 antes y después). Actualización con ADB activo correcta (1 proceso antes, 0 después; 3 logs antes y después).
- UI-01: captura de la app instalada en `out_exe/ui_final_installed_tester.png`; versión 1.0.5, textos legibles y estado «Sin dispositivo». La política de root y bootloader se comprobó sin flashear.
- LOG-01: apertura real de la app instalada creó logs nuevos bajo `%LocalAppData%/PCAndroidRooter/logs` (3 a 5 archivos); migración de sesión heredada y rechazo de serial o ruta ajena cubiertos por pruebas.
- ADB-01: ZIP válido e inválido cubiertos por tests; la instalación incluye platform-tools 37.0.0 y ADB inició desde la app instalada.
- Suite completa: 162/162; reviewer `APPROVE`; tester `PASS`. Root, flash y restauración en dispositivo real no se ejecutaron.

## Verificación 2026-12-06 — versión 1.0.6

- El progreso exitoso de `adb pull` y `adb push` se muestra sin `[ERROR]`; los errores reales siguen marcados como errores.
- Se aceptan rutas de backup con letras Unicode, `@` y paréntesis, conservando el rechazo de traversal, comillas y metacaracteres.
- La lista fastboot se interpreta con tabuladores o espacios; si no se detecta el teléfono, la app informa que no envió desbloqueo y orienta sobre el controlador USB y el arranque normal.
- La consulta de contactos guarda el archivo de backup sin imprimir nombres ni números en la consola; la ausencia de ADB no repite el mensaje de ayuda en cada sondeo.
- Suite 173/173, instalador y EXE 1.0.6 generados, prueba de arranque del EXE con ventana WPF, `sd-reviewer` APPROVE y `sd-tester` PASS. La conexión real fastboot sigue pendiente de verificar con el teléfono.
- Instalación 1.0.6 autorizada por el usuario y completada con código 0; el acceso del menú Inicio apunta al EXE 1.0.6.0, el backup anterior sigue presente y la aplicación instalada abrió su ventana WPF. No se ejecutó root ni flash.

## Verificación 2026-12-06 — UI-02, versión 1.0.7

- `RootSafetyPolicy.ChooseAutomaticRootAction` cubre sin teléfono los estados rooteado, bootloader abierto/cerrado/desconocido, batería baja/no fiable, identidad desconocida y Samsung con/sin Heimdall. La UI principal y las acciones Root avanzadas comparten el bloqueo; la acción avanzada de desbloqueo se detiene si el estado es desconocido.
- Suite completa 183/183. `dotnet format whitespace` del test nuevo y `git diff --check` verdes. Publicación e instalador 1.0.7 compilados. `sd-reviewer`: APPROVE; `sd-tester`: PASS para el alcance sin Root.
- Prueba real de UI por accesibilidad desde el EXE 1.0.7 con HUAWEI ANE-LX1 conectado: `ModelShown=True`, `WipeButtonShown=True`, `WipeExplanationShown=True`. No se inició Root, desbloqueo ni flash. La compatibilidad real de imagen y fastboot sigue pendiente del recorrido en dispositivo.

## Verificación 2026-12-06 — botón Root y fastboot, versión 1.0.8

- El botón Root muestra texto oscuro visible tanto habilitado como deshabilitado. Los mensajes de One-Click reconocen que el desbloqueo confirmado puede borrar datos y que el estado desconocido detiene el flujo.
- Cuando no aparece un dispositivo en fastboot, la app informa que no envió desbloqueo, orienta sobre el error 28 del controlador en Windows y explica cómo volver a Android sin seleccionar Unlock.
- Suite 183/183 y publicación/instalador 1.0.8 correctos; `sd-reviewer` APPROVE y `sd-tester` PASS del alcance. Captura visual del EXE publicado confirma texto visible del botón con HUAWEI ANE-LX1.
- Con autorización posterior del usuario se instaló 1.0.8, se comprobó el arranque real del EXE y se instaló el controlador fastboot firmado extraído del paquete oficial Huawei. `fastboot devices` reconoció el serial del HUAWEI; `fastboot reboot` y luego ADB confirmaron el retorno a Android. No se envió desbloqueo ni flash.
