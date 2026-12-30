# Exports 256px icons for every desktop shortcut plus an index file, so the
# prototype can show the real apps. Reads only; run with Windows PowerShell 5.1.
param([string]$OutDir = (Join-Path $PSScriptRoot '..\assets\icons'))
$OutDir = [IO.Path]::GetFullPath($OutDir)
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class ShellIcon {
  [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
  [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm); }
  [DllImport("shell32.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
  static extern void SHCreateItemFromParsingName(string path, IntPtr bc, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory f);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
  public static void Save(string path, string png, int px) {
    IShellItemImageFactory f; SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out f);
    IntPtr h; int hr = f.GetImage(new SIZE { cx = px, cy = px }, 0x4, out h);
    if (hr != 0) Marshal.ThrowExceptionForHR(hr);
    try {
      using (Bitmap raw = Image.FromHbitmap(h)) {
        BitmapData d = raw.LockBits(new Rectangle(0,0,raw.Width,raw.Height), ImageLockMode.ReadOnly, raw.PixelFormat);
        using (Bitmap a = new Bitmap(d.Width, d.Height, d.Stride, PixelFormat.Format32bppPArgb, d.Scan0)) a.Save(png, ImageFormat.Png);
        raw.UnlockBits(d);
      }
    } finally { DeleteObject(h); }
  }
}
'@
$sh = New-Object -ComObject WScript.Shell
$seen = @{}; $list = @(); $n = 0
$dirs = [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('CommonDesktopDirectory')
Get-ChildItem $dirs -Filter *.lnk | Sort-Object Name | ForEach-Object {
  $t = $sh.CreateShortcut($_.FullName).TargetPath
  $key = if ($t) { $t.ToLower() } else { $_.BaseName }
  if ($seen[$key]) { return }
  try {
    $file = 'app{0:d2}.png' -f $n
    [ShellIcon]::Save($_.FullName, (Join-Path $OutDir $file), 256)
    $seen[$key] = 1; $n++
    $list += [pscustomobject]@{ name = ($_.BaseName -replace '\.exe.*$','' -replace '\s*-\s*\S*$',''); icon = $file }
  } catch { Write-Output ("skip: " + $_.Exception.Message) }
}
[IO.File]::WriteAllText((Join-Path $OutDir 'index.json'), (ConvertTo-Json $list), (New-Object Text.UTF8Encoding($false)))
"exported $n"
