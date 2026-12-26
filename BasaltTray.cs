// 작업 표시줄 트레이에 Basalt 상태와 CPU, 메모리, GPU 사용량을 보여준다. 빌드: build.cmd, 설정: BasaltTray.json
// 아이콘: 막대 3개가 왼쪽부터 CPU, 메모리, GPU 사용률이고 아래 줄 색이 Basalt 상태다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

enum State { Off, Loading, Stopping, Ready, Busy, Error }

class Snap {
    public State State = State.Off; public bool LowMemory;
    public double Cpu, RamUsed, RamTotal, RamFree, BasaltRam, Tps; public int Context, MaxContext;
    public bool GpuOk; public double Gpu, VramUsed, VramTotal, Temp, Watt;
    public double RamPct { get { return RamTotal > 0 ? RamUsed / RamTotal * 100 : 0; } }
    public double VramPct { get { return VramTotal > 0 ? VramUsed / VramTotal * 100 : 0; } }
    public string Label { get { switch (State) { case State.Off: return "꺼짐"; case State.Loading: return "켜는 중"; case State.Stopping: return "끄는 중"; case State.Ready: return "준비됨"; case State.Busy: return "작업 중"; default: return "응답 없음"; } } }
    public Color Color { get {
        if (LowMemory) return Color.FromArgb(255, 140, 40);
        switch (State) { case State.Off: return Color.FromArgb(130, 130, 130); case State.Loading: case State.Stopping: return Color.FromArgb(245, 200, 60); case State.Ready: return Color.FromArgb(70, 200, 110); case State.Busy: return Color.FromArgb(70, 160, 255); default: return Color.FromArgb(235, 75, 75); } } }
}

// 실행 파일 옆의 BasaltTray.json. 파일이 없으면 기본 주소를 지켜보기만 한다.
class Config {
    public class Command { public string file { get; set; } public string args { get; set; } public string workingDirectory { get; set; } }
    public string url { get; set; } public string logs { get; set; } public Command start { get; set; } public Command stop { get; set; }
    public static readonly string Dir = Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
    public static Config Load(string path) {
        Config c = File.Exists(path) ? new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(path)) : null; if (c == null) c = new Config();
        if (string.IsNullOrEmpty(c.url)) c.url = "http://127.0.0.1:8080"; Uri u;
        if (!Uri.TryCreate(c.url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) throw new FormatException("url은 http 또는 https 주소여야 합니다: " + c.url);
        c.url = c.url.TrimEnd('/') + "/"; if (!string.IsNullOrEmpty(c.logs)) c.logs = Path.GetFullPath(Path.Combine(Dir, Environment.ExpandEnvironmentVariables(c.logs)));
        if (c.start != null && string.IsNullOrEmpty(c.start.file)) c.start = null; if (c.stop != null && string.IsNullOrEmpty(c.stop.file)) c.stop = null; return c;
    }
}

static class Native {
    [StructLayout(LayoutKind.Sequential)] public struct MemStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
    [StructLayout(LayoutKind.Sequential)] public struct NvUtil { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] public struct NvMem { public ulong Total, Free, Used; }
    [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MemStatus m);
    [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("nvml.dll")] public static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] public static extern int nvmlShutdown();
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out IntPtr d);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetUtilizationRates(IntPtr d, out NvUtil u);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetMemoryInfo(IntPtr d, out NvMem m);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetTemperature(IntPtr d, int sensor, out uint t);
    [DllImport("nvml.dll")] public static extern int nvmlDeviceGetPowerUsage(IntPtr d, out uint mw);
}

