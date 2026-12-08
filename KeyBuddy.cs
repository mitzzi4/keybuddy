// KeyBuddy: paint avatar sit on screen, smack keyboard when you type.
// Build: build.cmd  (avatar.png gets baked into exe)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// ===================== settings (%APPDATA%\KeyBuddy\settings.ini) =====================
class Cfg
{
    public double Scale = 0;       // 0 = guess from DPI
    public bool ShowKeys = true;
    public double KeyLife = 1.4;
    public int MaxKeys = 10;
    public bool Silly = true;
    public bool Sleep = true;
    public int SleepSec = 30;
    public int OffR = 12, OffB = 0; // avatar distance from bottom-right of work area

    public static string Dir()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KeyBuddy");
    }
    static string FilePath() { return Path.Combine(Dir(), "settings.ini"); }
    public static string AvatarFile() { return Path.Combine(Dir(), "avatar.png"); }

    public static Cfg Load()
    {
        Cfg c = new Cfg();
        CultureInfo ci = CultureInfo.InvariantCulture;
        try
        {
            foreach (string line in File.ReadAllLines(FilePath()))
            {
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                switch (k)
                {
                    case "Scale": c.Scale = double.Parse(v, ci); break;
                    case "ShowKeys": c.ShowKeys = v == "1"; break;
                    case "KeyLife": c.KeyLife = double.Parse(v, ci); break;
                    case "MaxKeys": c.MaxKeys = int.Parse(v, ci); break;
                    case "Silly": c.Silly = v == "1"; break;
                    case "Sleep": c.Sleep = v == "1"; break;
                    case "SleepSec": c.SleepSec = int.Parse(v, ci); break;
                    case "OffR": c.OffR = int.Parse(v, ci); break;
                    case "OffB": c.OffB = int.Parse(v, ci); break;
                }
            }
        }
        catch { }
        return c;
    }

    public void Save()
    {
        CultureInfo ci = CultureInfo.InvariantCulture;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath()));
            File.WriteAllLines(FilePath(), new string[] {
                "Scale=" + Scale.ToString(ci), "ShowKeys=" + (ShowKeys ? 1 : 0), "KeyLife=" + KeyLife.ToString(ci),
                "MaxKeys=" + MaxKeys, "Silly=" + (Silly ? 1 : 0), "Sleep=" + (Sleep ? 1 : 0),
                "SleepSec=" + SleepSec, "OffR=" + OffR, "OffB=" + OffB });
        }
        catch { }
    }
}

class Cap { public string Text; public double Born, X, Y, TX, Tilt0, Tilt; public bool Combo; }

class Part
{
    public const int STAR = 0, TEXT = 1, CAP = 2, LINE = 3, DROP = 4;
    public int Kind; public string Text;
    public double X, Y, VX, VY, G, Born, Life, Rot, VR, Size = 1, Grow;
}

// ===================== rig: where hands / eyes / neck are on a custom avatar =====================
// coords = pixels of %APPDATA%\KeyBuddy\avatar.png. saved in rig.ini next to it.
class Rig
{
    public Rectangle[] Box = new Rectangle[4]; // left hand, right hand, left eye, right eye
    public int Neck = -1;                      // head / body split row, -1 = none
    static readonly string[] KEYS = { "HandL", "HandR", "EyeL", "EyeR" };

    public static string FilePath() { return Path.Combine(Cfg.Dir(), "rig.ini"); }
    public static bool Has(Rectangle r) { return r.Width > 0 && r.Height > 0; }
    public bool IsSet(int i) { return i < 4 ? Has(Box[i]) : Neck >= 0; }
    public void Clear(int i) { if (i < 4) Box[i] = Rectangle.Empty; else Neck = -1; }

    public Rig Copy()
    {
        Rig r = new Rig();
        Array.Copy(Box, r.Box, 4);
        r.Neck = Neck;
        return r;
    }

    static int P(string s) { return int.Parse(s.Trim(), CultureInfo.InvariantCulture); }

    public static Rig Load(string path)
    {
        Rig r = new Rig();
        try
        {
            foreach (string line in File.ReadAllLines(path))
            {
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string k = line.Substring(0, i).Trim();
                string[] v = line.Substring(i + 1).Split(',');
                if (k == "Neck") { r.Neck = P(v[0]); continue; }
                int idx = Array.IndexOf(KEYS, k);
                if (idx >= 0 && v.Length == 4) r.Box[idx] = new Rectangle(P(v[0]), P(v[1]), P(v[2]), P(v[3]));
            }
        }
        catch { }
        return r;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Cfg.Dir());
            List<string> lines = new List<string>();
            for (int i = 0; i < 4; i++)
                if (Has(Box[i])) lines.Add(KEYS[i] + "=" + Box[i].X + "," + Box[i].Y + "," + Box[i].Width + "," + Box[i].Height);
            if (Neck >= 0) lines.Add("Neck=" + Neck);
            File.WriteAllLines(FilePath(), lines.ToArray());
        }
        catch { }
    }

    public static void Delete() { try { File.Delete(FilePath()); } catch { } }
}

// rig editor: drag boxes on the picture, like auto-rig markers
class RigForm : Form
{
    static readonly string[] NAMES = { "Left hand", "Right hand", "Left eye", "Right eye", "Neck" };
    static readonly string[] TIPS = {
        "Drag a box around the hand on the LEFT side of the picture.",
        "Drag a box around the hand on the RIGHT side of the picture.",
        "Drag a tight box around the LEFT eye.",
        "Drag a tight box around the RIGHT eye.",
        "Click where the head ends. Above the line bobs, below stays put." };
    static readonly Color[] COLS = {
        Color.FromArgb(255, 70, 70), Color.FromArgb(255, 150, 0), Color.FromArgb(30, 160, 255),
        Color.FromArgb(150, 90, 255), Color.FromArgb(0, 190, 90) };
    const int M = 10;

    class View : Panel { public View() { DoubleBuffered = true; } }

    public readonly Rig Rig;
    readonly Bitmap img;
    readonly int z;
    readonly View view;
    readonly RadioButton[] radios = new RadioButton[5];
    readonly Label tip;
    int step;
    bool drag;
    Point a, b;

    public RigForm(Bitmap image, Rig start)
    {
        img = image;
        Rig = start.Copy();
        Text = "Rig your buddy";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        Font = new Font("Segoe UI", 10f);
        z = Math.Max(1, Math.Min(4, 460 / Math.Max(img.Width, img.Height)));

        TableLayoutPanel t = new TableLayoutPanel();
        t.ColumnCount = 2; t.AutoSize = true;
        Controls.Add(t);

        tip = new Label();
        tip.AutoSize = true; tip.MaximumSize = new Size(img.Width * z + 2 * M + 200, 0);
        tip.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        tip.Margin = new Padding(3, 0, 3, 8);
        t.Controls.Add(tip); t.SetColumnSpan(tip, 2);

        view = new View();
        view.Size = new Size(img.Width * z + 2 * M, img.Height * z + 2 * M);
        view.BackColor = Color.FromArgb(70, 70, 70);
        view.Cursor = Cursors.Cross;
        view.Paint += OnView;
        view.MouseDown += (s, e) => { if (e.Button != MouseButtons.Left) return; drag = true; a = b = ToImg(e.Location); view.Invalidate(); };
        view.MouseMove += (s, e) => { if (!drag) return; b = ToImg(e.Location); view.Invalidate(); };
        view.MouseUp += (s, e) => { if (drag) { b = ToImg(e.Location); Drop(); } };
        t.Controls.Add(view);

        FlowLayoutPanel side = new FlowLayoutPanel();
        side.FlowDirection = FlowDirection.TopDown; side.WrapContents = false; side.AutoSize = true;
        side.Margin = new Padding(12, 0, 0, 0);
        for (int i = 0; i < 5; i++)
        {
            FlowLayoutPanel line = new FlowLayoutPanel(); line.AutoSize = true; line.WrapContents = false; line.Margin = new Padding(0);
            Panel sw = new Panel(); sw.Size = new Size(14, 14); sw.BackColor = COLS[i]; sw.Margin = new Padding(3, 7, 0, 0);
            RadioButton r = new RadioButton(); r.Text = NAMES[i]; r.AutoSize = true;
            int k = i;
            r.CheckedChanged += delegate { if (r.Checked) { step = k; UpdateTip(); view.Invalidate(); } };
            radios[i] = r;
            line.Controls.Add(sw); line.Controls.Add(r);
            side.Controls.Add(line);
        }
        Button bClr = new Button(); bClr.Text = "Clear this"; bClr.AutoSize = true; bClr.Margin = new Padding(3, 12, 3, 3);
        bClr.Click += delegate { Rig.Clear(step); UpdateTip(); view.Invalidate(); };
        Button bAll = new Button(); bAll.Text = "Clear all"; bAll.AutoSize = true;
        bAll.Click += delegate { for (int i = 0; i < 5; i++) Rig.Clear(i); radios[0].Checked = true; UpdateTip(); view.Invalidate(); };
        Label note = new Label(); note.AutoSize = true; note.MaximumSize = new Size(190, 0); note.Margin = new Padding(3, 12, 3, 3);
        note.ForeColor = Color.DimGray;
        note.Text = "Skip what your drawing doesn't have. Hands smack keys, eyes blink and squint, head bobs over the neck.";
        side.Controls.Add(bClr); side.Controls.Add(bAll); side.Controls.Add(note);
        t.Controls.Add(side);

        FlowLayoutPanel btns = new FlowLayoutPanel(); btns.AutoSize = true; btns.Margin = new Padding(0, 10, 0, 0);
        Button ok = new Button(); ok.Text = "Done"; ok.AutoSize = true; ok.DialogResult = DialogResult.OK;
        Button no = new Button(); no.Text = "Cancel"; no.AutoSize = true; no.DialogResult = DialogResult.Cancel;
        btns.Controls.Add(ok); btns.Controls.Add(no);
        t.Controls.Add(btns); t.SetColumnSpan(btns, 2);
        CancelButton = no;

        int first = 0;
        while (first < 4 && Rig.IsSet(first)) first++;
        radios[first].Checked = true;
        UpdateTip();
    }

