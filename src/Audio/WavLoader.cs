using System.Buffers.Binary;

namespace Milsim.Audio;

/// <summary>
/// Minimal RIFF/WAVE reader for uncompressed PCM (8/16/24-bit, mono or stereo). Returns mono
/// 16-bit samples, down-mixing stereo, because OpenAL only spatialises mono buffers. Load-time
/// only; it allocates.
/// </summary>
public static class WavLoader
{
    public static short[] LoadMono16(string path, out int sampleRate)
    {
        var bytes = File.ReadAllBytes(path);
        ReadOnlySpan<byte> data = bytes;

        if (data.Length < 12 || !data[..4].SequenceEqual("RIFF"u8) || !data.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new InvalidDataException($"{path}: not a RIFF/WAVE file");

        int channels = 0, bits = 0, format = 0;
        sampleRate = 0;
        ReadOnlySpan<byte> pcm = default;

        var offset = 12;
        while (offset + 8 <= data.Length)
        {
            var id = data.Slice(offset, 4);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset + 4, 4));
            var body = data.Slice(offset + 8, Math.Min(size, data.Length - offset - 8));

            if (id.SequenceEqual("fmt "u8))
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (format == 0xFFFE && body.Length >= 26) // WAVE_FORMAT_EXTENSIBLE: real format in the sub-GUID
                    format = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                pcm = body;
            }

            offset += 8 + size + (size & 1); // chunks are word-aligned
        }

        if (format != 1 || channels is < 1 or > 2 || bits is not (8 or 16 or 24) || pcm.IsEmpty)
            throw new InvalidDataException($"{path}: unsupported WAV (format {format}, {channels} ch, {bits} bit)");

        var bytesPerSample = bits / 8;
        var frames = pcm.Length / (bytesPerSample * channels);
        var result = new short[frames];
        for (var f = 0; f < frames; f++)
        {
            var sum = 0;
            for (var c = 0; c < channels; c++)
                sum += ReadSample(pcm, (f * channels + c) * bytesPerSample, bits);
            result[f] = (short)(sum / channels);
        }

        return result;
    }

    private static int ReadSample(ReadOnlySpan<byte> pcm, int at, int bits) =>
        bits switch
        {
            8 => (pcm[at] - 128) << 8,
            16 => BinaryPrimitives.ReadInt16LittleEndian(pcm[at..]),
            _ => (pcm[at + 2] << 24 | pcm[at + 1] << 16 | pcm[at] << 8) >> 16, // 24-bit, keep the top 16
        };
}
