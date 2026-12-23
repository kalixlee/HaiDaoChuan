using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using HaiDaoChuan.Transport;
using HaiDaoChuan.Updates;

namespace HaiDaoChuan.Client;

public partial class MainView
{
    public static string AndroidUpdates { get; set; }
    public static Action<string> AndroidInstall { get; set; }
    private UpdateController _updates;
    private int _exports;

    private void StartUpdates()
    {
        if (_updates != null || _stop.IsCancellationRequested) return;
        var directory = AndroidUpdates ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HaiDaoChuan", "Updates");
        _updates = new UpdateController(directory, () => _session?.Peers.ToArray() ?? [],
            () => _busy || _starting || _exports > 0 || _basket.Count > 0 || _editing || _connecting ||
                  _session?.Transferring == true || (OperatingSystem.IsAndroid() && AndroidInstall == null),
            HandOff);
        _session?.AttachUpdates(_updates);
        _updates.Changed += RenderUpdates;
        _updates.Found += () =>
        {
            if (!Overlay.IsVisible && !UpdatePanel.IsVisible) OpenUpdates(null, null);
        };
        RenderUpdates();
        _ = _updates.WatchAsync();
    }

    private void HandOff(string path, UpdatePackage package)
    {
        if (OperatingSystem.IsAndroid())
        {
            if (AndroidInstall == null) throw new TransferException("请返回应用后再安装。");
            AndroidInstall(path);
            IsEnabled = false;
            Dispose();
            return;
        }
        if (Host is not Window window) throw new TransferException("未找到桌面窗口。");
        if (OperatingSystem.IsMacOS())
        {
            using var archive = Process.Start(new ProcessStartInfo("/usr/bin/open")
                { ArgumentList = { "-a", "Archive Utility", path }, UseShellExecute = false }) ?? throw new IOException();
            using var directory = Process.Start(new ProcessStartInfo("/usr/bin/open")
                { ArgumentList = { "-R", path }, UseShellExecute = false });
        }
        else
        {
            using var opener = Process.Start(new ProcessStartInfo("/usr/bin/xdg-open")
                { ArgumentList = { path }, UseShellExecute = false }) ?? throw new IOException();
        }
        window.Close();
    }

    private void RenderUpdates()
    {
        UpdateHeading.Text = _updates.Heading;
        UpdateDetails.Text = _updates.Details;
        UpdateStatus.Text = _updates.Status;
        UpdateProgress.IsVisible = _updates.Progress >= 0;
        UpdateProgress.Value = Math.Max(0, _updates.Progress);
        UpdateDot.IsVisible = _updates.Available;
        UpdateCheck.IsVisible = !_updates.Working;
        UpdateCancel.IsVisible = _updates.Working;
        UpdateNow.IsVisible = _updates.Available && !_updates.Working;
        UpdateNow.Content = _updates.Local?.Platform switch
        {
            "osx-arm64" or "osx-x64" => "空闲时解压并在访达中显示",
            "linux-x64" => "空闲时打开新版压缩包",
            _ => "下载并在空闲时安装"
        };
        ShareUpdates.IsChecked = _updates.Sharing;
        UpdateTargets.IsEnabled = CacheUpdate.IsEnabled = !_updates.Working && _updates.Packages.Length > 0;
        if (_updates.Working) return;
        var index = UpdateTargets.SelectedIndex;
        UpdateTargets.ItemsSource = _updates.Options;
        UpdateTargets.SelectedIndex = index >= 0 && index < _updates.Packages.Length ? index :
            Math.Max(0, Array.IndexOf(_updates.Packages, _updates.Local));
    }

    private void OpenUpdates(object sender, RoutedEventArgs e)
    {
        UpdatePanel.IsVisible = true;
        Workspace.IsEnabled = false;
        if (!_updates.Working && _updates.Packages.Length == 0) _ = _updates.CheckAsync();
    }

    private void HideUpdates(object sender, RoutedEventArgs e)
    {
        UpdatePanel.IsVisible = false;
        Workspace.IsEnabled = !Overlay.IsVisible;
    }

    private async void CheckUpdates(object sender, RoutedEventArgs e) => await _updates.CheckAsync();
    private async void InstallUpdate(object sender, RoutedEventArgs e) => await _updates.UpdateAsync();
    private async void CachePackage(object sender, RoutedEventArgs e) => await _updates.CacheAsync(UpdateTargets.SelectedIndex);
    private void CancelUpdate(object sender, RoutedEventArgs e) => _updates.Cancel();
    private void ToggleSharing(object sender, RoutedEventArgs e) => _updates.SetSharing(ShareUpdates.IsChecked == true);
}
