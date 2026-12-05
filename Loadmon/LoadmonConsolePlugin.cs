// Copyright 2026 Marcelo Cantos
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Loupedeck;

namespace Loupedeck.LoadmonConsolePlugin;

public sealed class LoadmonConsolePlugin : Plugin
{
    public override bool HasNoApplication => true;
    public override bool UsesApplicationApiOnly => true;
    private CancellationTokenSource? cancellation;
    internal event Action? Changed;
    internal volatile Reading? Meter;
    internal volatile GraphHistory? History;
    internal volatile ProcessEntry[] Culprits = [];
    internal static readonly int[] Windows = [60, 300, 600, 3600];
    internal volatile int WindowIndex = 1;
    internal volatile bool FolderActive;

    public override void Load()
    {
        cancellation = new();
        _ = Poll(cancellation.Token);
    }

    public override void Unload()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
    }

    private async Task Poll(CancellationToken token)
    {
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("http://127.0.0.1:18746"),
            Timeout = TimeSpan.FromSeconds(2)
        };
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        int ticks = 0;
        int previousWindow = -1;
        try
        {
            do
            {
                var previous = Meter;
                try { Meter = await http.GetFromJsonAsync<Reading>("/v1/ui/status", token); }
                catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                { Meter = null; }
                var previousHistory = History;
                if (Meter is not Reading reading) History = null;
                else if (History?.Ts != reading.Ts)
                {
                    try { History = await http.GetFromJsonAsync<GraphHistory>("/v1/graph?columns=192", token); }
                    catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                    { History = null; }
                }
                int window = WindowIndex;
                bool updateCulprits = FolderActive && (ticks++ % 5 == 0 || window != previousWindow);
                if (updateCulprits)
                {
                    try
                    {
                        var result = await http.GetFromJsonAsync<CulpritResponse>(
                            $"/v1/culprits?window={Windows[window]}&limit=3", token);
                        Culprits = result?.Workloads?.Select(row => row.Processes?
                                .FirstOrDefault(process => process.Live && process.Pid > 0))
                            .OfType<ProcessEntry>()
                            .DistinctBy(process => process.Pid).Take(3).ToArray() ?? [];
                    }
                    catch (Exception error) when (error is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                    { Culprits = []; }
                    previousWindow = window;
                }
                if (!token.IsCancellationRequested && (previous != Meter || previousHistory != History || updateCulprits))
                    Changed?.Invoke();
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    internal async Task Open(string action)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("/usr/bin/open")
            {
                ArgumentList = { "-b", "com.marcelocantos.loadmon", "loadmon://" + action },
                RedirectStandardError = true,
                UseShellExecute = false
            });
            if (process is null) return;
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) Log.Error($"Opening Loadmon failed: {error.Trim()}");
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error($"Opening Loadmon failed: {error.Message}");
        }
    }
}

internal sealed record Reading(double Cpu, double Gpu, double Net,
    [property: JsonPropertyName("disk_io")] double Disk, double Ts)
{
    internal double Get(int index) => index switch { 0 => Cpu, 1 => Gpu, 2 => Net, _ => Disk };
}
internal sealed record GraphHistory(double Ts,
    [property: JsonPropertyName("newest_age")] double NewestAge,
    [property: JsonPropertyName("oldest_age")] double OldestAge,
    Dictionary<string, double?[]> Series);

internal sealed record ProcessEntry(int Pid, string Name, bool Live);
internal sealed record Workload(ProcessEntry[]? Processes);
internal sealed record CulpritResponse(Workload[]? Workloads);

internal static class KeyImage
{
    private static readonly BitmapColor[] Colors =
        [new(77, 140, 255), new(176, 107, 255), new(61, 184, 153), new(224, 163, 59)];
    private static readonly string[] Labels = ["CPU", "GPU", "Net", "Disk I/O"];

