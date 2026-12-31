using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Xaml.Controls;
using ProPlayer.Media;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace ProPlayer.Rendering;

/// <summary>
/// Rounded-rectangle frosted glass region in render-target pixel coordinates.
/// Regions with non-positive size or Opacity &lt;= 0.001 are skipped.
/// </summary>
public readonly record struct GlassRegion(
    float X, float Y, float Width, float Height,
    float CornerRadius, float Opacity, float ShadowStrength = 1f);

/// <summary>
/// D3D11 presentation for the SwapChainPanel: YUV/RGBA planes in, shader does
/// colour conversion, range expansion and alpha compositing over a checkerboard.
/// </summary>
public sealed class VideoRenderer : IDisposable
{
    private const int MaxPlanes = 6;
    private const int DxgiStatusOccluded = 0x087A0001;

    private sealed class ProjectorTarget : IDisposable
    {
        public int Id { get; }
        public IDXGISwapChain1 SwapChain { get; }
        public ID3D11RenderTargetView Rtv { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }

        public ProjectorTarget(int id, IDXGISwapChain1 swapChain, ID3D11RenderTargetView rtv, int width, int height)
        {
            Id = id;
            SwapChain = swapChain;
            Rtv = rtv;
            Width = width;
            Height = height;
        }

        public void Dispose()
        {
            Rtv.Dispose();
            SwapChain.Dispose();
        }
    }

    private SwapChainPanel _panel;
    private readonly List<ProjectorTarget> _projectors = new();
    private int _nextProjectorId = 1;

    private ID3D11Device _device = null!;
    private ID3D11DeviceContext _context = null!;
    private IDXGISwapChain1 _swapChain = null!;
    private ID3D11RenderTargetView _rtv = null!;
    private ID3D11VertexShader _vs = null!;
    private ID3D11PixelShader _ps = null!;
    private ID3D11Buffer _cb = null!;
    private ID3D11SamplerState _sampler = null!;

    private readonly ID3D11Texture2D?[] _textures = new ID3D11Texture2D?[MaxPlanes];
    private readonly ID3D11ShaderResourceView?[] _srvs = new ID3D11ShaderResourceView?[MaxPlanes];
    private readonly int[] _texW = new int[MaxPlanes];
    private readonly int[] _texH = new int[MaxPlanes];
    private readonly Format[] _texFormat = new Format[MaxPlanes];

    private ID3D11Texture3D? _lutTex;
    private ID3D11ShaderResourceView? _lutSrv;
    private int _lutSize;
    private Vector3 _lutDomainMin = Vector3.Zero;
    private Vector3 _lutDomainMax = Vector3.One;

    private int _width;
    private int _height;

    private int _videoW;
    private int _videoH;
    private int _layout;
    private int _depth = 8;
    private bool _hasAlpha;
    private int _colorSpace;
    private int _colorRange;
    private int _colorTrc;
    private int _rotation;
    private bool _swapChainIsHdr;

    public bool IsHdrDisplay { get; private set; }

    private bool _initialized;
    private bool _checkerboard = true;
    private float _zoom = 1f;
    private float _panX;
    private float _panY;

    public float Zoom => _zoom;
    public float PanX => _panX;
    public float PanY => _panY;

    public const float MinZoom = 0.05f;
    public const float MaxZoom = 12f;

    public void SetViewTransform(float zoom, float panX, float panY)
    {
        float clampedZoom = float.IsFinite(zoom) ? Math.Clamp(zoom, MinZoom, MaxZoom) : 1f;
        float nextPanX = float.IsFinite(panX) ? panX : 0f;
        float nextPanY = float.IsFinite(panY) ? panY : 0f;
        if (MathF.Abs(clampedZoom - _zoom) > 1e-4f || MathF.Abs(nextPanX - _panX) > 0.05f || MathF.Abs(nextPanY - _panY) > 0.05f)
            _dirty = true;
        _zoom = clampedZoom;
        _panX = nextPanX;
        _panY = nextPanY;
        ClampPan();
    }

    public void ResetViewTransform() => SetViewTransform(1f, 0f, 0f);

    public void ZoomAt(float newZoom, float focusPixelX, float focusPixelY)
    {
        float oldZoom = Math.Max(MinZoom, _zoom);
        float clampedNewZoom = float.IsFinite(newZoom) ? Math.Clamp(newZoom, MinZoom, MaxZoom) : 1f;

        if (!float.IsFinite(focusPixelX)) focusPixelX = _width * 0.5f;
        if (!float.IsFinite(focusPixelY)) focusPixelY = _height * 0.5f;

        float cx = focusPixelX - _width * 0.5f;
        float cy = focusPixelY - _height * 0.5f;
        float ratio = clampedNewZoom / oldZoom;
        float newPanX = cx - (cx - _panX) * ratio;
        float newPanY = cy - (cy - _panY) * ratio;
        SetViewTransform(clampedNewZoom, newPanX, newPanY);
    }

    private void ClampPan()
    {
        if (_videoW <= 0 || _videoH <= 0 || _width <= 0 || _height <= 0)
            return;

        double videoW = _rotation is 1 or 3 ? _videoH : _videoW;
        double videoH = _rotation is 1 or 3 ? _videoW : _videoH;
        double scale = Math.Min(_width / videoW, _height / videoH);
        double scaledW = videoW * scale * _zoom;
        double scaledH = videoH * scale * _zoom;
        // Allow free canvas panning (including zoomed-out 5%-100% via MMB) while keeping a visible edge on-screen.
        double marginX = Math.Min(scaledW * 0.5, 24.0);
        double marginY = Math.Min(scaledH * 0.5, 24.0);
        float maxPanX = (float)Math.Max(0.0, (scaledW + _width) * 0.5 - marginX);
        float maxPanY = (float)Math.Max(0.0, (scaledH + _height) * 0.5 - marginY);
        _panX = Math.Clamp(_panX, -maxPanX, maxPanX);
        _panY = Math.Clamp(_panY, -maxPanY, maxPanY);
    }

    // Offscreen scene + two blur levels for the frosted chrome strips.
    private ID3D11VertexShader? _blitVs;
    private ID3D11PixelShader? _blitPs;
    private ID3D11Buffer? _blitCb;
    private ID3D11BlendState? _alphaBlend;
    private ID3D11Texture2D? _sceneTex, _blurATex, _blurBTex, _blurCTex, _blurDTex;
    private ID3D11RenderTargetView? _sceneRtv, _blurARtv, _blurBRtv, _blurCRtv, _blurDRtv;
    private ID3D11ShaderResourceView? _sceneSrv, _blurASrv, _blurBSrv, _blurCSrv, _blurDSrv;
    private int _sceneW, _sceneH, _blurAW, _blurAH, _blurBW, _blurBH, _blurCW, _blurCH, _blurDW, _blurDH;
    private int _blurTopPx, _blurBottomPx;
    private float _blurBottomOpacity = 1f;
    private GlassRegion _glassPrimary, _glassSecondary, _glassTopPill, _glassHud, _glassWaveform;
    private bool _blurEnabled = true;
    private bool _dirty = true;

    public void MarkDirty() => _dirty = true;

