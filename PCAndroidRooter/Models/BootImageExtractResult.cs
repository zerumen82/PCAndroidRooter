namespace PCAndroidRooter.Models;

public class BootImageExtractResult
{
    public bool Success { get; set; }
    public string OutputPath { get; set; } = string.Empty;
    public bool RequiresOfficialImage { get; set; }
    public string Fingerprint { get; set; } = string.Empty;
    public string Error { get; set; } = string.Empty;
}