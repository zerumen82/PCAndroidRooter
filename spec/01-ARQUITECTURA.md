# Arquitectura

- Aplicación WPF `net9.0-windows`: `MainWindow.xaml` presenta `MainViewModel`; `AdbService` detecta el teléfono; `RootService` es fachada de `MagiskRootService`, `UnlockDangerService` y `RestoreService`.
- `IUnlockDanger` es la única puerta desde root al desbloqueo. Fastboot Boot no desbloquea. La verificación de root exige `uid=0`.
- Publicación Windows x64 autocontenida en un solo `PCAndroidRooter.exe`. El instalador por usuario empaqueta el ejecutable y los platform-tools ya presentes en `dist/platform-tools` con su `NOTICE.txt`.
- Los archivos de usuario (logs, sesiones de boot y trabajo temporal) se guardan bajo `%LocalAppData%/PCAndroidRooter`; el instalador no los borra. Los binarios instalados residen en `%LocalAppData%/Programs/PCAndroidRooter`.
- El script del instalador vive en el repositorio; los binarios generados van a `out_exe/`, excluido de Git.
