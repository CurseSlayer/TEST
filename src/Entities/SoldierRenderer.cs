using Brutal.Numerics;
using Milsim.Core;
using Milsim.Rendering;
using Milsim.Weapons;

namespace Milsim.Entities;

/// <summary>
/// Draws a <see cref="ProceduralBody"/> top-down. Two passes give one clean silhouette: every part
/// is drawn inflated in the outline colour first, then all fills on top, both in the same
/// back-to-front order (feet, legs, pelvis, pack, chest, arms, rifle, hands, head).
/// </summary>
/// <summary>What the renderer needs to know about the weapon in hand.</summary>
public struct WeaponVisual
{
    public WeaponLook Look;
    public bool MagInHand;
    public bool Flashlight;
}

public static class SoldierRenderer
{
    private const float OutlineInflate = 0.014f;

    public static void Draw(PrimitiveRenderer r, ProceduralBody b, float2 shadowOffset, in WeaponVisual weapon)
    {
        DrawShadows(r, b, shadowOffset);
        DrawParts(r, b, weapon, outline: true);
        DrawParts(r, b, weapon, outline: false);
    }

    private static void DrawShadows(PrimitiveRenderer r, ProceduralBody b, float2 shadowOffset)
    {
        // Body blob cast from roughly chest height, feet shadows slide away as they lift.
        r.Ellipse(b.Pelvis + shadowOffset * 0.9f, 0.30f, 0.22f, MathX.Dir(b.ChestYaw), Palette.Shadow);
        r.Ellipse(b.FootL.Pos + shadowOffset * (0.1f + b.FootL.Lift * 2f), 0.13f, 0.06f, MathX.Dir(b.FootL.Yaw), Palette.Shadow);
        r.Ellipse(b.FootR.Pos + shadowOffset * (0.1f + b.FootR.Lift * 2f), 0.13f, 0.06f, MathX.Dir(b.FootR.Yaw), Palette.Shadow);
        // Rifle shadow kept close to the body blob so it reads as attached, not a loose stick.
        r.Line(MathX.Xy(b.Stock) + shadowOffset * (b.Stock.Z * 0.5f), b.MuzzlePoint + shadowOffset * (b.Muzzle.Z * 0.5f), 0.04f, Palette.Shadow);
    }

