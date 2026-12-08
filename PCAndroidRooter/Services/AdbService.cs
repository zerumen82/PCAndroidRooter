 using System;
 using System.Collections.Generic;
 using System.ComponentModel;
 using System.Diagnostics;
 using System.IO;
 using System.IO.Compression;
 using System.Linq;
 using System.Net.Http;
 using System.Text;
 using System.Text.RegularExpressions;
 using System.Windows;
 using PCAndroidRooter.Models;

namespace PCAndroidRooter.Services;

 public class AdbService : IDisposable
{
    private string _adbPath;
    private string _fastbootPath;
    private readonly HttpClient _httpClient;
    private bool _disposed;
    private const string AdbUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";

    // Allowlist regex for serial numbers — only alphanumeric, dots, hyphens, colons, underscores
    private static readonly Regex ValidSerialRegex = new(@"^[a-zA-Z0-9\.\-_:]+$", RegexOptions.Compiled);
    // Allowlist regex for block device paths (nested by-name/bootdevice/platform allowed)
    private static readonly Regex ValidBlockPathRegex = new(
        @"^/dev/block/(?:by-name|bootdevice|platform)(?:/[\w\-\.]+)+$|^/dev/block/[\w\-\.]+$|^/dev/bootimg$",
        RegexOptions.Compiled);
    // Allowlist regex for package names
    private static readonly Regex ValidPackageNameRegex = new(@"^[a-zA-Z0-9._\-]+$", RegexOptions.Compiled);
    // Allowlist regex for general remote file paths (backup/restore): absolute, no shell metacharacters
    // Incluye '~' porque las rutas APK usan /data/app/~~xxxx==/pkg-yy==/base.apk
    private static readonly Regex ValidRemoteFilePathRegex = new(
        @"^/[\p{L}\p{M}\p{N}._\-=/+~ @()]+$",
        RegexOptions.Compiled);
    private static readonly Regex AdbTransferProgressRegex = new(
        @"^(?:[^\r\n]+:\s*)?\d+ files? (?:pulled|pushed), \d+ skipped\.(?:\s.*)?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private int _reportedNoDevices;

    /// <summary>
    /// Valida que un serial number sea seguro para usar en comandos ADB
    /// y como segmento de ruta de backup (rechaza path traversal "..").
    /// </summary>
    public static bool IsValidSerial(string serial) =>
        !string.IsNullOrWhiteSpace(serial) &&
        !serial.Contains("..", StringComparison.Ordinal) &&
        !serial.Contains('\0') &&
        ValidSerialRegex.IsMatch(serial);

    /// <summary>
    /// Serial seguro para usar como nombre de carpeta/archivo en Windows
    /// (reemplaza ':' y otros caracteres inválidos de ruta).
    /// </summary>
    public static string SanitizeSerialForPath(string serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return "unknown";
        var chars = serial.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_');
        var safe = new string(chars.ToArray());
        // Quitar puntos finales (Windows rechaza "nombre.") y carpeta-travel
        safe = safe.TrimEnd('.');
        if (safe.Length == 0 || safe == "." || safe == ".." ||
            safe.Contains("..", StringComparison.Ordinal))
            return "unknown";
        return safe;
    }

    /// <summary>
    /// Valida que un path de partición sea seguro para usar en comandos shell.
    /// Rechaza path traversal (..) y caracteres no permitidos.
    /// </summary>
    public static bool IsValidBlockPath(string path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !path.Contains("..", StringComparison.Ordinal) &&
        !path.Contains('\0') &&
        (ValidBlockPathRegex.IsMatch(path) || path.StartsWith("/data/local/tmp/", StringComparison.Ordinal));

    /// <summary>
    /// Valida una ruta remota absoluta para adb pull/push (backup/restore).
    /// Permite /data/app, /sdcard, /dev/block, etc. Rechaza path traversal,
    /// bytes nulos y metacaracteres de shell (; $ ` | & etc).
    /// </summary>
    public static bool IsValidRemoteFilePath(string path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !path.Contains("..", StringComparison.Ordinal) &&
        !path.Contains('\0') &&
        path.StartsWith("/", StringComparison.Ordinal) &&
        ValidRemoteFilePathRegex.IsMatch(path);

    internal static bool IsAdbTransferProgress(string line) =>
        AdbTransferProgressRegex.IsMatch(StripAnsi(line).Trim());

    internal static string? ParseFastbootDeviceLine(string line)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts[1] == "fastboot" &&
            (parts[0] == "?" || IsValidSerial(parts[0])) ? parts[0] : null;
    }

    /// <summary>
    /// Valida que un nombre de paquete Android sea seguro para usar en comandos shell.
    /// </summary>
    public static bool IsValidPackageName(string packageName) =>
        !string.IsNullOrWhiteSpace(packageName) && ValidPackageNameRegex.IsMatch(packageName);

    /// <summary>
    /// Valida que un filename sea seguro para operaciones de backup (sin path traversal).
    /// </summary>
    public static string SanitizeFileName(string fileName)
    {
        // Remove path separators and null bytes
        var sanitized = Path.GetFileName(fileName);
        if (string.IsNullOrEmpty(sanitized)) return "unknown";
        // Keep only safe characters
        return Regex.Replace(sanitized, @"[^a-zA-Z0-9\._\-]", "_");
    }

    /// <summary>
    /// Guard that throws if serial is not valid. Used before building ADB commands.
    /// </summary>
    private static void GuardValidSerial(string serial)
    {
        if (!IsValidSerial(serial))
            throw new ArgumentException($"Serial number inválido o potencialmente malicioso: '{serial}'");
    }

    public event Action<string>? OutputReceived;
    public event Action<string>? ErrorReceived;
    public event Action<double>? DownloadProgress;
    public event Action<string>? CommandExecuting;

    public AdbService()
    {
        var baseDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "platform-tools");
        _adbPath = Path.Combine(baseDir, "adb.exe");
        _fastbootPath = Path.Combine(baseDir, "fastboot.exe");
        _httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    public bool AdbExists => File.Exists(_adbPath);

    public async Task<bool> InitializeAsync()
    {
        if (!AdbExists)
        {
            await DownloadPlatformToolsAsync();
        }

        if (AdbExists)
        {
            var result = await Task.Run(() => ExecuteAdb("start-server", dispatchOutput: false, timeoutMs: 10000));
            if (!result.Success)
            {
                ErrorReceived?.Invoke($"Error al iniciar ADB server: {result.Error}");
                return false;
            }

            // Verificar que ADB realmente funciona
            await Task.Delay(500);
            var checkResult = await Task.Run(() => ExecuteAdb("devices", dispatchOutput: false, timeoutMs: 5000));
            if (!checkResult.Success)
            {
                ErrorReceived?.Invoke($"ADB no responde después de iniciar: {checkResult.Error}");
                KillAdb();
                return false;
            }
        }
        else
        {
            ErrorReceived?.Invoke("ADB no encontrado después de la descarga.");
            return false;
        }

        return true;
    }

    private async Task DownloadPlatformToolsAsync()
    {
        OutputReceived?.Invoke("Descargando platform-tools de Android...");

        var extractDir = Path.GetDirectoryName(_adbPath)!;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            var tempZip = Path.Combine(Path.GetTempPath(), $"platform-tools-{Guid.NewGuid():N}.zip");
            try
            {
                using var response = await _httpClient.GetAsync(AdbUrl, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength ?? -1;
                using var stream = await response.Content.ReadAsStreamAsync();

                {
                    using var fileStream = File.Create(tempZip);
                    var buffer = new byte[8192];
                    long readBytes = 0;
                    int bytesRead;
                    while ((bytesRead = await stream.ReadAsync(buffer)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead));
                        readBytes += bytesRead;
                        if (totalBytes > 0)
                            DownloadProgress?.Invoke((double)readBytes / totalBytes);
                    }

                    // Validar que la descarga estuvo completa
                    if (totalBytes > 0 && readBytes != totalBytes)
                        throw new IOException($"Descarga incompleta: {readBytes}/{totalBytes} bytes.");
                    if (readBytes == 0)
                        throw new IOException("El ZIP descargado está vacío.");
                }

                // platform-tools-latest is a rolling URL: hash changes every release.
                // Integrity comes from HTTPS/TLS to dl.google.com; log hash for audit only.
                var downloadedHash = CalculateFileSha256(tempZip);
                OutputReceived?.Invoke($"  SHA256 del ZIP: {downloadedHash}");

                OutputReceived?.Invoke("Extrayendo platform-tools...");

                InstallPlatformToolsArchive(tempZip, extractDir);
                _adbPath = Path.Combine(extractDir, "adb.exe");
                _fastbootPath = Path.Combine(extractDir, "fastboot.exe");
                OutputReceived?.Invoke("Platform-tools instalados correctamente.");
                return;
            }
            catch (Exception ex)
            {
                ErrorReceived?.Invoke($"Intento {attempt + 1} falló: {ex.Message}");
                if (attempt == 2)
                {
                    ErrorReceived?.Invoke("No se pudieron descargar los platform-tools después de 3 intentos.");
                    throw;
                }
                await Task.Delay(1000);
            }
            finally
            {
                if (File.Exists(tempZip))
                {
                    try { File.Delete(tempZip); } catch { }
                }
            }
        }
    }

    /// <summary>Valida el ZIP y reemplaza las herramientas sin cruzar unidades ni perder la copia anterior.</summary>
    internal static void InstallPlatformToolsArchive(string zipPath, string destination)
    {
        var target = Path.GetFullPath(destination);
        var parent = Path.GetDirectoryName(target) ?? throw new InvalidDataException("Ruta de platform-tools inválida.");
        Directory.CreateDirectory(parent);
        var stagingRoot = Path.Combine(parent, $".pt-staging-{Guid.NewGuid():N}");
        var previous = Path.Combine(parent, $".pt-previous-{Guid.NewGuid():N}");

        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                if (zip.Entries.Count == 0)
                    throw new InvalidDataException("El ZIP está vacío.");
            }
            ZipFile.ExtractToDirectory(zipPath, stagingRoot);
            var stagedTools = Path.Combine(stagingRoot, "platform-tools");
            if (!File.Exists(Path.Combine(stagedTools, "adb.exe")) ||
                !File.Exists(Path.Combine(stagedTools, "fastboot.exe")))
                throw new InvalidDataException("El ZIP no contiene platform-tools/adb.exe y fastboot.exe.");

            var hadPrevious = Directory.Exists(target);
            if (hadPrevious) Directory.Move(target, previous);
            try
            {
                Directory.Move(stagedTools, target);
            }
            catch
            {
                if (hadPrevious && !Directory.Exists(target))
                    Directory.Move(previous, target);
                throw;
            }

            if (hadPrevious)
            {
                try { Directory.Delete(previous, recursive: true); }
                catch { /* la instalación válida ya está activa; conservar la copia antigua */ }
            }
        }
        finally
        {
            if (Directory.Exists(stagingRoot))
            {
                try { Directory.Delete(stagingRoot, recursive: true); }
                catch { /* staging no activo; no ocultar el error principal */ }
            }
        }
    }

    private static string CalculateFileSha256(string filePath)
    {
        using var sha256 = System.Security.Cryptography.SHA256.Create();
        using var stream = File.OpenRead(filePath);
        var hash = sha256.ComputeHash(stream);
        return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
    }

    public AdbCommandResult ExecuteAdb(string arguments, bool dispatchOutput = true, CancellationToken ct = default, int timeoutMs = 15000, bool reportCommand = true)
    {
        return ExecuteBinary(_adbPath, arguments, dispatchOutput, ct, timeoutMs: timeoutMs, reportCommand: reportCommand);
    }

     public AdbCommandResult ExecuteFastboot(string arguments, bool dispatchOutput = true, CancellationToken ct = default, int timeoutMs = 15000)
     {
         return ExecuteBinary(_fastbootPath, arguments, dispatchOutput, ct, Encoding.UTF8, timeoutMs);
     }

     private AdbCommandResult ExecuteBinary(string binaryPath, string arguments, bool dispatchOutput = true, CancellationToken ct = default, Encoding? outputEncoding = null, int timeoutMs = 15000, bool reportCommand = true)
     {
         var result = new AdbCommandResult();

         // Guard: validate serial from arguments before executing
         var serialMatch = Regex.Match(arguments, @"-s\s+(\S+)");
         if (serialMatch.Success)
         {
             var serial = serialMatch.Groups[1].Value;
             GuardValidSerial(serial);
         }

         var binaryName = Path.GetFileNameWithoutExtension(binaryPath);
         if (reportCommand)
             CommandExecuting?.Invoke($"> {binaryName} {arguments}");

         try
         {
            if (ct.IsCancellationRequested)
            {
                result.Success = false;
                result.Error = "Operación cancelada";
                return result;
            }

             var psi = new ProcessStartInfo
             {
                 FileName = binaryPath,
                 Arguments = arguments,
                 UseShellExecute = false,
                 CreateNoWindow = true,
                 RedirectStandardOutput = true,
                 RedirectStandardError = true,
                 StandardOutputEncoding = outputEncoding ?? Encoding.UTF8,
                 StandardErrorEncoding = outputEncoding ?? Encoding.UTF8
             };

            using var process = Process.Start(psi);
            if (process == null)
            {
                result.Success = false;
                result.Error = "No se pudo iniciar el proceso";
                return result;
            }

            var output = new StringBuilder();
            var error = new StringBuilder();

            using var outputWaitHandle = new AutoResetEvent(false);
            using var errorWaitHandle = new AutoResetEvent(false);

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null) outputWaitHandle.Set();
                else
                {
                    output.AppendLine(e.Data);
                    if (dispatchOutput)
                        Application.Current?.Dispatcher.InvokeAsync(() => OutputReceived?.Invoke(e.Data));
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null) errorWaitHandle.Set();
                else
                {
                    var clean = StripAnsi(e.Data);
                    error.AppendLine(e.Data);
                    if (dispatchOutput)
                    {
                        if (clean.StartsWith("* daemon not running; starting now at tcp:", StringComparison.Ordinal) ||
                            clean.StartsWith("* daemon started successfully", StringComparison.Ordinal) ||
                            clean.StartsWith("daemon started successfully", StringComparison.Ordinal))
                            Application.Current?.Dispatcher.InvokeAsync(() => OutputReceived?.Invoke(e.Data));
                        else if (IsAdbTransferProgress(clean))
                            Application.Current?.Dispatcher.InvokeAsync(() => OutputReceived?.Invoke(clean));
                        else
                            Application.Current?.Dispatcher.InvokeAsync(() => ErrorReceived?.Invoke(e.Data));
                    }
                }
            };

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            var timeoutStr = timeoutMs >= 60000 ? $"{timeoutMs / 1000}s" : $"{timeoutMs}ms";
            if (!process.WaitForExit(timeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                    // Verify process actually died
                    if (!process.WaitForExit(3000))
                    {
                        result.Success = false;
                        result.Error = $"El proceso no pudo ser terminado ({binaryName})";
                        return result;
                    }
                }
                catch (InvalidOperationException) { } // Already exited
                catch { }
                result.Success = false;
                result.Error = $"El comando excedió el tiempo límite ({timeoutStr})";
                return result;
            }

            outputWaitHandle.WaitOne(5000);
            errorWaitHandle.WaitOne(5000);

            result.Success = process.ExitCode == 0;
            result.Output = output.ToString().TrimEnd();
            result.Error = error.ToString().TrimEnd();
            result.ExitCode = process.ExitCode;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Error = ex.Message;
        }

        return result;
    }

    // Elimina códigos de escape ANSI (colores, negrita, etc.) de la salida de procesos
    private static string StripAnsi(string input)
    {
        return Regex.Replace(input, @"\x1B\[[0-9;]*[mK]", string.Empty);
    }

    public List<string> GetConnectedDevices()
     {
         var result = ExecuteAdb("devices -l", dispatchOutput: false, timeoutMs: 5000, reportCommand: false);
         if (!result.Success)
         {
             Debug.WriteLine($"[ADB] devices -l falló: {result.Error}");
             return new List<string>();
         }

         var devices = new List<string>();
         var lines = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
         bool foundUnauthorized = false;
         bool foundOffline = false;

        foreach (var line in lines.Skip(1))
        {
            var trimmed = line.Trim();
            var parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;

            var state = parts[1].TrimEnd('\r');
            var serial = parts[0];

            if (state == "unauthorized")
            {
                foundUnauthorized = true;
                continue;
            }
            if (state == "offline")
            {
                foundOffline = true;
                continue;
            }
            if (state == "device")
            {
                if (!string.IsNullOrEmpty(serial))
                    devices.Add(serial);
            }
        }

        if (foundUnauthorized && devices.Count == 0)
            OutputReceived?.Invoke("⚠ Dispositivo detectado pero NO AUTORIZADO. Revisa la pantalla del teléfono y acepta la solicitud de depuración USB.");
        if (foundOffline && devices.Count == 0)
            OutputReceived?.Invoke("⚠ Dispositivo detectado pero OFFLINE. Prueba a reconectar el cable USB.");

        var hasEntries = lines.Length > 1;
        if (devices.Count > 0)
            Interlocked.Exchange(ref _reportedNoDevices, 0);
        if (!hasEntries && !foundUnauthorized && !foundOffline &&
            Interlocked.Exchange(ref _reportedNoDevices, 1) == 0)
        {
            OutputReceived?.Invoke("ℹ No se detectan dispositivos. Asegúrate de:");
            OutputReceived?.Invoke("   1. Depuración USB activada en Opciones de desarrollador");
            OutputReceived?.Invoke("   2. Aceptar la huella RSA en la pantalla del teléfono");
            OutputReceived?.Invoke("   3. Tener el driver USB del fabricante instalado en el PC");
            OutputReceived?.Invoke("   4. Probar con otro cable USB o puerto USB 2.0");
        }

        return devices;
    }

    public List<string> GetFastbootDevices()
    {
        var result = ExecuteFastboot("devices", dispatchOutput: false, timeoutMs: 5000);
        if (!result.Success) return new List<string>();

        var devices = new List<string>();
        var lines = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var serial = ParseFastbootDeviceLine(line);
            if (serial != null)
                devices.Add(serial);
        }

        return devices;
    }

    public async Task<DeviceInfo?> GetDeviceInfoAsync(string serial)
    {
        var info = new DeviceInfo { Serial = serial, ConnectionStatus = "Conectado" };

        var props = new Dictionary<string, Action<string, DeviceInfo>>
        {
            ["ro.product.model"] = (v, d) => d.Model = v,
            ["ro.product.manufacturer"] = (v, d) => d.Manufacturer = v,
            ["ro.build.version.release"] = (v, d) => d.AndroidVersion = v,
            ["ro.build.display.id"] = (v, d) => d.BuildNumber = v,
            ["ro.product.name"] = (v, d) => d.ProductName = v,
            ["ro.build.version.security_patch"] = (v, d) => d.SecurityPatch = v,
            ["ro.product.cpu.abi"] = (v, d) => d.Abi = v,
        };

        foreach (var (prop, setter) in props)
        {
            var result = await Task.Run(() =>
                ExecuteAdb($"-s {serial} shell getprop {prop}"));
            if (result.Success && !string.IsNullOrWhiteSpace(result.Output))
                setter(result.Output.Trim(), info);
        }

        var batteryResult = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell dumpsys battery"));
        if (batteryResult.Success)
        {
            foreach (var line in batteryResult.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Trim().StartsWith("level:", StringComparison.OrdinalIgnoreCase))
                {
                    var match = Regex.Match(line, @"\d+");
                    if (match.Success) info.BatteryLevel = $"{match.Value}%";
                    break;
                }
            }
        }

        // La presencia del paquete Magisk o del binario su no demuestra root.
        // En un móvil sin root, "su: not found" es un resultado esperado de la
        // comprobación y no un fallo de conexión que deba alarmar en la consola.
        var suTest = await Task.Run(() => ExecuteAdb($"-s {serial} shell su -c id", dispatchOutput: false));
        info.IsRooted = suTest.Success && RootSafetyPolicy.OutputShowsRootUid(suTest.Output);

        // No usar sys.oem_unlock_allowed: es el toggle de desarrollador, no el
        // bootloader. Confundirlos hacía que el root borrara el teléfono sin aviso.
        var vbmeta = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell getprop ro.boot.vbmeta.device_state"));
        var flashLocked = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell getprop ro.boot.flash.locked"));
        var verifiedBoot = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell getprop ro.boot.verifiedbootstate"));
        var otherLocked = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell getprop ro.boot.other.locked"));
        info.BootloaderUnlocked = RootSafetyPolicy.InterpretBootloaderState(
            vbmeta.Success ? vbmeta.Output : null,
            flashLocked.Success ? flashLocked.Output : null,
            verifiedBoot.Success ? verifiedBoot.Output : null,
            otherLocked.Success ? otherLocked.Output : null);

        var ramResult = await Task.Run(() =>
                ExecuteAdb($"-s {serial} shell cat /proc/meminfo"));
            if (ramResult.Success)
            {
                foreach (var line in ramResult.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.Trim().StartsWith("MemTotal:", StringComparison.OrdinalIgnoreCase))
                    {
                        var match = Regex.Match(line, @"\d+");
                        if (match.Success && long.TryParse(match.Value, out var kb))
                            info.TotalRam = kb / 1024;
                        break;
                    }
                }
            }

            info.IsMediaTek = await DetectIsMediaTekAsync(serial);

            var bootmode = await Task.Run(() =>
                ExecuteAdb($"-s {serial} shell getprop ro.bootmode", dispatchOutput: false, timeoutMs: 5000));
            var mode = bootmode.Success ? bootmode.Output.Trim().ToLowerInvariant() : "";
            info.IsRecovery = mode is "recovery" or "recovery2";
            info.IsFastboot = mode is "bootloader" or "fastboot";

            return info;
        }

        /// <summary>
        /// Detects MediaTek SoC from board/hardware props (not ABI — ABI is arm64 on almost every phone).
        /// </summary>
        public async Task<bool> DetectIsMediaTekAsync(string serial)
        {
            GuardValidSerial(serial);
            var props = new[] { "ro.board.platform", "ro.hardware", "ro.mediatek.platform", "ro.product.board" };
            foreach (var prop in props)
            {
                var result = await Task.Run(() =>
                    ExecuteAdb($"-s {serial} shell getprop {prop}", dispatchOutput: false, timeoutMs: 5000));
                if (!result.Success) continue;
                var v = result.Output.Trim().ToLowerInvariant();
                if (v.Contains("mediatek") || v.Contains("mt6") || v.Contains("mt8") ||
                    Regex.IsMatch(v, @"^mt\d{4}"))
                    return true;
            }
            return false;
        }

    public async Task<BootPartitionInfo?> FindBootPartitionAsync(string serial, CancellationToken ct = default)
    {
        GuardValidSerial(serial);
        var slot = BootImageValidator.DetectActiveBootSlot(serial, cmd =>
        {
            var r = Shell(serial, cmd);
            return (r.Success, r.Output);
        });

        foreach (var dir in new[] { "/dev/block/by-name", "/dev/block/bootdevice/by-name" })
        {
            ct.ThrowIfCancellationRequested();
            var listed = await ListBootNamesAsync(serial, dir, ct);
            var chosen = RootSafetyPolicy.ChooseBootPartition(listed, slot);
            if (chosen == null) continue;

            var path = $"{dir}/{chosen}";
            if (!IsValidBlockPath(path)) continue;
            var info = await DescribeBlockAsync(serial, path, chosen, ct);
            if (info != null) return info;
        }

        OutputReceived?.Invoke("No se encontró init_boot ni boot.");
        return null;
    }

    private async Task<HashSet<string>> ListBootNamesAsync(string serial, string dir, CancellationToken ct)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var ls = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell ls {dir}", ct: ct, timeoutMs: 8000), ct);
        if (!ls.Success) return names;
        foreach (var line in ls.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = line.Trim();
            if (RootSafetyPolicy.IsFlashableBootPartition(name))
                names.Add(name);
        }
        return names;
    }

    private async Task<BootPartitionInfo?> DescribeBlockAsync(string serial, string path, string fastbootName, CancellationToken ct)
    {
        var check = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell ls -l {path}", ct: ct, timeoutMs: 8000), ct);
        if (!check.Success || check.Output.Contains("No such file")) return null;
        var sizeResult = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell wc -c < {path}", ct: ct, timeoutMs: 8000), ct);
        long.TryParse(sizeResult.Output.Trim(), out var size);
        return new BootPartitionInfo
        {
            Path = path,
            Size = size,
            Accessible = true,
            BlockDevice = path,
            FastbootPartition = fastbootName
        };
    }

    public async Task<BootImageExtractResult> ExtractBootImgAsync(string serial, BootPartitionInfo partition, string outputPath, CancellationToken ct = default)
    {
        OutputReceived?.Invoke($"Extrayendo boot.img desde {partition.Path} ({partition.Size / 1024 / 1024} MB)...");

        var tempDevicePath = "/data/local/tmp/boot.img";

        var ddResult = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell su -c \"dd if={partition.Path} of={tempDevicePath} bs=1M 2>/dev/null\"", ct: ct, timeoutMs: 120000), ct);

        if (!ddResult.Success && !ct.IsCancellationRequested)
            ddResult = await Task.Run(() =>
                ExecuteAdb($"-s {serial} shell \"dd if={partition.Path} of={tempDevicePath} bs=1M 2>/dev/null\"", ct: ct, timeoutMs: 120000), ct);

        if (ddResult.Success && !ct.IsCancellationRequested)
        {
            var pullResult = await Task.Run(() =>
                ExecuteAdb($"-s {serial} pull {tempDevicePath} \"{outputPath}\"", ct: ct, timeoutMs: 120000), ct);
            await Task.Run(() => ExecuteAdb($"-s {serial} shell \"rm -f {tempDevicePath}\"", timeoutMs: 15000));

            if (pullResult.Success && File.Exists(outputPath))
            {
                var fileInfo = new FileInfo(outputPath);
                OutputReceived?.Invoke($"Boot.img extraído: {outputPath} ({fileInfo.Length / 1024 / 1024} MB)");
                return new BootImageExtractResult { Success = true, OutputPath = outputPath };
            }
        }

        if (ct.IsCancellationRequested)
            return new BootImageExtractResult { Success = false, Error = "Extracción cancelada por el usuario." };

        OutputReceived?.Invoke("Usando método exec-out directo (raw binary)...");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _adbPath,
                Arguments = $"-s {serial} exec-out \"cat {partition.Path}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process == null)
                return new BootImageExtractResult { Success = false, Error = "No se pudo iniciar proceso adb" };

            using var outputFile = File.Create(outputPath);
            // Leer stdout y stderr EN PARALELO: si stderr llena su buffer (4KB)
            // mientras leemos solo stdout, el proceso se bloquea y el pull cuelga.
            var stdoutTask = process.StandardOutput.BaseStream.CopyToAsync(outputFile, 81920, ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await Task.WhenAll(stdoutTask, stderrTask);
            if (!process.WaitForExit(120000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
            }

            var error = stderrTask.Result;

            if (process.ExitCode == 0 && new FileInfo(outputPath).Length > 100000)
            {
                var fileInfo = new FileInfo(outputPath);
                OutputReceived?.Invoke($"Boot.img extraído vía exec-out: {outputPath} ({fileInfo.Length / 1024 / 1024} MB)");
                return new BootImageExtractResult { Success = true, OutputPath = outputPath };
            }

            if (!string.IsNullOrEmpty(error))
                OutputReceived?.Invoke($"Error: {error}");
        }
        catch (OperationCanceledException)
        {
            OutputReceived?.Invoke("Extracción cancelada por el usuario.");
            return new BootImageExtractResult { Success = false, Error = "Extracción cancelada por el usuario." };
        }
        catch (Exception ex)
        {
            OutputReceived?.Invoke($"Error en exec-out: {ex.Message}");
        }

        // Ambos métodos fallaron: obtener fingerprint para solicitar imagen oficial
        OutputReceived?.Invoke("ERROR: No se pudo extraer boot.img (dd y exec-out fallaron).");
        OutputReceived?.Invoke("El dispositivo puede tener el bootloader bloqueado o partición no legible.");

        var fpResult = await Task.Run(() =>
            ExecuteAdb($"-s {serial} shell getprop ro.build.fingerprint", ct: ct, timeoutMs: 8000), ct);
        var fingerprint = fpResult.Success ? fpResult.Output.Trim() : string.Empty;

        if (!string.IsNullOrEmpty(fingerprint))
        {
            OutputReceived?.Invoke($"Build fingerprint detectado: {fingerprint}");
            OutputReceived?.Invoke("Se requiere el archivo init_boot.img / boot.img oficial de ESA MISMA BUILD.");
        }

        return new BootImageExtractResult
        {
            Success = false,
            RequiresOfficialImage = true,
            Fingerprint = fingerprint,
            Error = "Extracción falló; se necesita imagen oficial del mismo build"
        };
    }

    public AdbCommandResult PushFile(string serial, string localPath, string remotePath, int timeoutMs = 120000)
    {
        GuardValidSerial(serial);
        if (!IsValidRemoteFilePath(remotePath))
        {
            OutputReceived?.Invoke($"ERROR: Path remoto inválido: {remotePath}");
            return new AdbCommandResult { Success = false, Error = "Path remoto no permitido" };
        }
        return ExecuteAdb($"-s {serial} push \"{localPath}\" \"{remotePath}\"", timeoutMs: timeoutMs);
    }

    public AdbCommandResult PullFile(string serial, string remotePath, string localPath, int timeoutMs = 120000)
    {
        GuardValidSerial(serial);
        if (!IsValidRemoteFilePath(remotePath))
        {
            OutputReceived?.Invoke($"ERROR: Path remoto inválido: {remotePath}");
            return new AdbCommandResult { Success = false, Error = "Path remoto no permitido" };
        }
        return ExecuteAdb($"-s {serial} pull \"{remotePath}\" \"{localPath}\"", timeoutMs: timeoutMs);
    }

    public virtual AdbCommandResult Shell(string serial, string command, int timeoutMs = 15000, CancellationToken ct = default)
    {
        GuardValidSerial(serial);
        return ExecuteAdb($"-s {serial} shell \"{command}\"", ct: ct, timeoutMs: timeoutMs);
    }

    public async Task<bool> ExecuteAdbRawAsync(string serial, string remotePath, string localPath, CancellationToken ct = default)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _adbPath,
                Arguments = $"-s {serial} exec-out \"cat {remotePath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process == null) return false;

            using var outputFile = File.Create(localPath);
            // Paralelo: evitar deadlock si stderr llena su buffer durante el pull
            var stdoutTask = process.StandardOutput.BaseStream.CopyToAsync(outputFile, 81920, ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            await Task.WhenAll(stdoutTask, stderrTask);
            if (!process.WaitForExit(120000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
            }

            var error = stderrTask.Result;

            if (process.ExitCode == 0 && new FileInfo(localPath).Length > 100000)
                return true;

            if (!string.IsNullOrEmpty(error))
                OutputReceived?.Invoke($"Error: {error}");
            return false;
        }
        catch (Exception ex)
        {
            OutputReceived?.Invoke($"Error en exec-out raw: {ex.Message}");
            return false;
        }
    }

    public bool WaitForFastbootDevice(string serial, int timeoutSeconds = 30, CancellationToken ct = default)
    {
        OutputReceived?.Invoke("Esperando dispositivo en modo fastboot...");

        // Matar servidor ADB para evitar que comandos ADB cuelguen mientras el dispositivo está en fastboot
        ExecuteAdb("kill-server", dispatchOutput: false, timeoutMs: 3000);

        for (int i = 0; i < timeoutSeconds; i++)
        {
            if (ct.WaitHandle.WaitOne(1000) || ct.IsCancellationRequested)
            {
                OutputReceived?.Invoke("Espera cancelada por el usuario.");
                return false;
            }
            var devices = GetFastbootDevices();
            if (devices.Contains(serial))
                return true;
            // Algunos bootloaders reportan el serial como "?". Solo aceptarlos si
            // NO hay ningún dispositivo con serial real (evita confundir con otro equipo).
            if (devices.Count > 0 && devices.All(d => d == "?"))
                return true;
        }
        return false;
    }

    public bool FlashBootViaFastboot(string serial, string bootImgPath, string partitionName)
    {
        if (!RootSafetyPolicy.IsFlashableBootPartition(partitionName))
        {
            OutputReceived?.Invoke($"ERROR: Partición no permitida ({partitionName}). Solo boot o init_boot.");
            return false;
        }

        var partition = RootSafetyPolicy.FastbootNameFromBlockPath(partitionName);
        OutputReceived?.Invoke($"Flasheando {partition}: {bootImgPath}");

        if (string.IsNullOrEmpty(serial) || serial == "?")
        {
            OutputReceived?.Invoke("ERROR: No se puede flashear sin serial de dispositivo identificado.");
            return false;
        }

        if (!IsValidSerial(serial))
        {
            OutputReceived?.Invoke("ERROR: Serial de dispositivo inválido.");
            return false;
        }

        if (string.IsNullOrEmpty(bootImgPath) || !File.Exists(bootImgPath))
        {
            OutputReceived?.Invoke("ERROR: La imagen a flashear no existe.");
            return false;
        }

        var target = ResolveFastbootTarget(serial);
        var result = ExecuteFastboot($"-s {target} flash {partition} \"{bootImgPath}\"", timeoutMs: 120000);
        return result.Success;
    }

    /// <summary>Arranque de una sola vez. No escribe la partición. No sirve para init_boot.</summary>
    public bool BootImageViaFastboot(string serial, string bootImgPath)
    {
        if (string.IsNullOrEmpty(serial) || !IsValidSerial(serial))
        {
            OutputReceived?.Invoke("ERROR: Serial de dispositivo inválido.");
            return false;
        }
        if (string.IsNullOrEmpty(bootImgPath) || !File.Exists(bootImgPath))
        {
            OutputReceived?.Invoke("ERROR: La imagen a arrancar no existe.");
            return false;
        }

        var target = ResolveFastbootTarget(serial);
        var result = ExecuteFastboot($"-s {target} boot \"{bootImgPath}\"", timeoutMs: 90000);
        return result.Success;
    }

    /// <summary>
    /// Devuelve el serial a usar con fastboot -s. Si el bootloader reporta "?"
    /// (algunos modelos) y es el único dispositivo, usa "?"; si no, el serial ADB.
    /// </summary>
    public string ResolveFastbootTarget(string serial)
    {
        var fbDevices = GetFastbootDevices();
        if (fbDevices.Contains(serial)) return serial;
        if (fbDevices.Count > 0 && fbDevices.All(d => d == "?")) return "?";
        return serial;
    }

    public bool CheckAdbHealthy()
    {
        var result = ExecuteAdb("devices", dispatchOutput: false, timeoutMs: 5000);
        return result.Success;
    }

    public string? DiagnoseAdbIssue()
    {
        var result = ExecuteAdb("devices", dispatchOutput: false, timeoutMs: 5000);
        if (result.Success)
            return null;

        if (result.Error.Contains("excedió el tiempo", StringComparison.OrdinalIgnoreCase)
            || result.Error.Contains("timeout", StringComparison.OrdinalIgnoreCase))
            return "ADB no responde. El servidor puede estar bloqueado. Usa 'Reiniciar ADB'.";

        if (result.Error.Contains("cannot connect to daemon", StringComparison.OrdinalIgnoreCase))
            return "ADB no pudo conectar con el servidor. Prueba a reiniciar ADB.";

        return $"ADB error: {result.Error}";
    }

    public void KillAdb()
    {
        ExecuteAdb("kill-server", dispatchOutput: false, timeoutMs: 3000);
    }

    public async Task RestartAdbAsync()
    {
        KillAdb();
        await Task.Delay(500);
        await Task.Run(() => ExecuteAdb("start-server", dispatchOutput: false, timeoutMs: 5000));
    }

    public void RestartAdb()
    {
        KillAdb();
        Task.Delay(500).Wait();
        ExecuteAdb("start-server", dispatchOutput: false, timeoutMs: 5000);
    }

    public void RebootToDownload(string serial)
    {
        OutputReceived?.Invoke("Enviando el teléfono a Download Mode (Samsung)...");
        var result = ExecuteAdb($"-s {serial} reboot download", timeoutMs: 8000);
        if (!result.Success)
            OutputReceived?.Invoke("  ADB ya no responde (esperado: el teléfono está entrando en Download Mode).");
    }

    public void RebootToBootloader(string serial)
    {
        OutputReceived?.Invoke("Enviando comando reboot bootloader...");
        var result = ExecuteAdb($"-s {serial} reboot bootloader", timeoutMs: 8000);
        if (!result.Success)
        {
            OutputReceived?.Invoke("  ADB ya no responde (esperado: el dispositivo está reiniciando).");
        }
    }

    public void RebootToRecovery(string serial)
    {
        ExecuteAdb($"-s {serial} reboot recovery");
    }

    public void RebootDevice(string serial)
    {
        ExecuteAdb($"-s {serial} reboot");
    }

    public void FastbootReboot(string serial)
    {
        ExecuteFastboot($"-s {serial} reboot", timeoutMs: 30000);
    }

    public AdbCommandResult CheckBootloaderUnlock(string serial)
    {
        // 1) Si el dispositivo está en Android (ADB): props estándar de estado.
        //    Antes solo se consultaba fastboot → con el device en ADB siempre daba "bloqueado".
        var adbDevices = GetConnectedDevices();
        if (adbDevices.Contains(serial))
        {
            var state = ExecuteAdb($"-s {serial} shell getprop ro.boot.vbmeta.device_state", timeoutMs: 8000);
            var stateVal = state.Success ? state.Output.Trim() : "";
            if (stateVal.Equals("unlocked", StringComparison.OrdinalIgnoreCase))
                return new AdbCommandResult { Success = true, Output = "unlocked: yes (adb ro.boot.vbmeta.device_state=unlocked)" };
            if (stateVal.Equals("locked", StringComparison.OrdinalIgnoreCase))
                return new AdbCommandResult { Success = true, Output = "unlocked: no (adb ro.boot.vbmeta.device_state=locked)" };

            var flashLocked = ExecuteAdb($"-s {serial} shell getprop ro.boot.flash.locked", timeoutMs: 8000);
            var flVal = flashLocked.Success ? flashLocked.Output.Trim() : "";
            if (flVal == "0")
                return new AdbCommandResult { Success = true, Output = "unlocked: yes (adb ro.boot.flash.locked=0)" };
            if (flVal == "1")
                return new AdbCommandResult { Success = true, Output = "unlocked: no (adb ro.boot.flash.locked=1)" };

            var vbs = ExecuteAdb($"-s {serial} shell getprop ro.boot.verifiedbootstate", timeoutMs: 8000);
            var vbsVal = vbs.Success ? vbs.Output.Trim() : "";
            if (vbsVal.Equals("orange", StringComparison.OrdinalIgnoreCase))
                return new AdbCommandResult { Success = true, Output = "unlocked: yes (adb ro.boot.verifiedbootstate=orange)" };
            if (vbsVal.Equals("green", StringComparison.OrdinalIgnoreCase) ||
                vbsVal.Equals("yellow", StringComparison.OrdinalIgnoreCase) ||
                vbsVal.Equals("red", StringComparison.OrdinalIgnoreCase))
                return new AdbCommandResult { Success = true, Output = $"unlocked: no (adb ro.boot.verifiedbootstate={vbsVal})" };

            var other = ExecuteAdb($"-s {serial} shell getprop ro.boot.other.locked", timeoutMs: 8000);
            var otherVal = other.Success ? other.Output.Trim() : "";
            if (otherVal == "0")
                return new AdbCommandResult { Success = true, Output = "unlocked: yes (adb ro.boot.other.locked=0)" };
            if (otherVal == "1")
                return new AdbCommandResult { Success = true, Output = "unlocked: no (adb ro.boot.other.locked=1)" };

            // Device presente en ADB pero sin props diagnósticas → no intentar fastboot (bloquearía 60s).
            // No consultar sys.oem_unlock_allowed: el toggle encendido no es un bootloader desbloqueado.
            return new AdbCommandResult { Success = true, Output = "unlocked: unknown (sin props de bootloader)" };
        }

        // 2) El dispositivo está en fastboot (u otro modo).
        //    Sin '2>/dev/null': fastboot no es un shell y ese token rompe/ignora el comando.
        var result = ExecuteFastboot($"-s {serial} oem device-info", timeoutMs: 30000);
        if (!result.Success || string.IsNullOrWhiteSpace(result.Output))
            result = ExecuteFastboot($"-s {serial} getvar unlocked", timeoutMs: 30000);

        // fastboot escribe getvar/oem info en stderr en muchas versiones → combinar para el caller.
        var combined = $"{result.Output}\n{result.Error}".Trim();
        if (!string.IsNullOrWhiteSpace(combined))
            result.Output = combined;
        return result;
    }

    /// <summary>
    /// Interpreta la salida de CheckBootloaderUnlock (ADB o fastboot).
    /// Devuelve null si el estado es desconocido.
    /// </summary>
    public static bool? ParseBootloaderUnlocked(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var o = output.ToLowerInvariant();

        if (o.Contains("unlocked: yes") || o.Contains("unlocked: true") ||
            o.Contains("device unlocked: true") || o.Contains("device unlocked: yes") ||
            o.Contains("already unlocked") ||
            o.Contains("device_state=unlocked") ||
            o.Contains("verifiedbootstate=orange") ||
            o.Contains("flash.locked=0") ||
            (o.Contains("unlocked!") && !o.Contains("not unlocked")))
            return true;

        if (o.Contains("unlocked: no") || o.Contains("unlocked: false") ||
            o.Contains("device unlocked: false") || o.Contains("device unlocked: no") ||
            o.Contains("device_state=locked") ||
            o.Contains("verifiedbootstate=green") ||
            o.Contains("flash.locked=1") ||
            o.Contains("locked: yes"))
            return false;

        return null;
    }

    public AdbCommandResult InstallApk(string serial, string apkPath)
    {
        return ExecuteAdb($"-s {serial} install -r \"{apkPath}\"", timeoutMs: 60000);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { KillAdb(); } catch { }
        _httpClient?.Dispose();
        GC.SuppressFinalize(this);
    }
}
