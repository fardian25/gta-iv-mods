// KameraMobil.cs - script ScriptHookDotNet untuk GTA IV Complete Edition
//
// Kamera belakang saat mengendarai mobil dibuat lebih tinggi dan lebih menunduk,
// seperti contoh screenshot. Jarak kamera tetap mengikuti pilihan game
// (tombol ganti kamera: dekat / sedang / jauh); sudut ini paling pas di jarak sedang.
//  - Mouse (atau stik kanan) tetap bisa dipakai untuk melihat sekeliling. Setelah
//    dilepas sebentar, kamera kembali pelan-pelan ke sudut ini.
//  - Tekan F10 untuk mematikan/menyalakan, misalnya untuk membandingkan dengan kamera asli.
// Kamera orang pertama, kamera sinematik, motor, helikopter dan kapal tidak diubah.
//
// Pengaturan: scripts\KameraMobil.ini (boleh dihapus, ada nilai bawaan). Setelah mengubahnya
// saat game jalan, tekan F10 dua kali supaya nilai baru dibaca.
//  Log              : true = tulis catatan diagnosa ke scripts\\KameraMobil.log (bawaan false).
// Script ini dipasang sudah dikompilasi (KameraMobil.net.dll) supaya game tidak perlu
// mengompilasinya saat mulai; file ini hanya sumbernya.
//  Kemiringan       : derajat kamera menunduk (negatif). Makin negatif, kamera makin tinggi
//                     dan makin menunduk. Kamera asli game sekitar -4. Bawaan -12.
//                     Untuk kembali ke kamera asli pakai F10 atau Aktif=false.
//  JedaSetelahMouse : detik setelah mouse/stik dilepas sebelum kamera kembali.
//  KecepatanKembali : derajat per detik saat kamera kembali ke sudutnya.

using System;
using System.IO;
using GTA;

public class KameraMobil : Script
{
    const string Section = "PENGATURAN";

    System.Windows.Forms.Keys toggleKey;
    bool active;
    float tilt;
    float returnDelay;
    float returnSpeed;
    bool showMessages;

    float current;            // sudut yang sedang dipasang
    float smoothCarPitch;     // kemiringan mobil yang diperhalus, supaya kamera tidak ikut terguncang
    bool currentKnown;
    DateTime lastInput = DateTime.MinValue;
    DateTime lastTick = DateTime.Now;
    int errors;
    bool logOn;
    string logPath;
    string why = "";
    float lastCamPitch;
    int lastSub;
    string lastError = "";
    DateTime lastLog = DateTime.MinValue;

    string iniPath;
    System.Collections.Generic.Dictionary<string, string> values = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public KameraMobil()
    {
        tilt = -12f; returnDelay = 1.5f; returnSpeed = 20f; showMessages = true; active = true;
        toggleKey = System.Windows.Forms.Keys.F10;
        try
        {
            string folder = FindFolder();
            iniPath = Path.Combine(folder, "KameraMobil.ini");
            logPath = Path.Combine(folder, "KameraMobil.log");
            ReadSettings(true);
            Log("folder " + folder + " | Filename=" + Filename + " | cwd=" + Environment.CurrentDirectory);
        }
        catch (Exception ex) { DebugNote("start: " + ex); }

        Interval = 0;
        this.Tick += new EventHandler(OnTick);
        this.KeyDown += new GTA.KeyEventHandler(OnKeyDown);
    }

    // folder tempat KameraMobil.ini: folder script ini, atau folder "scripts" di folder game
    string FindFolder()
    {
        string[] candidates = new string[3];
        try { if (Filename != null && Filename.Length > 0) candidates[0] = Path.GetDirectoryName(Path.GetFullPath(Filename)); } catch (Exception) { }
        try { candidates[1] = Path.Combine(Environment.CurrentDirectory, "scripts"); } catch (Exception) { }
        try { candidates[2] = Path.Combine(Game.InstallFolder, "scripts"); } catch (Exception) { }
        foreach (string c in candidates)
            if (c != null && File.Exists(Path.Combine(c, "KameraMobil.ini"))) return c;
        foreach (string c in candidates)
            if (c != null && Directory.Exists(c)) return c;
        return "scripts";
    }

