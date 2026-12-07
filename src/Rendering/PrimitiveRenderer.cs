using Brutal.Numerics;
using Brutal.OpenGlApi;
using Milsim.Core;

namespace Milsim.Rendering;

/// <summary>
/// Batched immediate-mode 2D renderer: everything is coloured triangles (x, y, r, g, b, a) written
/// into one preallocated <c>float[]</c> and uploaded with the span overload of
/// <c>OpenGl.BufferData</c>, so a frame performs no managed allocations. Draw calls happen in
/// submission order (painter's algorithm), which the body renderer relies on for layering.
/// </summary>
public sealed class PrimitiveRenderer : IDisposable
{
    private const int FloatsPerVertex = 6;

    // Unit circle table, built once. Circles pick a stride based on size for 12 / 24 / 48 segments.
    private const int CircleTableSegments = 48;
    private static readonly float2[] UnitCircle = BuildUnitCircle();

    private readonly float[] _vertices;
    private readonly GlProgram _program;
    private readonly GlVertexArray _vertexArray;
    private readonly GlBuffer _vertexBuffer;
    private readonly int _viewProjLocation;

    private int _floatCount;
    private float4x4 _viewProjection = float4x4.Identity;
    private bool _disposed;

    /// <summary>Number of GL draw calls issued since the last <see cref="Begin"/>.</summary>
    public int DrawCalls { get; private set; }

    public PrimitiveRenderer(int maxVertices = 1 << 16)
    {
        // Keep whole triangles in one batch.
        maxVertices -= maxVertices % 3;
        _vertices = new float[maxVertices * FloatsPerVertex];

        // Shaders are deleted once linked; the program keeps the compiled code.
        // Compile() / Link() throw GlShader.CompileException / GlProgram.LinkException with the info log.
        using var vertexShader = OpenGl
            .CreateShader(GlShaderType.Vertex)
            .SetSource(
                """
                #version 410 core
                layout (location = 0) in vec2 aPos;
                layout (location = 1) in vec4 aColor;
                uniform mat4 uViewProj;
                out vec4 vColor;
                void main()
                {
                    vColor = aColor;
                    gl_Position = uViewProj * vec4(aPos, 0.0, 1.0);
                }
                """u8
            )
            .Compile();

        using var fragmentShader = OpenGl
            .CreateShader(GlShaderType.Fragment)
            .SetSource(
                """
                #version 410 core
                in vec4 vColor;
                out vec4 FragColor;
                void main()
                {
                    FragColor = vColor;
                }
                """u8
            )
            .Compile();

        _program = OpenGl.CreateProgram().Attach(vertexShader, fragmentShader).Link();
        _viewProjLocation = _program.GetUniformLocation("uViewProj"u8);

        _vertexArray = OpenGl.GenVertexArray().Bind();
        _vertexBuffer = OpenGl.GenBuffer().Bind(GlBindTarget.ArrayBuffer);

        const int stride = FloatsPerVertex * sizeof(float);
        OpenGl.VertexAttribute(new GlAttribute(0, 2, OpenGl.GL_FLOAT, GlScaling.Float, stride, 0));
        OpenGl.VertexAttribute(new GlAttribute(1, 4, OpenGl.GL_FLOAT, GlScaling.Float, stride, 2 * sizeof(float)));
        OpenGl.EnableVertexAttribArray(0);
        OpenGl.EnableVertexAttribArray(1);
    }

    public void Begin(in float4x4 viewProjection)
    {
        _viewProjection = viewProjection;
        _floatCount = 0;
        DrawCalls = 0;
    }

    public void End() => Flush();

    // ---------------------------------------------------------------- primitives

    public void Triangle(float2 a, float2 b, float2 c, float4 color)
    {
        Reserve(3);
        Vertex(a, color);
        Vertex(b, color);
        Vertex(c, color);
    }

    /// <summary>Convex quad, corners in winding order.</summary>
    public void Quad(float2 a, float2 b, float2 c, float2 d, float4 color)
    {
        Reserve(6);
        Vertex(a, color);
        Vertex(b, color);
        Vertex(c, color);
        Vertex(a, color);
        Vertex(c, color);
        Vertex(d, color);
    }

