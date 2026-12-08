using PCAndroidRooter.Models;
using PCAndroidRooter.Services;
using Xunit;

namespace PCAndroidRooter.Tests;

public class RootSafetyPolicyTests
{
    [Theory]
    [InlineData(true, true, "70%", AutomaticRootAction.AlreadyRooted)]
    [InlineData(false, true, "70%", AutomaticRootAction.Magisk)]
    [InlineData(false, false, "70%", AutomaticRootAction.UnlockThenMagisk)]
    [InlineData(false, null, "70%", AutomaticRootAction.BootloaderUnknown)]
    [InlineData(false, true, "20%", AutomaticRootAction.BatteryLow)]
    [InlineData(false, false, "Desconocido", AutomaticRootAction.BatteryUnknown)]
    [InlineData(false, true, "101%", AutomaticRootAction.BatteryUnknown)]
    public void AutomaticRootAction_UsesConfirmedStateAndBattery(
        bool rooted, bool? unlocked, string battery, AutomaticRootAction expected)
    {
        var device = new DeviceInfo
        {
            Serial = "ABC123",
            Manufacturer = "HUAWEI",
            Model = "ANE-LX1",
            IsRooted = rooted,
            BootloaderUnlocked = unlocked,
            BatteryLevel = battery
        };

        Assert.Equal(expected, RootSafetyPolicy.ChooseAutomaticRootAction(device));
    }

    [Fact]
    public void AutomaticRootAction_RequiresIdentifiedDevice()
    {
        Assert.Equal(AutomaticRootAction.NoDevice, RootSafetyPolicy.ChooseAutomaticRootAction(null));
        Assert.Equal(AutomaticRootAction.DeviceUnknown, RootSafetyPolicy.ChooseAutomaticRootAction(
            new DeviceInfo { Serial = "ABC123", Manufacturer = "Desconocido", Model = "ANE-LX1", BatteryLevel = "70%", BootloaderUnlocked = true }));
    }

    [Theory]
    [InlineData(true, AutomaticRootAction.Magisk)]
    [InlineData(false, AutomaticRootAction.MissingSamsungTool)]
    public void AutomaticRootAction_SamsungRequiresFlashTool(bool heimdallAvailable, AutomaticRootAction expected)
    {
        var device = new DeviceInfo
        {
            Serial = "SAMSUNG123",
            Manufacturer = "samsung",
            Model = "SM-TEST",
            BatteryLevel = "80%",
            BootloaderUnlocked = true
        };

        Assert.Equal(expected, RootSafetyPolicy.ChooseAutomaticRootAction(device, heimdallAvailable));
    }

    [Theory]
    [InlineData(RootMethodType.KernelSU)]
    [InlineData(RootMethodType.CustomRecovery)]
    [InlineData(RootMethodType.TemporaryRoot)]
    [InlineData(RootMethodType.AdbExploit)]
    public void FakeMethods_AreUnsupported(RootMethodType type)
    {
        Assert.True(RootSafetyPolicy.IsFakeOrUnsupported(type));
        Assert.False(RootSafetyPolicy.IsDestructiveUnlock(type));
    }

    [Theory]
    [InlineData(RootMethodType.OneClickRoot)]
    [InlineData(RootMethodType.MagiskPatch)]
    [InlineData(RootMethodType.FastbootBoot)]
    public void RealRootMethods_DoNotUnlock(RootMethodType type)
    {
        Assert.False(RootSafetyPolicy.IsFakeOrUnsupported(type));
        Assert.False(RootSafetyPolicy.IsDestructiveUnlock(type));
    }

