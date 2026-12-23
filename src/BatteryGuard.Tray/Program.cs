using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using BatteryGuard.Core;
using BatteryGuard.Core.Ui;

namespace BatteryGuard.Tray;

internal sealed record ProgramOptions(string? Pipe, string? History, bool Show, string? Render);

internal static class Program
{
    private const int AsfwAny = -1;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    [STAThread]
    private static int Main(string[] args)
    {
        if (!TryParse(args, out ProgramOptions options))
        {
            Console.Error.WriteLine("Usage: BatteryGuard [--pipe <name>] [--history <folder>] [--show] [--render <folder>]");
            return 2;
        }

        if (options.Render is not null)
        {
            RenderAll(options.Render);
            return 0;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var mutex = new Mutex(true, @"Local\BatteryGuard-Tray", out bool createdNew);
        if (!createdNew)
        {
            try
            {
                AllowSetForegroundWindow(AsfwAny);
                using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\BatteryGuard-Tray-Show");
                showEvent.Set();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
            {
                // The first instance is starting or stopping; nothing else to do.
            }
            return 0;
        }

        string pipe = options.Pipe ?? PipeClient.DefaultPipe;
        string history = options.History ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BatteryGuard", "history");
        using var context = new TrayApp(pipe, history, options.Show);
        Application.Run(context);
        return 0;
    }

    private static bool TryParse(string[] args, out ProgramOptions options)
    {
        string? pipe = null;
        string? history = null;
        string? render = null;
        bool show = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--show":
                    show = true;
                    break;
                case "--pipe":
                case "--history":
                case "--render":
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal) || args[i + 1].Length == 0)
                    {
                        options = new(null, null, false, null);
                        return false;
                    }
                    string value = args[++i];
                    if (arg == "--pipe") pipe = value;
                    else if (arg == "--history") history = value;
                    else render = value;
                    break;
                default:
                    options = new(null, null, false, null);
                    return false;
            }
        }
        options = new(pipe, history, show, render);
        return true;
    }

    private static GuardReply Sample(GuardState? state, GuardMode mode, int soc, double temp, bool onAc = true,
        int health = 84, int cycles = 312) => new()
    {
        Ok = true,
        Health = EngineHealth.Ok,
        State = state,
        Mode = mode,
        Soc = soc,
        Limit = mode == GuardMode.Protect ? 55 : 100,
        StopAt = 65,
        ResumeAt = 55,
        TempC = temp,
        HealthPercent = health,
        Cycles = cycles,
        Heat = true,
        HeatPauseC = 40,
        HeatResumeC = 37,
        CurrentMa = state == GuardState.Charging ? 2100 : state == GuardState.FullOnce ? 1500 : 0,
    };

    internal static ScreenState SampleState(string name) => name switch
    {
        "holding" => new(Sample(GuardState.Holding, GuardMode.Protect, 61, 33.5), true, false, 24, [], 1, 55, 65, "", 0, false, "", null, true),
        "charging" => new(Sample(GuardState.Charging, GuardMode.Protect, 57, 34.8), true, false, 24, [], 1, 55, 65, "", 0, false, "", null, true),
        "heat" => new(Sample(GuardState.HeatPause, GuardMode.Protect, 58, 41.2), true, false, 24, [], 1, 55, 65, "", 0, false, "", null, true),
        "fullonce" => new(Sample(GuardState.FullOnce, GuardMode.FullOnce, 76, 35.2), true, false, 24, [], 1, 55, 65, "", 0, false, "", null, true),
        "off" => new(Sample(GuardState.Off, GuardMode.Off, 61, 33.5), true, false, 24, [], 1, 55, 65, "", 0, false, "", null, true),
        "battery" => new(Sample(GuardState.Holding, GuardMode.Protect, 61, 33.5), false, false, 24, [], 1, 55, 65, "", 0, false, "", null, true),
        "noservice" => new(null, true, false, 24, [], 1, 55, 65, "", 0, false, "", null, true),
        "conflict" => new(new GuardReply
        {
            Ok = true,
            Health = EngineHealth.Conflict,
            State = null,
            Mode = GuardMode.Protect,
            Soc = 61,
            Limit = 61,
            StopAt = 65,
            ResumeAt = 55,
            TempC = 33.5,
            HealthPercent = 84,
            Cycles = 312,
            Heat = true,
            HeatPauseC = 40,
            HeatResumeC = 37,
            Error = "Another app keeps changing the charge limit.",
        }, true, false, 24, [], 1, 55, 65, "", 0, false, "", null, true),
        "history" => new(Sample(GuardState.Holding, GuardMode.Protect, 61, 33.5), true, true, 24, SampleBars(), 1, 55, 65, "", 0, false, "", null, true),
        _ => throw new ArgumentException("Unknown render state: " + name),
    };

    private static HistoryBar[] SampleBars()
    {
        var bars = new HistoryBar[HistoryReader.Bars];
        for (int i = 0; i < bars.Length; i++)
        {
            double p = (i / 77.0 * 1.35 + 0.18) % 1.0;
            bool up = p > 0.86;
            double soc = up ? 55 + (p - 0.86) / 0.14 * 10 : 65 - p / 0.86 * 10;
            double temp = 31.5 + 1.4 * Math.Sin(i / 5.0) + (up ? 3.2 : 0);
            bars[i] = new HistoryBar(Math.Round(soc, 1), Math.Round(temp, 1));
        }
        return bars;
    }

    private static void RenderAll(string folder)
    {
        Directory.CreateDirectory(folder);
        string[] names = ["holding", "charging", "heat", "fullonce", "off", "battery", "noservice", "conflict", "history"];
        foreach (string name in names)
        {
            ScreenState state = SampleState(name);
            foreach (int scaleInt in new[] { 1, 2 })
            {
                float scale = scaleInt;
                int w = (int)Math.Round(Screen.Size.Width * scale);
                int h = (int)Math.Round(Screen.Size.Height * scale);
                using var bitmap = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Theme.GroundSolid);
                    Screen.Paint(g, state with { Solid = true }, scale);
                }
                bitmap.Save(Path.Combine(folder, $"{name}-{scaleInt}.png"), ImageFormat.Png);
            }
        }

        ScreenState transparent = SampleState("holding") with { Solid = false };
        foreach (var (suffix, background) in new[] { ("white", Color.White), ("black", Color.Black) })
        {
            using var bitmap = new Bitmap(Screen.Size.Width, Screen.Size.Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.Clear(background);
                Screen.Paint(g, transparent, 1f);
            }
            bitmap.Save(Path.Combine(folder, $"holding-transparent-{suffix}.png"), ImageFormat.Png);
        }
    }
}
