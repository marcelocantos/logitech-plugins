# Logitech plugins

Local Logi Actions SDK plugins for the MX Creative Console.

| Plugin | Project |
| --- | --- |
| Loadmon | [Loadmon](Loadmon/README.md) |
| T3 Usage | [T3 Usage](T3Usage/README.md) |
| Ask Grok | [Ask Grok](AskGrok/README.md) |

Run `make build` to build Loadmon, `make package` to build and verify its
local package, or `make install-local` to link the current build into the
user's Logi Plugin Service and reload it. The install target uses a development
link and assumes developer mode is enabled. Set `PLUGIN` to a different plugin
directory, for example `PLUGIN=T3Usage`. Each project owns its package
metadata and runtime integration.