    void UpdateTip()
    {
        tip.Text = (step + 1) + "/5  " + TIPS[step] + (Rig.IsSet(step) ? "  (done - drag again to redo)" : "");
    }

    Point ToImg(Point p)
    {
        return new Point(Math.Max(0, Math.Min(img.Width, (p.X - M) / z)), Math.Max(0, Math.Min(img.Height, (p.Y - M) / z)));
    }

    Rectangle Live()
    {
        int x0 = Math.Min(a.X, b.X), y0 = Math.Min(a.Y, b.Y);
        return new Rectangle(x0, y0, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    void Drop()
    {
        drag = false;
        if (step < 4)
        {
            Rectangle r = Live();
            if (r.Width < 3 || r.Height < 3) { view.Invalidate(); return; } // too tiny, ignore
            Rig.Box[step] = r;
        }
        else Rig.Neck = b.Y;
        for (int k = 1; k <= 5; k++)
        {
            int j = (step + k) % 5;
            if (!Rig.IsSet(j)) { radios[j].Checked = true; break; }
        }
        UpdateTip();
        view.Invalidate();
    }

    void OnView(object s, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        int w = img.Width * z, h = img.Height * z;
        using (SolidBrush c1 = new SolidBrush(Color.FromArgb(200, 200, 200)))
        using (SolidBrush c2 = new SolidBrush(Color.FromArgb(235, 235, 235)))
            for (int y = 0; y < h; y += 8)
                for (int x = 0; x < w; x += 8)
                    g.FillRectangle(((x + y) / 8) % 2 == 0 ? c1 : c2, M + x, M + y, Math.Min(8, w - x), Math.Min(8, h - y));
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(img, M, M, w, h);
        g.PixelOffsetMode = PixelOffsetMode.Default;

        for (int i = 0; i < 5; i++)
        {
            bool live = drag && i == step;
            if (!live && !Rig.IsSet(i)) continue;
            Color col = COLS[i];
            int pw = i == step ? 3 : 2;
            using (Pen p = new Pen(col, pw))
            using (SolidBrush f = new SolidBrush(Color.FromArgb(55, col)))
            {
                Rectangle lab;
                if (i < 4)
                {
                    Rectangle r = live ? Live() : Rig.Box[i];
                    Rectangle sr = new Rectangle(M + r.X * z, M + r.Y * z, r.Width * z, r.Height * z);
                    g.FillRectangle(f, sr);
                    g.DrawRectangle(p, sr);
                    lab = new Rectangle(sr.X, sr.Y - 18, 0, 0);
                }
                else
                {
                    int y = M + (live ? b.Y : Rig.Neck) * z;
                    p.DashStyle = DashStyle.Dash;
                    g.DrawLine(p, M, y, M + w, y);
                    lab = new Rectangle(M, y - 18, 0, 0);
                }
                using (Font lf = new Font("Segoe UI", 8f, FontStyle.Bold))
                {
                    SizeF sz = g.MeasureString(NAMES[i], lf);
                    int ly = Math.Max(0, lab.Y);
                    using (SolidBrush bg = new SolidBrush(col)) g.FillRectangle(bg, lab.X, ly, sz.Width + 2, 16);
                    g.DrawString(NAMES[i], lf, Brushes.White, lab.X + 1, ly + 1);
                }
            }
        }
    }
}

class Buddy : Form
{
    // ---- drawing numbers (avatar.png coords minus its ink box) ----
    const int PAD = 12, EDGE = 2, CLOSE_R = 7;
    const int LW = 440, TOP = 50;
    static readonly Rectangle HAND_L = new Rectangle(28, 161, 48, 20);
    static readonly Rectangle HAND_R = new Rectangle(124, 159, 45, 23);
    static readonly Rectangle EYE_L = new Rectangle(61, 85, 11, 23);
    static readonly Rectangle EYE_R = new Rectangle(116, 89, 14, 21);
    const int SEAM = 152; // head / body split row

    Cfg cfg;
    static readonly double[] SIZES = { 0.5, 0.75, 1, 1.5, 2 };
    static readonly string[] SIZE_NAMES = { "Tiny", "Small", "Medium", "Large", "Huge" };
    static string SizeName(double z) { return SIZE_NAMES[SizeIndex(z)]; }
    static int SizeIndex(double z)
    {
        int best = 0;
        for (int i = 1; i < SIZES.Length; i++) if (Math.Abs(SIZES[i] - z) < Math.Abs(SIZES[best] - z)) best = i;
        return best;
    }

    Bitmap head, headBuf, body, handL, handR, canvas;
    int avW, avH, LH, seam;
    double scale = 1;
    bool custom; // user drawing: parts only where the rig says
    Rectangle hL, hR, eL, eR;
    readonly Color[] eyeSkin = { Color.White, Color.White }, eyeInk = { Color.Black, Color.Black };

    readonly List<Cap> caps = new List<Cap>();
    readonly List<Part> parts = new List<Part>();
    readonly List<double> keyTimes = new List<double>();
    readonly List<double> pokes = new List<double>();
    readonly double[] handT = { -9, -9 };
    readonly int[] handDx = { 0, 0 };
    readonly HashSet<int> down = new HashSet<int>();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Random rnd = new Random();
    readonly Font capFont = new Font("Segoe UI", 8f, FontStyle.Bold);
    readonly Font bigFont = new Font("Segoe UI", 11f, FontStyle.Bold);
    readonly Dictionary<string, int> capW = new Dictionary<string, int>();
    Graphics measure;

    double lastT, jumpT = -9, jumpH, shakeT = -9, shakeDur, shakeAmp, squintT = -9;
    double lastKeyT = -9, lastActive, lastAnim = -9, nextBlink = 2, blinkUntil, nextZ;
    bool dirty = true, wasSleeping;
    int tick, winX, winY;

    NotifyIcon tray;
    ContextMenuStrip menu;
    Timer timer;
    Form settingsForm;
    static IntPtr hook;
    static HookProc hookProc;

    public Buddy(Bitmap src, bool isCustom, Rig rig)
    {
        cfg = Cfg.Load();
        LoadAvatar(src, isCustom, rig);
        LH = avH + TOP;
        canvas = new Bitmap(LW, LH, PixelFormat.Format32bppArgb);
        measure = Graphics.FromImage(new Bitmap(1, 1));
        measure.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        double s = cfg.Scale;
        if (s < 0.5 || s > 4)
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) s = Math.Max(1, Math.Round(g.DpiX / 96.0));
        SetScale(s);
    }

    // ---- ink finder: works for any picture ----
    // transparent png: ink = opaque pixels. else: ink = differs from border color.
    static bool[] Ink(int[] px, int w, int h, out int bg, out bool useAlpha)
    {
        int n = w * h, clear = 0;
        for (int i = 0; i < n; i++) if (((px[i] >> 24) & 255) < 128) clear++;
        useAlpha = clear > n / 50;
        bg = unchecked((int)0xFFFFFFFF);
        int br = 255, bgg = 255, bb = 255;
        if (!useAlpha)
        {
            long r = 0, g = 0, b = 0, c = 0;
            for (int x = 0; x < w; x++) foreach (int y in new int[] { 0, h - 1 }) { int p = px[y * w + x]; r += (p >> 16) & 255; g += (p >> 8) & 255; b += p & 255; c++; }
            for (int y = 0; y < h; y++) foreach (int x in new int[] { 0, w - 1 }) { int p = px[y * w + x]; r += (p >> 16) & 255; g += (p >> 8) & 255; b += p & 255; c++; }
            br = (int)(r / c); bgg = (int)(g / c); bb = (int)(b / c);
            bg = Color.FromArgb(255, br, bgg, bb).ToArgb();
        }
        bool[] ink = new bool[n];
        for (int i = 0; i < n; i++)
        {
            int p = px[i];
            if (((p >> 24) & 255) < 128) continue;
            if (useAlpha) { ink[i] = true; continue; }
            int d = Math.Abs(((p >> 16) & 255) - br) + Math.Abs(((p >> 8) & 255) - bgg) + Math.Abs((p & 255) - bb);
            ink[i] = d > 90;
        }
        return ink;
    }

    // any image in -> cropped to the drawing, sized like the original buddy (fits 200x222)
    public static Bitmap Normalize(Image raw)
    {
        double pre = Math.Min(1.0, 1600.0 / Math.Max(raw.Width, raw.Height));
        int pw = Math.Max(1, (int)(raw.Width * pre)), ph = Math.Max(1, (int)(raw.Height * pre));
        using (Bitmap a = new Bitmap(pw, ph, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(a))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(raw, 0, 0, pw, ph);
            }
            int[] px = ReadPixels(a);
            int bg; bool useAlpha;
            bool[] ink = Ink(px, pw, ph, out bg, out useAlpha);
            int minx = pw, miny = ph, maxx = -1, maxy = -1;
            for (int y = 0; y < ph; y++)
                for (int x = 0; x < pw; x++)
                    if (ink[y * pw + x])
                    {
                        if (x < minx) minx = x; if (x > maxx) maxx = x;
                        if (y < miny) miny = y; if (y > maxy) maxy = y;
                    }
            if (maxx < 0) return null;
            int cw = maxx - minx + 1, ch = maxy - miny + 1;
            double f = Math.Min(200.0 / cw, 222.0 / ch);
            int dw = Math.Max(1, (int)Math.Round(cw * f)), dh = Math.Max(1, (int)Math.Round(ch * f));
            const int M = 3;
            Bitmap o = new Bitmap(dw + 2 * M, dh + 2 * M, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(o))
            using (ImageAttributes ia = new ImageAttributes())
            {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.Clear(useAlpha ? Color.Transparent : Color.FromArgb(bg));
                bool down = f < 1;
                g.InterpolationMode = down ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = down ? PixelOffsetMode.HighQuality : PixelOffsetMode.Half;
                g.DrawImage(a, new Rectangle(M, M, dw, dh), minx, miny, cw, ch, GraphicsUnit.Pixel, ia);
            }
            return o;
        }
    }

