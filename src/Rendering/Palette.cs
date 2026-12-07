using Brutal.Numerics;

namespace Milsim.Rendering;

/// <summary>
/// Muted milsim colours (straight alpha). Values are computed once at type initialisation.
/// The head is the lightest value and the rifle the darkest, so facing and aim read at a glance.
/// </summary>
public static class Palette
{
    public static readonly float4 Background = Hex(0x2B2F26);
    public static readonly float4 GridMinor = Hex(0x343A2E);
    public static readonly float4 GridMajor = Hex(0x3D4435);

    public static readonly float4 Shadow = Hex(0x000000, 0.30f);
    public static readonly float4 Outline = Hex(0x1A1C16);

    // Soldier
    public static readonly float4 Boots = Hex(0x3B3127);
    public static readonly float4 Trousers = Hex(0x5E6B4E);
    public static readonly float4 TrousersDark = Hex(0x515D43);
    public static readonly float4 Belt = Hex(0x4A4F3A);
    public static readonly float4 Backpack = Hex(0x6B5E44);
    public static readonly float4 Shirt = Hex(0x6E7656);
    public static readonly float4 PlateCarrier = Hex(0x8A7A5A);
    public static readonly float4 Pouch = Hex(0x7A6B4D);
    public static readonly float4 Sleeve = Hex(0x6E7656);
    public static readonly float4 Gloves = Hex(0x2E2E2E);
    public static readonly float4 Helmet = Hex(0x7A7558);
    public static readonly float4 HelmetHighlight = Hex(0x8F8A6A);
    public static readonly float4 Visor = Hex(0x3A382A);
    public static readonly float4 NvgMount = Hex(0x222222);
    public static readonly float4 FriendlyMarker = Hex(0x4FA3FF);

    // Rifle
    public static readonly float4 RifleBody = Hex(0x1E1F1E);
    public static readonly float4 RifleParts = Hex(0x333532);
    public static readonly float4 Optic = Hex(0x4A5A60);
    public static readonly float4 Lens = Hex(0x6E8C9A);
    public static readonly float4 Wood = Hex(0x7A4A2A);
    public static readonly float4 AkMagazine = Hex(0x6B3A22);
    public static readonly float4 Polymer = Hex(0x2A2A28);
    public static readonly float4 SniperStock = Hex(0x6F6A4E);

    // Effects / UI
    public static readonly float4 AimLine = Hex(0xFFE066, 0.55f);
    public static readonly float4 AimBlocked = Hex(0xE0533D, 0.85f);
    public static readonly float4 Tracer = Hex(0xFFD27A, 0.9f);
    public static readonly float4 MuzzleFlash = Hex(0xFFF1B0, 0.9f);
    public static readonly float4 Crosshair = Hex(0xF2F2E8, 0.9f);
    public static readonly float4 HudText = Hex(0xE8E6D8);
    public static readonly float4 HudDim = Hex(0x9A988C);
    public static readonly float4 HudAccent = Hex(0xFFC857);
    public static readonly float4 HudWarn = Hex(0xE0533D);
    public static readonly float4 HudShadow = Hex(0x000000, 0.65f);
    public static readonly float4 HudPanel = Hex(0x0E100C, 0.55f);

    // Cover
    public static readonly float4 Concrete = Hex(0x8C8C84);
    public static readonly float4 ConcreteTop = Hex(0x9E9E95);
    public static readonly float4 Sandbag = Hex(0xA38D6A);
    public static readonly float4 SandbagSeam = Hex(0x8A7655);
    public static readonly float4 Crate = Hex(0x5C5A3C);
    public static readonly float4 CrateTop = Hex(0x6B6946);
    public static readonly float4 Wall = Hex(0x4C4A44);
    public static readonly float4 WallTop = Hex(0x5A5850);

    public static float4 Hex(uint rgb, float alpha = 1f) =>
        float4.Rgba(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);
}