    private static void DrawParts(PrimitiveRenderer r, ProceduralBody b, in WeaponVisual weapon, bool outline)
    {
        var grow = outline ? OutlineInflate : 0f;

        // Feet: planted first, the swinging (higher) foot over it. Lift reads as scale from above.
        if (b.FootL.Swinging && !b.FootR.Swinging)
        {
            DrawFoot(r, b.FootR, grow, outline);
            DrawFoot(r, b.FootL, grow, outline);
        }
        else
        {
            DrawFoot(r, b.FootL, grow, outline);
            DrawFoot(r, b.FootR, grow, outline);
        }

        // Legs: shins then thighs (thighs are higher). Short when standing, visible in a stride.
        r.Capsule(b.AnkleL, b.KneeL, 0.055f + grow, Pick(outline, Palette.TrousersDark));
        r.Capsule(b.AnkleR, b.KneeR, 0.055f + grow, Pick(outline, Palette.TrousersDark));
        r.Capsule(b.KneeL, b.HipL, 0.07f + grow, Pick(outline, Palette.Trousers));
        r.Capsule(b.KneeR, b.HipR, 0.07f + grow, Pick(outline, Palette.Trousers));

        // Pelvis / belt.
        var pelvisForward = MathX.Dir(b.PelvisYaw);
        r.Ellipse(b.Pelvis, 0.10f + grow, 0.17f + grow, pelvisForward, Pick(outline, Palette.Belt));

        // Backpack behind the chest, chest, plate carrier, pouches.
        var cf = MathX.Dir(b.ChestYaw);
        var cr = MathX.Right(cf);
        var s = b.BodyScale;
        r.Rect(b.Chest - cf * 0.13f * s, 0.08f * s + grow, 0.15f * s + grow, cf, Pick(outline, Palette.Backpack));
        r.Ellipse(b.Chest, 0.14f * s + grow, 0.23f * s + grow, cf, Pick(outline, Palette.Shirt));
        if (!outline)
        {
            r.Rect(b.Chest + cf * 0.01f, 0.11f * s, 0.17f * s, cf, Palette.PlateCarrier);
            for (var i = -1; i <= 1; i++)
                r.Rect(b.Chest + cf * 0.10f * s + cr * (0.085f * i * s), 0.03f * s, 0.035f * s, cf, Palette.Pouch);
        }

        // Arms: upper then forearms.
        r.Capsule(b.ShoulderL, b.ElbowL, 0.052f + grow, Pick(outline, Palette.Sleeve));
        r.Capsule(b.ShoulderR, b.ElbowR, 0.052f + grow, Pick(outline, Palette.Sleeve));
        r.Capsule(b.ElbowL, b.HandL, 0.045f + grow, Pick(outline, Palette.Sleeve));
        r.Capsule(b.ElbowR, b.HandR, 0.045f + grow, Pick(outline, Palette.Sleeve));

        DrawWeapon(r, b, weapon, grow, outline);

        // A magazine (or shell / round) carried in the support hand during a reload.
        if (weapon.MagInHand)
        {
            var axis = MathX.Xy(b.WeaponAxis);
            var dir = axis.LengthSquared() > 1e-6f ? float2.NormalizeOrZero(axis) : b.WeaponDirection;
            var magDir = MathX.Left(dir);
            var length = weapon.Look == WeaponLook.Pistol ? 0.06f : 0.1f;
            r.Rect(b.HandL + magDir * (length * 0.5f), length * 0.5f + grow, 0.018f + grow, magDir,
                Pick(outline, weapon.Look == WeaponLook.Ak ? Palette.AkMagazine : Palette.RifleParts));
        }

        // Hands over the grip and handguard.
        r.Circle(b.HandL, 0.047f + grow, Pick(outline, Palette.Gloves));
        r.Circle(b.HandR, 0.047f + grow, Pick(outline, Palette.Gloves));

        // Head: helmet, highlight, visor crescent toward the face, NVG mount.
        var hf = MathX.Dir(b.HeadYaw);
        r.Ellipse(b.Head, 0.125f * s + grow, 0.115f * s + grow, hf, Pick(outline, Palette.Helmet));
        if (!outline)
        {
            r.Ellipse(b.Head + hf * 0.075f * s, 0.035f * s, 0.085f * s, hf, Palette.Visor);
            r.Circle(b.Head - hf * 0.02f + MathX.Left(hf) * 0.03f, 0.055f * s, Palette.HelmetHighlight);
            r.Circle(b.Head + hf * 0.1f * s, 0.022f, Palette.NvgMount);

            // IFF patch on the left shoulder.
            r.Circle(b.ShoulderL + cf * 0.01f, 0.03f, Palette.FriendlyMarker);
        }
    }

    private static void DrawFoot(PrimitiveRenderer r, in Foot foot, float grow, bool outline)
    {
        var scale = 1f + foot.Lift * 2f; // +20% at 10 cm of lift
        var forward = MathX.Dir(foot.Yaw);
        // The foot centre sits 7 cm ahead of the ankle.
        r.Ellipse(foot.Pos + forward * 0.07f, 0.135f * scale + grow, 0.05f * scale + grow, forward, Pick(outline, Palette.Boots));
    }