    void ReloadAvatar(Bitmap src, bool isCustom, Rig rig)
    {
        LoadAvatar(src, isCustom, rig);
        LH = avH + TOP;
        canvas.Dispose();
        canvas = new Bitmap(LW, LH, PixelFormat.Format32bppArgb);
        caps.Clear(); parts.Clear();
        MakeFrame();
        dirty = true;
        Jump(10); Say("!", 0, 1);
    }

    // ===================== avatar prep =====================
    void LoadAvatar(Bitmap src, bool isCustom, Rig rig)
    {
        custom = isCustom;
        int w = src.Width, h = src.Height;
        int[] px = ReadPixels(src);
        int bg = unchecked((int)0xFFFFFFFF);
        bool useAlpha = false;
        bool[] dark;
        if (custom) dark = Ink(px, w, h, out bg, out useAlpha);
        else
        {
            dark = new bool[w * h];
            for (int i = 0; i < w * h; i++)
            {
                int c = px[i];
                int lum = ((c >> 16) & 255) + ((c >> 8) & 255) + (c & 255);
                dark[i] = ((c >> 24) & 255) > 128 && lum < 384;
            }
        }
        int minx = w, miny = h, maxx = -1, maxy = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (dark[y * w + x])
                {
                    if (x < minx) minx = x; if (x > maxx) maxx = x;
                    if (y < miny) miny = y; if (y > maxy) maxy = y;
                }
        if (maxx < 0) { minx = 0; miny = 0; maxx = w - 1; maxy = h - 1; }
        int ox = minx - PAD, oy = miny - PAD;
        avW = maxx - minx + 1 + PAD * 2; avH = maxy - miny + 1 + PAD * 2;
        int n = avW * avH;
        bool[] d = new bool[n];
        int[] col = new int[n];
        for (int y = 0; y < avH; y++)
            for (int x = 0; x < avW; x++)
            {
                int sx = x + ox, sy = y + oy;
                bool inside = sx >= 0 && sy >= 0 && sx < w && sy < h;
                d[y * avW + x] = inside && dark[sy * w + sx];
                col[y * avW + x] = inside ? px[sy * w + sx] : 0;
            }
        // close gaps in lines (hair!), then fill everything not reachable from outside
        bool[] closed = Erode(Dilate(d, CLOSE_R), CLOSE_R);
        bool[] outside = new bool[n];
        Stack<int> st = new Stack<int>();
        for (int x = 0; x < avW; x++) { st.Push(x); st.Push((avH - 1) * avW + x); }
        for (int y = 0; y < avH; y++) { st.Push(y * avW); st.Push(y * avW + avW - 1); }
        while (st.Count > 0)
        {
            int i = st.Pop();
            if (outside[i] || closed[i]) continue;
            outside[i] = true;
            int x = i % avW, y = i / avW;
            if (x > 0) st.Push(i - 1); if (x < avW - 1) st.Push(i + 1);
            if (y > 0) st.Push(i - avW); if (y < avH - 1) st.Push(i + avW);
        }
        bool[] solid = new bool[n];
        for (int i = 0; i < n; i++) solid[i] = !outside[i] || d[i];
        bool[] halo = Dilate(solid, EDGE);
        int[] o = new int[n];
        const int OPAQUE = unchecked((int)0xFF000000);
        for (int i = 0; i < n; i++)
        {
            if (!custom) { o[i] = d[i] ? OPAQUE : (halo[i] ? unchecked((int)0xFFFFFFFF) : 0); continue; }
            bool opaque = ((col[i] >> 24) & 255) >= 128;
            if (d[i]) o[i] = col[i] | OPAQUE;                                   // lines: own color
            else if (!outside[i]) o[i] = opaque && !useAlpha ? col[i] | OPAQUE : bg; // inside: filled
            else if (halo[i]) o[i] = bg;                                        // sticker edge
            else o[i] = 0;
        }

        if (!custom)
        {
            hL = Off(HAND_L); hR = Off(HAND_R); eL = Off(EYE_L); eR = Off(EYE_R);
            seam = SEAM + PAD;
            for (int i = 0; i < 2; i++) { eyeSkin[i] = Color.White; eyeInk[i] = Color.Black; }
            handL = Cut(o, hL);
            handR = Cut(o, hR);
            Erase(o, hL, -1); Erase(o, hR, -1);
            head = Cut(o, new Rectangle(0, 0, avW, seam));
            body = Cut(o, new Rectangle(0, seam, avW, avH - seam));
        }
        else
        {
            // user drawing: rig marks (avatar.png px) -> buddy px. no rig = whole thing bounces
            Rig rg = rig ?? new Rig();
            Rectangle all = new Rectangle(0, 0, avW, avH);
            Func<Rectangle, Rectangle> map = r => Rig.Has(r)
                ? Rectangle.Intersect(new Rectangle(r.X - ox, r.Y - oy, r.Width, r.Height), all) : Rectangle.Empty;
            Rectangle mL = map(rg.Box[0]), mR = map(rg.Box[1]);
            eL = map(rg.Box[2]); eR = map(rg.Box[3]);
            for (int i = 0; i < 2; i++)
            {
                Rectangle e = i == 0 ? eL : eR;
                if (!Rig.Has(e)) continue;
                eyeSkin[i] = RingColor(o, e, Color.White);
                eyeInk[i] = InkColor(o, e, eyeSkin[i]);
            }
            int fillL = RingColor(o, mL, Color.FromArgb(bg)).ToArgb(), fillR = RingColor(o, mR, Color.FromArgb(bg)).ToArgb();
            handL = Rig.Has(mL) ? Cut(o, mL) : null;
            handR = Rig.Has(mR) ? Cut(o, mR) : null;
            if (handL != null) Erase(o, mL, fillL);
            if (handR != null) Erase(o, mR, fillR);
            hL = handL != null ? mL : new Rectangle(avW / 5, avH * 3 / 4, avW / 4, avH / 10);
            hR = handR != null ? mR : new Rectangle(avW * 11 / 20, avH * 3 / 4, avW / 4, avH / 10);
            seam = rg.Neck >= 0 ? Math.Max(PAD, Math.Min(avH, rg.Neck - oy)) : avH;
            head = Cut(o, new Rectangle(0, 0, avW, seam));
            body = seam < avH ? Cut(o, new Rectangle(0, seam, avW, avH - seam)) : null;
        }
        headBuf = new Bitmap(avW, seam, PixelFormat.Format32bppArgb);
    }

