// Copyright 2026 Marcelo Cantos
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using Loupedeck;

namespace Loupedeck.AskGrokPlugin;

public sealed class AskGrokPlugin : Plugin
{
    public override bool HasNoApplication => true;
    public override bool UsesApplicationApiOnly => true;
}

public sealed class AskGrokCommand : PluginDynamicCommand
{
    private static readonly Lazy<BitmapImage> Logo = new(() =>
        BitmapImage.FromResource(typeof(AskGrokCommand).Assembly, "AskGrokPlugin.Icons.grok.png"));

    public AskGrokCommand() : base("Ask Grok", "Send the selection to Grok", "Ask Grok")
    {
    }

    protected override string GetCommandDisplayName(string parameter, PluginImageSize size) => "";

    protected override BitmapImage GetCommandImage(string parameter, PluginImageSize size)
    {
        using var image = new BitmapBuilder(size);
        image.Clear(BitmapColor.Black);
        image.DrawImage(Logo.Value, 0, 0, image.Width, image.Height);
        return image.ToImage();
    }

    protected override void RunCommand(string parameter) => Ask();

    private void Ask()
    {
        var directory = Path.GetDirectoryName(typeof(AskGrokPlugin).Assembly.Location);
        var script = Path.Combine(directory ?? "", "ask_grok.py");
        if (!File.Exists(script))
        {
            Log.Error($"Ask Grok script is missing: {script}");
            return;
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Python(),
            ArgumentList = { script },
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });
        if (process is null)
        {
            Log.Error("Ask Grok could not start");
            return;
        }

        var errors = new StringBuilder();
        process.ErrorDataReceived += (_, args) =>
        {
            if (args.Data is not null) errors.AppendLine(args.Data);
        };
        process.BeginErrorReadLine();

        var ready = Task.Run(() => process.StandardOutput.ReadLine());
        if (!ready.Wait(TimeSpan.FromSeconds(8)) || ready.Result != "ready")
        {
            Stop(process);
            Log.Error($"Ask Grok did not start: {errors}".Trim());
            return;
        }

        try
        {
            // First SendShortcut overload: character, modifiers, current keyboard layout.
            Plugin.KeyboardApi.SendShortcut('c', ModifierKey.Command, 0);
        }
        catch (Exception error)
        {
            Stop(process);
            Log.Error($"Ask Grok could not copy the selection: {error.Message}");
            return;
        }

        process.StandardInput.WriteLine("go");
        process.StandardInput.Close();
        var finished = Task.Run(() => process.StandardOutput.ReadToEnd());
        if (!finished.Wait(TimeSpan.FromSeconds(20)))
        {
            Stop(process);
            Log.Error("Ask Grok timed out");
            return;
        }

        process.WaitForExit(2000);
        var output = finished.Result.Trim();
        if (process.ExitCode != 0 || errors.Length > 0)
            Log.Error($"Ask Grok: {output} {errors}".Trim());
        else
            Log.Info($"Ask Grok: {output}");
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }

    private static string Python()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var candidate in new[]
        {
            Path.Combine(home, ".py/bin/python3"),
            "/opt/homebrew/bin/python3",
            "/usr/local/bin/python3",
            "/usr/bin/python3",
        })
        {
            if (File.Exists(candidate)) return candidate;
        }
        return "python3";
    }
}

public sealed class AskGrokApplication : ClientApplication
{
    protected override string GetProcessName() => "";
    protected override string GetBundleName() => "";
    public override ClientApplicationStatus GetApplicationStatus() => ClientApplicationStatus.Unknown;
}
