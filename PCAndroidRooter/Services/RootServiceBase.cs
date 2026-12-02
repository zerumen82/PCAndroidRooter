using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PCAndroidRooter.Models;

namespace PCAndroidRooter.Services;

/// <summary>
/// Base compartida por los servicios del flujo de boot: buffer de log,
/// eventos y helpers de logging. Sin lógica de negocio.
/// Cero cambios de comportamiento respecto al RootService monolítico:
/// mismos formatos de log y mismos eventos.
/// </summary>
public abstract class RootServiceBase
{
    private readonly StringBuilder _logOutput = new();
    private readonly object _logLock = new();

    public event Action<string>? LogUpdated;
    public event Action<RootMethodType, RootMethodStatus>? MethodStatusChanged;

    /// <summary>
    /// Evento para solicitar al usuario la imagen oficial de boot/init_boot
    /// cuando la extracción automática falla. El handler debe devolver la ruta
    /// al archivo .img seleccionado, o null/empty si el usuario cancela.
    /// </summary>
    public event Func<string, CancellationToken, Task<string?>>? RequestOfficialBootImage;

    public string LogOutput
    {
        get { lock (_logLock) { return _logOutput.ToString(); } }
    }

    protected void RaiseMethodStatus(RootMethodType type, RootMethodStatus status) =>
        MethodStatusChanged?.Invoke(type, status);

    protected void Log(string message)
    {
        lock (_logLock)
        {
            _logOutput.AppendLine(message);
        }
        LogUpdated?.Invoke(message);
    }

    protected void LogOk(string message) => Log($"✅ [OK] {message}");
    protected void LogError(string message) => Log($"❌ [ERROR] {message}");
    protected void LogWarning(string message) => Log($"⚠ [AVISO] {message}");

    protected async Task<string?> RequestOfficialBootImageAsync(string fingerprint, CancellationToken ct)
    {
        if (RequestOfficialBootImage == null)
            return null;
        return await RequestOfficialBootImage(fingerprint, ct);
    }

    /// <summary>
    /// Scope de limpieza garantizada para archivos temporales en /data/local/tmp/.
    /// Se dispone automáticamente al salir del bloque using (éxito, fallo, cancelación).
    /// </summary>
    public sealed class CleanupScope : IDisposable
    {
        private readonly string _serial;
        private readonly AdbService _adbService;
        private readonly Action<string> _log;
        private readonly CancellationToken _ct;
        private readonly bool _enabled;
        private bool _disposed;

        public CleanupScope(string serial, AdbService adbService, Action<string> log, CancellationToken ct = default, bool enabled = true)
        {
            _serial = serial;
            _adbService = adbService;
            _log = log;
            _ct = ct;
            _enabled = enabled && !string.IsNullOrEmpty(serial) && adbService != null;

            if (_enabled)
            {
                // Registrar disposal en cancelación
                ct.Register(() => Dispose());
            }
        }

        public void Dispose()
        {
            if (!_enabled || _disposed) return;
            _disposed = true;

            try
            {
                const string cleanupCmd = "rm -rf /data/local/tmp/magisk /data/local/tmp/boot_to_patch.img /data/local/tmp/ramdisk.cpio /data/local/tmp/new-boot.img /data/local/tmp/boot_to_patch.img.bak /data/local/tmp/boot_to_patch.img_tmp 2>/dev/null; echo 'cleanup done'";
                var result = _adbService.Shell(_serial, cleanupCmd, timeoutMs: 15000, ct: _ct);
                if (result.Success)
                {
                    _log?.Invoke($"  🧹 Limpieza temporal completada en dispositivo");
                }
                else
                {
                    _log?.Invoke($"  ⚠ Limpieza temporal parcial: {result.Error ?? result.Output}");
                }
            }
            catch (Exception ex)
            {
                _log?.Invoke($"  ⚠ Error en limpieza temporal (no bloquea): {ex.Message}");
            }
        }
    }
}
