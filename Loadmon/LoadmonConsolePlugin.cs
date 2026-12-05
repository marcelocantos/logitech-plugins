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
    internal const int WorkloadCount = 6;
    internal volatile Workload[] Culprits = [];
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
                            $"/v1/culprits?window={Windows[window]}&limit={WorkloadCount}", token);
                        Culprits = result?.Workloads?.OfType<Workload>().Where(row => row.Load is not null)
                            .Take(WorkloadCount).ToArray() ?? [];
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

    internal Task Open(string action) =>
        Launch(["-b", "com.marcelocantos.loadmon", "loadmon://" + action]);

    internal async Task Launch(string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("/usr/bin/open")
            {
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (var argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null) return;
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) Log.Error($"Opening dashboard target failed: {error.Trim()}");
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error($"Opening dashboard target failed: {error.Message}");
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

internal sealed record ProcessEntry(int Pid, bool Live);
internal sealed record Workload(WorkloadLoad? Load, ProcessEntry?[]? Processes);
internal sealed record CulpritResponse(Workload?[]? Workloads);
internal sealed record WorkloadLoad(string? Kind, string? Title,
    [property: JsonPropertyName("thread_title")] string? ThreadTitle, string? Link, double Cores,
    [property: JsonPropertyName("mem_bytes")] double MemBytes,
    [property: JsonPropertyName("written_bytes")] double WrittenBytes)
{
    internal string Name => ThreadTitle ?? Title ?? "Unknown";
    internal string KindLabel => Kind switch
    {
        "t3" => "T3", "claude" => "Claude", "agent" => "Agent", "owner" => "Owner",
        "app" => "App", "job" => "Job", "container" or "docker" => "Container", _ => "Service",
    };

    internal Uri? ThreadUrl()
    {
        // The same two-segment T3 thread link accepted by the macOS panel.
        const string webPrefix = "https://app.t3.codes/threads/";
        if (Link?.StartsWith(webPrefix, StringComparison.Ordinal) != true) return null;
        string path = Link[webPrefix.Length..];
        var parts = path.Split('/');
        if (parts.Length != 2 || parts.Any(part => part.Length == 0 ||
            part is "." or ".." || part.Any(c => c is '?' or '#' or '\\' || char.IsControl(c)))) return null;
        return Uri.TryCreate("t3code://threads/" + path, UriKind.Absolute, out var uri) ? uri : null;
    }
}

internal static class KeyImage
{
    private static readonly BitmapColor[] Colors =
        [new(77, 140, 255), new(176, 107, 255), new(61, 184, 153), new(224, 163, 59)];
    private static readonly BitmapColor[] WorkloadColors =
        [new(77, 140, 255), new(235, 88, 121), new(224, 163, 59)];

    internal static BitmapImage Graph(PluginImageSize size, GraphHistory? history)
    {
        using var image = new BitmapBuilder(size);
        image.Clear(new BitmapColor(20, 22, 29));
        int left = 4, right = image.Width - 5, top = 5;
        int bottom = image.Height - image.Width / 6;
        const double hour = 3600;
        const double smoothingPixels = 2.5;
        if (history is { } candidate &&
            !(candidate.NewestAge > 0 && candidate.NewestAge < hour &&
              candidate.OldestAge > candidate.NewestAge && double.IsFinite(candidate.OldestAge)))
            history = null;
        double newest = history?.NewestAge ?? 5;
        double visibleSpan = Math.Log(hour / newest);
        float X(double age) => (float)(left + (right - left) * Math.Log(hour / age) / visibleSpan);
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
            if (!history.Series.TryGetValue(channels[channel], out var values) || values is not { Length: > 0 })
                continue;
            double logStep = span / values.Length;
            double pixelsPerColumn = (right - left) * logStep / visibleSpan;
            int visibleCount = Math.Min(values.Length, (int)Math.Ceiling(visibleSpan / logStep));
            int first = values.Length - visibleCount;
            var durations = new double[visibleCount];
            var positions = new float[visibleCount];
            var samples = new double?[visibleCount];
            for (int index = 0; index < visibleCount; index++)
            {
                int source = first + index;
                double older = Math.Min(hour, newest * Math.Exp((values.Length - source) * logStep));
                double younger = newest * Math.Exp((values.Length - source - 1) * logStep);
                durations[index] = older - younger;
                positions[index] = X(Math.Sqrt(older * younger));
                samples[index] = durations[index] > 0 ? values[source] : null;
            }
            var curve = SmoothGraph(samples, durations, smoothingPixels / pixelsPerColumn);
            (float X, float Y)? prior = null;
            for (int index = 0; index < curve.Length; index++)
            {
                if (curve[index] is not double value) { prior = null; continue; }
                float x = positions[index];
                float y = (float)(bottom - (bottom - top) * Math.Clamp(value, 0, 100) / 100);
                if (prior is { } point)
                    image.DrawLine(point.X, point.Y, x, y, Colors[channel], 1.5f);
                prior = (x, y);
            }
        }
        return image.ToImage();
    }

    internal static double?[] SmoothGraph(double?[] samples, double[] durations, double sigma)
    {
        if (!(sigma > 0) || !double.IsFinite(sigma)) return samples;
        int radius = (int)Math.Ceiling(3 * sigma);
        var weights = new double[radius + 1];
        weights[0] = 1;
        double normalization = weights[0];
        for (int offset = 1; offset <= radius; offset++)
        {
            double distance = offset / sigma;
            weights[offset] = Math.Exp(-0.5 * distance * distance);
            normalization += 2 * weights[offset];
        }

        // Exchange equal elapsed-time area between neighbours, stopping at gaps.
        var transfers = new double[samples.Length];
        for (int index = 0; index < samples.Length; index++)
        {
            if (samples[index] is not double centre) continue;
            for (int offset = 1; offset <= radius && index + offset < samples.Length; offset++)
            {
                int neighbor = index + offset;
                if (samples[neighbor] is not double value) break;
                double sharedDuration = Math.Min(durations[index], durations[neighbor]);
                double area = (value - centre) * sharedDuration * weights[offset] / normalization;
                transfers[index] += area;
                transfers[neighbor] -= area;
            }
        }

        return samples.Select((value, index) => value is double sample
            ? sample + transfers[index] / durations[index]
            : (double?)null).ToArray();
    }

    internal static BitmapImage Meter(PluginImageSize size, Reading? reading)
    {
        using var image = new BitmapBuilder(size);
        image.Clear(new BitmapColor(20, 22, 29));
        int width = image.Width, height = image.Height;
        int top = height / 7, bottom = height * 6 / 7;
        for (int index = 0; index < Colors.Length; index++)
        {
            int barWidth = width / 8;
            int x = width * (2 * index + 1) / 9 - barWidth / 3;
            image.FillRectangle(x, top, barWidth, bottom - top, new BitmapColor(58, 62, 74));
            double value = reading?.Get(index) ?? 0;
            int fill = (int)Math.Round(Math.Clamp(value, 0, 100) * (bottom - top) / 100);
            if (fill > 0) image.FillRectangle(x, bottom - fill, barWidth, fill, Colors[index]);
        }
        if (reading is null) image.DrawLine(width / 5, bottom, width * 4 / 5, top, BitmapColor.White, 2);
        return image.ToImage();
    }

    internal static BitmapImage WorkloadCard(PluginImageSize size, Workload[] rows, int index)
    {
        using var image = new BitmapBuilder(size);
        image.Clear(new BitmapColor(20, 22, 29));
        if (rows.ElementAtOrDefault(index)?.Load is not { } load) return image.ToImage();

        int width = image.Width, height = image.Height;
        int pad = width / 10;
        int header = height / 5;
        image.DrawText(load.KindLabel, pad, pad / 2, width - 2 * pad, header,
            new BitmapColor(174, 190, 215), width / 8);
        if (load.ThreadUrl() is not null)
        {
            int edge = width - pad, top = pad;
            int mark = Math.Max(5, width / 9);
            image.DrawRectangle(edge - mark, top, mark, mark, BitmapColor.White);
            image.DrawLine(edge - mark + 2, top + mark - 2, edge - 2, top + 2, BitmapColor.White, 1);
            image.DrawLine(edge - mark / 2, top + 2, edge - 2, top + 2, BitmapColor.White, 1);
            image.DrawLine(edge - 2, top + 2, edge - 2, top + mark / 2, BitmapColor.White, 1);
        }

        int titleFont = width / 7;
        int lineLength = Math.Max(1, (width - 2 * pad) / Math.Max(1, titleFont * 2 / 3));
        string title = string.Join(' ', load.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (title.Length > lineLength)
        {
            int split = title.LastIndexOf(' ', lineLength);
            if (split <= 0) split = lineLength;
            string tail = title[split..].TrimStart();
            title = title[..split] + "\n" + (tail.Length > lineLength ? tail[..(lineLength - 1)] + "…" : tail);
        }
        image.DrawText(title, pad, header + pad / 2, width - 2 * pad, height * 2 / 5,
            BitmapColor.White, titleFont);

        double[] values = [load.Cores, load.MemBytes, load.WrittenBytes];
        double[] maxima = [rows.Max(row => row.Load?.Cores ?? 0),
            rows.Max(row => row.Load?.MemBytes ?? 0), rows.Max(row => row.Load?.WrittenBytes ?? 0)];
        int barHeight = Math.Max(2, height / 25);
        int trackWidth = width - 2 * pad;
        for (int meter = 0; meter < values.Length; meter++)
        {
            int y = height * 2 / 3 + meter * (barHeight + Math.Max(2, barHeight / 2));
            image.FillRectangle(pad, y, trackWidth, barHeight, new BitmapColor(69, 74, 87));
            double value = values[meter];
            // Match the panel's per-column scale and suppress sub-KiB byte values.
            if (value > 0 && (meter == 0 || value >= 1024))
            {
                int fill = Math.Clamp((int)Math.Round(trackWidth * value / maxima[meter]), 1, trackWidth);
                image.FillRectangle(pad, y, fill, barHeight, WorkloadColors[meter]);
            }
        }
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
    private static readonly string[] Keys = ["graph", "window", .. Enumerable.Range(0, LoadmonConsolePlugin.WorkloadCount)
        .Select(index => $"culprit{index}")];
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
        return "";
    }

    public override BitmapImage? GetCommandImage(string parameter, PluginImageSize size)
    {
        parameter = Slot(parameter);
        if (parameter == "graph") return KeyImage.Graph(size, Host.History);
        int index = CulpritIndex(parameter);
        return index >= 0 ? KeyImage.WorkloadCard(size, Host.Culprits, index) : null;
    }

    public override void RunCommand(string parameter)
    {
        parameter = Slot(parameter);
        if (parameter == "window") SetWindow((Host.WindowIndex + 1) % LoadmonConsolePlugin.Windows.Length);
        else if (parameter == "graph") _ = Host.Open("open");
        else if (Host.Culprits.ElementAtOrDefault(CulpritIndex(parameter)) is { } workload)
        {
            if (workload.Load?.ThreadUrl() is { } link) _ = Host.Launch([link.AbsoluteUri]);
            else if (workload.Processes?.FirstOrDefault(process => process is { Live: true, Pid: > 0 }) is { } process)
                _ = Host.Open("focus?pid=" + process.Pid.ToString(CultureInfo.InvariantCulture));
        }
    }

    public override string GetAdjustmentDisplayName(string parameter, PluginImageSize size) => "Culprit window";
    public override string GetAdjustmentValue(string parameter) => GetCommandDisplayName("window", default);

    public override void ApplyAdjustment(string parameter, int diff)
    {
        if (Slot(parameter) != "window" || diff == 0) return;
        SetWindow(Math.Clamp(Host.WindowIndex + Math.Sign(diff), 0, LoadmonConsolePlugin.Windows.Length - 1));
    }

    private void SetWindow(int index)
    {
        Host.WindowIndex = index;
        _ = Host.Open("window?seconds=" + LoadmonConsolePlugin.Windows[index]);
        CommandImageChanged("window");
        AdjustmentValueChanged("window");
    }

    // Some service versions pass a qualified action name into folder callbacks.
    private static string Slot(string? parameter) =>
        Keys.Where(key => parameter?.EndsWith(key, StringComparison.Ordinal) == true)
            .MaxBy(key => key.Length) ?? "";

    private static int CulpritIndex(string parameter) =>
        parameter.StartsWith("culprit", StringComparison.Ordinal) &&
        int.TryParse(parameter.AsSpan("culprit".Length), out int index) ? index : -1;
}

// The service requires this adapter even for universal plugins.
public sealed class LoadmonApplication : ClientApplication
{
    protected override string GetProcessName() => "";
    protected override string GetBundleName() => "";
    public override ClientApplicationStatus GetApplicationStatus() => ClientApplicationStatus.Unknown;
}
