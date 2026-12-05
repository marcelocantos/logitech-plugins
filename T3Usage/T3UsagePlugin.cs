// Copyright 2026 Marcelo Cantos
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Loupedeck;

namespace Loupedeck.T3UsagePlugin;

public sealed class T3UsagePlugin : Plugin
{
    private const string Daemon = "http://127.0.0.1:13707";
    private CancellationTokenSource? cancellation;
    private Task? polling;
    internal event Action? Changed;
    internal volatile KeyState State = new("Connecting");

    public override bool HasNoApplication => true;
    public override bool UsesApplicationApiOnly => true;

    public override void Load()
    {
        cancellation = new();
        polling = Poll(cancellation.Token);
    }

    public override void Unload()
    {
        cancellation?.Cancel();
        polling?.GetAwaiter().GetResult();
        cancellation?.Dispose();
    }

    private async Task Poll(CancellationToken token)
    {
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(Daemon),
            Timeout = TimeSpan.FromSeconds(3),
        };
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));

        try
        {
            do
            {
                KeyState next;
                try
                {
                    var data = await http.GetFromJsonAsync<Snapshot>("/api/plan-usage", token)
                        .ConfigureAwait(false);
                    var now = DateTimeOffset.UtcNow;
                    next = data?.Backends is not { } backends
                        ? new("Feed error")
                        : new(data.Pending ? "Pending" : "Live",
                            Read(backends, "codex", now), Read(backends, "claude", now));
                }
                catch (HttpRequestException error)
                {
                    next = new(error.StatusCode is null ? "Offline" : "Feed error");
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    next = new("Offline");
                }
                catch (JsonException)
                {
                    next = new("Feed error");
                }

                token.ThrowIfCancellationRequested();
                if (State != next)
                {
                    State = next;
                    Log.Info($"T3 Usage key updated: {next}");
                    Changed?.Invoke();
                }
            } while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static Meter Read(Backend?[] backends, string provider, DateTimeOffset now)
    {
        var backend = Array.Find(backends, item => item?.Provider == provider);
        var window = backend?.Windows?.FirstOrDefault(item => item is { Name: "weekly", Model: "" });
        if (window?.RemainingPercent is not (>= 0 and <= 100) || backend is null)
            return new("—");

        if (backend.Stale || backend.Status != "available" ||
            backend.StaleAt is not { } deadline || deadline <= now)
            return new("Stale");

        return new(window.RemainingPercent.Value.ToString("0.#", CultureInfo.InvariantCulture) + "%",
            window.Band);
    }

    internal async Task OpenCharts()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("/usr/bin/open")
            {
                ArgumentList = { Daemon + "/plugins/t3/app/?charts" },
                UseShellExecute = false,
                RedirectStandardError = true,
            });
            if (process is null) return;
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) Log.Error($"Opening T3 Usage charts failed: {error.Trim()}");
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error($"Opening T3 Usage charts failed: {error.Message}");
        }
    }
}

internal sealed record Snapshot(bool Pending, Backend?[]? Backends);
internal sealed record Backend(string? Provider, string? Status, bool Stale,
    [property: JsonPropertyName("stale_at")] string? StaleDeadline, Window?[]? Windows)
{
    internal DateTimeOffset? StaleAt =>
        DateTimeOffset.TryParse(StaleDeadline, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var value) ? value : null;
}

internal sealed record Window(string? Name, string? Model,
    [property: JsonPropertyName("remaining_percent")] double? RemainingPercent, string? Band);

internal sealed record Meter(string Label, string? Band = null);
internal sealed record KeyState(string Status, Meter? Codex = null, Meter? Claude = null);

public sealed class LiveUsage : PluginDynamicCommand
{
    public LiveUsage() : base("Live usage", "Show weekly allowance left and open T3 Usage charts", "T3 Usage") { }

    private T3UsagePlugin Host => (T3UsagePlugin)Plugin;
    protected override bool OnLoad() { Host.Changed += Redraw; return true; }
    protected override bool OnUnload() { Host.Changed -= Redraw; return true; }
    private void Redraw() => ActionImageChanged();

    protected override string GetCommandDisplayName(string parameter, PluginImageSize size) => "";

    protected override BitmapImage GetCommandImage(string parameter, PluginImageSize size)
    {
        var state = Host.State;
        using var image = new BitmapBuilder(size);
        image.Clear(new BitmapColor(20, 22, 29));
        int row = image.Height / 3;
        int font = Math.Min(row * 2 / 3, image.Width / 8);
        image.DrawText("T3 LEFT / WK", 0, 0, image.Width, row,
            new BitmapColor(189, 198, 215), Math.Min(font, image.Width / 10));
        if (state.Codex is not null && state.Claude is not null)
        {
            DrawRow("Codex", state.Codex, row);
            DrawRow("Claude", state.Claude, 2 * row);
        }
        else
        {
            image.DrawText(state.Status, 0, row, image.Width, row, BitmapColor.White, font);
        }
        return image.ToImage();

        void DrawRow(string provider, Meter meter, int y)
        {
            var color = meter.Band switch
            {
                "exhausted" or "hot" => new BitmapColor(255, 132, 132),
                "ahead" => new BitmapColor(255, 198, 108),
                "ok" or "under" or "locked" => new BitmapColor(94, 218, 192),
                _ => BitmapColor.White,
            };
            image.DrawText(provider, 0, y, image.Width / 2, row, BitmapColor.White, font);
            image.DrawText(meter.Label, image.Width / 2, y, image.Width / 2, row, color, font);
        }
    }

    protected override void RunCommand(string parameter) => _ = Host.OpenCharts();
}

public sealed class T3UsageApplication : ClientApplication
{
    protected override string GetProcessName() => "";
    protected override string GetBundleName() => "";
    public override ClientApplicationStatus GetApplicationStatus() => ClientApplicationStatus.Unknown;
}
