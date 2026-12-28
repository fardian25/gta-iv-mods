// KendaraanPribadi.cs - script ScriptHookDotNet untuk GTA IV Complete Edition
//
// Satu kendaraan bisa didaftarkan sebagai kendaraan pribadi Niko dengan tombol F9:
//  - Naik ke kendaraan lalu tekan F9: kendaraan itu jadi kendaraan pribadi.
//  - Tekan F9 lagi di kendaraan yang sama: pendaftarannya dilepas.
//  - Tekan F9 di kendaraan lain: kendaraan pribadi pindah ke kendaraan itu dan
//    kendaraan lama dikembalikan ke game.
// Kendaraan pribadi tidak hilang (despawn) walaupun Niko naik kendaraan lain atau
// pergi jauh, juga selama misi. Selama Niko tidak di dalamnya, ada penanda di
// minimap/peta (disembunyikan selama misi). Kendaraan lain tidak disentuh sama sekali.
//
// Kendaraan pribadi tetap bisa hilang kalau hancur, dihapus oleh misi, atau saat
// memuat save (game menghapus semua kendaraan milik script saat memuat save).
//
// Pengaturan: KendaraanPribadi.ini di folder yang sama (boleh dihapus, ada nilai bawaan).
//
// Dipasang sudah dikompilasi (scripts\\KendaraanPribadi.net.dll) supaya game tidak perlu
// mengompilasi file .cs saat mulai; file ini hanya sumbernya. Pengaturan dibaca sendiri
// dari KendaraanPribadi.ini.

using System;
using System.IO;
using System.Collections.Generic;
using GTA;

public class KendaraanPribadi : Script
{
    const string Section = "PENGATURAN";

    Vehicle vehicle;   // kendaraan pribadi terdaftar (null = belum ada)
    Blip blip;         // penanda di minimap
    bool heldByUs;     // true = script ini yang membuat kendaraan tidak despawn
    bool missionCheckFailed; // true = status misi tidak bisa dibaca, cek misi dimatikan
    DateTime lastToggle = DateTime.MinValue;

    System.Windows.Forms.Keys registerKey;
    string blipName;
    BlipColor blipColor;
    bool useIcon;
    BlipIcon blipIcon;
    float blipScale;
    bool showMessages;

    Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public KendaraanPribadi()
    {
        try { ReadIni(); } catch (Exception) { values.Clear(); }
        registerKey = ParseEnum<System.Windows.Forms.Keys>(Get("TombolDaftar", "F9"), System.Windows.Forms.Keys.F9);
        blipName = Get("NamaPenanda", "Kendaraan Saya");
        blipColor = ParseEnum<BlipColor>(Get("WarnaPenanda", "Cyan"), BlipColor.Cyan);
        string icon = Get("IkonPenanda", "");
        useIcon = icon != null && icon.Trim().Length > 0;
        blipIcon = ParseEnum<BlipIcon>(icon, BlipIcon.Misc_Destination);
        blipScale = GetFloat("UkuranPenanda", 1.0f);
        showMessages = GetBool("TampilkanPesan", true);

        Interval = 500;
        this.Tick += new EventHandler(OnTick);
        this.KeyDown += new GTA.KeyEventHandler(OnKeyDown);
    }

    // ---------------------------------------------------------------- pengaturan

