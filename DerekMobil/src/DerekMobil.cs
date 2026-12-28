// DerekMobil.cs - script ScriptHookDotNet untuk GTA IV Complete Edition
//
// Truk Flatbed bisa dipakai sebagai truk derek:
//  - Setir Flatbed, mundurkan sampai bak belakangnya dekat mobil kosong, berhenti,
//    lalu tekan F10: mobil ditarik naik ke atas bak.
//  - Tekan F10 lagi saat truk berhenti: mobil diturunkan di belakang truk.
// Mobil di atas bak menempel kaku (tidak bisa jatuh). Truk dan mobil yang sedang
// diangkut tidak hilang (despawn) walaupun Niko turun dan pergi.
// Mobil yang memang sudah dipegang script lain (mobil LVS, kendaraan pribadi F9)
// tetap dipegang setelah diturunkan.
//
// Pengaturan: DerekMobil.ini di folder yang sama (boleh dihapus, ada nilai bawaan).
//
// Dipasang sudah dikompilasi (scripts\DerekMobil.net.dll) supaya game tidak perlu
// mengompilasi file .cs saat mulai; file ini hanya sumbernya.
//
// Ukuran bak Flatbed diukur di game (16-12-2026): permukaan bak ada di z = 1,06
// (koordinat lokal truk) di atas titik asal truk, ditambah tinggi titik asal mobil
// dari tanah; mobil diletakkan di y = -2,65 (tengah bak).

using System;
using System.IO;
using System.Collections.Generic;
using GTA;

public class DerekMobil : Script
{
    // Script lain bisa memicu tombol derek dengan SendScriptCommand(GuidDerek, "tombol").
    public static readonly Guid GuidDerek = new Guid("6f3c1d2e-8b4a-4c5e-9a1f-2d7e0b9c4a11");

    class TruckType { public float BedY; public float BedZ; public float MaxLength; }

    class Load
    {
        public Vehicle Truck, Car;
        public bool CarWasHeld, TruckWasHeld;
        public float RideHeight;           // tinggi titik asal mobil dari tanah
        public float CarFront, CarRear;    // jarak titik asal mobil ke ujung depan / belakang
        public Vector3 Start, Mid, End;    // posisi lokal (terhadap truk) untuk animasi
        public float StartRot;             // putaran awal mobil terhadap truk (radian)
        public bool Animating, Unloading;
        public DateTime AnimStart;
    }

    readonly List<Load> loads = new List<Load>();
    readonly Dictionary<int, TruckType> truckTypes = new Dictionary<int, TruckType>();
    readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> trucks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    System.Windows.Forms.Keys towKey;
    float searchDistance, maxSpeed, animSeconds;
    bool showMessages, showHints, logEnabled;
    string logPath;

    DateTime lastKey = DateTime.MinValue, nextScan = DateTime.MinValue;
    Vehicle lastTruck; Vehicle lastHintCar;

    public DerekMobil()
    {
        try { ReadIni(); } catch (Exception) { values.Clear(); trucks.Clear(); }
        towKey = ParseEnum<System.Windows.Forms.Keys>(Get("TombolDerek", "F10"), System.Windows.Forms.Keys.F10);
        searchDistance = Clamp(GetFloat("JarakCari", 7f), 2f, 15f);
        maxSpeed = Clamp(GetFloat("KecepatanMaks", 1.0f), 0.2f, 5f);
        animSeconds = Clamp(GetFloat("LamaAnimasi", 4f), 0.5f, 15f);
        showMessages = GetBool("TampilkanPesan", true);
        showHints = GetBool("TampilkanPetunjuk", true);
        logEnabled = GetBool("Log", false);
        if (trucks.Count == 0) trucks["flatbed"] = "-2.65, 1.06, 6.2";
        foreach (KeyValuePair<string, string> kv in trucks)
        {
            string[] parts = kv.Value.Split(',');
            TruckType tt = new TruckType();
            tt.BedY = parts.Length > 0 ? ParseF(parts[0], -2.65f) : -2.65f;
            tt.BedZ = parts.Length > 1 ? ParseF(parts[1], 1.06f) : 1.06f;
            tt.MaxLength = parts.Length > 2 ? ParseF(parts[2], 6.2f) : 6.2f;
            try { truckTypes[new Model(kv.Key).Hash] = tt; } catch (Exception) { }
        }
        Log("Mulai. Tombol=" + towKey + ", truk=" + string.Join(",", new List<string>(trucks.Keys).ToArray()));

        GUID = GuidDerek;
        Interval = 0;
        this.Tick += new EventHandler(OnTick);
        this.KeyDown += new GTA.KeyEventHandler(OnKeyDown);
        this.ScriptCommand += new GTA.ScriptCommandEventHandler(OnScriptCommand);
    }

