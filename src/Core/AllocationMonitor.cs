namespace Milsim.Core;

/// <summary>
/// Enforces the "no per-frame GC allocations" rule. It measures the managed bytes allocated on the
/// main thread in each section of a frame, after a warm-up that absorbs JIT tiering, and reports on
/// exit which sections allocated. Reading the counter does not allocate. Reporting allocates, but
/// only once, after the loop.
/// </summary>
public sealed class AllocationMonitor
{
    public enum Section
    {
        Events,
        Simulation,
        Animation,
        Queries,
        Render,
        Present,
    }

    private static readonly string[] SectionNames = Enum.GetNames<Section>();

    private readonly double _warmupSeconds;
    private readonly long[] _sectionBytes = new long[SectionNames.Length];
    private readonly long[] _sectionFrames = new long[SectionNames.Length];
    private readonly long[] _frameSectionBytes = new long[SectionNames.Length];
    private long _mark;
    private double _elapsed;

    public long MeasuredFrames { get; private set; }
    public long FramesWithAllocations { get; private set; }
    public long TotalBytes { get; private set; }
    public long WorstFrameBytes { get; private set; }

    public AllocationMonitor(double warmupSeconds = 3.0) => _warmupSeconds = warmupSeconds;

    public void BeginFrame()
    {
        Array.Clear(_frameSectionBytes);
        _mark = GC.GetAllocatedBytesForCurrentThread();
    }

    /// <summary>Attributes the bytes allocated since the previous mark to <paramref name="section"/>.</summary>
    public void End(Section section)
    {
        var now = GC.GetAllocatedBytesForCurrentThread();
        _frameSectionBytes[(int)section] += now - _mark;
        _mark = now;
    }

    public void EndFrame(double frameTime)
    {
        _elapsed += frameTime;
        if (_elapsed < _warmupSeconds)
            return;

        MeasuredFrames++;
        long frameBytes = 0;
        for (var i = 0; i < _frameSectionBytes.Length; i++)
        {
            var bytes = _frameSectionBytes[i];
            if (bytes <= 0)
                continue;
            frameBytes += bytes;
            _sectionBytes[i] += bytes;
            _sectionFrames[i]++;
        }

        if (frameBytes == 0)
            return;

        FramesWithAllocations++;
        TotalBytes += frameBytes;
        if (frameBytes > WorstFrameBytes)
            WorstFrameBytes = frameBytes;
    }

    public void Report(TextWriter writer)
    {
        writer.WriteLine(
            $"[alloc] {MeasuredFrames} frames measured after {_warmupSeconds:0.#}s warm-up: "
                + $"{FramesWithAllocations} frames allocated, {TotalBytes} bytes total, worst frame {WorstFrameBytes} bytes"
        );
        for (var i = 0; i < _sectionBytes.Length; i++)
        {
            if (_sectionBytes[i] > 0)
                writer.WriteLine($"[alloc]   {SectionNames[i]}: {_sectionBytes[i]} bytes in {_sectionFrames[i]} frames");
        }
    }
}
