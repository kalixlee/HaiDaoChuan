using System.Collections.ObjectModel;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using HaiDaoChuan.Transport;

namespace HaiDaoChuan.Client;

public partial class MainView : UserControl, IDisposable
{
    public static bool NetworkAllowed { get; set; } = !OperatingSystem.IsAndroid();
    private readonly ObservableCollection<StagedFile> _basket = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly DispatcherTimer _messageTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private TransferSession _session;
    private FileStream _instance;
    private LocalFiles _files;
    private bool _starting, _busy, _compact, _showFiles, _editing, _connecting;
    private Incoming _showing;
    private Peer Selected => PeerList.SelectedItem as Peer;
    private TopLevel Host => TopLevel.GetTopLevel(this);

    public MainView()
    {
        InitializeComponent();
        var assembly = typeof(App).Assembly;
        Release.Text = $"v{assembly.GetName().Version.ToString(3)}  ·  著作者：{assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company}";
        Machine.Text = Lan.DeviceName;
        Basket.ItemsSource = _basket;
        OpenFolderButton.IsVisible = FolderBar.IsVisible = !OperatingSystem.IsAndroid();
        _messageTimer.Tick += (_, _) => { _messageTimer.Stop(); Notice.IsVisible = false; };
        _timer.Tick += async (_, _) => { if (_session != null) await _session.RefreshAsync(false); };
        SizeChanged += (_, _) => LayoutPanes();
        Loaded += (_, _) => { LayoutPanes(); StartUpdates(); Start(); };
        DropTarget.AddHandler(DragDrop.DropEvent, Dropped);
        DropTarget.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
    }

