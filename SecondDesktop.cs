// A second Windows desktop with its own mouse and keyboard, using a Windows child session.
// Build with build.cmd. "--enable" and "--disable" (as administrator) switch the Windows feature.
// "--run-macro <file>" is what the app runs inside the second desktop.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[ComImport, Guid("302D8188-0052-4807-806A-362B628F9AC5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMsRdpExtendedSettings
{
    void put_Property([MarshalAs(UnmanagedType.BStr)] string name, [In, MarshalAs(UnmanagedType.Struct)] ref object value);
}

class RdpControl : AxHost
{
    // MsRdpClient9NotSafeForScripting, in mstscax.dll
    public RdpControl() : base("8B918B82-7985-4C24-89DF-C33AD2BBFBCD") { }
}

static class Native
{
    [DllImport("wtsapi32.dll", SetLastError = true)]
    public static extern bool WTSEnableChildSessions(bool enable);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    public static extern bool WTSIsChildSessionsEnabled(out bool enabled);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    static extern bool WTSGetChildSessionId(out uint sessionId);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    public static extern bool WTSLogoffSession(IntPtr server, uint sessionId, bool wait);

    // Returns null when there is no child session.
    public static uint? ChildId()
    {
        uint id;
        return WTSGetChildSessionId(out id) && id != 0xFFFFFFFF ? id : (uint?)null;
    }
}

class MainForm : Form
{
    const string SettingsKey = @"HKEY_CURRENT_USER\Software\SecondDesktop";
    enum Phase { Setup, Connecting, WaitingForDesktop, StartingMacro, Running }

