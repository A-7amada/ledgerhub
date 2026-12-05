namespace LedgerHub.Domain.Platform;

/// <summary>
/// LH-081: platform-wide policy as data, so the owner changes it without a deploy.
/// Trial length, grace days, retention days and which emails may open the platform console live here.
/// </summary>
public class PlatformSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