    public async void Start()
    {
        if (_stop.IsCancellationRequested || _starting || _session != null) return;
        if (!NetworkAllowed)
        {
            Network.Text = "未授权";
            Addresses.Text = "请在系统设置中允许访问局域网。";
            return;
        }
        _starting = true;
        TransferSession session = null;
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _files = new LocalFiles(Path.Combine(appData, "HaiDaoChuan"));
            _instance = new FileStream(Path.Combine(_files.DirectoryPath, "session.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            session = await Task.Run(() => new TransferSession(_files, action => Dispatcher.UIThread.Post(action)));
            if (_stop.IsCancellationRequested) { session.Dispose(); return; }
            session.Start();
            _session = session;
            if (_updates != null) session.AttachUpdates(_updates);
            Notice.IsVisible = false;
            session.Changed += UpdateNetwork;
            session.Error += Message;
            PeerList.ItemsSource = session.Peers;
            History.ItemsSource = session.Jobs;
            session.Jobs.CollectionChanged += (_, _) => EmptyHistory.IsVisible = session.Jobs.Count == 0;
            EmptyHistory.IsVisible = session.Jobs.Count == 0;
            FolderLabel.Text = session.Folder;
            UpdateNetwork();
            _timer.Start();
        }
        catch (Exception ex)
        {
            session?.Dispose();
            _session = null;
            _instance?.Dispose();
            Network.Text = "未监听";
            Addresses.Text = "无法启动接收服务";
            Message("请检查是否重复启动、端口 42861 和数据目录。" + ex.Message);
        }
        finally { _starting = false; }
    }

    private void Message(string text)
    {
        if (_stop.IsCancellationRequested) return;
        NoticeText.Text = text;
        Notice.IsVisible = true;
        _messageTimer.Stop();
        _messageTimer.Start();
    }

    private void UpdateNetwork()
    {
        var session = _session;
        if (session == null) return;
        var online = session.Addresses.Length > 0;
        Addresses.Text = online ? string.Join("\n", session.Addresses) : "未获取到局域网 IP";
        Network.Text = online ? session.CanDiscover ? "在线" : "仅直连" : "离线";
        Dot.Fill = online ? Brushes.SeaGreen : Brushes.Gray;
        DeviceCount.Text = "在线设备   " + session.Peers.Count;
        EmptyPeers.IsVisible = session.Peers.Count == 0;
        if (!_editing && _showing != session.Request) ShowRequest();
        UpdateBasket();
    }

    private void LayoutPanes()
    {
        _compact = Bounds.Width < 740;
        Tabs.IsVisible = _compact;
        Panes.ColumnDefinitions[0].Width = _compact ? new GridLength(0) : new GridLength(264);
        Grid.SetColumn(Devices, _compact ? 1 : 0);
        Devices.IsVisible = !_compact || !_showFiles;
        Transfers.IsVisible = !_compact || _showFiles;
        Transfers.Margin = _compact ? new Thickness(14, 9, 14, 6) : new Thickness(24, 15, 24, 0);
        Devices.Margin = _compact ? new Thickness(0, 10, 0, 0) : new Thickness();
        DevicesTab.Classes.Set("primary", !_showFiles);
        FilesTab.Classes.Set("primary", _showFiles);
        PickLabel.Text = OperatingSystem.IsAndroid() ? "选择文件" : "选择或拖放文件";
        UpdateTarget();
    }

    private void ShowPeers(object sender, RoutedEventArgs e) { _showFiles = false; LayoutPanes(); }
    private void ShowFiles(object sender, RoutedEventArgs e) { _showFiles = true; LayoutPanes(); }
    private void ChoosePeer(object sender, RoutedEventArgs e)
    {
        if (_compact) ShowPeers(sender, e);
        else if (PeerList.ItemCount == 0) AddByIp(sender, e);
        else { PeerList.Focus(); PeerList.SelectedIndex = -1; }
    }

    private async void Refresh(object sender, RoutedEventArgs e)
    {
        if (_session != null) await _session.RefreshAsync(true);
        else Start();
    }

    private void SelectPeer(object sender, SelectionChangedEventArgs e)
    {
        UpdateBasket();
        if (Selected != null && _compact) ShowFiles(sender, e);
    }

    private void UpdateBasket()
    {
        var any = _basket.Count != 0;
        SelectFiles.IsVisible = !any;
        AddButton.IsVisible = Basket.IsVisible = any;
        BasketTitle.Text = _busy ? "正在准备文件…" :
            any ? $"{_basket.Count} 个文件   ·   {Display.Bytes(_basket.Sum(f => f.Length))}" : "发送文件";
        UpdateTarget();
        SelectFiles.IsEnabled = AddButton.IsEnabled = !_busy;
        SendButton.IsEnabled = !_busy && any && Selected != null && _session != null;
    }

    private void UpdateTarget()
    {
        var peer = Selected;
        Target.Text = peer == null ? "选择接收设备" :
            _compact ? $"{peer.Name}\n{peer.Address}" : peer.Description;
        ToolTip.SetTip(Target, peer?.Description);
    }

    private async void Choose(object sender, RoutedEventArgs e)
    {
        if (_busy || _session == null) { if (_session == null) Start(); return; }
        try
        {
            var files = await Host.StorageProvider.OpenFilePickerAsync(
                new FilePickerOpenOptions { Title = "选择要发送的文件", AllowMultiple = true });
            await StageAsync(files);
        }
        catch (Exception ex) { Message(Display.Message(ex)); }
    }

    private async void Dropped(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var files = e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().ToArray();
        if (files?.Length > 0) await StageAsync(files);
        else Message("只支持文件，文件夹请先压缩。");
    }

    private async Task StageAsync(IEnumerable<IStorageFile> files)
    {
        if (_busy || _session == null) return;
        _busy = true;
        UpdateBasket();
        try
        {
            foreach (var item in files)
            {
                using (item)
                {
                    if (_stop.IsCancellationRequested) break;
                    if (OperatingSystem.IsAndroid())
                    {
                        await using var input = await item.OpenReadAsync();
                        var file = await _files.ImportAsync(item.Name, input, _stop.Token);
                        if (_stop.IsCancellationRequested) _files.ReleaseCopy(file.Path);
                        else _basket.Add(file);
                    }
                    else
                    {
                        var path = item.TryGetLocalPath();
                        if (path == null) throw new TransferException("请选择本地文件。");
                        if (!_basket.Any(f => f.Path == path)) _basket.Add(LocalFiles.Select(path));
                    }
                }
            }
        }
        catch (Exception ex) { Message(Display.Message(ex)); }
        finally { _busy = false; UpdateBasket(); }
    }

    private void Unstage(object sender, RoutedEventArgs e)
    {
        var file = (StagedFile)((Button)sender).DataContext;
        _basket.Remove(file);
        if (OperatingSystem.IsAndroid()) _files.ReleaseCopy(file.Path);
        UpdateBasket();
    }

    private void Send(object sender, RoutedEventArgs e)
    {
        if (Selected == null || _busy || _session == null) return;
        _session.Send(Selected, _basket);
        _basket.Clear();
        UpdateBasket();
        if (History.ItemCount > 0) History.ScrollIntoView(0);
    }

    private static Job Row(object sender) => (Job)((Button)sender).DataContext;
    private void Pause(object sender, RoutedEventArgs e) => _session.Pause(Row(sender));
    private void Resume(object sender, RoutedEventArgs e) => _session.Resume(Row(sender));
    private void Dismiss(object sender, RoutedEventArgs e) => _session.Remove(Row(sender));

    private async void Export(object sender, RoutedEventArgs e)
    {
        var job = Row(sender);
        _exports++;
        try
        {
            using var destination = await Host.StorageProvider.SaveFilePickerAsync(
                new FilePickerSaveOptions { Title = "另存文件", SuggestedFileName = job.FileName });
            if (destination == null || destination.TryGetLocalPath() == job.LocalPath) return;
            await using var source = File.OpenRead(job.LocalPath);
            await using (var output = await destination.OpenWriteAsync())
            {
                if (output.CanSeek) output.SetLength(0);
                await source.CopyToAsync(output, 256 * 1024, _stop.Token);
            }
            Message("已保存：" + destination.Name);
        }
        catch (Exception ex) { Message(Display.Message(ex)); }
        finally { _exports--; }
    }

    private async void PickFolder(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        try
        {
            var folders = await Host.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                { Title = "更改接收目录，未完成文件仍在原目录" });
            using var folder = folders.FirstOrDefault();
            if (folder == null) return;
            _session.SetFolder(folder.TryGetLocalPath() ?? throw new TransferException("请选择本地目录。"));
            FolderLabel.Text = _session.Folder;
        }
        catch (Exception ex) { Message(Display.Message(ex)); }
    }

