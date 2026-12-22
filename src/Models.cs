using HaiDaoChuan.Transport;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Xml;
using System.Xml.Serialization;

namespace HaiDaoChuan
{
    public static class Display
    {
        private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB", "EB" };
        public static string Bytes(long bytes)
        {
            double value = bytes;
            int index = 0;
            while (value >= 1024 && index < Units.Length - 1) { value /= 1024; index++; }
            return $"{value:0.##} {Units[index]}";
        }

        public static string Message(Exception error)
        {
            if (error is TransferException) return error.Message;
            if (error is FileNotFoundException) return "找不到原文件，请检查文件位置。";
            if (error is DirectoryNotFoundException) return "目录不存在，请检查保存位置。";
            if (error is UnauthorizedAccessException) return "文件或目录没有访问权限。";
            if (error is PathTooLongException) return "文件路径过长。";
            if (error is AuthenticationException) return "加密连接失败，请核对对方设备。";
            if (error is SocketException) return "连接失败，请检查对方是否在线和防火墙设置。";
            if (error is IOException) return "传输中断，请检查网络和文件是否可用。";
            if (error is OperationCanceledException) return "已暂停";
            return "操作失败：" + error.Message;
        }
    }

    public sealed class StagedFile
    {
        public string Path { get; set; }
        public long Length { get; set; }
        public string Name => System.IO.Path.GetFileName(Path);
        public string Size => Display.Bytes(Length);
        public string Symbol
        {
            get
            {
                switch (System.IO.Path.GetExtension(Path).ToLowerInvariant())
                {
                    case ".jpg": case ".jpeg": case ".png": case ".webp": case ".bmp": case ".gif": return "\ue31c";
                    case ".zip": case ".7z": case ".rar": case ".tar": return "\ue30c";
                    case ".csv": case ".xls": case ".xlsx": return "\ue326";
                    case ".mp4": case ".mkv": case ".avi": return "\ue32b";
                    case ".mp3": case ".flac": case ".wav": return "\ue30d";
                    default: return "\ue0d0";
                }
            }
        }
    }

    public enum JobStatus { Queued, Preparing, Connecting, Waiting, Moving, Verifying, Paused, Interrupted, Done, Failed }

    public sealed class Job : INotifyPropertyChanged
    {
        public Peer Peer { get; set; }
        public bool Receiving { get; set; }
        public string LocalPath { get; set; }
        public string FileName { get; set; }
        public long Length { get; set; }
        public long Transferred { get; set; }
        public string Digest { get; set; }
        public JobStatus Status { get; set; }
        public string Problem { get; set; }
        public DateTime Time { get; set; } = DateTime.Now;
        private readonly Stopwatch _speedTimer = new Stopwatch();
        private long _sample;
        private double _speed;
        private long _stagePosition;

        public event PropertyChangedEventHandler PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

        public void Apply(Update update)
        {
            _stagePosition = update.Position;
            switch (update.Stage)
            {
                case Stage.Preparing:
                    Status = JobStatus.Preparing;
                    break;
                case Stage.Connecting:
                    Digest = update.Digest;
                    Status = JobStatus.Connecting;
                    break;
                case Stage.Waiting:
                    Status = JobStatus.Waiting;
                    break;
                case Stage.Transferring:
                    if (Status != JobStatus.Moving || !_speedTimer.IsRunning)
                    {
                        _speedTimer.Restart();
                        _sample = update.Offset;
                        _speed = 0;
                    }
                    if (_speedTimer.ElapsedMilliseconds >= 450)
                    {
                        _speed = (update.Position - _sample) / _speedTimer.Elapsed.TotalSeconds;
                        _sample = update.Position;
                        _speedTimer.Restart();
                    }
                    Transferred = update.Position;
                    Status = JobStatus.Moving;
                    break;
                case Stage.Verifying:
                    Transferred = Length;
                    Status = JobStatus.Verifying;
                    break;
            }
            Refresh();
        }