class Monitor {
    const double GB = 1073741824.0;
    readonly string url; long idle0, total0; bool nvml; IntPtr gpu; int misses;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    public Monitor(Config c) { url = c.url; Cpu(); }
    double Cpu() {
        long i, k, u; if (!Native.GetSystemTimes(out i, out k, out u)) return 0;
        long total = k + u, dt = total - total0, di = i - idle0; total0 = total; idle0 = i; // kernel에는 idle이 포함된다
        return dt <= 0 ? 0 : Math.Max(0, Math.Min(100, 100.0 * (dt - di) / dt));
    }
    void Gpu(Snap s) {
        try {
            if (!nvml) { if (Native.nvmlInit_v2() != 0) return; if (Native.nvmlDeviceGetHandleByIndex_v2(0, out gpu) != 0) { Native.nvmlShutdown(); return; } nvml = true; }
            Native.NvUtil u; Native.NvMem m; uint t, w;
            if (Native.nvmlDeviceGetUtilizationRates(gpu, out u) != 0 || Native.nvmlDeviceGetMemoryInfo(gpu, out m) != 0) { Native.nvmlShutdown(); nvml = false; return; } // 드라이버가 재시작되면 다시 연결
            s.GpuOk = true; s.Gpu = u.Gpu; s.VramUsed = m.Used / GB; s.VramTotal = m.Total / GB;
            if (Native.nvmlDeviceGetTemperature(gpu, 0, out t) == 0) s.Temp = t;
            if (Native.nvmlDeviceGetPowerUsage(gpu, out w) == 0) s.Watt = w / 1000.0;
        } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
    }
    object Get(string path) {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url + path); r.Proxy = null; r.Timeout = r.ReadWriteTimeout = 3000;
        using (WebResponse a = r.GetResponse()) using (StreamReader b = new StreamReader(a.GetResponseStream())) return json.DeserializeObject(b.ReadToEnd());
    }
    static double Num(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null && !(v is string) ? Convert.ToDouble(v) : 0; }
    public Snap Read() {
        Snap s = new Snap(); s.Cpu = Cpu(); Gpu(s);
        Native.MemStatus m = new Native.MemStatus(); m.Length = (uint)Marshal.SizeOf(typeof(Native.MemStatus)); Native.GlobalMemoryStatusEx(ref m);
        s.RamTotal = m.TotalPhys / GB; s.RamFree = m.AvailPhys / GB; s.RamUsed = s.RamTotal - s.RamFree;
        bool process = false;
        foreach (Process p in Process.GetProcessesByName("basalt")) using (p) { process = true; try { s.BasaltRam += p.WorkingSet64 / GB; } catch { } }
        if (!process) { s.State = State.Off; misses = 0; return s; }
        try {
            Dictionary<string, object> h = (Dictionary<string, object>)Get("health"); object v;
            s.MaxContext = (int)Num(h, "max_context");
            if (!(h.TryGetValue("loaded", out v) && v is bool && (bool)v)) s.State = State.Loading;
            else {
                s.State = State.Ready; misses = 0; ready = true;
                foreach (object o in (object[])Get("slots")) {
                    Dictionary<string, object> d = (Dictionary<string, object>)o;
                    s.Context = Math.Max(s.Context, (int)Num(d, "ctx_used"));
                    if (d.TryGetValue("is_processing", out v) && v is bool && (bool)v) { s.State = State.Busy; s.Tps = Math.Max(s.Tps, Num(d, "tok_s")); }
                }
            }
        } catch (Exception) { s.State = !ready ? State.Loading : ++misses >= 3 ? State.Error : State.Ready; } // 한두 번 늦은 응답은 무시
        s.LowMemory = s.RamFree < 2.5; // Basalt는 여유 메모리가 2GB보다 적으면 요청을 중단한다
        return s;
    }
    bool ready; public void Reset() { ready = false; misses = 0; }
}

