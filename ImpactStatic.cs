using EFT;

namespace HollywoodFX;

public static class ImpactStatic
{
    public static ImpactKinetics Kinetics = new();
    public static Player LocalPlayer = null;

    // EFTHardSettings.DECAL_SHIFT, read once per game world in Plugin.ApplyHardSettings
    public static float DecalShift;
}