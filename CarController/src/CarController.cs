// CarController.cs - script ScriptHookDotNet untuk GTA IV Complete Edition (1.2.0.59)
//
// Menu (F5) untuk mengendalikan mobil:
//  - kap mesin, bagasi, empat pintu: buka/tutup
//  - empat jendela: turun/naik (kaca benar-benar bergeser, bukan dipecahkan)
//  - sein kiri, sein kanan, hazard
//  - mode handling: Biasa, Grip, Drift (hanya mobil yang dipakai, mobil lain tidak berubah)
//  - menyimpan senjata di bagasi (lihat CarControllerSenjata.cs)
//  - hanya untuk mobil: motor, kapal, dan helikopter tidak ditampilkan
//  - tombol untuk setiap aksi bisa diganti dari menu; pengaturan disimpan di CarController.ini
//
// Dipasang sudah dikompilasi (scripts\CarController.net.dll) supaya game tidak perlu
// mengompilasi file .cs saat mulai; file ini dan CarControllerUI.cs hanya sumbernya.
//
// Catatan teknis (semua diukur di game versi 1.2.0.59, 18-12-2026):
//  - CVehicle: +0xDC4 fragInst, +0xDC8 penunjuk handling (0x110 byte), +0xF1B bit7 = sein kiri,
//    +0xF1C bit0 = sein kanan, +0xF80/+0xF84 roda (0x170 byte, +0x14 = penunjuk handling),
//    +0xF88/+0xF8C pintu (0x34 byte, int pertama = id bagian), +0x1304 jenis kendaraan.
//  - Kerangka: [[fragInst+0x64]+0x160]; +4 data tulang, +0xC matriks lokal (0x50 byte), +0x10 jumlah.
//    Jendela adalah tulang window_lf/rf/lr/rr; menurunkan kaca = mengecilkan tingginya di matriks lokal.
//  - Game menghapus bit sein setiap frame lewat satu fungsi kecil. Fungsi itu ditulis ulang di
//    tempatnya supaya melewati SATU mobil (alamatnya di sebuah variabel; 0 = sama seperti asli).
//  - Tabel tombol game (scancode -> aksi) dipakai untuk melepas panah/Enter/Esc dari HP dan menu
//    jeda hanya selama menu ini terbuka.
// Semua pembacaan memori lewat ReadProcessMemory, jadi alamat yang salah tidak membuat game crash.
// Kalau susunan data tidak cocok (versi game lain), fitur terkait dimatikan, bukan dipaksakan.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using GTA;
using Keys = System.Windows.Forms.Keys;

namespace CarControllerMod
{
    // ==================================================================== memori

    static class Mem
    {
        [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr a, byte[] b, IntPtr n, out IntPtr r);
        [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr h, IntPtr a, byte[] b, IntPtr n, out IntPtr r);
        [DllImport("kernel32.dll")] static extern bool VirtualProtect(IntPtr a, IntPtr n, uint p, out uint old);
        [DllImport("kernel32.dll")] static extern bool FlushInstructionCache(IntPtr h, IntPtr a, IntPtr n);
        [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string n);
        [DllImport("ScriptHook.dll", EntryPoint = "?GetNativeAddress@Game@@SAPAXPBD@Z", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        public static extern IntPtr GetNativeAddress(string name);
        static readonly IntPtr Self = new IntPtr(-1);

        public static byte[] Read(int a, int n)
        {
            if (a == 0) return null;
            byte[] b = new byte[n]; IntPtr r;
            return ReadProcessMemory(Self, new IntPtr(a), b, new IntPtr(n), out r) && r.ToInt32() == n ? b : null;
        }
        public static int I32(int a) { byte[] b = Read(a, 4); return b == null ? 0 : BitConverter.ToInt32(b, 0); }
        public static float F32(int a) { byte[] b = Read(a, 4); return b == null ? 0f : BitConverter.ToSingle(b, 0); }
        public static bool Write(int a, byte[] b) { IntPtr r; return a != 0 && WriteProcessMemory(Self, new IntPtr(a), b, new IntPtr(b.Length), out r); }
        public static bool Write(int a, int v) { return Write(a, BitConverter.GetBytes(v)); }
        public static bool Write(int a, float v) { return Write(a, BitConverter.GetBytes(v)); }

        public static bool WriteCode(int a, byte[] code)
        {
            uint old; IntPtr p = new IntPtr(a), n = new IntPtr(code.Length);
            if (!VirtualProtect(p, n, 0x40, out old)) return false;
            Marshal.Copy(code, 0, p, code.Length);
            VirtualProtect(p, n, old, out old);
            FlushInstructionCache(Self, p, n);
            return true;
        }

        // cari pola byte di bagian kode GTAIV.exe; mask: '?' = byte apa saja
        public static int FindCode(byte[] pat, string mask)
        {
            int bas = GetModuleHandle(null).ToInt32();
            int pe = bas + I32(bas + 0x3C);
            int size = I32(pe + 0x1C), start = bas + I32(pe + 0x2C);      // SizeOfCode, BaseOfCode
            if (size <= 0 || size > 0x2000000) return 0;
            const int Chunk = 0x100000;
            for (int o = 0; o < size; o += Chunk)
            {
                byte[] t = Read(start + o, Math.Min(Chunk + pat.Length, size - o));
                if (t == null) continue;
                int end = t.Length - pat.Length;
                for (int i = Array.IndexOf(t, pat[0]); i >= 0 && i <= end; i = Array.IndexOf(t, pat[0], i + 1))
                {
                    int j = 1;
                    while (j < pat.Length && (mask[j] == '?' || t[i + j] == pat[j])) j++;
                    if (j == pat.Length) return start + o + i;
                }
            }
            return 0;
        }
    }

    // ==================================================================== sein: lewati penghapusan bit untuk satu mobil

    static class SignalPatch
    {
        static IntPtr cell = IntPtr.Zero;
        public static bool Ready { get { return cell != IntPtr.Zero; } }

        public static string Install()
        {
            byte[] ori = { 0x8B, 0x44, 0x24, 0x04, 0x80, 0xA0, 0x1C, 0x0F, 0, 0, 0xFE, 0x80, 0xA0, 0x1B, 0x0F, 0, 0, 0x7F, 0xC3, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC };
            byte[] neu = { 0x8B, 0x44, 0x24, 0x04, 0x3B, 0x05, 0, 0, 0, 0, 0x74, 0x0E, 0x80, 0xA0, 0x1C, 0x0F, 0, 0, 0xFE, 0x80, 0xA0, 0x1B, 0x0F, 0, 0, 0x7F, 0xC3 };
            int a = Mem.FindCode(ori, new string('x', ori.Length));
            if (a == 0)
            {
                a = Mem.FindCode(neu, "xxxxxx????xxxxxxxxxxxxxxxxx");         // sudah ditulis (script dimuat ulang)
                if (a == 0) return "fungsi sein tidak ditemukan";
                cell = new IntPtr(Mem.I32(a + 6));
                Set(0);
                return null;
            }
            IntPtr c = Marshal.AllocHGlobal(4);                                  // sengaja tidak pernah dibebaskan
            Marshal.WriteInt32(c, 0);
            BitConverter.GetBytes(c.ToInt32()).CopyTo(neu, 6);
            if (!Mem.WriteCode(a, neu)) return "fungsi sein tidak bisa ditulis";
            cell = c;
            return null;
        }

        public static void Set(int vehicle) { if (cell != IntPtr.Zero) Marshal.WriteInt32(cell, vehicle); }
    }

    // ==================================================================== tabel tombol game

    static class GameKeys
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr PadFn(int i);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        static readonly int[] Mappers = { 0x0, 0x7B8, 0xF70, 0x1728, 0x1EE0, 0x32AC };
        const int Unused = unchecked((int)0xFF000000);
        static int pad;
        static readonly List<int[]> saved = new List<int[]>();                   // alamat, nilai asli
        public static bool Ready { get { return pad != 0; } }

        public static string Init()
        {
            int f = Mem.GetNativeAddress("IS_CONTROL_JUST_PRESSED").ToInt32();
            byte[] b = Mem.Read(f, 18);
            if (b == null || b[13] != 0xE8) return "fungsi kontrol tidak dikenal";
            int inner = f + 18 + BitConverter.ToInt32(b, 14);
            b = Mem.Read(inner, 32);
            if (b == null || b[4] != 0xE8 || b[21] != 0x8A || BitConverter.ToInt32(b, 23) != 0x269C) return "susunan kontrol tidak dikenal";
            int getPad = inner + 9 + BitConverter.ToInt32(b, 5);
            int p = ((PadFn)Marshal.GetDelegateForFunctionPointer(new IntPtr(getPad), typeof(PadFn)))(0).ToInt32();
            for (int i = 0; i < Mappers.Length; i++)
            {
                int n = Mem.I32(p + Mappers[i]);
                int v = Mem.I32(p + Mappers[i] + 0x528) - (p + 0x2698);
                if (n < 1 || n > 164 || v < 0 || v > 0xBB * 16 || v % 16 != 0) return "tabel tombol tidak dikenal";
            }
            pad = p;
            return null;
        }

        static bool Extended(Keys k)
        {
            return k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || k == Keys.Insert || k == Keys.Delete || k == Keys.Home
                || k == Keys.End || k == Keys.PageUp || k == Keys.PageDown || k == Keys.Divide || k == Keys.RControlKey || k == Keys.RMenu;
        }

        public static int Scan(Keys k) { int s = (int)MapVirtualKey((uint)k, 0) & 0x7F; return Extended(k) ? s | 0x80 : s; }

        // nilai asli, juga saat tombolnya sedang dilepas oleh Block
        static int Original(int a)
        {
            foreach (int[] x in saved) if (x[0] == a) return x[1];
            return Mem.I32(a);
        }

        // tombol ini dipakai game saat jalan kaki atau menyetir?
        public static bool UsedByGame(Keys k)
        {
            if (pad == 0) return false;
            int s = Scan(k);
            if (s == 0) return false;
            foreach (int m in new int[] { 0x0, 0xF70 })
            {
                int n = Mem.I32(pad + m);
                for (int i = 0; i < n && i < 164; i++)
                {
                    if (Mem.I32(pad + m + 8 + 4 * i) != 0 || (Original(pad + m + 0x298 + 4 * i) & 0xFFFF) != s) continue;
                    int c = (Mem.I32(pad + m + 0x528 + 4 * i) - (pad + 0x2698)) / 16;
                    if (c == 57 || c == 58 || c == 141 || c == 142) continue;       // hanya helikopter
                    return true;
                }
            }
            return false;
        }

        // all = semua tombol keyboard (saat merekam tombol baru); selain itu hanya navigasi menu.
        public static void Block(bool all)
        {
            Restore();
            if (pad == 0) return;
            foreach (int m in Mappers)
            {
                int n = Mem.I32(pad + m);
                for (int i = 0; i < n && i < 164; i++)
                {
                    if (Mem.I32(pad + m + 8 + 4 * i) != 0) continue;
                    int a = pad + m + 0x298 + 4 * i, v = Mem.I32(a), s = v & 0xFFFF;
                    if (s == 0) continue;
                    bool nav = s == 0xC8 || s == 0xD0 || s == 0xCB || s == 0xCD || s == 0x1C || s == 0x0E;
                    if (!(all || s == 0x01 || (nav && m != 0xF70))) continue;       // panah untuk menyetir dibiarkan
                    if (Mem.Write(a, Unused)) saved.Add(new int[] { a, v });
                }
            }
        }

        public static void Restore()
        {
            foreach (int[] x in saved) if (Mem.I32(x[0]) == Unused) Mem.Write(x[0], x[1]);
            saved.Clear();
        }
    }

