# 📱 PCAndroidRooter

**Herramienta de escritorio para Windows que rootea tu Android propio desde el PC.**

[![.NET 9](https://img.shields.io/badge/.NET-9-512BD4?style=for-the-badge&logo=dotnet)](https://dotnet.microsoft.com/)
[![WPF](https://img.shields.io/badge/WPF-Desktop-blue?style=for-the-badge&logo=windows)](https://learn.microsoft.com/es-es/dotnet/desktop/wpf/)
[![MaterialDesign](https://img.shields.io/badge/MaterialDesign-Dark-6200EE?style=for-the-badge)](https://materialdesigninxaml.net/)
[![Version 1.0.5](https://img.shields.io/badge/Version-1.0.5-4CAF50?style=for-the-badge)](https://github.com/zerumen82/PCAndroidRooter/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow?style=for-the-badge)](LICENSE)

---

## 🖼️ Portada / Vista rápida

PCAndroidRooter es una aplicación **WPF (.NET 9)** con interfaz **Material Design oscuro**, diseñada para rootear dispositivos Android **propios** desde un ordenador Windows. Integra ADB, fastboot y Magisk, y permite:

| Acción | Qué hace |
|--------|----------|
| 🔓 **Root automático (One-Click)** | Si el bootloader está cerrado confirmado, avisa antes de desbloquear y formatear; después sigue con Magisk. |
| 🪄 **Root con Magisk** | Parchea `boot` / `init_boot`; prueba `boot` en RAM cuando es posible y graba solo con comprobaciones válidas. |
| ⚡ **Arranque temporal (Fastboot Boot)** | Arranca con Magisk en RAM sin flashear nada. |
| 💾 **Restaurar boot original** | Vuelve al arranque de fábrica si algo falla. |
| 📂 **Backup y restauración** | Copia parcial de apps, fotos y documentos. |

---

## ⚡ Instalación (v1.0.5)

Ejecuta el instalador Windows x64 generado en `out_exe/installer/PCAndroidRooter_Setup_v1.0.5.exe`. Instala para el usuario actual, crea un acceso directo en Inicio y permite crear otro en el Escritorio. Incluye ADB y fastboot 37.0.0; no requiere .NET ni una descarga de herramientas en el primer arranque.

Los logs, backups parciales y sesiones de boot nuevos se guardan bajo `%LocalAppData%\PCAndroidRooter` y permanecen después de desinstalar. El botón **LOGS** abre la carpeta de registros. Si usabas antes el `.exe` portátil, conserva sus archivos anteriores: al usar **Restaurar boot** se migra una sesión válida desde la carpeta del ejecutable o el Escritorio, con la imagen original validada. Los logs y backups antiguos no se importan automáticamente.

---

## 🚀 Uso básico

1. **Conecta el dispositivo** por USB y acepta la clave RSA en la pantalla del teléfono.
2. **Selecciona el dispositivo** en el desplegable de la izquierda.
3. Revisa la información: fabricante, modelo, Android, batería, estado del root y del bootloader.
4. Elige un método en el panel derecho:
   - **ROOTear mi teléfono** (One-Click): flujo completo automático.
   - **Root con Magisk**: mismo recorrido seguro que Root automático; el botón de ejecución da el consentimiento previo.
   - **Arranque Temporal**: prueba sin modificar la partición.
5. **Ejecuta** y sigue la consola de logs. Puedes copiar los logs al portapapeles con el botón **Copiar**.

---

## ⚠️ Advertencias importantes (lea antes de usar)

| Riesgo | Qué significa |
|--------|---------------|
| 🗑️ **Pérdida de datos** | Si el **bootloader está cerrado**, desbloquearlo hace un **factory reset** (borra fotos, apps, cuentas, chats). Ningún backup de esta app lo evita. |
| 🧱 **Riesgo de brick** | Un fallo al flashear el arranque puede dejar el teléfono sin encender. Siempre se guarda una copia del boot original para intentar restaurarlo. |
| 📱 **Backup parcial** | La app solo copia algunos APK, fotos y documentos (límite bajo). **No es una copia completa del teléfono**. |
| 🔒 **Estado desconocido** | Si no se puede confirmar el estado del bootloader, la app **no desbloquea ni flashea**. |

> ✅ **Bootloader ya abierto:** solo se modifica la partición de arranque con Magisk, sin formatear.<br>
> ❌ **Bootloader cerrado:** el root incluye desbloqueo → el teléfono se formatea. La UI avisa una vez antes de empezar.

---

## 🛠️ Tecnologías

- **.NET 9 / WPF** (`net9.0-windows`)
- **MaterialDesignInXaml** + **MaterialDesignColors** (tema oscuro)
- **CommunityToolkit.Mvvm** (patrón MVVM)
- **ADB / fastboot** (comunicación con Android)
- **Magisk** (parcheo de arranque)
- **xUnit** (pruebas unitarias)

---

## 📂 Estructura del repositorio

```
PCAndroidRooter/
├── PCAndroidRooter/          # Aplicación WPF (servicios, viewModels, vistas)
├── PCAndroidRooter.Tests/    # Pruebas xUnit (155 tests, 0 fallidos)
├── PCAndroidRooter.sln       # Solución de Visual Studio
├── AGENTS.md                 # Reglas y arquitectura para agentes de código
├── memory.md                 # Historial técnico y decisiones consolidadas
├── README.md                 # Este archivo
├── .gitignore                # Ignora binarios, obj, dist, out_exe, mtkclient, backup
└── Resources/
    └── android_capsule_icon.ico
```

---

## 🧪 Desarrollo

```powershell
# Clonar
git clone git@github.com:zerumen82/PCAndroidRooter.git
cd PCAndroidRooter

# Restaurar, compilar y probar
dotnet restore PCAndroidRooter.sln
dotnet build PCAndroidRooter.sln
dotnet test PCAndroidRooter.sln

# Publicar ejecutable autónomo y construir instalador con Inno Setup 7
.\scripts\build-installer.ps1
```

Los tests deben quedar siempre en verde (**155/155**) antes de cualquier cambio.

---

## 🧑‍💻 Autor

Diego Tomico — [zerumen82](https://github.com/zerumen82)

---

> **Nota:** Este proyecto es para fines educativos y de root de dispositivos propios. El uso es bajo tu propia responsabilidad. El rooting puede anular la garantía y provocar pérdida de datos.
