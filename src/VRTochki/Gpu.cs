using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace VRTochki;

/// <summary>The program's own Direct3D 11 device: it only holds pictures for SteamVR to show. VR thread only.</summary>
public sealed class Gpu : IDisposable
{
    internal ID3D11Device Device { get; }
    internal ID3D11DeviceContext Context { get; }

    public Gpu()
    {
        D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, DeviceCreationFlags.BgraSupport,
            [FeatureLevel.Level_11_0], out ID3D11Device device, out ID3D11DeviceContext context).CheckError();
        (Device, Context) = (device, context);
    }

    /// <summary>Null when the machine has no usable Direct3D 11 device; callers then use slower ways.</summary>
    public static Gpu? TryCreate()
    {
        try
        {
            return new Gpu();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Dispose()
    {
        Context.Dispose();
        Device.Dispose();
    }
}

/// <summary>
/// A picture kept in video memory and updated in place. SteamVR shows the same texture all the time,
/// so nothing blinks when its content changes, and many overlays can show one texture.
/// </summary>
public sealed class GpuTexture : IDisposable
{
    private readonly Gpu _gpu;
    private readonly ID3D11Texture2D _texture;
    private readonly uint _width, _height;

    /// <summary>The Direct3D texture pointer that SteamVR's SetOverlayTexture expects.</summary>
    public IntPtr Handle => _texture.NativePointer;

    public GpuTexture(Gpu gpu, int width, int height)
    {
        _gpu = gpu;
        (_width, _height) = ((uint)width, (uint)height);
        _texture = gpu.Device.CreateTexture2D(Description(ResourceUsage.Default, BindFlags.ShaderResource,
            CpuAccessFlags.None, ResourceOptionFlags.Shared));   // shared: SteamVR's compositor is another process
    }

    /// <summary>Replaces the picture. <paramref name="rgba"/> holds width*height pixels, 4 bytes each, top row first.</summary>
    public void Update(byte[] rgba)
    {
        _gpu.Context.UpdateSubresource(rgba, _texture, 0, _width * 4, 0, null);
        _gpu.Context.Flush();   // without this the other process may not see the change for a while
    }

    /// <summary>Reads the picture back from video memory. For tests.</summary>
    internal byte[] ReadBack()
    {
        using ID3D11Texture2D staging = _gpu.Device.CreateTexture2D(Description(ResourceUsage.Staging, BindFlags.None,
            CpuAccessFlags.Read, ResourceOptionFlags.None));
        _gpu.Context.CopyResource(staging, _texture);
        MappedSubresource mapped = _gpu.Context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var pixels = new byte[_width * _height * 4];
            for (int y = 0; y < _height; y++)
                System.Runtime.InteropServices.Marshal.Copy(mapped.DataPointer + y * (int)mapped.RowPitch, pixels, y * (int)_width * 4, (int)_width * 4);
            return pixels;
        }
        finally
        {
            _gpu.Context.Unmap(staging, 0);
        }
    }

    public void Dispose() => _texture.Dispose();

    private Texture2DDescription Description(ResourceUsage usage, BindFlags bind, CpuAccessFlags cpu, ResourceOptionFlags misc) => new()
    {
        Width = _width,
        Height = _height,
        MipLevels = 1,
        ArraySize = 1,
        Format = Format.R8G8B8A8_UNorm,
        SampleDescription = new SampleDescription(1, 0),
        Usage = usage,
        BindFlags = bind,
        CPUAccessFlags = cpu,
        MiscFlags = misc,
    };
}