    // ==================================================================== satu mobil yang sedang diatur

    class Car
    {
        static readonly PropertyInfo AddrProp = typeof(Vehicle).GetProperty("MemoryAddress", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        static readonly int[] DoorIds = { 39, 40, 5, 7, 6, 8 };                   // urutan sama dengan Act
        static readonly VehicleDoor[] DoorKeys = { VehicleDoor.Hood, VehicleDoor.Trunk, VehicleDoor.LeftFront, VehicleDoor.RightFront, VehicleDoor.LeftRear, VehicleDoor.RightRear };
        static readonly string[] WindowBones = { "window_lf", "window_rf", "window_lr", "window_rr" };
        static readonly Dictionary<int, int[]> clones = new Dictionary<int, int[]>();   // handling asli -> salinan per mode
        const float HalfGlass = 0.21f, Inward = 0.05f, WindowTime = 1.3f;

        public readonly Vehicle V;
        public readonly int Addr;
        public readonly string Name;
        public readonly bool IsCar;
        readonly bool[] hasDoor = new bool[6];
        readonly int[] bone = { -1, -1, -1, -1 };
        readonly float[] pos = new float[4];
        readonly byte[][] rest = new byte[4][];                                  // matriks lokal kaca saat tertutup
        readonly bool[] down = new bool[4];
        int bonesOf;                                                             // data tulang yang dipakai saat mencari indeks
        readonly DateTime[] closing = new DateTime[6]; readonly float[] closeFrom = new float[6];
        int original;                                                            // penunjuk handling asli
        public int Mode;
        public int Signal;                                                       // 0 mati, 1 kiri, 2 kanan, 3 hazard
        public DateTime SignalSince;
        float turned, lastHeading; DateTime straightSince;

        // bagasi & senjata
        public readonly bool RearEngine;                                         // mesin tengah/belakang: bagasi di depan
        public readonly int ModelHash;
        public readonly List<Stored> Items = new List<Stored>();
        public TrunkRecord Record; bool held; DateTime nextHold;
        readonly int[] trunkDoors = new int[0];                                  // urutan DoorIds
        readonly float trunkEnd, trunkY, trunkZ;

        public static int AddressOf(Vehicle v)
        {
            try { return AddrProp == null ? 0 : (int)AddrProp.GetValue(v, null); } catch (Exception) { return 0; }
        }

        public Car(Vehicle v, int addr)
        {
            V = v; Addr = addr;
            string n = "";
            try { n = v.Name ?? ""; } catch (Exception) { }
            Name = n.Length == 0 ? "Mobil" : n.Length > 1 && n == n.ToUpperInvariant() ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n.ToLowerInvariant()) : n;
            int h = Mem.I32(addr + 0xDC8);
            IsCar = Mem.I32(addr + 0x1304) == 0 && HandlingLooksRight(h);
            if (IsCar) original = h;
            int doors = Mem.I32(addr + 0xF88), count = Mem.I32(addr + 0xF8C);
            for (int i = 0; i < count && i < 16; i++)
            {
                int id = Mem.I32(doors + i * 0x34);
                for (int d = 0; d < 6; d++) if (DoorIds[d] == id) hasDoor[d] = true;
            }
            FindBones();
            ModelHash = v.Model.Hash;
            if (!IsCar) return;

            Vector3 lo = new Vector3(), hi = new Vector3();
            v.Model.GetDimensions(ref lo, ref hi);
            Dictionary<string, Vector3> b = BonePositions("engine", "bonnet", "boot", "wheel_lr", "door_dside_r");
            Vector3 p, hub; string model = Trunks.ModelName(ModelHash);
            RearEngine = Trunks.RearEngine.Contains(model) || (!Trunks.FrontEngine.Contains(model) && b.TryGetValue("engine", out p) && p.Y < -0.2f);
            if (!b.TryGetValue("wheel_lr", out hub)) hub = new Vector3(0, -1.4f, -0.3f);
            bool rearLid = RearEngine || !b.TryGetValue("boot", out p) || p.Y < 0f;                    // tulang "boot" di tengah mobil = bukan tutup bagasi (Speedo)
            if (hasDoor[Lid(1)] && rearLid) trunkDoors = new int[] { Lid(1) };
            else if (!RearEngine && hasDoor[4] && hasDoor[5] && b.TryGetValue("door_dside_r", out p) && p.Y < hub.Y) trunkDoors = new int[] { 4, 5 };   // pintu belakang van
            if (trunkDoors.Length == 0) return;
            trunkEnd = RearEngine ? hi.Y : lo.Y;
            float s = RearEngine ? -1f : 1f, hinge = hub.Y;
            if (b.TryGetValue(RearEngine ? "bonnet" : "boot", out p)) hinge = p.Y;
            float room = Math.Abs(hinge - trunkEnd);
            trunkY = trunkEnd + s * (Trunks.Shift(model) + (room < 0.42f || room > 1.6f ? 0.85f : Math.Max(0.6f, room * 0.5f)));
            trunkZ = hub.Z + Trunks.Floor(model);
        }

        // kap mesin dan bagasi bertukar tempat di mobil bermesin tengah/belakang
        int Lid(int d) { return RearEngine && d < 2 ? 1 - d : d; }

        // posisi tulang relatif terhadap mobil
        Dictionary<string, Vector3> BonePositions(params string[] want)
        {
            Dictionary<string, Vector3> r = new Dictionary<string, Vector3>();
            int sk = Skeleton();
            if (sk == 0) return r;
            int bones = Mem.I32(Mem.I32(sk + 4)), n = Mem.I32(sk + 0x10), world = Mem.I32(sk + 0x14);
            byte[] root = Mem.Read(world, 0x40);
            if (root == null || n < 1 || n > 512) return r;
            Func<byte[], int, float> F = (m, o) => BitConverter.ToSingle(m, o);
            for (int i = 0; i < n; i++)
            {
                byte[] nb = Mem.Read(Mem.I32(bones + i * 0xE0), 20);
                if (nb == null) continue;
                string s = Encoding.ASCII.GetString(nb); int z = s.IndexOf('\0'); if (z >= 0) s = s.Substring(0, z);
                if (Array.IndexOf(want, s) < 0) continue;
                byte[] m = Mem.Read(world + i * 0x40, 0x40);
                if (m == null) continue;
                float x = F(m, 0x30) - F(root, 0x30), y = F(m, 0x34) - F(root, 0x34), w = F(m, 0x38) - F(root, 0x38);
                r[s] = new Vector3(x * F(root, 0) + y * F(root, 4) + w * F(root, 8), x * F(root, 0x10) + y * F(root, 0x14) + w * F(root, 0x18), x * F(root, 0x20) + y * F(root, 0x24) + w * F(root, 0x28));
            }
            return r;
        }

        // ---------------------------------------------------------------- bagasi & senjata

        public bool HasTrunk { get { return trunkDoors.Length > 0; } }
        public bool TrunkInFront { get { return RearEngine; } }

        bool TrunkOpen
        {
            get
            {
                foreach (int d in trunkDoors) { GTA.value.VehicleDoor o = V.Door(DoorKeys[d]); if (o.isDamaged || o.Angle > 0.08f) return true; }
                return false;
            }
        }

        public bool OpenTrunk()                                                  // true = tadinya tertutup
        {
            bool was = TrunkOpen;
            foreach (int d in trunkDoors) { closing[d] = DateTime.MinValue; if (!V.Door(DoorKeys[d]).isDamaged) V.Door(DoorKeys[d]).Open(); }
            openTries = trunkDoors.Length == 2 ? 1 : 0; openSince = DateTime.Now;
            return !was;
        }

        // Pintu belakang van yang pernah ditutup kadang mengabaikan perintah buka: kalau belum bergerak, ulangi, lalu gerakkan langsung.
        int openTries; DateTime openSince; public string DoorNote = "";

        void CheckVanDoors()
        {
            if (openTries == 0) return;
            float age = (float)(DateTime.Now - openSince).TotalSeconds;
            if (age < 0.12f) return;
            bool stuck = false;
            foreach (int d in trunkDoors)
            {
                GTA.value.VehicleDoor o = V.Door(DoorKeys[d]);
                if (o.isDamaged || o.Angle >= 0.97f || (openTries == 1 && o.Angle > 0.02f)) continue;
                stuck = true;
                if (openTries == 1) { DoorNote += "pintu " + d + " diulang; "; o.Open(); }
                else if (age > 0.3f) GTA.Native.Function.Call("CONTROL_CAR_DOOR", V, (int)DoorKeys[d], 0, Math.Min(1f, Math.Max(o.Angle, (age - 0.3f) / 0.35f)));
            }
            if (openTries == 1) openTries = 2;
            else if (!stuck || age > 1.2f) openTries = 0;
        }

