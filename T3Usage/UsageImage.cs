// Copyright 2026 Marcelo Cantos
// SPDX-License-Identifier: Apache-2.0

using Loupedeck;

namespace Loupedeck.T3UsagePlugin;

internal static class UsageImage
{
    private sealed record Slot(string Name, string Model, string Label);
    private sealed record Group(string Provider, string Icon, Slot[] Slots);

    private static readonly Group[] Groups =
    [
        new("claude", "anthropic", [new("weekly", "", "w"), new("weekly_model", "Fable", "f")]),
        new("codex", "openai", [new("weekly", "", "w")]),
        new("grok", "xai", [new("weekly", "", "w")]),
        new("cursor", "cursor", [new("monthly", "", "m")]),
        new("antigravity", "gemini", [new("session", "Gem 5h", "5"), new("weekly", "Gem Wk", "w")]),
    ];

    private static readonly int SlotCount = Groups.Sum(group => group.Slots.Length);

    private static readonly Lazy<BitmapImage[]> Icons = new(() => Groups.Select(group =>
        BitmapImage.FromResource(typeof(UsageImage).Assembly, $"T3UsagePlugin.Icons.{group.Icon}.png")).ToArray());

    internal static KeyState Project(Backend?[] backends, DateTimeOffset now)
    {
        var meters = new List<Meter>(SlotCount);
        foreach (var group in Groups)
        {
            var backend = Array.Find(backends, item => item?.Provider == group.Provider);
            foreach (var slot in group.Slots)
            {
                var window = backend?.Windows?.FirstOrDefault(item =>
                    item?.Name == slot.Name && item.Model == slot.Model);
                // The reset clock can still be current after the usage reading goes stale.
                int? elapsed = window?.ResetsAt is { } reset && reset > now &&
                    window.LimitSeconds > 0 && double.IsFinite(window.LimitSeconds)
                    ? (int)Math.Round(100 * Math.Clamp(1 - (reset - now).TotalSeconds / window.LimitSeconds, 0, 1))
                    : null;
                if (backend is null || backend.Stale || backend.Status != "available" ||
                    backend.StaleAt is not { } deadline || deadline <= now || window is null)
                {
                    meters.Add(new(Elapsed: elapsed));
                    continue;
                }

                int? used = window.UsedPercent switch
                {
                    0 => 0,
                    > 0 and <= 100 => Math.Max(1, (int)Math.Round(window.UsedPercent.Value)),
                    _ => null,
                };
                meters.Add(new(used, elapsed, window.Band));
            }
        }
        return new("Live", meters.ToArray());
    }

    internal static BitmapImage Render(PluginImageSize size, KeyState state)
    {
        using var image = new BitmapBuilder(size);
        image.Clear(new BitmapColor(20, 22, 29));
        if (state.Meters is not { } meters)
        {
            image.DrawText(state.Status, 0, 0, image.Width, image.Height, BitmapColor.White, image.Width / 7);
            return image.ToImage();
        }

        int margin = Math.Max(2, image.Width / 20);
        int gap = Math.Max(2, image.Width / 24);
        int labelHeight = image.Height / 6;
        int labelInset = Math.Max(2, image.Height / 28);
        const int separatorHeight = 3;
        int tracksWidth = image.Width - 2 * margin - (Groups.Length - 1) * gap;
        int standardIconSize = tracksWidth / SlotCount;
        int top = margin + image.Width / 6 - standardIconSize;
        // Match the alpha-weighted RMS radius of the adjusted marks to the reference
        // at the standard size. These radii are measured in the 96px assets.
        const double standardRadius = 34.17, anthropicRadius = 30.46, geminiRadius = 22.19, grokRadius = 32.32;
        int anthropicSize = (int)Math.Round(standardIconSize * standardRadius / anthropicRadius);
        int geminiSize = (int)Math.Round(standardIconSize * standardRadius / geminiRadius);
        int grokSize = (int)Math.Ceiling(standardIconSize * standardRadius / grokRadius);
        int iconRowHeight = geminiSize;
        int bottom = image.Height - margin - iconRowHeight - separatorHeight - labelHeight;
        int trackHeight = bottom - top;

        int slotIndex = 0;
        for (int groupIndex = 0; groupIndex < Groups.Length; groupIndex++)
        {
            int X(int index) => margin + index * tracksWidth / SlotCount + groupIndex * gap;
            var group = Groups[groupIndex];
            int left = X(slotIndex);
            foreach (var slot in group.Slots)
            {
                int x = X(slotIndex);
                var meter = meters[slotIndex++];
                int width = X(slotIndex) - x;
                var track = new BitmapColor(69, 74, 87);
                image.FillRectangle(x, top, width, trackHeight, track);
                var color = meter.Band switch
                {
                    "hot" or "exhausted" => new BitmapColor(239, 68, 68),
                    "ahead" => new BitmapColor(251, 191, 36),
                    "under" => new BitmapColor(96, 165, 250),
                    "locked" or "x-under" => new BitmapColor(192, 132, 252),
                    "ok" => new BitmapColor(74, 222, 128),
                    _ => new BitmapColor(137, 148, 169),
                };
                if (meter.Band == "exhausted" || meter.Used == 0)
                {
                    int border = Math.Max(1, image.Width / 58);
                    image.FillRectangle(x, top, width, trackHeight, color);
                    image.FillRectangle(x + border, top + border,
                        width - 2 * border, trackHeight - 2 * border, track);
                }
                else if (meter.Used is int used && used > 0)
                {
                    int fill = Math.Max(1, (int)Math.Round(trackHeight * used / 100.0));
                    image.FillRectangle(x, bottom - fill, width, fill, color);
                }

                if (meter.Elapsed is int elapsed)
                {
                    float radius = Math.Min(width / 3f, image.Width / 42f);
                    float y = Math.Clamp(bottom - trackHeight * elapsed / 100f, top + radius, bottom - radius);
                    image.FillCircle(x + width / 2f, y, radius, BitmapColor.White);
                }
                image.DrawText(slot.Label, x, bottom + labelInset, width, labelHeight - labelInset,
                    BitmapColor.White, Math.Max(6, labelHeight - labelInset - 2));
            }
            int iconSize = group.Icon switch
            {
                "anthropic" => anthropicSize,
                "gemini" => geminiSize,
                "xai" => grokSize,
                _ => standardIconSize,
            };
            int separatorY = bottom + labelHeight - 1;
            image.FillRectangle(left, separatorY, X(slotIndex) - left, 1, new BitmapColor(137, 148, 169));
            int iconX = left + (X(slotIndex) - left - iconSize + 1) / 2;
            int iconY = bottom + labelHeight + separatorHeight + (iconRowHeight - iconSize + 1) / 2;
            image.DrawImage(Icons.Value[groupIndex], iconX, iconY, iconSize, iconSize);
        }
        return image.ToImage();
    }
}
