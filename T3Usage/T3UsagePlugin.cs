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
                    next = data switch
                    {
                        { Pending: true } => new("Pending"),
                        { Backends: { } backends } => UsageImage.Project(backends, DateTimeOffset.UtcNow),
                        _ => new("Feed error"),
                    };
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
                if (!State.Matches(next))
                {
                    State = next;
                    Log.Info($"T3 Usage key updated: {next.Status} {string.Join("; ", next.Columns ?? [])}");
                    Changed?.Invoke();
                }
            } while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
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
    [property: JsonPropertyName("stale_at")] string? StaleDeadline, Window?[]? Windows,
    string? Driver = null,
    [property: JsonPropertyName("instance_id")] string? InstanceId = null,
    [property: JsonPropertyName("display_name")] string? DisplayName = null,
    [property: JsonPropertyName("accent_color")] string? AccentColor = null,
    string? Badge = null)
{
    internal DateTimeOffset? StaleAt =>
        DateTimeOffset.TryParse(StaleDeadline, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var value) ? value : null;
}

internal sealed record Window(string? Name, string? Model,
    [property: JsonPropertyName("used_percent")] double? UsedPercent,
    [property: JsonPropertyName("pace_percent")] double? PacePercent, string? Band);

internal sealed record Meter(int? Used = null, double? Pace = null, string? Band = null);

// One provider instance: its vendor mark, the corner badge T3 Code shows for it
// (empty when T3 hides it), and one meter per window slot of its driver.
internal sealed record Column(string Icon, string Badge, string? Accent, string[] Labels, Meter[] Meters)
{
    internal bool Matches(Column other) =>
        Icon == other.Icon && Badge == other.Badge && Accent == other.Accent &&
        Labels.SequenceEqual(other.Labels) && Meters.SequenceEqual(other.Meters);

    public override string ToString() =>
        $"{Icon}{(Badge.Length > 0 ? $"[{Badge}]" : "")} {string.Join(", ", Meters)}";
}

internal sealed record KeyState(string Status, Column[]? Columns = null)
{
    internal bool Matches(KeyState other) =>
        Status == other.Status && (Columns ?? []).Length == (other.Columns ?? []).Length &&
        (Columns ?? []).Zip(other.Columns ?? []).All(pair => pair.First.Matches(pair.Second));
}

public sealed class LiveUsage : PluginDynamicCommand
{
    public LiveUsage() : base("Live usage", "Show plan usage and open T3 Usage charts", "T3 Usage")
    {
        SetWidget(true);
    }

    private T3UsagePlugin Host => (T3UsagePlugin)Plugin;
    protected override bool OnLoad() { Host.Changed += Redraw; return true; }
    protected override bool OnUnload() { Host.Changed -= Redraw; return true; }
    private void Redraw() => ActionImageChanged();

    protected override string GetCommandDisplayName(string parameter, PluginImageSize size) => "";

    protected override BitmapImage GetCommandImage(string parameter, PluginImageSize size) =>
        UsageImage.Render(size, Host.State);

    protected override void RunCommand(string parameter) => _ = Host.OpenCharts();
}

public sealed class T3UsageApplication : ClientApplication
{
    protected override string GetProcessName() => "";
    protected override string GetBundleName() => "";
    public override ClientApplicationStatus GetApplicationStatus() => ClientApplicationStatus.Unknown;
}
