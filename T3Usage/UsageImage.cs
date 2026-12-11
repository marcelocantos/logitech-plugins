// Copyright 2026 Marcelo Cantos
// SPDX-License-Identifier: Apache-2.0

using Loupedeck;

namespace Loupedeck.T3UsagePlugin;

internal static class UsageImage
{
    private sealed record Slot(string Name, string Model, string Label);

    // A driver's windows and mark. Provider names the driver's default instance,
    // which keeps its history under that name; Drivers are the names the feed
    // may give the driver (the T3 driver kind, or the provider on older feeds).
    private sealed record Group(string Provider, string[] Drivers, string Icon, Slot[] Slots);

    private static readonly Group[] Groups =
    [
        new("claude", ["claude", "claudeAgent"], "anthropic", [new("weekly", "", "w"), new("weekly_model", "Fable", "f")]),
        new("codex", ["codex"], "openai", [new("weekly", "", "w")]),
        new("grok", ["grok"], "xai", [new("weekly", "", "w")]),
        new("cursor", ["cursor"], "cursor", [new("monthly", "", "m")]),
        new("antigravity", ["antigravity"], "gemini", [new("session", "Gem 5h", "5"), new("weekly", "Gem Wk", "w")]),
    ];

    private static readonly BitmapColor Background = new(20, 22, 29);

    private static readonly Lazy<Dictionary<string, BitmapImage>> Icons = new(() => Groups.ToDictionary(
        group => group.Icon,
        group => BitmapImage.FromResource(typeof(UsageImage).Assembly, $"T3UsagePlugin.Icons.{group.Icon}.png")));

    // One column per published T3 provider instance, grouped by driver with the
    // default instance first. A driver the feed does not mention keeps one empty
    // column so the key layout stays put while a provider is missing.
    internal static KeyState Project(Backend?[] backends, DateTimeOffset now)
    {
        var columns = new List<Column>();
        foreach (var group in Groups)
        {
            var instances = backends.OfType<Backend>()
                .Where(item => group.Drivers.Contains(item.Driver ?? item.Provider))
                .OrderBy(item => item.Provider == group.Provider ? 0 : 1)
                .Cast<Backend?>()
                .DefaultIfEmpty();
            foreach (var backend in instances)
            {
                var meters = new List<Meter>(group.Slots.Length);
                foreach (var slot in group.Slots)
                {
                    var window = backend?.Windows?.FirstOrDefault(item =>
                        item?.Name == slot.Name && item.Model == slot.Model);
                    double? pace = window?.PacePercent is double value && double.IsFinite(value)
                        ? Math.Clamp(value, 0, 100) : null;
                    if (backend is null || backend.Stale || backend.Status != "available" ||
                        backend.StaleAt is not { } deadline || deadline <= now || window is null)
                    {
                        meters.Add(new(Pace: pace));
                        continue;
                    }

                    int? used = window.UsedPercent switch
                    {
                        0 => 0,
                        > 0 and <= 100 => Math.Max(1, (int)Math.Round(window.UsedPercent.Value)),
                        _ => null,
                    };
                    meters.Add(new(used, pace, window.Band));
                }
                var accent = backend?.AccentColor?.Trim();
                columns.Add(new(group.Icon, backend?.Badge?.Trim() ?? "",
                    accent is { Length: 7 } && accent[0] == '#' && accent[1..].All(char.IsAsciiHexDigit) ? accent : null,
                    group.Slots.Select(slot => slot.Label).ToArray(), meters.ToArray()));
            }
        }
        return new("Live", columns.ToArray());
    }

