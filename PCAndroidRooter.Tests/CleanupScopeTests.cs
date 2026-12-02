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
        using (var cleanup = new RootServiceBase.CleanupScope(serial, mockAdbService.Object, log))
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
        using (var cleanup = new RootServiceBase.CleanupScope(serial, mockAdbService.Object, log))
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
        using (var cleanup = new RootServiceBase.CleanupScope(serial, mockAdbService.Object, log))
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
        using (var cleanup = new RootServiceBase.CleanupScope(serial, null!, log))
        {
        }

        // Assert - no exception, no calls
    }

    [Fact]
    public void CleanupScope_DisposeAfterCancellation_UsesIndependentToken()
    {
        // Arrange
        var mockAdbService = new Mock<AdbService>();
        var serial = "test_serial_123";
        var logMessages = new List<string>();
        Action<string> log = msg => logMessages.Add(msg);
        var cts = new CancellationTokenSource();

        mockAdbService
            .Setup(x => x.Shell(serial, It.Is<string>(cmd => cmd.Contains("rm -rf /data/local/tmp/magisk")), It.IsAny<int>(), CancellationToken.None))
            .Returns(new AdbCommandResult { Success = true, Output = "cleanup done" });

        // Act: emulate a cancelled root operation unwinding its using scope.
        using (new RootServiceBase.CleanupScope(serial, mockAdbService.Object, log))
        {
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() => cts.Token.ThrowIfCancellationRequested());
        }

        // Assert: scope disposal uses a token unaffected by root cancellation.
        mockAdbService.Verify(
            x => x.Shell(serial, It.Is<string>(cmd => cmd.Contains("rm -rf /data/local/tmp/magisk")), It.IsAny<int>(), CancellationToken.None),
            Times.Once);
    }
}