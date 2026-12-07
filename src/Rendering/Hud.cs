using Brutal.Numerics;
using Milsim.Weapons;

namespace Milsim.Rendering;

/// <summary>Display toggles shown in the status line.</summary>
public struct HudStatus
{
    public int Fps;
    public bool PostFx;
    public bool LineOfSight;
    public bool Night;
    public bool Flashlight;
    public bool Obstructed;
    public bool Sprinting;
    public bool ShowHelp;
    public bool AudioEnabled;
}

/// <summary>
/// Screen-space HUD in framebuffer pixels (origin top-left): weapon panel, crosshair, status
/// and help. Magazines show as fill bars rather than exact counts, the way a soldier judges a
/// magazine by weight. Text is formatted into stack buffers, so drawing allocates nothing.
/// </summary>
public static class Hud
{
    public static void Draw(PrimitiveRenderer r, int width, int height, Loadout loadout, in HudStatus status, float2 crosshair, float crosshairGap)
    {
        var scale = MathF.Max(2f, MathF.Round(height / 360f));
        DrawCrosshair(r, crosshair, crosshairGap, scale, status.Obstructed);
        DrawWeaponPanel(r, width, height, scale, loadout, status);
        DrawStatus(r, scale, status);
        if (status.ShowHelp)
            DrawHelp(r, height, scale);
    }

    private static void DrawCrosshair(PrimitiveRenderer r, float2 p, float gap, float scale, bool obstructed)
    {
        var color = obstructed ? Palette.HudWarn : Palette.Crosshair;
        var w = scale * 0.75f;
        var g = MathF.Max(gap, scale * 2f);
        var len = scale * 4f;
        r.Rect(p + new float2(g, -w * 0.5f), p + new float2(g + len, w * 0.5f), color);
        r.Rect(p - new float2(g + len, w * 0.5f), p - new float2(g, -w * 0.5f), color);
        r.Rect(p + new float2(-w * 0.5f, g), p + new float2(w * 0.5f, g + len), color);
        r.Rect(p - new float2(w * 0.5f, g + len), p - new float2(-w * 0.5f, g), color);
        r.Rect(p - new float2(w * 0.5f), p + new float2(w * 0.5f), color);
    }