    void ReadSettings(bool includeActive)
    {
        values.Clear();
        if (iniPath != null && File.Exists(iniPath))
        {
            foreach (string raw in File.ReadAllLines(iniPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
        }
        toggleKey = ParseEnum<System.Windows.Forms.Keys>(Get("TombolOnOff", "F10"), System.Windows.Forms.Keys.F10);
        if (includeActive) active = GetBool("Aktif", true);
        tilt = Clamp(GetFloat("Kemiringan", -12f), -30f, 5f);
        returnDelay = Clamp(GetFloat("JedaSetelahMouse", 1.5f), 0f, 10f);
        returnSpeed = Clamp(GetFloat("KecepatanKembali", 20f), 1f, 500f);
        showMessages = GetBool("TampilkanPesan", true);
        logOn = GetBool("Log", false);
        Log("settings: active=" + active + " tilt=" + tilt + " delay=" + returnDelay + " speed=" + returnSpeed + " key=" + toggleKey);
    }

    string Get(string name, string fallback) { string v; return values.TryGetValue(name, out v) && v.Length > 0 ? v : fallback; }

    bool GetBool(string name, bool fallback)
    {
        string v = Get(name, "").ToLowerInvariant();
        if (v == "true" || v == "1" || v == "ya" || v == "yes" || v == "on") return true;
        if (v == "false" || v == "0" || v == "tidak" || v == "no" || v == "off") return false;
        return fallback;
    }

    float GetFloat(string name, float fallback)
    {
        float f;
        return float.TryParse(Get(name, "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) ? f : fallback;
    }

    static void DebugNote(string text)
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "KameraMobil_debug.txt"), DateTime.Now.ToString("HH:mm:ss") + " " + text + "\r\n"); } catch (Exception) { }
    }

    void Log(string text)
    {
        if (!logOn || logPath == null) return;
        try { File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss.fff") + " " + text + "\r\n"); } catch (Exception) { }
    }

    static T ParseEnum<T>(string text, T fallback) where T : struct
    {
        if (text == null || text.Trim().Length == 0) return fallback;
        try { return (T)Enum.Parse(typeof(T), text.Trim(), true); }
        catch (Exception) { return fallback; }
    }

    static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }

    void OnKeyDown(object sender, GTA.KeyEventArgs e)
    {
        if (e.Key != toggleKey) return;
        active = !active;
        if (active) { try { ReadSettings(false); } catch (Exception) { } }
        currentKnown = false;
        errors = 0;
        if (showMessages) Game.DisplayText(active ? "Kamera mobil: sudut tinggi AKTIF" : "Kamera mobil: kamera asli game", 2500);
    }

    void OnTick(object sender, EventArgs e)
    {
        DateTime now = DateTime.Now;
        float dt = (float)(now - lastTick).TotalSeconds;
        lastTick = now;
        if (dt > 0.2f) dt = 0.2f;
        if (!active || errors > 100) { currentKnown = false; return; }

        bool applied = false;
        try
        {
            applied = Apply(now, dt);
            if (!applied) currentKnown = false;
        }
        catch (Exception ex)
        {
            errors++;
            lastError = ex.GetType().Name + ": " + ex.Message;
            currentKnown = false;
        }
        if (logOn && (now - lastLog).TotalSeconds >= 1.0)
        {
            lastLog = now;
            Log(applied ? ("applied current=" + current.ToString("0.0") + " camPitch=" + lastCamPitch.ToString("0.0") + " sub=" + lastSub) : ("skip: " + why + (lastError.Length > 0 ? " | errors=" + errors + " last=" + lastError : "")));
        }
    }

