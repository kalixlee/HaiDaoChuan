using HaiDaoChuan.Transport;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace HaiDaoChuan
{
    public partial class MainWindow
    {
        private readonly ObservableCollection<StagedFile> _staged = new ObservableCollection<StagedFile>();
        private readonly ObservableCollection<Job> _jobs = new ObservableCollection<Job>();
        private readonly Queue<Job> _queue = new Queue<Job>();
        private readonly List<Incoming> _pending = new List<Incoming>();
        private readonly Dictionary<Incoming, Job> _inbound = new Dictionary<Incoming, Job>();
        private CancellationTokenSource _sending;
        private Job _current;

        private void ChooseFiles(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog { Multiselect = true, Title = "选择要发送的文件", CheckFileExists = true };
            if (dialog.ShowDialog(this) == true) StageFiles(dialog.FileNames);
        }

        private void FilesOver(object sender, DragEventArgs e)
        {
            var valid = e.Data.GetDataPresent(DataFormats.FileDrop);
            DragHighlight.Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
            e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void FilesLeave(object sender, DragEventArgs e) => DragHighlight.Visibility = Visibility.Collapsed;

        private void FilesDrop(object sender, DragEventArgs e)
        {
            DragHighlight.Visibility = Visibility.Collapsed;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) StageFiles(paths);
            e.Handled = true;
        }

        private void StageFiles(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                try
                {
                    var file = new FileInfo(path);
                    if (!file.Exists) { Notify("仅支持文件，目录请先压缩。"); continue; }
                    Protocol.CheckFileName(file.Name);
                    if (_staged.Any(f => string.Equals(f.Path, file.FullName, StringComparison.OrdinalIgnoreCase))) continue;
                    _staged.Add(new StagedFile { Path = file.FullName, Length = file.Length });
                }
                catch (Exception ex) { Notify(Display.Message(ex)); }
            }
            UpdateBasket();
        }

        private void RemoveFile(object sender, RoutedEventArgs e)
        {
            _staged.Remove((StagedFile)((Button)sender).DataContext);
            UpdateBasket();
        }

        private void ClearBasket(object sender, RoutedEventArgs e)
        {
            _staged.Clear();
            UpdateBasket();
        }

        private void UpdateBasket()
        {
            DropButton.Visibility = _staged.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            FileBasket.Visibility = _staged.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            BasketSize.Text = $"{_staged.Count} 个文件    ·    {Display.Bytes(_staged.Sum(f => f.Length))}";
            Send.IsEnabled = Selected != null && _staged.Count > 0;
        }

        private void SendFiles(object sender, RoutedEventArgs e)
        {
            var device = Selected;
            if (device == null || _staged.Count == 0) return;
            var jobs = _staged.Select(f => new Job
            {
                FileName = f.Name, LocalPath = f.Path, Length = f.Length, Peer = device
            }).ToList();
            foreach (var job in jobs.AsEnumerable().Reverse()) _jobs.Insert(0, job);
            foreach (var job in jobs) _queue.Enqueue(job);
            ClearBasket(null, null);
            All.IsChecked = true;
            History.ScrollIntoView(jobs[0]);
            RecordChanges();
            ProcessQueue();
        }

        private async void ProcessQueue()
        {
            if (_current != null) return;
            while (_queue.Count > 0 && !_closing)
            {
                var job = _queue.Dequeue();
                if (job.Status != JobStatus.Queued || !_jobs.Contains(job)) continue;
                _current = job;
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token))
                {
                    _sending = cts;
                    var progress = new Progress<Update>(u =>
                    {
                        if (_sending != cts || _closing || cts.IsCancellationRequested) return;
                        job.Apply(u);
                        if (u.Stage == Stage.Connecting) Save();
                    });
                    try
                    {
                        await Sender.SendAsync(job.Peer, job.LocalPath, job.Length, job.Digest,
                            ((IProgress<Update>)progress).Report, cts.Token);
                        job.Transferred = job.Length;
                        job.Status = JobStatus.Done;
                    }
                    catch (Exception ex)
                    {
                        job.Status = cts.IsCancellationRequested ? JobStatus.Paused : JobStatus.Failed;
                        job.Problem = cts.IsCancellationRequested ? null : Display.Message(ex);
                    }
                    finally
                    {
                        _current = null;
                        _sending = null;
                        job.Refresh();
                        RecordChanges();
                    }
                }
            }
        }

        private void PauseJob(object sender, RoutedEventArgs e)
        {
            var job = (Job)((Button)sender).DataContext;
            if (job.Receiving)
            {
                var request = _inbound.FirstOrDefault(p => p.Value == job).Key;
                request?.Pause();
            }
            else if (_current == job) _sending?.Cancel();
            else if (job.Status == JobStatus.Queued)
            {
                job.Status = JobStatus.Paused;
                job.Refresh();
                RecordChanges();
            }
        }

        private void ContinueJob(object sender, RoutedEventArgs e)
        {
            var job = (Job)((Button)sender).DataContext;
            if (!job.CanContinue) return;
            var peer = _peers.FirstOrDefault(p => p.Fingerprint == job.Peer.Fingerprint);
            if (peer != null) job.Peer = peer;
            job.Status = JobStatus.Queued;
            job.Problem = null;
            job.Refresh();
            if (!_queue.Contains(job)) _queue.Enqueue(job);
            Save();
            ProcessQueue();
        }

        private void OnRequest(Incoming offer)
        {
            _pending.Add(offer);
            ShowNextRequest();
            if (!IsActive) FlashWindow(new WindowInteropHelper(this).Handle, true);
        }

        [DllImport("user32.dll")]
        private static extern bool FlashWindow(IntPtr hwnd, bool invert);

        private void ShowNextRequest()
        {
            if (IpDialog.Visibility == Visibility.Visible) return;
            if (_pending.Count == 0)
            {
                Overlay.Visibility = ReceiveDialog.Visibility = Visibility.Collapsed;
                Workspace.IsEnabled = !UpdatePanel.IsVisible;
                Title = App.ProductName;
                return;
            }
            var offer = _pending[0];
            Title = $"{App.ProductName} · {_pending.Count} 个文件请求";
            Workspace.IsEnabled = false;
            Overlay.Visibility = ReceiveDialog.Visibility = Visibility.Visible;
            ReceiveFrom.Text = offer.Computer;
            ReceiveAddress.Text = "IP  " + offer.Address;
            ReceiveName.Text = offer.FileName;
            ReceiveSize.Text = Display.Bytes(offer.Length) +
                (offer.Existing > 0 ? $"    ·    已接收 {Display.Bytes(offer.Existing)}" : "");
            ReceiveFolder.Text = "保存至    " + offer.Folder;
            Accept.Content = offer.Existing > 0 ? "继续接收" : "接收";
        }

        private void AcceptFile(object sender, RoutedEventArgs e)
        {
            if (_pending.Count == 0) return;
            var offer = _pending[0];
            if (!offer.Respond(true)) return;
            _pending.RemoveAt(0);
            var previous = _jobs.FirstOrDefault(x => x.Receiving && !x.Active && !x.Completed &&
                x.FileName == offer.FileName && x.Digest == offer.Digest && x.Peer.Address == offer.Address);
            if (previous != null) _jobs.Remove(previous);
            var job = new Job
            {
                Receiving = true, FileName = offer.FileName, Length = offer.Length,
                Digest = offer.Digest, LocalPath = offer.Folder, Transferred = offer.Existing, Status = JobStatus.Moving,
                Peer = new Peer { Name = offer.Computer, Address = offer.Address }
            };
            _inbound[offer] = job;
            _jobs.Insert(0, job);
            All.IsChecked = true;
            History.ScrollIntoView(job);
            ShowNextRequest();
            RecordChanges();
        }

        private void RejectFile(object sender, RoutedEventArgs e)
        {
            if (_pending.Count == 0) return;
            _pending[0].Respond(false);
            _pending.RemoveAt(0);
            ShowNextRequest();
        }

        private void OnReceived(Incoming offer, string path, Exception error)
        {
            if (_pending.Remove(offer)) ShowNextRequest();
            if (!_inbound.TryGetValue(offer, out var job)) return;
            _inbound.Remove(offer);
            if (path != null)
            {
                job.Status = JobStatus.Done;
                job.LocalPath = path;
                job.FileName = Path.GetFileName(path);
                job.Transferred = job.Length;
            }
            else
            {
                job.Status = error is IOException || error is SocketException || error is OperationCanceledException
                    ? JobStatus.Interrupted : JobStatus.Failed;
                job.Problem = error == null ? "传输中断" : Display.Message(error);
                try
                {
                    job.Transferred = File.Exists(offer.Partial) ? new FileInfo(offer.Partial).Length : 0;
                }
                catch (IOException) { }
            }
            job.Refresh();
            RecordChanges();
        }

        private void FilterChanged(object sender, RoutedEventArgs e)
        {
            if (History == null) return;
            History.Items.Filter = o => All.IsChecked == true || ((Job)o).Receiving == (IncomingOnly.IsChecked == true);
            UpdateHistory();
        }

        private void UpdateHistory()
        {
            NoHistory.Visibility = History.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ClearButton.IsEnabled = History.Items.Cast<Job>().Any(j => j.Completed);
        }

        private void RecordChanges()
        {
            foreach (var old in _jobs.Where(x => x.Completed).Skip(200).ToList()) _jobs.Remove(old);
            UpdateHistory();
            Save();
        }

        private void ClearFinished(object sender, RoutedEventArgs e)
        {
            foreach (var item in History.Items.Cast<Job>().Where(j => j.Completed).ToArray()) _jobs.Remove(item);
            RecordChanges();
        }

        private void RemoveJob(object sender, RoutedEventArgs e)
        {
            var job = (Job)((Button)sender).DataContext;
            if (!job.Removable) return;
            _jobs.Remove(job);
            RecordChanges();
        }

        private void RevealJob(object sender, RoutedEventArgs e)
        {
            var path = ((Job)((Button)sender).DataContext).LocalPath;
            if (!File.Exists(path)) { Notify("未找到文件，可能已移动或删除。"); return; }
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Exception ex) { Notify(Display.Message(ex)); }
        }
    }
}
