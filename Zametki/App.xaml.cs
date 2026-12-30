namespace Zametki;

public partial class App : Application
{
    Mutex? singleton;
    EventWaitHandle? signal;
    RegisteredWaitHandle? watch;
    protected override void OnStartup(StartupEventArgs args)
    {
        base.OnStartup(args);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("ru-RU");
        try
        {
            var profile = Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME");
#if QA
            if(profile==null)throw new InvalidOperationException("QA requires ZAMETKI_TEST_HOME");
#endif
            var home = Path.GetFullPath(profile ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zametki"));
            var suffix = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(home.ToLowerInvariant())))[..20];
            singleton = new Mutex(true, @"Local\Zametki." + suffix, out var owns);
            signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Zametki.Show." + suffix);
            if (!owns) { Native.AllowSetForegroundWindow(-1); signal.Set(); Shutdown(); return; }
            var store = new Store(home);
            var loading = Task.Run(store.Open);
            var window = new MainWindow(store);
            MainWindow = window;
            loading.GetAwaiter().GetResult();
            if (profile != null && args.Args.Contains("--smoke"))
            {
                window.ContentRendered += window.VerifyRelease;
            }
            window.Start(args.Args.Contains("--tray"));
#if QA
            window.Checks(args.Args);
#endif
            watch = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => Dispatcher.BeginInvoke(() => window.Summon(false)), null, -1, false);
            SessionEnding += (_, e) => e.Cancel = !window.PrepareSessionEnd();
        }
        catch (Exception e)
        {
#if QA
          File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("ZAMETKI_TEST_HOME")!,"failed.log"),e.ToString());Shutdown(2);return;
#else
            MessageBox.Show("Не удалось открыть «Заметки».\n" + e.Message, "Заметки", MessageBoxButton.OK, MessageBoxImage.Error); Shutdown(1);
#endif
        }
    }
    protected override void OnExit(ExitEventArgs e) { watch?.Unregister(null); signal?.Dispose(); singleton?.Dispose(); base.OnExit(e); }
}

internal static class Native
{
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mod, uint key);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr h, int kind, out uint x, out uint y);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int key, ref int value, int size);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out Bounds rect);
    [StructLayout(LayoutKind.Sequential)] public struct Bounds { public int Left, Top, Right, Bottom; }
}
public record Placement(string Screen, double X, double Y, double W, double H);
public class Preferences
{
    public bool HideNotesOutside { get; set; }
    public bool HideClipboardOutside { get; set; }
    public Placement? Small { get; set; }
    public Placement? Large { get; set; }
    public string Theme { get; set; } = "Тёмная";
    public bool Motion { get; set; } = true;
    public bool Glass { get; set; } = true;
    public bool Depth { get; set; } = true;
    public int Font { get; set; } = 16;
    public double Spacing { get; set; } = 1.5;
    public int Measure { get; set; } = 680;
    public double Side { get; set; } = 202;
    public double Middle { get; set; } = 310;
    public bool Backups { get; set; } = true;
    public string BackupDir { get; set; } = "";
    public Dictionary<string, string> Keys { get; set; } = new();
    public static Preferences Load(string path) { try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path)) ?? new(); } catch { return new(); } }
    public void Save(string path) { File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this)); File.Move(path + ".tmp", path, true); }
}