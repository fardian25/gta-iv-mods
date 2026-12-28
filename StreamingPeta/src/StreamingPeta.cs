// StreamingPeta - menaikkan anggaran streaming dunia GTA IV CE 1.2.0.59 selama memori proses masih longgar.
//
// Masalah : peta, tekstur, ped dan mobil berbagi satu anggaran dari tabel bawaan game tahun 2008 (800 MB pada Texture
//           Quality High). VehicleBudget 200 MB dibayar dari anggaran yang sama, jadi anggaran selalu habis dan game
//           membuang jalan/gedung/tekstur yang masih terlihat.
// Cara    : anggaran = (tabel[indeks] + render target) * 0.9. Skrip ini hanya mengubah SATU angka di tabel itu (data,
//           bukan kode), naik bertahap selama ruang alamat 32-bit longgar, turun lagi kalau sempit, dan tidak pernah di
//           bawah angka asli game. VehicleBudget, FusionFix dan file game tidak disentuh.
// Aman    : semua alamat dicari dari pola kode. Kalau satu saja tidak cocok (game/FusionFix di-update), skrip diam saja.
using System;
using System.IO;
using System.Threading;
using System.Globalization;
using System.Runtime.InteropServices;
using GTA;

public unsafe class StreamingPeta : Script
{
    [StructLayout(LayoutKind.Sequential)] struct MBI { public uint Base, AllocBase, AllocProtect, Size, State, Protect, Type; }
    [DllImport("kernel32.dll")] static extern uint VirtualQuery(uint addr, out MBI info, uint len);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);

    const int MB = 1048576;
    // MB, batas untuk Direct3D 9 (sama dengan yang dipakai FusionFix versi pengembangan)
    const int KritisRuang = 500, KritisBlok = 96, SempitRuang = 800, SempitBlok = 160, NaikRuang = 1050, NaikBlok = 288;
    // Arena = blok memori tetap untuk geometri (asli 160 MB, 256 MB dengan StreamingPetaArena.asi). Isinya blok pangkat
    // dua. Kalau terpecah sampai tidak ada blok yang cukup besar, game membuang seluruh kota untuk mencari satu blok.
    const int ArenaMinMB = 200;         // tanpa arena besar, anggaran tidak dinaikkan sama sekali
    const int OrdeNaik = 12, OrdeMin = 11; // blok kosong terbesar: 16 KB << orde (12 = 64 MB, 11 = 32 MB)
    const int PoolMin = 4000;           // sisa entity link; kalau habis game bisa membeku

    int maksMB = 1000, langkahMB = 40; bool aktif = true, catat = false;
    string dir, logF; Thread th;
    byte* teks; int nTeks;
    int* info; int* pKualitas; byte* pFlag; int* pTipe; int* tabel; uint* pool; byte* arena;
    int idxLama = -1, asli = 0;

    // Saat skrip-skrip lain mulai, skrip ini belum menyentuh apa pun; semua kerja ada di thread sendiri, 20 detik kemudian
    public StreamingPeta()
    {
        th = new Thread(Mulai); th.IsBackground = true; th.Priority = ThreadPriority.BelowNormal; th.Start();
    }

    void Mulai()
    {
        Thread.Sleep(20000);
        try
        {
            dir = Path.Combine(Path.GetDirectoryName(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName), "scripts");
            logF = Path.Combine(dir, "StreamingPeta.log");
            BacaIni();
            if (!aktif) return;
            if (!CariAlamat()) { Tulis("Pola kode tidak cocok dengan versi game ini; skrip tidak melakukan apa-apa.", true); return; }
            Jalan();
        }
        catch (ThreadAbortException) { }
        catch (Exception ex) { try { Tulis("Gagal mulai: " + ex.Message, true); } catch { } }
    }

    void BacaIni()
    {
        string f = Path.Combine(dir, "StreamingPeta.ini"); if (!File.Exists(f)) return;
        foreach (string raw in File.ReadAllLines(f))
        {
            string l = raw; int c = l.IndexOf(';'); if (c >= 0) l = l.Substring(0, c);
            int e = l.IndexOf('='); if (e < 0) continue;
            string k = l.Substring(0, e).Trim().ToLowerInvariant(), v = l.Substring(e + 1).Trim().ToLowerInvariant(); int n;
            if (k == "aktif") aktif = v != "false" && v != "0";
            else if (k == "log") catat = v == "true" || v == "1";
            else if (k == "anggaranmaksmb" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) maksMB = Math.Max(0, Math.Min(2000, n));
        }
    }

    void Tulis(string s, bool paksa) { if (catat || paksa) File.AppendAllText(logF, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + s + "\r\n"); }

    // ---- pencarian alamat ----
    int Cari(string pola, int mulai)
    {
        string[] t = pola.Split(' '); int n = t.Length; int[] p = new int[n];
        for (int i = 0; i < n; i++) p[i] = t[i] == "?" ? -1 : Convert.ToInt32(t[i], 16);
        byte b0 = (byte)p[0], b1 = (byte)Math.Max(p[1], 0); bool w1 = p[1] < 0;
        for (int i = mulai; i < nTeks - n; i++)
        {
            if (teks[i] != b0 || (!w1 && teks[i + 1] != b1)) continue;
            int j = 2; while (j < n && (p[j] < 0 || teks[i + j] == p[j])) j++;
            if (j == n) return i;
        }
        return -1;
    }
    int Satu(string pola) { int a = Cari(pola, 0); if (a < 0 || Cari(pola, a + 1) >= 0) return -1; return a; }
    uint U(int off) { return *(uint*)(teks + off); }

    bool CariAlamat()
    {
        byte* m = (byte*)GetModuleHandleW(null).ToPointer(); byte* pe = m + *(int*)(m + 0x3C);
        byte* sek = pe + 24 + *(ushort*)(pe + 20); // .text = seksi pertama
        uint citra = *(uint*)(pe + 24 + 56);
        teks = m + *(uint*)(sek + 12); nTeks = *(int*)(sek + 8);

        // indeks = kualitas + 12 * (tipe + 2 * flag); anggaran = render target + tabel[indeks]
        int a = Satu("0F B6 35 ? ? ? ? 8B 0D ? ? ? ? 8D 0C 71 8D 0C 49 8D 0C 8F 03 04 CD ? ? ? ? 13 14 CD ? ? ? ? 8B 4C 24 74");
        if (a < 0 || teks[a - 21] != 0x8B || teks[a - 20] != 0x3D) return false;
        pKualitas = (int*)U(a - 19); pFlag = (byte*)U(a + 3); pTipe = (int*)U(a + 9); tabel = (int*)U(a + 25);
        int b = Satu("B9 ? ? ? ? A3 ? ? ? ? C6 05 ? ? ? ? ? C6 05"); if (b < 0) return false;
        info = (int*)U(b + 1);
        int c = Satu("56 57 68 ? ? ? ? 8B F9 E8 ? ? ? ? 83 C4 04 8B CF E8 ? ? ? ? 8B F0 85 F6 75 ? B9"); if (c < 0) return false;
        for (int i = Cari("53 56 B9 ? ? ? ? E8", 0); i >= 0 && pool == null; i = Cari("53 56 B9 ? ? ? ? E8", i + 1))
            if (i + 12 + *(int*)(teks + i + 8) == c) pool = (uint*)U(i + 3);
        if (pool == null) return false;
        int d = Satu("C7 05 ? ? ? ? 00 00 00 00 85 DB 75 14 53 53 68"); if (d < 0) return false;
        arena = (byte*)U(d + 2);
        foreach (uint p in new uint[] { (uint)pKualitas, (uint)pFlag, (uint)pTipe, (uint)tabel, (uint)info, (uint)pool, (uint)arena })
            if (p < (uint)m || p >= (uint)m + citra) return false;
        return true;
    }

    // ---- pengukuran ----
    void Ruang(out int ruang, out int blok)
    {
        ulong r = 0; uint besar = 0, a = 0x10000; MBI m;
        while (VirtualQuery(a, out m, (uint)sizeof(MBI)) != 0)
        {
            if (m.State != 0x1000) r += m.Size;
            if (m.State == 0x10000 && m.Size > besar) besar = m.Size;
            uint next = m.Base + m.Size; if (next <= a) break; a = next;
        }
        ruang = (int)(r >> 20); blok = (int)(besar >> 20);
    }
    int PoolSisa()
    {
        uint arr = pool[0x50 / 4], x = pool[0x38 / 4]; int n = 0;
        if (arr == 0) return -1;
        while (x >= arr && x < arr + 20000u * 20u && n < 20000) { n++; x = *(uint*)(x + 16); }
        return n;
    }

    int OrdeTerbesar()
    {
        ushort* kosong = (ushort*)(arena + 0x6C);
        for (int o = 15; o >= 0; o--) if (kosong[o] != 0) return o;
        return -1;
    }

    // ---- pengendali ----
    int* Entri(int idx) { return tabel + idx * 2; }     // int64; 32 bit atasnya selalu 0
    void Setel(int idx, int nilai) { Thread.VolatileWrite(ref *Entri(idx), nilai); }

    bool PilihEntri()
    {
        int idx = *pKualitas + 12 * (*pTipe + 2 * *pFlag);
        if (idx < 0 || idx > 38) return false;
        if (idx == idxLama) return true;
        if (idxLama >= 0) Setel(idxLama, asli);
        idxLama = -1;
        // Angka asli disimpan di variabel proses, supaya tetap benar kalau ScriptHookDotNet memuat ulang skrip
        string kunci = "STREAMINGPETA_ASLI_" + idx, s = Environment.GetEnvironmentVariable(kunci); int v;
        if (s == null || !int.TryParse(s, out v)) v = *Entri(idx);
        if (Entri(idx)[1] != 0 || v < 200 * MB || v > 1000 * MB) return false;
        Environment.SetEnvironmentVariable(kunci, v.ToString());
        idxLama = idx; asli = v;
        Tulis("Entri tabel " + idx + ", asli " + (v / MB) + " MB, maksimum " + maksMB + " MB", false);
        return true;
    }

    void Jalan()
    {
        try
        {
            int putaran = 0, terakhir = 0;
            while (true)
            {
                Thread.Sleep(1000);
                if (!PilihEntri()) continue;
                int kini = *Entri(idxLama), baru = kini, maks = Math.Max(asli, maksMB * MB);
                int ruang, blok; Ruang(out ruang, out blok); int sisaPool = PoolSisa(), orde = OrdeTerbesar();
                int virtMaks = info[0x20 / 4], virtPakai = info[0x24 / 4], sisa = info[0x2C / 4], pakai = info[0x30 / 4];

                if (ruang < KritisRuang || blok < KritisBlok) baru = (int)(kini * 0.85);
                else if (ruang < SempitRuang || blok < SempitBlok || (sisaPool >= 0 && sisaPool < PoolMin / 2) || orde < OrdeMin) baru = (int)(kini * 0.95);
                else if (sisa < 48 * MB && pakai > 0 && ruang > NaikRuang && blok > NaikBlok && virtMaks >= ArenaMinMB * MB && orde >= OrdeNaik && sisaPool > PoolMin) baru = kini + langkahMB * MB;
                baru = Math.Max(asli, Math.Min(maks, baru));
                if (baru != kini) Setel(idxLama, baru);
                if (catat && (baru / (100 * MB) != terakhir || putaran % 15 == 0))
                {
                    terakhir = baru / (100 * MB);
                    Tulis(string.Format("anggaran={0} terpakai={1} sisa={2} arena={3}/{7} orde={8} ruang={4} blok={5} pool={6}", baru / MB, pakai / MB, sisa / MB, virtPakai / MB, ruang, blok, sisaPool, virtMaks / MB, orde), false);
                }
                putaran++;
            }
        }
        catch (ThreadAbortException) { }
        catch (Exception ex) { try { Tulis("Berhenti: " + ex.Message, true); } catch { } }
        finally { if (idxLama >= 0) Setel(idxLama, asli); }
    }
}
