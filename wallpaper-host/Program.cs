using System;
using System.Threading;
using System.Windows.Forms;

namespace CassetteWallpaper;

internal static class Program
{
    private static Mutex? _mutex;

    [STAThread]
    private static void Main()
    {
        _mutex = new Mutex(true, "Global\\CassetteWorldInteractiveWallpaper_Mutex", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show(
                "磁带机桌面壁纸已经在运行中。\n请在右下角系统托盘图标上右键，可暂停或退出壁纸。",
                "Cassette World 壁纸",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new WallpaperForm());
    }
}