    internal static BitmapImage Graph(PluginImageSize size, GraphHistory? history)
    {
        using var image = new BitmapBuilder(size);
        image.Clear(new BitmapColor(20, 22, 29));
        int left = 4, right = image.Width - 5, top = 5;
        int bottom = image.Height - image.Width / 6;
        const double hour = 3600;
        double newest = history?.NewestAge ?? 5;
        float X(double age) => (float)(left + (right - left) * Math.Log(hour / age) / Math.Log(hour / newest));
        foreach (int minutes in new[] { 10, 1 })
        {
            int x = (int)Math.Round(X(minutes * 60));
            image.DrawLine(x, top, x, bottom + 2, new BitmapColor(80, 86, 99), 1);
            image.DrawText(minutes + "m", x - image.Width / 8, bottom + 2,
                image.Width / 4, image.Height - bottom - 2, BitmapColor.White, image.Width / 10);
        }
        if (history is null)
        {
            image.DrawLine(left, bottom, right, top, BitmapColor.White, 2);
            return image.ToImage();
        }
        string[] channels = ["cpu", "gpu", "net", "disk_io"];
        double span = Math.Log(history.OldestAge / newest);
        for (int channel = 0; channel < channels.Length; channel++)
        {
            if (!history.Series.TryGetValue(channels[channel], out var values)) continue;
            (float X, float Y)? prior = null;
            for (int index = 0; index < values.Length; index++)
            {
                double age = newest * Math.Exp((1 - (index + 0.5) / values.Length) * span);
                if (age > hour) continue;
                if (values[index] is not double value) { prior = null; continue; }
                float x = X(age);
                float y = (float)(bottom - (bottom - top) * Math.Clamp(value, 0, 100) / 100);
                if (prior is { } point)
                    image.DrawLine(point.X, point.Y, x, y, Colors[channel], 1.5f);
                prior = (x, y);
            }
        }
        return image.ToImage();
    }

    internal static BitmapImage Meter(PluginImageSize size, Reading? reading, int? channel = null)
    {
        using var image = new BitmapBuilder(size);
        image.Clear(new BitmapColor(20, 22, 29));
        int width = image.Width, height = image.Height;
        int top = height / 7, bottom = channel is null ? height * 6 / 7 : height * 3 / 5;
        int bars = channel is null ? 4 : 1;
        for (int i = 0; i < bars; i++)
        {
            int index = channel ?? i;
            int barWidth = width / (channel is null ? 8 : 4);
            int x = channel is null ? width * (2 * i + 1) / 9 - barWidth / 3 : (width - barWidth) / 2;
            image.FillRectangle(x, top, barWidth, bottom - top, new BitmapColor(58, 62, 74));
            double value = reading?.Get(index) ?? 0;
            int fill = (int)Math.Round(Math.Clamp(value, 0, 100) * (bottom - top) / 100);
            if (fill > 0) image.FillRectangle(x, bottom - fill, barWidth, fill, Colors[index]);
            if (channel is not null)
                image.DrawText(Labels[index] + "\n" + (reading is null ? "—" : value.ToString("0.#", CultureInfo.InvariantCulture) + "%"),
                    0, bottom, width, height - bottom, BitmapColor.White, width / 7);
        }
        if (reading is null) image.DrawLine(width / 5, bottom, width * 4 / 5, top, BitmapColor.White, 2);
        return image.ToImage();
    }
}

public sealed class LiveMeter : PluginDynamicCommand
{
    public LiveMeter() : base("Live meter", "Show the Loadmon panel", "Loadmon") { }
    private LoadmonConsolePlugin Host => (LoadmonConsolePlugin)Plugin;
    protected override bool OnLoad() { Host.Changed += Redraw; return true; }
    protected override bool OnUnload() { Host.Changed -= Redraw; return true; }
    private void Redraw() => ActionImageChanged();
    protected override string GetCommandDisplayName(string parameter, PluginImageSize size) => "";
    protected override BitmapImage GetCommandImage(string parameter, PluginImageSize size) => KeyImage.Meter(size, Host.Meter);
    protected override void RunCommand(string parameter) => _ = Host.Open("open");
}

public sealed class LoadmonFolder : PluginDynamicFolder
{
    private const string FolderEntryAction = "#DynamicFolder";
    private static readonly string[] Keys = ["0", "1", "2", "3", "culprit0", "culprit1", "culprit2", "window"];
    private LoadmonConsolePlugin Host => (LoadmonConsolePlugin)Plugin;

