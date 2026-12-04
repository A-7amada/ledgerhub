using System.Runtime.CompilerServices;

namespace LedgerHub.Tests;

/// <summary>The web host resolves FieldCrypto from LEDGERHUB_DATA_KEY on first use. Every test gets the same throwaway key.</summary>
public static class TestEnv
{
    public static readonly string DataKey = Convert.ToBase64String(new byte[32]);

    [ModuleInitializer]
    internal static void Init() => Environment.SetEnvironmentVariable("LEDGERHUB_DATA_KEY", DataKey);
}
