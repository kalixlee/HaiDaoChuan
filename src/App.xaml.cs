using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;

namespace HaiDaoChuan
{
    public partial class App : Application
    {
        private static readonly FileVersionInfo Info = FileVersionInfo.GetVersionInfo(typeof(App).Assembly.Location);
        public static string ProductName => Info.ProductName;
        public static string ReleaseLabel => $"v{Info.ProductVersion}  ·  著作者：{Info.CompanyName}";

        private Mutex _single;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            _single = new Mutex(true, @"Local\LinChuan.Desktop.1", out bool first);
            if (!first)
            {
                MessageBox.Show($"{ProductName}已在运行，请从任务栏打开。", ProductName, MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
            try
            {
                MainWindow = new MainWindow();
                MainWindow.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动失败：" + ex.GetBaseException().Message, ProductName, MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown();
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _single?.Dispose();
            base.OnExit(e);
        }
    }
}
