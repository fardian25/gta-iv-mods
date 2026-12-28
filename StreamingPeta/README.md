# StreamingPeta

Memperbaiki tekstur dan gedung yang tiba-tiba menghilang di GTA IV CE 1.2.0.59 dengan FusionFix 5.1.2,
terutama kalau memakai mod mobil berukuran besar.

- `plugins/StreamingPetaArena.asi` memperbesar arena streaming dari 160 MB ke 256 MB saat game mulai.
- `scripts/StreamingPeta.net.dll` menaikkan anggaran dunia bertahap dari 800 MB sampai paling banyak 1000 MB,
  dan menurunkannya lagi kalau memori game sempit.

**Keduanya harus dipasang bersama.** Tanpa `.asi`, script sengaja tidak menaikkan apa pun.

**Penyebab masalahnya:** file mobil singgah di arena saat dimuat. Mobil mod besar butuh satu blok kosong 32 MB.
Kalau blok terbesar tinggal 16 MB, game membuang seluruh kota untuk mencari tempat.

**Hasil tes:** pada rute 25 menit, blok kosong terbesar selalu 64 MB atau lebih dan kota tidak pernah terbuang.

Lepas kedua file ini kalau FusionFix diperbarui ke versi setelah 5.1.2, karena versi pengembangannya sudah
punya perbaikan serupa.
