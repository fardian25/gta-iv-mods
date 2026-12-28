// CarControllerSenjata.cs - menyimpan senjata Niko di bagasi mobil.
//
// Letak bagasi mengikuti mesin: mesin depan = bagasi belakang, mesin tengah/belakang = bagasi depan.
// Senjata di bagasi adalah objek sungguhan yang ditempel ke mobil; terlihat selama bagasinya terbuka.
// Isi bagasi disimpan di scripts\CarController.senjata.txt supaya tetap ada setelah game ditutup:
// mobil dikenali dari modelnya dan tempat terakhirnya diparkir.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GTA;

namespace CarControllerMod
{
    static class Guns
    {
        public const int Capacity = 6;

        static readonly Dictionary<int, string> names = new Dictionary<int, string>
        {
            { 1, "Tongkat bisbol" }, { 2, "Stik biliar" }, { 3, "Pisau" }, { 4, "Granat" }, { 5, "Molotov" }, { 7, "Pistol Glock" }, { 9, "Desert Eagle" },
            { 10, "Shotgun pompa" }, { 11, "Shotgun Baretta" }, { 12, "Micro Uzi" }, { 13, "MP5" }, { 14, "AK-47" }, { 15, "M4" },
            { 16, "Sniper PSG-1" }, { 17, "Sniper M40A1" }, { 18, "Peluncur roket" }
        };

        public static bool Known(int type) { return names.ContainsKey(type); }
        public static string Name(int type) { string s; return names.TryGetValue(type, out s) ? s : "Senjata " + type; }
        public static bool HasAmmo(int type) { return type > 3; }

        public static int ModelHash(int type)
        {
            GTA.Native.Pointer p = new GTA.Native.Pointer(typeof(int));
            GTA.Native.Function.Call("GET_WEAPONTYPE_MODEL", type, p);
            return (int)p.Value;
        }

        // Slot senjata: dua senjata di slot yang sama tidak bisa dibawa bersamaan.
        // Jangan memakai Weapons.inSlot(): di ScriptHookDotNet 1.7.1.8 bisa mematikan skrip (AccessViolationException).
        static readonly int[][] slots = { new int[] { 1, 2, 3 }, new int[] { 7, 9 }, new int[] { 10, 11 }, new int[] { 12, 13 }, new int[] { 14, 15 }, new int[] { 16, 17 }, new int[] { 18 }, new int[] { 4, 5 } };

        public static bool Has(Ped ped, int type) { return GTA.Native.Function.Call<bool>("HAS_CHAR_GOT_WEAPON", ped, type); }

        // senjata yang sedang dibawa, urut slot
        public static List<int> Carried(Ped ped)
        {
            List<int> r = new List<int>();
            foreach (int[] s in slots) foreach (int t in s) if (Has(ped, t)) r.Add(t);
            return r;
        }

        // senjata lain yang dibawa di slot yang sama, 0 = tidak ada
        public static int Rival(Ped ped, int type)
        {
            foreach (int[] s in slots) if (Array.IndexOf(s, type) >= 0) foreach (int t in s) if (t != type && Has(ped, t)) return t;
            return 0;
        }
    }

    class Stored
    {
        public int Type, Ammo;
        public GTA.Object Obj;
        public int Slot = -1;                                                    // urutan tempat objeknya sekarang
    }

    // satu catatan di CarController.senjata.txt
    class TrunkRecord
    {
        public int Model; public Vector3 Pos; public List<Stored> Items = new List<Stored>();
        public Car Owner;                                                        // null = mobilnya belum ditemukan di dunia game
    }

    class TrunkStore
    {
        const int MaxRecords = 12;
        readonly string path; readonly Action<string> log;
        public readonly List<TrunkRecord> Records = new List<TrunkRecord>();

        public TrunkStore(string path, Action<string> log) { this.path = path; this.log = log; Load(); }

        void Load()
        {
            if (!File.Exists(path)) return;
            CultureInfo c = CultureInfo.InvariantCulture;
            foreach (string raw in File.ReadAllLines(path))
            {
                string l = raw.Trim();
                if (l.Length == 0 || l[0] == ';') continue;
                try
                {
                    string[] p = l.Split('|'); TrunkRecord r = new TrunkRecord();
                    r.Model = int.Parse(p[0], c); r.Pos = new Vector3(float.Parse(p[1], c), float.Parse(p[2], c), float.Parse(p[3], c));
                    foreach (string s in p[4].Split(','))
                    {
                        string[] q = s.Split(':'); Stored w = new Stored { Type = int.Parse(q[0], c), Ammo = int.Parse(q[1], c) };
                        if (Guns.Known(w.Type) && r.Items.Count < Guns.Capacity) r.Items.Add(w);
                    }
                    if (r.Items.Count > 0) Records.Add(r);
                }
                catch (Exception) { log("Baris isi bagasi dilewati: " + l); }
            }
        }

