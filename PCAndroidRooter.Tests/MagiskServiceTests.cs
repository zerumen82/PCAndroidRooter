using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using PCAndroidRooter.Services;
using Xunit;

namespace PCAndroidRooter.Tests;

public class MagiskServiceTests
{
    private readonly string _testDir;

    public MagiskServiceTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "pcar_magisk_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDir);
    }

    ~MagiskServiceTests()
    {
        try { Directory.Delete(_testDir, recursive: true); } catch { }
    }

    [Fact]
    public void MagiskService_HasBinaries_FalseWhenDirNotExists()
    {
        // Arrange
        var service = new MagiskService();
        // Use reflection to set MagiskDir to non-existent path
        var magiskDirField = typeof(MagiskService).GetField("_workDir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        magiskDirField!.SetValue(service, Path.Combine(_testDir, "nonexistent"));

        // Act
        var result = service.HasBinaries;

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void MagiskService_HasBinaries_TrueWhenBinariesExist()
    {
        // Arrange
        var service = new MagiskService();
        var magiskDirField = typeof(MagiskService).GetField("_workDir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var testWorkDir = Path.Combine(_testDir, "magisk_work");
        Directory.CreateDirectory(Path.Combine(testWorkDir, "magisk"));
        magiskDirField!.SetValue(service, testWorkDir);

        // Create a dummy binary in the correct location
        File.WriteAllText(Path.Combine(testWorkDir, "magisk", "magiskboot"), "dummy");

        // Act
        var result = service.HasBinaries;

        // Assert
        Assert.True(result);
    }

    [Fact]
    public async Task DownloadMagiskAsync_ReturnsCompletedTask_WhenBinariesAlreadyExist()
    {
        // Arrange
        var service = new MagiskService();
        var magiskDirField = typeof(MagiskService).GetField("_workDir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var testWorkDir = Path.Combine(_testDir, "magisk_work");
        Directory.CreateDirectory(Path.Combine(testWorkDir, "magisk"));
        magiskDirField!.SetValue(service, testWorkDir);
        File.WriteAllText(Path.Combine(testWorkDir, "magisk", "magiskboot"), "dummy");

        // Act
        var task = service.DownloadMagiskAsync();
        var result = await task;

        // Assert
        Assert.True(result);
        Assert.True(task.IsCompleted);
    }

    [Fact]
    public void DownloadMagiskAsync_ReturnsSameTask_WhenCalledConcurrently()
    {
        // Arrange
        var service = new MagiskService();
        var magiskDirField = typeof(MagiskService).GetField("_workDir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var testWorkDir = Path.Combine(_testDir, "magisk_work");
        Directory.CreateDirectory(Path.Combine(testWorkDir, "magisk"));
        magiskDirField!.SetValue(service, testWorkDir);
        File.WriteAllText(Path.Combine(testWorkDir, "magisk", "magiskboot"), "dummy");

        // Act - call multiple times
        var task1 = service.DownloadMagiskAsync();
        var task2 = service.DownloadMagiskAsync();
        var task3 = service.DownloadMagiskAsync();

        // Assert - all should be the same completed task
        Assert.Same(task1, task2);
        Assert.Same(task2, task3);
    }

    [Fact]
    public void CancelDownload_DoesNotThrow_WhenNoDownloadInProgress()
    {
        // Arrange
        var service = new MagiskService();

        // Act & Assert - should not throw
        service.CancelDownload();
    }

    [Fact]
    public async Task GetLatestVersionAsync_CachesResult()
    {
        // Arrange
        var service = new MagiskService();

        // Use reflection to access private cache fields
        var cacheField = typeof(MagiskService).GetField("_cachedVersion", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var cacheTimeField = typeof(MagiskService).GetField("_versionCacheTime", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        // Pre-populate cache
        cacheField!.SetValue(service, "v26.1");
        cacheTimeField!.SetValue(service, DateTime.UtcNow);

        // Act - should use cache, not make HTTP request
        var result = await service.GetLatestVersionAsync();

        // Assert
        Assert.Equal("v26.1", result);
    }
}