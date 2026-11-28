namespace PalletPacker.App;

/// <summary>
/// Limitazioni della versione demo (temporanea).
/// Attiva di default; si disattiva compilando con  -p:DemoMode=false  (vedi PalletPacker.App.csproj).
/// </summary>
public static class Demo
{
#if DEMO
    public static bool IsActive => true;
#else
    public static bool IsActive => false;
#endif

    /// <summary>Numero massimo di pacchi (somma delle quantità) consentito nella demo.</summary>
    public const int MaxBoxes = 10;

    public static string Title => IsActive ? $"Pallet Packer — VERSIONE DEMO (max {MaxBoxes} pacchi)" : "Pallet Packer";
}