    /// <summary>
    /// Oriented rectangle. <paramref name="forward"/> is a unit vector; <paramref name="halfAlong"/>
    /// extends along it and <paramref name="halfAcross"/> perpendicular to it.
    /// </summary>
    public void Rect(float2 center, float halfAlong, float halfAcross, float2 forward, float4 color)
    {
        var f = forward * halfAlong;
        var s = MathX.Left(forward) * halfAcross;
        Quad(center - f - s, center + f - s, center + f + s, center - f + s, color);
    }

    /// <summary>Axis-aligned rectangle.</summary>
    public void Rect(float2 min, float2 max, float4 color) =>
        Quad(min, new float2(max.X, min.Y), max, new float2(min.X, max.Y), color);

    /// <summary>A segment drawn as a quad of the given world width (GL line widths above 1 are not portable).</summary>
    public void Line(float2 a, float2 b, float width, float4 color)
    {
        var d = b - a;
        var length = d.Length();
        if (length < 1e-6f)
            return;
        var n = MathX.Left(d * (1f / length)) * (width * 0.5f);
        Quad(a - n, b - n, b + n, a + n, color);
    }

    public void Circle(float2 center, float radius, float4 color) =>
        Ellipse(center, radius, radius, new float2(1f, 0f), color);

    /// <summary>Ellipse with radius <paramref name="radiusAlong"/> along the unit vector <paramref name="forward"/>.</summary>
    public void Ellipse(float2 center, float radiusAlong, float radiusAcross, float2 forward, float4 color)
    {
        var maxRadius = MathF.Max(radiusAlong, radiusAcross);
        var stride = maxRadius < 0.12f ? 4 : maxRadius < 0.6f ? 2 : 1;
        var segments = CircleTableSegments / stride;
        Reserve(segments * 3);

        var side = MathX.Left(forward);
        var unit = UnitCircle[0];
        var previous = center + forward * (unit.X * radiusAlong) + side * (unit.Y * radiusAcross);
        for (var i = stride; i <= CircleTableSegments; i += stride)
        {
            unit = UnitCircle[i % CircleTableSegments];
            var current = center + forward * (unit.X * radiusAlong) + side * (unit.Y * radiusAcross);
            Vertex(center, color);
            Vertex(previous, color);
            Vertex(current, color);
            previous = current;
        }
    }

    /// <summary>A thick segment with round caps: limbs, rifle parts.</summary>
    public void Capsule(float2 a, float2 b, float radius, float4 color)
    {
        Line(a, b, radius * 2f, color);
        Circle(a, radius, color);
        Circle(b, radius, color);
    }

    // ---------------------------------------------------------------- batching

    private void Reserve(int vertexCount)
    {
        if (_floatCount + vertexCount * FloatsPerVertex > _vertices.Length)
            Flush();
    }

    private void Vertex(float2 p, float4 color)
    {
        var v = _vertices;
        var i = _floatCount;
        v[i] = p.X;
        v[i + 1] = p.Y;
        v[i + 2] = color.X;
        v[i + 3] = color.Y;
        v[i + 4] = color.Z;
        v[i + 5] = color.W;
        _floatCount = i + FloatsPerVertex;
    }

    private void Flush()
    {
        if (_floatCount == 0)
            return;

        _program.Use();
        _program.Uniform(_viewProjLocation, _viewProjection); // glProgramUniformMatrix4fv, not transposed
        _vertexArray.Bind();
        _vertexBuffer.Bind(GlBindTarget.ArrayBuffer);

        // Orphan + upload only the used slice: the Span<T> overload does not allocate.
        OpenGl.BufferData(GlBindTarget.ArrayBuffer, _vertices.AsSpan(0, _floatCount), GlBufferUsage.StreamDraw);
        OpenGl.Draw(GlTopology.Triangles, _floatCount / FloatsPerVertex, 1, 0, 0);

        DrawCalls++;
        _floatCount = 0;
    }

    private static float2[] BuildUnitCircle()
    {
        var table = new float2[CircleTableSegments];
        for (var i = 0; i < CircleTableSegments; i++)
            table[i] = MathX.Dir(i * MathF.Tau / CircleTableSegments);
        return table;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        // Vertex arrays and buffers are not IDisposable; delete them while the context still exists.
        OpenGl.DeleteVertexArrays([_vertexArray]);
        OpenGl.DeleteBuffers([_vertexBuffer]);
        _program.Dispose();
    }
}
