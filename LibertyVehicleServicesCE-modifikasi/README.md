# Liberty Vehicle Services CE 0.96 (modifikasi)

Mod asli karya **ekzestean**, lisensi MIT (lihat [LICENCE.txt](LICENCE.txt) dan [CREDITS.txt](CREDITS.txt)).
Folder ini berisi versi yang sudah diubah. Ini bukan rilis resmi.

## Perubahan

- **Jual mobil.** Mobil terdaftar bisa dijual di titik registrasi. Harganya 50% dari nilai LVS dan berkurang
  sesuai kerusakan. Diatur lewat `SellVehicles`, `SellValueMultiplier`, dan `SellDamageAffectsPrice` di `.ini`.
- **Lepas mobil jauh.** Mobil terdaftar yang lebih dari 250 m dari pemain disimpan lalu dihapus sementara, dan
  muncul lagi saat pemain mendekat. Ini mengurangi Taxi Bug (lalu lintas berubah jadi taksi).
- Dikompilasi lebih dulu menjadi `.net.dll`.
- Di `.ini` ada harga `hakumai=85000`, karena Hakumai diganti model Skyline R34. Hapus baris itu kalau tidak perlu.

Semua perubahan kode ada di [perubahan-dari-0.96.patch](perubahan-dari-0.96.patch), ditandai `[Jual mobil]` dan
`[Lepas mobil jauh]`.

## Pasang

1. Pasang dulu LVS 0.96 asli dari Nexus Mods; file `plugins` dan `update`-nya tetap dibutuhkan.
2. Hapus `scripts\LibertyVehicleServicesCE.CS` dari folder game.
3. Salin isi folder `scripts` di sini ke folder `scripts` game.
