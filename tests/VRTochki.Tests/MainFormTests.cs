using System.Windows.Forms;

namespace VRTochki.Tests;

public class MainFormTests
{
    /// <summary>Opens the real window once: catches crashes in sizing and painting that pure tests cannot see.</summary>
    [Fact]
    public void Window_opens_and_paints_without_SteamVR()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "vrtochki-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var store = new SettingsStore(Path.Combine(dir, "settings.json"));
                var panel = new Panel(store);
                using var picture = new PanelPicture(panel);
                using var form = new MainForm(panel, picture) { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new System.Drawing.Point(-4000, -4000) };
                form.Show();
                panel.SetStatus(VrStatus.Shown, null);
                Application.DoEvents();
                form.Refresh();
                Assert.True(form.ClientSize.Width > 300 && form.ClientSize.Height > 200);
                Assert.Equal((double)Panel.Width / Panel.Height, (double)form.ClientSize.Width / form.ClientSize.Height, 1);
                form.Close();
            }
            catch (Exception e)
            {
                failure = e;
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    /// <summary>The VR thread is started from Load; a window started minimised (auto-launch) must still raise it.</summary>
    [Fact]
    public void Minimised_window_still_loads_and_can_receive_posted_actions()
    {
        bool loaded = false, posted = false;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "vrtochki-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var store = new SettingsStore(Path.Combine(dir, "settings.json"));
                var panel = new Panel(store);
                using var picture = new PanelPicture(panel);
                using var form = new MainForm(panel, picture) { ShowInTaskbar = false, WindowState = FormWindowState.Minimized };
                form.Load += (_, _) =>
                {
                    loaded = true;
                    form.Post(() => posted = true);
                };
                form.Show();
                Application.DoEvents();
                form.Close();
            }
            catch (Exception e)
            {
                failure = e;
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.True(loaded);
        Assert.True(posted);
    }
}
