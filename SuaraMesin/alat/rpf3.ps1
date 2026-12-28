param([string]$Action = 'list', [string]$Rpf, [string]$Out, [string]$Replace, [string]$With)
# Reads GTA IV RPF3 (audio) archives: finds the AES key in GTAIV.exe by its SHA1, decrypts the TOC,
# lists entries, and can write a copy with one file replaced (appended at the end, TOC re-encrypted).
$ErrorActionPreference = 'Stop'
$g = "C:\Program Files (x86)\Steam\steamapps\common\Grand Theft Auto IV\GTAIV"
$keyCache = Join-Path $PSScriptRoot 'gtaiv_aes.key'
Add-Type -TypeDefinition @"
using System; using System.IO; using System.Security.Cryptography;
public static class Rpf3 {
  public static byte[] FindKey(string exe, string sha1hex) {
    byte[] d = File.ReadAllBytes(exe); var sha = SHA1.Create();
    byte[] want = new byte[20]; for (int i = 0; i < 20; i++) want[i] = Convert.ToByte(sha1hex.Substring(i*2,2),16);
    for (int p = 0; p + 32 <= d.Length; p += 4) {
      byte[] h = sha.ComputeHash(d, p, 32); bool ok = true;
      for (int i = 0; i < 20; i++) if (h[i] != want[i]) { ok = false; break; }
      if (ok) { byte[] k = new byte[32]; Array.Copy(d, p, k, 0, 32); return k; }
    }
    return null;
  }
  static ICryptoTransform T(byte[] key, bool enc) {
    var a = Aes.Create(); a.Mode = CipherMode.ECB; a.Padding = PaddingMode.None; a.KeySize = 256; a.Key = key;
    return enc ? a.CreateEncryptor() : a.CreateDecryptor();
  }
  public static byte[] Crypt(byte[] data, byte[] key, bool enc) {
    byte[] b = (byte[])data.Clone(); int n = b.Length - (b.Length % 16); var t = T(key, enc);
    for (int r = 0; r < 16; r++) t.TransformBlock(b, 0, n, b, 0);
    return b;
  }
  public static uint Joaat(string s) {
    uint h = 0; foreach (char c in s.ToLowerInvariant()) { h += (byte)c; h += h << 10; h ^= h >> 6; }
    h += h << 3; h ^= h >> 11; h += h << 15; return h;
  }
}
"@
if (Test-Path $keyCache) { $key = [IO.File]::ReadAllBytes($keyCache) } else {
  $key = [Rpf3]::FindKey("$g\GTAIV.exe", 'DEA375EF1E6EF2223A1221C2C575C47BF17EFA5E')
  if (-not $key) { throw 'AES key not found in GTAIV.exe' }
  [IO.File]::WriteAllBytes($keyCache, $key)
}
$fs = [IO.File]::OpenRead($Rpf); $hdr = New-Object byte[] 20; [void]$fs.Read($hdr, 0, 20)
$tocSize = [BitConverter]::ToInt32($hdr, 4); $count = [BitConverter]::ToInt32($hdr, 8); $encFlag = [BitConverter]::ToUInt32($hdr, 16)
$tocEnc = New-Object byte[] $tocSize; $fs.Position = 0x800; [void]$fs.Read($tocEnc, 0, $tocSize); $fs.Close()
$toc = if ($encFlag -ne 0) { [Rpf3]::Crypt($tocEnc, $key, $false) } else { $tocEnc }
$entries = for ($i = 0; $i -lt $count; $i++) {
  $o = $i * 16
  $w0 = [BitConverter]::ToUInt32($toc, $o); $w1 = [BitConverter]::ToUInt32($toc, $o + 4)
  $w2 = [BitConverter]::ToUInt32($toc, $o + 8); $w3 = [BitConverter]::ToUInt32($toc, $o + 12)
  $isDir = ($w2 -band 0x80000000) -ne 0
  [pscustomobject]@{ Index = $i; Hash = ('{0:X8}' -f $w0); IsDir = $isDir; Size = $w1; Offset = $w2; W3 = ('{0:X8}' -f $w3); Raw2 = $w2; Raw3 = $w3 }
}
if ($Action -eq 'list') { "tocSize=$tocSize count=$count enc=$('{0:X8}' -f $encFlag)"; $entries | Format-Table -AutoSize | Out-String -Width 200; return }
if ($Action -eq 'hash') { foreach ($n in $Replace -split ',') { '{0} = {1:X8}' -f $n, [Rpf3]::Joaat($n) }; return }
if ($Action -eq 'extract') {
  $e = $entries | Where-Object { $_.Hash -eq $Replace }; if (-not $e) { throw "no entry $Replace" }
  $fs = [IO.File]::OpenRead($Rpf); $buf = New-Object byte[] $e.Size; $fs.Position = $e.Offset; [void]$fs.Read($buf, 0, $e.Size); $fs.Close()
  [IO.File]::WriteAllBytes($Out, $buf); "extracted $($e.Size) bytes to $Out"; return
}
if ($Action -eq 'replace') {
  $e = $entries | Where-Object { $_.Hash -eq $Replace }; if (-not $e) { throw "no entry $Replace" }
  Copy-Item $Rpf $Out -Force
  $new = [IO.File]::ReadAllBytes($With)
  $fs = [IO.File]::Open($Out, 'Open', 'ReadWrite')
  $pos = [long][Math]::Ceiling($fs.Length / 2048.0) * 2048
  $fs.Position = $pos; $fs.Write($new, 0, $new.Length)
  $pad = ([long][Math]::Ceiling($fs.Length / 2048.0) * 2048) - $fs.Length; if ($pad -gt 0) { $fs.Write((New-Object byte[] $pad), 0, $pad) }
  $o = $e.Index * 16
  [Array]::Copy([BitConverter]::GetBytes([uint32]$new.Length), 0, $toc, $o + 4, 4)
  [Array]::Copy([BitConverter]::GetBytes([uint32]$pos), 0, $toc, $o + 8, 4)
  # word 3 holds the in-archive size in its low bits plus flags in the high bits; keep the flags
  $flags = $e.Raw3 -band 0xC0000000; [Array]::Copy([BitConverter]::GetBytes([uint32]($flags -bor [uint32]$new.Length)), 0, $toc, $o + 12, 4)
  $outToc = if ($encFlag -ne 0) { [Rpf3]::Crypt($toc, $key, $true) } else { $toc }
  $fs.Position = 0x800; $fs.Write($outToc, 0, $outToc.Length); $fs.Close()
  "replaced entry $Replace (old $($e.Size) at $($e.Offset)) with $($new.Length) bytes at $pos in $Out"; return
}
