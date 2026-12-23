using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Net.Wifi;
using Android.OS;
using Android.Runtime;
using Avalonia.Android;
using HaiDaoChuan.Client;
using HaiDaoChuan.Transport;
using AndroidPermission = Android.Manifest.Permission;

namespace HaiDaoChuan.Mobile;

[Application]
public sealed class MobileApplication(nint handle, JniHandleOwnership transfer)
    : AvaloniaAndroidApplication<App>(handle, transfer)
{
    public override void OnCreate()
    {
        var name = Android.Provider.Settings.Global.GetString(ContentResolver, "device_name");
        Lan.SetDeviceName(string.IsNullOrWhiteSpace(name) ? Build.Model ?? "Android" : name);
        base.OnCreate();
    }
}

[Activity(Label = "海盗传", MainLauncher = true, Exported = true, LaunchMode = LaunchMode.SingleTask,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout |
                           ConfigChanges.UiMode | ConfigChanges.SmallestScreenSize | ConfigChanges.KeyboardHidden,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const int LocalNetwork = 51;
    private WifiManager.MulticastLock _wifiLock;

    private bool IsAllowed => !OperatingSystem.IsAndroidVersionAtLeast(37) ||
        CheckSelfPermission(AndroidPermission.AccessLocalNetwork) == Permission.Granted;

    protected override void OnCreate(Bundle savedInstanceState)
    {
        MainView.AndroidUpdates = Path.Combine(FilesDir.AbsolutePath, "HaiDaoChuanUpdates");
        MainView.NetworkAllowed = IsAllowed;
        base.OnCreate(savedInstanceState);
        if (OperatingSystem.IsAndroidVersionAtLeast(37) && !IsAllowed && savedInstanceState == null)
            RequestPermissions([AndroidPermission.AccessLocalNetwork], LocalNetwork);
    }

    protected override void OnResume()
    {
        base.OnResume();
        MainView.AndroidInstall = InstallUpdate;
        EnableNetwork();
    }

    protected override void OnPause()
    {
        MainView.AndroidInstall = null;
        base.OnPause();
    }

    private void InstallUpdate(string path)
    {
        if (!PackageManager.CanRequestPackageInstalls())
        {
            StartActivity(new Intent(Android.Provider.Settings.ActionManageUnknownAppSources,
                Android.Net.Uri.Parse("package:" + PackageName)));
            throw new TransferException("系统尚未允许安装更新。授权后请再次点击安装。");
        }
        using var file = new Java.IO.File(path);
        var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(this, PackageName + ".updates", file);
        var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(uri, "application/vnd.android.package-archive");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        StartActivity(intent);
        Finish();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == LocalNetwork) EnableNetwork();
    }

    private void EnableNetwork()
    {
        MainView.NetworkAllowed = IsAllowed;
        if (!IsAllowed) return;
        if (_wifiLock == null && ApplicationContext.GetSystemService(Context.WifiService) is WifiManager wifi)
        {
            try
            {
                _wifiLock = wifi.CreateMulticastLock("HaiDaoChuan.Discovery");
                _wifiLock?.Acquire();
            }
            catch (Java.Lang.SecurityException) { /* 无广播权限时仍可通过 IP 直连。 */ }
        }
        (Content as MainView)?.Start();
    }

    protected override void OnStop()
    {
        if (_wifiLock?.IsHeld == true) _wifiLock.Release();
        _wifiLock?.Dispose();
        _wifiLock = null;
        base.OnStop();
    }

    protected override void OnDestroy()
    {
        (Content as MainView)?.Dispose();
        base.OnDestroy();
    }
}