    // true = sudut kamera dipasang pada frame ini
    bool Apply(DateTime now, float dt)
    {
        Player player = Game.LocalPlayer;
        Ped me = player.Character;
        if (!Game.Exists(me)) { why = "no player"; return false; }
        if (!me.isSittingInVehicle()) { why = "not sitting in vehicle"; return false; }
        if (!player.CanControlCharacter) { why = "player control off"; return false; }
        if (!GTA.Native.Function.Call<bool>("IS_CHAR_IN_ANY_CAR", me)) { why = "not in a car"; return false; }
        if (GTA.Native.Function.Call<bool>("IS_CHAR_ON_ANY_BIKE", me)
            || GTA.Native.Function.Call<bool>("IS_CHAR_IN_ANY_HELI", me)
            || GTA.Native.Function.Call<bool>("IS_CHAR_IN_ANY_BOAT", me)) { why = "bike/heli/boat"; return false; }
        Vehicle car = me.CurrentVehicle;
        if (!Game.Exists(car)) { why = "no vehicle"; return false; }

        GTA.Native.Pointer pm = new GTA.Native.Pointer(typeof(int));
        GTA.Native.Function.Call("GET_FOLLOW_VEHICLE_CAM_SUBMODE", pm);
        int sub = (int)pm;
        if (sub < 1 || sub > 3) { why = "camera mode " + sub; return false; }      // 0 = kamera orang pertama

        // pemain sedang menggerakkan kamera dengan mouse atau stik kanan: biarkan
        GTA.Native.Pointer mx = new GTA.Native.Pointer(typeof(int)), my = new GTA.Native.Pointer(typeof(int));
        GTA.Native.Function.Call("GET_MOUSE_INPUT", mx, my);
        if ((int)mx != 0 || (int)my != 0) lastInput = now;
        GTA.Native.Pointer lx = new GTA.Native.Pointer(typeof(int)), ly = new GTA.Native.Pointer(typeof(int)), rx = new GTA.Native.Pointer(typeof(int)), ry = new GTA.Native.Pointer(typeof(int));
        GTA.Native.Function.Call("GET_POSITION_OF_ANALOGUE_STICKS", 0, lx, ly, rx, ry);
        if (Math.Abs((int)rx) > 20 || Math.Abs((int)ry) > 20) lastInput = now;
        if ((now - lastInput).TotalSeconds < returnDelay) { why = "mouse/stick input"; return false; }

        // kamera yang tampil bukan kamera belakang biasa (lihat ke belakang/samping, sinematik, kamera script)
        Camera cam = Game.CurrentCamera;
        if (cam == null) { why = "no camera"; return false; }
        float dist = (cam.Position - car.Position).Length();
        if (dist > 16f) { why = "camera far " + dist.ToString("0.0"); return false; }
        float dh = cam.Rotation.Z - car.Heading;
        while (dh > 180f) dh -= 360f;
        while (dh < -180f) dh += 360f;
        if (Math.Abs(dh) > 60f) { why = "camera sideways " + dh.ToString("0"); return false; }

        // game memasang sudut ini mengikuti kemiringan mobil; guncangan mobil diredam di sini
        float carPitch = car.Rotation.X;
        lastCamPitch = cam.Rotation.X; lastSub = sub;
        if (!currentKnown)
        {
            current = Clamp(cam.Rotation.X - carPitch, -30f, 15f);
            smoothCarPitch = carPitch;
            currentKnown = true;
        }
        float step = returnSpeed * dt;
        if (Math.Abs(tilt - current) <= step) current = tilt;
        else current += tilt > current ? step : -step;
        smoothCarPitch += (carPitch - smoothCarPitch) * (1f - (float)Math.Exp(-dt / 0.6f));

        GTA.Native.Function.Call("SET_GAME_CAM_PITCH", current - (carPitch - smoothCarPitch));
        return true;
    }
}