    [Theory]
    [InlineData(RootMethodType.BootloaderUnlock)]
    [InlineData(RootMethodType.MtkClientUnlock)]
    public void UnlockMethods_AreExplicitlyDestructive(RootMethodType type)
    {
        Assert.True(RootSafetyPolicy.IsDestructiveUnlock(type));
        Assert.False(RootSafetyPolicy.IsFakeOrUnsupported(type));
    }

    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(1, 0, 0, true)]
    [InlineData(0, 2, 0, true)]
    [InlineData(0, 0, 3, true)]
    public void BackupHasUserFiles_IgnoresEmptyAttempt(int apps, int media, int docs, bool expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.BackupHasUserFiles(apps, media, docs));
    }

    [Theory]
    [InlineData("unlocked", "1", "green", null, true)]
    [InlineData("locked", "0", "orange", null, false)]
    [InlineData("", "0", "", null, true)]
    [InlineData("", "1", "", null, false)]
    [InlineData("", "", "orange", null, true)]
    [InlineData("", "", "green", null, false)]
    [InlineData("", "", "yellow", null, false)]
    [InlineData("", "", "", "0", true)]
    [InlineData("", "", "", "1", false)]
    [InlineData("", "", "", null, null)]
    [InlineData("  ", "  ", "  ", "  ", null)]
    public void InterpretBootloaderState_IgnoresOemToggle(
        string? vbmeta, string? flash, string? verified, string? other, bool? expected)
    {
        // El toggle OEM (sys.oem_unlock_allowed) no es un argumento: no puede
        // convertir un bootloader cerrado en "desbloqueado".
        Assert.Equal(expected, RootSafetyPolicy.InterpretBootloaderState(vbmeta, flash, verified, other));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, false)]
    public void MayBeginRoot_OnlyWhenConfirmedUnlocked(bool? unlocked, bool expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.MayBeginRoot(unlocked));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(null, false)]
    public void MayUnlockDuringRoot_OnlyWhenConfirmedLocked(bool? unlocked, bool expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.MayUnlockDuringRoot(unlocked));
    }

    [Theory]
    [InlineData("FAILED (remote: 'check password failed!')", true)]
    [InlineData("FAILED (remote: 'Unlock code required')", true)]
    [InlineData("FAILED (remote: 'Invalid unlock key')", true)]
    [InlineData("FAILED (remote: 'unlock token required')", true)]
    [InlineData("FAILED (remote: 'Command not allowed')", false)]
    [InlineData("FAILED (remote: 'flashing unlock is not allowed')", false)]
    [InlineData("fastboot: error: Command failed", false)]
    [InlineData(null, false)]
    public void UnlockRequiresCredential_RecognizesGenericFastbootRejections(string? response, bool expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.UnlockRequiresCredential(response));
    }

    [Fact]
    public void MayFlashPermanent_RequiresEvidenceConfirmAndEitherTempRootOrInitBoot()
    {
        Assert.False(RootSafetyPolicy.MayFlashPermanent(null, true, true, true, true, false));
        Assert.False(RootSafetyPolicy.MayFlashPermanent(false, true, true, true, true, false));
        Assert.False(RootSafetyPolicy.MayFlashPermanent(true, false, true, true, true, false));
        Assert.False(RootSafetyPolicy.MayFlashPermanent(true, true, false, true, true, false));
        Assert.False(RootSafetyPolicy.MayFlashPermanent(true, true, true, false, true, false));
        Assert.False(RootSafetyPolicy.MayFlashPermanent(true, true, true, true, false, false));
        Assert.True(RootSafetyPolicy.MayFlashPermanent(true, true, true, true, true, false));
        Assert.True(RootSafetyPolicy.MayFlashPermanent(true, true, true, true, false, true));
        Assert.True(RootSafetyPolicy.MayFlashPermanent(true, true, true, true, false, false, cannotTempBoot: true));
        Assert.False(RootSafetyPolicy.MayFlashPermanent(false, true, true, true, false, false, cannotTempBoot: true));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void SamsungOemUnlockSwitch_IsNotTheBootloader(string? prop, bool expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.SamsungOemUnlockSwitchOn(prop));
    }

    [Theory]
    [InlineData("boot_a", "BOOT")]
    [InlineData("init_boot_b", "INIT_BOOT")]
    [InlineData("/dev/block/by-name/boot", "BOOT")]
    [InlineData("userdata", null)]
    public void HeimdallPitName_OnlyBootOrInitBoot(string partition, string? expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.HeimdallPitName(partition));
    }

    [Theory]
    [InlineData(true, true, null, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(false, true, null, false)]
    [InlineData(null, true, null, false)]
    [InlineData(true, false, null, false)]
    public void MayRestoreOriginal_BlocksKnownFingerprintMismatch(bool? unlocked, bool originalValid, bool? fingerprint, bool expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.MayRestoreOriginal(unlocked, originalValid, fingerprint));
    }

    [Fact]
    public void ChooseBootPartition_PrefersInitBootOnActiveSlot()
    {
        var names = new HashSet<string> { "boot_a", "boot_b", "init_boot_a", "init_boot_b" };
        Assert.Equal("init_boot_a", RootSafetyPolicy.ChooseBootPartition(names, "_a"));
        Assert.Equal("init_boot_b", RootSafetyPolicy.ChooseBootPartition(names, "_b"));
        Assert.Equal("init_boot", RootSafetyPolicy.ChooseBootPartition(
            new HashSet<string> { "boot", "init_boot" }, null));
        Assert.Equal("boot_b", RootSafetyPolicy.ChooseBootPartition(
            new HashSet<string> { "init_boot_a", "boot_b" }, "_b"));
        Assert.Null(RootSafetyPolicy.ChooseBootPartition(new HashSet<string> { "userdata", "vendor_boot_a" }, "_a"));
    }

    [Theory]
    [InlineData("init_boot_a", true)]
    [InlineData("/dev/block/by-name/boot_b", true)]
    [InlineData("userdata", false)]
    [InlineData("vbmeta_a", false)]
    [InlineData("", false)]
    public void IsFlashableBootPartition_RejectsAnythingElse(string name, bool expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.IsFlashableBootPartition(name));
    }

    [Theory]
    [InlineData("uid=0(root) gid=0(root)", true)]
    [InlineData("package:com.topjohnwu.magisk", false)]
    [InlineData("adbd is already running as root", false)]
    [InlineData("", false)]
    public void OutputShowsRootUid_IgnoresMagiskPackageName(string output, bool expected)
    {
        Assert.Equal(expected, RootSafetyPolicy.OutputShowsRootUid(output));
    }
}
