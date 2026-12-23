using HaiDaoChuan.Transport;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HaiDaoChuan
{
    public partial class MainWindow : Window
    {
        // 沿用旧版数据目录，保留设备身份、接收目录和未完成的传输记录。
        private readonly string _directory = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "LinChuan", "Data");
        private readonly ObservableCollection<Peer> _peers = new ObservableCollection<Peer>();
        private readonly Dictionary<string, DateTime> _lastSeen = new Dictionary<string, DateTime>();
        private readonly HashSet<string> _manual = new HashSet<string>();
        private readonly DispatcherTimer _announcer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        private readonly DispatcherTimer _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        private readonly CancellationTokenSource _closed = new CancellationTokenSource();
        private CancellationTokenSource _probe;
        private Preferences _settings;
        private Identity _identity;
        private Discovery _discovery;
        private Receiver _receiver;
        private bool _scanning;
        private bool _closing;
        private bool _saveEnabled;
        private LanAddress[] _interfaces = Array.Empty<LanAddress>();
        private Peer Selected => Peers.SelectedItem as Peer;

        public MainWindow()
        {
            InitializeComponent();
            Machine.Text = Environment.MachineName;
            Machine.ToolTip = Machine.Text;
            Peers.ItemsSource = _peers;
            Files.ItemsSource = _staged;
            History.ItemsSource = _jobs;
            _toastTimer.Tick += (s, e) => { Toast.Visibility = Visibility.Collapsed; _toastTimer.Stop(); };
            _announcer.Tick += (s, e) => Scan(false);
        }

        private async void WindowLoaded(object sender, RoutedEventArgs e)
        {
            StartUpdates();
            try
            {
                _settings = Preferences.Load(_directory);
                _saveEnabled = true;
            }
            catch (Exception ex)
            {
                _settings = new Preferences();
                MessageBox.Show(this, "无法读取传输记录，本次运行不覆盖原记录。\n" + ex.Message, App.ProductName);
            }
            FolderLabel.Text = _settings.Folder;
            foreach (var job in _settings.History) _jobs.Add(job);
            FilterChanged(null, null);
            try
            {
                var identity = await Task.Run(() => new Identity(_directory));
                if (_closing) { identity.Dispose(); return; }
                _identity = identity;
                _interfaces = Lan.Interfaces();
                _receiver = new Receiver(identity, () => _settings.Folder);
                _updates.Attach(_receiver);
                _receiver.Requested += offer => Post(() => OnRequest(offer));
                _receiver.Progressed += (offer, update) => Post(() =>
                {
                    if (_inbound.TryGetValue(offer, out var job)) job.Apply(update);
                });
                _receiver.Finished += (offer, path, error) => Post(() => OnReceived(offer, path, error));
                _receiver.Start();
                _discovery = new Discovery(identity.Fingerprint, Machine.Text);
                _discovery.Found += (peer, online) => Post(() => UpdatePeer(peer, online));
                try { _discovery.Start(_interfaces); }
                catch (SocketException)
                {
                    _discovery.Dispose();
                    _discovery = null;
                    Notify("自动发现不可用，仍可通过 IP 连接。");
                }
                UpdateNetwork();
                _announcer.Start();
            }
            catch (Exception ex)
            {
                NetworkStatus.Text = "未监听";
                StatusDot.Fill = Brushes.IndianRed;
                MessageBox.Show(this, "接收服务未启动，请检查端口 42861 和本地数据目录。\n" + ex.Message,
                    App.ProductName, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Post(Action action)
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(() => { if (!_closing) action(); }));
        }

        private void Notify(string message)
        {
            ToastText.Text = message;
            Toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        private void UpdateNetwork()
        {
            var addresses = _interfaces.Select(n => n.Address.ToString()).Distinct().ToList();
            Addresses.ItemsSource = addresses;
            NoAddress.Visibility = addresses.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            NetworkStatus.Text = addresses.Count == 0 ? "离线" : _discovery == null ? "仅直连" : "在线";
            StatusDot.Fill = addresses.Count == 0 ? Brushes.Gray : new SolidColorBrush(Color.FromRgb(21, 169, 123));
        }

        private async void Scan(bool query)
        {
            if (_scanning || _closing || _identity == null) return;
            _scanning = true;
            try
            {
                var interfaces = await Task.Run(Lan.Interfaces);
                if (_closing) return;
                _interfaces = interfaces;
                UpdateNetwork();
                _discovery?.Announce(_interfaces, query);
                var now = DateTime.UtcNow;
                foreach (var p in _peers.ToList())
                    if (!_manual.Contains(p.Address) && (now - _lastSeen[p.Address]).TotalSeconds > 26)
                        UpdatePeer(p, false);
                await Task.WhenAll(_manual.ToArray().Select(RefreshDirect));
            }
            catch (NetworkInformationException) { Notify("无法刷新本机网络信息。"); }
            finally { _scanning = false; }
        }

        private async Task RefreshDirect(string address)
        {
            var known = _peers.FirstOrDefault(p => p.Address == address);
            if (known == null) return;
            try
            {
                var device = await Sender.ProbeAsync(address, _closed.Token);
                if (!_closing && device.Fingerprint == known.Fingerprint) UpdatePeer(device, true);
                else if (!_closing) UpdatePeer(known, false);
            }
            catch (Exception)
            {
                if (!_closing && _lastSeen.TryGetValue(address, out var seen) && (DateTime.UtcNow - seen).TotalSeconds > 26)
                    UpdatePeer(known, false);
            }
        }

        private void UpdatePeer(Peer device, bool online)
        {
            if (device.Fingerprint == _identity?.Fingerprint) return;
            var other = _peers.FirstOrDefault(p => p.Address == device.Address);
            if (!online)
            {
                if (other?.Fingerprint != device.Fingerprint) return;
                _manual.Remove(device.Address);
                _lastSeen.Remove(device.Address);
                _peers.Remove(other);
            }
            else
            {
                _lastSeen[device.Address] = DateTime.UtcNow;
                if (other != null && other.Fingerprint == device.Fingerprint && other.Name == device.Name) return;
                if (other != null) _peers.Remove(other);
                _peers.Add(device);
            }
            PeerCount.Text = _peers.Count.ToString();
            NoPeers.Visibility = _peers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshPeers(object sender, RoutedEventArgs e)
        {
            Scan(true);
            Notify("正在查找局域网设备…");
        }

        private void CopyAddress(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText((string)((Button)sender).Tag);
                Notify("IP 地址已复制");
            }
            catch (System.Runtime.InteropServices.COMException) { Notify("剪贴板正忙，请稍后重试。"); }
        }

        private void PeerChanged(object sender, SelectionChangedEventArgs e)
        {
            Target.Text = Selected?.Description ?? "选择接收设备";
            Target.ToolTip = Selected?.Description;
            Send.IsEnabled = Selected != null && _staged.Count > 0;
        }

        private void SelectTarget(object sender, RoutedEventArgs e)
        {
            if (_peers.Count == 0) { AddByIp(sender, e); return; }
            var menu = new ContextMenu { PlacementTarget = SelectPeer, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var p in _peers)
            {
                var option = new MenuItem { Header = p.Description, IsChecked = p == Selected };
                option.Click += (o, args) => Peers.SelectedItem = p;
                menu.Items.Add(option);
            }
            menu.Items.Add(new Separator());
            var add = new MenuItem { Header = "通过 IP 连接" };
            add.Click += AddByIp;
            menu.Items.Add(add);
            menu.IsOpen = true;
        }

        private void AddByIp(object sender, RoutedEventArgs e)
        {
            Workspace.IsEnabled = false;
            Overlay.Visibility = IpDialog.Visibility = Visibility.Visible;
            ConnectError.Text = "";
            IpEntry.Focus();
            IpEntry.SelectAll();
        }

        private async void ConnectIp(object sender, RoutedEventArgs e)
        {
            if (_probe != null) return;
            var address = IpEntry.Text.Trim();
            if (!IPAddress.TryParse(address, out var ip) || ip.ToString() != address || !Lan.Allows(ip, _interfaces))
            {
                ConnectError.Text = "请输入有效的局域网 IPv4 地址。";
                return;
            }
            if (IPAddress.IsLoopback(ip) || _interfaces.Any(a => a.Address.Equals(ip)))
            {
                ConnectError.Text = "这是本机地址，请填写对方的 IP。";
                return;
            }
            ConnectError.Text = "";
            Connect.IsEnabled = IpEntry.IsEnabled = false;
            Connect.Content = "连接中…";
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token))
            {
                _probe = cts;
                try
                {
                    var peer = await Sender.ProbeAsync(address, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    if (peer.Fingerprint == _identity?.Fingerprint) throw new TransferException("不能连接本机。");
                    _manual.Add(address);
                    UpdatePeer(peer, true);
                    Peers.SelectedItem = _peers.First(p => p.Address == address);
                    IpDialog.Visibility = Visibility.Collapsed;
                    ShowNextRequest();
                }
                catch (Exception ex) { if (!cts.IsCancellationRequested) ConnectError.Text = Display.Message(ex); }
                finally
                {
                    Connect.Content = "连接";
                    Connect.IsEnabled = IpEntry.IsEnabled = true;
                    _probe = null;
                }
            }
        }

        private void CancelIp(object sender, RoutedEventArgs e)
        {
            _probe?.Cancel();
            IpDialog.Visibility = Visibility.Collapsed;
            ShowNextRequest();
        }

        private void WindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && UpdatePanel.IsVisible && !Overlay.IsVisible)
            {
                HideUpdates(sender, e);
                e.Handled = true;
                return;
            }
            if (IpDialog.Visibility != Visibility.Visible) return;
            if (e.Key == Key.Escape) CancelIp(null, null);
            else if (e.Key == Key.Enter) ConnectIp(null, null);
            else return;
            e.Handled = true;
        }

        private void PickFolder(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "选择接收文件夹（已中断的文件保留在原目录）",
                InitialDirectory = _settings.Folder
            };
            if (dialog.ShowDialog(this) != true) return;
            _settings.Folder = FolderLabel.Text = dialog.FolderName;
            Save();
        }

        private void OpenFolder(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(_settings.Folder);
                Process.Start("explorer.exe", "\"" + _settings.Folder + "\"");
            }
            catch (Exception ex) { Notify(Display.Message(ex)); }
        }

        private void Save()
        {
            if (!_saveEnabled) return;
            try
            {
                _settings.History = _jobs.ToList();
                _settings.Save(_directory);
            }
            catch (Exception ex) { Notify("未能保存传输记录：" + ex.Message); }
        }

        private void WindowClosing(object sender, CancelEventArgs e)
        {
            if (_jobs.Any(j => j.Active) && MessageBox.Show(this, $"仍有传输任务。暂停并退出{App.ProductName}？", App.ProductName,
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _closing = true;
            _updates?.Dispose();
            _announcer.Stop();
            _closed.Cancel();
            foreach (var offer in _pending) offer.Respond(false);
            _discovery?.Dispose();
            _receiver?.Dispose();
            _identity?.Dispose();
            Save();
        }
    }
}
