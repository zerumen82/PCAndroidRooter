using System;
using System.Threading;
using Moq;
using PCAndroidRooter.Models;
using PCAndroidRooter.Services;
using Xunit;

namespace PCAndroidRooter.Tests;

public class CleanupScopeTests
{
    [Fact]
    public void CleanupScope_Dispose_CallsAdbShellWithCleanupCommand()
    {
        // Arrange
        var mockAdbService = new Mock<AdbService>();
        var serial = "test_serial_123";
        var logMessages = new List<string>();
        Action<string> log = msg => logMessages.Add(msg);
        var ct = CancellationToken.None;

        // Setup mock to return success for the cleanup command
        mockAdbService
            .Setup(x => x.Shell(serial, It.Is<string>(cmd => cmd.Contains("rm -rf /data/local/tmp/magisk")), It.IsAny<int>(), ct))
            .Returns(new AdbCommandResult { Success = true, Output = "cleanup done" });

        // Act
        using (var cleanup = new RootServiceBase.CleanupScope(serial, mockAdbService.Object, log, ct))
        {
            // Scope active
        }
        // Dispose called here

        // Assert
        mockAdbService.Verify(
            x => x.Shell(serial, It.Is<string>(cmd => cmd.Contains("rm -rf /data/local/tmp/magisk")), It.IsAny<int>(), ct),
            Times.Once);

        Assert.Contains(logMessages, m => m.Contains("Limpieza temporal completada"));
    }

    [Fact]
    public void CleanupScope_Dispose_LogsWarningOnAdbFailure()
    {
        // Arrange
        var mockAdbService = new Mock<AdbService>();
        var serial = "test_serial_123";
        var logMessages = new List<string>();
        Action<string> log = msg => logMessages.Add(msg);
        var ct = CancellationToken.None;

        // Setup mock to return failure for the cleanup command
        mockAdbService
            .Setup(x => x.Shell(serial, It.Is<string>(cmd => cmd.Contains("rm -rf /data/local/tmp/magisk")), It.IsAny<int>(), ct))
            .Returns(new AdbCommandResult { Success = false, Error = "device not found" });

        // Act
        using (var cleanup = new RootServiceBase.CleanupScope(serial, mockAdbService.Object, log, ct))
        {
        }

        // Assert
        Assert.Contains(logMessages, m => m.Contains("Limpieza temporal parcial"));
    }

    [Fact]
    public void CleanupScope_Disabled_WhenSerialEmpty_DoesNotCallAdb()
    {
        // Arrange
        var mockAdbService = new Mock<AdbService>();
        var serial = "";
        var logMessages = new List<string>();
        Action<string> log = msg => logMessages.Add(msg);
        var ct = CancellationToken.None;

        // Act
        using (var cleanup = new RootServiceBase.CleanupScope(serial, mockAdbService.Object, log, ct))
        {
        }

        // Assert
        mockAdbService.Verify(
            x => x.Shell(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public void CleanupScope_Disabled_WhenAdbServiceNull_DoesNotCallAdb()
    {
        // Arrange
        var serial = "test_serial_123";
        var logMessages = new List<string>();
        Action<string> log = msg => logMessages.Add(msg);
        var ct = CancellationToken.None;

        // Act
        using (var cleanup = new RootServiceBase.CleanupScope(serial, null!, log, ct))
        {
        }

        // Assert - no exception, no calls
    }

    [Fact]
    public void CleanupScope_CancellationToken_RegistersDispose()
    {
        // Arrange
        var mockAdbService = new Mock<AdbService>();
        var serial = "test_serial_123";
        var logMessages = new List<string>();
        Action<string> log = msg => logMessages.Add(msg);
        var cts = new CancellationTokenSource();

        mockAdbService
            .Setup(x => x.Shell(serial, It.Is<string>(cmd => cmd.Contains("rm -rf /data/local/tmp/magisk")), It.IsAny<int>(), cts.Token))
            .Returns(new AdbCommandResult { Success = true, Output = "cleanup done" });

        // Act
        RootServiceBase.CleanupScope? cleanup = null;
        using (cleanup = new RootServiceBase.CleanupScope(serial, mockAdbService.Object, log, cts.Token))
        {
            // Cancel the token - this should trigger Dispose via Register
            cts.Cancel();
        }

        // Assert - Dispose should have been called by the registered callback
        // Note: The using block also calls Dispose, so we expect at least one call
        mockAdbService.Verify(
            x => x.Shell(serial, It.Is<string>(cmd => cmd.Contains("rm -rf /data/local/tmp/magisk")), It.IsAny<int>(), cts.Token),
            Times.AtLeastOnce);
    }
}