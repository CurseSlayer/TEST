using Brutal.OpenGlApi;

namespace Milsim.Rendering.PostFx;

/// <summary>
/// An offscreen colour target: a texture (sampled by later passes) attached to a framebuffer.
/// With <c>samples &gt; 1</c> it also owns a multisampled renderbuffer framebuffer that you draw
/// into, and <see cref="Resolve"/> blits it down to the texture.
/// </summary>
public sealed unsafe class RenderTarget : IDisposable
{
    public readonly int Width;
    public readonly int Height;
    public readonly GlTexture Texture;

    private readonly GlFramebuffer _framebuffer;
    private readonly GlFramebuffer _msaaFramebuffer;
    private readonly GlRenderbuffer _msaaColor;
    private readonly int _samples;

    public RenderTarget(int width, int height, uint internalFormat, uint format, uint type, int samples = 1)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _samples = samples;

        Span<GlTexture> textures = stackalloc GlTexture[1];
        OpenGl.GenTextures(textures);
        Texture = textures[0];
        OpenGl.BindTexture(OpenGl.GL_TEXTURE_2D, Texture.Id);
        OpenGl.TexImage2D(OpenGl.GL_TEXTURE_2D, 0, (int)internalFormat, Width, Height, 0, format, type, null);
        OpenGl.TexParameterFloat(OpenGl.GL_TEXTURE_2D, OpenGl.GL_TEXTURE_MIN_FILTER, (int)OpenGl.GL_LINEAR);
        OpenGl.TexParameterFloat(OpenGl.GL_TEXTURE_2D, OpenGl.GL_TEXTURE_MAG_FILTER, (int)OpenGl.GL_LINEAR);
        OpenGl.TexParameterFloat(OpenGl.GL_TEXTURE_2D, OpenGl.GL_TEXTURE_WRAP_S, (int)OpenGl.GL_CLAMP_TO_EDGE);
        OpenGl.TexParameterFloat(OpenGl.GL_TEXTURE_2D, OpenGl.GL_TEXTURE_WRAP_T, (int)OpenGl.GL_CLAMP_TO_EDGE);
        OpenGl.BindTexture(OpenGl.GL_TEXTURE_2D, 0);

        Span<GlFramebuffer> framebuffers = stackalloc GlFramebuffer[2];
        OpenGl.GenFramebuffers(framebuffers[..(samples > 1 ? 2 : 1)]);
        _framebuffer = framebuffers[0];
        OpenGl.BindFramebuffer(OpenGl.GL_FRAMEBUFFER, _framebuffer);
        OpenGl.FramebufferTexture2D(OpenGl.GL_FRAMEBUFFER, OpenGl.GL_COLOR_ATTACHMENT0, OpenGl.GL_TEXTURE_2D, Texture.Id, 0);
        CheckComplete("resolve");

        if (samples > 1)
        {
            _msaaFramebuffer = framebuffers[1];
            Span<GlRenderbuffer> renderbuffers = stackalloc GlRenderbuffer[1];
            OpenGl.GenRenderbuffers(renderbuffers);
            _msaaColor = renderbuffers[0];
            OpenGl.BindRenderbuffer(OpenGl.GL_RENDERBUFFER, _msaaColor);
            OpenGl.RenderbufferStorageMultisample(OpenGl.GL_RENDERBUFFER, samples, internalFormat, Width, Height);
            OpenGl.BindFramebuffer(OpenGl.GL_FRAMEBUFFER, _msaaFramebuffer);
            OpenGl.FramebufferRenderbuffer(OpenGl.GL_FRAMEBUFFER, OpenGl.GL_COLOR_ATTACHMENT0, OpenGl.GL_RENDERBUFFER, _msaaColor);
            CheckComplete("multisample");
        }

        OpenGl.BindFramebuffer(OpenGl.GL_FRAMEBUFFER, default);
    }

    /// <summary>Binds the framebuffer to draw into (the multisampled one if present) and sets the viewport.</summary>
    public void BindForDrawing()
    {
        OpenGl.BindFramebuffer(OpenGl.GL_FRAMEBUFFER, _samples > 1 ? _msaaFramebuffer : _framebuffer);
        OpenGl.Viewport(0, 0, Width, Height);
    }

    /// <summary>Multisampled targets: resolve the samples into <see cref="Texture"/>.</summary>
    public void Resolve()
    {
        if (_samples <= 1)
            return;
        OpenGl.BindFramebuffer(OpenGl.GL_READ_FRAMEBUFFER, _msaaFramebuffer);
        OpenGl.BindFramebuffer(OpenGl.GL_DRAW_FRAMEBUFFER, _framebuffer);
        OpenGl.BlitFramebuffer(0, 0, Width, Height, 0, 0, Width, Height, OpenGl.GL_COLOR_BUFFER_BIT, OpenGl.GL_NEAREST);
        OpenGl.BindFramebuffer(OpenGl.GL_FRAMEBUFFER, default);
    }

    public void BindTexture(int unit)
    {
        OpenGl.ActiveTexture(OpenGl.GL_TEXTURE0 + (uint)unit);
        OpenGl.BindTexture(OpenGl.GL_TEXTURE_2D, Texture.Id);
    }

    private static void CheckComplete(string what)
    {
        var status = OpenGl.CheckFramebufferStatus(OpenGl.GL_FRAMEBUFFER);
        if (status.Id != OpenGl.GL_FRAMEBUFFER_COMPLETE)
            throw new InvalidOperationException($"Framebuffer ({what}) incomplete: 0x{status.Id:X}");
    }

    public void Dispose()
    {
        OpenGl.DeleteFramebuffers(_samples > 1 ? [_framebuffer, _msaaFramebuffer] : [_framebuffer]);
        if (_samples > 1)
            OpenGl.DeleteRenderbuffers([_msaaColor]);
        OpenGl.DeleteTextures([Texture]);
    }
}