    private static void DrawWeaponPanel(PrimitiveRenderer r, int width, int height, float scale, Loadout loadout, in HudStatus status)
    {
        var w = loadout.Active;
        var d = w.Def;
        var panelW = 118f * scale;
        var panelH = 44f * scale;
        var origin = new float2(width - panelW - 6f * scale, height - panelH - 6f * scale);
        r.Rect(origin, origin + new float2(panelW, panelH), Palette.HudPanel);

        var x = origin.X + 4f * scale;
        var y = origin.Y + 4f * scale;
        BitmapFont.DrawShadowed(r, d.Name, new float2(x, y), scale * 1.5f, Palette.HudText, Palette.HudShadow);

        // Slot number + caliber + fire mode.
        Span<char> line = stackalloc char[40];
        var n = 0;
        n += Append(line[n..], d.Caliber);
        n += Append(line[n..], "  ");
        n += Append(line[n..], w.Mode == FireModes.Auto ? "AUTO" : d.Action switch
        {
            ActionType.PumpShotgun => "PUMP",
            ActionType.BoltAction => "BOLT",
            _ => "SEMI",
        });
        BitmapFont.DrawShadowed(r, line[..n], new float2(x, y + 13f * scale), scale, Palette.HudDim, Palette.HudShadow);

        // Rounds: magazines as fill bars, or a shell tube as pips.
        var barY = y + 23f * scale;
        if (w.IsBoxFed)
        {
            var bx = x;
            for (var i = 0; i < w.Magazines.Length; i++)
            {
                var rounds = w.Magazines[i];
                if (rounds < 0)
                    continue; // dropped
                var inGun = i == w.Inserted && w.MagAttached;
                var bw = 6f * scale;
                var bh = 13f * scale;
                var fill = MathF.Round(rounds / (float)d.Capacity * 4f) / 4f; // judged by feel: quarters
                r.Rect(new float2(bx, barY), new float2(bx + bw, barY + bh), inGun ? Palette.HudAccent : Palette.HudDim);
                r.Rect(new float2(bx + scale * 0.75f, barY + scale * 0.75f), new float2(bx + bw - scale * 0.75f, barY + bh - scale * 0.75f), Palette.HudPanel);
                var fh = (bh - scale * 1.5f) * fill;
                if (fh > 0f)
                    r.Rect(new float2(bx + scale * 0.75f, barY + bh - scale * 0.75f - fh), new float2(bx + bw - scale * 0.75f, barY + bh - scale * 0.75f), inGun ? Palette.HudAccent : Palette.HudText);
                bx += bw + 2f * scale;
            }
        }
        else
        {
            for (var i = 0; i < d.Capacity; i++)
            {
                var px = x + i * 5f * scale;
                var color = i < w.Tube ? (d.Action == ActionType.PumpShotgun ? Palette.HudWarn : Palette.HudAccent) : Palette.HudPanel;
                r.Rect(new float2(px, barY + 3f * scale), new float2(px + 3.5f * scale, barY + 11f * scale), color);
            }

            n = 0;
            n += Append(line[n..], "+");
            w.Loose.TryFormat(line[n..], out var written);
            n += written;
            BitmapFont.DrawShadowed(r, line[..n], new float2(x + d.Capacity * 5f * scale + 3f * scale, barY + 4f * scale), scale, Palette.HudDim, Palette.HudShadow);
        }

        // Chamber indicator.
        var chamberX = origin.X + panelW - 18f * scale;
        BitmapFont.DrawShadowed(r, w.Chambered ? "+1" : "--", new float2(chamberX, barY + 3f * scale), scale * 1.5f, w.Chambered ? Palette.HudText : Palette.HudWarn, Palette.HudShadow);

        // Activity / warnings.
        var statusText = w.Activity switch
        {
            WeaponActivity.Reload => "RELOADING",
            WeaponActivity.LoadOpen or WeaponActivity.LoadShell or WeaponActivity.LoadReturn or WeaponActivity.LoadClose => "LOADING",
            WeaponActivity.Cycle => d.Action == ActionType.PumpShotgun ? "PUMP" : "CYCLING BOLT",
            _ => loadout.IsSwitching ? "SWITCHING"
                : status.Obstructed ? "OBSTRUCTED"
                : status.Sprinting ? "LOW READY"
                : !w.Chambered ? "EMPTY - R"
                : "",
        };
        if (statusText.Length > 0)
        {
            var warn = statusText is "OBSTRUCTED" or "EMPTY - R";
            BitmapFont.DrawShadowed(r, statusText, new float2(origin.X, origin.Y - 10f * scale), scale, warn ? Palette.HudWarn : Palette.HudAccent, Palette.HudShadow);
        }
    }

    private static void DrawStatus(PrimitiveRenderer r, float scale, in HudStatus status)
    {
        Span<char> line = stackalloc char[64];
        var n = 0;
        status.Fps.TryFormat(line, out var written);
        n += written;
        n += Append(line[n..], " FPS  ");
        n += Append(line[n..], status.PostFx ? "FX ON" : "FX OFF");
        n += Append(line[n..], status.LineOfSight ? "  LOS" : "");
        n += Append(line[n..], status.Night ? "  NIGHT" : "  DAY");
        n += Append(line[n..], status.Flashlight ? "  LIGHT" : "");
        n += Append(line[n..], status.AudioEnabled ? "" : "  NO AUDIO");
        BitmapFont.DrawShadowed(r, line[..n], new float2(6f * scale, 6f * scale), scale, Palette.HudDim, Palette.HudShadow);
    }

    private static void DrawHelp(PrimitiveRenderer r, int height, float scale)
    {
        ReadOnlySpan<string> lines =
        [
            "WASD MOVE  SHIFT SPRINT  CTRL WALK",
            "LMB FIRE  RMB AIM  R RELOAD  B MODE",
            "1-6 WEAPONS  F LIGHT  N NIGHT",
            "P POST-FX  L LINE OF SIGHT  H HELP",
        ];
        var y = height - (lines.Length * 10f + 6f) * scale;
        foreach (var l in lines)
        {
            BitmapFont.DrawShadowed(r, l, new float2(6f * scale, y), scale, Palette.HudDim, Palette.HudShadow);
            y += 10f * scale;
        }
    }

    private static int Append(Span<char> destination, ReadOnlySpan<char> text)
    {
        var count = Math.Min(text.Length, destination.Length);
        text[..count].CopyTo(destination);
        return count;
    }
}
