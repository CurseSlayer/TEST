using System.Text;
using Brutal.OpenGlApi;

namespace Milsim.Rendering.PostFx;

/// <summary>
/// A fragment shader run over the whole viewport. The vertex stage builds one oversized triangle
/// from <c>gl_VertexID</c>, so no vertex buffer is needed; core profile still needs a VAO bound,
/// so the pipeline keeps an empty one. <c>vUv</c> runs 0..1 across the target.
/// </summary>
public sealed class FullscreenShader : IDisposable
{
    private const string VertexSource =
        """
        #version 410 core
        out vec2 vUv;
        void main()
        {
            vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
            vUv = p;
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    public readonly GlProgram Program;

    public FullscreenShader(string fragmentSource)
    {
        // Startup only: shader sources are C# strings here, uploaded once.
        using var vertex = OpenGl.CreateShader(GlShaderType.Vertex).SetSource(VertexSource).Compile();
        using var fragment = OpenGl.CreateShader(GlShaderType.Fragment).SetSource(fragmentSource).Compile();
        Program = OpenGl.CreateProgram().Attach(vertex, fragment).Link();
    }

    /// <summary>Uniform location by name; call at startup and cache the result.</summary>
    public int Location(string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name + "\0");
        return Program.GetUniformLocation(bytes);
    }

    public void Draw(GlVertexArray emptyVertexArray)
    {
        Program.Use();
        emptyVertexArray.Bind();
        OpenGl.Draw(GlTopology.Triangles, 3, 1, 0, 0);
    }

    public void Dispose() => Program.Dispose();
}
