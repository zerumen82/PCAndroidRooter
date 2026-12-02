using System.IO;
using System.Text;
using PCAndroidRooter.Services;
using Xunit;

namespace PCAndroidRooter.Tests;

public class BootImageValidatorTests : IDisposable
{
    private readonly string _dir;

    public BootImageValidatorTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "pcar_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string WriteFile(string name, byte[] content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    private static byte[] MakeBootImage(int size, string? fingerprint = null)
    {
        var data = new byte[size];
        var magic = Encoding.ASCII.GetBytes("ANDROID!");
        Array.Copy(magic, data, magic.Length);

        if (fingerprint != null)
        {
            // Simular fingerprint en cmdline (offset típico en header v2+)
            // En boot.img v2+, la cmdline empieza en offset 64 (después de header base)
            var fpBytes = Encoding.ASCII.GetBytes($"androidboot.fingerprint={fingerprint}\0");
            if (64 + fpBytes.Length < data.Length)
            {
                Array.Copy(fpBytes, 0, data, 64, fpBytes.Length);
            }
        }
        return data;
    }

    [Fact]
    public void ValidateOriginal_MissingFile_ReturnsUnknownError()
    {
        var result = BootImageValidator.ValidateOriginal(Path.Combine(_dir, "nope.img"));
        Assert.Equal(BootImageValidator.ValidationStatus.UnknownError, result.Status);
    }

    [Fact]
    public void ValidateOriginal_TooSmall_ReturnsTooSmall()
    {
        var path = WriteFile("small.img", MakeBootImage(100));
        var result = BootImageValidator.ValidateOriginal(path);
        Assert.Equal(BootImageValidator.ValidationStatus.TooSmall, result.Status);
    }

    [Fact]
    public void ValidateOriginal_ValidMagicAndSize_ReturnsValid()
    {
        var path = WriteFile("ok.img", MakeBootImage(BootImageValidator.BootImageMinSize + 4096));
        var result = BootImageValidator.ValidateOriginal(path);
        Assert.Equal(BootImageValidator.ValidationStatus.Valid, result.Status);
        Assert.False(string.IsNullOrEmpty(result.Sha256));
    }

    [Fact]
    public void ValidateOriginal_BadMagic_ReturnsInvalidMagic()
    {
        var data = MakeBootImage(BootImageValidator.BootImageMinSize + 1024);
        data[0] = (byte)'X';
        var path = WriteFile("bad_magic.img", data);
        var result = BootImageValidator.ValidateOriginal(path);
        Assert.Equal(BootImageValidator.ValidationStatus.InvalidMagic, result.Status);
    }

    [Fact]
    public void ValidatePatched_MissingOriginal_ReturnsError()
    {
        var patched = WriteFile("p.img", MakeBootImage(BootImageValidator.BootImageMinSize + 1024));
        var result = BootImageValidator.ValidatePatched(patched, Path.Combine(_dir, "missing.img"));
        Assert.NotEqual(BootImageValidator.ValidationStatus.Valid, result.Status);
    }

    [Fact]
    public void ValidateFingerprint_MatchingFingerprint_ReturnsValid()
    {
        var fp = "google/redfin/redfin:14/UP1A.231005.007/10750272:user/release-keys";
        var path = WriteFile("fp_match.img", MakeBootImage(BootImageValidator.BootImageMinSize + 4096, fp));
        var result = BootImageValidator.ValidateFingerprint(path, fp);
        Assert.Equal(BootImageValidator.ValidationStatus.Valid, result.Status);
        Assert.Equal(fp, result.ExtractedFingerprint);
    }

    [Fact]
    public void ValidateFingerprint_MismatchedFingerprint_ReturnsFingerprintMismatch()
    {
        var fp1 = "google/redfin/redfin:14/UP1A.231005.007/10750272:user/release-keys";
        var fp2 = "samsung/beyond1/beyond1:13/TP1A.220624.014/10420500:user/release-keys";
        var path = WriteFile("fp_mismatch.img", MakeBootImage(BootImageValidator.BootImageMinSize + 4096, fp1));
        var result = BootImageValidator.ValidateFingerprint(path, fp2);
        Assert.Equal(BootImageValidator.ValidationStatus.FingerprintMismatch, result.Status);
        Assert.Equal(fp1, result.ExtractedFingerprint);
    }

    [Fact]
    public void ValidateFingerprint_NoFingerprintInImage_ReturnsFingerprintUnavailable()
    {
        // Imagen sin fingerprint en header (formato v0/v1)
        var path = WriteFile("no_fp.img", MakeBootImage(BootImageValidator.BootImageMinSize + 4096, null));
        var result = BootImageValidator.ValidateFingerprint(path, "any_fingerprint");
        Assert.Equal(BootImageValidator.ValidationStatus.FingerprintUnavailable, result.Status);
    }

    [Fact]
    public void ValidateFingerprint_EmptyExpectedFingerprint_ReturnsFingerprintUnavailable()
    {
        var path = WriteFile("empty_expected.img", MakeBootImage(BootImageValidator.BootImageMinSize + 4096, "device_fp"));
        var result = BootImageValidator.ValidateFingerprint(path, " ");
        Assert.Equal(BootImageValidator.ValidationStatus.FingerprintUnavailable, result.Status);
    }

    [Fact]
    public void ValidateFingerprint_InvalidMagic_ReturnsInvalidMagic()
    {
        var data = MakeBootImage(BootImageValidator.BootImageMinSize + 1024, "test_fp");
        data[0] = (byte)'X';
        var path = WriteFile("bad_magic_fp.img", data);
        var result = BootImageValidator.ValidateFingerprint(path, "test_fp");
        Assert.Equal(BootImageValidator.ValidationStatus.InvalidMagic, result.Status);
    }
}