// 켜기와 끄기는 시간이 걸린다. 누른 순간부터 실제로 끝날 때까지 버튼을 잠가 명령이 겹치지 않게 한다.
// 실패해도 계속 잠겨 있지 않도록 제한 시간이 지나면 풀고 Failure에 이유를 남긴다.
class PowerSwitch {
    enum Want { None, On, Off }
    const int StartGrace = 60, LoadLock = 60, StopLimit = 60; // 초. 켜기 명령이 basalt를 띄우기까지, 모델을 읽는 동안, 끄기가 끝나기까지 잠가 두는 최대 시간
    Want want = Want.None; DateTime since, busySince = DateTime.MinValue;
    public State Shown = State.Off; public bool Locked; public int Seconds; public string Failure;
    public bool TurnsOn { get { return Shown == State.Off; } }
    public string Text { get { return !Locked ? (TurnsOn ? "켜기" : Shown == State.Loading ? "취소" : "끄기") : Shown == State.Stopping ? "끄는 중…" : "켜는 중…"; } }
    // 잠겨 있으면 false를 돌려주고 아무 일도 하지 않는다.
    public bool Press(DateTime now) {
        if (Locked) return false;
        want = TurnsOn ? Want.On : Want.Off; since = now; Failure = null; busySince = DateTime.MinValue; Step(TurnsOn ? State.Off : Shown, now); return true;
    }
    public void Cancel(string why) { want = Want.None; Locked = false; Failure = why; }
    public void Step(State real, DateTime now) {
        double t = (now - since).TotalSeconds; Failure = null;
        if (want == Want.Off) {
            if (real == State.Off) want = Want.None;
            else if (t >= StopLimit) { want = Want.None; Failure = "Basalt를 끄지 못했습니다."; }
        } else if (want == Want.On) {
            if (real == State.Ready || real == State.Busy || real == State.Error) want = Want.None;
            else if (real == State.Off && t >= StartGrace) { want = Want.None; Failure = "Basalt를 켜지 못했습니다."; }
        }
        Shown = want == Want.Off ? State.Stopping : want == Want.On && real == State.Off ? State.Loading : real;
        bool starting = Shown == State.Loading; // 자동 실행처럼 버튼을 누르지 않고 켜지는 경우도 포함한다
        if (!starting) busySince = DateTime.MinValue; else if (busySince == DateTime.MinValue) busySince = now;
        double b = starting ? (now - busySince).TotalSeconds : 0;
        Seconds = (int)(want == Want.Off ? t : b); Locked = Shown == State.Stopping || (starting && b < LoadLock);
    }
}