        public void Save()
        {
            Records.RemoveAll(r => r.Items.Count == 0);
            while (Records.Count > MaxRecords)
            {
                int i = Records.FindIndex(r => r.Owner == null);
                if (i < 0) break;
                Records.RemoveAt(i);
            }
            CultureInfo c = CultureInfo.InvariantCulture; StringBuilder b = new StringBuilder();
            b.AppendLine("; Isi bagasi (Car Controller): model|x|y|z|jenis senjata:peluru,...  Ditulis otomatis, tidak perlu diubah.");
            foreach (TrunkRecord r in Records)
                b.AppendLine(r.Model.ToString(c) + "|" + r.Pos.X.ToString("0.0", c) + "|" + r.Pos.Y.ToString("0.0", c) + "|" + r.Pos.Z.ToString("0.0", c) + "|"
                    + string.Join(",", r.Items.ConvertAll(w => w.Type.ToString(c) + ":" + w.Ammo.ToString(c)).ToArray()));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, b.ToString());
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        // mobil yang baru terlihat: apakah ini mobil yang dulu diisi senjata?
        public TrunkRecord Match(int model, Vector3 pos)
        {
            TrunkRecord best = null; float bd = 5f;
            foreach (TrunkRecord r in Records)
            {
                if (r.Owner != null || r.Model != model) continue;
                float d = r.Pos.DistanceTo(pos);
                if (d < bd) { bd = d; best = r; }
            }
            return best;
        }
    }

    // gerakan Niko menyimpan / mengambil satu senjata
    class TrunkJob
    {
        enum Phase { Walk, Open, Act, Show }

        const string Anims = "pickup_object";
        public readonly Car Car; readonly bool store; readonly int type; readonly Stored item; readonly Ped me; readonly Player player;
        Phase phase = Phase.Walk; DateTime since = DateTime.Now; bool opened, moved, walking;
        public string Message = ""; public bool Warn;                            // pesan setelah senjatanya berpindah
        public bool Changed;

        public TrunkJob(Car car, Player player, Ped me, bool store, int type, Stored item)
        {
            Car = car; this.player = player; this.me = me; this.store = store; this.type = type; this.item = item;
            GTA.Native.Function.Call("REQUEST_ANIMS", Anims);
            GTA.Native.Function.Call("REQUEST_MODEL", Guns.ModelHash(type));
            player.CanControlCharacter = false;
            me.Weapons.Select(store ? (Weapon)type : Weapon.Unarmed);
        }

        double Age { get { return (DateTime.Now - since).TotalSeconds; } }
        void Go(Phase p) { phase = p; since = DateTime.Now; }

        public void Stop() { try { player.CanControlCharacter = true; } catch (Exception) { } }

        // false = selesai (Stop sudah dipanggil)
        public bool Step()
        {
            if (!Game.Exists(me) || !me.isAliveAndWell || me.isInVehicle() || !Car.Alive || me.isRagdoll || Car.V.Speed > 1.5f) { Stop(); return false; }
            if (phase == Phase.Walk)
            {
                Vector3 spot = Car.TrunkSpot(); float h = Car.TrunkHeading();
                if (!walking) { walking = true; GTA.Native.Function.Call("TASK_CHAR_SLIDE_TO_COORD", me, spot.X, spot.Y, spot.Z, h, 1.0f); }
                float dx = me.Position.X - spot.X, dy = me.Position.Y - spot.Y, dh = Math.Abs(Car.Wrap(me.Heading - h));
                bool there = dx * dx + dy * dy < 0.04f && dh < 12f;
                if (!there && Age < 2.5) return true;
                if (!there) me.Heading = h;
                opened = Car.OpenTrunk();
                Go(Phase.Open);
                return true;
            }
            if (phase == Phase.Open)
            {
                if (Age < (opened ? 0.5 : 0.1)) return true;
                if (!GTA.Native.Function.Call<bool>("HAVE_ANIMS_LOADED", Anims) && Age < 2.0) return true;
                GTA.Native.Function.Call("TASK_PLAY_ANIM", me, store ? "putdown_med" : "pickup_med", Anims, 8f, 0, 0, 0, 0, -1);
                Go(Phase.Act);
                return true;
            }
            if (phase == Phase.Act)
            {
                if (!moved && Age >= 0.45) { moved = true; Move(); }
                if (Age < 0.98) return true;
                Stop();                                                          // senjata sudah berpindah, Niko boleh bergerak lagi
                if (!opened) return false;
                Go(Phase.Show);
                return true;
            }
            if (Age < 1.3) return true;
            Car.CloseTrunk();
            return false;
        }

        void Move()
        {
            GTA.value.Weapon w = me.Weapons.FromType((Weapon)type);
            if (store)
            {
                if (!w.isPresent || Car.Items.Count >= Guns.Capacity) { Message = "Senjatanya tidak jadi disimpan."; Warn = true; return; }
                Car.Items.Add(new Stored { Type = type, Ammo = Guns.HasAmmo(type) ? w.Ammo : 1 });
                w.Remove();
                me.Weapons.Select(Weapon.Unarmed);
                Message = Guns.Name(type) + " disimpan di bagasi";
            }
            else
            {
                if (!Car.Items.Contains(item)) return;
                // slot yang sama sudah berisi senjata lain: tukar, supaya tidak ada yang hilang
                int ot = Guns.Rival(me, type); string swap = "";
                Car.DropItem(item);
                if (ot != 0)
                {
                    GTA.value.Weapon old = me.Weapons.FromType((Weapon)ot);
                    Car.Items.Add(new Stored { Type = ot, Ammo = Guns.HasAmmo(ot) ? old.Ammo : 1 });
                    old.Remove(); swap = ", " + Guns.Name(ot) + " masuk bagasi";
                }
                GTA.Native.Function.Call("GIVE_WEAPON_TO_CHAR", me, type, Math.Max(1, item.Ammo), false);
                me.Weapons.FromType((Weapon)type).Ammo = Math.Max(1, item.Ammo);
                me.Weapons.Select((Weapon)type);
                Message = Guns.Name(type) + " diambil" + swap;
            }
            Changed = true;
        }
    }
}