    private static void DrawWeapon(PrimitiveRenderer r, ProceduralBody b, in WeaponVisual weapon, float grow, bool outline)
    {
        var stock = MathX.Xy(b.Stock);
        var muzzle = b.MuzzlePoint;
        var along = muzzle - stock; // projected: shortens at low/high ready
        var length = along.Length();
        if (length < 1e-4f)
            return;
        var d = along * (1f / length);
        var g = grow * 2f;

        float2 At(float t) => stock + along * t;

        var dark = Pick(outline, Palette.RifleBody);
        var parts = Pick(outline, Palette.RifleParts);
        switch (weapon.Look)
        {
            case WeaponLook.Carbine:
                r.Line(At(0.00f), At(0.20f), 0.065f + g, dark); // collapsible stock
                r.Line(At(0.18f), At(0.55f), 0.055f + g, dark); // receiver
                r.Line(At(0.53f), At(0.80f), 0.048f + g, parts); // rail handguard
                r.Line(At(0.78f), At(1.00f), 0.022f + g, dark); // barrel
                if (!outline)
                    r.Rect(At(0.36f), 0.06f, 0.022f, d, Palette.Optic);
                break;

            case WeaponLook.Ak:
                r.Line(At(0.00f), At(0.24f), 0.058f + g, Pick(outline, Palette.Wood)); // wood stock
                r.Line(At(0.22f), At(0.55f), 0.052f + g, dark); // stamped receiver
                r.Line(At(0.53f), At(0.74f), 0.05f + g, Pick(outline, Palette.Wood)); // handguard
                r.Line(At(0.72f), At(1.00f), 0.02f + g, dark); // barrel + gas tube
                if (!outline)
                    r.Line(At(0.55f), At(0.70f), 0.016f, Palette.RifleParts);
                break;

            case WeaponLook.Smg:
                r.Line(At(0.00f), At(0.22f), 0.04f + g, parts); // retractable stock struts
                r.Line(At(0.20f), At(0.62f), 0.05f + g, dark); // receiver
                r.Line(At(0.55f), At(0.82f), 0.052f + g, dark); // tropical handguard
                r.Line(At(0.80f), At(1.00f), 0.026f + g, dark);
                break;

            case WeaponLook.Pistol:
                r.Line(At(0.00f), At(1.00f), 0.032f + g, dark); // slide
                break;

            case WeaponLook.Shotgun:
                r.Line(At(0.00f), At(0.27f), 0.065f + g, dark); // stock
                r.Line(At(0.25f), At(0.46f), 0.055f + g, dark); // receiver
                r.Line(At(0.44f), At(1.00f), 0.03f + g, parts); // barrel over magazine tube
                // Fore-end (pump) rides on the tube and moves with the support hand.
                var guard = MathX.Xy(b.Guard);
                r.Rect(guard, 0.1f + grow, 0.028f + grow, d, Pick(outline, Palette.Polymer));
                break;

            case WeaponLook.Rifle:
                r.Line(At(0.00f), At(0.36f), 0.07f + g, Pick(outline, Palette.SniperStock)); // McMillan-style stock
                r.Line(At(0.34f), At(0.58f), 0.05f + g, Pick(outline, Palette.SniperStock));
                r.Line(At(0.30f), At(0.56f), 0.042f + g, dark); // action + scope body
                r.Line(At(0.56f), At(1.00f), 0.024f + g, dark); // heavy barrel
                if (!outline)
                {
                    r.Rect(At(0.43f), 0.13f, 0.024f, d, Palette.Optic); // scope
                    r.Circle(At(0.56f), 0.026f, Palette.Lens);
                }

                // Bolt handle on the right; travels back when the bolt is worked.
                var bolt = b.AnchorPosition(HandAnchor.BoltHandle);
                r.Circle(MathX.Xy(bolt), 0.016f + grow, dark);
                break;
        }

        if (weapon.Flashlight && weapon.Look != WeaponLook.Rifle)
        {
            var at = weapon.Look == WeaponLook.Pistol ? At(0.6f) : At(0.74f);
            r.Rect(at + MathX.Left(d) * 0.03f, 0.04f + grow, 0.014f + grow, d, parts);
        }
    }

    private static float4 Pick(bool outline, float4 fill) => outline ? Palette.Outline : fill;
}