// 기본 버튼은 잠기면 글자가 어두운 배경에 묻히므로 잠긴 글자를 직접 그린다.
class DarkButton : Button {
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e); if (Enabled) return;
        Rectangle r = ClientRectangle; r.Inflate(-2, -2); using (Brush b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, r);
        TextRenderer.DrawText(e.Graphics, Text, Font, r, Color.FromArgb(165, 165, 172), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

class Popup : Form {
    public Snap Snap = new Snap(); readonly float k; readonly Button toggle = new DarkButton(); readonly Font big, normal, small;
    public DateTime HiddenAt = DateTime.MinValue; public Button Toggle { get { return toggle; } }
    protected override bool ShowWithoutActivation { get { return false; } }
    protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= 0x80; c.ClassStyle |= 0x20000; return c; } }
    int S(double v) { return (int)Math.Round(v * k); }
    public Popup() {
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; DoubleBuffered = true; AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(32, 32, 36); ClientSize = new Size(S(320), S(322)); Text = "Basalt 상태";
        big = new Font("Malgun Gothic", 12f, FontStyle.Bold); normal = new Font("Malgun Gothic", 9.5f); small = new Font("Malgun Gothic", 8.5f);
        toggle.FlatStyle = FlatStyle.Flat; toggle.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 88); toggle.BackColor = Color.FromArgb(50, 50, 56); toggle.ForeColor = Color.White; toggle.Font = normal;
        toggle.SetBounds(S(224), S(14), S(80), S(30)); Controls.Add(toggle);
        Deactivate += delegate { HiddenAt = DateTime.Now; Hide(); };
        KeyPreview = true; KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Hide(); };
    }
    public bool CanStart, CanStop;
    int seconds;
    public void Set(Snap s, PowerSwitch w) { Snap = s; seconds = w.Seconds; toggle.Visible = w.Locked ? CanStart || CanStop : w.TurnsOn ? CanStart : CanStop; toggle.Text = w.Text; toggle.Enabled = !w.Locked; toggle.Cursor = w.Locked ? Cursors.Default : Cursors.Hand; if (Visible) Invalidate(); }
    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; Snap s = Snap; Color dim = Color.FromArgb(170, 170, 178);
        using (Pen p = new Pen(Color.FromArgb(70, 70, 78))) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        using (Brush b = new SolidBrush(s.Color)) g.FillEllipse(b, S(16), S(23), S(12), S(12));
        TextRenderer.DrawText(g, "Basalt " + s.Label, big, new Point(S(34), S(16)), Color.White);
        string info = s.State == State.Busy ? (s.Tps > 0 ? string.Format("생성 {0:0} tok/s", s.Tps) : "입력 처리 중") : s.State == State.Loading || s.State == State.Stopping ? string.Format("{0}초 지남", seconds) : s.State == State.Ready ? "요청을 기다리는 중" : s.State == State.Error ? "기록을 확인하세요" : "";
        if (s.State != State.Off && s.LowMemory) info = "여유 메모리 부족: 2GB 아래면 작업이 중단됨";
        TextRenderer.DrawText(g, info, small, new Point(S(16), S(48)), s.LowMemory ? s.Color : dim);
        int y = S(76);
        Row(g, ref y, "CPU", string.Format("{0:0}%", s.Cpu), s.Cpu);
        Row(g, ref y, "메모리", string.Format("{0:0.0} / {1:0.0} GB (여유 {2:0.0})", s.RamUsed, s.RamTotal, s.RamFree), s.RamPct);
        Row(g, ref y, "GPU", s.GpuOk ? string.Format("{0:0}%  {1:0}°C  {2:0}W", s.Gpu, s.Temp, s.Watt) : "읽을 수 없음", s.Gpu);
        Row(g, ref y, "VRAM", s.GpuOk ? string.Format("{0:0.0} / {1:0.0} GB", s.VramUsed, s.VramTotal) : "읽을 수 없음", s.VramPct);
        Row(g, ref y, "컨텍스트", s.MaxContext > 0 ? string.Format("{0:#,0} / {1:#,0}", s.Context, s.MaxContext) : "-", s.MaxContext > 0 ? 100.0 * s.Context / s.MaxContext : 0);
        TextRenderer.DrawText(g, s.BasaltRam > 0 ? string.Format("Basalt가 쓰는 메모리 {0:0.0} GB", s.BasaltRam) : "Basalt가 실행 중이 아님", small, new Point(S(16), y), dim);
    }
    void Row(Graphics g, ref int y, string name, string value, double pct) {
        TextRenderer.DrawText(g, name, normal, new Point(S(16), y), Color.White);
        TextRenderer.DrawText(g, value, normal, new Rectangle(S(90), y, ClientSize.Width - S(106), S(20)), Color.White, TextFormatFlags.Right | TextFormatFlags.NoPadding);
        int w = ClientSize.Width - S(36); pct = Math.Max(0, Math.Min(100, pct));
        using (Brush b = new SolidBrush(Color.FromArgb(60, 60, 68))) g.FillRectangle(b, S(18), y + S(24), w, S(6));
        using (Brush b = new SolidBrush(Icons.Level(pct))) g.FillRectangle(b, S(18), y + S(24), (int)(w * pct / 100), S(6));
        y += S(43);
    }
}

static class Icons {
    public static Color Level(double p) { return p >= 92 ? Color.FromArgb(255, 110, 90) : p >= 75 ? Color.FromArgb(245, 190, 70) : Color.FromArgb(90, 185, 255); }
    public static Bitmap Draw(Snap s, int n) {
        Bitmap b = new Bitmap(n, n); double[] v = { s.Cpu, s.RamPct, s.Gpu };
        using (Graphics g = Graphics.FromImage(b)) {
            int strip = Math.Max(3, n / 5), gap = Math.Max(1, n / 16), h = n - strip - gap, w = (n - 2 * gap) / 3, x0 = (n - 3 * w - 2 * gap) / 2;
            for (int i = 0; i < 3; i++) {
                int x = x0 + i * (w + gap), f = Math.Max(1, (int)Math.Round(h * v[i] / 100));
                using (Brush q = new SolidBrush(Color.FromArgb(110, 128, 128, 128))) g.FillRectangle(q, x, 0, w, h);
                using (Brush q = new SolidBrush(Level(v[i]))) g.FillRectangle(q, x, h - f, w, f);
            }
            using (Brush q = new SolidBrush(s.Color)) g.FillRectangle(q, x0, n - strip, 3 * w + 2 * gap, strip);
        }
        return b;
    }
}

