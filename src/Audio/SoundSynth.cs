namespace Milsim.Audio;

/// <summary>
/// Procedural foley for sounds with no clean CC0 recording: weapon mechanics (magazines,
/// charging handles, pumps, bolts), brass casings, bullet impacts and ricochets. Metal parts are
/// modelled as banks of exponentially decaying resonant modes excited by a short noise burst,
/// which is how struck metal actually rings. Runs once at startup, so allocation is fine.
/// </summary>
public static class SoundSynth
{
    public const int Rate = 44100;

    private sealed class Buffer(float seconds, int seed)
    {
        public readonly float[] Data = new float[(int)(seconds * Rate)];
        public readonly Random Rng = new(seed);

        public float Noise() => Rng.NextSingle() * 2f - 1f;
    }

    // ---------------------------------------------------------------- building blocks

    /// <summary>A metallic strike: decaying modes at <paramref name="freqs"/> plus a noise transient.</summary>
    private static void Strike(Buffer b, float at, float gain, ReadOnlySpan<float> freqs, float decay, float noise = 0.5f, float brightness = 1f)
    {
        var start = (int)(at * Rate);
        var length = Math.Min(b.Data.Length - start, (int)(decay * 6f * Rate));
        if (length <= 0)
            return;

        for (var m = 0; m < freqs.Length; m++)
        {
            var f = freqs[m] * (1f + (b.Rng.NextSingle() - 0.5f) * 0.03f);
            var amplitude = gain / (1f + m * 0.6f) * (m == 0 ? 1f : brightness);
            var tau = decay / (1f + m * 0.35f);
            var phase = b.Rng.NextSingle() * MathF.Tau;
            for (var i = 0; i < length; i++)
            {
                var t = i / (float)Rate;
                b.Data[start + i] += amplitude * MathF.Exp(-t / tau) * MathF.Sin(MathF.Tau * f * t + phase);
            }
        }

        // Contact transient: 2-4 ms of high-passed noise.
        var transient = (int)(0.003f * Rate);
        var previous = 0f;
        for (var i = 0; i < transient && start + i < b.Data.Length; i++)
        {
            var n = b.Noise();
            var hp = n - previous;
            previous = n;
            b.Data[start + i] += gain * noise * hp * (1f - i / (float)transient);
        }
    }

    /// <summary>Band-limited friction noise (parts sliding): one-pole low+high pass.</summary>
    private static void Scrape(Buffer b, float at, float duration, float gain, float lowCut, float highCut)
    {
        var start = (int)(at * Rate);
        var length = Math.Min(b.Data.Length - start, (int)(duration * Rate));
        var lp = 0f;
        var lpPrev = 0f;
        var hpOut = 0f;
        var aLow = MathF.Exp(-MathF.Tau * highCut / Rate);
        var aHigh = MathF.Exp(-MathF.Tau * lowCut / Rate);
        for (var i = 0; i < length; i++)
        {
            var t = i / (float)length;
            var envelope = MathF.Sin(MathF.PI * t) * (0.7f + 0.3f * b.Noise()); // grainy
            lp = (1f - aLow) * b.Noise() + aLow * lp;
            hpOut = aHigh * (hpOut + lp - lpPrev);
            lpPrev = lp;
            b.Data[start + i] += gain * envelope * hpOut * 3f;
        }
    }

    /// <summary>Low-passed noise thump (impacts on soft or heavy material).</summary>
    private static void Thump(Buffer b, float at, float duration, float gain, float cutoff, float toneHz = 0f)
    {
        var start = (int)(at * Rate);
        var length = Math.Min(b.Data.Length - start, (int)(duration * Rate));
        var a = MathF.Exp(-MathF.Tau * cutoff / Rate);
        var lp = 0f;
        for (var i = 0; i < length; i++)
        {
            var t = i / (float)Rate;
            var envelope = MathF.Exp(-t / (duration * 0.25f));
            lp = (1f - a) * b.Noise() + a * lp;
            var tone = toneHz > 0f ? 0.6f * MathF.Sin(MathF.Tau * toneHz * t * (1f - 0.3f * t / duration)) : 0f;
            b.Data[start + i] += gain * envelope * (lp * 2.5f + tone);
        }
    }

    private static short[] Finish(Buffer b, float peak = 0.85f)
    {
        var max = 1e-6f;
        foreach (var v in b.Data)
            max = MathF.Max(max, MathF.Abs(v));

        // Short fade-out to avoid a click at the buffer end.
        var fade = Math.Min(b.Data.Length, (int)(0.01f * Rate));
        for (var i = 0; i < fade; i++)
            b.Data[b.Data.Length - 1 - i] *= i / (float)fade;

        var result = new short[b.Data.Length];
        var scale = peak * short.MaxValue / max;
        for (var i = 0; i < result.Length; i++)
            result[i] = (short)Math.Clamp(b.Data[i] * scale, short.MinValue, short.MaxValue);
        return result;
    }