        public void CloseTrunk()
        {
            openTries = 0;
            foreach (int d in trunkDoors) { GTA.value.VehicleDoor o = V.Door(DoorKeys[d]); if (!o.isDamaged && o.Angle > 0.04f) { closeFrom[d] = o.Angle; closing[d] = DateTime.Now; } }
        }

        public static float Wrap(float a) { while (a > 180f) a -= 360f; while (a < -180f) a += 360f; return a; }

        public Vector3 TrunkSpot()
        {
            Vector3 p = V.GetOffsetPosition(new Vector3(0, trunkEnd + (RearEngine ? 0.42f : -0.42f), 0));
            return new Vector3(p.X, p.Y, World.GetGroundZ(p + new Vector3(0, 0, 0.6f)));
        }

        public float TrunkHeading() { return RearEngine ? (V.Heading + 180f) % 360f : V.Heading; }

        // Niko berdiri di dekat bagasi?
        public bool NearTrunk(Vector3 p)
        {
            Vector3 q = V.GetOffsetPosition(new Vector3(0, trunkEnd, 0)); float x = p.X - q.X, y = p.Y - q.Y;
            if (Math.Abs(p.Z - q.Z) > 2f || x * x + y * y > 2.2f * 2.2f) return false;
            Vector3 c = V.Position; float h = V.Heading * (float)Math.PI / 180f;
            float along = -(p.X - c.X) * (float)Math.Sin(h) + (p.Y - c.Y) * (float)Math.Cos(h);
            return RearEngine ? along > trunkEnd - 0.7f : along < trunkEnd + 0.7f;
        }

        public void DropItem(Stored s) { Items.Remove(s); Remove(s); }

        static void Remove(Stored s) { if (s.Obj != null) { try { if (Game.Exists(s.Obj)) { s.Obj.Detach(); s.Obj.Delete(); } } catch (Exception) { } s.Obj = null; } }

        public void ClearObjects() { foreach (Stored s in Items) Remove(s); }

        public bool Keep;                                                        // tahan mobil ini supaya tidak dihapus game

        public void Release() { if (!held) return; held = false; try { V.NoLongerNeeded(); } catch (Exception) { } }

        // Objek senjata hanya ada selama bagasinya terbuka dan Niko di dekatnya.
        void UpdateItems(Vector3 player)
        {
            if (Items.Count == 0 || !Keep) Release();
            if (Items.Count == 0) return;
            if (Keep && DateTime.Now >= nextHold)                                        // mobil berisi senjata tidak boleh dihapus game
            {
                nextHold = DateTime.Now.AddSeconds(2);
                if (!V.isRequiredForMission) { V.isRequiredForMission = true; held = true; }
            }
            bool show = V.Position.DistanceTo(player) < 30f && TrunkOpen;
            for (int i = 0; i < Items.Count; i++)
            {
                Stored s = Items[i];
                if (!show) { Remove(s); continue; }
                if (s.Obj != null && Game.Exists(s.Obj)) { Place(s, i); continue; }
                int m = Guns.ModelHash(s.Type);
                if (!GTA.Native.Function.Call<bool>("HAS_MODEL_LOADED", m)) { GTA.Native.Function.Call("REQUEST_MODEL", m); continue; }
                s.Obj = World.CreateObject(new Model(m), V.GetOffsetPosition(new Vector3(0, trunkY, trunkZ + 0.4f)));
                if (s.Obj == null) continue;
                s.Obj.Collision = false; s.Slot = -1; Place(s, i);
                GTA.Native.Function.Call("MARK_MODEL_AS_NO_LONGER_NEEDED", m);
            }
        }

        static readonly float[] spread = { 0f, 0.115f, -0.115f, 0.23f, -0.23f, 0.33f };         // yang pertama di tengah bagasi

        // Rebah melintang, berjajar. Titik pusat model senjata tidak di tengah, jadi dihitung dari ukurannya.
        void Place(Stored s, int i)
        {
            if (s.Slot == i) return;
            s.Slot = i;
            Vector3 a = new Vector3(), b = new Vector3();
            new Model(Guns.ModelHash(s.Type)).GetDimensions(ref a, ref b);
            Vector3 c = (a + b) * 0.5f, at = new Vector3(0f, trunkY + (RearEngine ? -1f : 1f) * spread[i % spread.Length], trunkZ + 0.03f + 0.012f * (i % 2));
            const float quarter = (float)Math.PI / 2f;
            if (b.Z - a.Z > b.X - a.X)                                           // tongkat, stik, pisau: memanjang ke atas
                s.Obj.AttachToVehicle(V, at - new Vector3(c.Z, c.Y, -c.X), new Vector3(0f, quarter, 0f));
            else
                s.Obj.AttachToVehicle(V, at - new Vector3(c.X, -c.Z, c.Y), new Vector3(quarter, 0f, 0f));
        }

        // ---------------------------------------------------------------- keadaan

        public bool Alive { get { try { return Game.Exists(V) && V.isAlive; } catch (Exception) { return false; } } }
        public bool IsIdle { get { return Mode == 0 && Signal == 0 && !AnyWindow && !AnyClosing && Items.Count == 0 && !held && openTries == 0; } }
        bool AnyWindow { get { for (int i = 0; i < 4; i++) if (down[i] || pos[i] > 0f) return true; return false; } }
        bool AnyClosing { get { for (int i = 0; i < 6; i++) if (closing[i] != DateTime.MinValue) return true; return false; } }

        // ---------------------------------------------------------------- pintu, kap, bagasi

        public Part DoorState(int d)
        {
            if (d == 1 && trunkDoors.Length == 2) return TrunkOpen ? Part.On : Part.Off;         // van: bagasi = kedua pintu belakang
            d = Lid(d);
            if (!hasDoor[d]) return Part.None;
            GTA.value.VehicleDoor o = V.Door(DoorKeys[d]);
            if (o.isDamaged) return Part.Broken;
            if (closing[d] != DateTime.MinValue) return Part.Off;
            return o.Angle > 0.04f ? Part.On : Part.Off;
        }

        public bool ToggleDoor(int d)                                            // true = dibuka
        {
            bool on = DoorState(d) == Part.On;
            if (d == 1 && trunkDoors.Length == 2) { if (on) CloseTrunk(); else OpenTrunk(); return !on; }
            d = Lid(d);
            GTA.value.VehicleDoor o = V.Door(DoorKeys[d]);
            if (on) { closeFrom[d] = o.Angle; closing[d] = DateTime.Now; return false; }
            closing[d] = DateTime.MinValue;
            o.Open();
            return true;
        }

        void AnimateDoors()
        {
            for (int d = 0; d < 6; d++)
            {
                if (closing[d] == DateTime.MinValue) continue;
                float t = (float)(DateTime.Now - closing[d]).TotalSeconds / 0.38f;
                if (t >= 1f) { closing[d] = DateTime.MinValue; V.Door(DoorKeys[d]).Close(); }
                else GTA.Native.Function.Call("CONTROL_CAR_DOOR", V, (int)DoorKeys[d], 0, closeFrom[d] * (1f - t * t));
            }
        }

        // ---------------------------------------------------------------- jendela

        int Skeleton() { return Mem.I32(Mem.I32(Mem.I32(Addr + 0xDC4) + 0x64) + 0x160); }

        bool FindBones()
        {
            int sk = Skeleton();
            if (sk == 0) return false;
            int data = Mem.I32(sk + 4), n = Mem.I32(sk + 0x10);
            if (data == 0 || n < 1 || n > 512) return false;
            if (data == bonesOf) return true;
            int bones = Mem.I32(data), local = Mem.I32(sk + 0xC);
            for (int i = 0; i < n; i++)
            {
                byte[] b = Mem.Read(Mem.I32(bones + i * 0xE0), 10);
                if (b == null || b[0] != (byte)'w') continue;
                string s = Encoding.ASCII.GetString(b);
                int z = s.IndexOf('\0'); if (z >= 0) s = s.Substring(0, z);
                int w = Array.IndexOf(WindowBones, s);
                if (w < 0) continue;
                byte[] mt = Mem.Read(local + i * 0x50, 0x40);
                if (mt == null) continue;
                bone[w] = i; rest[w] = mt;
            }
            bonesOf = data;
            return true;
        }

        public Part WindowState(int w)
        {
            if (bonesOf == 0 && !FindBones()) return Part.None;
            if (bone[w] < 0 || (w >= 2 && !hasDoor[w + 2])) return Part.None;    // kaca samping mobil dua pintu tidak bisa dibuka
            if (Skeleton() != 0 && !GTA.Native.Function.Call<bool>("IS_VEH_WINDOW_INTACT", V, w)) return Part.Broken;
            return down[w] ? Part.On : Part.Off;
        }

        public bool ToggleWindow(int w) { down[w] = !down[w]; return down[w]; }

        void AnimateWindows(float dt)
        {
            if (!AnyWindow) return;
            int sk = Skeleton();
            if (sk == 0 || Mem.I32(sk + 4) != bonesOf) return;
            int local = Mem.I32(sk + 0xC);
            for (int w = 0; w < 4; w++)
            {
                if (bone[w] < 0 || (!down[w] && pos[w] <= 0f)) continue;
                float goal = down[w] ? 1f : 0f;
                pos[w] = goal > pos[w] ? Math.Min(goal, pos[w] + dt / WindowTime) : Math.Max(goal, pos[w] - dt / WindowTime);
                WriteGlass(local + bone[w] * 0x50, w, pos[w]);
            }
        }

