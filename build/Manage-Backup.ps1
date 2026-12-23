#requires -Version 7.5
param(
    [ValidateSet('SetPassword','Verify','Restore')][string]$Action = 'Verify',
    [string]$Folder = $PSScriptRoot,
    [int]$TimeoutMinutes = 0
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/SigningKey.ps1"
$folderItem = Get-Item -LiteralPath $Folder
if ($folderItem.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw '备份目录不能是链接。' }
$file = Join-Path $folderItem.FullName 'updates-v2.p8'
$pin = [IO.File]::ReadAllText((Join-Path $folderItem.FullName 'release.pub')).Trim()
$fingerprint = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Convert]::FromBase64String($pin)))
$repoPin = Join-Path $PSScriptRoot '../shared/Updates/release.pub'
if ((Test-Path -LiteralPath $repoPin) -and [IO.File]::ReadAllText($repoPin).Trim() -cne $pin) {
    throw '备份与仓库中的更新公钥不同。'
}
if ($Action -eq 'Restore' -and (Test-Path -LiteralPath $signerPath)) {
    throw '本机已有签名身份，不覆盖。请改用 Verify 验证备份。'
}
$set = $Action -eq 'SetPassword'
if ($set) { $key = Open-LocalSigner $pin }
Add-Type -AssemblyName PresentationFramework
$ui = [Windows.Markup.XamlReader]::Parse(@'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    Title="海盗传 | 更新签名备份" Width="518" SizeToContent="Height" ResizeMode="NoResize"
    WindowStartupLocation="CenterScreen" FontSize="14" FontFamily="Microsoft YaHei UI" Background="White">
    <StackPanel Margin="24">
        <TextBlock Name="Heading" FontSize="20" FontWeight="SemiBold"/>
        <TextBlock Name="Info" Margin="0,12,0,16" TextWrapping="Wrap"/>
        <TextBlock Name="Label"/>
        <PasswordBox Name="First" Margin="0,5,0,12" Padding="6" MaxLength="256"/>
        <StackPanel Name="Confirmation">
            <TextBlock Text="确认新密码"/>
            <PasswordBox Name="Again" Margin="0,5,0,12" Padding="6" MaxLength="256"/>
        </StackPanel>
        <TextBlock Name="Feedback" Foreground="#9A3309" TextWrapping="Wrap" Margin="0,0,0,12"/>
        <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
            <Button IsCancel="True" Content="取消" Padding="14,6" Margin="0,0,10,0"/>
            <Button Name="Accept" IsDefault="True" Padding="14,6" Background="#076C5B" Foreground="White"/>
        </StackPanel>
    </StackPanel>
</Window>
'@)
$first = $ui.FindName('First')
$again = $ui.FindName('Again')
$hint = $ui.FindName('Feedback')
$button = $ui.FindName('Accept')
$button.Content = @{ SetPassword='保存并验证'; Verify='验证备份'; Restore='恢复并验证' }[$Action]
$ui.FindName('Heading').Text = @{ SetPassword='设置更新密钥的备份密码'; Verify='验证更新密钥备份'; Restore='恢复更新签名身份' }[$Action]
if ($set) {
    $ui.FindName('Info').Text = "$file`n请使用独立密码，另存到密码管理器。请勿发送到聊天。只有保存成功后，才能凭此密码在另一台电脑上恢复。"
    $ui.FindName('Label').Text = '新密码（至少 16 个字符）'
} else {
    $ui.FindName('Info').Text = "请核对公钥指纹（SHA-256）：`n$fingerprint"
    $ui.FindName('Confirmation').Visibility = 'Collapsed'
    $ui.FindName('Label').Text = '备份密码'
}
function Get-Chars([Security.SecureString]$Value) {
    $mem = [Runtime.InteropServices.Marshal]::SecureStringToGlobalAllocUnicode($Value)
    try {
        $chars = [char[]]::new($Value.Length)
        [Runtime.InteropServices.Marshal]::Copy($mem, $chars, 0, $chars.Length)
        return ,$chars
    } finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeGlobalAllocUnicode($mem)
        $Value.Dispose()
    }
}
$button.Add_Click({
    $pwdChars = Get-Chars $first.SecurePassword
    $confirm = Get-Chars $again.SecurePassword
    try {
        if ($set) {
            if ($pwdChars.Length -lt 16) { $hint.Text = '请至少输入 16 个字符。'; return }
            if (![Collections.StructuralComparisons]::StructuralEqualityComparer.Equals($pwdChars, $confirm)) {
                $hint.Text = '两次输入的密码不一致。'; return
            }
            Save-BackupSigner $key $file $pwdChars $pin -Replace
        } else {
            $recovered = Open-BackupSigner $file $pwdChars $pin
            try {
                if ($Action -eq 'Restore') {
                    Save-LocalSigner $recovered $pin
                    (Open-LocalSigner $pin).Dispose()
                }
            } finally { $recovered.Dispose() }
        }
        $first.Clear()
        $again.Clear()
        $ui.DialogResult = $true
    } catch { $hint.Text = '操作失败。请检查密码、文件、公钥和本机目录权限。' }
    finally { [Array]::Clear($pwdChars); [Array]::Clear($confirm) }
})
$ui.Add_ContentRendered({ $null = $first.Focus() })
if ($TimeoutMinutes -gt 0) {
    $timer = [Windows.Threading.DispatcherTimer]::new()
    $timer.Interval = [TimeSpan]::FromMinutes($TimeoutMinutes)
    $timer.Add_Tick({ $timer.Stop(); $ui.Close() })
    $timer.Start()
}
try {
    if ($ui.ShowDialog() -ne $true) { Write-Host '未完成密码操作，原文件未变。'; exit 2 }
    if ($timer) { $timer.Stop() }
    Write-Host "已完成 $Action，独立签名及验签通过。公钥指纹：$fingerprint"
    $null = [Windows.MessageBox]::Show("操作成功，已通过恢复签名验证。`n请把备份密码和加密文件分开保管。", '海盗传')
} finally {
    if ($timer) { $timer.Stop() }
    if ($set) { $key.Dispose() }
}