    static Rectangle Off(Rectangle r) { r.Offset(PAD, PAD); return r; }

    bool[] Dilate(bool[] a, int r) { return Morph(a, r, true); }
    bool[] Erode(bool[] a, int r) { return Morph(a, r, false); }
    bool[] Morph(bool[] a, int r, bool grow)
    {
        List<int> ofs = new List<int>();
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                if (dx * dx + dy * dy <= r * r) { ofs.Add(dx); ofs.Add(dy); }
        bool[] b = new bool[a.Length];
        for (int y = 0; y < avH; y++)
            for (int x = 0; x < avW; x++)
            {
                bool v = !grow;
                for (int k = 0; k < ofs.Count; k += 2)
                {
                    int xx = x + ofs[k], yy = y + ofs[k + 1];
                    bool p = xx >= 0 && yy >= 0 && xx < avW && yy < avH && a[yy * avW + xx];
                    if (grow && p) { v = true; break; }
                    if (!grow && !p) { v = false; break; }
                }
                b[y * avW + x] = v;
            }
        return b;
    }

    Bitmap Cut(int[] o, Rectangle r)
    {
        int[] p = new int[r.Width * r.Height];
        for (int y = 0; y < r.Height; y++)
            for (int x = 0; x < r.Width; x++)
            {
                int sx = r.X + x, sy = r.Y + y;
                if (sx < avW && sy < avH) p[y * r.Width + x] = o[sy * avW + sx];
            }
        return WritePixels(p, r.Width, r.Height);
    }

    void Erase(int[] o, Rectangle r, int fill)
    {
        for (int y = r.Top; y < Math.Min(r.Bottom, avH); y++)
            for (int x = r.Left; x < Math.Min(r.Right, avW); x++)
                if (o[y * avW + x] != 0) o[y * avW + x] = fill;
    }

    // most common color just outside a box (skin around an eye, body behind a hand)
    Color RingColor(int[] o, Rectangle r, Color fallback)
    {
        if (!Rig.Has(r)) return fallback;
        Dictionary<int, int> cnt = new Dictionary<int, int>();
        Dictionary<int, long[]> sum = new Dictionary<int, long[]>();
        Action<int, int> add = (x, y) =>
        {
            if (x < 0 || y < 0 || x >= avW || y >= avH) return;
            int p = o[y * avW + x];
            if (((p >> 24) & 255) < 128) return;
            int key = (((p >> 19) & 31) << 10) | (((p >> 11) & 31) << 5) | ((p >> 3) & 31);
            int c; cnt.TryGetValue(key, out c); cnt[key] = c + 1;
            long[] s;
            if (!sum.TryGetValue(key, out s)) { s = new long[3]; sum[key] = s; }
            s[0] += (p >> 16) & 255; s[1] += (p >> 8) & 255; s[2] += p & 255;
        };
        for (int d = 1; d <= 2; d++)
        {
            for (int x = r.Left - d; x < r.Right + d; x++) { add(x, r.Top - d); add(x, r.Bottom - 1 + d); }
            for (int y = r.Top; y < r.Bottom; y++) { add(r.Left - d, y); add(r.Right - 1 + d, y); }
        }
        int best = -1, bc = 0;
        foreach (KeyValuePair<int, int> kv in cnt) if (kv.Value > bc) { bc = kv.Value; best = kv.Key; }
        if (best < 0) return fallback;
        long[] t = sum[best];
        return Color.FromArgb(255, (int)(t[0] / bc), (int)(t[1] / bc), (int)(t[2] / bc));
    }

    // darkest pixel in the box = line color; if it's too close to skin, plain black/white
    Color InkColor(int[] o, Rectangle r, Color skin)
    {
        int best = 0, bl = 9999;
        for (int y = r.Top; y < r.Bottom; y++)
            for (int x = r.Left; x < r.Right; x++)
            {
                int p = o[y * avW + x];
                if (((p >> 24) & 255) < 128) continue;
                int l = ((p >> 16) & 255) + ((p >> 8) & 255) + (p & 255);
                if (l < bl) { bl = l; best = p; }
            }
        int sl = skin.R + skin.G + skin.B;
        if (bl == 9999 || Math.Abs(bl - sl) < 120) return sl > 382 ? Color.Black : Color.White;
        return Color.FromArgb(255, Color.FromArgb(best));
    }

    static int[] ReadPixels(Bitmap b)
    {
        BitmapData bd = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int[] p = new int[b.Width * b.Height];
        for (int y = 0; y < b.Height; y++) Marshal.Copy(bd.Scan0 + y * bd.Stride, p, y * b.Width, b.Width);
        b.UnlockBits(bd);
        return p;
    }

