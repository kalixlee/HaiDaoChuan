using System;
using System.Reflection;
using System.Threading;
using System.Windows;

namespace HaiDaoChuan
{
    public partial class App : Application
    {
        private static readonly Assembly Info = typeof(App).Assembly;
        public static string ProductName => Info.GetCustomAttribute<AssemblyProductAttribute>().Product;
        public static string ReleaseLabel => $"v{Info.GetName().Version.ToString(3)}  ·  著作者：{Info.GetCustomAttribute<AssemblyCompanyAttribute>().Company}";

        private Mutex _single;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // 打包检查只加载窗口资源，不触发 Loaded 中的数据读写和网络监听。
            if (e.Args.Length == 1 && e.Args[0] == "--check-runtime")
            {
                try
                {
                    MainWindow = new MainWindow();
                    Shutdown(0);
                }
                catch (Exception) { Shutdown(1); }
                return;
            }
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
