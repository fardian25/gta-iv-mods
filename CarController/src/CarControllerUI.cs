// CarControllerUI.cs - tampilan menu Car Controller.
//
// Seluruh panel digambar dengan GDI+ ke sebuah bitmap, lalu dijadikan satu tekstur game.
// File ini tidak memakai apa pun dari GTA, jadi tampilannya bisa dilihat di luar game
// (lihat CARA KOMPILASI ULANG.txt).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace CarControllerMod
{
    public enum Act
    {
        KapMesin, Bagasi,
        PintuDepanKiri, PintuDepanKanan, PintuBelakangKiri, PintuBelakangKanan,
        JendelaDepanKiri, JendelaDepanKanan, JendelaBelakangKiri, JendelaBelakangKanan,
        SeinKiri, SeinKanan, Hazard, Senjata,
        Count
    }

    public enum Part { None, Off, On, Broken }

    public enum Tab { Kontrol, Senjata, Handling, Tombol, Pengaturan }

    public class UiGun { public string Name; public int Ammo; public UiGun(string n, int a) { Name = n; Ammo = a; } }   // Ammo -1 = tanpa peluru

    // Angka di sini dipakai langsung untuk mengubah handling mobil DAN untuk teks di menu.
    public class HandlingPreset
    {
        public string Name, Desc;
        public float TractionMax = 1f, TractionMin = 1f, Curve = 1f, FrontBias = 0f;
        public float Steering = 1f, Force = 1f, Brake = 1f, CoM = 0f, Handbrake = 1f;
        public float FrontDrive = 1f;                                            // bagian tenaga roda depan yang dipertahankan (khusus mobil 4x4)
    }

    public class UiModel
    {
        public float Scale = 1f;
        public Tab Tab;
        public int Sel;
        public bool HasCar;
        public string CarName = "";
        public Part[] Parts = new Part[(int)Act.Count];
        public bool BlinkLeft, BlinkRight;        // lampu sein sedang menyala pada saat ini
        public int Handling;                      // 0 biasa, 1 grip, 2 drift
        public bool HandlingAvailable;
        public string[] Keys = new string[(int)Act.Count];
        public string MenuKey = "F5";
        public bool EngineRear, HasTrunk, TrunkInFront;
        public int TrunkCapacity = 6;
        public List<UiGun> Carried = new List<UiGun>(), InTrunk = new List<UiGun>();
        public bool Capturing;
        public string Notice = "";
        public bool NoticeIsWarning;
        public string[] SettingValues = new string[0];
        public bool[] SettingOn = new bool[0];
    }

    public static class UiText
    {
        public static readonly string[] TabNames = { "Kontrol", "Senjata", "Handling", "Tombol", "Pengaturan" };

        public static readonly string[] ActNames =
        {
            "Kap mesin", "Bagasi",
            "Pintu depan kiri", "Pintu depan kanan", "Pintu belakang kiri", "Pintu belakang kanan",
            "Jendela depan kiri", "Jendela depan kanan", "Jendela belakang kiri", "Jendela belakang kanan",
            "Sein kiri", "Sein kanan", "Lampu hazard",
            "Simpan / ambil senjata"
        };

        public static readonly string[] SettingNames =
        {
            "Sein mati otomatis setelah belok", "Notifikasi saat tombol ditekan", "Suara menu",
            "Posisi menu", "Ukuran menu", "Kembalikan pengaturan awal"
        };

        public static readonly string[] SettingHints =
        {
            "Sein kiri/kanan mati sendiri setelah mobil selesai berbelok.",
            "Pesan kecil di bawah layar ketika tombol dipakai tanpa membuka menu.",
            "Bunyi saat berpindah dan memilih di menu ini.",
            "Letak panel di layar.",
            "Besar kecilnya panel.",
            "Hanya pengaturan di halaman ini. Tombol dan handling tidak berubah."
        };

        public static readonly HandlingPreset[] Presets =
        {
            new HandlingPreset { Name = "Biasa", Desc = "Handling asli mobil, tanpa perubahan." },
            new HandlingPreset { Name = "Grip", Desc = "Ban lebih menggigit dan rem lebih kuat. Cocok untuk kebut dan tikungan cepat.",
                TractionMax = 1.2f, TractionMin = 1.3f, Brake = 1.15f, CoM = -0.15f },
            new HandlingPreset { Name = "Drift", Desc = "Ekor mobil mudah dilempar, setir lebih tajam, tenaga lebih besar.",
                TractionMax = 0.93f, TractionMin = 0.87f, FrontBias = 0.08f, Steering = 1.35f, Force = 1.3f, Handbrake = 1.3f, FrontDrive = 0.3f }
        };
    }

    public class UiRenderer : IDisposable
    {
        public const int PanelW = 600, PanelH = 724, Margin = 16;

        static readonly Color Bg1 = Color.FromArgb(240, 22, 26, 34), Bg2 = Color.FromArgb(240, 12, 14, 19);
        static readonly Color Accent = Color.FromArgb(255, 255, 168, 38);
        static readonly Color AccentDark = Color.FromArgb(255, 33, 22, 4);
        static readonly Color Text1 = Color.FromArgb(255, 240, 243, 248);
        static readonly Color Text2 = Color.FromArgb(255, 152, 161, 176);
        static readonly Color Text3 = Color.FromArgb(255, 98, 106, 121);
        static readonly Color Red = Color.FromArgb(255, 240, 98, 92);
        static readonly Color Glass = Color.FromArgb(255, 104, 170, 226);

        Bitmap bmp; System.Drawing.Graphics g; float s = 1f;
        readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public int Width { get; private set; }
        public int Height { get; private set; }
        public Bitmap Bitmap { get { return bmp; } }

        public void Dispose()
        {
            foreach (Font f in fonts.Values) f.Dispose();
            fonts.Clear();
            if (g != null) { g.Dispose(); g = null; }
            if (bmp != null) { bmp.Dispose(); bmp = null; }
        }

        // ------------------------------------------------------------ alat gambar

        void Begin(float scale, float w, float h)
        {
            int pw = (int)Math.Ceiling(w * scale), ph = (int)Math.Ceiling(h * scale);
            if (bmp == null || bmp.Width != pw || bmp.Height != ph || s != scale) { Dispose(); bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb); g = System.Drawing.Graphics.FromImage(bmp); }
            s = scale; Width = pw; Height = ph;
            g.ResetTransform();
            g.CompositingMode = CompositingMode.SourceOver;
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.ScaleTransform(s, s);
        }

        Font F(float px, bool bold)
        {
            string k = px + (bold ? "b" : "r");
            Font f;
            if (fonts.TryGetValue(k, out f)) return f;
            f = new Font(bold ? "Segoe UI Semibold" : "Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
            fonts[k] = f;
            return f;
        }

        static GraphicsPath Round(float x, float y, float w, float h, float r)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(r * 2f, Math.Min(w, h));
            if (d < 0.5f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
            p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void Box(float x, float y, float w, float h, float r, Color fill)
        {
            using (GraphicsPath p = Round(x, y, w, h, r)) using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
        }

        void Frame(float x, float y, float w, float h, float r, Color line, float width)
        {
            using (GraphicsPath p = Round(x + 0.5f, y + 0.5f, w - 1f, h - 1f, r)) using (Pen pen = new Pen(line, width)) g.DrawPath(pen, p);
        }

        void Str(string t, float x, float y, float w, float h, float px, bool bold, Color c, StringAlignment ha)
        {
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.Alignment = ha; sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter; sf.FormatFlags = StringFormatFlags.NoWrap;
                using (SolidBrush b = new SolidBrush(c)) g.DrawString(t, F(px, bold), b, new RectangleF(x, y, w, h), sf);
            }
        }

        void Para(string t, float x, float y, float w, float h, float px, Color c)
        {
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(t, F(px, false), b, new RectangleF(x, y, w, h), sf);
        }

        float Measure(string t, float px, bool bold)
        {
            using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
            {
                sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                return g.MeasureString(t, F(px, bold), 2000, sf).Width;
            }
        }

        static Color A(Color c, int alpha) { return Color.FromArgb(alpha, c); }

        // tutsi keyboard; xr = tepi kanan; mengembalikan lebar
        float KeyCap(string t, float xr, float yc, bool hot, bool empty)
        {
            string txt = empty ? "\u2014" : t;
            float w = Math.Max(30f, Measure(txt, 12f, true) + 18f), h = 22f, x = xr - w, y = yc - h / 2f;
            Box(x, y + 2f, w, h, 5f, Color.FromArgb(150, 0, 0, 0));
            Box(x, y, w, h, 5f, hot ? Accent : Color.FromArgb(255, 48, 55, 68));
            if (!hot) Frame(x, y, w, h, 5f, Color.FromArgb(46, 255, 255, 255), 1f);
            Str(txt, x, y - 0.5f, w, h, 12f, true, hot ? AccentDark : (empty ? Text3 : Text1), StringAlignment.Center);
            return w;
        }

        void Pill(Part p, string on, string off, string broken, float x, float yc, float w)
        {
            float h = 22f, y = yc - h / 2f;
            if (p == Part.On) { Box(x, y, w, h, 11f, Accent); Str(on, x, y - 0.5f, w, h, 12f, true, AccentDark, StringAlignment.Center); }
            else if (p == Part.Broken) { Box(x, y, w, h, 11f, A(Red, 40)); Frame(x, y, w, h, 11f, A(Red, 150), 1f); Str(broken, x, y - 0.5f, w, h, 12f, true, Red, StringAlignment.Center); }
            else if (p == Part.Off) { Frame(x, y, w, h, 11f, Color.FromArgb(60, 255, 255, 255), 1f); Str(off, x, y - 0.5f, w, h, 12f, false, Text2, StringAlignment.Center); }
            else Str("Tidak ada", x, y - 0.5f, w, h, 12f, false, Text3, StringAlignment.Center);
        }

        void RowBack(float x, float y, float w, float h, bool sel)
        {
            if (!sel) return;
            using (GraphicsPath p = Round(x, y, w, h, 7f))
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(x, y, w, h), A(Accent, 58), A(Accent, 14), 0f)) g.FillPath(b, p);
            Box(x, y + 6f, 3f, h - 12f, 1.5f, Accent);
        }

        // ------------------------------------------------------------ panel

        public void Render(UiModel m)
        {
            Begin(m.Scale, PanelW + Margin * 2, PanelH + Margin * 2);
            float x = Margin, y = Margin;

            for (int i = 0; i < 7; i++) Box(x - 7 + i, y - 5 + i, PanelW + 14 - 2 * i, PanelH + 14 - 2 * i, 20 - i, Color.FromArgb(13, 0, 0, 0));
            using (GraphicsPath p = Round(x, y, PanelW, PanelH, 14f))
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(x, y - 1, PanelW, PanelH + 2), Bg1, Bg2, 90f)) g.FillPath(b, p);
            Frame(x, y, PanelW, PanelH, 14f, Color.FromArgb(38, 255, 255, 255), 1f);

            Header(m, x, y);
            TabBar(m, x, y + 74f);
            float cy = y + 126f;
            if (m.Tab == Tab.Kontrol) PageControl(m, x, cy);
            else if (m.Tab == Tab.Senjata) PageGuns(m, x, cy);
            else if (m.Tab == Tab.Handling) PageHandling(m, x, cy);
            else if (m.Tab == Tab.Tombol) PageKeys(m, x, cy);
            else PageSettings(m, x, cy);
            Footer(m, x, y + PanelH - 48f);
            g.Flush();
        }

        void Header(UiModel m, float x, float y)
        {
            Box(x + 20, y + 18, 40, 40, 10f, Accent);
            // ikon mobil kecil
            using (SolidBrush b = new SolidBrush(AccentDark))
            {
                PointF[] body = { new PointF(x + 27, y + 41), new PointF(x + 28, y + 37), new PointF(x + 32, y + 36), new PointF(x + 35, y + 30), new PointF(x + 45, y + 30), new PointF(x + 49, y + 36), new PointF(x + 53, y + 38), new PointF(x + 53, y + 43), new PointF(x + 27, y + 43) };
                g.FillPolygon(b, body);
                g.FillEllipse(b, x + 30, y + 39.5f, 7.5f, 7.5f); g.FillEllipse(b, x + 43, y + 39.5f, 7.5f, 7.5f);
            }
            using (SolidBrush b = new SolidBrush(Accent)) { g.FillEllipse(b, x + 32.4f, y + 41.9f, 2.7f, 2.7f); g.FillEllipse(b, x + 45.4f, y + 41.9f, 2.7f, 2.7f); }
            Str("CAR CONTROLLER", x + 74, y + 17, 300, 22, 18f, true, Text1, StringAlignment.Near);
            string sub = m.HasCar ? m.CarName + (m.HandlingAvailable ? "   \u2022   Handling " + UiText.Presets[m.Handling].Name : "") : "Tidak ada mobil di dekat Niko";
            Str(sub, x + 74, y + 38, 360, 20, 13f, false, m.HasCar ? Text2 : Red, StringAlignment.Near);
            float w = KeyCap(m.MenuKey, x + PanelW - 20, y + 38, false, false);
            Str("Tutup", x + PanelW - 20 - w - 70, y + 27, 62, 22, 12.5f, false, Text2, StringAlignment.Far);
        }

        void TabBar(UiModel m, float x, float y)
        {
            float w = (PanelW - 40f) / 5f;
            Box(x + 20, y, PanelW - 40, 36, 9f, Color.FromArgb(90, 0, 0, 0));
            for (int i = 0; i < 5; i++)
            {
                bool on = (int)m.Tab == i; float tx = x + 20 + i * w;
                if (on) { Box(tx + 3, y + 3, w - 6, 30, 7f, Color.FromArgb(255, 50, 57, 71)); Box(tx + w / 2 - 14, y + 30, 28, 2.5f, 1.2f, Accent); }
                Str(UiText.TabNames[i], tx, y, w, 35, 13.5f, on, on ? Text1 : Text2, StringAlignment.Center);
            }
        }

        void Section(string t, float x, float y, float w)
        {
            Str(t, x, y, 200, 18, 11f, true, Text3, StringAlignment.Near);
            float tw = Measure(t, 11f, true);
            using (Pen p = new Pen(Color.FromArgb(24, 255, 255, 255), 1f)) g.DrawLine(p, x + tw + 10, y + 9.5f, x + w, y + 9.5f);
        }

        void PageControl(UiModel m, float x, float y)
        {
            float lx = x + 20, lw = 382, ry = y;
            for (int i = 0; i < (int)Act.Count; i++)
            {
                if (i == 0) { Section("BODI", lx + 10, ry, lw - 14); ry += 22; }
                if (i == 6) { ry += 5; Section("JENDELA", lx + 10, ry, lw - 14); ry += 22; }
                if (i == 10) { ry += 5; Section("LAMPU SEIN", lx + 10, ry, lw - 14); ry += 22; }
                if (i == 13) { ry += 5; Section("SENJATA DI BAGASI", lx + 10, ry, lw - 14); ry += 22; }
                Part p = m.HasCar ? m.Parts[i] : Part.None; bool sel = m.Sel == i; float h = 31;
                RowBack(lx, ry, lw, h, sel);
                Str(UiText.ActNames[i], lx + 14, ry, 170, h - 1, 14f, sel, p == Part.None ? Text3 : Text1, StringAlignment.Near);
                if (i < 6) Pill(p, "Terbuka", "Tertutup", "Lepas", lx + 196, ry + h / 2, 82);
                else if (i < 10) Pill(p, "Terbuka", "Tertutup", "Pecah", lx + 196, ry + h / 2, 82);
                else if (i == 13) Pill(p, m.InTrunk.Count + " / " + m.TrunkCapacity, "Kosong", "Rusak", lx + 196, ry + h / 2, 82);
                else Pill(p, "Nyala", "Mati", "Rusak", lx + 196, ry + h / 2, 82);
                KeyCap(m.Keys[i], lx + lw - 10, ry + h / 2, false, string.IsNullOrEmpty(m.Keys[i]));
                ry += h;
            }
            float cx = x + 420, cw = PanelW - 440;
            Box(cx, y, cw, 526, 10f, Color.FromArgb(70, 0, 0, 0));
            Frame(cx, y, cw, 526, 10f, Color.FromArgb(20, 255, 255, 255), 1f);
            Str("DEPAN", cx, y + 10, cw, 16, 10.5f, true, Text3, StringAlignment.Center);
            CarTop(m, cx + cw / 2, y + 204);
            Str("BELAKANG", cx, y + 376, cw, 16, 10.5f, true, Text3, StringAlignment.Center);
            int open = 0; for (int i = 0; i < 6; i++) if (m.HasCar && m.Parts[i] == Part.On) open++;
            int win = 0; for (int i = 6; i < 10; i++) if (m.HasCar && m.Parts[i] == Part.On) win++;
            Info(cx + 14, y + 408, cw - 28, "Bodi terbuka", m.HasCar ? open.ToString() : "\u2014", open > 0);
            Info(cx + 14, y + 434, cw - 28, "Jendela turun", m.HasCar ? win.ToString() : "\u2014", win > 0);
            string sg = !m.HasCar ? "\u2014" : m.Parts[12] == Part.On ? "Hazard" : m.Parts[10] == Part.On ? "Kiri" : m.Parts[11] == Part.On ? "Kanan" : "Mati";
            Info(cx + 14, y + 460, cw - 28, "Sein", sg, m.HasCar && sg != "Mati");
            Info(cx + 14, y + 486, cw - 28, "Handling", m.HasCar && m.HandlingAvailable ? UiText.Presets[m.Handling].Name : "\u2014", m.HasCar && m.Handling > 0);
        }

        void Info(float x, float y, float w, string a, string b, bool hot)
        {
            Str(a, x, y, w, 22, 12f, false, Text2, StringAlignment.Near);
            Str(b, x, y, w, 22, 12f, true, hot ? Accent : Text1, StringAlignment.Far);
        }

        // gambar mobil dari atas, depan di atas; pusat cx,cy
        void CarTop(UiModel m, float cx, float cy)
        {
            Func<int, Part> P = i => m.HasCar ? m.Parts[m.EngineRear && i < 2 ? 1 - i : i] : Part.None;   // P(0) = tutup depan, P(1) = tutup belakang
            GraphicsState st = g.Save();
            g.TranslateTransform(cx, cy); g.ScaleTransform(1.04f, 0.94f);
            Color line = Color.FromArgb(m.HasCar ? 255 : 110, 128, 138, 155), fill = Color.FromArgb(255, 37, 43, 54), fill2 = Color.FromArgb(255, 46, 53, 66);

            // ban
            foreach (int sx in new int[] { -1, 1 }) foreach (int sy in new int[] { -1, 1 }) Box(sx * 42 - 5, sy * 84 - 17, 10, 34, 3f, Color.FromArgb(255, 18, 20, 26));
            // bodi
            using (GraphicsPath b = new GraphicsPath())
            {
                b.AddBezier(-41, -104, -39, -134, -22, -141, 0, -141); b.AddBezier(0, -141, 22, -141, 39, -134, 41, -104);
                b.AddLine(43, -50, 43, 60); b.AddLine(42, 60, 41, 110);
                b.AddBezier(41, 110, 39, 134, 26, 138, 0, 138); b.AddBezier(0, 138, -26, 138, -39, 134, -41, 110);
                b.AddLine(-42, 60, -43, -50); b.CloseFigure();
                using (SolidBrush br = new SolidBrush(fill)) g.FillPath(br, b);
                using (Pen p = new Pen(line, 1.6f)) g.DrawPath(p, b);
            }
            // kap mesin
            Panel(P(0), new PointF[] { new PointF(-33, -68), new PointF(-31, -118), new PointF(-18, -130), new PointF(18, -130), new PointF(31, -118), new PointF(33, -68), new PointF(0, -75) }, line, fill2);
            // kaca depan, atap, kaca belakang
            Poly(new PointF[] { new PointF(-34, -62), new PointF(0, -69), new PointF(34, -62), new PointF(28, -36), new PointF(0, -40), new PointF(-28, -36) }, A(Glass, m.HasCar ? 70 : 30), A(Glass, m.HasCar ? 150 : 60));
            Box(-28, -34, 56, 92, 7f, fill2);
            using (GraphicsPath p = Round(-28, -34, 56, 92, 7f)) using (Pen pen = new Pen(A(line, 130), 1f)) g.DrawPath(pen, p);
            Poly(new PointF[] { new PointF(-28, 62), new PointF(28, 62), new PointF(33, 84), new PointF(-33, 84) }, A(Glass, m.HasCar ? 70 : 30), A(Glass, m.HasCar ? 150 : 60));
            // bagasi
            Panel(P(1), new PointF[] { new PointF(-33, 90), new PointF(33, 90), new PointF(31, 120), new PointF(20, 130), new PointF(-20, 130), new PointF(-31, 120) }, line, fill2);
            // jendela samping lalu pintu
            SideWindow(P(6), -1, -32, 38); SideWindow(P(7), 1, -32, 38); SideWindow(P(8), -1, 12, 40); SideWindow(P(9), 1, 12, 40);
            Door(P(2), -1, -42, 48, line); Door(P(3), 1, -42, 48, line); Door(P(4), -1, 8, 46, line); Door(P(5), 1, 8, 46, line);
            // lampu sein
            Signal(-1, m.HasCar && m.BlinkLeft, m.HasCar); Signal(1, m.HasCar && m.BlinkRight, m.HasCar);
            g.Restore(st);
        }

        void Poly(PointF[] p, Color fill, Color line)
        {
            using (SolidBrush b = new SolidBrush(fill)) g.FillPolygon(b, p);
            using (Pen pen = new Pen(line, 1f)) { pen.LineJoin = LineJoin.Round; g.DrawPolygon(pen, p); }
        }

        void Panel(Part p, PointF[] pts, Color line, Color fill)
        {
            if (p == Part.On) Poly(pts, A(Accent, 215), Accent);
            else if (p == Part.Broken) Poly(pts, A(Red, 60), Red);
            else Poly(pts, fill, A(line, 150));
        }

        void SideWindow(Part p, int side, float y, float len)
        {
            float x = side < 0 ? -38.5f : 31.5f;
            if (p == Part.Off) Box(x, y, 7, len, 3f, A(Glass, 190));
            else if (p == Part.On) { Box(x, y, 7, len, 3f, Color.FromArgb(255, 10, 12, 16)); Frame(x, y, 7, len, 3f, Accent, 1.4f); }
            else if (p == Part.Broken) Frame(x, y, 7, len, 3f, Red, 1.2f);
            else Box(x, y, 7, len, 3f, Color.FromArgb(40, 128, 138, 155));
        }

        void Door(Part p, int side, float y, float len, Color line)
        {
            if (p == Part.None) return;
            GraphicsState st = g.Save();
            g.TranslateTransform(side * 43.5f, y);
            if (p == Part.On) g.RotateTransform(side < 0 ? 38f : -38f);
            using (Pen pen = new Pen(p == Part.On ? Accent : p == Part.Broken ? A(Red, 180) : A(line, 235), p == Part.On ? 5f : 3f))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                if (p == Part.Broken) pen.DashStyle = DashStyle.Dot;
                g.DrawLine(pen, 0, 2, 0, len - 3);
            }
            g.Restore(st);
        }

        void Signal(int side, bool lit, bool car)
        {
            foreach (float y in new float[] { -119f, 121f })
            {
                float x = side * 35f;
                if (lit)
                {
                    for (int i = 5; i >= 1; i--) using (SolidBrush b = new SolidBrush(A(Accent, 26))) g.FillEllipse(b, x - 4 - i * 3, y - 4 - i * 3, 8 + i * 6, 8 + i * 6);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 255, 200, 90))) g.FillEllipse(b, x - 5, y - 5, 10, 10);
                }
                else using (SolidBrush b = new SolidBrush(Color.FromArgb(car ? 255 : 90, 122, 86, 34))) g.FillEllipse(b, x - 4, y - 4, 8, 8);
            }
        }

        // ------------------------------------------------------------ senjata

        void GunRow(UiGun g, bool sel, string action, float lx, float ry, float lw, float h)
        {
            RowBack(lx, ry, lw, h, sel);
            Str(g.Name, lx + 14, ry, 240, h - 1, 14f, sel, Text1, StringAlignment.Near);
            Str(g.Ammo < 0 ? "\u2014" : g.Ammo + " peluru", lx + 250, ry, 110, h - 1, 13f, false, Text2, StringAlignment.Far);
            if (sel) { Box(lx + lw - 98, ry + h / 2 - 12, 88, 24, 12f, Accent); Str(action, lx + lw - 98, ry + h / 2 - 12.5f, 88, 24, 12.5f, true, AccentDark, StringAlignment.Center); }
            else Str(action, lx + lw - 98, ry, 88, h - 1, 12.5f, false, Text3, StringAlignment.Center);
        }

        void PageGuns(UiModel m, float x, float y)
        {
            float lx = x + 20, lw = PanelW - 40, h = 32, ry = y; int row = 0;
            Section("DIBAWA NIKO", lx + 10, ry, lw - 20); ry += 24;
            if (m.Carried.Count == 0) { Str("Niko tidak membawa senjata.", lx + 14, ry, lw - 28, h, 13f, false, Text3, StringAlignment.Near); ry += h; }
            foreach (UiGun g in m.Carried) { GunRow(g, m.Sel == row, "Simpan", lx, ry, lw, h); ry += h; row++; }
            ry += 12;
            Section("DI BAGASI   " + (m.HasTrunk ? m.InTrunk.Count + " / " + m.TrunkCapacity : ""), lx + 10, ry, lw - 20); ry += 24;
            if (m.InTrunk.Count == 0)
            {
                Str(!m.HasCar ? "Dekati mobil untuk melihat isi bagasinya." : !m.HasTrunk ? "Mobil ini tidak punya bagasi." : "Bagasi kosong.", lx + 14, ry, lw - 28, h, 13f, false, Text3, StringAlignment.Near); ry += h;
            }
            foreach (UiGun g in m.InTrunk) { GunRow(g, m.Sel == row, "Ambil", lx, ry, lw, h); ry += h; row++; }
            if (m.HasTrunk) Str("Bagasi mobil ini di " + (m.TrunkInFront ? "depan (mesin tengah/belakang)" : "belakang") + ". Berdiri di dekatnya, lalu tekan Enter.", lx + 14, y + 516, lw - 28, 22, 12.5f, false, Text2, StringAlignment.Near);
        }

        // ------------------------------------------------------------ handling

        static string Pct(float f) { int p = (int)Math.Round((f - 1f) * 100f); return p == 0 ? "asli" : (p > 0 ? "+" : "\u2212") + Math.Abs(p) + "%"; }

        void Stat(string name, float f, float x, float y, float w, bool dim)
        {
            Str(name, x, y, w, 16, 12f, false, dim ? Text3 : Text2, StringAlignment.Near);
            Str(Pct(f), x, y, w, 16, 12f, true, dim ? Text3 : Math.Abs(f - 1f) < 0.005f ? Text2 : Text1, StringAlignment.Far);
            Box(x, y + 20, w, 4, 2f, Color.FromArgb(34, 255, 255, 255));
            float v = Math.Max(0.06f, Math.Min(1f, 0.5f + (f - 1f)));
            Box(x, y + 20, w * v, 4, 2f, dim ? Color.FromArgb(120, 98, 106, 121) : Math.Abs(f - 1f) < 0.005f ? Text3 : Accent);
            Box(x + w * 0.5f - 0.5f, y + 17, 1f, 10, 0f, Color.FromArgb(90, 255, 255, 255));
        }

        void PageHandling(UiModel m, float x, float y)
        {
            bool ok = m.HasCar && m.HandlingAvailable; float cx = x + 20, cw = PanelW - 40, h = 154;
            for (int i = 0; i < 3; i++)
            {
                HandlingPreset p = UiText.Presets[i]; float cy = y + i * (h + 12); bool sel = m.Sel == i, act = ok && m.Handling == i;
                Box(cx, cy, cw, h, 10f, sel ? A(Accent, 26) : Color.FromArgb(70, 0, 0, 0));
                Frame(cx, cy, cw, h, 10f, sel ? Accent : Color.FromArgb(22, 255, 255, 255), sel ? 1.6f : 1f);
                // tanda pilihan
                using (Pen pen = new Pen(act ? Accent : Text3, 1.8f)) g.DrawEllipse(pen, cx + 18, cy + 18, 18, 18);
                if (act) using (SolidBrush b = new SolidBrush(Accent)) g.FillEllipse(b, cx + 22.5f, cy + 22.5f, 9, 9);
                Str(p.Name, cx + 50, cy + 14, 200, 26, 17f, true, ok ? Text1 : Text3, StringAlignment.Near);
                if (act) { Box(cx + cw - 78, cy + 16, 60, 22, 11f, Accent); Str("Aktif", cx + cw - 78, cy + 15.5f, 60, 22, 12f, true, AccentDark, StringAlignment.Center); }
                Str(p.Desc, cx + 50, cy + 40, cw - 70, 20, 13f, false, ok ? Text2 : Text3, StringAlignment.Near);
                float sw = (cw - 68 - 3 * 18) / 4f, sx = cx + 50, sy = cy + 82;
                float rear = p.FrontBias > 0f ? p.TractionMin * (1f - p.FrontBias) : p.TractionMin;
                Stat("Ban depan", p.TractionMin * (1f + p.FrontBias), sx, sy, sw, !ok);
                Stat("Ban belakang", rear, sx + sw + 18, sy, sw, !ok);
                Stat("Sudut setir", p.Steering, sx + (sw + 18) * 2, sy, sw, !ok);
                Stat("Tenaga", p.Force, sx + (sw + 18) * 3, sy, sw, !ok);
                Str(i == 0 ? "Garis tengah = nilai asli mobil" : i == 1 ? "Rem " + Pct(p.Brake) + ", titik berat lebih rendah" : "Rem tangan " + Pct(p.Handbrake) + ". Pancing dengan rem tangan, lalu balas setirnya.", sx, cy + 120, cw - 70, 18, 12f, false, Text3, StringAlignment.Near);
            }
            Str(ok ? "Berlaku untuk mobil ini saja. Mobil lain di jalan tidak berubah." : m.HasCar ? "Mode handling hanya tersedia untuk mobil." : "Masuk atau dekati mobil untuk memilih mode.",
                cx, y + 3 * (h + 12) + 2, cw, 22, 12.5f, false, ok ? Text2 : Red, StringAlignment.Center);
        }

        // ------------------------------------------------------------ tombol

        void PageKeys(UiModel m, float x, float y)
        {
            float lx = x + 20, lw = PanelW - 40, h = 32.5f; int n = (int)Act.Count + 2;
            for (int i = 0; i < n; i++)
            {
                float ry = y + i * h + (i >= (int)Act.Count ? 12 : 0); bool sel = m.Sel == i;
                if (i == (int)Act.Count) using (Pen p = new Pen(Color.FromArgb(24, 255, 255, 255), 1f)) g.DrawLine(p, lx + 10, ry - 6, lx + lw - 10, ry - 6);
                RowBack(lx, ry, lw, h, sel);
                string name = i < (int)Act.Count ? UiText.ActNames[i] : i == (int)Act.Count ? "Buka / tutup menu ini" : "Kembalikan semua tombol bawaan";
                Str(name, lx + 14, ry, 300, h - 1, 14f, sel, Text1, StringAlignment.Near);
                if (i == n - 1) continue;
                string key = i < (int)Act.Count ? m.Keys[i] : m.MenuKey;
                if (sel && m.Capturing)
                {
                    Box(lx + lw - 170, ry + 5, 160, 24, 6f, Accent);
                    Str("Tekan tombol baru\u2026", lx + lw - 170, ry + 4.5f, 160, 24, 12.5f, true, AccentDark, StringAlignment.Center);
                }
                else
                {
                    KeyCap(key, lx + lw - 10, ry + h / 2, false, string.IsNullOrEmpty(key));
                    if (string.IsNullOrEmpty(key)) Str("belum diatur", lx + lw - 170, ry, 122, h - 1, 12f, false, Text3, StringAlignment.Far);
                }
            }
        }

        // ------------------------------------------------------------ pengaturan

        void PageSettings(UiModel m, float x, float y)
        {
            float lx = x + 20, lw = PanelW - 40, h = 62;
            for (int i = 0; i < UiText.SettingNames.Length; i++)
            {
                float ry = y + i * (h + 4); bool sel = m.Sel == i;
                RowBack(lx, ry, lw, h, sel);
                Str(UiText.SettingNames[i], lx + 14, ry + 10, lw - 130, 22, 14.5f, sel, Text1, StringAlignment.Near);
                Str(UiText.SettingHints[i], lx + 14, ry + 31, lw - 130, 20, 12.5f, false, Text2, StringAlignment.Near);
                if (i < 3)
                {
                    bool on = i < m.SettingOn.Length && m.SettingOn[i]; float tx = lx + lw - 58, ty = ry + h / 2 - 12;
                    Box(tx, ty, 44, 24, 12f, on ? Accent : Color.FromArgb(255, 56, 63, 77));
                    using (SolidBrush b = new SolidBrush(on ? AccentDark : Color.FromArgb(255, 170, 178, 192))) g.FillEllipse(b, on ? tx + 23 : tx + 3, ty + 3, 18, 18);
                }
                else if (i < m.SettingValues.Length && m.SettingValues[i].Length > 0)
                    KeyCap(m.SettingValues[i], lx + lw - 14, ry + h / 2, false, false);
            }
        }

        // ------------------------------------------------------------ kaki

        float Hint(string key, string text, float x, float yc)
        {
            float w = KeyCap(key, x + Math.Max(30f, Measure(key, 12f, true) + 18f), yc, false, false);
            Str(text, x + w + 7, yc - 11, 120, 21, 12.5f, false, Text2, StringAlignment.Near);
            return x + w + 7 + Measure(text, 12.5f, false) + 18;
        }

        void Footer(UiModel m, float x, float y)
        {
            using (Pen p = new Pen(Color.FromArgb(26, 255, 255, 255), 1f)) g.DrawLine(p, x + 20, y, x + PanelW - 20, y);
            float yc = y + 25, hx = x + 20;
            if (m.Capturing) { hx = Hint("Esc", "Batal", hx, yc); Str("Tekan tombol apa saja di keyboard untuk aksi ini.", hx, yc - 11, 400, 21, 12.5f, false, Accent, StringAlignment.Near); return; }
            if (!string.IsNullOrEmpty(m.Notice)) { Str(m.Notice, x + 20, yc - 11, PanelW - 40, 21, 13f, true, m.NoticeIsWarning ? Accent : Text1, StringAlignment.Near); return; }
            hx = Hint("\u2191 \u2193", "Pilih", hx, yc);
            hx = Hint("\u2190 \u2192", "Pindah halaman", hx, yc);
            hx = Hint("Enter", m.Tab == Tab.Tombol ? "Ubah" : m.Tab == Tab.Handling ? "Pakai" : m.Tab == Tab.Pengaturan ? "Ganti" : m.Tab == Tab.Senjata ? "Simpan/ambil" : "Buka/tutup", hx, yc);
            if (m.Tab == Tab.Tombol) hx = Hint("Del", "Kosongkan", hx, yc);
            else hx = Hint("Backspace", "Tutup", hx, yc);
        }

        // ------------------------------------------------------------ notifikasi kecil

        public const int ToastW = 420, ToastH = 56;

        public void RenderToast(float scale, string text, bool warn)
        {
            Begin(scale, ToastW, ToastH);
            float w = Math.Min(ToastW - 16, Measure(text, 15f, true) + 62), x = (ToastW - w) / 2f, y = 8, h = 38;
            Box(x, y + 2, w, h, 19f, Color.FromArgb(70, 0, 0, 0));
            Box(x, y, w, h, 19f, Color.FromArgb(236, 18, 21, 28));
            Frame(x, y, w, h, 19f, Color.FromArgb(40, 255, 255, 255), 1f);
            using (SolidBrush b = new SolidBrush(warn ? Red : Accent)) g.FillEllipse(b, x + 18, y + h / 2 - 5, 10, 10);
            Str(text, x + 38, y - 0.5f, w - 50, h, 15f, true, Text1, StringAlignment.Near);
            g.Flush();
        }

        // ------------------------------------------------------------ bitmap -> DDS (A8R8G8B8)

        byte[] buffer;

        public byte[] ToDds()
        {
            int w = bmp.Width, h = bmp.Height, size = 128 + w * h * 4;
            if (buffer == null || buffer.Length != size)
            {
                buffer = new byte[size];
                Put(0, 0x20534444); Put(4, 124); Put(8, 0x100F); Put(12, h); Put(16, w); Put(20, w * 4); Put(28, 1);
                Put(76, 32); Put(80, 0x41); Put(88, 32); Put(92, 0x00FF0000); Put(96, 0x0000FF00); Put(100, 0x000000FF); Put(104, unchecked((int)0xFF000000));
                Put(108, 0x1000);
            }
            BitmapData d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { for (int y = 0; y < h; y++) Marshal.Copy((IntPtr)(d.Scan0.ToInt64() + (long)y * d.Stride), buffer, 128 + y * w * 4, w * 4); }
            finally { bmp.UnlockBits(d); }
            return buffer;
        }

        void Put(int o, int v) { BitConverter.GetBytes(v).CopyTo(buffer, o); }
    }
}