    private async void OpenFolder(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        try
        {
            if (!await Host.Launcher.LaunchDirectoryInfoAsync(Directory.CreateDirectory(_session.Folder)))
                Message("无法打开接收目录：" + _session.Folder);
        }
        catch (Exception ex) { Message(Display.Message(ex)); }
    }

    private void AddByIp(object sender, RoutedEventArgs e)
    {
        if (_session == null) { Start(); return; }
        _editing = true;
        Workspace.IsEnabled = false;
        Overlay.IsVisible = Ip.IsVisible = true;
        PromptTitle.Text = "通过 IP 连接";
        PromptBody.Text = "对方的局域网 IPv4 地址";
        PromptFile.IsVisible = PromptDetail.IsVisible = false;
        CancelButton.Content = "取消";
        ConfirmButton.Content = "连接";
        Ip.Focus();
        Ip.SelectAll();
    }

    private void ShowRequest()
    {
        _editing = false;
        _showing = _session.Request;
        var offer = _showing;
        Overlay.IsVisible = offer != null;
        Workspace.IsEnabled = offer == null && !UpdatePanel.IsVisible;
        if (offer == null) return;
        Ip.IsVisible = false;
        PromptTitle.Text = "收到文件请求";
        PromptBody.Text = $"{offer.Computer}    {offer.Address}";
        PromptFile.IsVisible = PromptDetail.IsVisible = true;
        PromptFile.Text = offer.FileName;
        PromptDetail.Text = Display.Bytes(offer.Length) +
            (offer.Existing > 0 ? $"  ·  已接收 {Display.Bytes(offer.Existing)}" : "") +
            (OperatingSystem.IsAndroid() ? "" : "\n保存至 " + offer.Folder);
        CancelButton.Content = "拒绝";
        ConfirmButton.Content = offer.Existing > 0 ? "继续接收" : "接收";
    }

    private void IpKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Confirm(sender, e);
        if (e.Key == Key.Escape) Cancel(sender, e);
    }

    private void Cancel(object sender, RoutedEventArgs e)
    {
        if (_connecting) return;
        if (_editing) ShowRequest();
        else if (_showing != null && _showing == _session.Request) _session.Respond(false);
    }

    private async void Confirm(object sender, RoutedEventArgs e)
    {
        if (_connecting) return;
        if (!_editing)
        {
            if (_showing != null && _showing == _session.Request) _session.Respond(true);
            ShowFiles(sender, e);
            return;
        }
        _connecting = true;
        ConfirmButton.IsEnabled = CancelButton.IsEnabled = Ip.IsEnabled = false;
        ConfirmButton.Content = "连接中…";
        try
        {
            PeerList.SelectedItem = await _session.ConnectAsync(Ip.Text?.Trim() ?? "");
            ShowRequest();
            ShowFiles(sender, e);
        }
        catch (Exception ex)
        {
            PromptDetail.Text = Display.Message(ex);
            PromptDetail.IsVisible = true;
            ConfirmButton.Content = "连接";
        }
        finally
        {
            _connecting = false;
            ConfirmButton.IsEnabled = CancelButton.IsEnabled = Ip.IsEnabled = true;
        }
    }

    public void Dispose()
    {
        if (_stop.IsCancellationRequested) return;
        _stop.Cancel();
        _updates?.Dispose();
        _timer.Stop();
        _messageTimer.Stop();
        _session?.Dispose();
        if (OperatingSystem.IsAndroid())
            foreach (var file in _basket) _files.ReleaseCopy(file.Path);
        _instance?.Dispose();
    }
}
