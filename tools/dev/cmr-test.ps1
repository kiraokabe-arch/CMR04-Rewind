# Development helpers for in-game tests of CMR04 Rewind (dot-source this file).
#   . .\tools\dev\cmr-test.ps1
#   $p = Launch; Start-Sleep 12; Focus; Press enter; ...; Shot 'name'; Peek 0x651c89 1
# The attract demo runs a split-screen race after pressing Enter twice at the title screen;
# poke the menu player count [0x651c88] before the second Enter to choose 1-3 players.
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class CmrW {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern uint SendInput(uint n, INPUT[] i, int cb);
  [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO p);
  [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(int a, bool b, int pid);
  [DllImport("kernel32.dll")] public static extern bool ReadProcessMemory(IntPtr h, IntPtr a, byte[] buf, int n, out int r);
  [DllImport("kernel32.dll")] public static extern bool WriteProcessMemory(IntPtr h, IntPtr a, byte[] buf, int n, out int w);
  [DllImport("kernel32.dll")] public static extern bool VirtualProtectEx(IntPtr h, IntPtr a, int n, uint p, out uint old);
  [StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
  [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx; public int dy; public uint data; public uint flags; public uint time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] public struct U { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
  [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public U u; }
  public static void Key(ushort scan, bool ext, bool up) {
    INPUT[] a = new INPUT[1]; a[0].type = 1; a[0].u.ki.wScan = scan;
    a[0].u.ki.dwFlags = 0x8u | (ext ? 1u : 0u) | (up ? 2u : 0u);
    SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
  }
  public static uint IdleMs() { LASTINPUTINFO l = new LASTINPUTINFO(); l.cbSize = 8; GetLastInputInfo(ref l); return (uint)Environment.TickCount - l.dwTime; }
}
"@
[CmrW]::SetProcessDPIAware() | Out-Null

function GameDir {
  $k = 'HKLM:\SOFTWARE\WOW6432Node\Codemasters\Colin McRae Rally 04'
  try { (Get-ItemProperty -Path $k -ErrorAction Stop).INSTALL_PATH } catch { $null }
}
$SC = @{ up=0x48; down=0x50; left=0x4B; right=0x4D; enter=0x1C; esc=0x01; space=0x39; a=0x1E; z=0x2C; x=0x2D; tab=0x0F; bksp=0x0E }
$EXT = @('up','down','left','right')

# Milliseconds since the last keyboard/mouse input (ours included): check before taking over the PC.
function IdleMs { [CmrW]::IdleMs() }

function Shot([string]$name, [switch]$Full) {
  $w = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width; $h = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Height
  $b = New-Object System.Drawing.Bitmap $w,$h
  $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size)
  $p = Join-Path $env:TEMP "$name.png"
  if ($Full) { $b.Save($p,[System.Drawing.Imaging.ImageFormat]::Png) }
  else { $s = New-Object System.Drawing.Bitmap $b,([int]($w/2)),([int]($h/2)); $s.Save($p,[System.Drawing.Imaging.ImageFormat]::Png); $s.Dispose() }
  $g.Dispose(); $b.Dispose(); $p
}
function Focus { $p = Get-Process cmr4 -ErrorAction SilentlyContinue | Select-Object -First 1; if ($p) { [CmrW]::SetForegroundWindow($p.MainWindowHandle) | Out-Null } }
function Press($k, [int]$ms = 120) {
  $s = $SC[$k]; $e = $EXT -contains $k
  [CmrW]::Key($s,$e,$false); Start-Sleep -Milliseconds $ms; [CmrW]::Key($s,$e,$true); Start-Sleep -Milliseconds 350
}
function Seq([string[]]$keys) { foreach ($k in $keys) { Press $k } }

# Starts the game through Explorer so it runs in the normal user context.
function Launch([string]$Dir = (GameDir)) {
  $lnk = Join-Path $env:TEMP 'CMR4-test.lnk'
  $ws = New-Object -ComObject WScript.Shell; $s = $ws.CreateShortcut($lnk); $s.TargetPath = "$Dir\cmr4.exe"; $s.WorkingDirectory = $Dir; $s.Save()
  Start-Process explorer.exe -ArgumentList "`"$lnk`""
  for ($i=0; $i -lt 60; $i++) { $x = Get-Process cmr4 -ErrorAction SilentlyContinue | Select-Object -First 1; if ($x) { return $x }; Start-Sleep -Milliseconds 500 }
  $null
}

function OpenCmr { $p = Get-Process cmr4 -ErrorAction Stop | Select-Object -First 1; [CmrW]::OpenProcess(0x1F0FFF,$false,$p.Id) }
function RB($h,[int64]$a,[int]$n) { $buf = New-Object byte[] $n; $r=0; [CmrW]::ReadProcessMemory($h,[IntPtr]$a,$buf,$n,[ref]$r) | Out-Null; $buf }
function RU($h,[int64]$a) { [BitConverter]::ToUInt32((RB $h $a 4),0) }
function RF($h,[int64]$a) { [BitConverter]::ToSingle((RB $h $a 4),0) }
function Hex([byte[]]$b) { ($b | ForEach-Object { $_.ToString('x2') }) -join '' }
function Peek([int64]$va, [int]$n) { $hp = OpenCmr; "{0:x}: {1}" -f $va,(Hex (RB $hp $va $n)) }
function Poke([int64]$va, [string]$hex) {
  $hp = OpenCmr; $bytes = [byte[]]::new($hex.Length/2)
  for ($i=0; $i -lt $bytes.Length; $i++) { $bytes[$i] = [Convert]::ToByte($hex.Substring(2*$i,2),16) }
  $before = Hex (RB $hp $va $bytes.Length); $o=0; $w=0
  [CmrW]::VirtualProtectEx($hp,[IntPtr]$va,$bytes.Length,0x40,[ref]$o) | Out-Null
  [CmrW]::WriteProcessMemory($hp,[IntPtr]$va,$bytes,$bytes.Length,[ref]$w) | Out-Null
  [CmrW]::VirtualProtectEx($hp,[IntPtr]$va,$bytes.Length,$o,[ref]$o) | Out-Null
  "{0:x}: {1} -> {2}" -f $va,$before,(Hex (RB $hp $va $bytes.Length))
}
# Live vertical FOV of the current camera, in degrees, for a given screen aspect.
function LiveFov([double]$Aspect) {
  $hp = OpenCmr; $cam = RU $hp 0xa93808; $h = RF $hp ($cam + 4)
  "horizontal {0:N1} deg, vertical {1:N1} deg" -f ($h*180/[Math]::PI), (2*[Math]::Atan([Math]::Tan($h/2)/$Aspect)*180/[Math]::PI)
}

# True if an Xbox controller is being used (its XInput packet number changes within $ms):
# IdleMs only sees keyboard and mouse, so check this too before taking over the game.
function PadActive([int]$ms = 2000) {
  if (-not ('XIdle' -as [type])) {
    Add-Type -TypeDefinition @"
using System; using System.Runtime.InteropServices;
public static class XIdle { [StructLayout(LayoutKind.Sequential)] public struct S { public uint p; public ushort b; public byte lt, rt; public short lx, ly, rx, ry; }
 [DllImport("xinput1_4.dll")] public static extern uint XInputGetState(uint i, out S s); }
"@
  }
  $before = @{}
  foreach ($i in 0..3) { $s = New-Object XIdle+S; if ([XIdle]::XInputGetState($i, [ref]$s) -eq 0) { $before[$i] = $s.p } }
  Start-Sleep -Milliseconds $ms
  foreach ($i in $before.Keys) { $s = New-Object XIdle+S; if ([XIdle]::XInputGetState($i, [ref]$s) -eq 0 -and $s.p -ne $before[$i]) { return $true } }
  $false
}