    static Bitmap WritePixels(int[] p, int w, int h)
    {
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        BitmapData bd = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++) Marshal.Copy(p, y * w, bd.Scan0 + y * bd.Stride, w);
        b.UnlockBits(bd);
        return b;
    }

    // ===================== keys =====================
    static readonly HashSet<int> LeftKeys = new HashSet<int>(new int[] {
        '1','2','3','4','5','Q','W','E','R','T','A','S','D','F','G','Z','X','C','V','B',
        0x09, 0x14, 0xA0, 0xA2, 0xA4, 0x5B, 0x1B, 0xC0, 0x70, 0x71, 0x72, 0x73, 0x74, 0x75 });

    static bool IsMod(int vk) { return (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C || (vk >= 0x10 && vk <= 0x12); }
    bool Held(int a, int b) { return down.Contains(a) || down.Contains(b); }
    double Now() { return clock.Elapsed.TotalSeconds; }
    int AvX() { return (LW - avW) / 2; }
    bool Sleeping(double now) { return cfg.Silly && cfg.Sleep && now - lastActive > cfg.SleepSec; }

    bool Frenzy(double now)
    {
        int c = 0;
        foreach (double t in keyTimes) if (now - t < 1.0) c++;
        return c >= 8;
    }

    void OnKeyDown(int vk)
    {
        if (down.Contains(vk)) return; // held key, no repeat
        down.Add(vk);
        double now = Now();
        bool silly = cfg.Silly;
        if (Sleeping(now)) { Jump(12); Say("!", 0, -1.2); squintT = now; }
        lastActive = now; lastKeyT = now; lastAnim = now;
        keyTimes.Add(now);
        keyTimes.RemoveAll(t => now - t > 1.0);
        bool frenzy = silly && Frenzy(now);

        int hand = LeftKeys.Contains(vk) ? 0 : 1;
        if (vk == 0x20) { Smack(0, now); Smack(1, now); }
        else Smack(hand, now);

        if (silly)
        {
            if (vk == 0x0D) Jump(9);
            if (vk == 0x08 || vk == 0x2E) Shake(0.3, 3);
            if (frenzy)
            {
                Rectangle hr = hand == 0 ? hL : hR;
                for (int i = 0; i < 2; i++)
                {
                    Part p = NewPart(Part.LINE, AvX() + hr.X + hr.Width / 2, TOP + hr.Y + 4, 0.25);
                    p.VX = (hand == 0 ? -1 : 1) * (90 + rnd.Next(80)); p.VY = -40 - rnd.Next(60);
                }
                if (rnd.NextDouble() < 0.25)
                {
                    bool left = rnd.Next(2) == 0;
                    Part p = NewPart(Part.DROP, AvX() + (left ? PAD + 22 : avW - PAD - 22), TOP + PAD + 60, 0.7);
                    p.VX = left ? -50 : 50; p.VY = -90; p.G = 450;
                }
            }
        }

        if (!cfg.ShowKeys) return;
        string t0 = Label(vk);
        if (t0 == null) return;
        bool combo = false;
        if (!IsMod(vk))
        {
            string pre = "";
            if (Held(0xA2, 0xA3)) pre += "Ctrl+";
            if (Held(0xA4, 0xA5)) pre += "Alt+";
            if (Held(0x5B, 0x5C)) pre += "Win+";
            if (Held(0xA0, 0xA1) && (pre.Length > 0 || t0.Length > 1)) pre += "Shift+";
            combo = pre.Length > 0;
            t0 = pre + t0;
        }
        if (silly && vk == 0x08 && caps.Count > 0) Kill(caps[caps.Count - 1], 0); // bksp eat last key
        if (silly && vk == 0x0D) while (caps.Count > 0) Kill(caps[0], 1);           // enter send all away

        Cap c = new Cap();
        c.Text = t0; c.Born = now; c.Combo = combo;
        Rectangle h = hand == 0 ? hL : hR;
        if (vk == 0x20) h = Rectangle.Union(hL, hR);
        if (silly)
        {
            c.X = AvX() + h.X + h.Width / 2; c.Y = TOP + h.Bottom;
            c.Tilt0 = rnd.Next(-30, 31); c.Tilt = rnd.Next(-5, 6);
            for (int i = 0; i < 3; i++)
            {
                Part p = NewPart(Part.STAR, c.X, c.Y - 4, 0.35);
                p.VX = rnd.Next(-90, 91); p.VY = -60 - rnd.Next(90); p.G = 300;
            }
        }
        else c.X = double.NaN;
        caps.Add(c);
    }

    void Smack(int h, double now) { handT[h] = now; handDx[h] = rnd.Next(-2, 3); }
    void Jump(double hgt) { if (!cfg.Silly) return; jumpT = Now(); jumpH = hgt; lastAnim = jumpT; }
    void Shake(double dur, double amp) { if (!cfg.Silly) return; shakeT = Now(); shakeDur = dur; shakeAmp = amp; lastAnim = shakeT; }

    Part NewPart(int kind, double x, double y, double life)
    {
        Part p = new Part();
        p.Kind = kind; p.X = x; p.Y = y; p.Born = Now(); p.Life = life;
        parts.Add(p);
        return p;
    }

    void Say(string text, double vx, double size)
    {
        Part p = NewPart(Part.TEXT, AvX() + avW / 2 + rnd.Next(-20, 21), TOP + PAD + 6, 1.0);
        p.Text = text; p.VX = vx + rnd.Next(-15, 16); p.VY = -55; p.G = 40;
        p.Size = Math.Abs(size); p.Grow = size < 0 ? 0.8 : 0; p.Rot = rnd.Next(-15, 16);
    }

    // how: 0 fall, 1 fly up, 2 fade
    void Kill(Cap c, int how)
    {
        caps.Remove(c);
        if (!cfg.Silly) how = 2;
        Part p = NewPart(Part.CAP, double.IsNaN(c.X) ? c.TX : c.X, c.Y, how == 2 ? 0.3 : 0.9);
        p.Text = c.Text; p.Rot = c.Tilt;
        if (how == 0) { p.VX = (rnd.Next(2) == 0 ? -1 : 1) * (30 + rnd.Next(60)); p.VY = -90; p.G = 800; p.VR = rnd.Next(-400, 401); }
        if (how == 1) { p.VX = rnd.Next(-30, 31); p.VY = -200 - rnd.Next(120); p.G = -300; p.VR = rnd.Next(-90, 91); }
        lastAnim = Now();
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr hkl);

    static string Label(int vk)
    {
        switch (vk)
        {
            case 0x20: return "Space";
            case 0x0D: return "Enter";
            case 0x08: return "Bksp";
            case 0x09: return "Tab";
            case 0x1B: return "Esc";
            case 0x14: return "Caps";
            case 0xA0: case 0xA1: case 0x10: return "Shift";
            case 0xA2: case 0xA3: case 0x11: return "Ctrl";
            case 0xA4: case 0xA5: case 0x12: return "Alt";
            case 0x5B: case 0x5C: return "Win";
            case 0x25: return "←";
            case 0x26: return "↑";
            case 0x27: return "→";
            case 0x28: return "↓";
            case 0x2E: return "Del";
            case 0x2D: return "Ins";
            case 0x24: return "Home";
            case 0x23: return "End";
            case 0x21: return "PgUp";
            case 0x22: return "PgDn";
            case 0x2C: return "PrtSc";
            case 0x5D: return "Menu";
            case 0x90: return "NumLk";
            case 0x6A: return "*";
            case 0x6B: return "+";
            case 0x6D: return "-";
            case 0x6E: return ".";
            case 0x6F: return "/";
        }
        if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
        if (vk >= 0x60 && vk <= 0x69) return ((char)('0' + vk - 0x60)).ToString();
        IntPtr hkl = GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero));
        uint ch = MapVirtualKeyEx((uint)vk, 2, hkl) & 0x7FFF;
        if (ch > 32) return char.ToUpper((char)ch).ToString();
        return null;
    }

    // ===================== hook =====================
    delegate IntPtr HookProc(int n, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);

    IntPtr OnHook(int n, IntPtr w, IntPtr l)
    {
        if (n >= 0)
        {
            int msg = w.ToInt32();
            int vk = Marshal.ReadInt32(l);
            try
            {
                if (msg == 0x100 || msg == 0x104) OnKeyDown(vk);
                else if (msg == 0x101 || msg == 0x105) down.Remove(vk);
            }
            catch { }
        }
        return CallNextHookEx(hook, n, w, l);
    }

    // ===================== draw =====================
    static readonly SolidBrush Black = new SolidBrush(Color.Black), White = new SolidBrush(Color.White);
    static readonly StringFormat SF = StringFormat.GenericTypographic;

    int CapWidth(string t)
    {
        int w;
        if (!capW.TryGetValue(t, out w))
        {
            w = (int)Math.Ceiling(measure.MeasureString(t, capFont, 500, SF).Width) + 10;
            capW[t] = w;
        }
        return w;
    }

    void LayoutCaps(double now)
    {
        Rectangle sb = Screen.PrimaryScreen.Bounds;
        double visL = (sb.Left - winX) / (double)scale + 4, visR = (sb.Right - winX) / (double)scale - 4;
        visL = Math.Max(visL, 2); visR = Math.Min(visR, LW - 2);
        foreach (Cap c in caps.ToArray()) if (now - c.Born > cfg.KeyLife) Kill(c, 0);
        while (true)
        {
            int total = -3;
            foreach (Cap c in caps) total += CapWidth(c.Text) + 3;
            if (caps.Count > 0 && (caps.Count > cfg.MaxKeys || (caps.Count > 1 && total > visR - visL)))
            { Kill(caps[0], 0); continue; }
            double x = AvX() + avW / 2.0 - total / 2.0;
            if (x + total > visR) x = visR - total;
            if (x < visL) x = visL;
            foreach (Cap c in caps)
            {
                int cw = CapWidth(c.Text);
                c.TX = x + cw / 2.0;
                x += cw + 3;
            }
            break;
        }
    }

    void Render()
    {
        double now = Now();
        double dt = Math.Min(0.05, Math.Max(0, now - lastT));
        lastT = now;
        bool silly = cfg.Silly;
        bool sleeping = Sleeping(now);
        if (sleeping && !wasSleeping) nextZ = now;
        wasSleeping = sleeping;

        LayoutCaps(now);
        double k = 1 - Math.Exp(-dt * 16);
        const double ROW_Y = 14;
        foreach (Cap c in caps)
        {
            if (double.IsNaN(c.X)) { c.X = c.TX; c.Y = ROW_Y; }
            c.X += (c.TX - c.X) * k;
            c.Y += (ROW_Y - c.Y) * k;
        }
        foreach (Part p in parts)
        {
            p.VY += p.G * dt; p.X += p.VX * dt; p.Y += p.VY * dt; p.Rot += p.VR * dt;
        }
        parts.RemoveAll(p => now - p.Born > p.Life);

        // ---- body motion ----
        int jy = 0, hs = 0, hx = 0, eyes = 0; // eyes: 0 open, 1 closed, 2 squint
        if (silly)
        {
            double tj = now - jumpT;
            if (tj < 0.36) jy = -(int)Math.Round(jumpH * Math.Sin(Math.PI * tj / 0.36));
            else if (tj < 0.46) hs -= 3;
            if (Math.Sin(now * (sleeping ? 1.5 : 2.4)) > 0.35) hs += sleeping ? 2 : 1;
            if (now - lastKeyT < 0.07) hs -= 2;
            double ts = now - shakeT;
            if (ts < shakeDur) hx = (int)Math.Round(shakeAmp * Math.Sin(ts * 50));
            if (Frenzy(now)) hx += rnd.Next(-1, 2);
            if (dragging) hs += 3;

            if (now > nextBlink) { blinkUntil = now + 0.12; nextBlink = now + 2 + rnd.NextDouble() * 4; }
            if (dragging || now - squintT < 0.6) eyes = 2;
            else if (sleeping || now < blinkUntil) eyes = 1;

            if (sleeping && now >= nextZ)
            {
                nextZ = now + 1.3;
                Part z = NewPart(Part.TEXT, AvX() + avW * 0.72, TOP + PAD + 22, 2.6);
                z.Text = "z"; z.VX = 14; z.VY = -16; z.Size = 0.7; z.Grow = 0.35; z.Rot = -10;
            }
        }

        using (Graphics g = Graphics.FromImage(headBuf))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(head, 0, 0, avW, seam);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.None;
            if (eyes != 0) { DrawEye(g, 0, eyes); DrawEye(g, 1, eyes); }
        }

        using (Graphics g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.None;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;

            int ax = AvX(), ay = TOP + jy;
            if (body != null) g.DrawImage(body, ax, ay + seam, avW, avH - seam);
            g.DrawImage(headBuf, ax + hx, ay - hs, avW, seam + hs);
            DrawHand(g, handL, hL, 0, ax, ay, now);
            DrawHand(g, handR, hR, 1, ax, ay, now);

            foreach (Cap c in caps)
            {
                double age = now - c.Born;
                double s = 1, rot = 0;
                if (silly)
                {
                    s = age < 0.3 ? 0.5 + 0.5 * Math.Min(1, age / 0.1) + 0.3 * Math.Sin(Math.PI * Math.Min(1, age / 0.3)) : 1;
                    rot = c.Tilt + (c.Tilt0 - c.Tilt) * Math.Exp(-age * 9);
                    if (c.Combo) rot += 12 * Math.Sin(age * 35) * Math.Exp(-age * 4);
                }
                double fade = cfg.KeyLife - age;
                DrawCap(g, c.Text, c.X, c.Y, rot, s, silly ? 1 : Math.Min(1, fade / 0.3));
            }
            foreach (Part p in parts) DrawPart(g, p, now);
        }
    }

    void DrawEye(Graphics g, int i, int mode)
    {
        Rectangle r = i == 0 ? eL : eR;
        if (!Rig.Has(r)) return;
        bool left = i == 0;
        int th = Math.Max(2, Math.Min(r.Width, r.Height) / 8), ins = Math.Min(4, r.Height / 4);
        using (SolidBrush sk = new SolidBrush(eyeSkin[i])) g.FillRectangle(sk, r);
        using (SolidBrush ik = new SolidBrush(eyeInk[i]))
            if (mode == 1) { g.FillRectangle(ik, r.X - 1, r.Y + r.Height * 2 / 3, r.Width + 2, th); return; }
        using (Pen p = new Pen(eyeInk[i], th))
        {
            int x0 = left ? r.X : r.Right, x1 = left ? r.Right : r.X, ym = r.Y + r.Height / 2;
            g.DrawLines(p, new Point[] { new Point(x0, r.Y + ins), new Point(x1, ym), new Point(x0, r.Bottom - ins) });
        }
    }

    void DrawHand(Graphics g, Bitmap spr, Rectangle r, int h, int ax, int ay, double now)
    {
        if (spr == null) return;
        double t = now - handT[h];
        int dy = 0, dx = 0;
        int hit = cfg.Silly && Frenzy(now) ? 3 : 2;
        if (t < 0.07) { dy = hit; dx = handDx[h]; }
        else if (t < 0.15) dy = -2;
        g.DrawImage(spr, ax + r.X + dx, ay + r.Y + dy, r.Width, r.Height);
    }

    void DrawCap(Graphics g, string text, double cx, double cy, double rot, double s, double a)
    {
        int al = (int)(255 * Math.Max(0, Math.Min(1, a)));
        if (al <= 0) return;
        int cw = CapWidth(text), ch = 19;
        GraphicsState st = g.Save();
        g.TranslateTransform((float)Math.Round(cx), (float)Math.Round(cy));
        if (Math.Abs(rot) > 0.5) g.RotateTransform((float)rot);
        if (Math.Abs(s - 1) > 0.01) g.ScaleTransform((float)s, (float)s);
        int x = -cw / 2, y = -ch / 2;
        using (SolidBrush blk = new SolidBrush(Color.FromArgb(al, 0, 0, 0)))
        using (SolidBrush wht = new SolidBrush(Color.FromArgb(al, 255, 255, 255)))
        {
            g.FillRectangle(blk, x, y, cw, ch);
            g.FillRectangle(wht, x + 2, y + 2, cw - 4, ch - 4);
            g.FillRectangle(blk, x + 2, y + ch - 4, cw - 4, 2);
            g.DrawString(text, capFont, blk, x + 5, y + 2, SF);
        }
        g.Restore(st);
    }

    void DrawPart(Graphics g, Part p, double now)
    {
        double age = now - p.Born, life = p.Life;
        double a = age > life * 0.6 ? (life - age) / (life * 0.4) : 1;
        int al = (int)(255 * Math.Max(0, Math.Min(1, a)));
        int x = (int)Math.Round(p.X), y = (int)Math.Round(p.Y);
        using (SolidBrush blk = new SolidBrush(Color.FromArgb(al, 0, 0, 0)))
        using (SolidBrush wht = new SolidBrush(Color.FromArgb(al, 255, 255, 255)))
        {
            switch (p.Kind)
            {
                case Part.STAR:
                    g.FillRectangle(blk, x - 3, y - 1, 7, 3); g.FillRectangle(blk, x - 1, y - 3, 3, 7);
                    g.FillRectangle(wht, x - 2, y, 5, 1); g.FillRectangle(wht, x, y - 2, 1, 5);
                    break;
                case Part.CAP:
                    DrawCap(g, p.Text, p.X, p.Y, p.Rot, 1, a);
                    break;
                case Part.LINE:
                    using (Pen w = new Pen(Color.FromArgb(al, 255, 255, 255), 4))
                    using (Pen b = new Pen(Color.FromArgb(al, 0, 0, 0), 2))
                    {
                        float ex = (float)(p.X - p.VX * 0.05), ey = (float)(p.Y - p.VY * 0.05);
                        g.DrawLine(w, x, y, ex, ey); g.DrawLine(b, x, y, ex, ey);
                    }
                    break;
                case Part.DROP:
                    g.FillEllipse(blk, x - 3, y - 4, 7, 8);
                    g.FillEllipse(wht, x - 1, y - 2, 3, 4);
                    break;
                case Part.TEXT:
                    {
                        GraphicsState st = g.Save();
                        double s = p.Size + p.Grow * age;
                        g.TranslateTransform(x, y);
                        g.RotateTransform((float)p.Rot);
                        g.ScaleTransform((float)s, (float)s);
                        SizeF sz = g.MeasureString(p.Text, bigFont, 300, SF);
                        float tx = -sz.Width / 2, ty = -sz.Height / 2;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                if (dx != 0 || dy != 0) g.DrawString(p.Text, bigFont, blk, tx + dx, ty + dy, SF);
                        g.DrawString(p.Text, bigFont, wht, tx, ty, SF);
                        g.Restore(st);
                    }
                    break;
            }
        }
    }

    bool Active(double now)
    {
        return caps.Count > 0 || parts.Count > 0 || dragging || now - lastAnim < 0.7
            || now - handT[0] < 0.2 || now - handT[1] < 0.2;
    }

    // ===================== layered window =====================
    [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; public PT(int a, int b) { x = a; y = b; } }
    [StructLayout(LayoutKind.Sequential)] struct SZ { public int cx, cy; public SZ(int a, int b) { cx = a; cy = b; } }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte op, flags, alpha, fmt; }
    [StructLayout(LayoutKind.Sequential)]
    struct BIH { public int size, w, h; public short planes, bits; public int comp, sizeImg, xppm, yppm, used, important; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref SZ size, IntPtr src, ref PT srcPos, int key, ref BLEND b, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BIH bi, uint usage, out IntPtr bits, IntPtr sec, uint ofs);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);

    IntPtr memDc, dib, oldObj;
    Bitmap frame;

    void MakeFrame()
    {
        if (frame != null) { frame.Dispose(); SelectObject(memDc, oldObj); DeleteObject(dib); DeleteDC(memDc); }
        int fw = S(LW), fh = S(LH);
        BIH bi = new BIH(); bi.size = 40; bi.w = fw; bi.h = -fh; bi.planes = 1; bi.bits = 32;
        IntPtr sdc = GetDC(IntPtr.Zero);
        memDc = CreateCompatibleDC(sdc);
        IntPtr bits;
        dib = CreateDIBSection(sdc, ref bi, 0, out bits, IntPtr.Zero, 0);
        oldObj = SelectObject(memDc, dib);
        ReleaseDC(IntPtr.Zero, sdc);
        frame = new Bitmap(fw, fh, fw * 4, PixelFormat.Format32bppPArgb, bits);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x80000 | 0x80 | 0x8000000 | 0x8; // layered, no alt-tab, no focus, topmost
            return cp;
        }
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    void Place()
    {
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        cfg.OffR = Math.Max(0, Math.Min(cfg.OffR, wa.Width - S(avW)));
        cfg.OffB = Math.Max(0, Math.Min(cfg.OffB, wa.Height - S(avH)));
        winX = wa.Right - cfg.OffR - S(AvX() + avW);
        winY = wa.Bottom - cfg.OffB - S(LH) + S(PAD) / 2;
    }

    int S(int v) { return (int)Math.Round(v * scale); }

    void Paint()
    {
        Place();
        Render();
        using (Graphics g = Graphics.FromImage(frame))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            bool shrink = scale < 1; // small sizes: smooth, or thin lines vanish
            g.InterpolationMode = shrink ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = shrink ? PixelOffsetMode.HighQuality : PixelOffsetMode.Half;
            g.DrawImage(canvas, 0, 0, frame.Width, frame.Height);
        }
        if (!IsHandleCreated) return;
        IntPtr sdc = GetDC(IntPtr.Zero);
        PT pos = new PT(winX, winY), zero = new PT(0, 0);
        SZ size = new SZ(frame.Width, frame.Height);
        BLEND b = new BLEND(); b.alpha = 255; b.fmt = 1;
        UpdateLayeredWindow(Handle, sdc, ref pos, ref size, memDc, ref zero, 0, ref b, 2);
        ReleaseDC(IntPtr.Zero, sdc);
    }

    void SetScale(double s)
    {
        scale = SIZES[SizeIndex(s)];
        cfg.Scale = scale;
        MakeFrame();
        dirty = true;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        lastActive = Now();
        hookProc = OnHook;
        hook = SetWindowsHookEx(13, hookProc, GetModuleHandle(null), 0);
        BuildMenu();
        timer = new Timer();
        timer.Interval = 15;
        timer.Tick += delegate
        {
            tick++;
            double now = Now();
            if (tick % 130 == 0)
            {
                SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // stay on top
                dirty = true;
            }
            bool active = Active(now);
            if (active || dirty || (cfg.Silly && tick % 4 == 0)) Paint();
            dirty = active;
        };
        timer.Start();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        if (tray != null) tray.Visible = false;
        cfg.Save();
        base.OnFormClosed(e);
    }

    // ===================== mouse: poke, drag, menu =====================
    bool mouseDown, dragging;
    Point dragStart;
    int startR, startB;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            mouseDown = true; dragging = false;
            dragStart = Cursor.Position; startR = cfg.OffR; startB = cfg.OffB;
        }
        else if (e.Button == MouseButtons.Right) menu.Show(Cursor.Position);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!mouseDown) return;
        Point p = Cursor.Position;
        int dx = p.X - dragStart.X, dy = p.Y - dragStart.Y;
        if (!dragging && Math.Abs(dx) + Math.Abs(dy) > 5) dragging = true;
        if (dragging) { cfg.OffR = startR - dx; cfg.OffB = startB - dy; Paint(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (dragging) { dragging = false; Jump(5); cfg.Save(); }
        else Poke();
        mouseDown = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) ShowSettings();
    }

    void Poke()
    {
        double now = Now();
        lastActive = now;
        if (!cfg.Silly) return;
        pokes.Add(now);
        pokes.RemoveAll(t => now - t > 2);
        squintT = now;
        if (pokes.Count >= 4)
        {
            pokes.Clear();
            Shake(0.6, 4);
            Say("#", -40, 1.1); Say("#", 40, 0.9);
        }
        else
        {
            Jump(8);
            string[] says = { "!", "?!", "♥", "hey", "!!" };
            Say(says[rnd.Next(says.Length)], 0, 1);
        }
    }

    // ===================== menu + settings =====================
    const string RUN = @"Software\Microsoft\Windows\CurrentVersion\Run";

    void BuildMenu()
    {
        menu = new ContextMenuStrip();
        ToolStripMenuItem set = new ToolStripMenuItem("Settings...");
        set.Font = new Font(set.Font, FontStyle.Bold);
        set.Click += delegate { ShowSettings(); };
        ToolStripMenuItem hide = new ToolStripMenuItem("Hide keys (passwords!)");
        hide.Click += delegate { cfg.ShowKeys = !cfg.ShowKeys; caps.Clear(); cfg.Save(); dirty = true; };
        ToolStripMenuItem size = new ToolStripMenuItem("Size");
        foreach (double z in SIZES)
        {
            ToolStripMenuItem it = new ToolStripMenuItem(SizeName(z));
            it.Tag = z;
            double zz = z;
            it.Click += delegate { SetScale(zz); cfg.Save(); };
            size.DropDownItems.Add(it);
        }
        ToolStripMenuItem pic = new ToolStripMenuItem("Change avatar...");
        pic.Click += delegate { PickAvatar(null); };
        ToolStripMenuItem rigIt = new ToolStripMenuItem("Rig avatar (hands, eyes)...");
        rigIt.Click += delegate { RigAvatar(null); };
        ToolStripMenuItem silly = new ToolStripMenuItem("Silly mode");
        silly.Click += delegate { cfg.Silly = !cfg.Silly; cfg.Save(); dirty = true; };
        ToolStripMenuItem quit = new ToolStripMenuItem("Exit");
        quit.Click += delegate { Close(); };
        menu.Items.Add(set); menu.Items.Add(hide); menu.Items.Add(silly); menu.Items.Add(size); menu.Items.Add(pic); menu.Items.Add(rigIt);
        menu.Items.Add(new ToolStripSeparator()); menu.Items.Add(quit);
        menu.Opening += delegate
        {
            rigIt.Enabled = custom;
            hide.Checked = !cfg.ShowKeys;
            silly.Checked = cfg.Silly;
            foreach (ToolStripMenuItem it in size.DropDownItems) it.Checked = (double)it.Tag == scale;
        };

        tray = new NotifyIcon();
        tray.Text = "KeyBuddy";
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { ShowSettings(); };
        tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        tray.Visible = true;
    }

    // pick any picture -> crop, resize, save to %APPDATA%\KeyBuddy\avatar.png, swap live
    void PickAvatar(IWin32Window owner)
    {
        using (OpenFileDialog d = new OpenFileDialog())
        {
            d.Title = "Pick your avatar drawing";
            d.Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|All files|*.*";
            if ((owner == null ? d.ShowDialog() : d.ShowDialog(owner)) != DialogResult.OK) return;
            Bitmap n;
            try
            {
                using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(d.FileName)))
                using (Image raw = Image.FromStream(ms))
                    n = Normalize(raw);
            }
            catch { MessageBox.Show("Can't open that picture. Try PNG or JPG.", "KeyBuddy"); return; }
            if (n == null) { MessageBox.Show("No drawing found in that picture.", "KeyBuddy"); return; }
            try { Directory.CreateDirectory(Cfg.Dir()); n.Save(Cfg.AvatarFile(), ImageFormat.Png); } catch { }
            Rig.Delete(); // old marks don't fit new picture
            ReloadAvatar(n, true, null);
        }
        RigAvatar(owner); // straight to marking hands / eyes (Cancel = skip)
    }

    void DefaultAvatar()
    {
        try { File.Delete(Cfg.AvatarFile()); } catch { }
        Rig.Delete();
        ReloadAvatar(EmbeddedAvatar(), false, null);
    }

    // mark hands / eyes / neck on custom avatar -> they animate like the default buddy
    void RigAvatar(IWin32Window owner)
    {
        if (!custom) { MessageBox.Show("Default buddy is already rigged. Change avatar first.", "KeyBuddy"); return; }
        Bitmap img;
        try { img = LoadImageFile(Cfg.AvatarFile()); }
        catch { MessageBox.Show("Can't read your avatar file.", "KeyBuddy"); return; }
        using (RigForm f = new RigForm(img, Rig.Load(Rig.FilePath())))
        {
            if ((owner == null ? f.ShowDialog() : f.ShowDialog(owner)) != DialogResult.OK) return;
            f.Rig.Save();
            ReloadAvatar(img, true, f.Rig);
        }
    }

    void ShowSettings()
    {
        if (settingsForm != null && !settingsForm.IsDisposed) { settingsForm.Activate(); return; }
        Form f = new Form();
        settingsForm = f;
        f.Text = "KeyBuddy";
        f.Icon = tray.Icon;
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = false; f.MinimizeBox = false;
        f.StartPosition = FormStartPosition.CenterScreen;
        f.TopMost = true;
        f.AutoSize = true; f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        f.Padding = new Padding(12);
        f.Font = new Font("Segoe UI", 10f);

        TableLayoutPanel t = new TableLayoutPanel();
        t.ColumnCount = 2; t.AutoSize = true; t.Dock = DockStyle.Fill;
        f.Controls.Add(t);

        Action<string, Control> row = (label, c) =>
        {
            Label l = new Label(); l.Text = label; l.AutoSize = true; l.Anchor = AnchorStyles.Left; l.Margin = new Padding(3, 7, 12, 3);
            t.Controls.Add(l); t.Controls.Add(c);
        };
        Func<decimal, decimal, decimal, int, NumericUpDown> num = (min, max, val, dec) =>
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min; n.Maximum = max; n.DecimalPlaces = dec; n.Width = 80;
            n.Increment = dec > 0 ? 0.1m : 1;
            n.Value = Math.Max(min, Math.Min(max, val));
            return n;
        };
        Func<bool, CheckBox> chk = v => { CheckBox c = new CheckBox(); c.Checked = v; c.AutoSize = true; c.Margin = new Padding(3, 8, 3, 3); return c; };

        ComboBox cSize = new ComboBox();
        cSize.DropDownStyle = ComboBoxStyle.DropDownList; cSize.Width = 100;
        foreach (double z in SIZES) cSize.Items.Add(SizeName(z));
        cSize.SelectedIndex = SizeIndex(scale);
        cSize.SelectedIndexChanged += delegate { SetScale(SIZES[cSize.SelectedIndex]); cfg.Save(); };
        row("Size", cSize);

        FlowLayoutPanel av = new FlowLayoutPanel(); av.AutoSize = true; av.Margin = new Padding(0);
        Button bPick = new Button(); bPick.Text = "Change..."; bPick.AutoSize = true;
        bPick.Click += delegate { PickAvatar(f); };
        Button bDef = new Button(); bDef.Text = "Default"; bDef.AutoSize = true;
        bDef.Click += delegate { DefaultAvatar(); };
        Button bRig = new Button(); bRig.Text = "Rig..."; bRig.AutoSize = true;
        bRig.Click += delegate { RigAvatar(f); };
        av.Controls.Add(bPick); av.Controls.Add(bRig); av.Controls.Add(bDef);
        row("Avatar", av);

        CheckBox cKeys = chk(cfg.ShowKeys);
        cKeys.CheckedChanged += delegate { cfg.ShowKeys = cKeys.Checked; caps.Clear(); cfg.Save(); dirty = true; };
        row("Show keys", cKeys);

        NumericUpDown nLife = num(0.3m, 10, (decimal)cfg.KeyLife, 1);
        nLife.ValueChanged += delegate { cfg.KeyLife = (double)nLife.Value; cfg.Save(); };
        row("Key stays (sec)", nLife);

        NumericUpDown nMax = num(1, 30, cfg.MaxKeys, 0);
        nMax.ValueChanged += delegate { cfg.MaxKeys = (int)nMax.Value; cfg.Save(); };
        row("Max keys", nMax);

        CheckBox cSilly = chk(cfg.Silly);
        cSilly.CheckedChanged += delegate { cfg.Silly = cSilly.Checked; cfg.Save(); dirty = true; };
        row("Silly mode", cSilly);

        CheckBox cSleep = chk(cfg.Sleep);
        cSleep.CheckedChanged += delegate { cfg.Sleep = cSleep.Checked; cfg.Save(); };
        row("Fall asleep", cSleep);

        NumericUpDown nSleep = num(5, 3600, cfg.SleepSec, 0);
        nSleep.ValueChanged += delegate { cfg.SleepSec = (int)nSleep.Value; cfg.Save(); };
        row("Sleep after (sec)", nSleep);

        CheckBox cAuto = chk(IsAuto());
        cAuto.CheckedChanged += delegate { SetAuto(cAuto.Checked); };
        row("Start with Windows", cAuto);

        FlowLayoutPanel btns = new FlowLayoutPanel(); btns.AutoSize = true; btns.Margin = new Padding(0, 10, 0, 0);
        Button bReset = new Button(); bReset.Text = "Reset spot"; bReset.AutoSize = true;
        bReset.Click += delegate { cfg.OffR = 12; cfg.OffB = 0; cfg.Save(); dirty = true; };
        Button bClose = new Button(); bClose.Text = "Close"; bClose.AutoSize = true;
        bClose.Click += delegate { f.Close(); };
        btns.Controls.Add(bReset); btns.Controls.Add(bClose);
        t.Controls.Add(btns); t.SetColumnSpan(btns, 2);
        f.AcceptButton = bClose; f.CancelButton = bClose;
        f.Show();
        f.Activate();
    }

    static bool IsAuto()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RUN))
            return k != null && k.GetValue("KeyBuddy") != null;
    }
    static void SetAuto(bool on)
    {
        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RUN))
        {
            if (on) k.SetValue("KeyBuddy", "\"" + Application.ExecutablePath + "\"");
            else k.DeleteValue("KeyBuddy", false);
        }
    }

    // ===================== main =====================
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    static Bitmap EmbeddedAvatar()
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("avatar.png"))
        using (Image i = Image.FromStream(s))
            return new Bitmap(i);
    }

    static Bitmap LoadImageFile(string p)
    {
        using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(p)))
        using (Image i = Image.FromStream(ms))
            return new Bitmap(i);
    }

    // custom avatar from settings wins, else built-in one
    static Bitmap LoadSource(out bool custom)
    {
        custom = false;
        string p = Cfg.AvatarFile();
        if (File.Exists(p))
            try { Bitmap b = LoadImageFile(p); custom = true; return b; } catch { }
        return EmbeddedAvatar();
    }

    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDPIAware();
        bool isCustom;
        Bitmap src = LoadSource(out isCustom);

        // test: KeyBuddy.exe --rigshot out.png picture rig.ini   (picture of the rig window)
        if (args.Length == 4 && args[0] == "--rigshot")
        {
            Bitmap img;
            using (Bitmap raw = LoadImageFile(args[2])) img = Normalize(raw);
            Application.EnableVisualStyles();
            RigForm f = new RigForm(img, Rig.Load(args[3]));
            f.Show(); Application.DoEvents();
            using (Bitmap bm = new Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bm, new Rectangle(0, 0, f.Width, f.Height));
                bm.Save(args[1]);
            }
            f.Close();
            return;
        }

        // test: KeyBuddy.exe --shot out.png [picture|-] [size] [rig.ini|-] [pose]
        if (args.Length >= 2 && args[0] == "--shot")
        {
            bool c = false;
            Rig rg = null;
            if (args.Length >= 3 && args[2] != "-")
                using (Bitmap raw = LoadImageFile(args[2])) { src = Normalize(raw); c = true; }
            else if (args.Length >= 3) { src = EmbeddedAvatar(); c = false; }
            else if (isCustom) rg = Rig.Load(Rig.FilePath());
            if (args.Length >= 5 && args[4] != "-") rg = Rig.Load(args[4]);
            Buddy b = new Buddy(src, c || (args.Length < 3 && isCustom), rg);
            b.cfg.KeyLife = 5;
            b.SetScale(args.Length >= 4 ? double.Parse(args[3], CultureInfo.InvariantCulture) : 2);
            foreach (int vk in new int[] { 'H', 'I', 0x20, 0xA2, 'C' })
            {
                b.OnKeyDown(vk);
                if (vk != 0xA2) b.down.Remove(vk);
                System.Threading.Thread.Sleep(40);
            }
            b.Poke();
            for (int i = 0; i < 16; i++) { b.Place(); b.Render(); System.Threading.Thread.Sleep(15); }
            b.squintT = -9; b.blinkUntil = 0; b.nextBlink = 99;
            if (args.Length >= 6 && args[5] == "pose")
            {
                b.blinkUntil = 99; // eyes shut
                b.OnKeyDown('A'); b.OnKeyDown('L'); // both hands smack
                b.Place(); b.Render();
            }
            b.Paint();
            using (Bitmap outp = new Bitmap(b.frame.Width, b.frame.Height))
            using (Graphics g = Graphics.FromImage(outp))
            {
                g.Clear(Color.FromArgb(30, 30, 30));
                g.DrawImage(b.frame, 0, 0);
                outp.Save(args[1]);
            }
            return;
        }

        // make app icon: KeyBuddy.exe --icon out.ico
        if (args.Length == 2 && args[0] == "--icon")
        {
            Buddy b = new Buddy(EmbeddedAvatar(), false, null);
            int[] sizes = { 256, 64, 48, 32, 16 };
            List<byte[]> pngs = new List<byte[]>();
            foreach (int s in sizes)
                using (Bitmap bm = new Bitmap(s, s, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(bm))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.SmoothingMode = SmoothingMode.None;
                    // face only, no background
                    // crop to the face, smooth downscale so thin lines survive
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(b.head, new Rectangle(0, 0, s, s), new Rectangle(PAD + 18, PAD + 22, 140, 140), GraphicsUnit.Pixel);
                    using (MemoryStream ms = new MemoryStream()) { bm.Save(ms, ImageFormat.Png); pngs.Add(ms.ToArray()); }
                }
            using (BinaryWriter w = new BinaryWriter(File.Create(args[1])))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int off = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(off); off += pngs[i].Length;
                }
                foreach (byte[] p in pngs) w.Write(p);
            }
            return;
        }

        bool fresh;
        using (new System.Threading.Mutex(true, "KeyBuddyOne", out fresh))
        {
            if (!fresh) return;
            Application.EnableVisualStyles();
            Application.Run(new Buddy(src, isCustom, isCustom ? Rig.Load(Rig.FilePath()) : null));
        }
    }
}