    // ---------------------------------------------------------------- pengaturan

    void ReadIni()
    {
        string folder = null;
        try { if (Filename != null && Filename.Length > 0) folder = Path.GetDirectoryName(Path.GetFullPath(Filename)); } catch (Exception) { }
        if (folder == null || !File.Exists(Path.Combine(folder, "DerekMobil.ini"))) folder = Path.Combine(Environment.CurrentDirectory, "scripts");
        logPath = Path.Combine(folder, "DerekMobil.log");
        string path = Path.Combine(folder, "DerekMobil.ini");
        if (!File.Exists(path)) return;
        string section = "";
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
            if (line.StartsWith("[") && line.EndsWith("]")) { section = line.Substring(1, line.Length - 2).Trim(); continue; }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
            if (section.Equals("TRUK", StringComparison.OrdinalIgnoreCase)) trucks[k] = v;
            else values[k] = v;
        }
    }

    string Get(string name, string fallback) { string v; return values.TryGetValue(name, out v) ? v : fallback; }

    bool GetBool(string name, bool fallback)
    {
        string v = Get(name, "").Trim().ToLowerInvariant();
        if (v == "true" || v == "1" || v == "ya" || v == "yes" || v == "on") return true;
        if (v == "false" || v == "0" || v == "tidak" || v == "no" || v == "off") return false;
        return fallback;
    }

    float GetFloat(string name, float fallback) { return ParseF(Get(name, ""), fallback); }

    static float ParseF(string s, float fallback)
    {
        float f;
        return float.TryParse((s ?? "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) ? f : fallback;
    }

    static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }

    static T ParseEnum<T>(string text, T fallback) where T : struct
    {
        if (text == null || text.Trim().Length == 0) return fallback;
        try { return (T)Enum.Parse(typeof(T), text.Trim(), true); }
        catch (Exception) { return fallback; }
    }

    void Say(string text) { Log("Pesan: " + text); if (showMessages) Game.DisplayText(text, 4500); }

    void Log(string text)
    {
        if (!logEnabled || logPath == null) return;
        try { File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " - " + text + "\r\n"); } catch (Exception) { }
    }

    // ---------------------------------------------------------------- bantuan

    TruckType TypeOf(Vehicle v)
    {
        if (!Game.Exists(v)) return null;
        TruckType tt;
        return truckTypes.TryGetValue(v.Model.Hash, out tt) ? tt : null;
    }

    Load LoadOfTruck(Vehicle truck)
    {
        foreach (Load l in loads) if (l.Truck != null && l.Truck.Equals(truck)) return l;
        return null;
    }

    bool IsLoaded(Vehicle car)
    {
        foreach (Load l in loads) if (l.Car != null && l.Car.Equals(car)) return true;
        return false;
    }

    static void Dims(Vehicle v, out Vector3 mn, out Vector3 mx)
    {
        mn = new Vector3(); mx = new Vector3();
        try { v.Model.GetDimensions(ref mn, ref mx); } catch (Exception) { }
        if (mx.Y - mn.Y < 0.5f) { mn = new Vector3(-1f, -2.3f, -0.7f); mx = new Vector3(1f, 2.3f, 0.7f); }
    }

    static float TruckRear(Vehicle truck)
    {
        Vector3 mn, mx; Dims(truck, out mn, out mx);
        return mn.Y;
    }

    bool Occupied(Vehicle car)
    {
        if (!car.isSeatFree(VehicleSeat.Driver)) return true;
        VehicleSeat[] seats = { VehicleSeat.RightFront, VehicleSeat.LeftRear, VehicleSeat.RightRear };
        for (int i = 0; i < seats.Length && i < car.PassengerSeats; i++)
            if (!car.isSeatFree(seats[i])) return true;
        return false;
    }

    // mobil kosong terdekat di belakang bak truk (null = tidak ada); reason diisi kalau ada mobil tapi tidak bisa
    Vehicle FindCar(Vehicle truck, TruckType tt, out string reason)
    {
        reason = null;
        float rear = TruckRear(truck);
        Vector3 center = truck.GetOffsetPosition(new Vector3(0f, rear - searchDistance * 0.5f, 0f));
        Vehicle best = null; float bestGap = float.MaxValue; string bestReason = null; float reasonGap = float.MaxValue;
        foreach (Vehicle v in World.GetVehicles(center, searchDistance * 0.5f + 3f))
        {
            if (!Game.Exists(v) || v.Equals(truck) || IsLoaded(v)) continue;
            Vector3 o = truck.GetOffset(v.Position);
            float gap = rear - o.Y;                       // jarak dari ujung belakang truk ke titik asal mobil
            if (gap < -1.0f || gap > searchDistance || Math.Abs(o.X) > 3.0f || Math.Abs(o.Z) > 3.0f) continue;
            string why = null;
            Model m = v.Model;
            Vector3 mn, mx; Dims(v, out mn, out mx);
            if (m.isHelicopter || m.isBoat || m.isTrain) why = "Kendaraan itu tidak bisa diderek.";
            else if (mx.Y - mn.Y > tt.MaxLength) why = "Kendaraan itu terlalu besar untuk truk ini.";
            else if (Occupied(v)) why = "Mobil itu masih ada orangnya.";
            else if (TypeOf(v) != null) why = "Truk derek tidak bisa mengangkut truk derek lain.";
            else { try { if (GTA.Native.Function.Call<bool>("IS_CAR_ATTACHED", v)) why = "Mobil itu sedang menempel ke kendaraan lain."; } catch (Exception) { } }
            if (why != null) { if (gap < reasonGap) { reasonGap = gap; bestReason = why; } continue; }
            if (gap < bestGap) { bestGap = gap; best = v; }
        }
        if (best == null) reason = bestReason;
        return best;
    }

    void Attach(Load l, Vector3 o, float rotZ)
    {
        GTA.Native.Function.Call("ATTACH_CAR_TO_CAR", l.Car, l.Truck, 0, o.X, o.Y, o.Z, 0f, 0f, rotZ);
    }

    static float Smooth(float t) { t = t < 0f ? 0f : (t > 1f ? 1f : t); return t * t * (3f - 2f * t); }

    static Vector3 Lerp(Vector3 a, Vector3 b, float t) { return new Vector3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t); }

    static float NormRad(float deg)
    {
        while (deg > 180f) deg -= 360f;
        while (deg < -180f) deg += 360f;
        return deg * (float)Math.PI / 180f;
    }

    // ---------------------------------------------------------------- tombol

    void OnScriptCommand(object sender, GTA.ScriptCommandEventArgs e)
    {
        if (e.Command == "tombol") Pressed();
    }

    void OnKeyDown(object sender, GTA.KeyEventArgs e)
    {
        if (e.Key == towKey) Pressed();
    }

    void Pressed()
    {
        if ((DateTime.Now - lastKey).TotalMilliseconds < 600) return;
        lastKey = DateTime.Now;
        try { Toggle(); }
        catch (Exception ex) { Log("Error tombol: " + ex.Message); Say("Derek gagal. Coba tekan " + towKey + " lagi."); }
    }

    void Toggle()
    {
        Ped me = Player.Character;
        if (!Game.Exists(me)) return;
        if (!me.isSittingInVehicle()) { Say("Setir truk Flatbed dulu untuk menderek mobil."); return; }
        Vehicle truck = me.CurrentVehicle;
        TruckType tt = TypeOf(truck);
        if (tt == null) { Say("Kendaraan ini bukan truk derek. Pakai truk Flatbed."); return; }
        Ped driver = truck.GetPedOnSeat(VehicleSeat.Driver);
        if (!Game.Exists(driver) || !driver.Equals(me)) { Say("Niko harus duduk di kursi sopir truk."); return; }

        Load l = LoadOfTruck(truck);
        if (l != null && l.Animating) return;
        if (truck.Speed > maxSpeed) { Say("Berhenti dulu sebelum " + (l != null ? "menurunkan" : "menaikkan") + " mobil."); return; }

        if (l != null) StartUnload(l, tt);
        else StartLoad(truck, tt);
    }

    void StartLoad(Vehicle truck, TruckType tt)
    {
        string reason;
        Vehicle car = FindCar(truck, tt, out reason);
        if (car == null)
        {
            Say(reason ?? "Tidak ada mobil di belakang truk. Mundurkan truk sampai bak belakangnya dekat mobil.");
            return;
        }
        Load l = new Load();
        l.Truck = truck; l.Car = car;
        l.CarWasHeld = car.isRequiredForMission;
        l.TruckWasHeld = truck.isRequiredForMission;
        car.isRequiredForMission = true;
        truck.isRequiredForMission = true;

        float h = car.Position.Z - World.GetGroundZ(car.Position);
        if (!car.isUpright || h < 0.2f || h > 1.6f) h = 0.75f;
        l.RideHeight = h;
        Vector3 mn, mx; Dims(car, out mn, out mx);
        l.CarFront = mx.Y; l.CarRear = -mn.Y;

        float rear = TruckRear(truck);
        float bedY = Math.Min(tt.BedY, -0.3f - l.CarFront);            // jangan menabrak kabin
        l.Start = truck.GetOffset(car.Position);
        l.StartRot = NormRad(car.Heading - truck.Heading);
        float groundLocal = l.Start.Z - h;
        l.Mid = new Vector3(0f, rear - l.CarFront - 0.3f, groundLocal + h);   // tepat di belakang bak, masih di tanah
        l.End = new Vector3(0f, bedY, tt.BedZ + h);
        l.Animating = true; l.Unloading = false; l.AnimStart = DateTime.Now;
        loads.Add(l);
        Attach(l, l.Start, l.StartRot);
        Log("Naik: mobil model " + car.Model.Hash + " h=" + h.ToString("0.00") + " start " + l.Start + " end " + l.End + " carHeld=" + l.CarWasHeld + " truckHeld=" + l.TruckWasHeld);
        Say("Mobil sedang dinaikkan ke truk...");
    }

    void StartUnload(Load l, TruckType tt)
    {
        float rear = TruckRear(l.Truck);
        Vector3 target = l.Truck.GetOffsetPosition(new Vector3(0f, rear - l.CarFront - 0.8f, 0f));
        foreach (Vehicle v in World.GetVehicles(target, 2.5f))
        {
            if (!Game.Exists(v) || v.Equals(l.Truck) || v.Equals(l.Car)) continue;
            Say("Tidak ada ruang di belakang truk untuk menurunkan mobil.");
            return;
        }
        float groundZ = World.GetGroundZ(new Vector3(target.X, target.Y, l.Truck.Position.Z + 2f));
        Vector3 groundLocal = l.Truck.GetOffset(new Vector3(target.X, target.Y, groundZ));
        if (Math.Abs(groundLocal.Z - (-0.63f)) > 2.5f) groundLocal.Z = -0.63f;    // tanah tidak terbaca, pakai tinggi jalan biasa
        l.Start = new Vector3(0f, l.End.Y, l.End.Z);
        l.Mid = new Vector3(0f, rear - l.CarFront - 0.8f, groundLocal.Z + l.RideHeight);
        l.StartRot = 0f;
        l.Animating = true; l.Unloading = true; l.AnimStart = DateTime.Now;
        Log("Turun: ke " + l.Mid);
        Say("Mobil sedang diturunkan...");
    }

    // ---------------------------------------------------------------- tiap frame

    void OnTick(object sender, EventArgs e)
    {
        try { Update(); }
        catch (Exception ex) { Log("Error tick: " + ex.Message); Cleanup(); }
    }

    void Update()
    {
        Cleanup();
        foreach (Load l in loads.ToArray()) if (l.Animating) Animate(l);
        if (showHints && DateTime.Now >= nextScan) { nextScan = DateTime.Now.AddMilliseconds(500); Hints(); }
    }

    void Animate(Load l)
    {
        float t = (float)((DateTime.Now - l.AnimStart).TotalSeconds / animSeconds);
        if (t > 1f) t = 1f;
        if (!l.Unloading)
        {
            // 0-35%: tarik ke belakang bak dan luruskan; 35-100%: angkat dan geser ke tengah bak
            if (t < 0.35f) { float u = Smooth(t / 0.35f); Attach(l, Lerp(l.Start, l.Mid, u), l.StartRot * (1f - u)); }
            else
            {
                float u = (t - 0.35f) / 0.65f;
                float y = l.Mid.Y + (l.End.Y - l.Mid.Y) * Smooth(u);
                float lift = 1f - (1f - Math.Min(1f, u * 1.6f)) * (1f - Math.Min(1f, u * 1.6f));   // naik lebih cepat agar melewati tepi bak
                float z = l.Mid.Z + (l.End.Z - l.Mid.Z) * lift;
                Attach(l, new Vector3(0f, y, z), 0f);
            }
            if (t >= 1f)
            {
                Attach(l, l.End, 0f);
                l.Animating = false;
                Say("Mobil sudah di atas truk. Berhenti lalu tekan " + towKey + " untuk menurunkannya.");
            }
        }
        else
        {
            // 0-65%: geser ke belakang dan turunkan ke tanah; sisanya diam sebentar lalu dilepas
            float u = Math.Min(1f, t / 0.65f);
            float y = l.Start.Y + (l.Mid.Y - l.Start.Y) * Smooth(u);
            float drop = u * u;   // turun lebih lambat di awal agar tidak menembus tepi bak
            float z = l.Start.Z + (l.Mid.Z - l.Start.Z) * drop;
            Attach(l, new Vector3(0f, y, z), 0f);
            if (t >= 1f) Release(l, true);
        }
    }

    void Release(Load l, bool placeBehind)
    {
        loads.Remove(l);
        try
        {
            if (Game.Exists(l.Car))
            {
                GTA.Native.Function.Call("DETACH_CAR", l.Car);
                if (placeBehind && Game.Exists(l.Truck))
                {
                    l.Car.Position = l.Truck.GetOffsetPosition(new Vector3(0f, l.Mid.Y, l.Mid.Z + 0.15f));
                    l.Car.Heading = l.Truck.Heading;
                    l.Car.PlaceOnGroundProperly();
                }
                if (!l.CarWasHeld) { l.Car.isRequiredForMission = false; l.Car.NoLongerNeeded(); }
            }
        }
        catch (Exception ex) { Log("Error lepas mobil: " + ex.Message); }
        try
        {
            if (Game.Exists(l.Truck) && !l.TruckWasHeld) { l.Truck.isRequiredForMission = false; l.Truck.NoLongerNeeded(); }
        }
        catch (Exception) { }
        Log("Dilepas (placeBehind=" + placeBehind + ")");
        if (placeBehind) Say("Mobil sudah diturunkan.");
    }

    void Cleanup()
    {
        foreach (Load l in loads.ToArray())
        {
            bool carOk = false, truckOk = false;
            try { carOk = Game.Exists(l.Car) && l.Car.isAlive; } catch (Exception) { }
            try { truckOk = Game.Exists(l.Truck) && l.Truck.isAlive; } catch (Exception) { }
            if (carOk && truckOk) continue;
            Log("Muatan hilang/hancur (mobil=" + carOk + ", truk=" + truckOk + ")");
            Release(l, false);
        }
    }

    void Hints()
    {
        Ped me = Player.Character;
        if (!Game.Exists(me) || !me.isSittingInVehicle()) { lastTruck = null; lastHintCar = null; return; }
        Vehicle truck = me.CurrentVehicle;
        TruckType tt = TypeOf(truck);
        if (tt == null) { lastTruck = null; lastHintCar = null; return; }
        Ped driver = truck.GetPedOnSeat(VehicleSeat.Driver);
        if (!Game.Exists(driver) || !driver.Equals(me)) return;

        if (lastTruck == null || !lastTruck.Equals(truck))
        {
            lastTruck = truck; lastHintCar = null;
            if (LoadOfTruck(truck) == null)
                Game.DisplayText("Truk derek: mundurkan sampai dekat mobil kosong, berhenti, lalu tekan " + towKey + ".", 5000);
            else
                Game.DisplayText("Ada mobil di atas truk. Berhenti lalu tekan " + towKey + " untuk menurunkannya.", 5000);
            return;
        }
        if (LoadOfTruck(truck) != null || truck.Speed > maxSpeed) return;
        string reason;
        Vehicle car = FindCar(truck, tt, out reason);
        if (car != null && (lastHintCar == null || !lastHintCar.Equals(car)))
        {
            lastHintCar = car;
            Game.DisplayText("Tekan " + towKey + " untuk menaikkan mobil ini ke truk.", 4000);
        }
    }
}
