# gta-iv-mods

Kumpulan mod GTA IV buatan sendiri untuk **Grand Theft Auto IV: Complete Edition 1.2.0.59**.
Tampilan dan panduan mod berbahasa Indonesia.

## Isi

| Folder | Fungsi | Tombol |
|---|---|---|
| [CarController](CarController) | Menu mobil: pintu, kap, bagasi, jendela, sein, handling Biasa/Grip/Drift, simpan senjata di bagasi | F5 |
| [DerekMobil](DerekMobil) | Truk Flatbed jadi truk derek | F10 |
| [KendaraanPribadi](KendaraanPribadi) | Satu kendaraan didaftarkan supaya tidak hilang, dengan penanda di peta | F9 |
| [StreamingPeta](StreamingPeta) | Perbaikan tekstur dan gedung yang menghilang | – |
| [LibertyVehicleServicesCE-modifikasi](LibertyVehicleServicesCE-modifikasi) | Mod LVS karya ekzestean, ditambah fitur jual mobil dan perbaikan Taxi Bug | E |
| [Handling](Handling) | Daftar perubahan handling 70 mobil: lebih stabil, tidak mudah terguling | – |
| [SuaraMesin](SuaraMesin) | Alat untuk memasang suara mesin per mobil (tanpa file suaranya) | – |
| [Arsip/KameraMobil](Arsip/KameraMobil) | Kamera mobil lebih tinggi. **Tidak dipakai lagi** karena kamera bergetar | F10 |

## Kebutuhan

- GTA IV Complete Edition 1.2.0.59
- ASI loader, ScriptHook, dan ScriptHookDotNet 1.7.1.8
- FusionFix 5.1.2 (versi yang dipakai saat mod ini dibuat)

## Cara pasang

1. Tutup game.
2. Buka folder mod yang diinginkan, lalu salin folder `scripts` (dan `plugins` kalau ada) ke folder `GTAIV`.
3. Baca file `cara pakai.txt` di dalamnya.

Jangan menaruh file `.cs` dari folder `src` ke folder `scripts` game. Script akan berjalan dua kali, dan
kompilasi saat game mulai pernah membuat game crash.

## Kompilasi ulang

Dari PowerShell di folder `src` mod yang bersangkutan, dengan game tertutup:

```powershell
$g = "C:\Program Files (x86)\Steam\steamapps\common\Grand Theft Auto IV\GTAIV"
$csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
Copy-Item "$g\ScriptHookDotNet.asi" "$env:TEMP\ScriptHookDotNet.dll"
$ref = "/r:$env:TEMP\ScriptHookDotNet.dll", "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll", "/r:System.Core.dll"
```

| Mod | Perintah |
|---|---|
| CarController | `& $csc /target:library /platform:x86 /optimize+ /out:CarController.net.dll $ref CarController.cs CarControllerUI.cs CarControllerSenjata.cs` |
| DerekMobil | `& $csc /target:library /optimize+ /out:DerekMobil.net.dll $ref DerekMobil.cs` |
| KendaraanPribadi | `& $csc /target:library /optimize+ /out:KendaraanPribadi.net.dll $ref KendaraanPribadi.cs` |
| StreamingPeta | `& $csc /target:library /platform:x86 /unsafe /optimize+ /out:StreamingPeta.net.dll $ref StreamingPeta.cs` |
| StreamingPeta (.asi) | `python buat_asi.py StreamingPetaArena.asi` |
| LVS | `& $csc /target:library /optimize /out:LibertyVehicleServicesCE.net.dll $ref LibertyVehicleServicesCE.CS` |

## Yang tidak disertakan

Model mobil, file suara, timecycle, FusionFix, ScriptHook, dan file asli game tidak ada di repo ini karena
milik pembuatnya masing-masing. Unduh dari sumber aslinya.

Proyek penggemar, tidak berafiliasi dengan Rockstar Games atau Take-Two Interactive.