    readonly RdpControl rdp = new RdpControl();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 500 };
    readonly Panel setup = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
    readonly Panel bar = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Color.White, Visible = false };
    readonly TextBox macroPath = new TextBox { ReadOnly = true, Bounds = new Rectangle(32, 138, 366, 27), AccessibleName = "Macro file" };
    readonly Button browse = new Button { Text = "&Browse...", Bounds = new Rectangle(406, 136, 102, 30) };
    readonly Button start = new Button { Text = "&Start", Bounds = new Rectangle(32, 186, 476, 46) };
    readonly Label steps = new Label { Bounds = new Rectangle(32, 250, 476, 90) };
    readonly Label status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 0, 0) };

    Phase phase = Phase.Setup;
    DateTime deadline;
    bool macroSeen;
    dynamic task;

    public MainForm()
    {
        Text = "Second Desktop";
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(540, 360);
        MinimumSize = Size;
        StartPosition = FormStartPosition.CenterScreen;

        var title = new Label { Text = "Second Desktop", Font = new Font("Segoe UI Semibold", 20), Bounds = new Rectangle(27, 20, 480, 42) };
        var intro = new Label { Text = "Runs your macro on its own desktop, so you can keep using this one.", Bounds = new Rectangle(32, 66, 480, 24) };
        var ask = new Label { Text = "Where is your macro?", Font = new Font("Segoe UI Semibold", 10), Bounds = new Rectangle(32, 110, 480, 24) };
        start.Font = new Font("Segoe UI Semibold", 12);
        start.FlatStyle = FlatStyle.Flat;
        start.FlatAppearance.BorderSize = 0;
        setup.Controls.AddRange(new Control[] { title, intro, ask, macroPath, browse, start, steps });

        var stop = new Button { Text = "Shut down", Dock = DockStyle.Right, Width = 120 };
        bar.Controls.Add(status);
        bar.Controls.Add(stop);

        ((ISupportInitialize)rdp).BeginInit();
        rdp.Dock = DockStyle.Fill;
        Controls.Add(setup); // first = in front, covers the desktop until the macro is running
        Controls.Add(rdp);
        Controls.Add(bar);
        ((ISupportInitialize)rdp).EndInit();

        string saved = Registry.GetValue(SettingsKey, "MacroPath", null) as string;
        macroPath.Text = File.Exists(saved) ? saved : "";
        AcceptButton = start;
        ShowSetup();

        browse.Click += delegate { Browse(); };
        start.Click += delegate { Start(); };
        stop.Click += delegate { Close(); };
        FormClosing += OnClosing;
        timer.Tick += delegate { Advance(); };
    }

    void ShowSetup()
    {
        phase = Phase.Setup;
        timer.Stop();
        browse.Enabled = true;
        start.Enabled = macroPath.Text != "";
        macroPath.Select(macroPath.TextLength, 0); // show the file name, not the start of a long path
        start.BackColor = start.Enabled ? Color.FromArgb(0, 95, 184) : Color.Gainsboro;
        start.ForeColor = Color.White;
        start.Text = "&Start";
        steps.Text = start.Enabled ? "Opens the second desktop, opens your macro, and presses F1 for you."
                                   : "Choose your macro's .exe file to begin. You only need to do this once.";
        if (start.Enabled) start.Select(); else browse.Select();
    }

    void Browse()
    {
        using (var dialog = new OpenFileDialog { Title = "Choose your macro", Filter = "Programs (*.exe)|*.exe" })
        {
            if (macroPath.Text != "") dialog.InitialDirectory = Path.GetDirectoryName(macroPath.Text);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            macroPath.Text = dialog.FileName;
            Registry.SetValue(SettingsKey, "MacroPath", dialog.FileName);
            ShowSetup();
        }
    }

    void Start()
    {
        if (!File.Exists(macroPath.Text))
        {
            MessageBox.Show(this, "The macro file is no longer there. Please choose it again.", Text);
            macroPath.Text = "";
            ShowSetup();
            return;
        }
        if (!CloseOnMainDesktop()) return;

        browse.Enabled = start.Enabled = false;
        start.BackColor = Color.Gainsboro;
        start.Text = "Starting...";
        SetPhase(Phase.Connecting);
        try { Connect(); }
        catch (Exception ex)
        {
            ShowSetup();
            MessageBox.Show(this, ex.Message, "Could not open the second desktop");
        }
    }

    // Roblox and the macro only work in the second desktop when they are not also open on the main one.
    bool CloseOnMainDesktop()
    {
        int here = Process.GetCurrentProcess().SessionId;
        Process[] open = Process.GetProcessesByName("RobloxPlayerBeta").Concat(Process.GetProcessesByName(MacroName))
            .Where(p => p.SessionId == here).ToArray();
        if (open.Length == 0) return true;
        if (MessageBox.Show(this, "Roblox or your macro is already open on this desktop, maybe hidden near the clock. " +
            "It has to be closed first.\n\nClose it now and continue?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        foreach (Process p in open)
        {
            try { p.Kill(); p.WaitForExit(5000); }
            catch (InvalidOperationException) { } // already closed
            catch (Win32Exception ex)
            {
                MessageBox.Show(this, "Please close " + p.ProcessName + " yourself, then try again.\n\n" + ex.Message, Text);
                return false;
            }
        }
        return true;
    }

    string MacroName { get { return Path.GetFileNameWithoutExtension(macroPath.Text); } }

    void Connect()
    {
        dynamic client = rdp.GetOcx();
        client.Server = "localhost";
        client.DesktopWidth = 1920;
        client.DesktopHeight = 1080;
        client.ColorDepth = 32;
        client.AdvancedSettings9.SmartSizing = true;
        client.AdvancedSettings9.AudioRedirectionMode = 2; // no sound from the second desktop
        client.AdvancedSettings9.EnableCredSspSupport = true; // child sessions refuse to connect without it

        object yes = true;
        ((IMsRdpExtendedSettings)rdp.GetOcx()).put_Property("ConnectToChildSession", ref yes);
        new Thread(SkipStartupApps) { IsBackground = true }.Start();
        client.Connect();
        timer.Start();
    }

    // Explorer skips startup apps in any session that already has these markers.
    // They are volatile (never saved to disk) and keyed by session, so the main desktop is unaffected.
    // shortcut: undocumented Explorer behavior, recheck after major Windows updates
    static void SkipStartupApps()
    {
        uint? id;
        while ((id = Native.ChildId()) == null) Thread.Sleep(10);
        try
        {
            foreach (string marker in new[] { "StartupHasBeenRun", "RunStuffHasBeenRun" })
                Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\" + id + @"\" + marker,
                    RegistryKeyPermissionCheck.Default, RegistryOptions.Volatile).Dispose();
        }
        catch (Exception) { } // worst case the startup apps open twice, not worth losing the desktop over
    }

    void SetPhase(Phase next)
    {
        phase = next;
        deadline = DateTime.UtcNow.AddSeconds(90);
        ShowSteps(next == Phase.StartingMacro ? 1 : 0);
    }

    void ShowSteps(int current)
    {
        string[] names = { "Opening the second desktop", "Opening your macro", "Pressing F1 to start it" };
        steps.Text = string.Join("\n", names.Select((n, i) => (i < current ? "✓  " : i == current ? "●  " : "○  ") + n));
    }

    static bool InSession(string process, uint id)
    {
        return Process.GetProcessesByName(process).Any(p => p.SessionId == id);
    }

    void Advance()
    {
        dynamic client = rdp.GetOcx();
        int state = client.Connected; // 0 = no, 1 = yes, 2 = connecting
        uint? id = Native.ChildId();

        if (phase == Phase.Connecting)
        {
            if (state == 1) SetPhase(Phase.WaitingForDesktop);
            else if (state == 0) SignInFailed();
            return;
        }
        if (state == 0)
        {
            status.Text = "○  Disconnected";
            if (id == null) Close(); // signed out from inside
            return;
        }
        if (id == null) return;
        if (phase == Phase.Running)
        {
            if (macroSeen && !InSession(MacroName, id.Value)) status.Text = "\u25CB  Your macro has closed";
            return;
        }

        if (phase == Phase.WaitingForDesktop)
        {
            if (InSession(MacroName, id.Value)) ShowDesktop("Your macro was already open.");
            else if (InSession("explorer", id.Value))
            {
                SetPhase(Phase.StartingMacro);
                try { task = MacroStarter.Launch(macroPath.Text, id.Value); }
                catch (Exception ex) { ShowDesktop("Could not open your macro (" + ex.Message.Trim() + "). Open it in here and press F1."); }
            }
            else if (DateTime.UtcNow > deadline) ShowDesktop("This is taking a while. Open your macro in here and press F1.");
            return;
        }

        if (InSession(MacroName, id.Value)) ShowSteps(2);
        int result = task.LastTaskResult;
        bool pending = result == 0x41301 || result == 0x41303; // running, not started yet
        if (pending && DateTime.UtcNow < deadline) return;
        ShowDesktop(result == MacroStarter.Started ? "Macro running"
                  : result == MacroStarter.NotConfirmed ? "Your macro is open. If it has not started, press F1 in here."
                  : "Could not open your macro. Open it in here and press F1.");
    }

    void SignInFailed()
    {
        ShowSetup();
        if (MessageBox.Show(this, "Windows did not complete the sign-in.\n\nYour Windows account needs a password (a PIN is not enough). " +
            "Open the Windows page where you can add one?", "Could not open the second desktop",
            MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
            Process.Start("ms-settings:signinoptions");
    }

    void ShowDesktop(string message)
    {
        phase = Phase.Running;
        uint? id = Native.ChildId();
        macroSeen = id != null && InSession(MacroName, id.Value);
        MacroStarter.CleanUp();
        status.Text = "●  " + message;
        setup.Visible = false;
        bar.Visible = true;
        Size = new Size(1280, 800);
        CenterToScreen();
    }

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        uint? id = Native.ChildId();
        if (id == null) return;
        if (e.CloseReason == CloseReason.UserClosing &&
            MessageBox.Show(this, "Shut down the second desktop? Your macro and everything else in it will close.",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
        {
            e.Cancel = true;
            return;
        }
        if (!Native.WTSLogoffSession(IntPtr.Zero, id.Value, false) && Native.ChildId() != null)
        {
            e.Cancel = true;
            MessageBox.Show(this, "Try signing out from inside it instead.", "Could not shut down the second desktop");
            return;
        }
        timer.Stop();
        MacroStarter.CleanUp();
    }
}

// Task Scheduler can start a program in a chosen session without administrator rights.
// It starts this same .exe inside the second desktop, which opens the macro and presses F1 there.
static class MacroStarter
{
    public const int Started = 0, NotConfirmed = 2;
    const string TaskName = "SecondDesktopStartMacro";

    [DllImport("user32.dll")]
    static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    static dynamic Folder(out dynamic service)
    {
        service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect();
        return service.GetFolder("\\");
    }

    public static dynamic Launch(string macro, uint sessionId)
    {
        dynamic service;
        dynamic folder = Folder(out service);
        dynamic definition = service.NewTask(0);
        definition.Settings.Priority = 5; // the default runs the macro below normal priority
        definition.Settings.DisallowStartIfOnBatteries = false;
        definition.Settings.StopIfGoingOnBatteries = false;
        dynamic action = definition.Actions.Create(0);
        action.Path = Application.ExecutablePath;
        action.Arguments = "--run-macro \"" + macro + "\"";
        dynamic task = folder.RegisterTaskDefinition(TaskName, definition, 6, null, null, 3, null); // create or update, as this user
        task.RunEx(null, 4, (int)sessionId, null); // 4 = run in the given session
        return task;
    }

    public static void CleanUp()
    {
        try
        {
            dynamic service;
            Folder(out service).DeleteTask(TaskName, 0);
        }
        catch (Exception) { } // nothing to remove
    }

    // Runs inside the second desktop.
    public static int Run(string macro)
    {
        string folder = Path.GetDirectoryName(macro);
        DateTime began = DateTime.UtcNow;
        Process.Start(new ProcessStartInfo(macro) { UseShellExecute = false, WorkingDirectory = folder });
        // A macro without Revolution's log still gets its F1, just after the full wait.
        WaitForLog(folder, began, "Macro Loaded", 30);
        Thread.Sleep(2000);
        keybd_event(0x70, 0x3B, 0, UIntPtr.Zero);
        Thread.Sleep(100);
        keybd_event(0x70, 0x3B, 2, UIntPtr.Zero);
        // Pressed only once: a second F1 could land on a macro that is already running.
        return WaitForLog(folder, began, "Starting Macro", 15) ? Started : NotConfirmed;
    }

    static bool WaitForLog(string folder, DateTime since, string text, int seconds)
    {
        var logs = new DirectoryInfo(Path.Combine(folder, "logs"));
        for (DateTime end = DateTime.UtcNow.AddSeconds(seconds); DateTime.UtcNow < end; Thread.Sleep(250))
        {
            logs.Refresh();
            if (!logs.Exists) continue;
            foreach (FileInfo log in logs.GetFiles("*.log").Where(l => l.CreationTimeUtc >= since))
                using (var reader = new StreamReader(new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                    if (reader.ReadToEnd().Contains(text)) return true;
        }
        return false;
    }
}
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && (args[0] == "--enable" || args[0] == "--disable"))
            return Native.WTSEnableChildSessions(args[0] == "--enable") ? 0 : Marshal.GetLastWin32Error();

        if (args.Length == 2 && args[0] == "--run-macro") return MacroStarter.Run(args[1]);

        Application.EnableVisualStyles();
        bool first;
        // Global, so a copy opened inside the second desktop is caught too.
        using (new Mutex(true, @"Global\SecondDesktop", out first))
        {
            if (!first)
            {
                MessageBox.Show("The second desktop is already open.", "Second Desktop");
                return 1;
            }
            if (!EnsureEnabled()) return 1;
            Application.Run(new MainForm());
            return 0;
        }
    }

    // First run only: Windows asks for administrator approval.
    static bool EnsureEnabled()
    {
        bool on;
        if (Native.WTSIsChildSessionsEnabled(out on) && on) return true;
        try
        {
            using (Process p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--enable") { Verb = "runas" }))
            {
                p.WaitForExit();
                if (p.ExitCode == 0) return true;
                throw new Win32Exception(p.ExitCode);
            }
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show("The second desktop needs a Windows feature called child sessions, and it could not be turned on.\n\n" + ex.Message,
                "Second Desktop");
            return false;
        }
    }
}
