# Loadmon Console

A universal Logitech Actions SDK plugin for the MX Creative Console. It reads
Loadmon's loopback API and draws one hour of the four menu-bar metrics at
the requested key resolution. The dashboard key uses a logarithmic time
axis with marks at 10 and 1 minute. The graph uses a 2.5-pixel Gaussian
kernel that preserves elapsed-time area and leaves gaps intact.
The Loadmon dashboard action enters a nine-key dynamic folder
with Back, the same graph, a time-window key, and six ranked workload cards.
The cards show workload kind and name, with bars for CPU cores, memory, and
bytes written. A card with a link icon opens its T3 thread. Other cards
focus their leading live process when one is available. The dial changes
the culprit window. A separate Live meter action opens the panel.

## Local build and install

Use Logi Options+ with Logi Plugin Service 6.4 or later and a .NET SDK that
can target .NET 10. Start the Loadmon API and the Loadmon app with URL
handling for `open`, `close`, `focus`, and `window`.

```sh
dotnet build -c Release
logiplugintool pack bin/Release bin/LoadmonConsole.lplug4
logiplugintool verify bin/LoadmonConsole.lplug4
```

The NuGet tool ID is `LogiPluginTool`. For development, enable developer
mode in Logi Plugin Service and create LoadmonConsole.link in
the Logi Plugin Service Plugins directory under your user Library.
Its contents should be the absolute path to this checkout's bin/Release
directory, with a trailing slash. Reload the plugin with
`open loupedeck:plugin/LoadmonConsole/reload`.

In the General keypad profile, place **Loadmon dashboard** on an empty key.
Check that the entry key updates before pressing it. The press should show
Loadmon and enter the folder. Test a culprit key, the dial and Back. If the
folder entry image stays static, place **Live meter** alongside the folder.