        // Tepi bawah kaca tetap di bibir pintu dan tingginya menyusut, jadi terlihat seperti kaca yang masuk ke pintu.
        // (Menggeser kaca utuh ke bawah membuatnya menembus bodi di mobil yang pintunya melengkung, misalnya Infernus.)
        void WriteGlass(int a, int w, float p)
        {
            byte[] m = (byte[])rest[w].Clone();
            float side = w == 0 || w == 2 ? 1f : -1f, s = Math.Max(0.002f, 1f - p);
            BitConverter.GetBytes(BitConverter.ToSingle(m, 0x30) + side * Inward * p).CopyTo(m, 0x30);
            BitConverter.GetBytes(BitConverter.ToSingle(m, 0x38) - HalfGlass * (1f - s)).CopyTo(m, 0x38);
            for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++)
            {
                if (c != 2 && p < 1f) continue;                                  // sudah turun penuh: hilangkan sama sekali
                int o = r * 16 + c * 4; BitConverter.GetBytes(BitConverter.ToSingle(m, o) * s).CopyTo(m, o);
            }
            byte[] now = Mem.Read(a, 0x40);
            if (now == null) return;
            for (int i = 0; i < 0x40; i++) if (now[i] != m[i]) { Mem.Write(a, m); return; }
        }

        // ---------------------------------------------------------------- sein

        public void SetSignal(int s)
        {
            if (Signal == 3 && s != 3) V.HazardLightsOn = false;
            Signal = s; SignalSince = DateTime.Now; turned = 0f; lastHeading = V.Heading; straightSince = DateTime.MinValue;
            if (s == 3) V.HazardLightsOn = true;
            if (s != 1 && s != 2) WriteSignalBits(false, false);
        }

        public bool Lit { get { return ((int)(DateTime.Now - SignalSince).TotalMilliseconds / 420) % 2 == 0; } }

        void WriteSignalBits(bool left, bool right)
        {
            byte[] b = Mem.Read(Addr + 0xF1B, 2);
            if (b == null) return;
            byte l = (byte)(left ? b[0] | 0x80 : b[0] & 0x7F), r = (byte)(right ? b[1] | 1 : b[1] & 0xFE);
            if (l != b[0] || r != b[1]) Mem.Write(Addr + 0xF1B, new byte[] { l, r });
        }

        // true = sein mati sendiri karena belokan selesai
        bool UpdateSignal(bool autoCancel)
        {
            if (Signal == 3 && (Mem.I32(Addr + 0xF1C) & 2) == 0) V.HazardLightsOn = true;   // bit1 = hazard; V.HazardLightsOn hanya bisa ditulis
            if (Signal != 1 && Signal != 2) return false;
            WriteSignalBits(Signal == 1 && Lit, Signal == 2 && Lit);
            float h = V.Heading, d = h - lastHeading;
            while (d > 180f) d -= 360f; while (d < -180f) d += 360f;
            lastHeading = h;
            turned += Signal == 1 ? d : -d;                                      // positif = searah sein
            if (turned < 0f) turned = 0f;
            if (!autoCancel || turned < 50f) return false;
            if (Math.Abs(d) > 0.25f) { straightSince = DateTime.MinValue; return false; }
            if (straightSince == DateTime.MinValue) straightSince = DateTime.Now;
            if ((DateTime.Now - straightSince).TotalMilliseconds < 450) return false;
            SetSignal(0);
            return true;
        }

        // ---------------------------------------------------------------- handling

        static bool HandlingLooksRight(int h)
        {
            byte[] b = Mem.Read(h, 0x110);
            if (b == null) return false;
            float mass = BitConverter.ToSingle(b, 0x10), mx = BitConverter.ToSingle(b, 0x8C), inv = BitConverter.ToSingle(b, 0x90);
            float st = BitConverter.ToSingle(b, 0x84), ist = BitConverter.ToSingle(b, 0x88), f = BitConverter.ToSingle(b, 0xAC), r = BitConverter.ToSingle(b, 0xB0);
            return mass > 50f && mass < 200000f && Math.Abs(mx * inv - 1f) < 0.01f && Math.Abs(st * ist - 1f) < 0.01f && Math.Abs(f + r - 2f) < 0.01f;
        }

        static int Clone(int source, HandlingPreset p)
        {
            byte[] b = Mem.Read(source, 0x110);
            Func<int, float> get = o => BitConverter.ToSingle(b, o);
            Action<int, float> put = (o, v) => BitConverter.GetBytes(v).CopyTo(b, o);
            float mx = get(0x8C) * p.TractionMax, mn = get(0x94) * p.TractionMin, lat = get(0x9C) * p.Curve, st = get(0x84) * p.Steering;
            float front = Math.Min(1.4f, get(0xAC) + p.FrontBias);
            if (mn > mx - 0.05f) mn = mx - 0.05f;
            put(0x8C, mx); put(0x90, 1f / mx); put(0x94, mn); put(0x98, 1f / (mx - mn)); put(0x9C, lat); put(0xA0, 1f / lat);
            put(0xAC, front); put(0xB0, 2f - front); put(0x84, st); put(0x88, 1f / st);
            put(0x44, get(0x44) * p.Force); put(0x74, get(0x74) * p.Brake); put(0x80, get(0x80) * p.Handbrake); put(0x28, get(0x28) + p.CoM);
            float df = get(0x38), dr = get(0x3C);
            if (df > 0.01f && dr > 0.01f) { put(0x38, df * p.FrontDrive); put(0x3C, dr + df * (1f - p.FrontDrive)); }   // penggerak depan saja: jangan diubah, roda belakangnya tidak bertenaga
            IntPtr m = Marshal.AllocHGlobal(0x110);                              // dipakai mobil di game, jadi tidak pernah dibebaskan
            Marshal.Copy(b, 0, m, 0x110);
            return m.ToInt32();
        }

        int HandlingFor(int mode)
        {
            if (mode == 0) return original;
            int[] c;
            if (!clones.TryGetValue(original, out c)) { c = new int[UiText.Presets.Length]; clones[original] = c; }
            if (c[mode] == 0) c[mode] = Clone(original, UiText.Presets[mode]);
            return c[mode];
        }

        void PointTo(int h)
        {
            int old = Mem.I32(Addr + 0xDC8), wheels = Mem.I32(Addr + 0xF80), n = Mem.I32(Addr + 0xF84);
            Mem.Write(Addr + 0xDC8, h);
            for (int i = 0; i < n && i < 12; i++) { int a = wheels + i * 0x170 + 0x14; if (Mem.I32(a) == old) Mem.Write(a, h); }
        }

        public bool SetMode(int mode)
        {
            if (!IsCar || original == 0) return false;
            Mode = mode;
            PointTo(HandlingFor(mode));
            return true;
        }

        // script dihentikan / dimuat ulang: kembalikan handling asli (tanpa memanggil fungsi game)
        public void ReleaseHandling()
        {
            if (Mode != 0 && Mem.I32(Addr + 0xDC8) == HandlingFor(Mode)) PointTo(original);
            Mode = 0;
        }

        // ---------------------------------------------------------------- tiap frame

        public bool Update(float dt, bool autoCancel, Vector3 player)
        {
            UpdateItems(player); CheckVanDoors();
            AnimateDoors();
            AnimateWindows(dt);
            if (Mode != 0) { int h = HandlingFor(Mode); if (Mem.I32(Addr + 0xDC8) != h) PointTo(h); }
            return UpdateSignal(autoCancel);
        }
    }

    // letak mesin dan tinggi lantai bagasi per model (relatif terhadap as roda belakang)
    static class Trunks
    {
        // Letak mesin dibaca dari model mobilnya; dua daftar ini hanya untuk model yang datanya tidak sesuai mobilnya.
        public static readonly List<string> RearEngine = new List<string> { "comet" };      // Porsche 911
        public static readonly List<string> FrontEngine = new List<string>();
        public const float DefaultFloor = 0.24f;
        static readonly Dictionary<string, float> floors = new Dictionary<string, float> 
        {
            { "admiral", 0.24f }, { "ambulance", 0.42f }, { "banshee", 0.28f }, { "blista", 0.59f }, { "bobcat", 0.47f }, { "buccaneer", 0.34f },
            { "burrito", 0.22f }, { "burrito2", 0.30f }, { "cabby", 0.20f }, { "cavalcade", 0.32f }, { "chavos", 0.22f }, { "cognoscenti", 0.13f },
            { "comet", 0.25f }, { "coquette", 0.42f }, { "df8", 0.23f }, { "dilettante", 0.20f }, { "dukes", 0.28f }, { "e109", 0.28f },
            { "emperor", 0.35f }, { "emperor2", 0.40f }, { "esperanto", 0.35f }, { "faction", 0.24f }, { "fbi", 0.24f }, { "feltzer", 0.13f },
            { "feroci", 0.22f }, { "feroci2", 0.31f }, { "fortune", 0.19f }, { "futo", 0.28f }, { "fxt", 0.34f }, { "habanero", 0.19f },
            { "hakumai", 0.19f }, { "huntley", 0.26f }, { "infernus", 0.26f }, { "ingot", 0.28f }, { "intruder", 0.48f }, { "landstalker", 0.36f },
            { "lokus", 0.25f }, { "manana", 0.28f }, { "marbella", 0.17f }, { "merit", 0.32f }, { "minivan", 0.22f }, { "moonbeam", 0.33f },
            { "noose", 0.22f }, { "nstockade", 0.52f }, { "oracle", 0.32f }, { "patriot", 0.48f }, { "perennial", 0.20f }, { "perennial2", 0.07f },
            { "peyote", 0.40f }, { "pinnacle", 0.35f }, { "pmp600", 0.42f }, { "police", 0.20f }, { "police2", 0.32f }, { "polpatriot", 0.25f },
            { "pony", 0.25f }, { "premier", 0.17f }, { "pres", 0.32f }, { "primo", 0.27f }, { "pstockade", 0.52f }, { "rancher", 0.30f },
            { "rebla", 0.31f }, { "rom", 0.12f }, { "romero", 0.31f }, { "ruiner", 0.24f }, { "sabre", 0.33f }, { "sabregt", 0.17f },
            { "schafter", 0.26f }, { "sentinel", 0.19f }, { "solair", 0.28f }, { "speedo", 0.28f }, { "stalion", 0.27f }, { "steed", 0.66f },
            { "stockade", 0.52f }, { "stratum", 0.26f }, { "stretch", 0.21f }, { "sultan", 0.19f }, { "sultanrs", 0.35f }, { "supergt", 0.14f },
            { "taxi", 0.22f }, { "taxi2", 0.32f }, { "turismo", 0.22f }, { "uranus", 0.20f }, { "vigero", 0.33f }, { "vigero2", 0.34f },
            { "vincent", 0.24f }, { "virgo", 0.06f }, { "voodoo", 0.26f }, { "washington", 0.26f }, { "willard", 0.40f },
        };
        // geseran dari tengah bagasi, + = makin ke dalam (bagasi pendek atau bumper tebal)
        static readonly Dictionary<string, float> shifts = new Dictionary<string, float>
        {
            { "dukes", 0.10f }, { "faction", 0.20f }, { "patriot", 0.10f }, { "primo", 0.20f }, { "rebla", 0.15f },
            { "rom", 0.20f }, { "ruiner", 0.20f }, { "solair", -0.35f }, { "stalion", 0.30f }, { "sultanrs", -0.25f }, { "uranus", 0.15f }, { "vigero", 0.20f }, { "virgo", 0.25f }, { "voodoo", 0.15f }
        };
        static readonly Dictionary<int, string> names = new Dictionary<int, string>();

