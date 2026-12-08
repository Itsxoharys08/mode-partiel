Add-Type -AssemblyName PresentationFramework
Add-Type @'
using System; using System.Runtime.InteropServices;
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDevEnum {}
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEnum { int a(); int GetDefault(int flow, int role, out IDev d); }
[Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDev { int Activate(ref Guid id, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
[Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IVol { int a(); int b(); int c(); int d(); int e(); int f(); int g(); int h(); int i(); int j(); int k();
  int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, IntPtr ctx); int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }
public static class Pc {
  static IVol Vol() { IDev d; ((IEnum)(new MMDevEnum())).GetDefault(0, 1, out d);
    Guid id = typeof(IVol).GUID; object o; d.Activate(ref id, 23, IntPtr.Zero, out o); return (IVol)o; }
  public static bool IsMuted() { bool m; Vol().GetMute(out m); return m; }
  public static void Mute(bool m) { Vol().SetMute(m, IntPtr.Zero); }
  [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
}
'@

[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="Mode Partiel" Width="460" SizeToContent="Height" ResizeMode="CanMinimize"
        WindowStartupLocation="CenterScreen" Background="#15161E" FontFamily="Segoe UI" FontSize="14">
  <Window.Resources>
    <Style TargetType="TextBlock"><Setter Property="Foreground" Value="#E8E9F3"/><Setter Property="TextWrapping" Value="Wrap"/></Style>
    <Style TargetType="CheckBox"><Setter Property="Foreground" Value="#E8E9F3"/><Setter Property="Margin" Value="0,12,0,0"/></Style>
    <Style TargetType="TextBox"><Setter Property="Padding" Value="8,6"/><Setter Property="Margin" Value="0,4,0,0"/></Style>
    <Style TargetType="Button">
      <Setter Property="Foreground" Value="White"/><Setter Property="Background" Value="#6C5CE7"/>
      <Setter Property="Margin" Value="0,12,0,0"/><Setter Property="Cursor" Value="Hand"/>
      <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
        <Border Background="{TemplateBinding Background}" CornerRadius="10" Padding="12,10">
          <ContentPresenter HorizontalAlignment="Center"/></Border>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
  </Window.Resources>
  <StackPanel Margin="24">
    <TextBlock Text="Mode Partiel" FontSize="26" FontWeight="Bold"/>
    <TextBlock Text="Matière" Margin="0,16,0,0"/>
    <TextBox x:Name="Cours"/>
    <TextBlock Text="Durée normale (en minutes)" Margin="0,12,0,0"/>
    <TextBox x:Name="Duree" Text="120"/>
    <CheckBox x:Name="Tiers" Content="J'ai un tiers-temps"/>
    <TextBlock x:Name="Total" Margin="0,8,0,0" Foreground="#A29BFE"/>
    <Button x:Name="Preparer" Content="1. Préparer mon PC"/>
    <Button x:Name="Reglages" Content="2. Activer Ne pas déranger" Background="#3B3D54"/>
    <Button x:Name="Bluetooth" Content="3. Couper le Bluetooth" Background="#3B3D54"/>
    <Button x:Name="Demarrer" Content="4. Démarrer le partiel" Background="#00A884"/>
    <TextBlock x:Name="Chrono" Text="--:--:--" FontSize="54" FontWeight="Bold" HorizontalAlignment="Center" Margin="0,14,0,0"/>
    <TextBlock x:Name="Info" HorizontalAlignment="Center" TextAlignment="Center"/>
  </StackPanel>
</Window>
'@
$w = [Windows.Markup.XamlReader]::Load((New-Object System.Xml.XmlNodeReader $xaml))
$ui = @{}
'Cours','Duree','Tiers','Total','Preparer','Reglages','Bluetooth','Demarrer','Chrono','Info' | ForEach-Object { $ui[$_] = $w.FindName($_) }
$script:fin = $null
$script:sonAvant = $null

function Get-Minutes {
  $m = 0
  if (-not [int]::TryParse($ui.Duree.Text, [ref]$m) -or $m -le 0 -or $m -gt 600) { return 0 }
  if ($ui.Tiers.IsChecked) { $m = [int][math]::Ceiling($m * 4 / 3) }
  return $m
}
function Update-Total {
  $m = Get-Minutes
  if ($m) { $ui.Total.Text = "Temps total : {0} h {1:00}" -f [math]::Floor($m / 60), ($m % 60) }
  else { $ui.Total.Text = "Durée invalide" }
}
$ui.Duree.Add_TextChanged({ Update-Total })
$ui.Tiers.Add_Click({ Update-Total })
Update-Total

# Applications gardées ouvertes
$garder = 'explorer','olk','OUTLOOK','DesktopEditors','editors','TextInputHost','ApplicationFrameHost','SystemSettings','ShellExperienceHost'
# Applications fermées même en arrière-plan
$fond = 'ms-teams','Teams','Discord','WhatsApp','Telegram','slack','Zoom','Skype','Messenger','Snapchat','Spotify',
        'steam','PhoneExperienceHost','ChatGPT','Claude','Copilot','chrome','msedge','firefox','zen','brave','opera'

$ui.Preparer.Add_Click({
  $r = [Windows.MessageBox]::Show("Enregistre ton travail avant de continuer.`n`nLes navigateurs, messageries et autres applications vont être fermés. Continuer ?", "Mode Partiel", 'YesNo', 'Warning')
  if ($r -ne 'Yes') { return }
  Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.Id -ne $PID -and $garder -notcontains $_.ProcessName } |
    ForEach-Object { try { [void]$_.CloseMainWindow() } catch {} }
  Start-Sleep -Seconds 3
  Get-Process -Name $fond -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

  $son = "Son coupé."
  try { if ($null -eq $script:sonAvant) { $script:sonAvant = [Pc]::IsMuted() }; [Pc]::Mute($true) }
  catch { $son = "SON NON COUPÉ : fais-le à la main." }
  [void][Pc]::SetThreadExecutionState([uint32]2147483651)  # pas de mise en veille

  $manque = @()
  try { Start-Process olk -ErrorAction Stop } catch { try { Start-Process outlook -ErrorAction Stop } catch { $manque += 'Outlook' } }
  $oo = "$env:ProgramFiles\ONLYOFFICE\DesktopEditors\DesktopEditors.exe"
  if (Test-Path $oo) { Start-Process $oo } else { $manque += 'ONLYOFFICE' }

  Start-Sleep -Seconds 2
  $reste = Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and $_.Id -ne $PID -and $garder -notcontains $_.ProcessName } |
    Select-Object -ExpandProperty ProcessName -Unique
  $msg = "$son Veille bloquée."
  if ($reste) { $msg += "`nEncore ouvert, à vérifier : " + ($reste -join ', ') }
  if ($manque) { $msg += "`nÀ ouvrir à la main : " + ($manque -join ', ') }
  $ui.Info.Text = "$msg`nBranche ton chargeur."
})
$ui.Reglages.Add_Click({ Start-Process 'ms-settings:notifications' })
$ui.Bluetooth.Add_Click({ Start-Process 'ms-settings:bluetooth' })

$timer = New-Object Windows.Threading.DispatcherTimer
$timer.Interval = [timespan]::FromMilliseconds(500)
$timer.Add_Tick({
  $s = [math]::Ceiling(($script:fin - (Get-Date)).TotalSeconds)
  if ($s -le 0) { $s = 0; $timer.Stop(); $ui.Info.Text = "Temps écoulé. Envoie ta copie." }
  $t = [timespan]::FromSeconds($s)
  $ui.Chrono.Text = "{0:00}:{1:00}:{2:00}" -f [math]::Floor($t.TotalHours), $t.Minutes, $t.Seconds
  $ui.Chrono.Foreground = if ($s -le 600) { '#FF6B6B' } elseif ($s -le 1800) { '#FDCB6E' } else { '#E8E9F3' }
})
$ui.Demarrer.Add_Click({
  $m = Get-Minutes
  if (-not $m) { return }
  if ($timer.IsEnabled) {
    $r = [Windows.MessageBox]::Show("Un chrono tourne déjà. Le relancer à zéro ?", "Mode Partiel", 'YesNo', 'Warning')
    if ($r -ne 'Yes') { return }
  }
  $script:fin = (Get-Date).AddMinutes($m)
  $ui.Info.Text = "{0} : fin à {1:HH:mm}" -f $ui.Cours.Text, $script:fin
  $timer.Start()
})
$w.Add_Closing({
  param($o, $e)
  if ($timer.IsEnabled) {
    $r = [Windows.MessageBox]::Show("Le chrono tourne. Quitter quand même ?", "Mode Partiel", 'YesNo', 'Warning')
    if ($r -ne 'Yes') { $e.Cancel = $true; return }
  }
  if ($null -ne $script:sonAvant) { try { [Pc]::Mute($script:sonAvant) } catch {} }
  [void][Pc]::SetThreadExecutionState([uint32]2147483648)
})
[void]$w.ShowDialog()