    // KendaraanPribadi.ini di folder script ini (scripts), bagian [PENGATURAN]
    void ReadIni()
    {
        string folder = null;
        try { if (Filename != null && Filename.Length > 0) folder = Path.GetDirectoryName(Path.GetFullPath(Filename)); } catch (Exception) { }
        if (folder == null || !File.Exists(Path.Combine(folder, "KendaraanPribadi.ini"))) folder = Path.Combine(Environment.CurrentDirectory, "scripts");
        string path = Path.Combine(folder, "KendaraanPribadi.ini");
        if (!File.Exists(path)) return;
        string section = "";
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
            if (line.StartsWith("[") && line.EndsWith("]")) { section = line.Substring(1, line.Length - 2).Trim(); continue; }
            if (section.Length > 0 && !section.Equals(Section, StringComparison.OrdinalIgnoreCase)) continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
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

    float GetFloat(string name, float fallback)
    {
        float f;
        return float.TryParse(Get(name, "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) ? f : fallback;
    }

    static T ParseEnum<T>(string text, T fallback) where T : struct
    {
        if (text == null || text.Trim().Length == 0) return fallback;
        try { return (T)Enum.Parse(typeof(T), text.Trim(), true); }
        catch (Exception) { return fallback; }
    }

    // ---------------------------------------------------------------- tombol

    void OnKeyDown(object sender, GTA.KeyEventArgs e)
    {
        if (e.Key != registerKey) return;
        if ((DateTime.Now - lastToggle).TotalMilliseconds < 400) return; // tombol ditahan
        lastToggle = DateTime.Now;
        try
        {
            ToggleRegistration();
        }
        catch (Exception)
        {
            Say("Kendaraan gagal didaftarkan. Coba tekan " + registerKey + " lagi.");
        }
    }

    void ToggleRegistration()
    {
        Ped me = Player.Character;
        if (!Game.Exists(me)) return;
        CheckVehicle();

        if (!me.isSittingInVehicle())
        {
            if (vehicle != null)
                Say("Naik ke kendaraan pribadi lalu tekan " + registerKey + " untuk melepas pendaftarannya.");
            else
                Say("Naik ke kendaraan dulu, lalu tekan " + registerKey + " untuk menjadikannya kendaraan pribadi.");
            return;
        }

        Vehicle current = me.CurrentVehicle;
        if (!Game.Exists(current)) return;

        if (vehicle != null && current.Equals(vehicle))
        {
            Forget(true);
            Say("Kendaraan ini bukan kendaraan pribadi lagi.");
            return;
        }
        if (current.Model.isTrain)
        {
            Say("Kereta tidak bisa dijadikan kendaraan pribadi.");
            return;
        }
        if (!current.isAlive || !current.isDriveable)
        {
            Say("Kendaraan ini rusak, tidak bisa dijadikan kendaraan pribadi.");
            return;
        }

        bool replaced = vehicle != null;
        Forget(true);
        vehicle = current;
        heldByUs = false;
        Hold();
        Say(replaced
            ? "Kendaraan pribadi dipindah ke kendaraan ini. Kendaraan lama dilepas."
            : "Kendaraan ini sekarang kendaraan pribadi Niko.");
    }

    // ---------------------------------------------------------------- tiap tick

    void OnTick(object sender, EventArgs e)
    {
        try
        {
            Update();
        }
        catch (Exception)
        {
            // Biasanya karena kendaraan/penanda baru saja hilang dari game.
            // Penanda dibuat ulang di tick berikutnya bila kendaraannya masih ada.
            RemoveBlip();
            if (vehicle != null && !Game.Exists(vehicle)) Forget(false);
        }
    }

    void Update()
    {
        Ped me = Player.Character;
        if (!Game.Exists(me)) return;

        CheckVehicle();
        AppDomain.CurrentDomain.SetData("KendaraanPribadi.Kendaraan", vehicle); // LVS tidak melepas kendaraan ini
        if (vehicle == null) return;

        // Tahan supaya tidak despawn, juga selama misi. Kalau misi sedang memegangnya,
        // biarkan; begitu misi melepasnya, script ini mengambil alih lagi.
        Hold();

        // Penanda hanya saat Niko tidak di dalamnya, di luar misi, dan kendaraannya
        // memang dipegang script ini (bukan sedang dipakai misi).
        if (blip != null && !Game.Exists(blip)) blip = null; // dihapus oleh game
        bool showBlip = heldByUs && !IsOnMission() && !me.isInVehicle(vehicle);
        if (showBlip && blip == null) CreateBlip();
        else if (!showBlip && blip != null) RemoveBlip();
    }

    // Lupakan kendaraan pribadi yang sudah tidak ada atau hancur.
    void CheckVehicle()
    {
        if (vehicle == null) return;
        if (!Game.Exists(vehicle))
        {
            Forget(false);
            if (showMessages) Say("Kendaraan pribadi Anda sudah tidak ada. Daftarkan lagi dengan " + registerKey + ".");
        }
        else if (!vehicle.isAlive || !vehicle.isDriveable)
        {
            Forget(true);
            if (showMessages) Say("Kendaraan pribadi Anda hancur.");
        }
    }

    void Hold()
    {
        if (!vehicle.isRequiredForMission)
        {
            vehicle.isRequiredForMission = true;
            heldByUs = true;
        }
    }

    bool IsOnMission()
    {
        if (missionCheckFailed) return false;
        try
        {
            return GTA.Native.Function.Call<bool>("GET_MISSION_FLAG");
        }
        catch (Exception)
        {
            missionCheckFailed = true;
            return false;
        }
    }

    // Melepas kendaraan pribadi. release = kembalikan ke game supaya boleh despawn lagi.
    void Forget(bool release)
    {
        RemoveBlip();
        if (release && heldByUs && vehicle != null)
        {
            try { if (Game.Exists(vehicle)) vehicle.NoLongerNeeded(); }
            catch (Exception) { }
        }
        vehicle = null;
        heldByUs = false;
    }

    void Say(string text)
    {
        Game.DisplayText(text, 4000);
    }

    void CreateBlip()
    {
        Blip b = vehicle.AttachBlip();
        if (!Game.Exists(b)) return;
        b.Color = blipColor;
        if (useIcon) b.Icon = blipIcon;
        if (blipScale > 0f) b.Scale = blipScale;
        b.Name = blipName;
        blip = b;
    }

    void RemoveBlip()
    {
        if (blip == null) return;
        try { if (Game.Exists(blip)) blip.Delete(); }
        catch (Exception) { }
        blip = null;
    }
}
