using System;
using System.IO;

namespace PCAndroidRooter;

/// <summary>Archivos creados por la aplicación que deben sobrevivir a una actualización.</summary>
public static class AppPaths
{
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PCAndroidRooter");

    public static string LogDirectory => Path.Combine(DataDirectory, "logs");
    public static string BootSessionsDirectory => Path.Combine(DataDirectory, "boot_sessions");
    public static string BackupDirectory => Path.Combine(DataDirectory, "backup");
    public static string MagiskWorkDirectory => Path.Combine(DataDirectory, "magisk_work");
    public static string BootImagesDirectory => Path.Combine(DataDirectory, "boot_images");
}
