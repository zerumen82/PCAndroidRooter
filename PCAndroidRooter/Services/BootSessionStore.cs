using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using PCAndroidRooter.Models;

namespace PCAndroidRooter.Services;

/// <summary>Lee sesiones actuales y conserva las copias originales de instalaciones portátiles anteriores.</summary>
internal static class BootSessionStore
{
    internal static BootSession? Load(string serial, string dataDirectory, IEnumerable<string> legacyAppDirectories)
    {
        if (!AdbService.IsValidSerial(serial)) return null;

        var sessionName = AdbService.SanitizeSerialForPath(serial) + ".json";
        var sessionsDirectory = Path.Combine(dataDirectory, "boot_sessions");
        var current = ReadSession(Path.Combine(sessionsDirectory, sessionName), serial);
        if (current != null) return current;

        foreach (var legacyDirectory in legacyAppDirectories)
        {
            if (string.IsNullOrWhiteSpace(legacyDirectory) || !Directory.Exists(legacyDirectory)) continue;

            var legacy = ReadSession(Path.Combine(legacyDirectory, "boot_sessions", sessionName), serial);
            if (legacy == null || !IsFileBesideApp(legacy.OriginalPath, legacyDirectory)) continue;
            var originalValidation = BootImageValidator.ValidateOriginal(legacy.OriginalPath);
            if (originalValidation.Status != BootImageValidator.ValidationStatus.Valid) continue;

            try
            {
                var imagesDirectory = Path.Combine(dataDirectory, "boot_images");
                Directory.CreateDirectory(imagesDirectory);
                var newOriginal = Path.Combine(imagesDirectory,
                    $"legacy_original_{AdbService.SanitizeSerialForPath(serial)}_{Guid.NewGuid():N}.img");
                File.Copy(legacy.OriginalPath, newOriginal);
                var copiedValidation = BootImageValidator.ValidateOriginal(newOriginal);
                if (copiedValidation.Status != BootImageValidator.ValidationStatus.Valid ||
                    copiedValidation.Sha256 != originalValidation.Sha256)
                {
                    File.Delete(newOriginal);
                    continue;
                }
                legacy.OriginalPath = newOriginal;

                if (IsFileBesideApp(legacy.PatchedPath, legacyDirectory) &&
                    BootImageValidator.ValidatePatched(legacy.PatchedPath, newOriginal).Status == BootImageValidator.ValidationStatus.Valid)
                {
                    var newPatched = Path.Combine(imagesDirectory,
                        $"legacy_patched_{AdbService.SanitizeSerialForPath(serial)}_{Guid.NewGuid():N}.img");
                    File.Copy(legacy.PatchedPath, newPatched);
                    if (BootImageValidator.ValidatePatched(newPatched, newOriginal).Status == BootImageValidator.ValidationStatus.Valid)
                        legacy.PatchedPath = newPatched;
                    else
                        File.Delete(newPatched);
                }

                Directory.CreateDirectory(sessionsDirectory);
                File.WriteAllText(Path.Combine(sessionsDirectory, sessionName), JsonSerializer.Serialize(legacy,
                    new JsonSerializerOptions { WriteIndented = true }));
                return legacy;
            }
            catch (IOException)
            {
                // La copia antigua sigue en su sitio y las comprobaciones del flujo de restauración siguen activas.
                return legacy;
            }
            catch (UnauthorizedAccessException)
            {
                return legacy;
            }
        }
        return null;
    }

    private static BootSession? ReadSession(string path, string serial)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var session = JsonSerializer.Deserialize<BootSession>(File.ReadAllText(path));
            return session?.Serial == serial ? session : null;
        }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static bool IsFileBesideApp(string? filePath, string appDirectory)
    {
        if (string.IsNullOrWhiteSpace(filePath) || filePath.Contains("..", StringComparison.Ordinal) ||
            !Path.IsPathFullyQualified(filePath)) return false;
        try
        {
            var parent = Path.GetDirectoryName(Path.GetFullPath(filePath));
            return string.Equals(parent?.TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(appDirectory).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
    }
}