    public LoadmonFolder()
    {
        DisplayName = "Loadmon dashboard";
        Description = "Open the Loadmon panel and console dashboard";
        GroupName = "Loadmon";
    }

    public override bool Load() { Host.Changed += Redraw; return true; }
    public override bool Unload() { Host.Changed -= Redraw; return true; }

    private void Redraw()
    {
        Plugin.OnActionImageChanged(FolderEntryAction, Name, false);
        if (Host.FolderActive)
            foreach (string key in Keys) CommandImageChanged(key);
    }

    public override bool Activate()
    {
        Host.FolderActive = true;
        Log.Info("Loadmon dashboard activated");
        _ = Host.Open("open");
        return true;
    }

    public override bool Deactivate()
    {
        Host.FolderActive = false;
        _ = Host.Open("close");
        return true;
    }
    public override PluginDynamicFolderNavigation GetNavigationArea(DeviceType device) => PluginDynamicFolderNavigation.EncoderArea;
    public override IEnumerable<string> GetButtonPressActionNames(DeviceType device) =>
        Keys.Select(CreateCommandName).Prepend(NavigateUpActionName);
    public override IEnumerable<string> GetEncoderRotateActionNames(DeviceType device) => [CreateAdjustmentName("window")];
    public override string GetButtonDisplayName(PluginImageSize size) => "";
    public override BitmapImage GetButtonImage(PluginImageSize size)
    {
        var history = Host.History;
        Log.Verbose($"Rendering Loadmon dashboard at sample {history?.Ts}");
        return KeyImage.Graph(size, history);
    }

    public override string GetCommandDisplayName(string parameter, PluginImageSize size)
    {
        parameter = Slot(parameter);
        if (parameter == "window") return (LoadmonConsolePlugin.Windows[Host.WindowIndex] / 60) + " min";
        if (CulpritIndex(parameter) is int index && index >= 0)
            return Host.Culprits.ElementAtOrDefault(index)?.Name ?? "—";
        return "";
    }

    public override BitmapImage? GetCommandImage(string parameter, PluginImageSize size) =>
        int.TryParse(Slot(parameter), out int index) && index is >= 0 and < 4 ? KeyImage.Meter(size, Host.Meter, index) : null;

    public override void RunCommand(string parameter)
    {
        parameter = Slot(parameter);
        if (parameter == "window") ApplyAdjustment("window", 1);
        else if (Host.Culprits.ElementAtOrDefault(CulpritIndex(parameter)) is ProcessEntry process)
            _ = Host.Open("focus?pid=" + process.Pid.ToString(CultureInfo.InvariantCulture));
        else if (int.TryParse(parameter, out _)) _ = Host.Open("open");
    }

    public override string GetAdjustmentDisplayName(string parameter, PluginImageSize size) => "Culprit window";
    public override string GetAdjustmentValue(string parameter) => GetCommandDisplayName("window", default);

    public override void ApplyAdjustment(string parameter, int diff)
    {
        if (Slot(parameter) != "window" || diff == 0) return;
        Host.WindowIndex = Math.Clamp(Host.WindowIndex + Math.Sign(diff), 0, LoadmonConsolePlugin.Windows.Length - 1);
        _ = Host.Open("window?seconds=" + LoadmonConsolePlugin.Windows[Host.WindowIndex]);
        CommandImageChanged("window");
        AdjustmentValueChanged("window");
    }

    // Some service versions pass a qualified action name into folder callbacks.
    private static string Slot(string? parameter) =>
        Keys.Where(key => parameter?.EndsWith(key, StringComparison.Ordinal) == true)
            .MaxBy(key => key.Length) ?? "";

    private static int CulpritIndex(string parameter) => parameter switch
    {
        "culprit0" => 0, "culprit1" => 1, "culprit2" => 2, _ => -1
    };
}

// The service requires this adapter even for universal plugins.
public sealed class LoadmonApplication : ClientApplication
{
    protected override string GetProcessName() => "";
    protected override string GetBundleName() => "";
    public override ClientApplicationStatus GetApplicationStatus() => ClientApplicationStatus.Unknown;
}
