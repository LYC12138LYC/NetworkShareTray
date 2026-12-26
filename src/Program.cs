using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Net.NetworkInformation;
using System.Linq;
using System.ServiceProcess;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Security.Principal;
using Microsoft.Win32;

class NetworkShare : Form
{
    const string key = @"Software\NetworkShareTray";
    NotifyIcon tray = new NotifyIcon();
    ToolStripMenuItem toggle = new ToolStripMenuItem(), info = new ToolStripMenuItem();
    Label status = new Label(), detail = new Label();
    Button button = new Button();
    volatile bool active;
    volatile int version;
    AutoResetEvent wake = new AutoResetEvent(false);
    bool closing;
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr h);
    static Icon MakeIcon(Color color)
    {
        using (var b = new Bitmap(64, 64))
        using (var g = Graphics.FromImage(b))
        using (var brush = new SolidBrush(color))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(brush, 1, 1, 62, 62);
            using (var p = new Pen(Color.White, 5))
            {
                g.DrawLines(p, new Point[] { new Point(16, 43), new Point(16, 32), new Point(48, 32), new Point(48, 43) });
                g.DrawLine(p, 32, 32, 32, 17);
            }

            foreach (var pt in new[]
            {
                new Point(32, 17),
                new Point(16, 44),
                new Point(48, 44)
            }

            )
                g.FillRectangle(Brushes.White, pt.X - 7, pt.Y - 7, 14, 14);
            IntPtr h = b.GetHicon();
            try
            {
                return (Icon)Icon.FromHandle(h).Clone();
            }
            finally
            {
                DestroyIcon(h);
            }
        }
    }

    Icon green = MakeIcon(Color.FromArgb(0, 148, 113)), gray = MakeIcon(Color.SlateGray), amber = MakeIcon(Color.DarkOrange);
    [STAThread]
    static void Main(string[] args)
    {
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath, "/show") { Verb = "runas", UseShellExecute = true });
            }
            catch
            {
            }

            return;
        }

        bool first;
        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\NetworkShareTray.Open", out first))
        {
            if (!first)
            {
                if (args.Contains("/show") || args.Length == 0)
                    signal.Set();
                return;
            }

            Application.EnableVisualStyles();
            using (var app = new NetworkShare())
            {
                var timer = new System.Windows.Forms.Timer
                {
                    Interval = 500
                };
                timer.Tick += delegate
                {
                    if (signal.WaitOne(0))
                        app.OpenWindow();
                };
                timer.Start();
                if (!args.Contains("/silent"))
                    app.OpenWindow();
                Application.Run();
                timer.Dispose();
            }
        }
    }

    class Adapter
    {
        public string Id, Name, Description;
        public override string ToString()
        {
            return Description;
        }
    }

    ComboBox from = new ComboBox(), to = new ComboBox();
    Button apply = new Button(), reload = new Button();
    Label hint = new Label();
    volatile bool busy;
    static readonly object gate = new object ();
    static string Source = "", Target = "";
    static void LoadPair()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(key))
        {
            if (k == null)
                return;
            string[] ids = Convert.ToString(k.GetValue("Pair", "")).Split('|');
            Guid a, b;
            if (ids.Length == 2 && Guid.TryParse(ids[0], out a) && Guid.TryParse(ids[1], out b) && a != b)
            {
                Source = a.ToString("B");
                Target = b.ToString("B");
            }
        }
    }

    static bool Same(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    static bool Online(NetworkInterface n)
    {
        return n.OperationalStatus == OperationalStatus.Up;
    }

    static bool Gateway(NetworkInterface n)
    {
        return n.GetIPProperties().GatewayAddresses.Any(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
    }

    void Populate()
    {
        var items = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel).OrderByDescending(n => Online(n)).ThenBy(n => n.Name).Select(n => new Adapter { Id = n.Id, Name = n.Name, Description = n.Name + "   ·   " + (Online(n) ? "已连接" : "未连接") + "   ·   " + n.Description }).ToList();
        foreach (var box in new[]
        {
            from,
            to
        }

        )
        {
            string id = box == from ? Source : Target;
            box.Items.Clear();
            box.Items.AddRange(items.ToArray());
            box.SelectedItem = items.FirstOrDefault(a => Same(a.Id, id));
        }

        ValidatePair();
    }

    void ValidatePair()
    {
        var a = from.SelectedItem as Adapter;
        var b = to.SelectedItem as Adapter;
        bool valid = a != null && b != null && !Same(a.Id, b.Id);
        apply.Enabled = valid && !busy;
        hint.Text = !valid ? "请选择两个不同的网络适配器。" : Same(a.Id, Source) && Same(b.Id, Target) ? "已保存此方向。应用时会检查并修复当前共享。" : "尚未应用。切换共享可能会短暂中断原连接。";
    }

    void OpenWindow()
    {
        if (!Visible && !busy)
            Populate();
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    void SetBusy(bool value)
    {
        busy = value;
        toggle.Enabled = button.Enabled = from.Enabled = to.Enabled = reload.Enabled = !value;
        apply.Text = value ? "正在应用…" : "应用共享";
        ValidatePair();
    }

    void ApplyPair()
    {
        var a = (Adapter)from.SelectedItem;
        var b = (Adapter)to.SelectedItem;
        if (a == null || b == null || Same(a.Id, b.Id) || busy)
            return;
        if (MessageBox.Show(this, "将「" + a.Name + "」的网络共享到「" + b.Name + "」？\n\nWindows 将替换现有共享，并可能修改「" + b.Name + "」的 IPv4 地址。原连接可能短暂中断。", "确认共享方向", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK)
            return;
        SetBusy(true);
        version++;
        hint.Text = "正在检查所选适配器和共享配置…";
        var t = new Thread(delegate ()
        {
            string error = null;
            try
            {
                lock (gate)
                {
                    Change(a.Id, b.Id);
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            BeginInvoke((Action)(() =>
            {
                SetBusy(false);
                if (error != null)
                {
                    MessageBox.Show(this, error, "未能应用共享", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                {
                    hint.Text = "已应用并保存。" + (active ? "自动恢复已开启。" : "自动恢复仍处于关闭状态。");
                }

                RefreshState();
                wake.Set();
            }));
        });
        t.IsBackground = true;
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    NetworkShare()
    {
        LoadPair();
        Text = "网络共享助手";
        Icon = green;
        Font = new Font("Microsoft YaHei UI", 10);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        BackColor = Color.White;
        ClientSize = new Size(560, 432);
        var title = new Label
        {
            Text = "网络共享",
            Font = new Font(Font.FontFamily, 16, FontStyle.Bold),
            Bounds = new Rectangle(22, 18, 315, 38)
        };
        reload.Text = "刷新列表";
        reload.Bounds = new Rectangle(424, 18, 112, 34);
        reload.Click += delegate
        {
            Populate();
        };
        var panel = new Panel
        {
            Bounds = new Rectangle(24, 67, 512, 94),
            BackColor = Color.FromArgb(239, 247, 247)
        };
        status.Bounds = new Rectangle(14, 9, 485, 26);
        status.Font = new Font(Font, FontStyle.Bold);
        status.ForeColor = Color.Teal;
        detail.Bounds = new Rectangle(14, 37, 485, 54);
        detail.ForeColor = Color.FromArgb(53, 72, 81);
        panel.Controls.AddRange(new Control[] { status, detail });
        foreach (var box in new[]
        {
            from,
            to
        }

        )
        {
            int y = box == from ? 184 : 235;
            Controls.Add(new Label { Text = box == from ? "网络来源" : "共享到", Bounds = new Rectangle(24, y + 3, 92, 28) });
            box.Bounds = new Rectangle(115, y, 421, 32);
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.DropDownWidth = 590;
            box.SelectedIndexChanged += delegate
            {
                ValidatePair();
            };
            Controls.Add(box);
        }

        hint.Bounds = new Rectangle(24, 280, 512, 45);
        hint.ForeColor = Color.DimGray;
        apply.Bounds = new Rectangle(390, 363, 146, 42);
        apply.Text = "应用共享";
        apply.ForeColor = Color.White;
        apply.BackColor = Color.Teal;
        apply.FlatStyle = FlatStyle.Flat;
        apply.Click += delegate
        {
            ApplyPair();
        };
        button.Bounds = new Rectangle(24, 363, 154, 42);
        button.Click += delegate
        {
            Switch();
        };
        var hide = new Button
        {
            Text = "返回托盘",
            Bounds = new Rectangle(241, 363, 135, 42)
        };
        hide.Click += delegate
        {
            Hide();
        };
        Controls.AddRange(new Control[] { title, panel, hint, apply, button, hide, reload });
        using (var g = CreateGraphics())
        {
            if (g.DpiX != 96)
                Scale(new SizeF(g.DpiX / 96, g.DpiY / 96));
        }

        FormClosing += delegate (object s, FormClosingEventArgs e)
        {
            if (busy && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }

            if (!closing && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };
        var menu = new ContextMenuStrip();
        info.Enabled = false;
        menu.Items.Add(info);
        menu.Items.Add("打开控制窗口", null, delegate
        {
            OpenWindow();
        });
        toggle.Click += delegate
        {
            Switch();
        };
        menu.Items.Add(toggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出程序（下次登录时启动）", null, delegate
        {
            if (busy)
                return;
            closing = true;
            tray.Visible = false;
            Application.Exit();
        });
        tray.ContextMenuStrip = menu;
        tray.MouseClick += delegate (object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                OpenWindow();
        };
        using (var k = Registry.CurrentUser.CreateSubKey(key))
            active = Convert.ToString(k.GetValue("Enabled", 1)) != "0";
        var h = Handle;
        RefreshState();
        tray.Visible = true;
        var worker = new Thread(Loop)
        {
            IsBackground = true
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        Application.ApplicationExit += delegate
        {
            tray.Visible = false;
            tray.Dispose();
        };
    }

    void Switch()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(key))
            k.SetValue("Enabled", active ? 0 : 1);
        active = !active;
        version++;
        RefreshState();
        wake.Set();
    }

    void RefreshState()
    {
        toggle.Checked = active;
        toggle.Text = "自动恢复网络共享";
        button.Text = active ? "关闭自动恢复" : "开启自动恢复";
        button.ForeColor = Color.Teal;
        Display(active ? "正在检查共享状态" : "自动恢复已关闭", active ? "每 20 秒检查一次，手机或网线重新连接后自动恢复。" : "已停止检查，现有网络共享保持不变。");
    }

    void Display(string msg, string note)
    {
        tray.Icon = !active ? gray : msg == "共享正常" ? green : amber;
        tray.Text = "网络共享 · " + msg;
        info.Text = msg;
        status.Text = msg;
        detail.Text = note;
    }

    void Loop()
    {
        for (;;)
        {
            int v = version;
            if (active && !busy)
            {
                string result;
                try
                {
                    lock (gate)
                    {
                        if (busy || v != version)
                            continue;
                        result = Check(true, () => active && v == version && !busy);
                    }
                }
                catch (Exception ex)
                {
                    result = "检查失败，将重试|" + ex.GetBaseException().Message;
                }

                if (result.Contains("失败"))
                    result = result.Replace("\r", " ").Replace("\n", " ");
                var parts = result.Split('|');
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (active && !busy && version == v)
                            Display(parts[0], parts[1]);
                    }));
                }
                catch
                {
                    return;
                }
            }

            wake.WaitOne(20000);
        }
    }

    static object Prop(object obj, string name, params object[] args)
    {
        return obj.GetType().InvokeMember(name, BindingFlags.GetProperty | BindingFlags.InvokeMethod, null, obj, args);
    }

    class Port
    {
        public string Id;
        public object Config;
        public int Role
        {
            get
            {
                return (bool)Prop(Config, "SharingEnabled") ? Convert.ToInt32(Prop(Config, "SharingConnectionType")) : -1;
            }
        }

        public void Set(int role)
        {
            if (role == Role)
                return;
            if (Role != -1)
                Config.GetType().InvokeMember("DisableSharing", BindingFlags.InvokeMethod, null, Config, new object[0]);
            if (role >= 0)
                Config.GetType().InvokeMember("EnableSharing", BindingFlags.InvokeMethod, null, Config, new object[] { role });
        }
    }

    static Port[] Ports(object m)
    {
        var list = new System.Collections.Generic.List<Port>();
        foreach (object c in (System.Collections.IEnumerable)Prop(m, "EnumEveryConnection"))
        {
            list.Add(new Port { Id = Convert.ToString(Prop(Prop(m, "NetConnectionProps", c), "Guid")), Config = Prop(m, "INetSharingConfigurationForINetConnection", c) });
        }

        return list.ToArray();
    }

    static void Assign(object m, string src, string dst)
    {
        var ports = Ports(m);
        if ((src != null && !ports.Any(p => Same(p.Id, src))) || (dst != null && !ports.Any(p => Same(p.Id, dst))))
            throw new Exception("Windows 共享服务无法找到所选适配器。");
        foreach (var p in ports.OrderByDescending(p => p.Role))
        {
            int role = p.Role;
            if (role >= 0 && !Same(p.Id, role == 0 ? src : dst))
                p.Set(-1);
        }

        if (src != null)
            Ports(m).First(p => Same(p.Id, src)).Set(0);
        if (dst != null)
            Ports(m).First(p => Same(p.Id, dst)).Set(1);
        var current = Ports(m);
        if ((src != null && !current.Any(p => Same(p.Id, src) && p.Role == 0)) || (dst != null && !current.Any(p => Same(p.Id, dst) && p.Role == 1)) || current.Any(p => p.Role >= 0 && !Same(p.Id, p.Role == 0 ? src : dst)))
            throw new Exception("共享方向验证失败。");
    }

    // Only an explicit confirmation allows replacing an existing pair.
    static void Change(string src, string dst)
    {
        if (Same(src, dst))
            throw new Exception("请选择不同的适配器。");
        var all = NetworkInterface.GetAllNetworkInterfaces();
        if (!all.Any(n => Same(n.Id, src) && Online(n) && Gateway(n)))
            throw new Exception("来源需要已连接并具有 IPv4 默认网关。请先接入网络并刷新列表。");
        if (!all.Any(n => Same(n.Id, dst) && Online(n)))
            throw new Exception("请先连接目标适配器，再刷新列表。");
        using (var svc = new ServiceController("SharedAccess"))
        {
            if (svc.Status == ServiceControllerStatus.Stopped)
                svc.Start();
            svc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(12));
        }

        object m = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.HNetShare"));
        try
        {
            var old = Ports(m);
            if (!old.Any(p => Same(p.Id, src)) || !old.Any(p => Same(p.Id, dst)))
                throw new Exception("所选接口不支持 Windows 网络共享。");
            var a = old.SingleOrDefault(p => p.Role == 0);
            var b = old.SingleOrDefault(p => p.Role == 1);
            try
            {
                Assign(m, src, dst);
                using (var k = Registry.CurrentUser.CreateSubKey(key))
                    k.SetValue("Pair", src + "|" + dst);
                Source = src;
                Target = dst;
            }
            catch (Exception e)
            {
                string msg = e.GetBaseException().Message;
                try
                {
                    Assign(m, a == null ? null : a.Id, b == null ? null : b.Id);
                    msg += "\n原共享方向已恢复。";
                }
                catch
                {
                    msg += "\n未能确认原共享已恢复，请检查 Windows 网络连接。";
                }

                throw new Exception(msg);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(m);
        }
    }

    // Background checks never replace another active connection.
    static string Check(bool repair, Func<bool> allowed)
    {
        if (String.IsNullOrEmpty(Source) || String.IsNullOrEmpty(Target))
            return "尚未配置|请选择网络来源和共享目标，点击应用共享。";
        var all = NetworkInterface.GetAllNetworkInterfaces();
        var lan = all.FirstOrDefault(x => x.Id.Equals(Target, StringComparison.OrdinalIgnoreCase));
        if (lan == null || lan.OperationalStatus != OperationalStatus.Up)
            return "等待目标连接|请启用并连接目标适配器，或重新选择共享方向。";
        var candidates = all.Where(x => x.OperationalStatus == OperationalStatus.Up && x.GetIPProperties().GatewayAddresses.Any(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)).ToList();
        var upstream = candidates.FirstOrDefault(x => x.Id.Equals(Source, StringComparison.OrdinalIgnoreCase));
        if (upstream == null)
            return "等待来源网络|请确认来源适配器已连接并具有 IPv4 默认网关。";
        object manager = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.HNetShare"));
        try
        {
            object wan = null, client = null;
            foreach (object c in (System.Collections.IEnumerable)Prop(manager, "EnumEveryConnection"))
            {
                string id = Convert.ToString(Prop(Prop(manager, "NetConnectionProps", c), "Guid"));
                var cfg = Prop(manager, "INetSharingConfigurationForINetConnection", c);
                if (id.Equals(upstream.Id, StringComparison.OrdinalIgnoreCase))
                    wan = cfg;
                else if (id.Equals(lan.Id, StringComparison.OrdinalIgnoreCase))
                    client = cfg;
                else if ((bool)Prop(cfg, "SharingEnabled"))
                    return "其他连接正在共享|为保留其他共享设置，已暂停恢复。";
            }

            if (wan == null || client == null)
                return "等待网卡就绪|Windows 尚未识别共享接口。";
            using (var service = new ServiceController("SharedAccess"))
            {
                if (service.Status == ServiceControllerStatus.Stopped && repair && allowed())
                {
                    service.Start();
                    service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(12));
                    return "正在启动共享服务|稍后将重新检查共享配置。";
                }

                bool w = (bool)Prop(wan, "SharingEnabled"), l = (bool)Prop(client, "SharingEnabled");
                if ((w && Convert.ToInt32(Prop(wan, "SharingConnectionType")) != 0) || (l && Convert.ToInt32(Prop(client, "SharingConnectionType")) != 1))
                    return "共享方向已改变|为保留手动设置，已暂停恢复。";
                if (!w || !l)
                {
                    if (repair && allowed())
                    {
                        if (!w)
                            wan.GetType().InvokeMember("EnableSharing", BindingFlags.InvokeMethod, null, wan, new object[] { 0 });
                        if (!l && allowed())
                            client.GetType().InvokeMember("EnableSharing", BindingFlags.InvokeMethod, null, client, new object[] { 1 });
                    }

                    return "等待确认共享配置|稍后将重新检查共享状态。";
                }

                if (service.Status != ServiceControllerStatus.Running)
                    return "等待共享服务|服务状态为 " + service.Status;
                var ip = lan.GetIPProperties().UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."));
                if (ip == null)
                    return "等待网口地址|共享已启用，正在等待 IPv4 地址。";
                return "共享正常|" + upstream.Name + " → " + lan.Name + "    网关 " + ip.Address + "\r\n自动恢复已开启，每 20 秒检查一次。";
            }
        }
        finally
        {
            Marshal.ReleaseComObject(manager);
        }
    }
}
