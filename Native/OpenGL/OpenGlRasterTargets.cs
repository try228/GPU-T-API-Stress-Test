using Silk.NET.OpenGL;

namespace GPU_T.StressTest.Native.OpenGL;

internal sealed unsafe class OpenGlRasterTargets : IDisposable
{
    private readonly GL _gl;
    private readonly uint _width, _height;
    private readonly uint _target, _resolve;
    private readonly List<uint> _buffers = [];
    private readonly bool _stencil;

    public static bool Supports(string? id) => id is "rop_mrt2" or "rop_mrt4" or "rop_mrt8" or "rop_msaa" or "ds_stencil";

    public static int ColorCount(string? id) => id switch
    {
        "rop_mrt2" => 2,
        "rop_mrt4" => 4,
        "rop_mrt8" => 8,
        _ => 1
    };

    public OpenGlRasterTargets(GL gl, string id, uint width, uint height)
    {
        _gl = gl;
        _width = width;
        _height = height;
        _stencil = id == "ds_stencil";
        bool msaa = id == "rop_msaa";
        int colors = ColorCount(id);
        const uint samples = 8;
        if (gl.GetInteger(GLEnum.MaxDrawBuffers) < colors || gl.GetInteger(GLEnum.MaxColorAttachments) < colors)
            throw new NotSupportedException($"The OpenGL context does not expose {colors} render targets.");
        if (msaa && gl.GetInteger(GLEnum.MaxSamples) < samples)
            throw new NotSupportedException("The OpenGL context does not expose 8x multisampling.");

        try
        {
            _target = gl.GenFramebuffer();
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _target);
            GLEnum* drawBuffers = stackalloc GLEnum[colors];
            for (int i = 0; i < colors; i++)
            {
                var slot = (GLEnum)((int)GLEnum.ColorAttachment0 + i);
                AttachBuffer(InternalFormat.Rgba8, slot, msaa ? samples : 1);
                drawBuffers[i] = slot;
            }
            gl.DrawBuffers((uint)colors, drawBuffers);
            if (_stencil)
                AttachBuffer(InternalFormat.Depth24Stencil8, GLEnum.DepthStencilAttachment, 1);
            CheckFramebuffer();

            if (msaa)
            {
                _resolve = gl.GenFramebuffer();
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, _resolve);
                AttachBuffer(InternalFormat.Rgba8, GLEnum.ColorAttachment0, 1);
                CheckFramebuffer();
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
        }
    }

    private void AttachBuffer(InternalFormat format, GLEnum slot, uint samples)
    {
        uint buffer = _gl.GenRenderbuffer();
        _buffers.Add(buffer);
        _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, buffer);
        if (samples > 1)
            _gl.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, samples, format, _width, _height);
        else
            _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, format, _width, _height);
        _gl.FramebufferRenderbuffer(GLEnum.Framebuffer, slot, GLEnum.Renderbuffer, buffer);
    }

    private void CheckFramebuffer()
    {
        var error = _gl.GetError();
        var status = _gl.CheckFramebufferStatus(GLEnum.Framebuffer);
        if (error != GLEnum.NoError || status != GLEnum.FramebufferComplete)
            throw new NotSupportedException($"Could not create the benchmark framebuffer ({error}, {status}).");
    }

    public void Begin()
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _target);
        if (!_stencil) return;
        _gl.ClearStencil(0);
        _gl.StencilMask(0xff);
        _gl.Clear(ClearBufferMask.StencilBufferBit);
        _gl.Enable(EnableCap.StencilTest);
        _gl.StencilFunc(StencilFunction.Always, 0, 0xff);
        _gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.IncrWrap);
        _gl.ColorMask(false, false, false, false);
    }

    public void ResolvePass()
    {
        if (_resolve == 0) return;
        _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _resolve);
        _gl.BlitFramebuffer(0, 0, (int)_width, (int)_height, 0, 0, (int)_width, (int)_height,
            ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
        _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _target);
    }

    public void End()
    {
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        if (!_stencil) return;
        _gl.ColorMask(true, true, true, true);
        _gl.Disable(EnableCap.StencilTest);
    }

    public void Dispose()
    {
        foreach (uint buffer in _buffers) _gl.DeleteRenderbuffer(buffer);
        if (_target != 0) _gl.DeleteFramebuffer(_target);
        if (_resolve != 0) _gl.DeleteFramebuffer(_resolve);
    }
}