        [XmlIgnore] public bool Active => Status <= JobStatus.Verifying;
        [XmlIgnore] public bool CanContinue => !Receiving && (Status == JobStatus.Paused || Status == JobStatus.Failed);
        [XmlIgnore] public bool Completed => Status == JobStatus.Done;
#if NET
        [XmlIgnore] public bool CanExport => Completed && Receiving;
        [XmlIgnore] public bool CanDismiss => !Active && !(OperatingSystem.IsAndroid() && CanExport);
#endif
        [XmlIgnore] public bool Removable => !Active && !Completed;
        [XmlIgnore] public bool HasBar => Active || Status == JobStatus.Paused || Status == JobStatus.Interrupted;
        [XmlIgnore] public string Icon => Receiving ? "\ue047" : "\ue051";
        [XmlIgnore] public string IconColor => Receiving ? "#4A6BD6" : "#008576";
        [XmlIgnore] public string IconFill => Receiving ? "#ECF1FF" : "#E1F6F0";
        [XmlIgnore] public string Source => (Receiving ? "来自 " : "发给 ") + Peer.Description;
        [XmlIgnore] public string Size => Display.Bytes(Length);
        [XmlIgnore] public string Tooltip => $"{FileName}\n{Source}\n{LocalPath}\n{Time:yyyy-MM-dd HH:mm:ss}" +
                                             (string.IsNullOrEmpty(Problem) ? "" : "\n" + Problem);
        [XmlIgnore] public double Percent => Length <= 0 ? 0 : Math.Min(100, 100.0 *
            (Status == JobStatus.Preparing || Status == JobStatus.Verifying ? _stagePosition : Transferred) / Length);
        [XmlIgnore] public string StateColor => Status == JobStatus.Failed ? "#BE493C" :
            Completed || Status == JobStatus.Moving ? "#007F6D" : "#647481";
        [XmlIgnore] public string StateText
        {
            get
            {
                switch (Status)
                {
                    case JobStatus.Queued: return "排队中";
                    case JobStatus.Preparing: return $"准备中  {Percent:0}%";
                    case JobStatus.Connecting: return "连接中";
                    case JobStatus.Waiting: return "等待对方接收";
                    case JobStatus.Moving: return (Receiving ? "接收中" : "发送中") + $"  {Percent:0.0}%";
                    case JobStatus.Verifying: return Receiving ? $"校验中  {Percent:0}%" : "等待对方校验";
                    case JobStatus.Paused: return "已暂停";
                    case JobStatus.Interrupted: return "等待对方续传";
                    case JobStatus.Done: return Receiving ? "已接收" : "已发送";
                    default: return Problem;
                }
            }
        }
        [XmlIgnore] public string Extra => Status == JobStatus.Moving && _speed > 0 ?
            Display.Bytes((long)_speed) + "/s" : Status == JobStatus.Paused || Status == JobStatus.Interrupted ?
                Display.Bytes(Transferred) + " / " + Size : Time.ToString(Time.Date == DateTime.Today ? "HH:mm" : "MM-dd HH:mm");
    }

    public sealed class Preferences
    {
        public string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile), "Downloads", "海盗传");
        public List<Job> History { get; set; } = new List<Job>();

        public static Preferences Load(string directory)
        {
            var path = Path.Combine(directory, "state.xml");
            if (!File.Exists(path)) return new Preferences();
            using (var input = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
            {
                var result = (Preferences)new XmlSerializer(typeof(Preferences)).Deserialize(input);
                foreach (var item in result.History.Where(j => j.Active))
                    item.Status = item.Receiving ? JobStatus.Interrupted : JobStatus.Paused;
                return result;
            }
        }

        public void Save(string directory)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "state.xml");
            using (var output = File.Create(path + ".new"))
                new XmlSerializer(typeof(Preferences)).Serialize(output, this);
            if (File.Exists(path)) File.Replace(path + ".new", path, null);
            else File.Move(path + ".new", path);
        }
    }
}