    // ---------------------------------------------------------------- weapon mechanics

    private static ReadOnlySpan<float> SteelSmall => [2300f, 3700f, 5600f, 8100f];
    private static ReadOnlySpan<float> SteelHeavy => [900f, 1650f, 2550f, 3900f];
    private static ReadOnlySpan<float> Polymer => [650f, 1300f, 2100f];
    private static ReadOnlySpan<float> Brass => [4200f, 6900f, 9300f, 11800f];

    public static short[] MagOut(int seed)
    {
        var b = new Buffer(0.45f, seed);
        Strike(b, 0.000f, 0.5f, SteelSmall, 0.012f); // release button
        Scrape(b, 0.015f, 0.09f, 0.35f, 600f, 4000f); // mag sliding out of the well
        Strike(b, 0.105f, 0.35f, Polymer, 0.02f, 0.3f);
        return Finish(b);
    }

    public static short[] MagIn(int seed)
    {
        var b = new Buffer(0.45f, seed);
        Scrape(b, 0.000f, 0.07f, 0.3f, 500f, 3500f);
        Strike(b, 0.070f, 1.0f, SteelHeavy, 0.035f, 0.7f); // seated
        Strike(b, 0.095f, 0.45f, SteelSmall, 0.015f); // catch engages
        return Finish(b);
    }

    public static short[] ChargingHandle(int seed)
    {
        var b = new Buffer(0.6f, seed);
        Strike(b, 0.000f, 0.4f, SteelSmall, 0.01f);
        Scrape(b, 0.010f, 0.11f, 0.5f, 900f, 5000f); // bolt carrier pulled back
        Strike(b, 0.120f, 0.5f, SteelSmall, 0.015f); // released
        Scrape(b, 0.125f, 0.05f, 0.35f, 900f, 5000f);
        Strike(b, 0.175f, 1.0f, SteelHeavy, 0.05f, 0.8f, 1.2f); // slams into battery
        return Finish(b);
    }

    public static short[] SlideRelease(int seed)
    {
        var b = new Buffer(0.4f, seed);
        Strike(b, 0.000f, 0.3f, SteelSmall, 0.008f);
        Scrape(b, 0.005f, 0.04f, 0.3f, 1200f, 6000f);
        Strike(b, 0.045f, 1.0f, SteelHeavy, 0.04f, 0.8f, 1.4f);
        return Finish(b);
    }

    public static short[] PumpBack(int seed)
    {
        var b = new Buffer(0.35f, seed);
        Scrape(b, 0.000f, 0.12f, 0.55f, 300f, 2500f);
        Strike(b, 0.115f, 0.9f, SteelHeavy, 0.04f, 0.7f);
        return Finish(b);
    }

    public static short[] PumpForward(int seed)
    {
        var b = new Buffer(0.35f, seed);
        Scrape(b, 0.000f, 0.10f, 0.5f, 300f, 2500f);
        Strike(b, 0.095f, 1.0f, SteelHeavy, 0.05f, 0.8f, 1.1f);
        return Finish(b);
    }

    public static short[] ShellInsert(int seed)
    {
        var b = new Buffer(0.3f, seed);
        Scrape(b, 0.000f, 0.06f, 0.35f, 400f, 3000f);
        Strike(b, 0.060f, 0.6f, SteelSmall, 0.012f, 0.4f, 0.6f); // shell latch
        Thump(b, 0.060f, 0.05f, 0.3f, 900f);
        return Finish(b);
    }

    public static short[] BoltOpen(int seed)
    {
        var b = new Buffer(0.35f, seed);
        Strike(b, 0.000f, 0.6f, SteelSmall, 0.012f); // lift
        Scrape(b, 0.020f, 0.14f, 0.5f, 800f, 5000f); // draw back
        Strike(b, 0.160f, 0.7f, SteelSmall, 0.02f);
        return Finish(b);
    }

    public static short[] BoltClose(int seed)
    {
        var b = new Buffer(0.35f, seed);
        Scrape(b, 0.000f, 0.12f, 0.5f, 800f, 5000f); // push forward
        Strike(b, 0.120f, 0.9f, SteelHeavy, 0.03f, 0.7f, 1.3f);
        Strike(b, 0.150f, 0.5f, SteelSmall, 0.012f); // lock down
        return Finish(b);
    }

    public static short[] DryFire(int seed)
    {
        var b = new Buffer(0.15f, seed);
        Strike(b, 0.000f, 1.0f, SteelSmall, 0.009f, 0.6f, 1.5f);
        return Finish(b, 0.5f);
    }

