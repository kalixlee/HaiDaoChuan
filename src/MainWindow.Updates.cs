using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using HaiDaoChuan.Updates;

namespace HaiDaoChuan;

public partial class MainWindow
{
    private UpdateController _updates;

    private void StartUpdates()
    {
        _updates = new UpdateController(Path.Combine(_directory, "Updates"), () => _peers.ToArray(),
            () => _closing || _current != null || _queue.Count != 0 || _inbound.Count != 0 ||
                  _pending.Count != 0 || _jobs.Any(j => j.Active) || _staged.Count != 0 || Overlay.IsVisible,
            (path, _) =>
            {
                var installer = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"))
                {
                    UseShellExecute = false,
                    ArgumentList = { "/i", path, "/norestart", "HDC_UPDATE=1", "INSTALLFOLDER=" + AppContext.BaseDirectory.TrimEnd('\\') }
                };
                using var process = Process.Start(installer) ?? throw new IOException();
                Close();
            });
        _updates.Changed += RenderUpdates;
        _updates.Found += () =>
        {
            if (!Overlay.IsVisible && !UpdatePanel.IsVisible) OpenUpdates(null, null);
        };
        RenderUpdates();
        _ = _updates.WatchAsync();
    }

    private void RenderUpdates()
    {
        UpdateHeading.Text = _updates.Heading;
        UpdateDetails.Text = _updates.Details;
        UpdateStatus.Text = _updates.Status;
        UpdateProgress.Visibility = _updates.Progress >= 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgress.Value = Math.Max(0, _updates.Progress);
        UpdateDot.Visibility = _updates.Available ? Visibility.Visible : Visibility.Collapsed;
        UpdateCheck.Visibility = _updates.Working ? Visibility.Collapsed : Visibility.Visible;
        UpdateCancel.Visibility = _updates.Working ? Visibility.Visible : Visibility.Collapsed;
        UpdateNow.Visibility = _updates.Available && !_updates.Working ? Visibility.Visible : Visibility.Collapsed;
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
        UpdatePanel.Visibility = Visibility.Visible;
        Workspace.IsEnabled = false;
        if (!_updates.Working && _updates.Packages.Length == 0) _ = _updates.CheckAsync();
    }

    private void HideUpdates(object sender, RoutedEventArgs e)
    {
        UpdatePanel.Visibility = Visibility.Collapsed;
        Workspace.IsEnabled = !Overlay.IsVisible;
    }

    private async void CheckUpdates(object sender, RoutedEventArgs e) => await _updates.CheckAsync();
    private async void InstallUpdate(object sender, RoutedEventArgs e) => await _updates.UpdateAsync();
    private async void CachePackage(object sender, RoutedEventArgs e) => await _updates.CacheAsync(UpdateTargets.SelectedIndex);
    private void CancelUpdate(object sender, RoutedEventArgs e) => _updates.Cancel();
    private void ToggleSharing(object sender, RoutedEventArgs e) => _updates.SetSharing(ShareUpdates.IsChecked == true);
}
