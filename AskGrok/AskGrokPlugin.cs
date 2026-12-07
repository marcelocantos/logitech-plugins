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
        // The service loads this assembly without a file location, so the
        // helper is unpacked from the DLL rather than read from beside it.
        string script;
        try
        {
            script = UnpackScript();
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Log.Error($"Ask Grok script is missing: {error.Message}");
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
        process.StandardInput.Flush();

        // The helper either asks for the paste once Grok is in front, or
        // finishes without one (no selection, or Grok never came up).
        var request = Task.Run(() => process.StandardOutput.ReadLine());
        if (!request.Wait(TimeSpan.FromSeconds(20)))
        {
            Stop(process);
            Log.Error("Ask Grok timed out waiting for Grok");
            return;
        }

        var output = new StringBuilder();
        if (request.Result is { Length: 7 } line && line.StartsWith("paste ") && char.IsAsciiLetter(line[6]))
        {
            var reply = "pasted";
            try
            {
                // Grok moves focus to its composer when a plain letter is typed,
                // and ignores Cmd+V until then. The helper left the rest of the
                // prompt on the clipboard.
                var lead = line[6];
                Plugin.KeyboardApi.SendShortcut(char.ToLowerInvariant(lead),
                    char.IsUpper(lead) ? ModifierKey.Shift : ModifierKey.None, 0);
                Thread.Sleep(TimeSpan.FromMilliseconds(150));
                Plugin.KeyboardApi.SendShortcut('v', ModifierKey.Command, 0);
                // Gives the composer time to take the paste before submitting it.
                Thread.Sleep(TimeSpan.FromMilliseconds(250));
                Plugin.KeyboardApi.SendShortcut(VirtualKeyCode.Return, ModifierKey.None, 0);
            }
            catch (Exception error)
            {
                reply = $"failed {error.Message}";
            }
            process.StandardInput.WriteLine(reply);
        }
        else if (request.Result is not null)
        {
            output.AppendLine(request.Result);
        }
        process.StandardInput.Close();

        var finished = Task.Run(() => process.StandardOutput.ReadToEnd());
        if (!finished.Wait(TimeSpan.FromSeconds(5)))
        {
            Stop(process);
            Log.Error("Ask Grok timed out");
            return;
        }

        process.WaitForExit(2000);
        output.Append(finished.Result);
        var summary = output.ToString().Trim();
        if (process.ExitCode != 0 || errors.Length > 0 || summary.Contains("prompt not sent"))
            Log.Error($"Ask Grok: {summary} {errors}".Trim());
        else
            Log.Info($"Ask Grok: {summary}");
    }

    private static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }

    private static string UnpackScript()
    {
        const string name = "AskGrokPlugin.ask_grok.py";
        using var resource = typeof(AskGrokPlugin).Assembly.GetManifestResourceStream(name);
        if (resource is null)
        {
            var found = string.Join(", ", typeof(AskGrokPlugin).Assembly.GetManifestResourceNames());
            throw new InvalidOperationException($"resource {name} is not in the assembly ({found})");
        }

        using var memory = new MemoryStream();
        resource.CopyTo(memory);
        var bytes = memory.ToArray();
        var directory = Path.Combine(Path.GetTempPath(), "ask-grok");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "ask_grok.py");
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            File.WriteAllBytes(path, bytes);
        return path;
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