        static Trunks()
        {
            foreach (string s in floors.Keys) names[new Model(s).Hash] = s;
            foreach (string s in RearEngine) names[new Model(s).Hash] = s;
        }

        public static string ModelName(int hash) { string s; return names.TryGetValue(hash, out s) ? s : ""; }
        public static float Shift(string model) { float f; return shifts.TryGetValue(model, out f) ? f : 0f; }
        public static float Floor(string model) { float f; return floors.TryGetValue(model, out f) ? f : DefaultFloor; }
    }

    // ==================================================================== menggambar di thread terpisah supaya game tidak tersendat

    class Painter
    {
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly UiRenderer renderer = new UiRenderer();
        readonly Thread thread;
        Action<UiRenderer> job; byte[] done; int doneW, doneH; volatile bool stop;
        public Texture Tex; public int W, H;
        public string Error;

        public Painter() { thread = new Thread(Loop); thread.IsBackground = true; thread.Priority = ThreadPriority.AboveNormal; thread.Start(); }

        public void Request(Action<UiRenderer> j) { lock (gate) job = j; wake.Set(); }

        void Loop()
        {
            while (!stop)
            {
                wake.WaitOne(500);
                while (!stop)
                {
                    Action<UiRenderer> j;
                    lock (gate) { if (done != null || job == null) break; j = job; job = null; }
                    try
                    {
                        j(renderer);
                        byte[] b = renderer.ToDds();
                        lock (gate) { done = b; doneW = renderer.Width; doneH = renderer.Height; }
                    }
                    catch (Exception ex) { Error = ex.Message; }
                }
            }
            renderer.Dispose();
        }

        // dipanggil dari PerFrameDrawing
        public void Upload()
        {
            lock (gate)
            {
                if (done == null) return;
                Texture old = Tex;
                Tex = new Texture(done); W = doneW; H = doneH; done = null;
                if (old != null) old.Dispose();
            }
            wake.Set();
        }

        public void Free() { lock (gate) { done = null; job = null; if (Tex != null) { Tex.Dispose(); Tex = null; } } wake.Set(); }
        public void Stop() { stop = true; wake.Set(); }
    }

    // ==================================================================== script

    public class CarController : Script
    {
        // Script lain (atau pengujian) bisa memakai SendScriptCommand(GuidCarController, "aksi:KapMesin"),
        // "handling:2", "menu", "tombol:Down".
        public static readonly Guid GuidCarController = new Guid("4d2f8b61-90c3-4e57-b1da-7c35e0a6f218");

        static readonly Keys[] DefaultKeys = { Keys.U, Keys.J, Keys.I, Keys.O, Keys.K, Keys.L, Keys.N, Keys.M, Keys.Oemcomma, Keys.OemPeriod, Keys.OemOpenBrackets, Keys.OemCloseBrackets, Keys.OemPipe, Keys.Y };
        static readonly Keys[] MenuNav = { Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.Return, Keys.Back, Keys.Escape, Keys.Delete };

        readonly Keys[] keys = (Keys[])DefaultKeys.Clone();
        Keys menuKey = Keys.F5;
        bool autoCancel = true, toasts = true, sounds = true, right = true, log; int size = 1;
        string folder;

        readonly List<Car> cars = new List<Car>();
        Car target; DateTime nextTarget = DateTime.MinValue;

        bool open, capturing; float shown; Tab tab; readonly int[] sel = new int[5];
        int blocked; DateTime lastFrame = DateTime.Now;
        string notice = ""; bool noticeWarn; DateTime noticeUntil;
        string lastDrawn = ""; DateTime nextModel = DateTime.MinValue;
        const int MaxHeld = 3;                                                   // mobil berisi senjata yang ditahan sekaligus
        TrunkStore store; TrunkJob job; DateTime nextTrunkSave = DateTime.MinValue;
        List<int> carried = new List<int>(); DateTime nextCarried = DateTime.MinValue;
        Painter panel, toast; string toastText = ""; DateTime toastAt = DateTime.MinValue; bool toastPending;

        readonly Queue<Keys> pressed = new Queue<Keys>(); readonly List<Keys> held = new List<Keys>();
        Keys repeatKey = Keys.None; DateTime repeatAt;
        bool phoneUp; DateTime nextPhone = DateTime.MinValue;

        public CarController()
        {
            try { folder = Path.Combine(Game.InstallFolder, "scripts"); } catch (Exception) { }
            if (folder == null || !Directory.Exists(folder)) folder = Path.Combine(Environment.CurrentDirectory, "scripts");
            try { LoadIni(); } catch (Exception ex) { Log("Ini: " + ex.Message); }
            try { store = new TrunkStore(Path.Combine(folder, "CarController.senjata.txt"), s => Log(s, true)); } catch (Exception ex) { Log("Isi bagasi: " + ex.Message, true); store = null; }
            try { string e = SignalPatch.Install(); if (e != null) Log("Sein: " + e, true); } catch (Exception ex) { Log("Sein: " + ex.Message, true); }
            try { string e = GameKeys.Init(); if (e != null) Log("Tombol: " + e, true); } catch (Exception ex) { Log("Tombol: " + ex.Message, true); }

            AppDomain.CurrentDomain.DomainUnload += OnUnload;
            AppDomain.CurrentDomain.ProcessExit += OnUnload;
            GUID = GuidCarController;
            Interval = 0;
            Tick += new EventHandler(OnTick);
            KeyDown += new GTA.KeyEventHandler(OnKeyDown);
            KeyUp += new GTA.KeyEventHandler(OnKeyUp);
            PerFrameDrawing += new GraphicsEventHandler(OnDraw);
            ScriptCommand += new ScriptCommandEventHandler(OnCommand);
            Log("Mulai. Sein siap=" + SignalPatch.Ready + ", tombol siap=" + GameKeys.Ready);
        }

        void OnUnload(object sender, EventArgs e)
        {
            try { GameKeys.Restore(); SignalPatch.Set(0); foreach (Car c in cars) c.ReleaseHandling(); } catch (Exception) { }
            if (panel != null) panel.Stop();
            if (toast != null) toast.Stop();
        }

        // ---------------------------------------------------------------- ini

        string IniPath { get { return Path.Combine(folder, "CarController.ini"); } }