    public void SetBlurEnabled(bool enabled)
    {
        if (_blurEnabled == enabled) return;
        _blurEnabled = enabled;
        _dirty = true;
    }

    public void SetChromeBlur(int topPixels, int bottomPixels, float bottomOpacity = 1f)
    {
        int top = Math.Max(0, topPixels);
        int bot = Math.Max(0, bottomPixels);
        float op = Math.Clamp(bottomOpacity, 0f, 1f);
        if (_blurTopPx == top && _blurBottomPx == bot && MathF.Abs(_blurBottomOpacity - op) < 0.0005f)
            return;
        _blurTopPx = top;
        _blurBottomPx = bot;
        _blurBottomOpacity = op;
        _dirty = true;
    }

    public void SetGlassRegions(
        GlassRegion primary,
        GlassRegion secondary = default,
        GlassRegion topPill = default,
        GlassRegion hud = default,
        GlassRegion waveform = default)
    {
        if (_glassPrimary == primary && _glassSecondary == secondary &&
            _glassTopPill == topPill && _glassHud == hud && _glassWaveform == waveform)
            return;
        _glassPrimary = primary;
        _glassSecondary = secondary;
        _glassTopPill = topPill;
        _glassHud = hud;
        _glassWaveform = waveform;
        _dirty = true;
    }

    public void SetCheckerboard(bool on)
    {
        if (_checkerboard == on) return;
        _checkerboard = on;
        _dirty = true;
    }

    private static bool IsRegionVisible(in GlassRegion r) =>
        r.Width > 0f && r.Height > 0f && r.Opacity > 0.001f;

    public void SetLut(Lut3D? lut)
    {
        if (!_initialized) return;

        _lutSrv?.Dispose();
        _lutTex?.Dispose();
        _lutSrv = null;
        _lutTex = null;

        if (lut is null)
        {
            _lutSize = 0;
            _lutDomainMin = Vector3.Zero;
            _lutDomainMax = Vector3.One;
            _dirty = true;
            UpdateSwapChainColorSpace();
            return;
        }

        int size = lut.Size;
        long requiredFloats = (long)size * size * size * 4;
        if (size < 2 || size > 128 || lut.Data is null || lut.Data.Length < requiredFloats)
        {
            _lutSize = 0;
            _lutDomainMin = Vector3.Zero;
            _lutDomainMax = Vector3.One;
            throw new ArgumentException($"Invalid 3D LUT data (size={size}).", nameof(lut));
        }

        var desc = new Texture3DDescription
        {
            Width = (uint)size,
            Height = (uint)size,
            Depth = (uint)size,
            MipLevels = 1,
            Format = Format.R32G32B32A32_Float,
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None,
        };

        uint rowPitch = (uint)(size * 16);
        uint depthPitch = (uint)(size * size * 16);

        var tex = _device.CreateTexture3D(desc);
        _context.UpdateSubresource<float>(
            new ReadOnlySpan<float>(lut.Data, 0, (int)requiredFloats), tex, 0u, rowPitch, depthPitch, null);

        _lutTex = tex;
        _lutSrv = _device.CreateShaderResourceView(tex, null);
        _lutSize = size;
        _lutDomainMin = lut.DomainMin;
        _lutDomainMax = lut.DomainMax;
        _dirty = true;
        UpdateSwapChainColorSpace();
    }

    public VideoRenderer(SwapChainPanel panel)
    {
        _panel = panel;
        Init();
    }

    public bool HasFrame { get; private set; }
    public bool HasProjectors => _projectors.Count > 0;

    public int AddProjector(SwapChainPanel panel)
    {
        if (!_initialized) return -1;

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();

        int width = Math.Max(1, (int)Math.Round(panel.ActualWidth * panel.CompositionScaleX));
        int height = Math.Max(1, (int)Math.Round(panel.ActualHeight * panel.CompositionScaleY));

        var desc = new SwapChainDescription1
        {
            Width = (uint)width,
            Height = (uint)height,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Vortice.DXGI.Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied,
            Flags = SwapChainFlags.None,
        };

        IDXGISwapChain1? swapChain = null;
        ID3D11RenderTargetView? rtv = null;
        try
        {
            swapChain = factory.CreateSwapChainForComposition(_device, desc, null!);
            SwapChainPanelInterop.SetSwapChain(panel, swapChain.NativePointer);
            using (var backBuffer = swapChain.GetBuffer<ID3D11Texture2D>(0))
                rtv = _device.CreateRenderTargetView(backBuffer, null);

            int id = _nextProjectorId++;
            _projectors.Add(new ProjectorTarget(id, swapChain, rtv, width, height));
            return id;
        }
        catch
        {
            rtv?.Dispose();
            swapChain?.Dispose();
            throw;
        }
    }

    public void ResizeProjector(int id, int pixelWidth, int pixelHeight)
    {
        if (!_initialized) return;

        ProjectorTarget? proj = null;
        for (int i = 0; i < _projectors.Count; i++)
        {
            if (_projectors[i].Id == id)
            {
                proj = _projectors[i];
                break;
            }
        }
        if (proj is null) return;

        pixelWidth = Math.Max(1, pixelWidth);
        pixelHeight = Math.Max(1, pixelHeight);
        if (pixelWidth == proj.Width && pixelHeight == proj.Height) return;

        _context.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null!);
        proj.Rtv.Dispose();
        proj.SwapChain.ResizeBuffers(2u, (uint)pixelWidth, (uint)pixelHeight, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
        using (var backBuffer = proj.SwapChain.GetBuffer<ID3D11Texture2D>(0))
            proj.Rtv = _device.CreateRenderTargetView(backBuffer, null);

        proj.Width = pixelWidth;
        proj.Height = pixelHeight;
        _dirty = true;
    }