class TrayApp : ApplicationContext {
    readonly Config config; readonly NotifyIcon tray = new NotifyIcon(); readonly Popup popup = new Popup(); readonly Monitor monitor; IntPtr last = IntPtr.Zero;
    readonly ToolStripMenuItem head = new ToolStripMenuItem(), on = new ToolStripMenuItem("Basalt 켜기"), off = new ToolStripMenuItem("Basalt 끄기"); volatile bool quit; volatile bool reset; readonly PowerSwitch power = new PowerSwitch(); bool asking;
    public TrayApp(Config c) {
        config = c; monitor = new Monitor(c); popup.CanStart = c.start != null; popup.CanStop = c.stop != null; IntPtr force = popup.Handle; head.Enabled = false;
        on.Click += delegate { Toggle(true); }; off.Click += delegate { Toggle(false); };
        ToolStripMenuItem log = new ToolStripMenuItem("기록 폴더 열기"), exit = new ToolStripMenuItem("트레이 표시 끝내기 (Basalt는 유지)");
        on.Visible = c.start != null; off.Visible = c.stop != null; log.Visible = !string.IsNullOrEmpty(c.logs);
        log.Click += delegate { Process.Start("explorer.exe", "\"" + config.logs + "\""); };
        exit.Click += delegate { quit = true; tray.Visible = false; ExitThread(); };
        ContextMenuStrip menu = new ContextMenuStrip(); menu.Items.AddRange(new ToolStripItem[] { head, new ToolStripSeparator(), on, off, log, new ToolStripSeparator(), exit }); tray.ContextMenuStrip = menu;
        popup.Toggle.Click += delegate { Toggle(power.TurnsOn); };
        tray.MouseUp += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) TogglePopup(); };
        Update(new Snap()); tray.Visible = true;
        Thread t = new Thread(Loop); t.IsBackground = true; t.Start();
    }
    void Loop() {
        while (!quit) {
            try { if (reset) { reset = false; monitor.Reset(); } Snap s = monitor.Read(); popup.BeginInvoke((MethodInvoker)delegate { Update(s); }); }
            catch (Exception e) { if (quit) return; try { File.WriteAllText(Path.Combine(Config.Dir, "BasaltTray.log"), DateTime.Now + " " + e); } catch { } }
            Thread.Sleep(2000);
        }
    }
    void Update(Snap s) {
        if (quit) return; power.Step(s.State, DateTime.Now); Render(s);
        if (power.Failure != null) tray.ShowBalloonTip(5000, "Basalt", power.Failure, ToolTipIcon.Warning);
    }
    void Render(Snap s) {
        s.State = power.Shown; popup.Set(s, power); head.Text = "Basalt " + s.Label; on.Enabled = !power.Locked && power.TurnsOn; off.Enabled = !power.Locked && !power.TurnsOn;
        using (Bitmap b = Icons.Draw(s, SystemInformation.SmallIconSize.Width)) { IntPtr h = b.GetHicon(); tray.Icon = Icon.FromHandle(h); if (last != IntPtr.Zero) Native.DestroyIcon(last); last = h; }
        string t = string.Format("Basalt {0} | CPU {1:0}% | 여유 RAM {2:0.0}GB\nGPU {3:0}% | VRAM {4:0.0}GB", s.Label, s.Cpu, s.RamFree, s.Gpu, s.VramUsed); tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
    }
    void TogglePopup() {
        if (popup.Visible || (DateTime.Now - popup.HiddenAt).TotalMilliseconds < 300) { popup.Hide(); return; }
        Rectangle a = Screen.FromPoint(Cursor.Position).WorkingArea;
        popup.Location = new Point(Math.Max(a.Left, Math.Min(Cursor.Position.X - popup.Width / 2, a.Right - popup.Width - 8)), Math.Max(a.Top, Math.Min(Cursor.Position.Y, a.Bottom - popup.Height - 8)));
        popup.Show(); Native.SetForegroundWindow(popup.Handle); popup.Invalidate();
    }
    void Toggle(bool turnOn) {
        Config.Command c = turnOn ? config.start : config.stop; if (c == null || asking || power.Locked || power.TurnsOn != turnOn) return;
        if (popup.Snap.State == State.Busy) {
            asking = true; try { if (MessageBox.Show("Basalt가 작업 중입니다. 지금 끄면 진행 중인 작업이 중단됩니다. 끌까요?", "Basalt", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return; } finally { asking = false; }
            if (power.TurnsOn != turnOn) return; // 묻는 사이에 상태가 바뀌었다
        }
        if (!power.Press(DateTime.Now)) return;
        Render(popup.Snap); popup.Update(); Run(c);
    }
    void Run(Config.Command c) {
        if (c == null) return;
        reset = true;
        try { ProcessStartInfo i = new ProcessStartInfo(Environment.ExpandEnvironmentVariables(c.file), Environment.ExpandEnvironmentVariables(c.args ?? "")); i.CreateNoWindow = true; i.UseShellExecute = false; i.WorkingDirectory = string.IsNullOrEmpty(c.workingDirectory) ? Config.Dir : Environment.ExpandEnvironmentVariables(c.workingDirectory); using (Process.Start(i)) { } }
        catch (Exception e) { power.Cancel(null); MessageBox.Show("명령을 실행하지 못했습니다: " + e.Message, "Basalt"); }
    }
}

static class Program {
    [STAThread] static void Main(string[] a) {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Config c;
        try { c = Config.Load(Path.Combine(Config.Dir, "BasaltTray.json")); } catch (Exception e) { MessageBox.Show("BasaltTray.json을 읽지 못했습니다: " + e.Message, "Basalt Tray"); return; }
        if (a.Length >= 2 && a[0] == "--shot") { Shot(c, a[1], a.Length > 2); return; }
        bool first; using (Mutex m = new Mutex(true, "Local\\BasaltTray", out first)) { if (first) Application.Run(new TrayApp(c)); }
    }
    // 화면을 띄우지 않고 현재 값과 상태별 아이콘을 그림으로 저장한다(확인용).
    static void Shot(Config c, string file, bool press) {
        Monitor mon = new Monitor(c); Thread.Sleep(1000); Snap s = mon.Read(); Popup p = new Popup(); p.CanStart = c.start != null; p.CanStop = c.stop != null; PowerSwitch w = new PowerSwitch(); w.Step(s.State, DateTime.Now); if (press) { w.Press(DateTime.Now); s.State = w.Shown; } p.Set(s, w); p.Location = new Point(-5000, -5000); p.Show(); Application.DoEvents();
        using (Bitmap b = new Bitmap(p.Width, p.Height + 90)) {
            using (Graphics g = Graphics.FromImage(b)) {
                g.Clear(Color.FromArgb(28, 28, 28)); int x = 10;
                foreach (State st in Enum.GetValues(typeof(State))) { Snap q = new Snap(); q.State = st; q.Cpu = 20; q.RamTotal = 100; q.RamUsed = 87; q.Gpu = st == State.Busy ? 96 : 4; using (Bitmap i = Icons.Draw(q, 20)) { g.DrawImage(i, x, p.Height + 8); g.InterpolationMode = InterpolationMode.NearestNeighbor; g.DrawImage(i, x, p.Height + 38, 40, 40); } x += 56; }
            }
            p.DrawToBitmap(b, new Rectangle(0, 0, p.Width, p.Height)); b.Save(file);
        }
    }
}
