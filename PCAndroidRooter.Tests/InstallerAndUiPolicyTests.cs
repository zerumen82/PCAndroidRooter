using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using PCAndroidRooter;
using PCAndroidRooter.Models;
using PCAndroidRooter.Services;
using Xunit;

namespace PCAndroidRooter.Tests;

public class InstallerAndUiPolicyTests
{
    [Fact]
    public void BootloaderAndMethodStartUnknownWithoutDevice()
    {
        Assert.Null(new DeviceInfo().BootloaderUnlocked);
        var method = new RootMethod();
        Assert.Equal("Sin dispositivo", method.StatusText);
        method.IsDevicePresent = true;
        Assert.Equal("Disponible", method.StatusText);
        method.IsBatteryBelowMinimum = true;
        Assert.Equal("Batería baja", method.StatusText);
    }

    [Fact]
    public void VersionShownToUserHasNoSourceHash()
    {
        var version = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        Assert.NotNull(version);
        Assert.DoesNotContain('+', version);
    }

    [Fact]
    public void PlatformToolsArchiveReplacesExistingToolsAcrossLocations()
    {
        var work = Path.Combine(AppContext.BaseDirectory, "pt-test-" + Guid.NewGuid().ToString("N"));
        var zipPath = Path.Combine(Path.GetTempPath(), "pt-test-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            var source = Path.Combine(work, "source", "platform-tools");
            var target = Path.Combine(work, "target", "platform-tools");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(source, "adb.exe"), "new adb");
            File.WriteAllText(Path.Combine(source, "fastboot.exe"), "new fastboot");
            File.WriteAllText(Path.Combine(target, "adb.exe"), "old adb");
            ZipFile.CreateFromDirectory(Path.Combine(work, "source"), zipPath);

            AdbService.InstallPlatformToolsArchive(zipPath, target);

            Assert.Equal("new adb", File.ReadAllText(Path.Combine(target, "adb.exe")));
            Assert.Equal("new fastboot", File.ReadAllText(Path.Combine(target, "fastboot.exe")));
        }
        finally
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            if (File.Exists(zipPath)) File.Delete(zipPath);
        }
    }

    [Fact]
    public void InvalidPlatformToolsArchivePreservesExistingTools()
    {
        var work = Path.Combine(AppContext.BaseDirectory, "pt-test-" + Guid.NewGuid().ToString("N"));
        var zipPath = Path.Combine(Path.GetTempPath(), "pt-test-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            var source = Path.Combine(work, "source", "platform-tools");
            var target = Path.Combine(work, "target", "platform-tools");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(source, "adb.exe"), "new adb");
            File.WriteAllText(Path.Combine(target, "adb.exe"), "old adb");
            File.WriteAllText(Path.Combine(target, "fastboot.exe"), "old fastboot");
            ZipFile.CreateFromDirectory(Path.Combine(work, "source"), zipPath);

            Assert.Throws<InvalidDataException>(() => AdbService.InstallPlatformToolsArchive(zipPath, target));

            Assert.Equal("old adb", File.ReadAllText(Path.Combine(target, "adb.exe")));
            Assert.Equal("old fastboot", File.ReadAllText(Path.Combine(target, "fastboot.exe")));
        }
        finally
        {
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            if (File.Exists(zipPath)) File.Delete(zipPath);
        }
    }

    [Fact]
    public void LegacyBootSessionCopiesValidatedOriginalBeforeRestoration()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "session-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            const string serial = "device-123";
            var legacyApp = Path.Combine(root, "portable");
            var legacySessions = Path.Combine(legacyApp, "boot_sessions");
            var data = Path.Combine(root, "new-data");
            Directory.CreateDirectory(legacySessions);
            var original = Path.Combine(legacyApp, "boot_original.img");
            using (var stream = File.Create(original))
            {
                stream.SetLength(BootImageValidator.BootImageMinSize + 4096);
                stream.Write(Encoding.ASCII.GetBytes("ANDROID!"));
            }
            var legacy = new BootSession
            {
                Serial = serial,
                OriginalPath = original,
                FastbootPartition = "boot"
            };
            File.WriteAllText(Path.Combine(legacySessions, serial + ".json"), JsonSerializer.Serialize(legacy));

            var migrated = BootSessionStore.Load(serial, data, new[] { legacyApp });

            Assert.NotNull(migrated);
            Assert.NotEqual(original, migrated.OriginalPath);
            Assert.Equal(BootImageValidator.ValidationStatus.Valid,
                BootImageValidator.ValidateOriginal(migrated.OriginalPath).Status);
            Assert.True(File.Exists(original));
            Assert.True(File.Exists(Path.Combine(data, "boot_sessions", serial + ".json")));
            Assert.Equal(migrated.OriginalPath,
                BootSessionStore.Load(serial, data, Array.Empty<string>())?.OriginalPath);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LegacyBootSessionRejectsMismatchedSerialAndExternalImagePath()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "session-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            const string serial = "device-123";
            var legacyApp = Path.Combine(root, "portable");
            var legacySessions = Path.Combine(legacyApp, "boot_sessions");
            var data = Path.Combine(root, "new-data");
            Directory.CreateDirectory(legacySessions);
            var sessionPath = Path.Combine(legacySessions, serial + ".json");
            var original = Path.Combine(root, "outside.img");
            using (var stream = File.Create(original))
            {
                stream.SetLength(BootImageValidator.BootImageMinSize + 4096);
                stream.Write(Encoding.ASCII.GetBytes("ANDROID!"));
            }
            File.WriteAllText(sessionPath, JsonSerializer.Serialize(new BootSession
            {
                Serial = "another-device",
                OriginalPath = original
            }));
            Assert.Null(BootSessionStore.Load(serial, data, new[] { legacyApp }));

            File.WriteAllText(sessionPath, JsonSerializer.Serialize(new BootSession
            {
                Serial = serial,
                OriginalPath = original
            }));
            Assert.Null(BootSessionStore.Load(serial, data, new[] { legacyApp }));
            Assert.False(Directory.Exists(data));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