    public void RemoveProjector(int id)
    {
        for (int i = 0; i < _projectors.Count; i++)
        {
            if (_projectors[i].Id == id)
            {
                var proj = _projectors[i];
                _projectors.RemoveAt(i);
                if (_initialized)
                    _context.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null!);
                proj.Dispose();
                return;
            }
        }
    }

    public void SetVideoInfo(MediaInfo info)
    {
        _videoW = info.Width;
        _videoH = info.Height;
        _layout = 0;
        _depth = info.BitDepth;
        _hasAlpha = info.HasAlpha;
        _colorSpace = info.ColorSpace;
        _colorRange = info.ColorRange;
        _colorTrc = info.ColorTrc;
        _rotation = info.Rotation / 90;
        HasFrame = false;
        _dirty = true;
        UpdateSwapChainColorSpace();
    }

    private void UpdateSwapChainColorSpace()
    {
        if (!_initialized) return;
        bool wantHdr = IsHdrDisplay && (_colorTrc is 16 or 18) && _lutSize == 0;
        if (wantHdr == _swapChainIsHdr) return;

        try
        {
            using var sc3 = _swapChain.QueryInterfaceOrNull<IDXGISwapChain3>();
            if (sc3 is null)
            {
                _swapChainIsHdr = false;
                return;
            }

            if (wantHdr)
            {
                var support = sc3.CheckColorSpaceSupport(ColorSpaceType.RgbFullG2084NoneP2020);
                if ((support & SwapChainColorSpaceSupportFlags.Present) != 0)
                {
                    sc3.SetColorSpace1(ColorSpaceType.RgbFullG2084NoneP2020);
                    _swapChainIsHdr = true;
                    return;
                }
                _swapChainIsHdr = false;
            }
            else
            {
                sc3.SetColorSpace1(ColorSpaceType.RgbFullG22NoneP709);
                _swapChainIsHdr = false;
            }
        }
        catch
        {
            _swapChainIsHdr = false;
        }
    }

    private void Init()
    {
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 };
        Result r;

        try
        {
            r = D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Hardware,
                DeviceCreationFlags.BgraSupport, levels, out _device, out _context);
        }
        catch
        {
            r = D3D11.D3D11CreateDevice((IDXGIAdapter?)null, DriverType.Hardware,
                DeviceCreationFlags.BgraSupport,
                new[] { FeatureLevel.Level_11_0 }, out _device, out _context);
        }
        r.CheckError();

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();

        try
        {
            if (adapter.EnumOutputs(0u, out var output).Success && output is not null)
            {
                using (output)
                using (var output6 = output.QueryInterfaceOrNull<IDXGIOutput6>())
                {
                    if (output6 is not null)
                        IsHdrDisplay = output6.Description1.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020;
                }
            }
        }
        catch
        {
            IsHdrDisplay = false;
        }

        _width = Math.Max(1, (int)(_panel.ActualWidth * _panel.CompositionScaleX));
        _height = Math.Max(1, (int)(_panel.ActualHeight * _panel.CompositionScaleY));

        var desc = new SwapChainDescription1
        {
            Width = (uint)_width,
            Height = (uint)_height,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Vortice.DXGI.Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = Vortice.DXGI.AlphaMode.Premultiplied,
            Flags = SwapChainFlags.None,
        };

        _swapChain = factory.CreateSwapChainForComposition(_device, desc, null!);
        SwapChainPanelInterop.SetSwapChain(_panel, _swapChain.NativePointer);

        using (var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0))
            _rtv = _device.CreateRenderTargetView(backBuffer, null);

        _vs = _device.CreateVertexShader(CompileShader(ShaderSource, "VSMain", "vs_5_0"), null!);
        _ps = _device.CreatePixelShader(CompileShader(ShaderSource, "PSMain", "ps_5_0"), null!);

        _cb = _device.CreateBuffer(
            (uint)Marshal.SizeOf<ShaderParams>(),
            BindFlags.ConstantBuffer,
            ResourceUsage.Default,
            CpuAccessFlags.None,
            ResourceOptionFlags.None,
            0u);

        _sampler = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            MipLODBias = 0,
            MaxAnisotropy = 1,
            ComparisonFunc = ComparisonFunction.Never,
            BorderColor = new Color4(0, 0, 0, 0),
            MinLOD = 0,
            MaxLOD = float.MaxValue,
        });

        _blitVs = _device.CreateVertexShader(CompileShader(BlitShaderSource, "VSBlit", "vs_5_0"), null!);
        _blitPs = _device.CreatePixelShader(CompileShader(BlitShaderSource, "PSBlit", "ps_5_0"), null!);
        _blitCb = _device.CreateBuffer(
            (uint)Marshal.SizeOf<BlitParams>(),
            BindFlags.ConstantBuffer,
            ResourceUsage.Default,
            CpuAccessFlags.None,
            ResourceOptionFlags.None,
            0u);
        var blendDesc = new BlendDescription { AlphaToCoverageEnable = false, IndependentBlendEnable = false };
        blendDesc.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true,
            SourceBlend = Blend.SourceAlpha,
            DestinationBlend = Blend.InverseSourceAlpha,
            BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = Blend.One,
            DestinationBlendAlpha = Blend.InverseSourceAlpha,
            BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All,
        };
        _alphaBlend = _device.CreateBlendState(blendDesc);

        _initialized = true;
        CreateSceneTargets();
    }

    private void CreateSceneTargets()
    {
        ReleaseSceneTargets();

        _sceneW = Math.Max(2, _width);
        _sceneH = Math.Max(2, _height);
        // Quarter-resolution ping-pong targets for 9-tap separable optical Gaussian blur (zero blocky artifacts)
        _blurAW = Math.Max(2, _sceneW / 4);
        _blurAH = Math.Max(2, _sceneH / 4);
        _blurBW = _blurAW;
        _blurBH = _blurAH;
        _blurCW = Math.Max(2, _sceneW / 16);
        _blurCH = Math.Max(2, _sceneH / 16);
        _blurDW = Math.Max(2, _sceneW / 32);
        _blurDH = Math.Max(2, _sceneH / 32);

        CreateTarget(_sceneW, _sceneH, out _sceneTex, out _sceneRtv, out _sceneSrv);
        CreateTarget(_blurAW, _blurAH, out _blurATex, out _blurARtv, out _blurASrv);
        CreateTarget(_blurBW, _blurBH, out _blurBTex, out _blurBRtv, out _blurBSrv);
        CreateTarget(_blurCW, _blurCH, out _blurCTex, out _blurCRtv, out _blurCSrv);
        CreateTarget(_blurDW, _blurDH, out _blurDTex, out _blurDRtv, out _blurDSrv);
    }

    private void CreateTarget(int w, int h, out ID3D11Texture2D tex,
                              out ID3D11RenderTargetView rtv, out ID3D11ShaderResourceView srv)
    {
        var desc = new Texture2DDescription
        {
            Width = (uint)w,
            Height = (uint)h,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R8G8B8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None,
        };
        tex = _device.CreateTexture2D(desc);
        rtv = _device.CreateRenderTargetView(tex, null);
        srv = _device.CreateShaderResourceView(tex, null);
    }

    private void ReleaseSceneTargets()
    {
        _sceneSrv?.Dispose(); _sceneRtv?.Dispose(); _sceneTex?.Dispose();
        _blurASrv?.Dispose(); _blurARtv?.Dispose(); _blurATex?.Dispose();
        _blurBSrv?.Dispose(); _blurBRtv?.Dispose(); _blurBTex?.Dispose();
        _blurCSrv?.Dispose(); _blurCRtv?.Dispose(); _blurCTex?.Dispose();
        _blurDSrv?.Dispose(); _blurDRtv?.Dispose(); _blurDTex?.Dispose();
        _sceneSrv = _blurASrv = _blurBSrv = _blurCSrv = _blurDSrv = null;
        _sceneRtv = _blurARtv = _blurBRtv = _blurCRtv = _blurDRtv = null;
        _sceneTex = _blurATex = _blurBTex = _blurCTex = _blurDTex = null;
    }

    public void ReattachPanel(SwapChainPanel panel)
    {
        if (!_initialized) return;
        try { SwapChainPanelInterop.SetSwapChain(_panel, IntPtr.Zero); } catch { }
        _panel = panel;
        SwapChainPanelInterop.SetSwapChain(_panel, _swapChain.NativePointer);
    }

    public void Resize(int pixelWidth, int pixelHeight)
    {
        if (!_initialized) return;
        pixelWidth = Math.Max(1, pixelWidth);
        pixelHeight = Math.Max(1, pixelHeight);
        if (pixelWidth == _width && pixelHeight == _height) return;

        _context.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null!);
        _rtv.Dispose();
        _swapChain.ResizeBuffers(2u, (uint)pixelWidth, (uint)pixelHeight, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
        using (var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0))
            _rtv = _device.CreateRenderTargetView(backBuffer, null);

        _width = pixelWidth;
        _height = pixelHeight;
        ClampPan();
        CreateSceneTargets();
        _dirty = true;
    }

    public void Upload(VideoFrame frame)
    {
        if (!_initialized) return;

        _layout = frame.Layout;
        _depth = frame.Depth;
        _hasAlpha = frame.HasAlpha;
        _videoW = frame.Width;
        _videoH = frame.Height;
        if (frame.ColorSpace != 0) _colorSpace = frame.ColorSpace;
        if (frame.ColorRange != 0) _colorRange = frame.ColorRange;
        if (frame.ColorTrc != 0 && frame.ColorTrc != _colorTrc)
        {
            _colorTrc = frame.ColorTrc;
            UpdateSwapChainColorSpace();
        }

        int planes = frame.Layout is 1 or 4 ? 1 : frame.Planes.Length;
        bool wide = frame.Depth > 8;

        for (int p = 0; p < planes; p++)
        {
            Format format;
            int slot;

            if (frame.Layout == 1)
            {
                format = Format.R8G8B8A8_UNorm;
                slot = 4;
            }
            else if (frame.Layout == 4)
            {
                // packed premultiplied BGRA8 (WIC photos); hardware swizzles to RGBA on sample
                format = Format.B8G8R8A8_UNorm;
                slot = 4;
            }
            else if (frame.Layout == 3)
            {
                // semi-planar: plane 0 = luma, plane 1 = interleaved chroma
                format = p == 1
                    ? (wide ? Format.R16G16_UNorm : Format.R8G8_UNorm)
                    : (wide ? Format.R16_UNorm : Format.R8_UNorm);
                slot = p == 1 ? 5 : 0;
            }
            else
            {
                format = wide ? Format.R16_UNorm : Format.R8_UNorm;
                slot = p;
            }

            var tex = EnsureTexture(slot, frame.PlaneWidth[p], frame.PlaneHeight[p], format);
            _context.UpdateSubresource<byte>(
                new ReadOnlySpan<byte>(frame.Planes[p]), tex, 0u, (uint)frame.RowPitch[p], 0u, null);
        }



        HasFrame = true;
        _dirty = true;
    }

    private ID3D11Texture2D EnsureTexture(int slot, int w, int h, Format format)
    {
        if (_textures[slot] != null && _texW[slot] == w && _texH[slot] == h && _texFormat[slot] == format)
            return _textures[slot]!;

        _srvs[slot]?.Dispose();
        _textures[slot]?.Dispose();

        var desc = new Texture2DDescription
        {
            Width = (uint)w,
            Height = (uint)h,
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None,
        };

        var tex = _device.CreateTexture2D(desc);
        _textures[slot] = tex;
        _srvs[slot] = _device.CreateShaderResourceView(tex, null);
        _texW[slot] = w;
        _texH[slot] = h;
        _texFormat[slot] = format;
        return tex;
    }

    public void Render()
    {
        if (!_initialized || _sceneRtv is null || !_dirty) return;
        _dirty = false;

        bool transparentAlpha = HasFrame && _hasAlpha && !_checkerboard;
        bool hasVideo = HasFrame && _videoW > 0 && _videoH > 0;
        var clearColor = transparentAlpha ? new Color4(0f, 0f, 0f, 0f) : new Color4(0.035f, 0.035f, 0.042f, 1f);

        bool anyBlurVisible = _blurEnabled && (
            _blurTopPx > 0 ||
            (_blurBottomPx > 0 && _blurBottomOpacity > 0.001f) ||
            IsRegionVisible(_glassPrimary) ||
            IsRegionVisible(_glassSecondary) ||
            IsRegionVisible(_glassTopPill) ||
            IsRegionVisible(_glassHud) ||
            IsRegionVisible(_glassWaveform));

        if (!anyBlurVisible)
        {
            // Fast path: draw directly to swapchain backbuffer — zero offscreen copy, zero Gaussian blur passes!
            _context.OMSetRenderTargets(_rtv, null!);
            _context.OMSetBlendState(null);
            _context.ClearRenderTargetView(_rtv, clearColor);

            if (hasVideo)
            {
                ClampPan();
                DrawVideoPass(_width, _height, _zoom, _panX, _panY, _checkerboard, forceOpaqueBlack: false);
            }
        }
        else
        {
            // 1) video goes into an offscreen scene texture
            _context.OMSetRenderTargets(_sceneRtv, null!);
            _context.OMSetBlendState(null);
            _context.ClearRenderTargetView(_sceneRtv, clearColor);

            if (hasVideo)
            {
                ClampPan();
                DrawVideoPass(_width, _height, _zoom, _panX, _panY, _checkerboard, forceOpaqueBlack: false);
            }

            // 2) quarter-res dual-pass 9-tap separable optical Gaussian blur (silky-smooth, zero pixel blocks)
            Blit(_sceneSrv!, _blurARtv, 0, 0, _blurAW, _blurAH, 1f / _blurAW, 1f / _blurAH);
            BlitGaussian(_blurASrv!, _blurBRtv!, _blurAW, _blurAH, 1.6f / _blurAW, 0f);
            BlitGaussian(_blurBSrv!, _blurARtv!, _blurAW, _blurAH, 0f, 1.6f / _blurAH);
            BlitGaussian(_blurASrv!, _blurBRtv!, _blurAW, _blurAH, 3.2f / _blurAW, 0f);
            BlitGaussian(_blurBSrv!, _blurARtv!, _blurAW, _blurAH, 0f, 3.2f / _blurAH);

            // 3) present the sharp scene (direct overwrite to preserve premultiplied alpha 0..1)
            _context.OMSetRenderTargets(_rtv, null!);
            _context.OMSetBlendState(null);
            Blit(_sceneSrv!, null, 0, 0, _width, _height, 1f / _width, 1f / _height);

            // 4) frosted strips behind the top/bottom chrome (alpha-graded, no hard edge)
            if (_blurTopPx > 0)
                Blit(_blurASrv!, null, 0, 0, _width, _blurTopPx, 1f / _width, 1f / _height, useAlphaBlend: true);

            if (_blurBottomPx > 0 && _blurBottomOpacity > 0.001f)
            {
                int top = _height - _blurBottomPx;
                int fadeEnd = top + (int)(_blurBottomPx * 0.72f);
                Blit(_blurASrv!, null, 0, top, _width, _blurBottomPx,
                     1f / _width, 1f / _height, top, fadeEnd, _blurBottomOpacity, useAlphaBlend: true);
            }

            // 5) rounded-rect frosted glass regions — all sample the single shared _blurASrv pass
            BlitGlassRegion(_glassPrimary);
            BlitGlassRegion(_glassSecondary);
            BlitGlassRegion(_glassTopPill);
            BlitGlassRegion(_glassHud);
            BlitGlassRegion(_glassWaveform);
        }

        // 6) zero-copy clean projector outputs (submit without waiting on extra vsync)
        RenderProjectors(hasVideo);

        // Present(0): CompositionTarget.Rendering is already paced by DWM VSync; avoid blocking UI thread.
        _swapChain.Present(0u, PresentFlags.None);
    }

    private void DrawVideoPass(int targetW, int targetH, float zoom, float panX, float panY,
                               bool checkerboard, bool forceOpaqueBlack)
    {
        double videoW = _rotation is 1 or 3 ? _videoH : _videoW;
        double videoH = _rotation is 1 or 3 ? _videoW : _videoH;

        double scale = Math.Min(targetW / videoW, targetH / videoH);
        double dw = Math.Max(1.0, videoW * scale * zoom);
        double dh = Math.Max(1.0, videoH * scale * zoom);
        double dx = (targetW - dw) * 0.5 + panX;
        double dy = (targetH - dh) * 0.5 + panY;

        // Keep viewport within render-target bounds; zoom/pan transform happens in PSMain UV space
        // so arbitrarily high zoom on 4K/8K media never hits D3D11's 32767 viewport limit.
        _context.RSSetViewport(new Viewport(0f, 0f, targetW, targetH));
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_vs);
        _context.PSSetShader(_ps);
        _context.VSSetConstantBuffer(0u, _cb);
        _context.PSSetConstantBuffer(0u, _cb);
        _context.PSSetSampler(0u, _sampler);

        for (uint p = 0; p < MaxPlanes; p++)
        {
            var srv = _srvs[p];
            if (srv is not null) _context.PSSetShaderResource(p, srv);
        }
        if (_lutSrv is not null) _context.PSSetShaderResource(6u, _lutSrv);

        UpdateConstants((float)dx, (float)dy, (float)(1.0 / dw), (float)(1.0 / dh), checkerboard, forceOpaqueBlack);
        _context.Draw(3u, 0u);
    }

    private void RenderProjectors(bool hasVideo)
    {
        if (_projectors.Count == 0) return;

        var black = new Color4(0f, 0f, 0f, 1f);
        for (int i = 0; i < _projectors.Count; i++)
        {
            var proj = _projectors[i];
            _context.OMSetRenderTargets(proj.Rtv, null!);
            _context.OMSetBlendState(null);
            _context.ClearRenderTargetView(proj.Rtv, black);

            if (hasVideo)
                DrawVideoPass(proj.Width, proj.Height, 1f, 0f, 0f, checkerboard: false, forceOpaqueBlack: true);

            try
            {
                var hr = proj.SwapChain.Present(0u, PresentFlags.None);
                if (hr.Code == DxgiStatusOccluded)
                    continue;
            }
            catch (SharpGenException ex) when (ex.HResult == DxgiStatusOccluded)
            {
                // Window is occluded; ignore cleanly.
            }
        }

        _context.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null!);
    }

    private void Blit(ID3D11ShaderResourceView src, ID3D11RenderTargetView? rtv,
                      int x, int y, int w, int h, float invW, float invH,
                      float fadeStart = 0f, float fadeEnd = 0f, float opacity = 1f,
                      bool useAlphaBlend = false)
    {
        var p = new BlitParams
        {
            InvSize = new Vector2(invW, invH),
            Grad = new Vector4(fadeStart, fadeEnd, fadeEnd > fadeStart ? 1f : 0f, Math.Clamp(opacity, 0f, 1f)),
            RectParams = new Vector4(0f, 1f, 0f, useAlphaBlend && fadeEnd <= fadeStart ? 1f : 0f),
        };
        DrawBlit(src, rtv, x, y, w, h, ref p, useAlphaBlend);
    }

    private void BlitGaussian(ID3D11ShaderResourceView src, ID3D11RenderTargetView rtv,
                              int w, int h, float stepX, float stepY)
    {
        var p = new BlitParams
        {
            InvSize = new Vector2(1f / w, 1f / h),
            Pad = new Vector2(stepX, stepY),
        };
        DrawBlit(src, rtv, 0, 0, w, h, ref p, useAlphaBlend: false);
    }

    private void BlitGlassRegion(GlassRegion region)
    {
        if (!(region.Width > 0f) || !(region.Height > 0f) || !(region.Opacity > 0.001f))
            return;

        // Generous 96px padding with true Gaussian shadow falloff (sigma=26px -> <0.0001 at 80px, zero clipping)
        const float shadowPad = 96f;
        float rx = region.X;
        float ry = region.Y;
        float rw = region.Width;
        float rh = region.Height;
        if (rw <= 0f || rh <= 0f)
            return;

        int vx = Math.Max(0, (int)MathF.Floor(rx - shadowPad));
        int vy = Math.Max(0, (int)MathF.Floor(ry - shadowPad));
        int vr = Math.Min(_width, (int)MathF.Ceiling(rx + rw + shadowPad));
        int vb = Math.Min(_height, (int)MathF.Ceiling(ry + rh + shadowPad + 16f));
        int vw = vr - vx;
        int vh = vb - vy;
        if (vw <= 0 || vh <= 0)
            return;

        var p = new BlitParams
        {
            InvSize = new Vector2(1f / _width, 1f / _height),
            Grad = new Vector4(0f, 0f, 0f, Math.Clamp(region.ShadowStrength, 0f, 1.5f)),
            RectOrigin = new Vector4(rx, ry, rw, rh),
            RectParams = new Vector4(MathF.Max(0f, region.CornerRadius), Math.Clamp(region.Opacity, 0f, 1f), 1f, 0f),
        };
        DrawBlit(_blurASrv!, null, vx, vy, vw, vh, ref p, useAlphaBlend: true);
    }

    private void DrawBlit(ID3D11ShaderResourceView src, ID3D11RenderTargetView? rtv,
                          int x, int y, int w, int h, ref BlitParams p, bool useAlphaBlend)
    {
        // Unbind SRV slot 0 before binding a new RTV to avoid D3D11 SRV/RTV ping-pong hazards
        // (without this, D3D11 silently nulls out _blurASrv/_blurBSrv and the blur texture vanishes).
        if (rtv is not null)
        {
            _context.PSSetShaderResource(0u, null!);
            _context.OMSetRenderTargets(rtv, null!);
        }
        _context.RSSetViewport(new Viewport(x, y, w, h));
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_blitVs);
        _context.PSSetShader(_blitPs);
        _context.PSSetShaderResource(0, src);
        _context.PSSetSampler(0, _sampler);
        _context.OMSetBlendState(useAlphaBlend ? _alphaBlend : null);
        _context.VSSetConstantBuffer(0, _blitCb);
        _context.PSSetConstantBuffer(0, _blitCb);
        _context.UpdateSubresource(MemoryMarshal.CreateReadOnlySpan(ref p, 1), _blitCb!, 0u, 0u, 0u, null);
        _context.Draw(3u, 0u);
        _context.PSSetShaderResource(0u, null!);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlitParams
    {
        public Vector2 InvSize;
        public Vector2 Pad;
        public Vector4 Grad;       // xy: fade start/end (target pixels), z: enabled, w: opacity
        public Vector4 RectOrigin; // xy: origin (target pixels), zw: size (target pixels)
        public Vector4 RectParams; // x: corner radius (px), y: opacity, z: rounded mode, w: unpremultiply for blend
    }

    private const string BlitShaderSource = """
        cbuffer Blit : register(b0)
        {
            float2 InvSize;
            float2 Pad;
            float4 Grad;       // xy: fade start/end (target pixels), z: enabled, w: opacity
            float4 RectOrigin; // xy: origin (target pixels), zw: size (target pixels)
            float4 RectParams; // x: corner radius (px), y: opacity, z: rounded mode, w: unpremultiply for blend
        };

        Texture2D<float4> Src : register(t0);
        SamplerState Smp : register(s0);

        struct VSOut { float4 pos : SV_Position; };

        VSOut VSBlit(uint id : SV_VertexID)
        {
            float2 uv = float2((id << 1) & 2, id & 2);
            VSOut o;
            o.pos = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
            return o;
        }

        float4 PSBlit(VSOut i) : SV_Target
        {
            float2 uv = i.pos.xy * InvSize;

            // Separable 9-tap optical Gaussian blur pass when Pad (blur step) is non-zero
            if (abs(Pad.x) + abs(Pad.y) > 0.00001)
            {
                float4 sum = Src.Sample(Smp, uv) * 0.22702703;
                sum += (Src.Sample(Smp, uv + Pad * 1.0) + Src.Sample(Smp, uv - Pad * 1.0)) * 0.19459459;
                sum += (Src.Sample(Smp, uv + Pad * 2.0) + Src.Sample(Smp, uv - Pad * 2.0)) * 0.12162162;
                sum += (Src.Sample(Smp, uv + Pad * 3.0) + Src.Sample(Smp, uv - Pad * 3.0)) * 0.05405405;
                sum += (Src.Sample(Smp, uv + Pad * 4.0) + Src.Sample(Smp, uv - Pad * 4.0)) * 0.01621622;
                return sum;
            }

            float4 c = Src.Sample(Smp, uv);
            if (RectParams.z > 0.5)
            {
                float2 halfSize = RectOrigin.zw * 0.5;
                float2 center = RectOrigin.xy + halfSize;
                float radius = clamp(RectParams.x, 0.0, min(halfSize.x, halfSize.y));
                float2 rel = i.pos.xy - center;
                float2 q = abs(rel) - halfSize + radius;
                float dist = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;

                // True Gaussian drop shadow: decays to <0.0001 well inside 96px viewport (zero rectangular clip on white)
                float2 sRel = rel - float2(0.0, 8.0);
                float2 sq = abs(sRel) - (halfSize - 4.0) + radius;
                float sDist = max(length(max(sq, 0.0)) + min(max(sq.x, sq.y), 0.0) - radius, 0.0);
                float st = sDist / 24.0;
                float shadowStrength = (Grad.w > 0.001) ? Grad.w : 1.0;
                float shadowAlpha = exp(-st * st) * 0.22 * shadowStrength * RectParams.y;

                // Match XAML's rounded-rect boundary 1:1 (no inset -> no dark 1px inner ring on white backgrounds)
                float insideMask = 1.0 - smoothstep(-0.5, 0.5, dist);
                if (insideMask < 0.001)
                {
                    if (shadowAlpha < 0.0015) discard;
                    return float4(0.0, 0.0, 0.0, shadowAlpha);
                }

                float3 rgb = (c.a > 0.0001) ? saturate(c.rgb / c.a) : float3(0.0, 0.0, 0.0);

                // Optical vibrancy + subtle frosted micro-grain to eliminate 8-bit banding
                float luma = dot(rgb, float3(0.2126, 0.7152, 0.0722));
                rgb = lerp(luma.xxx, rgb, 1.12);
                float grain = frac(sin(dot(i.pos.xy, float2(12.9898, 78.233))) * 43758.5453) - 0.5;
                rgb = saturate(rgb + grain * 0.014);

                // Faint top-edge specular sheen fading smoothly toward left/right edges
                float u = saturate((i.pos.x - RectOrigin.x) / max(1.0, RectOrigin.z));
                float horizFade = saturate(1.0 - pow(u * 2.0 - 1.0, 2.0));
                float topBand = (1.0 - smoothstep(0.0, 1.5, i.pos.y - RectOrigin.y)) * smoothstep(-3.0, -0.5, dist);
                rgb = saturate(rgb + topBand * horizFade * 0.08);

                // Clean transition: blurred glass strictly inside, soft Gaussian shadow strictly outside
                float glassAlpha = insideMask * RectParams.y * c.a;
                float outsideShadow = shadowAlpha * (1.0 - insideMask);
                float outAlpha = glassAlpha + outsideShadow;
                float3 outRgb = (outAlpha > 0.0001) ? (rgb * glassAlpha) / outAlpha : float3(0.0, 0.0, 0.0);
                return float4(outRgb, outAlpha);
            }
            if (Grad.z > 0.5)
            {
                float t = saturate((i.pos.y - Grad.x) / max(1.0, Grad.y - Grad.x));
                float mask = t * t * (3.0 - 2.0 * t) * Grad.w;
                float3 rgb = (c.a > 0.0001) ? saturate(c.rgb / c.a) : float3(0.0, 0.0, 0.0);
                return float4(rgb, mask * c.a);
            }
            if (RectParams.w > 0.5)
            {
                float3 rgb = (c.a > 0.0001) ? saturate(c.rgb / c.a) : float3(0.0, 0.0, 0.0);
                return float4(rgb, c.a * Grad.w);
            }
            return c;
        }
        """;

    private void UpdateConstants(float destX, float destY, float invDestW, float invDestH,
                                 bool checkerboard, bool forceOpaqueBlack)
    {
        float kr, kb;
        switch (_colorSpace)
        {
            case 9:  // BT2020_NCL
            case 10: // BT2020_CL
                kr = 0.2627f; kb = 0.0593f; break;
            case 1:  // BT709
                kr = 0.2126f; kb = 0.0722f; break;
            case 4:  // FCC
            case 5:  // BT470BG
            case 6:  // SMPTE170M
                kr = 0.299f; kb = 0.114f; break;
            default:
                if (_videoH >= 720) { kr = 0.2126f; kb = 0.0722f; }
                else { kr = 0.299f; kb = 0.114f; }
                break;
        }
        float kg = 1f - kr - kb;

        float rv = 2f * (1f - kr);
        float bu = 2f * (1f - kb);
        float gu = -(2f * kb * (1f - kb) / kg);
        float gv = -(2f * kr * (1f - kr) / kg);

        bool limited = _colorRange != 2; // 2 = JPEG/full
        float bitFactor = _depth > 8 ? 65535f / ((1 << Math.Min(_depth, 16)) - 1) : 1f;
        bool lutOn = _lutSrv is not null && _lutSize > 1;
        int hdrMode = (!lutOn && !_swapChainIsHdr && _colorTrc is 16 or 18)
            ? (_colorTrc == 16 ? 1 : 2)
            : 0;
        float lutScale = lutOn ? (_lutSize - 1) / (float)_lutSize : 0f;
        float lutBias = lutOn ? 0.5f / _lutSize : 0f;
        float dx = _lutDomainMax.X - _lutDomainMin.X;
        float dy = _lutDomainMax.Y - _lutDomainMin.Y;
        float dz = _lutDomainMax.Z - _lutDomainMin.Z;

        var p = new ShaderParams
        {
            RowR = new Vector4(1f, 0f, rv, 0f),
            RowG = new Vector4(1f, gu, gv, 0f),
            RowB = new Vector4(1f, bu, 0f, 0f),
            Flags = new Vector4(_layout, limited ? 1f : 0f, bitFactor, _hasAlpha ? 1f : 0f),
            Extra = new Vector4(_rotation, checkerboard ? 1f : 0f, forceOpaqueBlack ? 1f : 0f, 0f),
            ViewRect = new Vector4(destX, destY, invDestW, invDestH),
            LutParams = new Vector4(lutOn ? 1f : 0f, lutScale, lutBias, hdrMode),
            LutDomainMin = new Vector4(_lutDomainMin, 0f),
            LutDomainScale = new Vector4(
                dx > 1e-6f ? 1f / dx : 0f,
                dy > 1e-6f ? 1f / dy : 0f,
                dz > 1e-6f ? 1f / dz : 0f,
                0f),
        };

        _context.UpdateSubresource(
            MemoryMarshal.CreateReadOnlySpan(ref p, 1), _cb, 0u, 0u, 0u, null);
    }

    private static byte[] CompileShader(string source, string entry, string profile)
    {
        var bytes = Encoding.UTF8.GetBytes(source);
        int hr = D3DCompile(bytes, (nuint)bytes.Length, "proplayer.hlsl", IntPtr.Zero, IntPtr.Zero,
            entry, profile, 0, 0, out IntPtr code, out IntPtr errors);

        if (hr < 0)
        {
            string msg = "shader compile failed";
            if (errors != IntPtr.Zero)
            {
                msg = Marshal.PtrToStringAnsi(errors) ?? msg;
                Marshal.Release(errors);
            }
            if (code != IntPtr.Zero) Marshal.Release(code);
            throw new InvalidOperationException(msg);
        }

        byte[] result = ReadBlob(code);
        Marshal.Release(code);
        if (errors != IntPtr.Zero) Marshal.Release(errors);
        return result;
    }

    private static unsafe byte[] ReadBlob(IntPtr blob)
    {
        void** vtbl = *(void***)blob;
        var getPtr = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)vtbl[3];
        var getSize = (delegate* unmanaged[Stdcall]<IntPtr, nuint>)vtbl[4];
        IntPtr ptr = getPtr(blob);
        nuint size = getSize(blob);
        var result = new byte[(int)size];
        Marshal.Copy(ptr, result, 0, (int)size);
        return result;
    }

    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern int D3DCompile(
        byte[] srcData, nuint srcDataSize, string sourceName,
        IntPtr defines, IntPtr include, string entryPoint, string target,
        uint flags1, uint flags2, out IntPtr code, out IntPtr errorMsgs);

    [StructLayout(LayoutKind.Sequential)]
    private struct ShaderParams
    {
        public Vector4 RowR;
        public Vector4 RowG;
        public Vector4 RowB;
        public Vector4 Flags;
        public Vector4 Extra;
        public Vector4 ViewRect;       // xy: dest origin (px), zw: inv dest size (1/dw, 1/dh)
        public Vector4 LutParams;      // x: enabled (0/1), y: (size-1)/size, z: 0.5/size, w: hdrMode (0=SDR, 1=PQ, 2=HLG)
        public Vector4 LutDomainMin;   // xyz: domain min, w: 0
        public Vector4 LutDomainScale; // xyz: 1/(domainMax - domainMin), w: 0
    }

    public void Dispose()
    {
        if (_initialized)
            _context?.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null!);
        foreach (var proj in _projectors) proj.Dispose();
        _projectors.Clear();
        _lutSrv?.Dispose();
        _lutTex?.Dispose();
        _lutSrv = null;
        _lutTex = null;
        _lutSize = 0;
        foreach (var s in _srvs) s?.Dispose();
        foreach (var t in _textures) t?.Dispose();
        ReleaseSceneTargets();
        _blitCb?.Dispose();
        _alphaBlend?.Dispose();
        _blitPs?.Dispose();
        _blitVs?.Dispose();
        _rtv?.Dispose();
        _swapChain?.Dispose();
        _sampler?.Dispose();
        _cb?.Dispose();
        _ps?.Dispose();
        _vs?.Dispose();
        _context?.Dispose();
        _device?.Dispose();
        _initialized = false;
    }

    private const string ShaderSource = """
        cbuffer Params : register(b0)
        {
            float4 RowR;
            float4 RowG;
            float4 RowB;
            float4 Flags;          // x layout, y limited, z bit factor, w has alpha
            float4 Extra;          // x rotation, y checker, z force opaque black (projectors)
            float4 ViewRect;       // xy dest origin (px), zw inv dest size (1/dw, 1/dh)
            float4 LutParams;      // x enabled, y (size-1)/size, z 0.5/size, w hdrMode (0=SDR, 1=PQ, 2=HLG)
            float4 LutDomainMin;   // xyz domain min, w unused
            float4 LutDomainScale; // xyz 1/(domainMax - domainMin), w unused
        };

        Texture2D<float>  texY    : register(t0);
        Texture2D<float>  texU    : register(t1);
        Texture2D<float>  texV    : register(t2);
        Texture2D<float>  texA    : register(t3);
        Texture2D<float4> texRGBA : register(t4);
        Texture2D<float4> texUV   : register(t5);
        Texture3D<float4> texLut  : register(t6);
        SamplerState      samp    : register(s0);

        struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };

        VSOut VSMain(uint id : SV_VertexID)
        {
            float2 uv = float2((id << 1) & 2, id & 2);
            VSOut o;
            o.pos = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
            o.uv = uv;
            return o;
        }

        float3 checker(float2 p)
        {
            float2 q = floor(p / 24.0);
            float c = (fmod(q.x + q.y, 2.0) < 0.5) ? 0.085 : 0.125;
            return c.xxx;
        }

        float HighlightShoulder(float x, float knee)
        {
            if (x <= 0.0) return 0.0;
            if (x <= knee) return x;
            float t = x - knee;
            float s = 1.0 - knee;
            return knee + s * (t / (t + s));
        }

        float3 HdrToSdrRec709(float3 c, int hdrMode)
        {
            float3 lin2020 = float3(0.0, 0.0, 0.0);
            if (hdrMode == 1)
            {
                // SMPTE ST.2084 PQ EOTF scaled to 203-nit ITU-R BT.2408 SDR reference white.
                float m1 = 2610.0 / 16384.0;
                float m2 = (2523.0 / 4096.0) * 128.0;
                float c1 = 3424.0 / 4096.0;
                float c2 = (2413.0 / 4096.0) * 32.0;
                float c3 = (2392.0 / 4096.0) * 32.0;
                float3 vp = pow(saturate(c), 1.0 / m2);
                float3 num = max(vp - c1, 0.0);
                float3 den = max(c2 - c3 * vp, 1e-6);
                lin2020 = pow(max(num / den, 0.0), 1.0 / m1) * (10000.0 / 203.0);
            }
            else
            {
                // ITU-R BT.2100 HLG inverse OETF + 1000-nit OOTF scaled to 203-nit SDR white.
                float hlgA = 0.17883277;
                float hlgB = 0.28466892;
                float hlgC = 0.55991073;
                float3 v = saturate(c);
                float3 loS = (v * v) / 3.0;
                float3 hiS = (exp((v - hlgC) / hlgA) + hlgB) / 12.0;
                float3 scene = float3(
                    v.r <= 0.5 ? loS.r : hiS.r,
                    v.g <= 0.5 ? loS.g : hiS.g,
                    v.b <= 0.5 ? loS.b : hiS.b);
                float yScene = dot(scene, float3(0.2627, 0.6780, 0.0593));
                float ootf = (yScene > 1e-6) ? (pow(yScene, 0.2) * (1000.0 / 203.0)) : 0.0;
                lin2020 = scene * ootf;
            }

            // BT.2020 -> BT.709 linear gamut conversion (D65).
            float3 lin709 = float3(
                dot(lin2020, float3( 1.660491, -0.587641, -0.072850)),
                dot(lin2020, float3(-0.124550,  1.132900, -0.008349)),
                dot(lin2020, float3(-0.018151, -0.100579,  1.118730)));

            // Gamut-safe compression toward Rec.709 luminance.
            float luma = dot(lin709, float3(0.2126, 0.7152, 0.0722));
            if (luma <= 0.0)
                return float3(0.0, 0.0, 0.0);
            float minC = min(lin709.r, min(lin709.g, lin709.b));
            if (minC < 0.0)
            {
                float t = luma / (luma - minC);
                lin709 = lerp(luma.xxx, lin709, t);
            }

            // Smooth C1 rational highlight roll-off (identity up to 0.55, asymptotic to 1.0).
            float3 mapped = float3(
                HighlightShoulder(lin709.r, 0.55),
                HighlightShoulder(lin709.g, 0.55),
                HighlightShoulder(lin709.b, 0.55));

            // ITU-R BT.709 OETF.
            float3 l = saturate(mapped);
            float3 lo = 4.5 * l;
            float3 hi = 1.09929682680944 * pow(max(l, 0.0), 0.45) - 0.09929682680944;
            return float3(
                l.r < 0.018053968510807 ? lo.r : hi.r,
                l.g < 0.018053968510807 ? lo.g : hi.g,
                l.b < 0.018053968510807 ? lo.b : hi.b);
        }

        float4 PSMain(VSOut i) : SV_Target
        {
            float2 uv = (i.pos.xy - ViewRect.xy) * ViewRect.zw;
            if (uv.x < 0.0 || uv.x > 1.0 || uv.y < 0.0 || uv.y > 1.0)
                discard;

            int rot = (int)Extra.x;
            if (rot == 1)      uv = float2(uv.y, 1.0 - uv.x);
            else if (rot == 2) uv = float2(1.0 - uv.x, 1.0 - uv.y);
            else if (rot == 3) uv = float2(1.0 - uv.y, uv.x);

            int layout = (int)Flags.x;
            float3 rgb;
            float a = 1.0;
            bool isPremul = false;

            if (layout == 0)
            {
                float y = texY.SampleLevel(samp, uv, 0.0).r * Flags.z;
                float u = texU.SampleLevel(samp, uv, 0.0).r * Flags.z;
                float v = texV.SampleLevel(samp, uv, 0.0).r * Flags.z;
                if (Flags.y > 0.5)
                {
                    y = (y - 16.0 / 255.0) * (255.0 / 219.0);
                    u = (u - 128.0 / 255.0) * (255.0 / 224.0);
                    v = (v - 128.0 / 255.0) * (255.0 / 224.0);
                }
                else
                {
                    u -= 0.5;
                    v -= 0.5;
                }
                float3 yuv = float3(y, u, v);
                rgb = float3(dot(RowR.xyz, yuv), dot(RowG.xyz, yuv), dot(RowB.xyz, yuv));
                rgb = saturate(rgb);
                if (Flags.w > 0.5) a = saturate(texA.SampleLevel(samp, uv, 0.0).r * Flags.z);
            }
            else if (layout == 3)
            {
                float y = texY.SampleLevel(samp, uv, 0.0).r * Flags.z;
                float2 c = texUV.SampleLevel(samp, uv, 0.0).rg * Flags.z;
                float u = c.x;
                float v = c.y;
                if (Flags.y > 0.5)
                {
                    y = (y - 16.0 / 255.0) * (255.0 / 219.0);
                    u = (u - 128.0 / 255.0) * (255.0 / 224.0);
                    v = (v - 128.0 / 255.0) * (255.0 / 224.0);
                }
                else
                {
                    u -= 0.5;
                    v -= 0.5;
                }
                float3 yuv = float3(y, u, v);
                rgb = float3(dot(RowR.xyz, yuv), dot(RowG.xyz, yuv), dot(RowB.xyz, yuv));
                rgb = saturate(rgb);
            }
            else if (layout == 1 || layout == 4)
            {
                float4 c = texRGBA.SampleLevel(samp, uv, 0.0);
                rgb = c.rgb;
                a = c.a;
                isPremul = (layout == 4);
            }
            else
            {
                float g = texY.SampleLevel(samp, uv, 0.0).r * Flags.z;
                rgb = g.xxx;
            }

            if (LutParams.x > 0.5)
            {
                float3 lutRgb = isPremul ? ((a > 0.0001) ? (rgb / a) : float3(0.0, 0.0, 0.0)) : rgb;
                float3 norm = saturate((lutRgb - LutDomainMin.xyz) * LutDomainScale.xyz);
                float3 uvw = norm * LutParams.y + LutParams.z;
                rgb = texLut.SampleLevel(samp, uvw, 0.0).rgb;
                if (isPremul)
                    rgb *= a;
            }
            else if (LutParams.w > 0.5)
            {
                int hdrMode = (int)(LutParams.w + 0.5);
                float3 hdrRgb = isPremul ? ((a > 0.0001) ? (rgb / a) : float3(0.0, 0.0, 0.0)) : rgb;
                hdrRgb = HdrToSdrRec709(hdrRgb, hdrMode);
                rgb = isPremul ? (hdrRgb * a) : hdrRgb;
            }

            float3 premulRgb = isPremul ? rgb : rgb * a;

            if (Extra.z > 0.5)
            {
                // Projector output: composite onto opaque black so secondary screens stay solid.
                return float4(premulRgb, 1.0);
            }

            if (Flags.w > 0.5 && Extra.y < 0.5)
            {
                // Transparent alpha mode: emit premultiplied RGBA so the window glass shows through.
                return float4(premulRgb, a);
            }

            if (Extra.y > 0.5)
                return float4(premulRgb + checker(i.pos.xy) * (1.0 - a), 1.0);

            return float4(premulRgb + float3(0.012, 0.012, 0.016) * (1.0 - a), 1.0);
        }
        """;
}
