using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCAndroidRooter.Models;
using PCAndroidRooter.Services;

namespace PCAndroidRooter.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly AdbService _adbService;
    private readonly MagiskService _magiskService;
    private readonly DeviceDetectionService _detectionService;
    private readonly RootService _rootService;
     private CancellationTokenSource? _rootCts;
    private readonly Queue<string> _recentRootErrors = new();
    private bool _detectionPausedForSamsungUnlock;
    private readonly StringBuilder _logBuilder = new();
    private const int MaxLogLines = 500;
    private int _logLineCount;
    private static readonly string LogDirectory = AppPaths.LogDirectory;
    private static readonly string LogFilePath = Path.Combine(
        LogDirectory, $"root_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
    private static readonly object LogLock = new();

    public MagiskService MagiskService => _magiskService;

    [ObservableProperty]
    private bool _isAdbReady;

    partial void OnIsAdbReadyChanged(bool value) => OnPropertyChanged(nameof(CanStartAutomaticRoot));

    [ObservableProperty]
    private bool _isDeviceConnected;

    partial void OnIsDeviceConnectedChanged(bool value) => OnPropertyChanged(nameof(CanStartAutomaticRoot));

    [ObservableProperty]
    private bool _isRooting;

    partial void OnIsRootingChanged(bool value) => OnPropertyChanged(nameof(CanStartAutomaticRoot));

    [ObservableProperty]
    private AutomaticRootAction _automaticRootDecision = AutomaticRootAction.NoDevice;

    partial void OnAutomaticRootDecisionChanged(AutomaticRootAction value) => OnPropertyChanged(nameof(CanStartAutomaticRoot));

    [ObservableProperty]
    private string _automaticRootHeading = "Conecta un teléfono Android";

    [ObservableProperty]
    private string _automaticRootExplanation = "La app detectará el modelo y comprobará qué paso puede ofrecer.";

    [ObservableProperty]
    private string _automaticRootButtonText = "Root automático";

    public bool CanStartAutomaticRoot => IsAdbReady && IsDeviceConnected && !IsRooting &&
        AutomaticRootDecision is AutomaticRootAction.Magisk or AutomaticRootAction.UnlockThenMagisk;

    [ObservableProperty]
    private string _statusText = "Inicializando...";

    [ObservableProperty]
    private string _appVersion = string.Empty;

    [ObservableProperty]
    private string _selectedSerial = string.Empty;

    partial void OnSelectedSerialChanged(string value)
    {
        if (!string.IsNullOrEmpty(value) && IsDeviceConnected)
        {
            ClearDeviceInfo();
            SetAutomaticRootLoading();
            _ = LoadDeviceInfoAsync(value);
        }
    }

    [ObservableProperty]
    private double _adbProgress;

    [ObservableProperty]
    private string _logText = string.Empty;

    [ObservableProperty]
    private bool _autoScrollLog = true;

    [ObservableProperty]
    private string _deviceModel = "---";

    [ObservableProperty]
    private string _deviceManufacturer = "---";

    [ObservableProperty]
    private string _deviceAndroidVersion = "---";

    [ObservableProperty]
    private string _deviceBuild = "---";

    [ObservableProperty]
    private string _deviceBattery = "---";

    public bool IsBatteryBelowMinimum =>
        int.TryParse(DeviceBattery.Trim().TrimEnd('%'), out var battery) &&
        battery < RootSafetyPolicy.MinimumBatteryPercent;

    partial void OnDeviceBatteryChanged(string value)
    {
        OnPropertyChanged(nameof(IsBatteryBelowMinimum));
        foreach (var method in RootMethods)
            method.IsBatteryBelowMinimum = IsBatteryBelowMinimum;
    }

    [ObservableProperty]
    private string _deviceAbi = "---";

    [ObservableProperty]
    private string _deviceSecurityPatch = "---";

    [ObservableProperty]
    private string _deviceRam = "---";

    [ObservableProperty]
    private bool _isDeviceRooted;

    [ObservableProperty]
    private bool? _bootloaderUnlocked;

    public string BootloaderStateText => BootloaderUnlocked switch
    {
        true => "Desbloqueado",
        false => "Bloqueado",
        null => "Desconocido"
    };

    partial void OnBootloaderUnlockedChanged(bool? value) => OnPropertyChanged(nameof(BootloaderStateText));

    [ObservableProperty]
    private string _connectionStatus = "Desconectado";

    [ObservableProperty]
    private string _backupDirectory = string.Empty;

    public ObservableCollection<string> DeviceList { get; } = new();
    public ObservableCollection<RootMethod> RootMethods { get; } = new();

    public MainViewModel(AdbService adbService, MagiskService magiskService)
    {
        _adbService = adbService;
        _magiskService = magiskService;
        _detectionService = new DeviceDetectionService(adbService);
        _rootService = new RootService(adbService, magiskService);

        InitializeMethods();

        // Leer versión del ensamblado para mostrarla en la UI
        try
        {
            var informationalVersion = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            AppVersion = !string.IsNullOrWhiteSpace(informationalVersion)
                ? informationalVersion.Split('+')[0]
                : Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "Versión desconocida";
        }
        catch
        {
            AppVersion = "Versión desconocida";
        }

        _adbService.OutputReceived += msg => AppendLog(msg);
        _adbService.ErrorReceived += msg => AppendLog($"[ERROR] {msg}");
        _adbService.CommandExecuting += msg => AppendLog(msg);
        _adbService.DownloadProgress += p =>
        {
            Application.Current?.Dispatcher.Invoke(() => AdbProgress = p);
        };

        _detectionService.DevicesUpdated += devices =>
        {
            Application.Current?.Dispatcher.Invoke(() => OnDevicesUpdated(devices));
        };

        _rootService.LogUpdated += msg =>
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                if (IsRooting && (msg.Contains("[ERROR]", StringComparison.Ordinal) ||
                                  msg.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)))
                {
                    _recentRootErrors.Enqueue(msg.Trim());
                    if (_recentRootErrors.Count > 3)
                        _recentRootErrors.Dequeue();
                }
                AppendLog(msg);
            });
        };

        _rootService.MethodStatusChanged += (type, status) =>
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                var method = RootMethods.FirstOrDefault(m => m.Type == type);
                if (method != null) method.Status = status;
            });
        };

        _rootService.RequestOfficialBootImage += async (fingerprint, ct) =>
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null)
                return string.Empty;

            return await dispatcher.InvokeAsync(() => RequestOfficialBootImageFromUser(fingerprint));
        };
    }

    private void InitializeMethods()
    {
        RootMethods.Add(new RootMethod
        {
            Name = "One-Click Root",
            Description = "Ejecuta el recorrido Magisk con las comprobaciones de seguridad",
            FriendlyName = " Root Automático",
            FriendlyDescription = "Si el bootloader está cerrado, lo desbloquea (borra el teléfono) y luego instala Magisk. Si ya está abierto, solo instala Magisk.",
            Type = RootMethodType.OneClickRoot,
            Icon = "\uE73A",
            Difficulty = "Media",
            RiskLevel = "Alto"
        });
        RootMethods.Add(new RootMethod
        {
            Name = "Magisk Patch",
            Description = "Parchea boot.img con Magisk (recomendado)",
            FriendlyName = "Root con Magisk",
            FriendlyDescription = "Igual que el automático: desbloquea si está cerrado (eso borra) y luego graba Magisk.",
            Type = RootMethodType.MagiskPatch,
            Icon = "\uE730",
            Difficulty = "Media",
            RiskLevel = "Alto"
        });
        RootMethods.Add(new RootMethod
        {
            Name = "Desbloquear Bootloader",
            Description = "Desbloquea el bootloader (borra datos)",
            FriendlyName = "Desbloquear Bootloader (BORRA TODO)",
            FriendlyDescription = "NO es root. Formatea el teléfono. El backup automático no recupera apps, cuentas ni chats.",
            Type = RootMethodType.BootloaderUnlock,
            Icon = "\uE785",
            Difficulty = "Media",
            RiskLevel = "Alto",
            IsAdvanced = true
        });
        RootMethods.Add(new RootMethod
        {
            Name = "Fastboot Boot",
            Description = "Arranque temporal sin flashear (requiere bootloader desbloqueado)",
            FriendlyName = "Arranque temporal",
            FriendlyDescription = "Prueba una imagen en RAM sin grabar particiones; requiere bootloader abierto.",
            Type = RootMethodType.FastbootBoot,
            Icon = "\uE7BA",
            Difficulty = "Media",
            RiskLevel = "Bajo",
            IsAdvanced = true
        });
        RootMethods.Add(new RootMethod
        {
            Name = "MTKClient Unlock",
            Description = "Desbloqueo vía bootrom MediaTek (sin toggle OEM)",
            FriendlyName = "Desbloqueo MediaTek (BORRA TODO)",
            FriendlyDescription = "No es root. Formatea el teléfono. El backup automático no guarda tus datos.",
            Type = RootMethodType.MtkClientUnlock,
            Icon = "\uE74C",
            Difficulty = "Avanzado",
            RiskLevel = "Alto",
            IsAdvanced = true
        });

        // Smart recommendation will be set when device is detected
        foreach (var method in RootMethods)
            method.IsDevicePresent = false;
    }

    public async Task InitializeAsync()
    {
        StatusText = "Inicializando ADB...";
        var ok = await _adbService.InitializeAsync();
        if (!ok)
        {
            StatusText = "ERROR: No se pudo inicializar ADB. Revisa la consola.";
            AppendLog("[ERROR FATAL] No se pudo iniciar ADB. Descarga manual: https://developer.android.com/studio/releases/platform-tools");
            return;
        }
        IsAdbReady = true;
        StatusText = "ADB listo. Conecta un dispositivo Android.";
        _detectionService.Start();
    }

    private void OnDevicesUpdated(List<string> devices)
    {
        var previousSerial = SelectedSerial;

        // Reconstruir solo si la membresía cambió — Clear() a secas resetea la
        // selección del ComboBox aunque el mismo serial siga conectado.
        var membershipChanged = devices.Count != DeviceList.Count ||
                                devices.Any(d => !DeviceList.Contains(d));
        if (membershipChanged)
        {
            DeviceList.Clear();
            foreach (var d in devices)
                DeviceList.Add(d);
        }

        IsDeviceConnected = devices.Count > 0;
        foreach (var method in RootMethods)
            method.IsDevicePresent = IsDeviceConnected;

        if (devices.Count > 0 && !devices.Contains(SelectedSerial))
        {
            // El setter OnSelectedSerialChanged lanza la carga de info (una sola vez)
            SelectedSerial = devices[0];
        }

        ConnectionStatus = devices.Count > 0
            ? $"Conectado ({devices.Count} dispositivo{(devices.Count > 1 ? "s" : "")})"
            : "Desconectado";

        if (devices.Count > 0)
        {
            StatusText = "Dispositivo detectado. Cargando información...";
            if (SelectedSerial == previousSerial)
                SetAutomaticRootLoading();
            // Si la selección cambió arriba, el setter ya cargó; no duplicar la carga.
            if (SelectedSerial == previousSerial)
                _ = LoadDeviceInfoAsync(SelectedSerial);
        }
        else
        {
            ClearDeviceInfo();
            ShowAutomaticRootGuidance(null);
            StatusText = "Esperando dispositivo...";
        }
    }

    private async Task LoadDeviceInfoAsync(string serial)
    {
        if (string.IsNullOrEmpty(serial)) return;

        var info = await _adbService.GetDeviceInfoAsync(serial);
        if (!IsDeviceConnected || SelectedSerial != serial) return;
        if (info != null)
        {
            DeviceModel = info.Model;
            DeviceManufacturer = info.Manufacturer;
            DeviceAndroidVersion = info.AndroidVersion;
            DeviceBuild = info.BuildNumber;
            DeviceBattery = info.BatteryLevel;
            DeviceAbi = info.Abi;
            DeviceSecurityPatch = info.SecurityPatch;
            DeviceRam = info.TotalRam > 0 ? $"{info.TotalRam} MB" : "---";
            IsDeviceRooted = info.IsRooted;
            BootloaderUnlocked = info.BootloaderUnlocked;
            AppendLog($"Dispositivo detectado: {info.Manufacturer} {info.Model} (Android {info.AndroidVersion})");
            AppendLog($"Root: {(info.IsRooted ? "✓ CON ROOT" : "✗ Sin root verificado")} | Bootloader: {BootloaderStateText}");
            StatusText = IsDeviceRooted ? "✓ Dispositivo con root detectado" : "Dispositivo listo para rootear";

            // Smart recommendation
            UpdateSmartRecommendation(info);
        }
    }

    private void UpdateSmartRecommendation(DeviceInfo info)
    {
        // Clear all recommendations first
        foreach (var method in RootMethods)
            method.IsRecommended = false;
        ShowAutomaticRootGuidance(info);
        if (AutomaticRootDecision == AutomaticRootAction.Magisk)
            SetRecommended(RootMethodType.OneClickRoot);
    }

    private void SetRecommended(RootMethodType type)
    {
        var method = RootMethods.FirstOrDefault(m => m.Type == type);
        if (method != null)
        {
            method.IsRecommended = true;
        }
    }

    private void SetAutomaticRootLoading()
    {
        foreach (var method in RootMethods)
            method.IsRecommended = false;
        AutomaticRootDecision = AutomaticRootAction.NoDevice;
        AutomaticRootHeading = "Móvil detectado; leyendo datos...";
        AutomaticRootExplanation = "Comprobando modelo, batería, root y bootloader antes de elegir el recorrido.";
        AutomaticRootButtonText = "Comprobando...";
    }

    private void ShowAutomaticRootGuidance(DeviceInfo? info)
    {
        if (info == null)
            foreach (var method in RootMethods)
                method.IsRecommended = false;
        AutomaticRootDecision = RootSafetyPolicy.ChooseAutomaticRootAction(info, MagiskRootService.HeimdallAvailable());
        AutomaticRootHeading = info == null
            ? "Conecta un teléfono Android"
            : $"{info.Manufacturer} {info.Model}";
        AutomaticRootButtonText = AutomaticRootDecision switch
        {
            AutomaticRootAction.Magisk => "Iniciar root automático",
            AutomaticRootAction.UnlockThenMagisk => "Root automático (BORRA DATOS)",
            AutomaticRootAction.AlreadyRooted => "Root ya verificado",
            _ => "Root no disponible"
        };
        AutomaticRootExplanation = AutomaticRootDecision switch
        {
            AutomaticRootAction.NoDevice => "Conecta y autoriza el móvil por USB para comprobar el siguiente paso.",
            AutomaticRootAction.DeviceUnknown => "No se pudo identificar el modelo con seguridad. Revisa la conexión USB y actualiza la detección.",
            AutomaticRootAction.AlreadyRooted => "El móvil ya respondió con uid=0. No hace falta repetir el root.",
            AutomaticRootAction.BatteryUnknown => $"No se puede leer la batería. Se exige al menos {RootSafetyPolicy.MinimumBatteryPercent}% antes de continuar.",
            AutomaticRootAction.BatteryLow => $"Batería {info?.BatteryLevel}: cárgala hasta al menos {RootSafetyPolicy.MinimumBatteryPercent}%.",
            AutomaticRootAction.BootloaderUnknown => "No se pudo confirmar el bootloader. No se desbloquea ni se flashea a ciegas.",
            AutomaticRootAction.MissingSamsungTool => "Este Samsung necesita Heimdall para grabar el arranque. Falta la herramienta; no se inicia Root.",
            AutomaticRootAction.Magisk => "Bootloader abierto: candidato a Magisk. La app comprobará la compatibilidad de la imagen de arranque de este modelo y verificará uid=0. No necesita desbloquear.",
            AutomaticRootAction.UnlockThenMagisk => "Bootloader cerrado: no hay root que conserve los datos. Continuar exige desbloquear y BORRA el teléfono. El soporte de desbloqueo de este modelo se comprobará durante el proceso; puede fallar. El backup parcial no recupera apps, cuentas ni chats.",
            _ => "No hay un recorrido disponible."
        };
        StatusText = AutomaticRootExplanation;
    }

    private void ClearDeviceInfo()
    {
        DeviceModel = "---";
        DeviceManufacturer = "---";
        DeviceAndroidVersion = "---";
        DeviceBuild = "---";
        DeviceBattery = "---";
        DeviceAbi = "---";
        DeviceSecurityPatch = "---";
        DeviceRam = "---";
        IsDeviceRooted = false;
        BootloaderUnlocked = null;
    }

    [RelayCommand]
    private async Task SelectDevice(string serial)
    {
        SelectedSerial = serial;
        await LoadDeviceInfoAsync(serial);
    }

     [RelayCommand]
    private async Task ExecuteRootMethod(RootMethod method)
    {
        if (string.IsNullOrEmpty(SelectedSerial))
        {
            AppendLog("[ERROR] No hay dispositivo seleccionado.");
            return;
        }

        if (IsRooting) return;

        if (!method.IsAvailable || RootSafetyPolicy.IsFakeOrUnsupported(method.Type))
        {
            AppendLog($"'{method.FriendlyName}' no está disponible. No se ha modificado el teléfono.");
            return;
        }

        if ((method.Type is RootMethodType.OneClickRoot or RootMethodType.MagiskPatch) &&
            !CanStartAutomaticRoot)
        {
            AppendLog($"Root detenido: {AutomaticRootExplanation}");
            return;
        }
        if (method.Type == RootMethodType.FastbootBoot && AutomaticRootDecision != AutomaticRootAction.Magisk)
        {
            AppendLog($"Arranque temporal detenido: {AutomaticRootExplanation}");
            return;
        }

        // Cerrado o no confirmado: el root desbloquea, y eso formatea. Un solo aviso.
        bool isOneClick = method.Type == RootMethodType.OneClickRoot;
        var includesUnlock = isOneClick || method.Type == RootMethodType.MagiskPatch;
        if (includesUnlock && BootloaderUnlocked != true)
        {
            var wipe = MessageBox.Show(
                "El bootloader no figura como desbloqueado.\n\n" +
                "Si está cerrado, el root lo desbloquea y ESO BORRA fotos, apps y cuentas. " +
                "El backup no las recupera. En el teléfono hay que confirmar con Volumen+.\n\n" +
                "Si no se puede leer el estado, no se desbloquea.\n\n" +
                "¿Continuar?",
                "El root incluye desbloquear",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (wipe != MessageBoxResult.OK)
            {
                AppendLog("Cancelado. No se ha desbloqueado ni flasheado.");
                return;
            }
        }
        else if (method.Type == RootMethodType.FastbootBoot && BootloaderUnlocked != true)
        {
            MessageBox.Show(
                "El arranque temporal necesita el bootloader ya desbloqueado.\n\n" +
                "No se ha hecho nada. Usa Root automático si aceptas el borrado del desbloqueo.",
                "No se toca el teléfono",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            AppendLog("Arranque temporal cancelado: bootloader no desbloqueado.");
            return;
        }

        var isRootFlow = isOneClick
            || method.Type == RootMethodType.MagiskPatch
            || method.Type == RootMethodType.FastbootBoot;
        if (!isRootFlow)
        {
            var warning = GetRootWarning(method);
            if (!string.IsNullOrEmpty(warning))
            {
                var result = MessageBox.Show(
                    $"{warning}\n\n¿Deseas continuar?",
                    "Aviso",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning);

                if (result != MessageBoxResult.OK)
                {
                    AppendLog("Operación cancelada por el usuario.");
                    return;
                }
            }
        }

        IsRooting = true;
        _recentRootErrors.Clear();
        _rootCts = new CancellationTokenSource();
        _detectionService.Pause();

        try
        {
            // Task.Run: saca el flujo de root (bloqueos sync de adb/fastboot) del hilo UI
            var status = await Task.Run(
                () => _rootService.ExecuteMethodAsync(method, SelectedSerial, _rootCts.Token),
                _rootCts.Token);
            status = await ResolveReadyToCommitAsync(status, SelectedSerial, _rootCts.Token);
            AppendLog($"Método '{method.Name}' finalizado con estado: {status}");
            if (status == RootMethodStatus.Failed)
                AppendRecentRootErrors();
        }
        finally
        {
            _detectionService.Resume();
            IsRooting = false;
            _rootCts?.Dispose();
            _rootCts = null;
        }
    }

    [RelayCommand]
    private async Task OneClickRoot()
    {
        if (string.IsNullOrEmpty(SelectedSerial))
        {
            AppendLog("[ERROR] No hay dispositivo conectado.");
            return;
        }

        if (IsRooting) return;

        if (!CanStartAutomaticRoot)
        {
            AppendLog($"Root automático detenido: {AutomaticRootExplanation}");
            return;
        }

        if (BootloaderUnlocked != true)
        {
            var wipe = MessageBox.Show(
                "El bootloader no figura como desbloqueado.\n\n" +
                "Si está cerrado, primero se desbloquea y ESO BORRA fotos, apps y cuentas. " +
                "El backup no las recupera. Después se instala Magisk solo.\n\n" +
                "En el teléfono confirma con Volumen+ si lo pide. " +
                "Si no se puede leer el estado, no se desbloquea.\n\n" +
                "¿Continuar?",
                "El root incluye desbloquear",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (wipe != MessageBoxResult.OK)
            {
                AppendLog("Cancelado. No se ha desbloqueado ni flasheado.");
                return;
            }
        }

        // Find the OneClickRoot method
        var oneClickMethod = RootMethods.FirstOrDefault(m => m.Type == RootMethodType.OneClickRoot);
        if (oneClickMethod == null) return;

        // Execute directly without any prompt
        IsRooting = true;
        _recentRootErrors.Clear();
        _rootCts = new CancellationTokenSource();
        _detectionService.Pause();

        try
        {
            AppendLog("═══════════════════════════════════════════");
            AppendLog("  INICIANDO ROOT AUTOMÁTICO");
            AppendLog("═══════════════════════════════════════════");
            AppendLog("  No desconectes el teléfono.");
            AppendLog("  Esto puede tardar varios minutos...");
            AppendLog("");

            // Task.Run: el flujo de root bloquea con adb/fastboot; no congelar la UI
            var status = await Task.Run(
                () => _rootService.ExecuteMethodAsync(oneClickMethod, SelectedSerial, _rootCts.Token),
                _rootCts.Token);
            status = await ResolveReadyToCommitAsync(status, SelectedSerial, _rootCts.Token);

            if (status == RootMethodStatus.Success)
            {
                AppendLog("");
                AppendLog("═══════════════════════════════════════════");
                AppendLog("  ✅ ¡ROOT COMPLETADO CON ÉXITO!");
                AppendLog("═══════════════════════════════════════════");
            }
            else if (status == RootMethodStatus.WaitingDevice)
            {
                AppendLog("");
                AppendLog("Flujo manual pendiente — sigue las instrucciones de la consola");
                AppendLog("y vuelve a ejecutar 'One-Click Root' cuando el dispositivo esté listo.");
            }
            else
            {
                AppendLog("");
                AppendLog("El root automático no pudo completarse.");
                AppendRecentRootErrors();
                StatusText = "Root falló. Revisa los errores del intento en la consola.";
            }
        }
        finally
        {
            _detectionService.Resume();
            IsRooting = false;
            _rootCts?.Dispose();
            _rootCts = null;
        }
    }

    private async Task<RootMethodStatus> ResolveReadyToCommitAsync(RootMethodStatus status, string serial, CancellationToken token)
    {
        if (status != RootMethodStatus.ReadyToCommit)
            return status;

        AppendLog("El parche está listo. Se graba solo, sin otra pregunta.");
        return await Task.Run(() => _rootService.CommitPatchedBootAsync(serial, token), token);
    }

    private void AppendRecentRootErrors()
    {
        if (_recentRootErrors.Count == 0)
        {
            AppendLog("No se registró un motivo concreto. Revisa el log completo.");
            return;
        }

        AppendLog("Últimos errores registrados durante este intento:");
        foreach (var error in _recentRootErrors)
            AppendLog($"  {error}");
    }

    [RelayCommand]
    private async Task RestoreOriginalBoot()
    {
        if (string.IsNullOrEmpty(SelectedSerial))
        {
            AppendLog("[ERROR] No hay dispositivo seleccionado.");
            return;
        }
        if (IsRooting) return;
        if (BootloaderUnlocked != true)
        {
            MessageBox.Show(
                "El bootloader no está confirmado como desbloqueado.\n\nNo se restaura nada.",
                "Restaurar boot",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var answer = MessageBox.Show(
            "Se volverá a grabar la copia del arranque original (boot o init_boot).\n\n" +
            "No borra fotos ni apps. Sirve para quitar el root o recuperar un parche malo.\n\n" +
            "¿Continuar?",
            "Restaurar boot original",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK) return;

        IsRooting = true;
        _rootCts = new CancellationTokenSource();
        _detectionService.Pause();
        try
        {
            var serial = SelectedSerial;
            var token = _rootCts.Token;
            var status = await Task.Run(() => _rootService.RestoreOriginalBootAsync(serial, token), token);
            AppendLog($"Restauración del boot: {status}");
        }
        finally
        {
            _detectionService.Resume();
            IsRooting = false;
            _rootCts?.Dispose();
            _rootCts = null;
        }
    }

     private static string? GetRootWarning(RootMethod method)
     {
         return method.Type switch
         {
             RootMethodType.BootloaderUnlock =>
                 "ESTO NO ES ROOT. Desbloquear el bootloader BORRA TODO el teléfono.\n\n" +
                 "El backup automático es parcial (unos APK sin sus datos, y pocas fotos). " +
                 "NO recupera cuentas, chats, contraseñas ni la mayoría de archivos.\n\n" +
                 "Si quieres conservar los datos, pulsa Cancelar.",
             RootMethodType.MagiskPatch =>
                 "Si el bootloader está cerrado y se confirma ese estado, Root lo desbloquea y el teléfono se formatea. El backup es parcial y no recupera apps, cuentas ni chats.\n\n" +
                 "Si ya está desbloqueado, Magisk modifica la partición de arranque sin solicitar un borrado. Un fallo puede impedir el inicio; se guarda el boot original para intentar restaurarlo.",
             RootMethodType.AdbExploit =>
                 "Este método no está implementado. No se modificará el teléfono.",
             RootMethodType.CustomRecovery =>
                 "Este método no instala un recovery. No se modificará el teléfono.",
             RootMethodType.KernelSU =>
                 "KernelSU no está implementado. No se modificará el teléfono.",
             RootMethodType.OneClickRoot =>
                     "Si el bootloader está cerrado y se confirma ese estado, Root lo desbloquea y el teléfono se formatea. El backup es parcial y no recupera apps, cuentas ni chats.\n\n" +
                     "Si ya está desbloqueado, continúa con Magisk. Un fallo puede impedir el inicio; se guarda el boot original para intentar restaurarlo.",
            RootMethodType.TemporaryRoot =>
                "Root temporal NO disponible en esta versión. " +
                "Usa 'Desbloquear Bootloader' + 'Magisk Patch' en su lugar.",
         RootMethodType.FastbootBoot =>
                     "Arranca temporalmente una imagen parcheada; no flashea una partición. " +
                     "Si el arranque falla, reinicia al sistema instalado.",
                RootMethodType.MtkClientUnlock =>
                    "ESTO NO ES ROOT. El desbloqueo MediaTek BORRA TODO el teléfono.\n\n" +
                    "El backup automático no guarda tus datos. Knox, si aplica, se dispara para siempre.\n\n" +
                    "Si quieres conservar los datos, pulsa Cancelar.",
                _ => null
         };
     }

    [RelayCommand]
    private void CancelRoot()
    {
        _rootCts?.Cancel();
        AppendLog("Cancelando operación...");
    }

    [RelayCommand]
    private void RebootDevice()
    {
        if (!string.IsNullOrEmpty(SelectedSerial))
        {
            var result = MessageBox.Show(
                "¿Reiniciar el dispositivo? Se cerrarán todas las apps en ejecución.",
                "Confirmar reinicio",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question);
            if (result == MessageBoxResult.OK)
            {
                _adbService.RebootDevice(SelectedSerial);
                AppendLog("Reiniciando dispositivo...");
            }
        }
    }

    [RelayCommand]
    private void RebootBootloader()
    {
        if (!string.IsNullOrEmpty(SelectedSerial))
        {
            var result = MessageBox.Show(
                "¿Reiniciar a modo bootloader/fastboot?\n\n" +
                "El dispositivo no arrancará Android hasta que se reinicie normalmente.",
                "Confirmar reinicio a bootloader",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (result == MessageBoxResult.OK)
            {
                _adbService.RebootToBootloader(SelectedSerial);
                AppendLog("Reiniciando a bootloader...");
            }
        }
    }

    [RelayCommand]
    private async Task RestartAdbAsync()
    {
        AppendLog("Reiniciando servidor ADB...");
        // Asíncrono: la versión síncrona hace Task.Delay(500).Wait() y congela la UI
        await _adbService.RestartAdbAsync();
        IsAdbReady = true;
        AppendLog("ADB reiniciado.");
        _ = LoadDeviceInfoAsync(SelectedSerial);
    }

    [RelayCommand]
    private void RefreshDevice()
    {
        // Reanudar detección si quedó pausada por el flujo manual de Samsung unlock
        if (_detectionPausedForSamsungUnlock)
        {
            _detectionPausedForSamsungUnlock = false;
            _detectionService.Resume();
            AppendLog("Detección de dispositivos reanudada.");
        }
        if (!string.IsNullOrEmpty(SelectedSerial))
            _ = LoadDeviceInfoAsync(SelectedSerial);
    }

    [RelayCommand]
    private void ClearLog()
    {
        lock (_logLock)
        {
            _logBuilder.Clear();
            _logLineCount = 0;
            LogText = string.Empty;
        }
    }

    [RelayCommand]
    private void CopyLog()
    {
        try
        {
            if (string.IsNullOrEmpty(LogText))
                return;
            System.Windows.Clipboard.SetText(LogText);
            AppendLog("[LOG] Copiado al portapapeles.");
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] No se pudo copiar el log: {ex.Message}");
        }
    }

    [RelayCommand]
    private void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            System.Diagnostics.Process.Start("explorer.exe", LogDirectory);
        }
        catch (Exception ex)
        {
            AppendLog($"[ERROR] No se pudo abrir la carpeta de logs: {ex.Message}");
        }
    }

[RelayCommand]
     private async Task RestoreBackup()
     {
         if (string.IsNullOrEmpty(SelectedSerial))
         {
             AppendLog("[ERROR] No hay dispositivo seleccionado.");
             return;
         }

         if (string.IsNullOrEmpty(BackupDirectory) || !Directory.Exists(BackupDirectory))
         {
             AppendLog("[ERROR] El directorio de backup no existe o está vacío.");
             return;
         }

         if (IsRooting)
         {
             AppendLog("[ERROR] Ya hay una operación en curso.");
             return;
         }

         IsRooting = true;
         _rootCts = new CancellationTokenSource();
         _detectionService.Pause();

         try
         {
             AppendLog($"Iniciando restauración desde: {BackupDirectory}");
             var backupDir = BackupDirectory;
             var serial = SelectedSerial;
             var token = _rootCts.Token;
             // Task.Run: RestoreBackupAsync hace adb push/install sincrónicos
              await Task.Run(async () =>
              {
                  await foreach (var status in _rootService.RestoreBackupAsync(serial, backupDir, token))
                  {
                      AppendLog(status);
                  }
              }, token);
          }
          catch (Exception ex)
          {
              AppendLog($"[ERROR] Error durante restauración: {ex.Message}");
          }
          finally
          {
              _detectionService.Resume();
              IsRooting = false;
              _rootCts?.Dispose();
              _rootCts = null;
          }
      }

     [RelayCommand]
      private void BrowseBackupDirectory()
      {
          var dialog = new Microsoft.Win32.OpenFileDialog
          {
              Title = "Seleccionar archivo de backup ZIP o carpeta",
              Filter = "Archivos ZIP de backup|*.zip|Todos los archivos|*.*",
              CheckFileExists = true,
              Multiselect = false
          };

          if (dialog.ShowDialog() == true)
          {
              var selectedPath = dialog.FileName;
              if (File.Exists(selectedPath) && selectedPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
              {
                  // Auto-extract ZIP
                  var backupDir = Path.Combine(Path.GetDirectoryName(selectedPath) ?? "", Path.GetFileNameWithoutExtension(selectedPath));
                  try
                  {
                      if (Directory.Exists(backupDir))
                      {
                          AppendLog($"Directorio ya existe: {backupDir}");
                      }
                      else
                      {
                          AppendLog($"Descomprimiendo backup: {Path.GetFileName(selectedPath)}...");
                          System.IO.Compression.ZipFile.ExtractToDirectory(selectedPath, backupDir);
                          AppendLog($"Backup descomprimido en: {backupDir}");
                      }
                      BackupDirectory = backupDir;
                  }
                  catch (Exception ex)
                  {
                      AppendLog($"[ERROR] No se pudo descomprimir: {ex.Message}");
                  }
              }
              else if (Directory.Exists(selectedPath))
              {
                  BackupDirectory = selectedPath;
                  AppendLog($"Directorio de backup seleccionado: {selectedPath}");
              }
              else
              {
                  AppendLog("[ERROR] Seleccione un archivo ZIP válido o una carpeta de backup.");
              }
          }
      }

      private string RequestOfficialBootImageFromUser(string fingerprint)
      {
          var dialog = new Microsoft.Win32.OpenFileDialog
          {
              Title = $"Seleccionar init_boot.img / boot.img oficial (build: {fingerprint})",
              Filter = "Imágenes de boot Android|*.img|Todos los archivos|*.*",
              CheckFileExists = true,
              Multiselect = false
          };

          if (dialog.ShowDialog() == true)
          {
              var selectedPath = dialog.FileName;
              if (File.Exists(selectedPath))
              {
                  AppendLog($"Imagen oficial seleccionada: {selectedPath}");
                  return selectedPath;
              }
          }
          AppendLog("Usuario canceló la selección de imagen oficial.");
          return string.Empty;
      }

      private readonly object _logLock = new();

    public void AppendLog(string message)
    {
        lock (_logLock)
        {
            var line = $"[{DateTime.Now:HH:mm:ss}] {message}\n";
            _logBuilder.Append(line);
            _logLineCount++;

            if (_logLineCount > MaxLogLines)
            {
                var full = _logBuilder.ToString();
                var idx = full.IndexOf('\n', StringComparison.Ordinal);
                if (idx > 0)
                {
                    _logBuilder.Remove(0, idx + 1);
                    _logLineCount--;
                }
            }

            LogText = _logBuilder.ToString();
        }
        AppendToFile(message);
    }

    private static void AppendToFile(string message)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(LogDirectory);
                File.AppendAllText(LogFilePath,
                    $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // No romper la app si falla escribir log
        }
    }

    public void Shutdown()
    {
        // Cancelar la operación en curso; NO Dispose mientras esté en vuelo
        // (Dispose invalida el token → ObjectDisposedException en el proceso activo).
        // El proceso va a salir; el GC se encarga del CTS.
        _rootCts?.Cancel();
        _detectionService.Stop();
        _detectionService.Dispose();
        _adbService.Dispose();
        AppendToFile("=== APLICACIÓN CERRADA ===");
    }
}