        void LoadIni()
        {
            if (!File.Exists(IniPath)) { SaveIni(); return; }
            Dictionary<string, string> v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in File.ReadAllLines(IniPath))
            {
                string line = raw.Trim(); int eq = line.IndexOf('=');
                if (line.StartsWith(";") || line.StartsWith("[") || eq <= 0) continue;
                v[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            for (int i = 0; i < keys.Length; i++) keys[i] = ParseKey(v, ((Act)i).ToString(), DefaultKeys[i]);
            menuKey = ParseKey(v, "BukaMenu", Keys.F5);
            if (menuKey == Keys.None) menuKey = Keys.F5;
            autoCancel = ParseBool(v, "SeinMatiOtomatis", true); toasts = ParseBool(v, "Notifikasi", true); sounds = ParseBool(v, "SuaraMenu", true); log = ParseBool(v, "Log", false);
            string s;
            if (v.TryGetValue("PosisiMenu", out s)) right = !s.Equals("Kiri", StringComparison.OrdinalIgnoreCase);
            if (v.TryGetValue("UkuranMenu", out s)) size = s.Equals("Kecil", StringComparison.OrdinalIgnoreCase) ? 0 : s.Equals("Besar", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        }

        static Keys ParseKey(Dictionary<string, string> v, string name, Keys fallback)
        {
            string s;
            if (!v.TryGetValue(name, out s)) return fallback;
            if (s.Length == 0 || s == "-") return Keys.None;
            try { return (Keys)Enum.Parse(typeof(Keys), s, true); } catch (Exception) { return fallback; }
        }

        static bool ParseBool(Dictionary<string, string> v, string name, bool fallback)
        {
            string s;
            if (!v.TryGetValue(name, out s)) return fallback;
            s = s.ToLowerInvariant();
            return s == "true" || s == "1" || s == "ya" ? true : s == "false" || s == "0" || s == "tidak" ? false : fallback;
        }

        static readonly string[] SizeNames = { "Kecil", "Normal", "Besar" };

        void SaveIni()
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("; Pengaturan Car Controller (CarController.net.dll).");
            b.AppendLine("; Semua ini bisa diubah dari menu di dalam game (F5); file ini ditulis ulang oleh menu.");
            b.AppendLine("[TOMBOL]");
            b.AppendLine("; nama tombol, atau - kalau tidak memakai tombol");
            b.AppendLine("BukaMenu=" + menuKey);
            for (int i = 0; i < keys.Length; i++) b.AppendLine(((Act)i) + "=" + (keys[i] == Keys.None ? "-" : KeyId(keys[i])));
            b.AppendLine("[PENGATURAN]");
            b.AppendLine("SeinMatiOtomatis=" + (autoCancel ? "true" : "false"));
            b.AppendLine("Notifikasi=" + (toasts ? "true" : "false"));
            b.AppendLine("SuaraMenu=" + (sounds ? "true" : "false"));
            b.AppendLine("; Kanan atau Kiri");
            b.AppendLine("PosisiMenu=" + (right ? "Kanan" : "Kiri"));
            b.AppendLine("; Kecil, Normal, atau Besar");
            b.AppendLine("UkuranMenu=" + SizeNames[size]);
            b.AppendLine("; Catatan untuk mencari masalah (scripts\\CarController.log)");
            b.AppendLine("Log=" + (log ? "true" : "false"));
            try { File.WriteAllText(IniPath, b.ToString()); } catch (Exception ex) { Log("Ini tidak bisa disimpan: " + ex.Message, true); Say("Pengaturan tidak bisa disimpan ke CarController.ini", true); }
        }

        // nama enum yang punya dua arti ditulis dengan nama yang mudah dikenali
        static string KeyId(Keys k)
        {
            if (k == Keys.OemOpenBrackets) return "OemOpenBrackets";
            if (k == Keys.OemCloseBrackets) return "OemCloseBrackets";
            if (k == Keys.OemPipe) return "OemPipe";
            if (k == Keys.OemSemicolon) return "OemSemicolon";
            if (k == Keys.OemQuotes) return "OemQuotes";
            if (k == Keys.OemQuestion) return "OemQuestion";
            if (k == Keys.Oemtilde) return "Oemtilde";
            return k.ToString();
        }

        public static string KeyName(Keys k)
        {
            if (k == Keys.None) return "";
            if (k >= Keys.D0 && k <= Keys.D9) return ((int)(k - Keys.D0)).ToString();
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return "Num " + (int)(k - Keys.NumPad0);
            if (k == Keys.Oemcomma) return ","; if (k == Keys.OemPeriod) return "."; if (k == Keys.OemOpenBrackets) return "["; if (k == Keys.OemCloseBrackets) return "]";
            if (k == Keys.OemPipe || k == Keys.OemBackslash) return "\\"; if (k == Keys.OemSemicolon) return ";"; if (k == Keys.OemQuotes) return "'"; if (k == Keys.OemQuestion) return "/";
            if (k == Keys.OemMinus) return "-"; if (k == Keys.Oemplus) return "="; if (k == Keys.Oemtilde) return "`";
            if (k == Keys.Add) return "Num +"; if (k == Keys.Subtract) return "Num -"; if (k == Keys.Multiply) return "Num *"; if (k == Keys.Divide) return "Num /"; if (k == Keys.Decimal) return "Num .";
            if (k == Keys.PageUp) return "PgUp"; if (k == Keys.PageDown) return "PgDn"; if (k == Keys.Insert) return "Ins"; if (k == Keys.CapsLock) return "Caps"; if (k == Keys.Space) return "Spasi";
            return k.ToString();
        }

        void Log(string t) { Log(t, false); }
        void Log(string t, bool always)
        {
            if ((!log && !always) || folder == null) return;
            try { File.AppendAllText(Path.Combine(folder, "CarController.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " - " + t + "\r\n"); } catch (Exception) { }
        }

        // ---------------------------------------------------------------- masukan

        void OnKeyDown(object sender, GTA.KeyEventArgs e)
        {
            if (held.Contains(e.Key)) return;
            held.Add(e.Key); pressed.Enqueue(e.Key);
        }

        void OnKeyUp(object sender, GTA.KeyEventArgs e) { held.Remove(e.Key); if (repeatKey == e.Key) repeatKey = Keys.None; }

        void OnCommand(object sender, GTA.ScriptCommandEventArgs e)
        {
            string[] p = (e.Command ?? "").Split(':');
            try
            {
                if (p[0] == "menu") Toggle();
                else if (p[0] == "tombol" && p.Length > 1) pressed.Enqueue((Keys)Enum.Parse(typeof(Keys), p[1], true));
                else if (p[0] == "aksi" && p.Length > 1) { FindTarget(); Do((Act)Enum.Parse(typeof(Act), p[1], true)); }
                else if (p[0] == "senjata" && p.Length > 1) { FindTarget(); sel[(int)Tab.Senjata] = int.Parse(p[1]); carried = Guns.Carried(Player.Character); Tab old = tab; tab = Tab.Senjata; Enter(); tab = old; }
                else if (p[0] == "handling" && p.Length > 1) { FindTarget(); ChooseHandling(int.Parse(p[1])); }
            }
            catch (Exception ex) { Log("Perintah: " + ex.Message); }
        }

        void Say(string t, bool warn)
        {
            Log("Pesan: " + t);
            if (open) { notice = t; noticeWarn = warn; noticeUntil = DateTime.Now.AddSeconds(3); return; }
            if (!toasts) return;
            toastText = t; toastPending = true; toastAt = DateTime.Now;
            if (toast == null) toast = new Painter();
            float sc = UiScale(); string text = t; bool w = warn;
            toast.Request(r => r.RenderToast(sc, text, w));
        }

        void Beep(string name) { if (!sounds || !open) return; try { GTA.Native.Function.Call("PLAY_SOUND_FRONTEND", -1, name); } catch (Exception) { } }

        void Key(Keys k)
        {
            if (log) Log("Tombol: " + k + (open ? " (menu)" : phoneUp ? " (HP)" : ""));
            if (capturing) { Capture(k); return; }
            if (k == menuKey) { Toggle(); return; }
            if (open && Array.IndexOf(MenuNav, k) >= 0) { Navigate(k); return; }
            if (phoneUp) return;                                                 // sedang mengetik di HP
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i] != k || k == Keys.None) continue;
                FindTarget();
                if (target != null) Do((Act)i);
                return;
            }
        }

        // ---------------------------------------------------------------- menu

        int Rows { get { return tab == Tab.Kontrol ? (int)Act.Count : tab == Tab.Handling ? UiText.Presets.Length : tab == Tab.Senjata ? carried.Count + (target == null ? 0 : target.Items.Count) : tab == Tab.Tombol ? (int)Act.Count + 2 : UiText.SettingNames.Length; } }

        void Toggle()
        {
            if (open) { Close(); return; }
            if (InOtherVehicle()) { Log("Menu tidak dibuka: bukan mobil."); return; }                                        // motor, kapal, helikopter: mod ini tidak muncul
            FindTarget();
            if (target == null && OtherVehicleNear()) { Log("Menu tidak dibuka: hanya ada motor, kapal, atau helikopter di dekat Niko."); return; }
            Log("Menu dibuka: " + (target == null ? "tanpa mobil" : target.Name));
            open = true; capturing = false; notice = ""; lastDrawn = ""; nextTarget = DateTime.MinValue;
            if (panel == null) panel = new Painter();
            if (target != null && tab == Tab.Handling) sel[(int)Tab.Handling] = target.Mode;
            Beep("FRONTEND_MENU_SELECT");
        }

        void Close() { Beep("FRONTEND_MENU_BACK"); open = false; capturing = false; repeatKey = Keys.None; }

        void Navigate(Keys k)
        {
            int t = (int)tab;
            if ((k == Keys.Up || k == Keys.Down) && Rows > 0) { sel[t] = (sel[t] + (k == Keys.Down ? 1 : Rows - 1)) % Rows; notice = ""; Beep("FRONTEND_MENU_HIGHLIGHT_DOWN_UP"); StartRepeat(k); }
            else if (k == Keys.Left || k == Keys.Right)
            {
                tab = (Tab)((t + (k == Keys.Right ? 1 : 4)) % 5); notice = "";
                if (tab == Tab.Handling && target != null) sel[(int)tab] = target.Mode;
                Beep("FRONTEND_MENU_HIGHLIGHT_DOWN_UP");
            }
            else if (k == Keys.Return) Enter();
            else if (k == Keys.Delete) { if (tab == Tab.Tombol && sel[t] < (int)Act.Count) { keys[sel[t]] = Keys.None; SaveIni(); Say("Tombol untuk " + UiText.ActNames[sel[t]].ToLowerInvariant() + " dikosongkan.", false); } }
            else Close();
        }

        void StartRepeat(Keys k) { if (repeatKey != k) { repeatKey = k; repeatAt = DateTime.Now.AddMilliseconds(380); } }

        void Enter()
        {
            int i = sel[(int)tab];
            Beep("FRONTEND_MENU_SELECT");
            if (tab == Tab.Kontrol) { if (target == null) Say("Masuk atau dekati mobil dulu.", true); else Do((Act)i); }
            else if (tab == Tab.Handling) ChooseHandling(i);
            else if (tab == Tab.Senjata)
            {
                if (i < carried.Count) StartJob(true, carried[i], null);
                else if (target != null && i - carried.Count < target.Items.Count) { Stored s = target.Items[i - carried.Count]; StartJob(false, s.Type, s); }
                else StartJob(true, 0, null);
            }
            else if (tab == Tab.Tombol)
            {
                if (i <= (int)Act.Count) { capturing = true; notice = ""; }
                else { DefaultKeys.CopyTo(keys, 0); menuKey = Keys.F5; SaveIni(); Say("Semua tombol kembali ke bawaan.", false); }
            }
            else
            {
                if (i == 0) autoCancel = !autoCancel;
                else if (i == 1) toasts = !toasts;
                else if (i == 2) sounds = !sounds;
                else if (i == 3) right = !right;
                else if (i == 4) size = (size + 1) % 3;
                else { autoCancel = toasts = sounds = right = true; size = 1; Say("Pengaturan kembali ke awal.", false); }
                SaveIni();
            }
        }

        void Capture(Keys k)
        {
            if (k == Keys.Escape) { capturing = false; return; }
            int i = sel[(int)Tab.Tombol]; string n = KeyName(k);
            if (Array.IndexOf(MenuNav, k) >= 0) { Say("Tombol itu dipakai untuk menggerakkan menu. Pilih tombol lain.", true); return; }
            if (k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu || k == Keys.LShiftKey || k == Keys.RShiftKey || k == Keys.LControlKey || k == Keys.RControlKey || k == Keys.LMenu || k == Keys.RMenu || k == Keys.LWin || k == Keys.RWin || k == Keys.Tab || (k >= Keys.LButton && k <= Keys.XButton2)) return;
            capturing = false;
            bool isMenu = i == (int)Act.Count; string moved = null;
            if (!isMenu && k == menuKey) { Say(n + " sudah dipakai untuk membuka menu ini.", true); return; }
            for (int j = 0; j < keys.Length; j++) if (keys[j] == k && (isMenu || j != i)) { keys[j] = Keys.None; moved = UiText.ActNames[j]; }
            if (isMenu) menuKey = k; else keys[i] = k;
            SaveIni();
            string what = isMenu ? "buka menu" : UiText.ActNames[i].ToLowerInvariant(), other = OtherMod(k);
            if (moved != null) Say(n + " dipindah ke " + what + ". " + moved + " jadi tanpa tombol.", true);
            else if (other != null) Say(n + " dipasang, tapi juga dipakai " + other + ".", true);
            else if (GameKeys.UsedByGame(k)) Say(n + " dipasang, tapi juga dipakai game untuk hal lain.", true);
            else Say(n + " sekarang untuk " + what + ".", false);
            Beep("FRONTEND_MENU_SELECT");
        }

        string OtherMod(Keys k)
        {
            if (k == ReadModKey("KendaraanPribadi.ini", "TombolDaftar")) return "Kendaraan Pribadi";
            if (k == ReadModKey("DerekMobil.ini", "TombolDerek")) return "Derek Mobil";
            if (k == Keys.F11) return "trainer Liberty's Legacy";
            return null;
        }

        Keys ReadModKey(string file, string name)
        {
            try
            {
                string p = Path.Combine(folder, file);
                if (File.Exists(p)) foreach (string l in File.ReadAllLines(p)) if (l.Trim().StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) return (Keys)Enum.Parse(typeof(Keys), l.Substring(l.IndexOf('=') + 1).Trim(), true);
            }
            catch (Exception) { }
            return Keys.None;
        }

        // ---------------------------------------------------------------- mobil

        Car CarOf(Vehicle v)
        {
            if (!Game.Exists(v)) return null;
            int a = Car.AddressOf(v);
            if (a == 0) return null;
            foreach (Car c in cars) if (c.Addr == a && c.V.Equals(v)) return c;
            if (Mem.I32(a + 0x1304) != 0) return null;                           // hanya mobil
            Car n = new Car(v, a);
            if (!n.IsCar) return null;
            cars.Add(n);
            if (store != null && n.HasTrunk)
            {
                TrunkRecord r = store.Match(n.ModelHash, v.Position);
                if (r != null) { r.Owner = n; n.Record = r; foreach (Stored s in r.Items) n.Items.Add(new Stored { Type = s.Type, Ammo = s.Ammo }); }
            }
            return n;
        }

        // Niko naik kendaraan yang bukan mobil?
        bool InOtherVehicle()
        {
            Ped me = Player.Character;
            if (!Game.Exists(me) || !me.isInVehicle()) return false;
            Vehicle v = me.CurrentVehicle;
            return Game.Exists(v) && Mem.I32(Car.AddressOf(v) + 0x1304) != 0;
        }

        // jalan kaki di dekat motor, kapal, atau helikopter (dipakai kalau tidak ada mobil di dekat Niko)
        bool OtherVehicleNear()
        {
            Ped me = Player.Character;
            if (!Game.Exists(me) || me.isInVehicle()) return false;
            foreach (Vehicle v in World.GetVehicles(me.Position, 7f)) if (Game.Exists(v) && Mem.I32(Car.AddressOf(v) + 0x1304) != 0) return true;
            return false;
        }

        void FindTarget()
        {
            nextTarget = DateTime.Now.AddMilliseconds(250);
            Ped me = Player.Character;
            if (!Game.Exists(me)) { target = null; return; }
            if (me.isSittingInVehicle()) { target = CarOf(me.CurrentVehicle); return; }
            Vehicle best = null; float bd = 7f;
            foreach (Vehicle v in World.GetVehicles(me.Position, 8f))
            {
                if (!Game.Exists(v) || !v.isAlive || Mem.I32(Car.AddressOf(v) + 0x1304) != 0) continue;
                Ped driver = v.GetPedOnSeat(VehicleSeat.Driver);
                if (Game.Exists(driver)) continue;                               // mobil orang lain yang sedang dikendarai
                float d = v.Position.DistanceTo(me.Position);
                if (target != null && v.Equals(target.V)) d -= 2.5f;             // tetap di mobil yang sama kalau dua mobil berdekatan
                if (d < bd) { bd = d; best = v; }
            }
            target = best == null ? null : CarOf(best);
        }

        void Do(Act a)
        {
            if (target == null || !target.Alive) return;
            int i = (int)a; string n = UiText.ActNames[i];
            if (a == Act.Senjata) { QuickTrunk(); return; }
            if (i < 6)
            {
                Part p = target.DoorState(i);
                if (p == Part.None) { Say(target.Name + " tidak punya " + n.ToLowerInvariant() + ".", true); return; }
                if (p == Part.Broken) { Say(n + " sudah lepas.", true); return; }
                Say(n + (target.ToggleDoor(i) ? " dibuka" : " ditutup"), false);
            }
            else if (i < 10)
            {
                Part p = target.WindowState(i - 6);
                if (p == Part.None) { Say(n + " tidak bisa dibuka di mobil ini.", true); return; }
                if (p == Part.Broken) { Say(n + " sudah pecah.", true); return; }
                Say(n + (target.ToggleWindow(i - 6) ? " dibuka" : " ditutup"), false);
            }
            else
            {
                int s = i - 9;
                if (s < 3 && !SignalPatch.Ready) { Say("Sein kiri/kanan tidak tersedia di versi game ini.", true); return; }
                bool on = target.Signal != s;
                if (on && s < 3) foreach (Car c in cars) if (c != target && (c.Signal == 1 || c.Signal == 2)) c.SetSignal(0);
                target.SetSignal(on ? s : 0);
                PatchSignals();
                Say(n + (on ? " nyala" : " mati"), false);
            }
        }

        // ---------------------------------------------------------------- senjata di bagasi

        // tombol cepat: memegang senjata = simpan, tangan kosong = ambil yang terakhir disimpan
        void QuickTrunk()
        {
            int t = (int)Player.Character.Weapons.CurrentType;
            if (Guns.Known(t)) StartJob(true, t, null);
            else if (t != 0) Say("Kosongkan tangan Niko dulu.", true);              // HP atau benda lain
            else if (target.Items.Count > 0) { Stored s = target.Items[target.Items.Count - 1]; StartJob(false, s.Type, s); }
            else StartJob(true, 0, null);
        }

        void StartJob(bool put, int type, Stored item)
        {
            Ped me = Player.Character;
            if (job != null) { Log("Gerakan sebelumnya belum selesai."); return; }
            if (store == null) return;
            if (target == null || !target.Alive) { Say("Dekati mobil dulu.", true); return; }
            if (!target.HasTrunk) { Say(target.Name + " tidak punya bagasi.", true); return; }
            if (me.isInVehicle()) { Say("Turun dulu, lalu berdiri di dekat bagasi.", true); return; }
            if (!target.NearTrunk(me.Position)) { Say("Berdiri di dekat bagasi, di " + (target.TrunkInFront ? "depan" : "belakang") + " mobil.", true); return; }
            if (put && type == 0) { Say("Bagasi kosong dan Niko tidak memegang senjata.", true); return; }
            if (put && target.Items.Count >= Guns.Capacity) { Say("Bagasi penuh (" + Guns.Capacity + " senjata).", true); return; }
            if (!put && me.Weapons.FromType((Weapon)type).isPresent) { Say("Niko sudah membawa " + Guns.Name(type) + ".", true); return; }
            string why = target.V.Speed > 1f ? "Tunggu mobilnya berhenti dulu." : me.isRagdoll || !me.isAliveAndWell || !Player.CanControlCharacter ? "Niko sedang tidak bisa bergerak." : "";
            if (why.Length > 0) { Say(why, true); return; }
            job = new TrunkJob(target, Player, me, put, type, item);
        }

        void RunJob()
        {
            if (job == null) return;
            bool more;
            try { more = job.Step(); } catch (Exception) { job.Stop(); job = null; throw; }
            if (job.Changed) { job.Changed = false; Keep(job.Car); nextCarried = DateTime.MinValue; }
            if (job.Message.Length > 0) { Say(job.Message, job.Warn); job.Message = ""; }
            if (!more) job = null;
        }

        // salin isi bagasi mobil ini ke catatan di disk
        void Keep(Car c)
        {
            if (store == null) return;
            if (c.Record == null) { c.Record = new TrunkRecord { Model = c.ModelHash, Owner = c }; store.Records.Add(c.Record); }
            store.Records.Remove(c.Record); store.Records.Add(c.Record);         // yang terakhir dipakai di urutan akhir
            c.Record.Pos = c.V.Position; c.Record.Items = new List<Stored>(c.Items);
            if (c.Items.Count == 0) { store.Records.Remove(c.Record); c.Record = null; }
            try { store.Save(); } catch (Exception ex) { Log("Isi bagasi tidak bisa disimpan: " + ex.Message, true); }
        }

        // mobilnya hilang atau hancur
        void Forget(Car c)
        {
            c.ClearObjects(); c.Release();
            if (c.Record == null) return;
            bool wreck = false;
            try { wreck = Game.Exists(c.V); } catch (Exception) { }
            if (wreck) { c.Items.Clear(); c.Record.Items.Clear(); Say(c.Name + " hancur, senjata di bagasinya hilang.", true); try { store.Save(); } catch (Exception) { } }
            else c.Record.Owner = null;                                          // hanya tidak terlihat lagi; isinya tetap tercatat
        }

        void SaveTrunkPositions()
        {
            if (DateTime.Now < nextTrunkSave) return;
            nextTrunkSave = DateTime.Now.AddSeconds(5);
            foreach (Car c in cars) if (c.Record != null && c.V.Speed < 0.5f && c.Record.Pos.DistanceTo(c.V.Position) > 1.5f) { Keep(c); return; }
        }

        // hanya satu mobil yang bisa memakai sein kiri/kanan (hazard tidak perlu dilewatkan)
        void PatchSignals()
        {
            int a = 0;
            foreach (Car c in cars) if (c.Signal == 1 || c.Signal == 2) a = c.Addr;
            SignalPatch.Set(a);
        }

        void ChooseHandling(int mode)
        {
            if (target == null || !target.Alive) { Say("Masuk atau dekati mobil dulu.", true); return; }
            if (mode < 0 || mode >= UiText.Presets.Length) return;
            if (!target.SetMode(mode)) { Say("Mode handling hanya untuk mobil.", true); return; }
            Say("Handling " + UiText.Presets[mode].Name + " aktif untuk " + target.Name + ".", false);
        }

        // ---------------------------------------------------------------- tiap frame

        void OnTick(object sender, EventArgs e)
        {
            try { Step(); }
            catch (Exception ex) { Log("Error: " + ex, true); if (job != null) { job.Stop(); job = null; } if (open) { open = false; capturing = false; } }
        }

        void Step()
        {
            DateTime now = DateTime.Now;
            float dt = Math.Min(0.1f, (float)(now - lastFrame).TotalSeconds); lastFrame = now;

            for (int i = held.Count - 1; i >= 0; i--) if (!Game.isKeyPressed(held[i])) { if (repeatKey == held[i]) repeatKey = Keys.None; held.RemoveAt(i); }
            bool paused = GTA.Native.Function.Call<bool>("IS_PAUSE_MENU_ACTIVE");
            if (paused) { pressed.Clear(); if (open) { open = false; capturing = false; } }
            if (open && InOtherVehicle()) { open = false; capturing = false; repeatKey = Keys.None; }
            if (now >= nextPhone) { nextPhone = now.AddMilliseconds(200); phoneUp = PhoneIsUp(); }
            while (pressed.Count > 0) Key(pressed.Dequeue());
            if (open && !capturing && repeatKey != Keys.None && now >= repeatAt) { repeatAt = now.AddMilliseconds(85); Navigate(repeatKey); }
            BlockGameKeys(paused);

            RunJob(); SaveTrunkPositions();
            Vector3 at = Player.Character.Position;
            for (int i = cars.Count - 1; i >= 0; i--)
            {
                Car c = cars[i];
                if (!c.Alive) { cars.RemoveAt(i); if (target == c) target = null; PatchSignals(); Forget(c); continue; }
                c.Keep = c.Record != null && store.Records.IndexOf(c.Record) >= store.Records.Count - MaxHeld;
                if (c.DoorNote.Length > 0) { Log(c.DoorNote); c.DoorNote = ""; }
                if (c.Update(dt, autoCancel, at)) PatchSignals();
                if (c != target && c.IsIdle) cars.RemoveAt(i);
            }
            if (now >= nextTarget && (open || (store != null && store.Records.Exists(r => r.Owner == null && r.Pos.DistanceTo(at) < 12f)))) FindTarget();
            if (open && now >= nextCarried) { nextCarried = now.AddMilliseconds(400); carried = Guns.Carried(Player.Character); int rows = carried.Count + (target == null ? 0 : target.Items.Count); if (sel[(int)Tab.Senjata] >= rows) sel[(int)Tab.Senjata] = Math.Max(0, rows - 1); }
            if (notice.Length > 0 && now > noticeUntil) notice = "";

            float goal = open ? 1f : 0f;
            shown = goal > shown ? Math.Min(goal, shown + dt / 0.14f) : Math.Max(goal, shown - dt / 0.12f);
            if (!open && shown <= 0f && panel != null && lastDrawn.Length > 0) { panel.Free(); lastDrawn = ""; }
            if (open && now >= nextModel) { nextModel = now.AddMilliseconds(30); Paint(); }
        }

        // HP: panah dan angka dipakai HP, jadi tombol aksi diabaikan selama HP di tangan
        bool PhoneIsUp()
        {
            try { return GTA.Native.Function.Call<int>("GET_NUMBER_OF_INSTANCES_OF_STREAMED_SCRIPT", "spcellphonemain") > 0; } catch (Exception) { return false; }
        }

        // 0 normal, 1 navigasi menu, 2 semua tombol (merekam tombol baru)
        void BlockGameKeys(bool paused)
        {
            int want = paused ? 0 : capturing ? 2 : open ? 1 : 0;
            if (want == blocked) return;
            if (want < blocked && !paused && held.Count > 0) return;             // tunggu tombol dilepas supaya game tidak ikut bereaksi
            if (want == 0) GameKeys.Restore(); else GameKeys.Block(want == 2);
            blocked = want;
        }

        float UiScale() { return (float)Game.Resolution.Height / 1080f * (size == 0 ? 0.95f : size == 2 ? 1.28f : 1.12f); }

        void Paint()
        {
            UiModel m = new UiModel();
            m.Scale = UiScale(); m.Tab = tab; m.Sel = sel[(int)tab]; m.Capturing = capturing; m.Notice = notice; m.NoticeIsWarning = noticeWarn; m.MenuKey = KeyName(menuKey);
            for (int i = 0; i < keys.Length; i++) m.Keys[i] = KeyName(keys[i]);
            m.SettingOn = new bool[] { autoCancel, toasts, sounds }; m.SettingValues = new string[] { "", "", "", right ? "Kanan" : "Kiri", SizeNames[size], "" };
            if (target != null && target.Alive)
            {
                m.HasCar = true; m.CarName = target.Name; m.Handling = target.Mode; m.HandlingAvailable = target.IsCar;
                for (int i = 0; i < 6; i++) m.Parts[i] = target.DoorState(i);
                for (int i = 0; i < 4; i++) m.Parts[6 + i] = target.WindowState(i);
                for (int i = 1; i <= 3; i++) m.Parts[9 + i] = target.Signal == i ? Part.On : Part.Off;
                if (!SignalPatch.Ready) m.Parts[10] = m.Parts[11] = Part.None;
                m.EngineRear = target.RearEngine; m.HasTrunk = target.HasTrunk; m.TrunkInFront = target.TrunkInFront;
                foreach (Stored s in target.Items) m.InTrunk.Add(new UiGun(Guns.Name(s.Type), Guns.HasAmmo(s.Type) ? s.Ammo : -1));
                m.Parts[(int)Act.Senjata] = !target.HasTrunk ? Part.None : target.Items.Count > 0 ? Part.On : Part.Off;
                bool lit = target.Signal != 0 && target.Lit;
                m.BlinkLeft = lit && target.Signal != 2; m.BlinkRight = lit && target.Signal != 1;
            }
            foreach (int w in carried) m.Carried.Add(new UiGun(Guns.Name(w), Guns.HasAmmo(w) ? Player.Character.Weapons.FromType((Weapon)w).Ammo : -1));
            m.TrunkCapacity = Guns.Capacity;
            string sig = m.Scale + "|" + m.Tab + "|" + m.Sel + "|" + m.Capturing + "|" + m.Notice + "|" + m.MenuKey + "|" + m.HasCar + m.CarName + m.Handling + m.HandlingAvailable + (m.Tab == Tab.Kontrol ? "" + m.BlinkLeft + m.BlinkRight : "")
                + "|" + string.Join(",", m.Keys) + "|" + string.Join(",", Array.ConvertAll(m.Parts, p => ((int)p).ToString())) + "|" + autoCancel + toasts + sounds + right + size + m.EngineRear + m.HasTrunk + "|" + string.Join(",", m.Carried.ConvertAll(g => g.Name + g.Ammo).ToArray()) + "|" + string.Join(",", m.InTrunk.ConvertAll(g => g.Name + g.Ammo).ToArray());
            if (sig == lastDrawn) return;
            lastDrawn = sig;
            panel.Request(r => r.Render(m));
        }

        void OnDraw(object sender, GraphicsEventArgs e)
        {
            try
            {
                int sw = Game.Resolution.Width, sh = Game.Resolution.Height;
                if (panel != null && shown > 0f)
                {
                    panel.Upload();
                    if (panel.Tex != null)
                    {
                        float t = 1f - (1f - shown) * (1f - shown), slide = (1f - t) * 30f * (right ? 1f : -1f);
                        float x = right ? sw - panel.W - 10 + slide : 10 + slide, y = right ? (sh - panel.H) / 2 : 12;
                        e.Graphics.Scaling = FontScaling.Pixel;
                        e.Graphics.DrawSprite(panel.Tex, new System.Drawing.RectangleF((float)Math.Round(x), (float)Math.Round(y), panel.W, panel.H), System.Drawing.Color.FromArgb((int)(255 * t), 255, 255, 255));
                    }
                    if (panel.Error != null) { Log("Gambar: " + panel.Error, true); panel.Error = null; }
                }
                if (toast != null)
                {
                    toast.Upload();
                    double age = (DateTime.Now - toastAt).TotalSeconds;
                    if (toast.Tex != null && age < 2.4)
                    {
                        float a = (float)Math.Min(1.0, Math.Min(age / 0.12, (2.4 - age) / 0.35));
                        e.Graphics.Scaling = FontScaling.Pixel;
                        e.Graphics.DrawSprite(toast.Tex, new System.Drawing.RectangleF((sw - toast.W) / 2, (float)Math.Round(sh * 0.84f), toast.W, toast.H), System.Drawing.Color.FromArgb((int)(255 * Math.Max(0f, a)), 255, 255, 255));
                    }
                    else if (toast.Tex != null && toastPending && age > 2.6) { toastPending = false; toast.Free(); }
                }
            }
            catch (Exception ex) { Log("Gambar: " + ex.Message, true); }
        }
    }
}
