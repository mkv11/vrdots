namespace VRTochki.Tests;

/// <summary>These need a real graphics card, which every machine that runs SteamVR has.</summary>
public class GpuTextureTests
{
    [Fact]
    public void Picture_survives_a_trip_through_video_memory_and_can_be_replaced_in_place()
    {
        const int width = 64, height = 48;
        using var gpu = new Gpu();
        using var texture = new GpuTexture(gpu, width, height);
        Assert.NotEqual(IntPtr.Zero, texture.Handle);
        IntPtr handle = texture.Handle;

        var first = new byte[width * height * 4];
        for (int i = 0; i < first.Length; i++) first[i] = (byte)(i * 7);
        texture.Update(first);
        Assert.Equal(first, texture.ReadBack());

        var second = new byte[first.Length];
        Array.Fill(second, (byte)200);
        texture.Update(second);
        Assert.Equal(second, texture.ReadBack());
        Assert.Equal(handle, texture.Handle);   // same texture: SteamVR keeps showing it, nothing is swapped
    }

    [Fact]
    public void One_device_holds_the_panel_picture_and_all_the_dot_pictures()
    {
        using var gpu = new Gpu();
        using var panel = new GpuTexture(gpu, Panel.Width, Panel.Height);
        var groups = new List<GpuTexture>();
        try
        {
            for (int i = 0; i < DotField.GroupLayouts; i++)
            {
                var picture = new GpuTexture(gpu, DotPictures.GroupSize, DotPictures.GroupSize);
                groups.Add(picture);
                byte[] pixels = DotPictures.Group(DotField.LayoutOffsets(i), 0.02f);
                picture.Update(pixels);
                Assert.Equal(pixels, picture.ReadBack());
            }
        }
        finally
        {
            foreach (GpuTexture picture in groups) picture.Dispose();
        }
    }
}