    internal static BitmapImage Render(PluginImageSize size, KeyState state)
    {
        using var image = new BitmapBuilder(size);
        image.Clear(Background);
        if (state.Columns is not { } columns)
        {
            image.DrawText(state.Status, 0, 0, image.Width, image.Height, BitmapColor.White, image.Width / 7);
            return image.ToImage();
        }

        int margin = Math.Max(2, image.Width / 20);
        int gap = Math.Max(2, image.Width / 24);
        int labelHeight = image.Height / 6;
        int labelInset = Math.Max(2, image.Height / 28);
        const int separatorHeight = 3;
        int slotCount = columns.Sum(column => column.Meters.Length);
        int tracksWidth = image.Width - 2 * margin - (columns.Length - 1) * gap;
        // Marks keep the size the seven-bar layout gives them (a ninth of the key).
        // Extra instance columns narrow the bars instead, and a one-bar column's
        // mark may spill into the gaps beside it but never reaches its neighbour's.
        int standardIconSize = Math.Min(image.Width / 9, tracksWidth / slotCount + gap - 1);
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
        for (int columnIndex = 0; columnIndex < columns.Length; columnIndex++)
        {
            int X(int index) => margin + index * tracksWidth / slotCount + columnIndex * gap;
            var column = columns[columnIndex];
            int left = X(slotIndex);
            for (int meterIndex = 0; meterIndex < column.Meters.Length; meterIndex++)
            {
                int x = X(slotIndex);
                var meter = column.Meters[meterIndex];
                slotIndex++;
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

                if (meter.Pace is double pace)
                {
                    int markerWidth = (width + 1) / 2;
                    int markerHeight = Math.Max(1, image.Width / 58);
                    int markerY = Math.Clamp((int)Math.Round(bottom - trackHeight * pace / 100 - markerHeight / 2.0),
                        top, bottom - markerHeight);
                    image.FillRectangle(x + (width - markerWidth) / 2, markerY,
                        markerWidth, markerHeight, BitmapColor.White);
                }
                image.DrawText(column.Labels[meterIndex], x, bottom + labelInset, width, labelHeight - labelInset,
                    BitmapColor.White, Math.Max(6, labelHeight - labelInset - 2));
            }
            int iconSize = column.Icon switch
            {
                "anthropic" => anthropicSize,
                "gemini" => geminiSize,
                "xai" => grokSize,
                _ => standardIconSize,
            };
            int separatorY = bottom + labelHeight - 1;
            image.FillRectangle(left, separatorY, X(slotIndex) - left, 1, new BitmapColor(137, 148, 169));
            // T3 Code's instance badge: the served initials on a circle over the
            // mark's bottom-right corner. On the key the circle is larger than T3's
            // so two letters stay legible, and the mark shifts left so the badge
            // covers only its corner.
            float radius = image.Width / 18f;
            float badgeReach = column.Badge.Length > 0 ? Math.Max(iconSize, iconSize * 0.9f + radius) : iconSize;
            int iconX = left + (int)Math.Round((X(slotIndex) - left - badgeReach) / 2);
            int iconY = bottom + labelHeight + separatorHeight + (iconRowHeight - iconSize + 1) / 2;
            image.DrawImage(Icons.Value[column.Icon], iconX, iconY, iconSize, iconSize);
            if (column.Badge.Length > 0)
            {
                // The accent colour when the instance has one, else the neutral light
                // fill, ringed in the key background to part it from the mark.
                float centreX = iconX + iconSize * 0.9f;
                float centreY = Math.Min(iconY + iconSize * 0.9f, image.Height - radius - 1);
                var (fill, ink) = column.Accent is { } accent ? AccentColors(accent)
                    : (new BitmapColor(226, 232, 240), Background);
                image.FillCircle(centreX, centreY, radius + 1, Background);
                image.FillCircle(centreX, centreY, radius, fill);
                // DrawText sets glyphs at the top of its box, about 0.6 of the font
                // size tall, and shrinks them when the box is not about twice the
                // font size high, so the box is placed to centre them on the circle.
                int fontSize = (int)Math.Round(radius * 1.35f);
                int box = (int)Math.Ceiling(2 * radius) + 2;
                image.DrawText(column.Badge, (int)Math.Round(centreX) - box / 2,
                    (int)Math.Round(centreY - fontSize * 0.6f), box, 2 * fontSize, ink, fontSize);
            }
        }
        return image.ToImage();
    }

    // The accent as a fill, with black or white text by contrast, as T3 Code does.
    private static (BitmapColor Fill, BitmapColor Ink) AccentColors(string accent)
    {
        int Channel(int offset) => Convert.ToInt32(accent.Substring(offset, 2), 16);
        double Linear(int value) => value / 255.0 <= 0.04045 ? value / 255.0 / 12.92
            : Math.Pow((value / 255.0 + 0.055) / 1.055, 2.4);
        var (r, g, b) = (Channel(1), Channel(3), Channel(5));
        double luminance = 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
        bool dark = (luminance + 0.05) / 0.05 >= 1.05 / (luminance + 0.05);
        return (new BitmapColor(r, g, b), dark ? BitmapColor.Black : BitmapColor.White);
    }
}