    public static short[] SelectorSwitch(int seed)
    {
        var b = new Buffer(0.12f, seed);
        Strike(b, 0.000f, 1.0f, SteelSmall, 0.006f, 0.4f, 1.6f);
        Strike(b, 0.012f, 0.6f, SteelSmall, 0.005f, 0.3f, 1.6f);
        return Finish(b, 0.4f);
    }

    /// <summary>Cloth and gear rustle: weapon draw, holster and pouch handling.</summary>
    public static short[] Foley(int seed)
    {
        var b = new Buffer(0.35f, seed);
        Scrape(b, 0.000f, 0.30f, 0.6f, 150f, 1800f);
        Strike(b, 0.200f, 0.25f, Polymer, 0.015f, 0.3f);
        return Finish(b, 0.45f);
    }

    // ---------------------------------------------------------------- casings, impacts, ricochet

    /// <summary>A brass case landing: a bright ring, then one or two smaller bounces.</summary>
    public static short[] CasingBrass(int seed)
    {
        var b = new Buffer(0.5f, seed);
        var r = b.Rng;
        Strike(b, 0.000f, 1.0f, Brass, 0.09f, 0.3f, 1.2f);
        Strike(b, 0.09f + r.NextSingle() * 0.05f, 0.45f, Brass, 0.06f, 0.2f, 1.2f);
        Strike(b, 0.19f + r.NextSingle() * 0.06f, 0.18f, Brass, 0.04f, 0.2f, 1.2f);
        return Finish(b, 0.5f);
    }

    /// <summary>A plastic shotgun hull: duller, lower, shorter.</summary>
    public static short[] CasingShell(int seed)
    {
        var b = new Buffer(0.3f, seed);
        Thump(b, 0.000f, 0.06f, 0.6f, 1500f, 420f);
        Strike(b, 0.000f, 0.3f, [1800f, 2900f], 0.012f, 0.2f); // brass head
        Thump(b, 0.08f, 0.04f, 0.3f, 1500f, 400f);
        return Finish(b, 0.45f);
    }

    public static short[] ImpactConcrete(int seed)
    {
        var b = new Buffer(0.5f, seed);
        Strike(b, 0.000f, 0.5f, [1900f, 3100f, 4700f], 0.008f, 1.5f); // sharp crack
        Thump(b, 0.000f, 0.12f, 0.7f, 2500f);
        // Debris patter.
        for (var i = 0; i < 6; i++)
            Strike(b, 0.03f + b.Rng.NextSingle() * 0.25f, 0.08f + b.Rng.NextSingle() * 0.08f, [2600f + i * 410f, 5200f], 0.004f, 1f);
        return Finish(b);
    }

    public static short[] ImpactWood(int seed)
    {
        var b = new Buffer(0.4f, seed);
        Thump(b, 0.000f, 0.09f, 0.9f, 1800f, 180f);
        Strike(b, 0.000f, 0.35f, [420f, 980f, 1700f], 0.03f, 1f); // board resonance
        for (var i = 0; i < 3; i++)
            Strike(b, 0.02f + b.Rng.NextSingle() * 0.1f, 0.05f, [3000f], 0.003f, 1f); // splinters
        return Finish(b);
    }

    public static short[] ImpactSand(int seed)
    {
        var b = new Buffer(0.35f, seed);
        Thump(b, 0.000f, 0.14f, 1.0f, 700f, 95f);
        Scrape(b, 0.01f, 0.2f, 0.25f, 800f, 5000f); // sand spray
        return Finish(b, 0.7f);
    }

    /// <summary>The classic ricochet: a falling whine with flutter as the deformed bullet tumbles.</summary>
    public static short[] Ricochet(int seed)
    {
        var b = new Buffer(0.6f, seed);
        var r = b.Rng;
        var f0 = 2800f + r.NextSingle() * 1600f;
        var f1 = 900f + r.NextSingle() * 500f;
        var phase = 0f;
        var duration = 0.42f + r.NextSingle() * 0.12f;
        var n = (int)(duration * Rate);
        for (var i = 0; i < n; i++)
        {
            var t = i / (float)n;
            var freq = f0 + (f1 - f0) * t * t * (3f - 2f * t);
            freq *= 1f + 0.03f * MathF.Sin(MathF.Tau * 31f * t * duration);
            phase += MathF.Tau * freq / Rate;
            var envelope = MathF.Min(1f, t * 40f) * MathF.Pow(1f - t, 1.6f);
            b.Data[i] += envelope * (0.8f * MathF.Sin(phase) + 0.15f * b.Noise());
        }

        Strike(b, 0f, 0.6f, [2100f, 3500f], 0.006f, 1.4f); // the hit itself
        return Finish(b, 0.6f);
    }
}
