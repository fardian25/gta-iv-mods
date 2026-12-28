# SuaraMesin

Alat untuk memberi suara mesin sendiri ke Infernus, Turismo, Comet, Banshee, dan Sultan RS tanpa mengubah suara
kebanyakan mobil lain (Super GT ikut berubah karena berbagi suara dengan Infernus).

**File suaranya tidak disertakan.** Unduh sendiri dari gtagaming.com:

| Mobil | Mod suara | Pembuat | Nomor file |
|---|---|---|---|
| Infernus | Lamborghini Engine Sound MOD V4.0 | rkmario | f17815 |
| Turismo | Ferrari 458 Italia engine sound | Lorenzol999 | f25068 |
| Comet | Porsche 911 Engine Sound MOD | rkmario | f16453 |
| Banshee | Dodge Viper V10 Engine Sound MOD V2 | rkmario | f16437 |
| Sultan RS | Mitsubishi EVO sound mod v1.1 | Submaniac93 | f13826 |

## Isi `alat`

- `rpf3.ps1`: melihat, mengambil, dan mengganti isi arsip audio RPF3. Kuncinya dibaca dari `GTAIV.exe` milik sendiri.
- `build.py`: membuat bank suara, `sounds.dat15`, dan `game.dat16` yang baru. Butuh Python dan numpy.
- `cars.py`, `snd.py`, `iv.py`, `banks.py`, `map.py`: pembaca format file yang dipakai `build.py`, dan alat periksa.

`build.py` dijalankan dari folder `alat` dan mencari file di folder sebelahnya: `dl` (unduhan per mobil), `asli`
(bank asli game: `FAST_1`, `FAST_2`, `SALOON_1`), dan `hasil` (keluaran). Lokasi game ditulis di awal `cars.py` dan `rpf3.ps1`.

Satu bank suara paling besar 794.624 byte. `streamed_vehicles.rpf`, `sounds.dat15`, dan `game.dat16` hasilnya
harus dipasang bersama di folder `update\pc\audio`.
